using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading.Tasks;
using System.Windows;
using Autodesk.Revit.UI;
using TaiRevitAddin.Core;
using TaiRevitAddin.Services;

namespace TaiRevitAddin.Host
{
    internal class CollectibleCoreContext : AssemblyLoadContext
    {
        public CollectibleCoreContext(string name) : base(name, isCollectible: true) { }
        protected override Assembly Load(AssemblyName assemblyName) => null;
    }

    /// <summary>
    /// Trình quản lý Hot-Reload chuẩn .NET 8 (AssemblyLoadContext IsCollectible=true).
    /// Luôn đọc duy nhất 1 file TaiRevitAddin.dll trực tiếp vào RAM (File.ReadAllBytes) -> KHÔNG BAO GIỜ khóa file DLL,
    /// nạp nóng UI Thanh Bên + toàn bộ Engine xử lý chỉ trong 0.2 giây mà KHÔNG cần tắt Revit và KHÔNG tạo thêm file phụ!
    /// </summary>
    public class HotReloadManager
    {
        private static HotReloadManager _instance;
        public static HotReloadManager Instance => _instance ??= new HotReloadManager();

        private readonly object _lock = new object();
        private CollectibleCoreContext _currentCtx;
        private Assembly _coreAssembly;
        private Type _entryType;
        private RevitDispatcher _dispatcher;
        private DockableHostPanel _dockableHost;

        public int ReloadCount { get; private set; }
        public string LastLoadedPath { get; private set; } = "";
        public string LastLoadedTime { get; private set; } = "";

        public void Initialize(RevitDispatcher dispatcher, DockableHostPanel dockableHost)
        {
            _dispatcher = dispatcher;
            _dockableHost = dockableHost;
            Reload(out _);
        }

        public static string ResolveNewestCoreDll()
        {
            // Khóa chặt 1 file duy nhất: TaiRevitAddin.dll (ưu tiên bản mới nhất từ bin\Release để Hot-Reload không bị lock!)
            var candidates = new List<string>
            {
                @"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\TaiRevitAddin\bin\Release\net8.0-windows\TaiRevitAddin.dll",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk", "Revit", "Addins", "2025", "TaiRevitAddin.dll")
            };
            try
            {
                string hostLoc = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(hostLoc))
                    candidates.Add(hostLoc);
            }
            catch { }

            string best = candidates
                .Where(File.Exists)
                .OrderByDescending(p => File.GetLastWriteTimeUtc(p))
                .FirstOrDefault();

            return best ?? candidates.First();
        }

        public bool Reload(out string message)
        {
            lock (_lock)
            {
                string dllPath = ResolveNewestCoreDll();
                if (!File.Exists(dllPath))
                {
                    message = $"Không tìm thấy file TaiRevitAddin.dll tại: {dllPath}";
                    return false;
                }

                try
                {
                    byte[] dllBytes = File.ReadAllBytes(dllPath);
                    var newCtx = new CollectibleCoreContext($"TaiRevitAddin_HR_{DateTime.Now:HHmmssfff}");
                    using var ms = new MemoryStream(dllBytes);
                    Assembly newAsm = newCtx.LoadFromStream(ms);
                    Type newEntry = newAsm.GetType("TaiRevitAddin.CoreEntryPoint");
                    if (newEntry == null)
                    {
                        newCtx.Unload();
                        message = "TaiRevitAddin.dll không chứa lớp CoreEntryPoint hợp lệ.";
                        return false;
                    }

                    var oldCtx = _currentCtx;
                    _currentCtx = newCtx;
                    _coreAssembly = newAsm;
                    _entryType = newEntry;
                    ReloadCount++;
                    LastLoadedPath = dllPath;
                    LastLoadedTime = DateTime.Now.ToString("HH:mm:ss");

                    // Hoán đổi UI Thanh Bên trực tiếp không cần khởi động lại Revit
                    SwapDockableSidePaletteUi();

                    if (oldCtx != null)
                    {
                        try { oldCtx.Unload(); } catch { }
                    }

                    RevitMcpBridgeServer.Instance.AddLog("HOT_RELOAD", "OK", $"Lần #{ReloadCount} ({LastLoadedTime}) <- {Path.GetFileName(dllPath)}");
                    message = $"⚡ Hot-Reload #{ReloadCount} thành công lúc {LastLoadedTime}! Toàn bộ giao diện & công cụ đã được cập nhật mới mà KHÔNG cần tắt Revit.";
                    return true;
                }
                catch (Exception ex)
                {
                    RevitMcpBridgeServer.Instance.AddLog("HOT_RELOAD", "ERROR", ex.Message);
                    message = "Lỗi Hot-Reload: " + ex.Message;
                    return false;
                }
            }
        }

        public void SwapDockableSidePaletteUi()
        {
            if (_dockableHost == null || _entryType == null) return;
            try
            {
                _dockableHost.Dispatcher.Invoke(() =>
                {
                    MethodInfo mi = _entryType.GetMethod("CreateSidePaletteView", BindingFlags.Public | BindingFlags.Static);
                    if (mi == null) return;

                    Func<Func<UIApplication, object>, Task<object>> runAsync = work => _dispatcher.RunOnRevitThreadAsync(work);
                    Func<string> doReload = () =>
                    {
                        Reload(out string msg);
                        return msg;
                    };
                    Func<bool> getAuth = () => RevitMcpBridgeServer.Instance.IsAuthorized;
                    Action<bool> setAuth = v => RevitMcpBridgeServer.Instance.SetAuthorized(v, "Bật/Tắt từ Thanh Bên");
                    Func<List<string>> getLogs = () => RevitMcpBridgeServer.Instance
                        .GetRecentLogs()
                        .Select(l => $"[{l.Time}] {l.Action} ({l.Status})")
                        .ToList();

                    if (mi.Invoke(null, new object[] { runAsync, doReload, getAuth, setAuth, getLogs }) is FrameworkElement newView)
                    {
                        _dockableHost.SetInnerContent(newView);
                    }
                });
            }
            catch { }
        }

        public string ExecuteActionJson(UIApplication app, string action, string argsJson)
        {
            if (_entryType == null)
                Reload(out _);
            if (_entryType == null)
                return "{\"success\":false,\"error\":\"TaiRevitAddin.dll chưa được nạp.\"}";

            MethodInfo mi = _entryType.GetMethod("ExecuteActionJson", BindingFlags.Public | BindingFlags.Static);
            if (mi == null)
                return "{\"success\":false,\"error\":\"Không tìm thấy ExecuteActionJson trong TaiRevitAddin.dll.\"}";

            object res = mi.Invoke(null, new object[] { app, action, argsJson ?? "{}" });
            return res?.ToString() ?? "{\"success\":true}";
        }

        public void ExecuteRibbonCommand(UIApplication app, string commandKey)
        {
            if (_entryType == null)
                Reload(out _);
            if (_entryType == null)
            {
                TaskDialog.Show("NTT REVIT AI", "Chưa tìm thấy TaiRevitAddin.dll. Hãy chạy Hot Reload hoặc kiểm tra file cài đặt.");
                return;
            }

            MethodInfo mi = _entryType.GetMethod("ExecuteRibbonCommand", BindingFlags.Public | BindingFlags.Static);
            mi?.Invoke(null, new object[] { app, commandKey });
        }
    }
}
