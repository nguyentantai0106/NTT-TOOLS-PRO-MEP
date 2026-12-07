using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaiRevitAddin.Core;
using TaiRevitAddin.Host;

namespace TaiRevitAddin.Services
{
    public class BridgeLogEntry
    {
        public string Time { get; set; }
        public string Action { get; set; }
        public string Status { get; set; }
        public string Detail { get; set; }
    }

    /// <summary>
    /// Cầu nối HTTP/MCP độc lập cho Revit 2025 (Port 5006) tích hợp Hot-Reload (/hotreload).
    /// Toàn bộ lệnh /action tự động định tuyến sang TaiRevitCore.dll bản mới nhất trong RAM!
    /// </summary>
    public class RevitMcpBridgeServer
    {
        public const int DEFAULT_PORT = 5006;
        private static RevitMcpBridgeServer _instance;
        public static RevitMcpBridgeServer Instance => _instance ??= new RevitMcpBridgeServer();

        private HttpListener _listener;
        private CancellationTokenSource _cts;
        private RevitDispatcher _dispatcher;

        public bool IsRunning { get; private set; }
        public bool IsAuthorized { get; private set; } = true;
        public int Port { get; private set; } = DEFAULT_PORT;
        public int CommandsProcessed { get; private set; }
        public string LastDocumentTitle { get; private set; } = "(Đang chờ lệnh đầu tiên)";

        private readonly ConcurrentQueue<BridgeLogEntry> _logs = new ConcurrentQueue<BridgeLogEntry>();
        public event Action<bool> OnAuthChanged;

        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            WriteIndented = false,
            PropertyNamingPolicy = null
        };

        public void Initialize(RevitDispatcher dispatcher)
        {
            _dispatcher = dispatcher;
        }

        public List<BridgeLogEntry> GetRecentLogs() => _logs.Reverse().Take(100).ToList();

        public void AddLog(string action, string status, string detail)
        {
            _logs.Enqueue(new BridgeLogEntry
            {
                Time = DateTime.Now.ToString("HH:mm:ss"),
                Action = action,
                Status = status,
                Detail = detail
            });
            while (_logs.Count > 200) _logs.TryDequeue(out _);
        }

        public void SetAuthorized(bool authorized, string reason = "")
        {
            IsAuthorized = authorized;
            AddLog(authorized ? "ACTIVATE" : "DEACTIVATE", authorized ? "MỞ KHÓA" : "ĐÃ KHÓA",
                string.IsNullOrEmpty(reason) ? (authorized ? "Đã bật quyền điều khiển AI" : "Đã khóa quyền điều khiển AI") : reason);
            try { OnAuthChanged?.Invoke(IsAuthorized); } catch { }
        }

        public bool Start(int port = DEFAULT_PORT)
        {
            if (IsRunning) return true;
            Port = port;
            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
                _listener.Prefixes.Add($"http://localhost:{Port}/");
                _listener.Start();
                _cts = new CancellationTokenSource();
                IsRunning = true;
                AddLog("SERVER", "ONLINE", $"NTT Revit AI Bridge (Hot-Reload) đang lắng nghe tại http://127.0.0.1:{Port}/");
                Task.Run(() => ListenLoop(_cts.Token));
                return true;
            }
            catch (Exception ex)
            {
                IsRunning = false;
                AddLog("SERVER", "ERROR", ex.Message);
                return false;
            }
        }

        public void Stop()
        {
            if (!IsRunning) return;
            try
            {
                _cts?.Cancel();
                _listener?.Stop();
                _listener?.Close();
            }
            catch { }
            finally
            {
                IsRunning = false;
                AddLog("SERVER", "STOPPED", "Đã dừng dịch vụ AI Bridge.");
            }
        }

        private async Task ListenLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested && _listener != null && _listener.IsListening)
            {
                try
                {
                    var ctx = await _listener.GetContextAsync();
                    _ = HandleContextAsync(ctx);
                }
                catch { if (token.IsCancellationRequested) break; }
            }
        }

        private async Task HandleContextAsync(HttpListenerContext ctx)
        {
            var req = ctx.Request;
            var resp = ctx.Response;
            resp.AddHeader("Access-Control-Allow-Origin", "*");
            resp.AddHeader("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
            resp.AddHeader("Access-Control-Allow-Headers", "Content-Type");

            if (req.HttpMethod == "OPTIONS")
            {
                resp.StatusCode = 200;
                resp.Close();
                return;
            }

            try
            {
                string path = (req.Url?.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
                if (string.IsNullOrEmpty(path)) path = "/";

                if (req.HttpMethod == "GET" && (path == "/" || path == "/status" || path == "/health"))
                {
                    var st = new
                    {
                        success = true,
                        addin = "TaiRevitAddin",
                        name = "NTT REVIT AI Bridge (Hot-Reload)",
                        version = "2.0.0",
                        port = Port,
                        isRunning = IsRunning,
                        isAuthorized = IsAuthorized,
                        commandsProcessed = CommandsProcessed,
                        hotReloadCount = HotReloadManager.Instance.ReloadCount,
                        lastReloadTime = HotReloadManager.Instance.LastLoadedTime,
                        lastDocument = LastDocumentTitle
                    };
                    await WriteJsonAsync(resp, 200, st);
                    return;
                }

                if (req.HttpMethod == "POST" && path == "/hotreload")
                {
                    bool ok = HotReloadManager.Instance.Reload(out string msg);
                    await WriteJsonAsync(resp, ok ? 200 : 500, new
                    {
                        success = ok,
                        reload_count = HotReloadManager.Instance.ReloadCount,
                        loaded_time = HotReloadManager.Instance.LastLoadedTime,
                        dll_path = HotReloadManager.Instance.LastLoadedPath,
                        message = msg
                    });
                    return;
                }

                if (req.HttpMethod == "POST" && path == "/activate")
                {
                    SetAuthorized(true, "Kích hoạt qua MCP Client");
                    await WriteJsonAsync(resp, 200, new { success = true, isAuthorized = true, message = "NTT Revit AI Bridge đã được KÍCH HOẠT trên Port " + Port });
                    return;
                }

                if (req.HttpMethod == "POST" && path == "/deactivate")
                {
                    SetAuthorized(false, "Tạm khóa qua MCP Client");
                    await WriteJsonAsync(resp, 200, new { success = true, isAuthorized = false, message = "NTT Revit AI Bridge đã được TẠM KHÓA." });
                    return;
                }

                if (req.HttpMethod == "POST" && (path == "/action" || path == "/mcp"))
                {
                    string body;
                    using (var reader = new StreamReader(req.InputStream, Encoding.UTF8))
                        body = await reader.ReadToEndAsync();

                    if (!IsAuthorized)
                    {
                        await WriteJsonAsync(resp, 403, new
                        {
                            success = false,
                            error = "NTT Revit AI Bridge đang ở trạng thái KHÓA. Hãy bấm 'Bật AI' trên Thanh Bên hoặc gọi revit_activate_server."
                        });
                        return;
                    }

                    string actionName = "";
                    string argsJson = "{}";

                    using (JsonDocument jdoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body))
                    {
                        JsonElement root = jdoc.RootElement;
                        actionName = RevitUnitUtils.GetJsonString(root, "action", "")
                                  ?? RevitUnitUtils.GetJsonString(root, "name", "");
                        if (RevitUnitUtils.TryGetJsonProp(root, "args", out var a1))
                            argsJson = a1.GetRawText();
                        else if (RevitUnitUtils.TryGetJsonProp(root, "arguments", out var a2))
                            argsJson = a2.GetRawText();
                        else
                            argsJson = root.GetRawText();
                    }

                    if (_dispatcher == null)
                    {
                        await WriteJsonAsync(resp, 503, new { success = false, error = "RevitDispatcher chưa sẵn sàng." });
                        return;
                    }

                    object rawJsonResult = await _dispatcher.RunOnRevitThreadAsync(uiApp =>
                    {
                        Document doc = uiApp.ActiveUIDocument?.Document;
                        if (doc != null) LastDocumentTitle = doc.Title;
                        CommandsProcessed++;
                        string outJson = HotReloadManager.Instance.ExecuteActionJson(uiApp, actionName, argsJson);
                        AddLog(actionName, "OK", $"Doc: {LastDocumentTitle}");
                        return outJson;
                    });

                    await WriteRawJsonAsync(resp, 200, rawJsonResult?.ToString() ?? "{\"success\":true}");
                    return;
                }

                await WriteJsonAsync(resp, 404, new { success = false, error = "Endpoint không tồn tại: " + path });
            }
            catch (Exception ex)
            {
                AddLog("ERROR", "FAIL", ex.Message);
                await WriteJsonAsync(resp, 500, new { success = false, error = ex.Message });
            }
        }

        private static async Task WriteJsonAsync(HttpListenerResponse resp, int statusCode, object payload)
        {
            await WriteRawJsonAsync(resp, statusCode, JsonSerializer.Serialize(payload, JsonOpts));
        }

        private static async Task WriteRawJsonAsync(HttpListenerResponse resp, int statusCode, string json)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json ?? "{}");
            resp.StatusCode = statusCode;
            resp.ContentType = "application/json; charset=utf-8";
            resp.ContentLength64 = bytes.Length;
            await resp.OutputStream.WriteAsync(bytes, 0, bytes.Length);
            resp.Close();
        }
    }
}
