using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Máy chủ Localhost HTTP cầu nối 2 chiều giữa Cửa sổ BIM 3D Studio (GPU WebGL2 PBR qua Edge --app không thanh địa chỉ)
    /// và AutoCAD Main Thread (an toàn 100%, không eLockViolation, hỗ trợ NTTRELOAD).
    /// </summary>
    public static class Mep3DStudioServer
    {
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private class MainThreadJob
        {
            public Func<object> Work;
            public object Result;
            public Exception Error;
            public ManualResetEventSlim Done = new ManualResetEventSlim(false);
        }

        private static readonly object _sync = new object();
        private static HttpListener _listener;
        private static Thread _workerThread;
        private static int _port = 5055;
        private static volatile bool _running = false;
        private static bool _idleHooked = false;
        private static readonly ConcurrentQueue<MainThreadJob> _jobs = new ConcurrentQueue<MainThreadJob>();

        private static Mep3DSceneSettings _lastSettings = new Mep3DSceneSettings();
        private static List<ObjectId> _lastSelectionIds = null;
        private static string _cachedSceneJson = null;

        public static int ActivePort
        {
            get { return _port; }
        }

        public static string LaunchStudioWindow(Mep3DSceneSettings settings, List<ObjectId> selectedIds)
        {
            _lastSettings = settings ?? new Mep3DSceneSettings();
            _lastSelectionIds = (selectedIds != null && selectedIds.Count > 0) ? new List<ObjectId>(selectedIds) : null;

            // Quét sẵn ngay trên Main Thread của AutoCAD để lần mở đầu tiên hiện 3D tức thì (< 0.5s)!
            Mep3DSceneData scene = Mep3DExtractorService.ExtractSceneFromActiveDocument(_lastSettings, _lastSelectionIds);
            scene.Clashes = Mep3DExtractorService.DetectClashes(scene);
            _cachedSceneJson = Mep3DWebExportService.BuildSceneJson(scene);

            EnsureStarted();

            string url = string.Format(CultureInfo.InvariantCulture, "http://127.0.0.1:{0}/?v={1}", _port, DateTime.Now.Ticks);
            OpenFramelessStudioApp(url);
            return url;
        }

        public static void EnsureStarted()
        {
            lock (_sync)
            {
                if (_running && _listener != null && _listener.IsListening) return;

                if (!_idleHooked)
                {
                    try
                    {
                        Application.Idle += OnAutoCadIdle;
                        _idleHooked = true;
                    }
                    catch { }
                }

                for (int p = 5055; p <= 5075; p++)
                {
                    HttpListener tryListener = new HttpListener();
                    try
                    {
                        tryListener.Prefixes.Add(string.Format(CultureInfo.InvariantCulture, "http://127.0.0.1:{0}/", p));
                        tryListener.Start();
                        _listener = tryListener;
                        _port = p;
                        _running = true;
                        break;
                    }
                    catch
                    {
                        try { tryListener.Close(); } catch { }
                    }
                }

                if (_running)
                {
                    _workerThread = new Thread(ListenLoop);
                    _workerThread.IsBackground = true;
                    _workerThread.Start();
                }
            }
        }

        public static void StopServer()
        {
            lock (_sync)
            {
                _running = false;
                if (_idleHooked)
                {
                    try { Application.Idle -= OnAutoCadIdle; } catch { }
                    _idleHooked = false;
                }
                if (_listener != null)
                {
                    try { _listener.Stop(); _listener.Close(); } catch { }
                    _listener = null;
                }
            }
        }

        private static void OpenFramelessStudioApp(string url)
        {
            string[] edgeCandidates = new string[]
            {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe"
            };

            for (int i = 0; i < edgeCandidates.Length; i++)
            {
                if (File.Exists(edgeCandidates[i]))
                {
                    try
                    {
                        string profileDir = Path.Combine(Path.GetTempPath(), "NTT_BIM_3D_AppProfile");
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = edgeCandidates[i],
                            Arguments = string.Format("--app=\"{0}\" --window-size=1380,860 --user-data-dir=\"{1}\"", url, profileDir),
                            UseShellExecute = false
                        });
                        return;
                    }
                    catch { }
                }
            }

            // Fallback: mở bằng trình duyệt mặc định
            try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); } catch { }
        }

        private static void OnAutoCadIdle(object sender, EventArgs e)
        {
            MainThreadJob job;
            int guard = 0;
            while (guard < 8 && _jobs.TryDequeue(out job))
            {
                guard++;
                try
                {
                    job.Result = job.Work();
                }
                catch (Exception ex)
                {
                    job.Error = ex;
                }
                finally
                {
                    job.Done.Set();
                }
            }
        }

        private static object InvokeOnCadMainThread(Func<object> work, int timeoutMs)
        {
            MainThreadJob job = new MainThreadJob { Work = work };
            _jobs.Enqueue(job);

            // Đánh thức vòng lặp thông điệp AutoCAD để Idle chạy ngay (< 5ms) kể cả khi focus đang ở cửa sổ 3D!
            try
            {
                IntPtr hwnd = Application.MainWindow.Handle;
                if (hwnd != IntPtr.Zero) PostMessage(hwnd, 0x0000, IntPtr.Zero, IntPtr.Zero);
            }
            catch { }

            if (!job.Done.Wait(timeoutMs))
                throw new TimeoutException("AutoCAD đang bận lệnh khác — hãy nhấn ESC trong AutoCAD rồi thử lại.");
            if (job.Error != null) throw job.Error;
            return job.Result;
        }

        private static void ListenLoop()
        {
            while (_running && _listener != null)
            {
                HttpListenerContext ctx = null;
                try
                {
                    ctx = _listener.GetContext();
                }
                catch
                {
                    if (!_running) break;
                    continue;
                }

                ThreadPool.QueueUserWorkItem(delegate (object state)
                {
                    HandleRequest((HttpListenerContext)state);
                }, ctx);
            }
        }

        private static void HandleRequest(HttpListenerContext ctx)
        {
            try
            {
                string path = (ctx.Request.Url.AbsolutePath ?? "/").ToLowerInvariant();
                ctx.Response.Headers.Add("Cache-Control", "no-store, no-cache, must-revalidate");

                if (path == "/" || path == "/index.html")
                {
                    string html = Mep3DWebExportService.BuildStudioHtml("NTT BIM 3D MEP Studio", _cachedSceneJson, true);
                    WriteResponse(ctx, "text/html; charset=utf-8", html);
                    return;
                }

                if (path == "/api/scene")
                {
                    // Quét lại bản vẽ AutoCAD Live trên Main Thread (nếu bấm Làm mới Live)
                    bool forceRefresh = !string.IsNullOrEmpty(ctx.Request.QueryString["t"]);
                    if (forceRefresh || string.IsNullOrEmpty(_cachedSceneJson))
                    {
                        string freshJson = (string)InvokeOnCadMainThread(delegate ()
                        {
                            Mep3DSceneSettings curSettings = Views.TaiAiPaletteControl.ReadPublished3DSettings();
                            if (curSettings != null) _lastSettings = curSettings;
                            Mep3DSceneData sc = Mep3DExtractorService.ExtractSceneFromActiveDocument(_lastSettings, null);
                            sc.Clashes = Mep3DExtractorService.DetectClashes(sc);
                            return Mep3DWebExportService.BuildSceneJson(sc);
                        }, 8000);
                        _cachedSceneJson = freshJson;
                    }
                    WriteResponse(ctx, "application/json; charset=utf-8", _cachedSceneJson ?? "{}");
                    return;
                }

                if (path == "/api/zoom")
                {
                    string handle = ctx.Request.QueryString["handle"] ?? "";
                    bool ok = (bool)InvokeOnCadMainThread(delegate ()
                    {
                        return Mep3DExtractorService.ZoomToEntityByHandle(handle);
                    }, 4000);
                    WriteResponse(ctx, "application/json; charset=utf-8", ok ? "{\"ok\":true}" : "{\"ok\":false}");
                    return;
                }

                if (path == "/api/zoompt")
                {
                    double x, y, r = 900.0;
                    double.TryParse(ctx.Request.QueryString["x"], NumberStyles.Any, CultureInfo.InvariantCulture, out x);
                    double.TryParse(ctx.Request.QueryString["y"], NumberStyles.Any, CultureInfo.InvariantCulture, out y);
                    double parsedR;
                    if (double.TryParse(ctx.Request.QueryString["r"], NumberStyles.Any, CultureInfo.InvariantCulture, out parsedR) && parsedR > 200.0)
                        r = parsedR;
                    bool ok = (bool)InvokeOnCadMainThread(delegate ()
                    {
                        return Mep3DExtractorService.ZoomToPointInCad(x, y, r);
                    }, 4000);
                    WriteResponse(ctx, "application/json; charset=utf-8", ok ? "{\"ok\":true}" : "{\"ok\":false}");
                    return;
                }

                if (path == "/api/rotate")
                {
                    string handle = ctx.Request.QueryString["handle"] ?? "";
                    string part = ctx.Request.QueryString["part"] ?? "NORMAL";
                    double deg = 90.0;
                    double.TryParse(ctx.Request.QueryString["deg"], NumberStyles.Any, CultureInfo.InvariantCulture, out deg);
                    string msg = "";
                    bool ok = (bool)InvokeOnCadMainThread(delegate ()
                    {
                        return Mep3DExtractorService.RotateEntityInCad(handle, deg, part, out msg);
                    }, 5000);
                    WriteJsonResult(ctx, ok, msg);
                    return;
                }

                if (path == "/api/mount")
                {
                    string handle = ctx.Request.QueryString["handle"] ?? "";
                    string msg = "";
                    bool ok = (bool)InvokeOnCadMainThread(delegate ()
                    {
                        return Mep3DExtractorService.ToggleBlockWallMountInCad(handle, out msg);
                    }, 5000);
                    WriteJsonResult(ctx, ok, msg);
                    return;
                }

                if (path == "/api/elevation")
                {
                    string handle = ctx.Request.QueryString["handle"] ?? "";
                    string elevRaw = ctx.Request.QueryString["elev"] ?? "";
                    double elMm;
                    if (!Mep3DExtractorService.TryParseElevationMm(elevRaw, out elMm))
                    {
                        WriteJsonResult(ctx, false, "Định dạng cao độ chưa hợp lệ (VD: +3.20m).");
                        return;
                    }
                    string msg = "";
                    bool ok = (bool)InvokeOnCadMainThread(delegate ()
                    {
                        return Mep3DExtractorService.UpdateEntityElevationInCad(handle, elMm, out msg);
                    }, 5000);
                    WriteJsonResult(ctx, ok, msg);
                    return;
                }

                ctx.Response.StatusCode = 404;
                WriteResponse(ctx, "text/plain; charset=utf-8", "Not Found");
            }
            catch (Exception ex)
            {
                try
                {
                    ctx.Response.StatusCode = 500;
                    WriteJsonResult(ctx, false, ex.Message);
                }
                catch { }
            }
        }

        private static void WriteJsonResult(HttpListenerContext ctx, bool ok, string msg)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["ok"] = ok;
            d["msg"] = msg ?? "";
            WriteResponse(ctx, "application/json; charset=utf-8", ser.Serialize(d));
        }

        private static void WriteResponse(HttpListenerContext ctx, string contentType, string body)
        {
            byte[] buf = Encoding.UTF8.GetBytes(body ?? "");
            ctx.Response.ContentType = contentType;
            ctx.Response.ContentLength64 = buf.Length;
            using (Stream os = ctx.Response.OutputStream)
            {
                os.Write(buf, 0, buf.Length);
            }
        }
    }
}
