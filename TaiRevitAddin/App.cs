using System;
using System.Reflection;
using Autodesk.Revit.UI;
using TaiRevitAddin.Core;
using TaiRevitAddin.Host;
using TaiRevitAddin.Services;

namespace TaiRevitAddin
{
    /// <summary>
    /// Host Shell cố định cho NTT REVIT AI (TaiRevitAddin.dll).
    /// Tải 1 lần duy nhất khi mở Revit -> Toàn bộ Thanh Bên & Công cụ (TaiRevitCore.dll)
    /// được nạp nóng qua Hot-Reload (AssemblyLoadContext) mà KHÔNG BAO GIỜ cần tắt Revit!
    /// </summary>
    public class App : IExternalApplication
    {
        private RevitDispatcher _dispatcher;
        private PushButton _btnToggleBridge;
        private DockableHostPanel _dockableHost;

        public Result OnStartup(UIControlledApplication application)
        {
            string asmPath = Assembly.GetExecutingAssembly().Location;
            try
            {
                // 1. Khởi chạy AI MCP Bridge độc lập trên Port 5006
                _dispatcher = new RevitDispatcher();
                _dispatcher.Initialize();
                RevitMcpBridgeServer.Instance.Initialize(_dispatcher);
                RevitMcpBridgeServer.Instance.Start(RevitMcpBridgeServer.DEFAULT_PORT);
                RevitMcpBridgeServer.Instance.OnAuthChanged += UpdateToggleButtonVisual;

                // 2. Đăng ký Vỏ Thanh Bên Dockable + Nạp nóng TaiRevitCore.dll lần đầu
                try
                {
                    _dockableHost = new DockableHostPanel();
                    application.RegisterDockablePane(DockableHostPanel.PaneId, "NTT REVIT AI - Bộ Công Cụ", _dockableHost);
                }
                catch { }
                HotReloadManager.Instance.Initialize(_dispatcher, _dockableHost);

                // 3. Đăng ký Tab Ribbon độc lập: NTT REVIT AI
                const string TAB_NAME = "NTT REVIT AI";
                try { application.CreateRibbonTab(TAB_NAME); } catch { }

                // Panel 1: Hot-Reload & AI Bridge (Port 5006)
                RibbonPanel pBridge = application.CreateRibbonPanel(TAB_NAME, "Hot-Reload & AI Bridge");
                AddBtn(pBridge, "HotReloadCore", "⚡ Hot Reload\n(Không Tắt Revit)", asmPath,
                    "TaiRevitAddin.Commands.CmdHotReloadCore", "HOT", "BOQ",
                    "Nạp nóng toàn bộ giao diện & tính năng mới từ TaiRevitCore.dll ngay lập tức mà KHÔNG cần tắt Revit!");
                AddBtn(pBridge, "ToggleSidePalette", "Thanh Bên\nNTT Tools", asmPath,
                    "TaiRevitAddin.Commands.CmdToggleSidePalette", "TAB", "BRIDGE",
                    "Bật / Ẩn Thanh Công Cụ Dockable bên mép trái (giống Palette AutoCAD).");
                _btnToggleBridge = AddBtn(pBridge, "ToggleRevitAiBridge", "AI Bridge\nĐANG BẬT", asmPath,
                    "TaiRevitAddin.Commands.CmdToggleAiBridge", "ON", "ON",
                    "Bật / Khóa nhanh quyền AI điều khiển trực tiếp bản vẽ Revit (Port 5006).");
                AddBtn(pBridge, "ShowAiDashboard", "Nhật Ký\n& Trạng Thái", asmPath,
                    "TaiRevitAddin.Commands.CmdShowAiDashboard", "LOG", "BRIDGE",
                    "Xem trạng thái kết nối MCP, số lần Hot-Reload và lịch sử lệnh AI.");

                // Panel 2: Vẽ & Đấu Nối MEP
                RibbonPanel pMep = application.CreateRibbonPanel(TAB_NAME, "Vẽ & Đấu Nối MEP");
                AddBtn(pMep, "QuickConnectMep", "Đấu Nối MEP\nCo / Tê", asmPath,
                    "TaiRevitAddin.Commands.CmdQuickConnectMep", "FIT", "MEP",
                    "Chọn 2 hoặc 3 tuyến MEP (Thang máng cáp, Ống điện, Ống gió, Ống nước) để tự động nối Co/Tê.");

                // Panel 3: Chỉnh Sửa Hàng Loạt
                RibbonPanel pEdit = application.CreateRibbonPanel(TAB_NAME, "Chỉnh Sửa Hàng Loạt");
                AddBtn(pEdit, "QuickAvoidClash", "Né Va Chạm\nUp/Down 45°", asmPath,
                    "TaiRevitAddin.Commands.CmdQuickAvoidClash", "45°", "EDIT",
                    "Tự động bẻ né va chạm góc 45° lên/xuống cho các tuyến ống/máng đang chọn.");
                AddBtn(pEdit, "BatchElevation", "Đổi Cao Độ\nHàng Loạt", asmPath,
                    "TaiRevitAddin.Commands.CmdBatchElevation", "ELV", "EDIT",
                    "Cập nhật nhanh cao độ (mm) cho toàn bộ nhóm đối tượng đang chọn.");

                // Panel 4: Hồ Sơ & BOQ
                RibbonPanel pDocs = application.CreateRibbonPanel(TAB_NAME, "Hồ Sơ & BOQ");
                AddBtn(pDocs, "AutoTagView", "Auto Tag\nTheo View", asmPath,
                    "TaiRevitAddin.Commands.CmdAutoTagView", "TAG", "BOQ",
                    "Tự động gắn Tag hàng loạt cho hạng mục MEP trong View 2D hiện hành.");
                AddBtn(pDocs, "ExportBoqCsv", "Xuất Bảng\nBOQ (Excel)", asmPath,
                    "TaiRevitAddin.Commands.CmdExportBoqCsv", "BOQ", "BOQ",
                    "Bóc tách toàn bộ khối lượng MEP ra file CSV mở thẳng Excel.");

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("NTT REVIT AI - Lỗi Khởi Động", ex.Message);
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            try { RevitMcpBridgeServer.Instance.Stop(); } catch { }
            return Result.Succeeded;
        }

        private void UpdateToggleButtonVisual(bool isAuthorized)
        {
            try
            {
                if (_btnToggleBridge == null) return;
                _btnToggleBridge.ItemText = isAuthorized ? "AI Bridge\nĐANG BẬT" : "AI Bridge\nĐANG KHÓA";
                _btnToggleBridge.LargeImage = RibbonIconFactory.CreateIcon(isAuthorized ? "ON" : "OFF", isAuthorized ? "ON" : "OFF", 32);
                _btnToggleBridge.Image = RibbonIconFactory.CreateIcon(isAuthorized ? "ON" : "OFF", isAuthorized ? "ON" : "OFF", 16);
            }
            catch { }
        }

        private static PushButton AddBtn(RibbonPanel panel, string id, string text, string asmPath, string className, string glyph, string theme, string tooltip)
        {
            var data = new PushButtonData(id, text, asmPath, className)
            {
                LargeImage = RibbonIconFactory.CreateIcon(glyph, theme, 32),
                Image = RibbonIconFactory.CreateIcon(glyph, theme, 16),
                ToolTip = tooltip
            };
            return panel.AddItem(data) as PushButton;
        }
    }
}
