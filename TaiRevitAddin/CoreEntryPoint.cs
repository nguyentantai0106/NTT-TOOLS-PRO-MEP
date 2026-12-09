using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using TaiRevitAddin.Engines;
using TaiRevitAddin.UI;

namespace TaiRevitAddin
{
    /// <summary>
    /// Điểm vào Hot-Reloadable của TaiRevitCore.dll.
    /// Host Shell (TaiRevitAddin.dll) gọi qua Reflection để không bao giờ bị lock file DLL khi build lại!
    /// </summary>
    public static class CoreEntryPoint
    {
        public static string VersionTag => $"v{DateTime.Now:HH:mm:ss} (Hot-Reload Core)";

        /// <summary>
        /// Tạo mới WPF UserControl Thanh Bên để gắn nóng vào DockablePane hoặc Cửa sổ nổi.
        /// </summary>
        public static FrameworkElement CreateSidePaletteView(
            Func<Func<UIApplication, object>, System.Threading.Tasks.Task<object>> runOnRevitAsync,
            Func<string> triggerHotReload,
            Func<bool> getIsAuthorized,
            Action<bool> setIsAuthorized,
            Func<List<string>> getRecentLogs)
        {
            return new NttRevitSidePalette(runOnRevitAsync, triggerHotReload, getIsAuthorized, setIsAuthorized, getRecentLogs);
        }

        /// <summary>
        /// Mở cửa sổ Thanh Bên nổi (Modeless) gắn sát mép trái Revit — dùng để khởi động nhanh KHÔNG CẦN TẮT REVIT!
        /// </summary>
        public static string LaunchFloatingQuickPalette(UIApplication app, Document doc, string args)
        {
            try
            {
                var dispatcher = new LocalQuickDispatcher();
                dispatcher.Initialize();

                var logBuffer = new List<string> { $"[{DateTime.Now:HH:mm:ss}] Khởi động nhanh thành công (Không cần tắt Revit!)" };
                bool localAuth = true;

                FrameworkElement content = CreateSidePaletteView(
                    work => dispatcher.RunAsync(work),
                    () => "Đang chạy chế độ Khởi Động Nhanh từ 1 file duy nhất TaiRevitAddin.dll!",
                    () => localAuth,
                    val => { localAuth = val; },
                    () => logBuffer.ToList()
                );

                var win = new Window
                {
                    Title = "NTT REVIT AI - Bộ Công Cụ (Khởi Động Nhanh)",
                    Content = content,
                    Width = 310,
                    Height = 760,
                    Left = 12,
                    Top = 145,
                    WindowStyle = WindowStyle.ToolWindow,
                    ResizeMode = ResizeMode.CanResize,
                    ShowInTaskbar = false,
                    Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 26, 35))
                };

                try
                {
                    var helper = new WindowInteropHelper(win);
                    helper.Owner = app.MainWindowHandle;
                }
                catch { }

                win.Show();
                return "Đã bật Thanh Công Cụ NTT REVIT AI nổi ngay bên mép trái Revit 2025 (KHÔNG cần tắt Revit)!";
            }
            catch (Exception ex)
            {
                return "Lỗi khởi động nhanh: " + ex.ToString();
            }
        }

        /// <summary>
        /// Thực thi toàn bộ 23 lệnh AI/MCP trên Revit Main UI Thread (luôn dùng bản Core mới nhất sau Hot-Reload!).
        /// </summary>
        public static string ExecuteActionJson(UIApplication app, string action, string argsJson)
        {
            UIDocument uidoc = app.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null)
                return JsonSerializer.Serialize(new { success = false, error = "Chưa có bản vẽ Revit (.rvt) nào đang mở." });

            string act = (action ?? "").Trim().ToLowerInvariant();
            using var jdoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson);
            JsonElement args = jdoc.RootElement;

            try
            {
                object res = act switch
                {
                    "get_project_info" => RevitInspectorEngine.GetProjectInfo(doc),
                    "get_selection" => RevitInspectorEngine.GetSelection(doc, uidoc),
                    "query_elements" => RevitInspectorEngine.QueryElements(doc, args),
                    "get_element_details" => RevitInspectorEngine.GetElementDetails(doc, args),
                    "list_types" => RevitInspectorEngine.ListTypes(doc, args),

                    "draw_cable_tray" => RevitMepDrawEngine.DrawCableTray(doc, args),
                    "draw_conduit" => RevitMepDrawEngine.DrawConduit(doc, args),
                    "draw_duct" => RevitMepDrawEngine.DrawDuct(doc, args),
                    "draw_pipe" => RevitMepDrawEngine.DrawPipe(doc, args),
                    "place_family" => RevitMepDrawEngine.PlaceFamily(doc, args),
                    "connect_mep" => RevitMepDrawEngine.ConnectMepElements(doc, args),

                    "select_elements" => RevitBatchEditEngine.SelectElements(doc, uidoc, args),
                    "set_parameter" => RevitBatchEditEngine.SetParameter(doc, uidoc, args),
                    "move_rotate_copy" => RevitBatchEditEngine.MoveRotateCopy(doc, uidoc, args),
                    "set_elevation" => RevitBatchEditEngine.SetElevation(doc, uidoc, args),
                    "change_type" => RevitBatchEditEngine.ChangeType(doc, uidoc, args),
                    "avoid_clash" => RevitBatchEditEngine.AvoidClashUpDown(doc, uidoc, args),
                    "delete_elements" => RevitBatchEditEngine.DeleteElements(doc, uidoc, args),

                    "auto_tag_view" => RevitDocsBoqEngine.AutoTagView(doc, args),
                    "create_view_or_sheet" => RevitDocsBoqEngine.CreateViewOrSheet(doc, args),
                    "export_boq" => RevitDocsBoqEngine.ExportBoqCsv(doc, args),

                    "quick_units_mm" => new { success = true, message = RevitQuickSetupEngine.SetProjectUnitsToMillimeters(doc) },
                    "quick_fix_view" => new { success = true, message = RevitQuickSetupEngine.FixActiveViewShowAllElectrical(doc) },
                    "quick_open_3d" => new { success = true, message = RevitQuickSetupEngine.OpenOrCreateElectrical3DView(uidoc) },
                    "quick_load_72_families" => new { success = true, message = RevitQuickSetupEngine.LoadAllVnElectricalFamilies(doc) },

                    _ => new { success = false, error = $"Action '{action}' không được hỗ trợ." }
                };

                return JsonSerializer.Serialize(res);
            }
            catch (Exception ex)
            {
                return JsonSerializer.Serialize(new { success = false, error = ex.Message });
            }
        }

        /// <summary>
        /// Thực thi lệnh Ribbon trực tiếp (nút trên Tab NTT REVIT AI gọi vào bản Core mới nhất).
        /// </summary>
        public static void ExecuteRibbonCommand(UIApplication uiApp, string commandKey)
        {
            UIDocument uidoc = uiApp.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null)
            {
                TaskDialog.Show("NTT REVIT AI", "Vui lòng mở 1 dự án Revit (.rvt) trước khi chạy lệnh.");
                return;
            }

            switch (commandKey)
            {
                case "QuickConnectMep":
                    {
                        var sel = uidoc.Selection.GetElementIds().ToList();
                        if (sel.Count < 2)
                        {
                            try
                            {
                                Reference r1 = uidoc.Selection.PickObject(ObjectType.Element, "Chọn đối tượng MEP thứ 1...");
                                Reference r2 = uidoc.Selection.PickObject(ObjectType.Element, "Chọn đối tượng MEP thứ 2...");
                                sel = new List<ElementId> { r1.ElementId, r2.ElementId };
                            }
                            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return; }
                        }
                        string res = ExecuteActionJson(uiApp, "connect_mep", JsonSerializer.Serialize(new { element_ids = sel.Select(x => x.Value).ToArray() }));
                        TaskDialog.Show("NTT REVIT AI - Đấu Nối MEP", res);
                        break;
                    }
                case "QuickAvoidClash":
                    {
                        if (uidoc.Selection.GetElementIds().Count == 0)
                        {
                            TaskDialog.Show("NTT REVIT AI", "Hãy chọn ít nhất 1 đoạn Ống/Máng trước khi bẻ né va chạm.");
                            return;
                        }
                        string res = ExecuteActionJson(uiApp, "avoid_clash", "{\"offset_mm\":350,\"span_mm\":1200,\"go_up\":true}");
                        TaskDialog.Show("NTT REVIT AI - Né Va Chạm 45°", res);
                        break;
                    }
                case "BatchElevation":
                    {
                        if (uidoc.Selection.GetElementIds().Count == 0)
                        {
                            TaskDialog.Show("NTT REVIT AI", "Hãy chọn các đối tượng cần đổi cao độ trước.");
                            return;
                        }
                        string input = Microsoft.VisualBasic.Interaction.InputBox("Nhập cao độ mới (mm):", "NTT REVIT AI - Đổi Cao Độ", "3000");
                        if (!double.TryParse(input, out double mm)) return;
                        string res = ExecuteActionJson(uiApp, "set_elevation", JsonSerializer.Serialize(new { elevation_mm = mm }));
                        TaskDialog.Show("NTT REVIT AI - Đổi Cao Độ", res);
                        break;
                    }
                case "AutoTagView":
                    {
                        string cat = Microsoft.VisualBasic.Interaction.InputBox("Nhập Category cần Auto Tag (Cable Trays, Conduits, Lighting Fixtures, Ducts, Pipes):", "NTT REVIT AI - Auto Tag", "Cable Trays");
                        if (string.IsNullOrWhiteSpace(cat)) return;
                        string res = ExecuteActionJson(uiApp, "auto_tag_view", JsonSerializer.Serialize(new { category = cat.Trim(), add_leader = true }));
                        TaskDialog.Show("NTT REVIT AI - Auto Tag", res);
                        break;
                    }
                case "ExportBoqCsv":
                    {
                        string res = ExecuteActionJson(uiApp, "export_boq", "{}");
                        TaskDialog.Show("NTT REVIT AI - Xuất Bảng BOQ", res);
                        break;
                    }
            }
        }

        private class LocalQuickDispatcher : IExternalEventHandler
        {
            private readonly System.Collections.Concurrent.ConcurrentQueue<(Func<UIApplication, object> Work, System.Threading.Tasks.TaskCompletionSource<object> Tcs)> _q = new();
            private ExternalEvent _ev;

            public void Initialize() => _ev = ExternalEvent.Create(this);

            public System.Threading.Tasks.Task<object> RunAsync(Func<UIApplication, object> work)
            {
                var tcs = new System.Threading.Tasks.TaskCompletionSource<object>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
                _q.Enqueue((work, tcs));
                _ev?.Raise();
                return tcs.Task;
            }

            public void Execute(UIApplication app)
            {
                while (_q.TryDequeue(out var item))
                {
                    try { item.Tcs.TrySetResult(item.Work(app)); }
                    catch (Exception ex) { item.Tcs.TrySetException(ex); }
                }
            }

            public string GetName() => "NTT_Revit_Quick_Palette_Dispatcher";
        }
    }
}
