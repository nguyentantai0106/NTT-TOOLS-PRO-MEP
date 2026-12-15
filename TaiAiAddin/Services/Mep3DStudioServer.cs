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
using Autodesk.AutoCAD.Geometry;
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

                if (path == "/api/move")
                {
                    string handle = ctx.Request.QueryString["handle"] ?? "";
                    double dx = 0.0, dy = 0.0, dz = 0.0, baseEl = 3200.0;
                    double.TryParse(ctx.Request.QueryString["dx"], NumberStyles.Any, CultureInfo.InvariantCulture, out dx);
                    double.TryParse(ctx.Request.QueryString["dy"], NumberStyles.Any, CultureInfo.InvariantCulture, out dy);
                    double.TryParse(ctx.Request.QueryString["dz"], NumberStyles.Any, CultureInfo.InvariantCulture, out dz);
                    double.TryParse(ctx.Request.QueryString["baseEl"], NumberStyles.Any, CultureInfo.InvariantCulture, out baseEl);
                    string msg = "";
                    bool ok = (bool)InvokeOnCadMainThread(delegate ()
                    {
                        return Mep3DExtractorService.MoveEntityInCad(handle, dx, dy, dz, baseEl, out msg);
                    }, 5000);
                    WriteJsonResult(ctx, ok, msg);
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

                if (path == "/api/delete")
                {
                    string handle = ctx.Request.QueryString["handle"] ?? "";
                    string msg = "";
                    bool ok = (bool)InvokeOnCadMainThread(delegate ()
                    {
                        return Mep3DExtractorService.DeleteEntityInCad(handle, out msg);
                    }, 5000);
                    WriteJsonResult(ctx, ok, msg);
                    return;
                }

                if (path == "/api/undo")
                {
                    string msg = "";
                    bool ok = (bool)InvokeOnCadMainThread(delegate ()
                    {
                        return Mep3DExtractorService.UndoInCad(out msg);
                    }, 4000);
                    WriteJsonResult(ctx, ok, msg);
                    return;
                }

                if (path == "/api/redo")
                {
                    string msg = "";
                    bool ok = (bool)InvokeOnCadMainThread(delegate ()
                    {
                        return Mep3DExtractorService.RedoInCad(out msg);
                    }, 4000);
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

                if (path == "/api/draw_tmc")
                {
                    string body = "";
                    using (StreamReader sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        body = sr.ReadToEnd();

                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> payload = ser.Deserialize<Dictionary<string, object>>(body);
                    if (payload == null || !payload.ContainsKey("pts"))
                    {
                        WriteJsonResult(ctx, false, "Thiếu danh sách điểm vẽ TMC.");
                        return;
                    }

                    string typeStr = payload.ContainsKey("type") && payload["type"] != null ? payload["type"].ToString() : "Trunking";
                    double wMm = payload.ContainsKey("w") ? Convert.ToDouble(payload["w"], CultureInfo.InvariantCulture) : 300.0;
                    double hMm = payload.ContainsKey("h") ? Convert.ToDouble(payload["h"], CultureInfo.InvariantCulture) : 100.0;
                    double vRotDeg = payload.ContainsKey("vRotDeg") ? Convert.ToDouble(payload["vRotDeg"], CultureInfo.InvariantCulture) : 0.0;
                    double rollDeg = payload.ContainsKey("rollDeg") ? Convert.ToDouble(payload["rollDeg"], CultureInfo.InvariantCulture) : 0.0;

                    List<Point3d> pts3d = new List<Point3d>();
                    System.Collections.IEnumerable rawPts = payload["pts"] as System.Collections.IEnumerable;
                    if (rawPts != null)
                    {
                        foreach (object item in rawPts)
                        {
                            Dictionary<string, object> pd = item as Dictionary<string, object>;
                            if (pd == null) continue;
                            double px = pd.ContainsKey("x") ? Convert.ToDouble(pd["x"], CultureInfo.InvariantCulture) : 0.0;
                            double py = pd.ContainsKey("y") ? Convert.ToDouble(pd["y"], CultureInfo.InvariantCulture) : 0.0;
                            double pz = pd.ContainsKey("z") ? Convert.ToDouble(pd["z"], CultureInfo.InvariantCulture) : 3200.0;
                            pts3d.Add(new Point3d(px, py, pz));
                        }
                    }

                    if (pts3d.Count < 2)
                    {
                        WriteJsonResult(ctx, false, "Cần ít nhất 2 điểm để vẽ tuyến TMC.");
                        return;
                    }

                    CableTrayType tType = CableTrayType.Trunking;
                    if (string.Equals(typeStr, "Ladder", StringComparison.OrdinalIgnoreCase)) tType = CableTrayType.Ladder;
                    else if (string.Equals(typeStr, "Perforated", StringComparison.OrdinalIgnoreCase) || string.Equals(typeStr, "Tray", StringComparison.OrdinalIgnoreCase)) tType = CableTrayType.Tray;

                    CableTrayParams curTmc = CableTrayService.GetCurrentTmcSettings();
                    CableTrayParams baseP = curTmc != null
                        ? new CableTrayParams
                        {
                            Type = tType,
                            WidthMm = Math.Max(50.0, wMm),
                            HeightMm = Math.Max(40.0, hMm),
                            ThicknessMm = curTmc.ThicknessMm,
                            SupportSpacingM = curTmc.SupportSpacingM,
                            BendRadiusMm = curTmc.BendRadiusMm,
                            InsertSupports = curTmc.InsertSupports,
                            AddAnnotations = false,
                            RungSpacingMm = curTmc.RungSpacingMm,
                            StandardLengthM = curTmc.StandardLengthM,
                            TextHeightMm = curTmc.TextHeightMm,
                            Material = curTmc.Material,
                            StdColorHex = curTmc.StdColorHex,
                            ElbowStyle = curTmc.ElbowStyle,
                            JunctionStyle = curTmc.JunctionStyle,
                            RiserStyle = curTmc.RiserStyle,
                            HasExplicitFittingStyle = curTmc.HasExplicitFittingStyle
                        }
                        : new CableTrayParams
                        {
                            Type = tType,
                            WidthMm = Math.Max(50.0, wMm),
                            HeightMm = Math.Max(40.0, hMm),
                            ThicknessMm = 1.5,
                            SupportSpacingM = 1.5,
                            BendRadiusMm = 300.0,
                            InsertSupports = true,
                            AddAnnotations = false,
                            RungSpacingMm = 250.0,
                            StandardLengthM = 2.5,
                            TextHeightMm = 200.0
                        };

                    // Áp dụng các tùy chọn đồng bộ 2 chiều từ thanh Vẽ TMC 3D (nếu có gửi lên)
                    if (payload.ContainsKey("insertSupports") && payload["insertSupports"] != null)
                        baseP.InsertSupports = Convert.ToBoolean(payload["insertSupports"], CultureInfo.InvariantCulture);
                    if (payload.ContainsKey("supportSpacingM") && payload["supportSpacingM"] != null)
                        baseP.SupportSpacingM = Math.Max(0.5, Convert.ToDouble(payload["supportSpacingM"], CultureInfo.InvariantCulture));
                    if (payload.ContainsKey("material") && payload["material"] != null)
                    {
                        int matInt = Convert.ToInt32(payload["material"], CultureInfo.InvariantCulture);
                        if (matInt >= 0 && matInt <= 2) baseP.Material = (CableTrayMaterial)matInt;
                    }
                    if (payload.ContainsKey("fittingStyle") && payload["fittingStyle"] != null)
                    {
                        int stInt = Convert.ToInt32(payload["fittingStyle"], CultureInfo.InvariantCulture);
                        if (stInt == 1) { baseP.RiserStyle = TmcRiserStyle.Square90; baseP.ElbowStyle = TmcElbowStyle.Square; baseP.JunctionStyle = TmcJunctionStyle.Square90; }
                        else if (stInt == 2) { baseP.RiserStyle = TmcRiserStyle.Curved; baseP.ElbowStyle = TmcElbowStyle.Curved; baseP.JunctionStyle = TmcJunctionStyle.Bevel45; }
                        else { baseP.RiserStyle = TmcRiserStyle.Miter45; baseP.ElbowStyle = TmcElbowStyle.MiterBoth; baseP.JunctionStyle = TmcJunctionStyle.Bevel45; }
                        baseP.HasExplicitFittingStyle = true;
                    }

                    // Lưu ngược về Add-in Palette (đồng bộ 2 chiều live)
                    baseP.ElevationText = (pts3d[0].Z >= 0 ? "+" : "") + (pts3d[0].Z / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + "m";
                    CableTrayService.SaveCurrentTmcSettings(baseP, true);

                    string msg = "";
                    int created = 0;
                    bool ok = (bool)InvokeOnCadMainThread(delegate ()
                    {
                        Document doc = Application.DocumentManager.MdiActiveDocument;
                        if (doc == null) { msg = "Chưa có bản vẽ AutoCAD nào đang mở."; return false; }
                        using (DocumentLock dl = doc.LockDocument())
                        {
                            bool res = CableTrayService.RouteCableTray3DFromStudio(doc, pts3d, baseP, out created, out msg, vRotDeg, rollDeg);
                            try { doc.Editor.UpdateScreen(); } catch { }
                            return res;
                        }
                    }, 15000);

                    WriteJsonResult(ctx, ok, msg);
                    return;
                }

                if (path == "/api/sync_tmc_settings")
                {
                    string body = "";
                    using (StreamReader sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        body = sr.ReadToEnd();
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> payload = ser.Deserialize<Dictionary<string, object>>(body);
                    if (payload != null)
                    {
                        CableTrayParams pSync = CableTrayService.GetCurrentTmcSettings() ?? new CableTrayParams();
                        if (payload.ContainsKey("type") && payload["type"] != null)
                        {
                            string ts = payload["type"].ToString();
                            if (string.Equals(ts, "Ladder", StringComparison.OrdinalIgnoreCase)) pSync.Type = CableTrayType.Ladder;
                            else if (string.Equals(ts, "Tray", StringComparison.OrdinalIgnoreCase) || string.Equals(ts, "Perforated", StringComparison.OrdinalIgnoreCase)) pSync.Type = CableTrayType.Tray;
                            else pSync.Type = CableTrayType.Trunking;
                        }
                        if (payload.ContainsKey("w") && payload["w"] != null)
                            pSync.WidthMm = Math.Max(50.0, Convert.ToDouble(payload["w"], CultureInfo.InvariantCulture));
                        if (payload.ContainsKey("h") && payload["h"] != null)
                            pSync.HeightMm = Math.Max(40.0, Convert.ToDouble(payload["h"], CultureInfo.InvariantCulture));
                        if (payload.ContainsKey("elMm") && payload["elMm"] != null)
                        {
                            double elM = Convert.ToDouble(payload["elMm"], CultureInfo.InvariantCulture) / 1000.0;
                            pSync.ElevationText = (elM >= 0 ? "+" : "") + elM.ToString("0.00", CultureInfo.InvariantCulture) + "m";
                        }
                        if (payload.ContainsKey("insertSupports") && payload["insertSupports"] != null)
                            pSync.InsertSupports = Convert.ToBoolean(payload["insertSupports"], CultureInfo.InvariantCulture);
                        if (payload.ContainsKey("supportSpacingM") && payload["supportSpacingM"] != null)
                            pSync.SupportSpacingM = Math.Max(0.5, Convert.ToDouble(payload["supportSpacingM"], CultureInfo.InvariantCulture));
                        if (payload.ContainsKey("material") && payload["material"] != null)
                        {
                            int matInt = Convert.ToInt32(payload["material"], CultureInfo.InvariantCulture);
                            if (matInt >= 0 && matInt <= 2) pSync.Material = (CableTrayMaterial)matInt;
                        }
                        if (payload.ContainsKey("fittingStyle") && payload["fittingStyle"] != null)
                        {
                            int stInt = Convert.ToInt32(payload["fittingStyle"], CultureInfo.InvariantCulture);
                            if (stInt == 1) { pSync.RiserStyle = TmcRiserStyle.Square90; pSync.ElbowStyle = TmcElbowStyle.Square; pSync.JunctionStyle = TmcJunctionStyle.Square90; }
                            else if (stInt == 2) { pSync.RiserStyle = TmcRiserStyle.Curved; pSync.ElbowStyle = TmcElbowStyle.Curved; pSync.JunctionStyle = TmcJunctionStyle.Bevel45; }
                            else { pSync.RiserStyle = TmcRiserStyle.Miter45; pSync.ElbowStyle = TmcElbowStyle.MiterBoth; pSync.JunctionStyle = TmcJunctionStyle.Bevel45; }
                            pSync.HasExplicitFittingStyle = true;
                        }
                        CableTrayService.SaveCurrentTmcSettings(pSync, true);
                    }
                    WriteJsonResult(ctx, true, "Đã đồng bộ cài đặt TMC về Add-in.");
                    return;
                }

                if (path == "/api/connect_wall_trays")
                {
                    string body = "";
                    using (StreamReader sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        body = sr.ReadToEnd();
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> payload = ser.Deserialize<Dictionary<string, object>>(body);
                    string h1 = payload != null && payload.ContainsKey("h1") && payload["h1"] != null ? payload["h1"].ToString() : "";
                    string h2 = payload != null && payload.ContainsKey("h2") && payload["h2"] != null ? payload["h2"].ToString() : "";

                    string msg = "";
                    bool ok = (bool)InvokeOnCadMainThread(delegate ()
                    {
                        Document doc = Application.DocumentManager.MdiActiveDocument;
                        if (doc == null) { msg = "Chưa có bản vẽ AutoCAD nào đang mở."; return false; }
                        using (DocumentLock dl = doc.LockDocument())
                        {
                            bool res = CableTrayService.ConnectWallTraysFromStudio(doc, h1, h2, out msg);
                            try { doc.Editor.UpdateScreen(); } catch { }
                            return res;
                        }
                    }, 10000);
                    WriteJsonResult(ctx, ok, msg);
                    return;
                }

                if (path == "/api/draw_duct")
                {
                    string body = "";
                    using (StreamReader sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        body = sr.ReadToEnd();

                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> payload = ser.Deserialize<Dictionary<string, object>>(body);
                    if (payload == null || !payload.ContainsKey("pts"))
                    {
                        WriteJsonResult(ctx, false, "Thiếu danh sách điểm vẽ Ống gió.");
                        return;
                    }

                    string kindStr = payload.ContainsKey("kind") && payload["kind"] != null ? payload["kind"].ToString() : "Rect";
                    string sysStr = payload.ContainsKey("sys") && payload["sys"] != null ? payload["sys"].ToString() : "SA";
                    string elbowStyleStr = payload.ContainsKey("elbowStyle") && payload["elbowStyle"] != null ? payload["elbowStyle"].ToString() : "Radius";
                    double wMm = payload.ContainsKey("w") ? Convert.ToDouble(payload["w"], CultureInfo.InvariantCulture) : 400.0;
                    double hMm = payload.ContainsKey("h") ? Convert.ToDouble(payload["h"], CultureInfo.InvariantCulture) : 250.0;
                    double dMm = payload.ContainsKey("d") ? Convert.ToDouble(payload["d"], CultureInfo.InvariantCulture) : 200.0;

                    List<Point3d> pts3d = new List<Point3d>();
                    System.Collections.IEnumerable rawPts = payload["pts"] as System.Collections.IEnumerable;
                    if (rawPts != null)
                    {
                        foreach (object item in rawPts)
                        {
                            Dictionary<string, object> pd = item as Dictionary<string, object>;
                            if (pd == null) continue;
                            double px = pd.ContainsKey("x") ? Convert.ToDouble(pd["x"], CultureInfo.InvariantCulture) : 0.0;
                            double py = pd.ContainsKey("y") ? Convert.ToDouble(pd["y"], CultureInfo.InvariantCulture) : 0.0;
                            double pz = pd.ContainsKey("z") ? Convert.ToDouble(pd["z"], CultureInfo.InvariantCulture) : 3000.0;
                            pts3d.Add(new Point3d(px, py, pz));
                        }
                    }

                    if (pts3d.Count < 2)
                    {
                        WriteJsonResult(ctx, false, "Cần ít nhất 2 điểm để vẽ tuyến Ống gió.");
                        return;
                    }

                    string msg = "";
                    bool ok = (bool)InvokeOnCadMainThread(delegate ()
                    {
                        return DuctDrawingService.RouteDuct3DFromStudio(pts3d, kindStr, sysStr, wMm, hMm, dMm, out msg, elbowStyleStr);
                    }, 15000);
                    WriteJsonResult(ctx, ok, msg);
                    return;
                }

                if (path == "/api/draw_conduit")
                {
                    string body = "";
                    using (StreamReader sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        body = sr.ReadToEnd();

                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> payload = ser.Deserialize<Dictionary<string, object>>(body);
                    if (payload == null || !payload.ContainsKey("pts"))
                    {
                        WriteJsonResult(ctx, false, "Thiếu danh sách điểm vẽ Ống điện.");
                        return;
                    }

                    string typeStr = payload.ContainsKey("type") && payload["type"] != null ? payload["type"].ToString() : "PvcRigid";
                    int dMm = payload.ContainsKey("d") ? Convert.ToInt32(payload["d"], CultureInfo.InvariantCulture) : 20;

                    List<Point3d> pts3d = new List<Point3d>();
                    System.Collections.IEnumerable rawPts = payload["pts"] as System.Collections.IEnumerable;
                    if (rawPts != null)
                    {
                        foreach (object item in rawPts)
                        {
                            Dictionary<string, object> pd = item as Dictionary<string, object>;
                            if (pd == null) continue;
                            double px = pd.ContainsKey("x") ? Convert.ToDouble(pd["x"], CultureInfo.InvariantCulture) : 0.0;
                            double py = pd.ContainsKey("y") ? Convert.ToDouble(pd["y"], CultureInfo.InvariantCulture) : 0.0;
                            double pz = pd.ContainsKey("z") ? Convert.ToDouble(pd["z"], CultureInfo.InvariantCulture) : 3200.0;
                            pts3d.Add(new Point3d(px, py, pz));
                        }
                    }

                    if (pts3d.Count < 2)
                    {
                        WriteJsonResult(ctx, false, "Cần ít nhất 2 điểm để vẽ tuyến Ống điện.");
                        return;
                    }

                    string msg = "";
                    bool ok = (bool)InvokeOnCadMainThread(delegate ()
                    {
                        return ConduitService.RouteConduit3DFromStudio(pts3d, typeStr, dMm, out msg);
                    }, 15000);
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
