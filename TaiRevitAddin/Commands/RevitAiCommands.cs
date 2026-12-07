using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaiRevitAddin.Host;
using TaiRevitAddin.Services;
using TaiRevitAddin.UI;

namespace TaiRevitAddin.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class CmdHotReloadCore : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            bool ok = HotReloadManager.Instance.Reload(out string msg);
            try
            {
                DockablePane pane = commandData.Application.GetDockablePane(DockableHostPanel.PaneId);
                if (pane != null && !pane.IsShown()) pane.Show();
            }
            catch { }

            TaskDialog.Show(ok ? "NTT REVIT AI - Hot Reload Thành Công" : "NTT REVIT AI - Lỗi Hot Reload", msg);
            return ok ? Result.Succeeded : Result.Failed;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdToggleSidePalette : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                DockablePane pane = commandData.Application.GetDockablePane(DockableHostPanel.PaneId);
                if (pane != null)
                {
                    if (pane.IsShown()) pane.Hide();
                    else pane.Show();
                }
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("NTT REVIT AI", "Không thể mở Thanh Bên Dockable: " + ex.Message);
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdToggleAiBridge : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var srv = RevitMcpBridgeServer.Instance;
            if (!srv.IsRunning) srv.Start();
            srv.SetAuthorized(!srv.IsAuthorized, "Bật/Tắt từ thanh Ribbon NTT REVIT AI");

            string stateText = srv.IsAuthorized
                ? $"ĐÃ BẬT AI BRIDGE (ONLINE — Port {srv.Port})\n\nAntigravity AI hiện có thể đọc, vẽ, sửa, tag, hot-reload và xuất BOQ trực tiếp trên bản vẽ Revit đang mở."
                : "ĐÃ TẠM KHÓA AI BRIDGE\n\nMọi lệnh điều khiển từ bên ngoài đang bị chặn để đảm bảo an toàn. Bấm lại nút này để mở khóa.";
            TaskDialog.Show("NTT REVIT AI - Trạng Thái Bridge", stateText);
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdShowAiDashboard : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var win = new AiBridgeControlWindow(commandData.Application);
            win.ShowDialog();
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdQuickConnectMep : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            HotReloadManager.Instance.ExecuteRibbonCommand(commandData.Application, "QuickConnectMep");
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdQuickAvoidClash : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            HotReloadManager.Instance.ExecuteRibbonCommand(commandData.Application, "QuickAvoidClash");
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdBatchElevation : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            HotReloadManager.Instance.ExecuteRibbonCommand(commandData.Application, "BatchElevation");
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdAutoTagView : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            HotReloadManager.Instance.ExecuteRibbonCommand(commandData.Application, "AutoTagView");
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class CmdExportBoqCsv : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            HotReloadManager.Instance.ExecuteRibbonCommand(commandData.Application, "ExportBoqCsv");
            return Result.Succeeded;
        }
    }
}
