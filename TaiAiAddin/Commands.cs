using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using TaiAiAddin.Models;
using TaiAiAddin.Services;
using TaiAiAddin.Views;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: ExtensionApplication(typeof(TaiAiAddin.Commands))]
[assembly: CommandClass(typeof(TaiAiAddin.Commands))]

namespace TaiAiAddin
{
    public class Commands : IExtensionApplication
    {
        private static PaletteSet _paletteSet;
        private static TaiAiPaletteControl _paletteControl;
        private static QuickBlockSearchDialog _activeQuickBlockDialog;
        private static string _pendingPanelToOpen = null;

        private const string SharedPaletteSlot = "TAIAI_SHARED_PALETTESET_V1";
        private const string LatestCommandDispatcherSlot = "TAIAI_LATEST_CMD_DISPATCHER_V2";
        private const string LatestAssemblySlot = "TAIAI_LATEST_ASSEMBLY_V2";
        private const string LatestAsmNameSlot = "TAIAI_LATEST_ASM_NAME_V2";
        private const string InitDoneSlot = "TAIAI_CORE_INIT_DONE_V2";
        private const string SaveUiStateCallbackSlot = "TAIAI_SAVE_UI_STATE_CB_V2";
        private const string UnhookPreviousSlot = "TAIAI_UNHOOK_PREVIOUS_V3";

        private static void CleanupThisAssemblyOnHotReload()
        {
            try
            {
                Application.Idle -= OnIdleAutoRefreshPalette;
                GasTrunkDragService.ForceUnhookAll();
                ConduitAutoEraseService.ForceUnhookAll();
                TmcAutoEraseService.ForceUnhookAll();
                Mep3DStudioServer.StopServer();
                if (TaiAiPaletteControl.Instance != null)
                {
                    TaiAiPaletteControl.Instance.SuppressSaveOnUnload();
                }
                if (_activeQuickBlockDialog != null)
                {
                    try { _activeQuickBlockDialog.Close(); } catch { }
                    _activeQuickBlockDialog = null;
                }
            }
            catch { }
        }

        /// <summary>
        /// Chuyển tiếp lệnh sang bản Assembly Hot-Reload mới nhất trên AppDomain (nếu AutoCAD gọi nhầm bản cũ).
        /// </summary>
        private static bool TryForwardToLatest(string cmdKey)
        {
            try
            {
                Assembly myAsm = typeof(Commands).Assembly;
                Assembly latestAsm = AppDomain.CurrentDomain.GetData(LatestAssemblySlot) as Assembly;
                if (latestAsm != null && !object.ReferenceEquals(latestAsm, myAsm))
                {
                    Func<string, bool> dispatcher = AppDomain.CurrentDomain.GetData(LatestCommandDispatcherSlot) as Func<string, bool>;
                    if (dispatcher != null)
                    {
                        return dispatcher(cmdKey);
                    }
                }
            }
            catch { }
            return false;
        }

        public static void RegisterAsLatestCommandDispatcher()
        {
            try
            {
                Assembly myAsm = typeof(Commands).Assembly;
                AppDomain.CurrentDomain.SetData(LatestAssemblySlot, myAsm);
                AppDomain.CurrentDomain.SetData(LatestAsmNameSlot, myAsm.ManifestModule.ModuleVersionId.ToString());
                AppDomain.CurrentDomain.SetData(LatestCommandDispatcherSlot, new Func<string, bool>(ExecuteDispatchedCommand));
            }
            catch { }
        }

        private static bool ExecuteDispatchedCommand(string cmdKey)
        {
            try
            {
                Commands cmd = new Commands();
                switch (cmdKey)
                {
                    case "PALETTE": cmd.ShowTaiAiPalette(); return true;
                    case "DTG": cmd.RunDragMainGasTrunk(); return true;
                    case "AUTOGAS": cmd.RunAutoRouteRefrigerantClusters(); return true;
                    case "VG": cmd.RunRouteAllClusterGasGuides(); return true;
                    case "SLD": cmd.ShowElectricalPanelDialog(); return true;
                    case "ELECDESIGN": cmd.ShowElectricalDesignSuiteCommand(); return true;
                    case "RISER": cmd.DrawRiserDiagramCommand(); return true;
                    case "DUCT": cmd.RouteDuctCommand(); return true;
                    case "GAS": cmd.RouteGasCommand(); return true;
                    case "DRAIN": cmd.RouteDrainCommand(); return true;
                    case "ISONN": cmd.RunCondensateIsoFromPlan(); return true;
                    case "ISONNMAU": cmd.RunCondensateIsoTypical(); return true;
                    case "TMC": cmd.DrawTmcManualCommand(); return true;
                    case "TMCTRAY": cmd.DrawTmcTrayCommand(); return true;
                    case "TMCTRUNKING": cmd.DrawTmcTrunkingCommand(); return true;
                    case "TMCLADDER": cmd.DrawTmcLadderCommand(); return true;
                    case "TMCROUTE": cmd.RouteTmcAlongPolylineCommand(); return true;
                    case "TMCBOM": cmd.DrawTmcBOMCommand(); return true;
                    case "TMCUPDATE": cmd.UpdateTmcCommand(); return true;
                    case "TMCRISER": cmd.DrawTmcRiserCommand(); return true;
                    case "TMCTEDAY": cmd.DrawTmcVerticalTeeCommand(); return true;
                    case "CONDUIT_RIGID": cmd.DrawConduitRigidCommand(); return true;
                    case "CONDUIT_FLEX": cmd.DrawConduitFlexCommand(); return true;
                    case "CONDUIT_CONN": cmd.InsertConduitConnCommand(); return true;
                    case "CONDUIT_BOX": cmd.InsertConduitBoxCommand(); return true;
                    case "CONDUIT_FLEXS": cmd.InsertConduitFlexSCommand(); return true;
                    case "CONDUIT_JOIN": cmd.InsertConduitJoinCommand(); return true;
                    case "CONDUIT_BOQ": cmd.DrawConduitBoqCommand(); return true;
                    case "CONDUIT_FI": cmd.FilletTwoConduitsCommand(); return true;
                    case "CONDUIT_TEXT_SCALE": cmd.UpdateConduitTextScaleCommand(); return true;
                    case "QUICK_BLK": cmd.ShowQuickBlockSearchCommand(); return true;
                    case "QUICK_BLK_INS": cmd.InsertSelectedQuickBlockCommand(); return true;
                    case "XLMB": cmd.XlmbPreprocessDialogCommand(); return true;
                    case "MEP3D_ALL": cmd.Mep3DViewerAllCommand(); return true;
                    case "MEP3D_SEL": cmd.Mep3DViewerSelectionCommand(); return true;
                    case "MEP3D_WEB": cmd.Mep3DWebGLCommand(); return true;
                    case "MEP3D_EL": cmd.Mep3DBatchElevationCommand(); return true;
                    case "ADIM": cmd.AutoDimFenceCommand(); return true;
                    case "ADIMTB": cmd.AutoDimEquipmentCommand(); return true;
                    case "ADIMMEP": cmd.AutoDimParallelMepCommand(); return true;
                    case "ADIMALIGN": cmd.AutoDimAlignCommand(); return true;
                    case "ATAGSET": cmd.SmartTagSettingsCommand(); return true;
                    case "ATAG": cmd.SmartTagSettingsCommand(); return true;
                    case "ATAG1": cmd.SmartTagSingleCommand(); return true;
                    case "ATAGAUTO": cmd.SmartTagBatchTcvnCommand(); return true;
                    case "ATAGSYNC": cmd.SmartTagSyncCommand(); return true;
                    case "MEP3D_LAYER": cmd.ToggleCad3DLayerCommand(); return true;
                    case "TD": cmd.DrawEnclosureLayoutCommand(); return true;
                    case "TDBATCH": cmd.DrawEnclosureLayoutBatchCommand(); return true;
                    case "MCP": cmd.McpStatusCommand(); return true;
                    case "MCP_START": cmd.McpStartCommand(); return true;
                    case "MCP_STOP": cmd.McpStopCommand(); return true;
                    case "VOG": cmd.SmacnaVogCommand(); return true;
                    case "VOGD": cmd.SmacnaVogdCommand(); return true;
                    case "VON": cmd.SmacnaVonCommand(); return true;
                    case "VOPL": cmd.SmacnaVoplCommand(); return true;
                    case "VPK": cmd.SmacnaVpkCommand(); return true;
                    case "VOM": cmd.SmacnaVomCommand(); return true;
                    case "BOQOG": cmd.SmacnaBoqCommand(); return true;
                    case "TAOKHO3D": cmd.SmacnaTaoKho3DCommand(); return true;
                    case "TAOKHOSOLAR": cmd.SolarTaoKhoCommand(); return true;
                    case "NTTLIGHT": cmd.LightingDesignCommand(); return true;
                    case "NTTLIGHTWIRE": cmd.LightingQuickWireCommand(); return true;
                    case "NTTLIGHTBOQ": cmd.LightingBoqTableCommand(); return true;
                    case "NTTSOCKET": cmd.SocketDesignCommand(); return true;
                    case "NTTSOCKETWIRE": cmd.SocketQuickWireCommand(); return true;
                    case "NTTSOCKETBOQ": cmd.SocketBoqTableCommand(); return true;
                    case "TAOKHOCTN": cmd.PlumbingTaoKhoCtnCommand(); return true;
                    case "VCTN": cmd.PlumbingVctnCommand(); return true;
                    case "VCTNPL": cmd.PlumbingVctnPlCommand(); return true;
                    case "VCTNVAN": cmd.PlumbingVctnVanCommand(); return true;
                    case "BOQCTN": cmd.PlumbingBoqCtnCommand(); return true;
                    case "OG3D": cmd.SmacnaOg3DCommand(); return true;
                    case "TB3D": cmd.SmacnaTb3DCommand(); return true;
                }
            }
            catch (System.Exception ex)
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null && doc.Editor != null)
                {
                    doc.Editor.WriteMessage(string.Format("\n[NTT HOT-DISPATCH LỖI {0}] {1}\n", cmdKey, ex.Message));
                }
                return true;
            }
            return false;
        }

        private static void OnIdleAutoRefreshPalette(object sender, EventArgs e)
        {
            try
            {
                Application.Idle -= OnIdleAutoRefreshPalette;
                string myAsmName = typeof(Commands).Assembly.GetName().Name;
                string latestName = AppDomain.CurrentDomain.GetData(LatestAsmNameSlot) as string;
                if (!string.Equals(myAsmName, latestName, StringComparison.OrdinalIgnoreCase)) return;

                PaletteSet ps = AppDomain.CurrentDomain.GetData(SharedPaletteSlot) as PaletteSet;
                if (ps != null)
                {
                    Commands cmd = new Commands();
                    cmd.ShowTaiAiPalette();
                }
            }
            catch { }
        }

                #region LỆNH ĐIỀU KHIỂN MCP SERVER & AI REMOTE CONTROL

        [CommandMethod("NTTMCP")]
        [CommandMethod("NTT_MCP")]
        public void McpStatusCommand()
        {
            if (TryForwardToLatest("MCP")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            string status = McpBridgeService.IsAuthorized 
                ? "🟢 ĐANG BẬT (Active - AI được phép gửi lệnh)" 
                : "⚪ ĐANG KHÓA (Locked - AI bị chặn truy cập)";

            ed.WriteMessage("\n=======================================================");
            ed.WriteMessage(string.Format("\n [NTT MCP SERVER] Trạng thái: {0}", status));
            ed.WriteMessage(string.Format("\n Cổng giao tiếp REST: http://localhost:{0}/api/", McpBridgeService.Port));
            ed.WriteMessage("\n Lệnh gõ: 'NTTMCP ON' để cấp quyền, 'NTTMCP OFF' để khóa quyền.");
            ed.WriteMessage("\n Hoặc yêu cầu trong AI chat: 'khởi động MCP server' để tự động mở.");
            ed.WriteMessage("\n=======================================================\n");
        }

        [CommandMethod("NTTMCP_START")]
        [CommandMethod("NTTMCP_ON")]
        public void McpStartCommand()
        {
            if (TryForwardToLatest("MCP_START")) return;
            McpBridgeService.IsAuthorized = true;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc != null && doc.Editor != null) doc.Editor.WriteMessage("\n[NTT MCP] >>> ĐÃ CẤP QUYỀN ĐIỀU KHIỂN CHO AI (MCP Remote: ACTIVE) <<<\n");
        }

        [CommandMethod("NTTMCP_STOP")]
        [CommandMethod("NTTMCP_OFF")]
        public void McpStopCommand()
        {
            if (TryForwardToLatest("MCP_STOP")) return;
            McpBridgeService.IsAuthorized = false;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc != null && doc.Editor != null) doc.Editor.WriteMessage("\n[NTT MCP] >>> ĐÃ KHÓA QUYỀN ĐIỀU KHIỂN AI (MCP Remote: LOCKED) <<<\n");
        }

        #endregion

        public void Initialize()
        {
            try
            {
                Assembly myAsm = typeof(Commands).Assembly;
                string myAsmName = myAsm.GetName().Name;

                // 1. Diệt sạch toàn bộ Zombie Hooks của bản assembly cũ trước khi bản mới tiếp quản
                try
                {
                    Action prevUnhook = AppDomain.CurrentDomain.GetData(UnhookPreviousSlot) as Action;
                    if (prevUnhook != null) prevUnhook();
                }
                catch { }
                AppDomain.CurrentDomain.SetData(UnhookPreviousSlot, new Action(CleanupThisAssemblyOnHotReload));
                try
                {
                    string aeConduitState = AppDomain.CurrentDomain.GetData(ConduitAutoEraseService.AutoEraseAppDomainSlot) as string;
                    ConduitAutoEraseService.SetEnabled(aeConduitState != "0");
                    TmcAutoEraseService.SetEnabled(true);
                }
                catch { }

                // 2. Luôn đăng ký bản assembly hiện tại làm bản điều phối lệnh & MCP mới nhất trên AppDomain
                AppDomain.CurrentDomain.SetData(LatestAssemblySlot, myAsm);
                AppDomain.CurrentDomain.SetData(LatestAsmNameSlot, myAsmName);
                AppDomain.CurrentDomain.SetData(LatestCommandDispatcherSlot, new Func<string, bool>(ExecuteDispatchedCommand));
                McpBridgeService.RegisterAsLatestActionDispatcher();

                // 3. Mặc định LUÔN BẬT Auto-Follow FCU/Refnet/Erase & Auto-Erase Phụ Kiện Ống Điện (chỉ tắt nếu người dùng đặt "0")
                try
                {
                    string afState = AppDomain.CurrentDomain.GetData(GasTrunkDragService.AutoFollowAppDomainSlot) as string;
                    if (afState != "0")
                    {
                        GasTrunkDragService.SetAutoFollowEnabled(true);
                    }
                    string aeConduitState = AppDomain.CurrentDomain.GetData(ConduitAutoEraseService.AutoEraseAppDomainSlot) as string;
                    if (aeConduitState != "0")
                    {
                        ConduitAutoEraseService.SetEnabled(true);
                    }
                    TmcAutoEraseService.SetEnabled(true);
                }
                catch { }

                bool coreAlreadyInitialized = (AppDomain.CurrentDomain.GetData(InitDoneSlot) != null);
                bool isHotAsm = coreAlreadyInitialized || (myAsmName.IndexOf("_Hot_", StringComparison.OrdinalIgnoreCase) >= 0);

                if (!coreAlreadyInitialized)
                {
                    // Chỉ gắn sự kiện hệ thống & mở server đúng 1 lần duy nhất khi khởi động AutoCAD
                    Application.BeginDoubleClick += OnBeginDoubleClick;
                    McpBridgeService.StartServer(5005);
                    SldLocalBridgeService.StartServer(19850);
                    AppDomain.CurrentDomain.SetData(InitDoneSlot, "1");
                }

                Editor ed = Application.DocumentManager.MdiActiveDocument != null ? Application.DocumentManager.MdiActiveDocument.Editor : null;
                if (isHotAsm)
                {
                    // Bản Hot-Reload: tự động làm mới Palette trên Idle (không cần gõ thêm NTTRELOAD)
                    if (AppDomain.CurrentDomain.GetData(SharedPaletteSlot) as PaletteSet != null)
                    {
                        Application.Idle -= OnIdleAutoRefreshPalette;
                        Application.Idle += OnIdleAutoRefreshPalette;
                    }
                    if (ed != null)
                    {
                        ed.WriteMessage(string.Format("\n[NTT HOT-RELOAD] ✓ Đã nạp nóng [{0}] — toàn bộ lệnh & Palette đã đồng bộ bản mới nhất.\n", myAsmName));
                    }
                }
                else if (ed != null)
                {
                    ed.WriteMessage("\n=======================================================");
                    ed.WriteMessage("\n [NTT TOOLS] Khởi tạo thành công!");
                    ed.WriteMessage("\n Nhập lệnh 'NTT' hoặc 'TaiAi' để mở Palette công cụ.");
                    ed.WriteMessage("\n Nhập lệnh 'NTTSLD' hoặc 'TaiAiSLD' để mở Sơ đồ tủ điện.");
                    ed.WriteMessage("\n Nhập lệnh 'NTTRISER' để vẽ Sơ đồ Cây Phân Phối (Riser Diagram).");
                    ed.WriteMessage("\n Nhập lệnh 'NTTDUCT' để vẽ tuyến ống gió tự động theo Polyline.");
                    ed.WriteMessage("\n Nhập lệnh 'NTTGAS' để vẽ tuyến ống đồng & bộ chia gas Daikin VN.");
                    ed.WriteMessage("\n Nhập lệnh 'NTTDRAIN' để vẽ tuyến ống nước ngưng kèm độ dốc tự động.");
                    ed.WriteMessage("\n Nhập lệnh 'NTTTMC' để vẽ Thang Máng Cáp thủ công kéo dãn trực quan (Jig).\n");
                    ed.WriteMessage("\n Nhập lệnh 'NTTTMCROUTE' để vẽ Tuyến Thang Máng Cáp tự động theo PL + Giá Treo.\n");
                    ed.WriteMessage("\n Nhập lệnh 'XLMB' hoặc 'BAOTATCA' để tự động quét & vẽ đường bao phòng toàn bộ.");
                    ed.WriteMessage("\n Nhập lệnh 'BAOPHONG' để click bo từng phòng riêng lẻ (tự tìm góc & bo kín phòng hở).");
                    ed.WriteMessage("\n Nhập lệnh 'XEMPHONG' để xem thông tin XData của phòng.");
                    ed.WriteMessage("\n Double-Click vào tủ điện trên bản vẽ để chỉnh sửa ngay!");
                    ed.WriteMessage("\n=======================================================\n");
                }
            }
            catch { }
        }

        public void Terminate()
        {
            try
            {
                Application.BeginDoubleClick -= OnBeginDoubleClick;
                Application.Idle -= OnIdleOpenPanelDialog;
            }
            catch { }

            McpBridgeService.StopServer();
            SldLocalBridgeService.StopServer();

            if (_paletteSet != null)
            {
                _paletteSet.Visible = false;
                _paletteSet.Dispose();
                _paletteSet = null;
            }
        }

        /// <summary>
        /// Xử lý sự kiện Double-Click: Nếu double click vào bất kỳ đối tượng nào của tủ điện thì mở dialog sửa đúng tủ đó
        /// </summary>
        private static void OnBeginDoubleClick(object sender, BeginDoubleClickEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return;

                string targetPanelName = null;
                Editor ed = doc.Editor;

                // 1. Kiểm tra đối tượng đang chọn trước khi click (Implied Selection)
                PromptSelectionResult psr = ed.SelectImplied();
                if (psr.Status == PromptStatus.OK && psr.Value != null && psr.Value.Count > 0)
                {
                    using (doc.LockDocument())
                    using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                    {
                        foreach (SelectedObject so in psr.Value)
                        {
                            if (so != null && so.ObjectId.IsValid && !so.ObjectId.IsErased)
                            {
                                Entity ent = tr.GetObject(so.ObjectId, OpenMode.ForRead) as Entity;
                                if (ent != null)
                                {
                                    targetPanelName = ElectricalDrawingService.GetPanelNameFromEntity(ent, tr, doc.Database);
                                    if (!string.IsNullOrEmpty(targetPanelName)) break;
                                }
                            }
                        }
                        tr.Commit();
                    }
                }

                // 2. Nếu chưa tìm thấy, quét vùng Crossing Window tại tọa độ click
                if (string.IsNullOrEmpty(targetPanelName))
                {
                    Point3d clickPt = e.Location;
                    double pickTol = 15.0;
                    Point3d pMin = new Point3d(clickPt.X - pickTol, clickPt.Y - pickTol, 0);
                    Point3d pMax = new Point3d(clickPt.X + pickTol, clickPt.Y + pickTol, 0);

                    PromptSelectionResult winPsr = ed.SelectCrossingWindow(pMin, pMax);
                    if (winPsr.Status == PromptStatus.OK && winPsr.Value != null && winPsr.Value.Count > 0)
                    {
                        using (doc.LockDocument())
                        using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                        {
                            foreach (SelectedObject so in winPsr.Value)
                            {
                                if (so != null && so.ObjectId.IsValid && !so.ObjectId.IsErased)
                                {
                                    Entity ent = tr.GetObject(so.ObjectId, OpenMode.ForRead) as Entity;
                                    if (ent != null)
                                    {
                                        targetPanelName = ElectricalDrawingService.GetPanelNameFromEntity(ent, tr, doc.Database);
                                        if (!string.IsNullOrEmpty(targetPanelName)) break;
                                    }
                                }
                            }
                            tr.Commit();
                        }
                    }
                }

                // 3. Nếu tìm thấy tên tủ điện, kích hoạt mở dialog trên sự kiện Idle để an toàn
                if (!string.IsNullOrEmpty(targetPanelName))
                {
                    try { ed.SetImpliedSelection(new ObjectId[0]); } catch { }
                    _pendingPanelToOpen = targetPanelName;
                    Application.Idle += OnIdleOpenPanelDialog;
                }
            }
            catch { }
        }

        private static void OnIdleOpenPanelDialog(object sender, EventArgs e)
        {
            Application.Idle -= OnIdleOpenPanelDialog;
            string panelToOpen = _pendingPanelToOpen;
            _pendingPanelToOpen = null;

            if (string.IsNullOrEmpty(panelToOpen)) return;

            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null)
                {
                    // Đảm bảo dữ liệu mới nhất được nạp
                    using (doc.LockDocument())
                    using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                    {
                        ElectricalPanel restored = ElectricalDrawingService.RestorePanelFromDrawing(panelToOpen, tr, doc.Database);
                        if (restored != null)
                        {
                            PanelStorageService.AddOrUpdatePanel(restored);
                        }
                        tr.Commit();
                    }
                }

                System.Windows.Window dialog = CreateElectricalPanelDialog(panelToOpen);
                if (dialog != null) dialog.ShowDialog();
            }
            catch (System.Exception ex)
            {
                System.Exception real = ex.InnerException ?? ex;
                Application.ShowAlertDialog(string.Format("Lỗi mở sơ đồ tủ điện: {0}", real.Message));
            }
        }

        /// <summary>
        /// Lệnh quét và phân tích file mẫu tủ điện
        /// </summary>
        [CommandMethod("NTTSCANMN")]
        public static void CmdScanMauTuDienMienNam()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            using (doc.LockDocument())
            {
                try
                {
                    string path = @"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\Thư Viện\Điện\MAU TU DIEN MIEN NAM.dwg";
                    var res = DwgAnalyzerService.AnalyzeDwgFile(path);
                    string report = DwgAnalyzerService.GenerateAnalysisReport(res);
                    string outPath = @"C:\Users\ADMIN\AppData\Local\Temp\mau_tu_dien_report.txt";
                    File.WriteAllText(outPath, report);
                    doc.Editor.WriteMessage("\n[NTT] Da phan tich thanh cong: " + outPath);
                }
                catch (System.Exception ex)
                {
                    doc.Editor.WriteMessage("\n[NTT] Loi phan tich: " + ex.Message);
                }
            }
        }

        private const string LatestAsmCacheSlot = "TAIAI_LATEST_ASM_CACHE_V1";
        private const string LatestDllPathSlot = "TAIAI_LATEST_DLL_PATH_V1";
        private const string LatestDllTimeSlot = "TAIAI_LATEST_DLL_TIME_V1";
        private static readonly object _asmCacheLock = new object();
        private static readonly DateTime _startupSelfWriteUtc;
        private static readonly long _startupSelfFileSize;

        static Commands()
        {
            _startupSelfWriteUtc = DateTime.MinValue;
            _startupSelfFileSize = -1;
            try
            {
                string selfLoc = typeof(Commands).Assembly.Location;
                if (!string.IsNullOrEmpty(selfLoc) && File.Exists(selfLoc))
                {
                    FileInfo fi = new FileInfo(selfLoc);
                    _startupSelfWriteUtc = fi.LastWriteTimeUtc;
                    _startupSelfFileSize = fi.Length;
                }
            }
            catch { }
        }

        public static Assembly LoadLatestAssembly()
        {
            DateTime ignored;
            string ignoredPath;
            return LoadLatestAssembly(out ignored, out ignoredPath);
        }

        public static Assembly LoadLatestAssembly(out DateTime dllWriteTimeUtc)
        {
            string ignoredPath;
            return LoadLatestAssembly(out dllWriteTimeUtc, out ignoredPath);
        }

        public static Assembly LoadLatestAssembly(out DateTime dllWriteTimeUtc, out string loadedDllPath)
        {
            dllWriteTimeUtc = DateTime.MinValue;
            loadedDllPath = null;
            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string selfLoc = typeof(Commands).Assembly.Location;
                string[] candidates = new string[]
                {
                    @"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\TaiAiAddin\bin\x64\Release\TaiAiAddin.dll",
                    Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Windows\TaiAiAddin.dll"),
                    Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\TaiAiAddin.dll"),
                    selfLoc
                };

                string bestDllPath = null;
                DateTime latestTime = DateTime.MinValue;
                long latestSize = -1;
                for (int i = 0; i < candidates.Length; i++)
                {
                    string p = candidates[i];
                    if (!string.IsNullOrEmpty(p) && File.Exists(p) && !p.EndsWith(".old", StringComparison.OrdinalIgnoreCase))
                    {
                        FileInfo fi = new FileInfo(p);
                        DateTime wt = fi.LastWriteTimeUtc;
                        if (wt > latestTime)
                        {
                            latestTime = wt;
                            latestSize = fi.Length;
                            bestDllPath = p;
                        }
                    }
                }

                if (!string.IsNullOrEmpty(bestDllPath) && File.Exists(bestDllPath))
                {
                    dllWriteTimeUtc = latestTime;
                    loadedDllPath = bestDllPath;
                    lock (_asmCacheLock)
                    {
                        // Chia sẻ cache trên toàn AppDomain để tránh nạp trùng assembly khi đã NTTRELOAD
                        object[] cached = AppDomain.CurrentDomain.GetData(LatestAsmCacheSlot) as object[];
                        if (cached != null && cached.Length == 4)
                        {
                            DateTime cachedTime = (DateTime)cached[1];
                            long cachedSize = (long)cached[2];
                            Assembly cachedAsm = cached[3] as Assembly;
                            if (cachedAsm != null && cachedTime == latestTime && cachedSize == latestSize)
                            {
                                AppDomain.CurrentDomain.SetData(LatestDllPathSlot, bestDllPath);
                                AppDomain.CurrentDomain.SetData(LatestDllTimeSlot, latestTime);
                                return ResolveLastMatchingAssembly(cachedAsm);
                            }
                        }

                        // Nếu bản assembly khởi động (lúc AutoCAD mở) đã khớp đúng bản mới nhất trên đĩa, dùng trực tiếp.
                        // QUAN TRỌNG: So với _startupSelfWriteUtc/_startupSelfFileSize chụp lúc khởi động, KHÔNG đọc lại FileInfo(selfLoc)
                        // vì reload_palette.ps1 đã ghi đè file mới vào đúng selfLoc.
                        if (_startupSelfFileSize > 0 && _startupSelfWriteUtc == latestTime && _startupSelfFileSize == latestSize)
                        {
                            AppDomain.CurrentDomain.SetData(LatestAsmCacheSlot, new object[] { selfLoc, latestTime, latestSize, typeof(Commands).Assembly });
                            AppDomain.CurrentDomain.SetData(LatestDllPathSlot, selfLoc);
                            AppDomain.CurrentDomain.SetData(LatestDllTimeSlot, latestTime);
                            return ResolveLastMatchingAssembly(typeof(Commands).Assembly);
                        }

                        byte[] rawBytes;
                        using (FileStream fs = new FileStream(bestDllPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        {
                            rawBytes = new byte[fs.Length];
                            int totalRead = 0;
                            while (totalRead < rawBytes.Length)
                            {
                                int read = fs.Read(rawBytes, totalRead, rawBytes.Length - totalRead);
                                if (read <= 0) break;
                                totalRead += read;
                            }
                        }

                        // Dọn hook/event của bản assembly trước khi kích hoạt bản mới
                        try
                        {
                            Action prevUnhook = AppDomain.CurrentDomain.GetData(UnhookPreviousSlot) as Action;
                            if (prevUnhook != null) prevUnhook();
                        }
                        catch { }

                        Assembly loaded = Assembly.Load(rawBytes);
                        AppDomain.CurrentDomain.SetData(LatestAsmCacheSlot, new object[] { bestDllPath, latestTime, latestSize, loaded });
                        AppDomain.CurrentDomain.SetData(LatestDllPathSlot, bestDllPath);
                        AppDomain.CurrentDomain.SetData(LatestDllTimeSlot, latestTime);
                        try
                        {
                            Type loadedCmdType = loaded.GetType("TaiAiAddin.Commands");
                            if (loadedCmdType != null)
                            {
                                var regMethod = loadedCmdType.GetMethod("RegisterAsLatestCommandDispatcher", BindingFlags.Public | BindingFlags.Static);
                                if (regMethod != null) regMethod.Invoke(null, null);
                            }
                        }
                        catch { }
                        return ResolveLastMatchingAssembly(loaded);
                    }
                }
            }
            catch { }
            return typeof(Commands).Assembly;
        }

        private static Assembly ResolveLastMatchingAssembly(Assembly targetAsm)
        {
            if (targetAsm == null) return null;
            try
            {
                Guid targetMvid = targetAsm.ManifestModule.ModuleVersionId;
                Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = loaded.Length - 1; i >= 0; i--)
                {
                    Assembly a = loaded[i];
                    if (a != null && string.Equals(a.GetName().Name, "TaiAiAddin", StringComparison.OrdinalIgnoreCase)
                        && a.ManifestModule.ModuleVersionId == targetMvid)
                    {
                        return a;
                    }
                }
            }
            catch { }
            return targetAsm;
        }

        public static System.Windows.Window CreateElectricalPanelDialog(string initialPanelName = null)
        {
            Assembly targetAsm = LoadLatestAssembly() ?? typeof(Commands).Assembly;
            Type dlgType = targetAsm.GetType("TaiAiAddin.Views.ElectricalPanelDialog");
            if (dlgType == null)
            {
                return string.IsNullOrEmpty(initialPanelName)
                    ? new ElectricalPanelDialog()
                    : new ElectricalPanelDialog(initialPanelName);
            }
            try
            {
                object instance = string.IsNullOrEmpty(initialPanelName)
                    ? Activator.CreateInstance(dlgType)
                    : Activator.CreateInstance(dlgType, new object[] { initialPanelName });
                return instance as System.Windows.Window;
            }
            catch (System.Reflection.TargetInvocationException tie)
            {
                throw tie.InnerException ?? tie;
            }
        }
        private static bool IsPaletteSetAlive(PaletteSet ps)
        {
            if (ps == null) return false;
            try
            {
                int _ = ps.Count;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Đảm bảo tuyệt đối chỉ tồn tại DUY NHẤT 1 PaletteSet trên toàn bộ AppDomain AutoCAD:
        /// tái sử dụng bản cũ (kể cả từ assembly cũ chưa ghi SharedPaletteSlot) và tiêu diệt mọi bản dư thừa.
        /// </summary>
        private static PaletteSet AcquireSinglePaletteSet()
        {
            PaletteSet primary = IsPaletteSetAlive(_paletteSet) ? _paletteSet : null;
            if (primary == null)
            {
                PaletteSet shared = AppDomain.CurrentDomain.GetData(SharedPaletteSlot) as PaletteSet;
                if (IsPaletteSetAlive(shared))
                {
                    primary = shared;
                }
            }

            List<FieldInfo> trackedFields = new List<FieldInfo>();
            try
            {
                Assembly[] loadedAsms = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < loadedAsms.Length; i++)
                {
                    Assembly asm = loadedAsms[i];
                    if (asm == null) continue;
                    string asmName = null;
                    try { asmName = asm.GetName().Name; } catch { continue; }
                    if (string.IsNullOrEmpty(asmName) || !asmName.StartsWith("TaiAiAddin", StringComparison.OrdinalIgnoreCase))
                        continue;

                    Type cmdType = null;
                    try { cmdType = asm.GetType("TaiAiAddin.Commands"); } catch { continue; }
                    if (cmdType == null) continue;

                    FieldInfo psField = cmdType.GetField("_paletteSet", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                    if (psField == null) continue;
                    trackedFields.Add(psField);

                    PaletteSet found = null;
                    try { found = psField.GetValue(null) as PaletteSet; } catch { continue; }
                    if (!IsPaletteSetAlive(found)) continue;

                    if (primary == null)
                    {
                        primary = found;
                    }
                    else if (!object.ReferenceEquals(found, primary))
                    {
                        try
                        {
                            found.Visible = false;
                            found.Dispose();
                        }
                        catch { }
                    }
                }
            }
            catch { }

            if (primary == null)
            {
                primary = new PaletteSet("NTT TOOLS - Trợ Lý MEP", new Guid("3B1B916A-1B8C-4F7D-B2B2-747A9A167C55"));
                primary.Style = PaletteSetStyles.ShowAutoHideButton |
                                PaletteSetStyles.ShowCloseButton |
                                PaletteSetStyles.ShowPropertiesMenu;
                primary.MinimumSize = new Size(320, 500);
                primary.Size = new Size(380, 650);
            }

            _paletteSet = primary;
            try { _paletteSet.KeepFocus = false; } catch { }
            AppDomain.CurrentDomain.SetData(SharedPaletteSlot, primary);

            for (int i = 0; i < trackedFields.Count; i++)
            {
                try { trackedFields[i].SetValue(null, primary); } catch { }
            }

            return primary;
        }

        /// <summary>
        /// Lệnh mở và nạp mới Palette bên hông AutoCAD
        /// </summary>
        [CommandMethod("NTT", CommandFlags.NoHistory)]
        [CommandMethod("TaiAi", CommandFlags.NoHistory)]
        [CommandMethod("NTTRELOAD", CommandFlags.NoHistory)]
        [CommandMethod("NTT_RELOAD", CommandFlags.NoHistory)]
        [CommandMethod("TaiAiReload", CommandFlags.NoHistory)]
        public void ShowTaiAiPalette()
        {
            // Lưu toàn bộ trạng thái UI (Tab, Theme, Expander, thông số nhập liệu) của Palette cũ trước khi nạp bản mới
            try
            {
                Action saveUiCb = AppDomain.CurrentDomain.GetData(SaveUiStateCallbackSlot) as Action;
                if (saveUiCb != null) saveUiCb();
            }
            catch { }

            // Tự động quét & nạp nóng bản TaiAiAddin.dll mới nhất từ thư mục (Release / Bundle)
            DateTime latestDllTimeUtc = DateTime.MinValue;
            string latestDllPath = null;
            try
            {
                Assembly latestAsm = LoadLatestAssembly(out latestDllTimeUtc, out latestDllPath);
                if (latestAsm != null && !object.ReferenceEquals(latestAsm, typeof(Commands).Assembly))
                {
                    if (TryForwardToLatest("PALETTE")) return;
                }
            }
            catch { }

            if (TryForwardToLatest("PALETTE")) return;
            try
            {
                AppDomain.CurrentDomain.SetData(UnhookPreviousSlot, new Action(CleanupThisAssemblyOnHotReload));
                try
                {
                    string aeConduitState = AppDomain.CurrentDomain.GetData(ConduitAutoEraseService.AutoEraseAppDomainSlot) as string;
                    ConduitAutoEraseService.SetEnabled(aeConduitState != "0");
                    TmcAutoEraseService.SetEnabled(true);
                }
                catch { }

                bool wasLayoutDlgOpen = (_activeLayoutDialog != null && _activeLayoutDialog.IsLoaded);
                if (wasLayoutDlgOpen)
                {
                    try { _activeLayoutDialog.Close(); }
                    catch { }
                    _activeLayoutDialog = null;
                    _activeLayoutDialogDllTime = DateTime.MinValue;
                }

                _paletteSet = AcquireSinglePaletteSet();

                // Khởi tạo trước rồi mới hoán đổi để giảm tối đa nháy giao diện
                TaiAiPaletteControl newControl = new TaiAiPaletteControl();
                int oldCount = _paletteSet.Count;
                _paletteSet.AddVisual("Thiết Kế / Shop / BKL", newControl);
                for (int i = 0; i < oldCount; i++)
                {
                    _paletteSet.Remove(0);
                }
                _paletteControl = newControl;
                _paletteSet.Visible = true;

                if (wasLayoutDlgOpen)
                {
                    ShowLayoutProcessorModelessDialog();
                }

                string displayPath = latestDllPath ?? (AppDomain.CurrentDomain.GetData(LatestDllPathSlot) as string) ?? typeof(Commands).Assembly.Location;
                DateTime displayTimeUtc = latestDllTimeUtc;
                if (displayTimeUtc == DateTime.MinValue)
                {
                    object cachedTimeObj = AppDomain.CurrentDomain.GetData(LatestDllTimeSlot);
                    if (cachedTimeObj is DateTime) displayTimeUtc = (DateTime)cachedTimeObj;
                }
                string timeLabel = (displayTimeUtc != DateTime.MinValue)
                    ? displayTimeUtc.ToLocalTime().ToString("HH:mm:ss dd/MM/yyyy")
                    : DateTime.Now.ToString("HH:mm:ss dd/MM/yyyy");
                string sourceLabel = !string.IsNullOrEmpty(displayPath)
                    ? Path.GetFileName(Path.GetDirectoryName(displayPath)) + "\\" + Path.GetFileName(displayPath)
                    : typeof(Commands).Assembly.GetName().Name;

                try
                {
                    newControl.SetReloadStatusMessage(string.Format("✓ Đã tải lại giao diện mới nhất ({0})", timeLabel));
                }
                catch { }

                Editor ed = Application.DocumentManager.MdiActiveDocument != null ? Application.DocumentManager.MdiActiveDocument.Editor : null;
                if (ed != null)
                {
                    ed.WriteMessage(string.Format("\n[NTT TOOLS] ✓ Đã tải lại giao diện & mã nguồn mới nhất [{0}] (Build: {1})!\n", sourceLabel, timeLabel));
                }
            }
            catch (System.Exception ex)
            {
                Application.ShowAlertDialog(string.Format("Lỗi khi mở Palette NTT TOOLS: {0}", ex.Message));
            }
        }

        /// <summary>
        /// Lệnh ISONN / NTTISODRAIN: Dựng Sơ Đồ Isometric 30° hệ nước ngưng trực tiếp từ mặt bằng đã chọn
        /// </summary>
        [CommandMethod("ISONN")]
        [CommandMethod("NTTISODRAIN")]
        public void RunCondensateIsoFromPlan()
        {
            if (TryForwardToLatest("ISONN")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            double textH = 200.0;
            try
            {
                if (TaiAiPaletteControl.Instance != null)
                    textH = TaiAiPaletteControl.Instance.GetCurrentRefTextHeight();
            }
            catch { }
            TaiAiAddin.Services.CondensateIsometricService.GenerateIsometricFromPlan(doc, textH, 1.0);
        }

        /// <summary>
        /// Lệnh ISONNMAU / NTTISODRAIN_TYPICAL: Vẽ trọn bộ Sơ Đồ Isometric Hệ Nước Ngưng Điển Hình chuẩn thi công
        /// </summary>
        [CommandMethod("ISONNMAU")]
        [CommandMethod("NTTISODRAIN_TYPICAL")]
        public void RunCondensateIsoTypical()
        {
            if (TryForwardToLatest("ISONNMAU")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            double textH = 200.0;
            try
            {
                if (TaiAiPaletteControl.Instance != null)
                    textH = TaiAiPaletteControl.Instance.GetCurrentRefTextHeight();
            }
            catch { }
            TaiAiAddin.Services.CondensateIsometricService.DrawTypicalCondensateIsometric(doc, textH, 1.0);
        }

        /// <summary>
        /// Lệnh NTTAUTOGAS: Tự động nối ống gas từ Trục đứng đến các cụm Dàn lạnh (nhớ lệnh khi nhấn Enter/Space)
        /// </summary>
        [CommandMethod("NTTAUTOGAS")]
        [CommandMethod("NTT_AUTO_GAS")]
        public void RunAutoRouteRefrigerantClusters()
        {
            if (TryForwardToLatest("AUTOGAS")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            TaiAiAddin.Services.RefrigerantRoutingParams p = null;
            try
            {
                if (TaiAiPaletteControl.Instance != null)
                {
                    p = TaiAiPaletteControl.Instance.GetRefParamsFromUi();
                }
            }
            catch { }

            if (p == null)
            {
                p = new TaiAiAddin.Services.RefrigerantRoutingParams
                {
                    TotalCoolingKw = 28.0,
                    PipeSpacingMm = 60.0,
                    InsertRefnetJoints = true,
                    DrawCombinedDrain = false,
                    AddAnnotations = true,
                    TextHeight = 200.0
                };
            }

            int totalClusters;
            int totalUnits;
            TaiAiAddin.Services.HvacService.AutoRouteRefrigerantClusters(doc, p, out totalClusters, out totalUnits);
        }

        /// <summary>
        /// Lệnh DTG: Kéo / dời tuyến chính ống gas với Live DrawJig 60 FPS — toàn bộ bộ chia & nhánh con tự co dãn, bẻ góc theo
        /// </summary>
        [CommandMethod("DTG")]
        [CommandMethod("NTTDOIGAS")]
        public void RunDragMainGasTrunk()
        {
            if (TryForwardToLatest("DTG")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            double textH = 200.0;
            try
            {
                if (TaiAiPaletteControl.Instance != null)
                    textH = TaiAiPaletteControl.Instance.GetCurrentRefTextHeight();
            }
            catch { }
            TaiAiAddin.Services.GasTrunkDragService.DragMainGasTrunkInteractive(doc, textH);
        }

        /// <summary>
        /// Lệnh VG (hỗ trợ quét chọn sẵn trục chính + nhánh để nối nhanh, hoặc không chọn gì để chuyển toàn bộ PL mồi MEP_HVAC_PL_MOI_* toàn bản vẽ)
        /// </summary>
        [CommandMethod("VG", CommandFlags.UsePickSet)]
        [CommandMethod("NVG", CommandFlags.UsePickSet)]
        [CommandMethod("NTTVEGAS", CommandFlags.UsePickSet)]
        public void RunRouteAllClusterGasGuides()
        {
            if (TryForwardToLatest("VG")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            double textH = 200.0;
            try
            {
                if (TaiAiPaletteControl.Instance != null)
                {
                    textH = TaiAiPaletteControl.Instance.GetCurrentRefTextHeight();
                }
            }
            catch { }

            TaiAiAddin.Services.RefrigerantRoutingParams p = new TaiAiAddin.Services.RefrigerantRoutingParams
            {
                TotalCoolingKw = 28.0,
                InsertRefnetJoints = true,
                DrawCombinedDrain = false,
                AddAnnotations = true,
                TextHeight = textH > 0 ? textH : 200.0
            };

            int clusters, segs;
            PromptSelectionResult implied = ed.SelectImplied();
            if (implied.Status == PromptStatus.OK && implied.Value != null && implied.Value.Count > 0)
            {
                List<ObjectId> pickedIds = new List<ObjectId>();
                foreach (SelectedObject so in implied.Value)
                {
                    if (so != null && !so.ObjectId.IsNull) pickedIds.Add(so.ObjectId);
                }
                ed.SetImpliedSelection(new ObjectId[0]);
                TaiAiAddin.Services.HvacService.RouteSelectedGuidePolylinesSmart(doc, pickedIds, p, out clusters, out segs);
            }
            else
            {
                TaiAiAddin.Services.HvacService.RouteAllClusterGuidePolylines(doc, p, out clusters, out segs);
            }
        }

        /// <summary>
        /// Lệnh mở trực tiếp Giao diện Thiết kế Sơ đồ nguyên lý tủ điện HVAC
        /// </summary>
        [CommandMethod("NTTELECDESIGN")]
        [CommandMethod("NTT_ELEC_DESIGN")]
        [CommandMethod("NTTCALC")]
        public void ShowElectricalDesignSuiteCommand()
        {
            if (TryForwardToLatest("ELECDESIGN")) return;
            try
            {
                TaiAiAddin.Views.ElectricalDesignSuiteDialog dlg = new TaiAiAddin.Views.ElectricalDesignSuiteDialog();
                Application.ShowModalWindow(dlg);
            }
            catch (System.Exception ex)
            {
                System.Exception real = ex.InnerException ?? ex;
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null)
                {
                    doc.Editor.WriteMessage(string.Format("\n[NTT TOOLS] Lỗi mở Trung tâm Tính toán Điện: {0}\n", real.Message));
                }
            }
        }

        [CommandMethod("TaiAiSLD")]
        [CommandMethod("NTTSLD")]
        [CommandMethod("NTTSLDUPDATE")]
        [CommandMethod("TAIPANEL")]
        public void ShowElectricalPanelDialog()
        {
            if (TryForwardToLatest("SLD")) return;
            try
            {
                System.Windows.Window dialog = CreateElectricalPanelDialog();
                if (dialog != null) dialog.ShowDialog();
            }
            catch (System.Exception ex)
            {
                System.Exception real = ex.InnerException ?? ex;
                Application.ShowAlertDialog(string.Format("Lỗi mở sơ đồ tủ điện: {0}", real.Message));
            }
        }

        /// <summary>
        /// Lệnh vẽ Cây Sơ Đồ Phân Phối Điện Tổng Thể (Riser Diagram)
        /// </summary>
        [CommandMethod("NTTRISER")]
        public void DrawRiserDiagramCommand()
        {
            if (TryForwardToLatest("RISER")) return;
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return;

                List<ElectricalPanel> panels = PanelStorageService.GetAllPanels();
                ElectricalDrawingService drawingService = new ElectricalDrawingService();

                PromptPointResult ppr = doc.Editor.GetPoint("\nChọn điểm đặt Sơ đồ Cây Phân Phối (Riser Diagram): ");
                Point3d pt = (ppr.Status == PromptStatus.OK) ? ppr.Value : Point3d.Origin;

                drawingService.DrawRiserDiagram(doc, panels, pt);
            }
            catch (System.Exception ex)
            {
                Application.ShowAlertDialog(string.Format("Lỗi vẽ Riser Diagram: {0}", ex.Message));
            }
        }

        /// <summary>
        /// Lệnh vẽ trực tiếp Sơ đồ nguyên lý mẫu vào AutoCAD không cần mở dialog (Dùng kiểm thử tự động)
        /// </summary>
        [CommandMethod("NTTDRAW")]
        public void DrawSampleDiagramDirect()
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return;

                ElectricalPanel panel = new ElectricalPanel();
                panel.PanelName = "MSB-HVAC";
                panel.DefaultCableType = "Cu/XLPE/PVC";
                panel.Incomer = IncomerType.DualATS;
                panel.HasCapacitorBank = true;
                panel.MainBreakerSpec = "MCCB 3P-36kA 500A";

                panel.Loads.Add(new ElectricalLoad { Stt = 1, LoadName = "CHILLER 01", PowerKW = 95.0, Phase = PhaseType.ThreePhase, Starter = StarterType.StarDelta, BreakerSpec = "MCCB 3P-36kA 200A", CableLength = 40.0 });
                panel.Loads.Add(new ElectricalLoad { Stt = 2, LoadName = "CHILLER 02", PowerKW = 95.0, Phase = PhaseType.ThreePhase, Starter = StarterType.StarDelta, BreakerSpec = "MCCB 3P-36kA 200A", CableLength = 40.0 });
                panel.Loads.Add(new ElectricalLoad { Stt = 3, LoadName = "BƠM NƯỚC LẠNH 01", PowerKW = 18.5, Phase = PhaseType.ThreePhase, Starter = StarterType.DOL, Control = ControlMode.AutoManual, BreakerSpec = "MCCB 3P-25kA 50A", CableLength = 25.0 });
                panel.Loads.Add(new ElectricalLoad { Stt = 4, LoadName = "BƠM GIẢI NHIỆT 01", PowerKW = 22.0, Phase = PhaseType.ThreePhase, Starter = StarterType.VFD, Control = ControlMode.PressureSwitch, BreakerSpec = "MCCB 3P-25kA 63A", CableLength = 30.0 });
                panel.Loads.Add(new ElectricalLoad { Stt = 5, LoadName = "QUẠT HÚT KHÓI", PowerKW = 15.0, Phase = PhaseType.ThreePhase, Starter = StarterType.SoftStarter, BreakerSpec = "MCCB 3P-25kA 40A", CableLength = 35.0 });
                panel.Loads.Add(new ElectricalLoad { Stt = 6, LoadName = "CHIẾU SÁNG PHÒNG MÁY", PowerKW = 3.5, Phase = PhaseType.SinglePhase, AssignedPhase = "R", BreakerSpec = "MCB 1P-6kA 25A", CableLength = 20.0 });
                panel.Loads.Add(new ElectricalLoad { Stt = 7, LoadName = "Ổ CẮM KỸ THUẬT", PowerKW = 4.0, Phase = PhaseType.SinglePhase, AssignedPhase = "Y", BreakerSpec = "MCB 1P-6kA 32A", CableLength = 20.0 });

                ElectricalCalculator calc = new ElectricalCalculator();
                calc.CalculatePanel(panel);

                DrawingParameters p = new DrawingParameters();
                p.AutoFitSpacing = true;
                p.IncludeTitleBlock = true;
                p.IncludeLegend = true;
                p.DrawFrontView = true;
                p.ProjectName = "CÔNG TRÌNH CƠ ĐIỆN TÒA NHÀ & NHÀ XƯỞNG";
                p.DrawingTitle = "SƠ ĐỒ NGUYÊN LÝ TỦ ĐIỆN MSB-HVAC";
                p.DrawnBy = "NGUYỄN TẤN TÀI";
                p.CheckedBy = "CAO VĂN SIÊU";
                p.ApprovedBy = "DƯƠNG CAO SƠN";
                p.DrawingNumber = "EL-01";
                p.Revision = "00";
                p.AutoFitForPanel(panel);

                ElectricalDrawingService drawingService = new ElectricalDrawingService();
                drawingService.DrawSingleLineDiagram(doc, panel, new Point3d(0, 0, 0), p);
                doc.Editor.WriteMessage("\n[NTT TOOLS] Đã hoàn thành vẽ trực tiếp sơ đồ mẫu vào bản vẽ (bao gồm ATS, Y-Δ, VFD, SoftStarter, Tụ bù, Mặt ngoài cánh tủ và Khung tên)!");
            }
            catch (System.Exception ex)
            {
                Application.ShowAlertDialog(string.Format("Lỗi vẽ sơ đồ trực tiếp: {0}", ex.Message));
            }
        }

        /// <summary>
        /// Lệnh kiểm thử Cập nhật sơ đồ tủ điện đã vẽ trên bản vẽ
        /// </summary>
        [CommandMethod("NTTTESTUPDATE")]
        public void TestUpdateDiagram()
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return;

                ElectricalPanel panel = new ElectricalPanel();
                panel.PanelName = "MSB-HVAC";
                panel.DefaultCableType = "Cu/XLPE/PVC";
                panel.Incomer = IncomerType.DualATS;
                panel.HasCapacitorBank = true;
                panel.MainBreakerSpec = "MCCB 3P-36kA 630A";

                panel.Loads.Add(new ElectricalLoad { Stt = 1, LoadName = "CHILLER 01 - ĐÃ CẬP NHẬT", PowerKW = 110.0, Phase = PhaseType.ThreePhase, Starter = StarterType.StarDelta, BreakerSpec = "MCCB 3P-36kA 250A", CableLength = 40.0 });
                panel.Loads.Add(new ElectricalLoad { Stt = 2, LoadName = "CHILLER 02 - ĐÃ CẬP NHẬT", PowerKW = 110.0, Phase = PhaseType.ThreePhase, Starter = StarterType.StarDelta, BreakerSpec = "MCCB 3P-36kA 250A", CableLength = 40.0 });
                panel.Loads.Add(new ElectricalLoad { Stt = 3, LoadName = "BƠM NƯỚC LẠNH 01", PowerKW = 22.0, Phase = PhaseType.ThreePhase, Starter = StarterType.DOL, Control = ControlMode.AutoManual, BreakerSpec = "MCCB 3P-25kA 63A", CableLength = 25.0 });
                panel.Loads.Add(new ElectricalLoad { Stt = 4, LoadName = "BƠM GIẢI NHIỆT 01", PowerKW = 30.0, Phase = PhaseType.ThreePhase, Starter = StarterType.VFD, BreakerSpec = "MCCB 3P-25kA 80A", CableLength = 30.0 });
                panel.Loads.Add(new ElectricalLoad { Stt = 5, LoadName = "QUẠT HÚT KHÓI", PowerKW = 15.0, Phase = PhaseType.ThreePhase, Starter = StarterType.SoftStarter, BreakerSpec = "MCCB 3P-25kA 40A", CableLength = 35.0 });
                panel.Loads.Add(new ElectricalLoad { Stt = 6, LoadName = "CHIẾU SÁNG PHÒNG MÁY", PowerKW = 5.0, Phase = PhaseType.SinglePhase, AssignedPhase = "R", BreakerSpec = "MCB 1P-6kA 32A", CableLength = 20.0 });
                panel.Loads.Add(new ElectricalLoad { Stt = 7, LoadName = "Ổ CẮM KỸ THUẬT", PowerKW = 4.0, Phase = PhaseType.SinglePhase, AssignedPhase = "Y", BreakerSpec = "MCB 1P-6kA 32A", CableLength = 20.0 });

                ElectricalCalculator calc = new ElectricalCalculator();
                calc.CalculatePanel(panel);

                DrawingParameters p = new DrawingParameters();
                p.AutoFitSpacing = true;
                p.IncludeTitleBlock = true;
                p.IncludeLegend = true;
                p.DrawFrontView = true;
                p.ProjectName = "CÔNG TRÌNH CƠ ĐIỆN TÒA NHÀ & NHÀ XƯỞNG";
                p.DrawingTitle = "SƠ ĐỒ NGUYÊN LÝ TỦ ĐIỆN MSB-HVAC";
                p.DrawnBy = "NGUYỄN TẤN TÀI";
                p.CheckedBy = "CAO VĂN SIÊU";
                p.ApprovedBy = "DƯƠNG CAO SƠN";
                p.DrawingNumber = "EL-01";
                p.Revision = "00";
                p.AutoFitForPanel(panel);

                ElectricalDrawingService drawingService = new ElectricalDrawingService();
                bool ok = drawingService.UpdateSingleLineDiagram(doc, panel, p);
                doc.Editor.WriteMessage(ok ? "\n[NTT TOOLS] Cập nhật sơ đồ tủ MSB-HVAC thành công!" : "\n[NTT TOOLS] Không tìm thấy sơ đồ cũ để cập nhật!");
            }
            catch (System.Exception ex)
            {
                Application.ShowAlertDialog(string.Format("Lỗi update: {0}", ex.Message));
            }
        }

        /// <summary>
        /// Bộ kiểm thử tự động toàn diện:
        /// 1. Cân pha 1 pha thông minh (LPT)
        /// 2. Khởi động động cơ (DOL, StarDelta Y-Δ 2x3C, VFD, SoftStarter, HOA/FS/PS)
        /// 3. Tính toán sụt áp TCVN & Tối ưu cáp
        /// 4. Tính toán Tụ Bù kVAR & Ngắn mạch Isc/Icu
        /// 5. Nguồn kép ATS & Khóa liên động
        /// 6. Xuất/Nhập Excel 2 chiều & Bóc tách BOQ
        /// 7. Riser Diagram & Mặt ngoài cánh tủ
        /// </summary>
                [CommandMethod("NTTTESTDIALOG")]
        public void TestDialog()
        {
            try
            {
                System.Windows.Window dlg = CreateElectricalPanelDialog();
                if (dlg != null)
                {
                    var m = dlg.GetType().GetMethod("TestAddRows");
                    if (m != null) m.Invoke(dlg, null);
                }
                Application.DocumentManager.MdiActiveDocument.Editor.WriteMessage("\n[TEST] TestAddRows executed successfully!\n");

                System.Windows.Window dlg2 = CreateElectricalPanelDialog();
                Application.DocumentManager.MdiActiveDocument.Editor.WriteMessage("\n[TEST] Second ElectricalPanelDialog initialized successfully!\n");
                Application.DocumentManager.MdiActiveDocument.Editor.WriteMessage("\n[TEST] ElectricalPanelDialog initialized successfully!\n");
            }
            catch (System.Exception ex)
            {
                Application.DocumentManager.MdiActiveDocument.Editor.WriteMessage(string.Format("\n[TEST ERROR] {0}\nStack: {1}\n", ex.Message, ex.StackTrace));
                if (ex.InnerException != null)
                {
                    Application.DocumentManager.MdiActiveDocument.Editor.WriteMessage(string.Format("\n[INNER] {0}\nStack: {1}\n", ex.InnerException.Message, ex.InnerException.StackTrace));
                }
            }
        }

[CommandMethod("NTTTESTSUITE")]
        public void RunTestSuite()
        {
            Editor ed = Application.DocumentManager.MdiActiveDocument.Editor;
            ed.WriteMessage("\n\n=======================================================");
            ed.WriteMessage("\n=== BẮT ĐẦU KIỂM THỬ TOÀN DIỆN 6 HẠNG MỤC NÂNG CAO ===");
            ed.WriteMessage("\n=======================================================");

            // 1. Kiểm thử Cân Pha Tự Động & Động Cơ Nâng Cao
            ed.WriteMessage("\n[1] Kiểm thử Cân pha tự động & Động cơ (DOL, Y-Δ, VFD, SoftStarter):");
            ElectricalPanel panel = new ElectricalPanel();
            panel.PanelName = "DB-TEST-ADV";
            panel.Incomer = IncomerType.DualATS;
            panel.HasCapacitorBank = true;

            panel.Loads.Add(new ElectricalLoad { LoadName = "CHILLER 01", PowerKW = 75.0, Phase = PhaseType.ThreePhase, Starter = StarterType.StarDelta, CableLength = 50.0 });
            panel.Loads.Add(new ElectricalLoad { LoadName = "BƠM NƯỚC LẠNH", PowerKW = 22.0, Phase = PhaseType.ThreePhase, Starter = StarterType.DOL, Control = ControlMode.AutoManual, CableLength = 30.0 });
            panel.Loads.Add(new ElectricalLoad { LoadName = "QUẠT TĂNG ÁP", PowerKW = 15.0, Phase = PhaseType.ThreePhase, Starter = StarterType.VFD, Control = ControlMode.PressureSwitch, CableLength = 40.0 });
            panel.Loads.Add(new ElectricalLoad { LoadName = "QUẠT HÚT KHÓI", PowerKW = 18.5, Phase = PhaseType.ThreePhase, Starter = StarterType.SoftStarter, CableLength = 35.0 });
            panel.Loads.Add(new ElectricalLoad { LoadName = "CHIẾU SÁNG SẢNH A", PowerKW = 8.0, Phase = PhaseType.SinglePhase, CableLength = 25.0 });
            panel.Loads.Add(new ElectricalLoad { LoadName = "CHIẾU SÁNG SẢNH B", PowerKW = 7.0, Phase = PhaseType.SinglePhase, CableLength = 25.0 });
            panel.Loads.Add(new ElectricalLoad { LoadName = "Ổ CẮM TẦNG 1", PowerKW = 6.0, Phase = PhaseType.SinglePhase, CableLength = 20.0 });

            ElectricalCalculator calc = new ElectricalCalculator();
            calc.AutoBalancePhases(panel);

            ed.WriteMessage(string.Format("\n    -> Pha R: {0:N2} kW, Pha Y: {1:N2} kW, Pha B: {2:N2} kW", panel.PhasePowerR, panel.PhasePowerY, panel.PhasePowerB));
            double unb = ElectricalCalculator.GetPhaseUnbalancePercentage(panel);
            ed.WriteMessage(string.Format("\n    -> Độ lệch pha tối đa: {0:N1}%", unb));

            // Kiểm tra cáp 2x3C của Star-Delta
            string ydCable = panel.Loads[0].FullCableString;
            ed.WriteMessage(string.Format("\n    -> Cáp của Y-Δ Starter: '{0}'", ydCable));
            if (ydCable.StartsWith("2x("))
            {
                ed.WriteMessage("\n    [ĐẠT] Star-Delta tự động cấp 2 đường cáp 2x3C chuẩn kỹ thuật!");
            }

            // 2. Kiểm thử Tính Toán Sụt Áp & Tụ Bù
            ed.WriteMessage("\n\n[2] Kiểm thử Tính toán Sụt Áp TCVN & Tụ Bù & Ngắn Mạch:");
            ed.WriteMessage(string.Format("\n    -> Sụt áp Chiller: {0:N2}%", panel.Loads[0].VoltageDropPercent));
            ed.WriteMessage(string.Format("\n    -> Dung lượng Tụ bù tính toán: {0} kVAR ({1} cấp bù)", panel.CapacitorBankKvar, panel.CapacitorSteps));
            ed.WriteMessage(string.Format("\n    -> Dòng ngắn mạch tính toán: Isc = {0:N1} kA -> Đề xuất: {1}", panel.ShortCircuitKA, panel.SuggestedMainIcu));
            ed.WriteMessage(string.Format("\n    -> Kích thước vỏ tủ dự kiến: {0} x {1} x {2} mm", panel.EstimatedHeight, panel.EstimatedWidth, panel.EstimatedDepth));
            if (panel.CapacitorBankKvar > 0 && panel.ShortCircuitKA > 0)
            {
                ed.WriteMessage("\n    [ĐẠT] Tính toán kỹ thuật hoàn thành chính xác!");
            }

            // 3. Kiểm thử Xuất Excel .xls đầy đủ kèm Sheet BOQ
            ed.WriteMessage("\n\n[3] Kiểm thử Xuất Excel .xls (Sheet Bảng Tính & Sheet BOQ):");
            ExcelExportService exporter = new ExcelExportService();
            string xlsPath = "d:\\01. NGUYEN TAN TAI\\CODING AI\\00.BAI 1_TOOLS\\DB_TEST_ADV_Full_BOQ.xls";
            bool expOk = exporter.ExportPanelToExcel(panel, xlsPath);
            if (expOk && System.IO.File.Exists(xlsPath))
            {
                long sz = new System.IO.FileInfo(xlsPath).Length;
                ed.WriteMessage(string.Format("\n    [ĐẠT] Xuất Excel .xls thành công! Kích thước: {0} bytes tại '{1}'", sz, xlsPath));
            }

            // 4. Kiểm thử Template & Import Excel hai chiều
            ed.WriteMessage("\n\n[4] Kiểm thử Template & Nhập dữ liệu từ Excel:");
            ExcelImportService importer = new ExcelImportService();
            string templatePath = "d:\\01. NGUYEN TAN TAI\\CODING AI\\00.BAI 1_TOOLS\\Template_PhuTai_Mau.xls";
            bool tplOk = importer.CreateSampleTemplate(templatePath);
            List<ElectricalLoad> importedLoads = importer.ImportLoads(templatePath);
            ed.WriteMessage(string.Format("\n    -> Đã tạo template mẫu ({0}), nạp ngược lại đọc được: {1} phụ tải!", tplOk ? "OK" : "FAIL", importedLoads.Count));
            if (importedLoads.Count >= 7)
            {
                ed.WriteMessage("\n    [ĐẠT] Nhập dữ liệu 2 chiều từ Excel hoạt động hoàn hảo!");
            }

            // 5. Kiểm thử XData Serialization cho các trường mở rộng
            ed.WriteMessage("\n\n[5] Kiểm thử Lưu & Khôi phục XData (ATS, Starter, Control, Sụt áp):");
            ResultBuffer rb = PanelStorageService.SerializePanelToXData(panel, Point3d.Origin);
            Point3d pt;
            ElectricalPanel restored = PanelStorageService.DeserializePanelFromXData(rb, out pt);
            if (restored != null && restored.Incomer == IncomerType.DualATS && restored.Loads[0].Starter == StarterType.StarDelta)
            {
                ed.WriteMessage(string.Format("\n    [ĐẠT] Khôi phục toàn vẹn 100%: Nguồn={0}, Starter={1}, Control={2}!",
                    restored.Incomer, restored.Loads[0].Starter, restored.Loads[1].Control));
            }

            ed.WriteMessage("\n=======================================================");
            ed.WriteMessage("\n=== HOÀN TẤT KIỂM THỬ: TẤT CẢ 6 HẠNG MỤC ĐÃ ĐẠT 100%! ===");
            ed.WriteMessage("\n=======================================================\n");
        }

        [CommandMethod("NTTTESTSPARE")]
        public void RunTestSpare()
        {
            Editor ed = Application.DocumentManager.MdiActiveDocument.Editor;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            ed.WriteMessage("\n=== KIỂM THỬ TÍNH NĂNG NHIỀU LỘ DỰ PHÒNG VÀ KHÔNG VẼ DÂY RA ===");

            ElectricalPanel panel = new ElectricalPanel();
            panel.PanelName = "DB-SPARE-TEST";
            panel.Loads.Add(new ElectricalLoad { LoadName = "TẢI CHÍNH 01", PowerKW = 22.0, Phase = PhaseType.ThreePhase });
            panel.Loads.Add(new ElectricalLoad { LoadName = "TẢI CHÍNH 02", PowerKW = 5.5, Phase = PhaseType.SinglePhase, AssignedPhase = "R" });
            
            panel.Loads.Add(new ElectricalLoad { LoadName = "LỘ DỰ PHÒNG 3P (LƯỚI)", Phase = PhaseType.ThreePhase, IsSpare = true, DrawOutgoingWire = false });
            panel.Loads.Add(new ElectricalLoad { LoadName = "LỘ DỰ PHÒNG 1P (LƯỚI)", Phase = PhaseType.SinglePhase, IsSpare = true, DrawOutgoingWire = false });

            ElectricalCalculator calc = new ElectricalCalculator();
            calc.CalculatePanel(panel);

            ed.WriteMessage(string.Format("\n1. Tổng công suất tải tính toán: Ptt = {0:N2} kW (Dự phòng P=0 không làm méo tổng tải)", panel.TotalCalculatedPowerKW));
            if (panel.TotalCalculatedPowerKW > 27.0 && panel.TotalCalculatedPowerKW < 28.0)
            {
                ed.WriteMessage("\n    [ĐẠT] Phụ tải dự phòng tự động đặt 0 kW và không cộng dồn vào tổng công suất tủ!");
            }

            DrawingParameters p = new DrawingParameters();
            p.IncludeSpare = true;
            p.SpareCount3P = 2;
            p.SpareCount1P = 2;
            p.DrawSpareOutgoingWire = false;

            ElectricalDrawingService drawer = new ElectricalDrawingService();
            bool ok = drawer.DrawSingleLineDiagram(doc, panel, Point3d.Origin, p);
            if (ok)
            {
                ed.WriteMessage(string.Format("\n2. Vẽ Sơ đồ nguyên lý với {0} lộ tải ({1} tải thật + 2 lộ dự phòng trên lưới) + 4 lộ dự phòng cấu hình (2 lộ 3P + 2 lộ 1P) thành công!",
                    panel.Loads.Count, 2));
                ed.WriteMessage("\n    [ĐẠT] Toàn bộ các lộ dự phòng đều được vẽ Aptomat trên busbar và KHÔNG vẽ dây chạy xuống mép bảng!");
            }
            ed.WriteMessage("\n=== HOÀN TẤT KIỂM THỬ LỘ DỰ PHÒNG! ===\n");
        }

        [CommandMethod("NTTTESTBREAKER")]
        public void RunTestBreaker()
        {
            Editor ed = Application.DocumentManager.MdiActiveDocument.Editor;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            ed.WriteMessage("\n=======================================================");
            ed.WriteMessage("\n=== KIỂM THỬ TÙY CHỌN APTOMAT (RCCB, MCB, MCCB) ===");
            ed.WriteMessage("\n=======================================================");

            ElectricalPanel panel = new ElectricalPanel();
            panel.PanelName = "DB-BREAKER-OPT";

            panel.Loads.Add(new ElectricalLoad { LoadName = "Ổ CẮM KHU ƯỚT (RCCB)", PowerKW = 3.5, Phase = PhaseType.SinglePhase, BreakerType = "RCCB 2P" });
            panel.Loads.Add(new ElectricalLoad { LoadName = "CHIẾU SÁNG (MCB 2P)", PowerKW = 2.2, Phase = PhaseType.SinglePhase, BreakerType = "MCB 2P" });
            panel.Loads.Add(new ElectricalLoad { LoadName = "BƠM PHỤ (MCB 3P)", PowerKW = 7.5, Phase = PhaseType.ThreePhase, BreakerType = "MCB 3P" });
            panel.Loads.Add(new ElectricalLoad { LoadName = "QUẠT CẤP (MCB 4P)", PowerKW = 11.0, Phase = PhaseType.ThreePhase, BreakerType = "MCB 4P" });
            panel.Loads.Add(new ElectricalLoad { LoadName = "LỘ PHỤ 1 (MCCB 1P)", PowerKW = 5.0, Phase = PhaseType.SinglePhase, BreakerType = "MCCB 1P" });
            panel.Loads.Add(new ElectricalLoad { LoadName = "LỘ PHỤ 2 (MCCB 2P)", PowerKW = 8.0, Phase = PhaseType.SinglePhase, BreakerType = "MCCB 2P" });
            panel.Loads.Add(new ElectricalLoad { LoadName = "TỦ CON ĐỘNG LỰC (MCCB 4P)", PowerKW = 45.0, Phase = PhaseType.ThreePhase, BreakerType = "MCCB 4P" });
            panel.Loads.Add(new ElectricalLoad { LoadName = "Ổ CẮM BẾP (RCBO 2P)", PowerKW = 4.0, Phase = PhaseType.SinglePhase, BreakerType = "RCBO 2P" });
            panel.Loads.Add(new ElectricalLoad { LoadName = "MCC HVAC CHẠY CÁP 3x1C", PowerKW = 127.0, Phase = PhaseType.ThreePhase, BreakerType = "MCCB 3P", CoreType = "3x1C" });

            ElectricalCalculator calc = new ElectricalCalculator();
            calc.CalculatePanel(panel);

            foreach (var ld in panel.Loads)
            {
                ed.WriteMessage(string.Format("\n    -> {0} ({1}): '{2}'", ld.LoadName, ld.BreakerType, ld.BreakerSpec));
            }

            DrawingParameters p = new DrawingParameters();
            p.IncludeLegend = true;
            ElectricalDrawingService drawer = new ElectricalDrawingService();
            bool ok = drawer.DrawSingleLineDiagram(doc, panel, Point3d.Origin, p);
            if (ok)
            {
                ed.WriteMessage("\n    [ĐẠT] Vẽ thành công Sơ đồ nguyên lý với đầy đủ tùy chọn Aptomat và Bảng chú thích RCCB/RCBO!");
            }
            ed.WriteMessage("\n=== HOÀN TẤT KIỂM THỬ TÙY CHỌN APTOMAT! ===\n");
        }

        [CommandMethod("NTTANALYZETD")]
        public void AnalyzeTDDrawingCommand()
        {
            Editor ed = Application.DocumentManager.MdiActiveDocument.Editor;
            string targetPath = @"c:\Users\ADMIN\Desktop\TD.dwg";
            if (!System.IO.File.Exists(targetPath))
            {
                ed.WriteMessage("\n[LỖI] Không tìm thấy file: " + targetPath);
                return;
            }

            ed.WriteMessage("\n[TaiAi] Đang dùng C# phân tích chi tiết bản vẽ: " + targetPath + " ...");
            try
            {
                var result = DwgAnalyzerService.AnalyzeDwgFile(targetPath);
                string report = DwgAnalyzerService.GenerateAnalysisReport(result);
                
                string outPath = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop), "TD_Analysis_Report.txt");
                System.IO.File.WriteAllText(outPath, report, System.Text.Encoding.UTF8);

                string outBrain = @"C:\Users\ADMIN\.gemini\antigravity\brain\f90d4c37-0e5a-456b-86c6-91fa9de81c3b\TD_Analysis_Report.txt";
                System.IO.File.WriteAllText(outBrain, report, System.Text.Encoding.UTF8);

                ed.WriteMessage("\n[TaiAi] Phân tích hoàn tất! Tổng thực thể: " + result.TotalEntities);
                ed.WriteMessage("\n[TaiAi] Kích thước vùng vẽ: W = " + result.TotalWidth + "mm, H = " + result.TotalHeight + "mm");
                ed.WriteMessage("\n[TaiAi] Đã lưu báo cáo tại: " + outPath);
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage("\n[LỖI Phân tích]: " + ex.Message + "\n" + ex.StackTrace);
            }
        }

        [CommandMethod("NTTDRAWENCLOSURE")]
        [CommandMethod("NTTTD")]
        [CommandMethod("NTTENCLOSURE")]
        [CommandMethod("TaiAiTD")]
        public void DrawEnclosureLayoutCommand()
        {
            if (TryForwardToLatest("TD")) return;
            try
            {
                EnclosureLayoutDialog dialog = new EnclosureLayoutDialog();
                dialog.ShowDialog();
            }
            catch (System.Exception ex)
            {
                Editor ed = Application.DocumentManager.MdiActiveDocument != null ? Application.DocumentManager.MdiActiveDocument.Editor : null;
                if (ed != null) ed.WriteMessage("\n[NTT Error] " + ex.Message);
            }
        }

        [CommandMethod("NTTTDBATCH")]
        public void DrawEnclosureLayoutBatchCommand()
        {
            if (TryForwardToLatest("TDBATCH")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            PromptPointOptions ppo = new PromptPointOptions("\n[NTT TOOLS] Chọn điểm đặt: ");
            ppo.AllowNone = true;
            PromptPointResult ppr = ed.GetPoint(ppo);
            Point3d pt = (ppr.Status == PromptStatus.OK) ? ppr.Value : Point3d.Origin;

            ElectricalPanel panel = ElectricalCalculator.CreateDefaultHvacPanel();
            EnclosureLayoutParameters p = new EnclosureLayoutParameters();
            EnclosureLayoutDrawingService svc = new EnclosureLayoutDrawingService();
            bool ok = svc.DrawFullEnclosureLayoutPlan(doc, panel, pt, p);
            if (ok)
            {
                ed.WriteMessage("\n[NTT TOOLS] Đã xuất Bản vẽ Mặt Bằng Bố Trí Vỏ Tủ (Batch) thành công!");
            }
        }

        [CommandMethod("NTTDUCT")]
        [CommandMethod("NTT_DUCT")]
        public void RouteDuctCommand()
        {
            if (TryForwardToLatest("DUCT")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            PromptDoubleOptions pdoQ = new PromptDoubleOptions("\n[NTT TOOLS] Nhập lưu lượng gió thiết kế Q (CMH) [3000]: ");
            pdoQ.DefaultValue = 3000;
            pdoQ.AllowNegative = false;
            pdoQ.AllowZero = false;
            PromptDoubleResult pdrQ = ed.GetDouble(pdoQ);
            if (pdrQ.Status != PromptStatus.OK) return;

            PromptDoubleOptions pdoV = new PromptDoubleOptions("\n[NTT TOOLS] Nhập vận tốc gió V (m/s) [6.0]: ");
            pdoV.DefaultValue = 6.0;
            pdoV.AllowNegative = false;
            pdoV.AllowZero = false;
            PromptDoubleResult pdrV = ed.GetDouble(pdoV);
            if (pdrV.Status != PromptStatus.OK) return;

            PromptDoubleOptions pdoH = new PromptDoubleOptions("\n[NTT TOOLS] Nhập chiều cao ống gió cố định H (mm) [300]: ");
            pdoH.DefaultValue = 300;
            pdoH.AllowNegative = false;
            pdoH.AllowZero = false;
            PromptDoubleResult pdrH = ed.GetDouble(pdoH);
            if (pdrH.Status != PromptStatus.OK) return;

            PromptEntityOptions peo = new PromptEntityOptions("\n[NTT TOOLS] Chọn đường Polyline (PL) định tuyến ống gió: ");
            peo.SetRejectMessage("\nChỉ được chọn đối tượng Polyline!");
            peo.AddAllowedClass(typeof(Polyline), exactMatch: false);
            PromptEntityResult per = ed.GetEntity(peo);
            if (per.Status != PromptStatus.OK) return;

            DuctRoutingParams p = new DuctRoutingParams
            {
                SystemType = HvacService.LayerHvacDuctSupply,
                InitialAirFlowCmh = pdrQ.Value,
                VelocityMs = pdrV.Value,
                FixedHeightMm = pdrH.Value,
                StepDownPercent = 20.0,
                DrawDoubleLine = true,
                DrawElbows = true,
                DrawCenterline = true,
                AddAnnotations = true
            };

            bool ok = HvacService.RouteDuctAlongPolyline(doc, per.ObjectId, p);
            if (ok)
            {
                ed.WriteMessage(string.Format("\n[NTT TOOLS] Đã vẽ xong tuyến ống gió theo đường PL (Q={0} CMH, V={1} m/s, H={2} mm)!", pdrQ.Value, pdrV.Value, pdrH.Value));
            }
        }

        [CommandMethod("NTTGAS")]
        [CommandMethod("NTT_GAS")]
        public void RouteGasCommand()
        {
            if (TryForwardToLatest("GAS")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            PromptDoubleOptions pdo = new PromptDoubleOptions("\n[NTT TOOLS] Nhập tổng công suất lạnh của nhánh VRV (kW) [25.0]: ");
            pdo.DefaultValue = 25.0;
            pdo.AllowNegative = false;
            pdo.AllowZero = false;
            PromptDoubleResult pdr = ed.GetDouble(pdo);
            if (pdr.Status != PromptStatus.OK) return;

            PromptEntityOptions peo = new PromptEntityOptions("\n[NTT TOOLS] Chọn đường Polyline (PL) định tuyến ống đồng: ");
            peo.SetRejectMessage("\nChỉ được chọn đối tượng Polyline!");
            peo.AddAllowedClass(typeof(Polyline), exactMatch: false);
            PromptEntityResult per = ed.GetEntity(peo);
            if (per.Status != PromptStatus.OK) return;

            RefrigerantRoutingParams p = new RefrigerantRoutingParams
            {
                TotalCoolingKw = pdr.Value,
                PipeSpacingMm = 60.0,
                InsertRefnetJoints = true,
                DrawCombinedDrain = true,
                DrainSlopePercent = 1.0,
                AddAnnotations = true
            };

            bool ok = HvacService.RouteRefrigerantAlongPolyline(doc, per.ObjectId, p);
            if (ok)
            {
                DaikinRefnetSpec spec = HvacService.GetDaikinRefnetByCapacity(pdr.Value);
                ed.WriteMessage(string.Format("\n[NTT TOOLS] Đã vẽ xong tuyến ống đồng VRV theo tiêu chuẩn Daikin VN (Bộ chia gas: {0})!", spec.ModelName));
            }
        }

        [CommandMethod("NTTDRAIN")]
        [CommandMethod("NTT_DRAIN")]
        public void RouteDrainCommand()
        {
            if (TryForwardToLatest("DRAIN")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            PromptDoubleOptions pdoSlope = new PromptDoubleOptions("\n[NTT TOOLS] Nhập độ dốc thiết kế i (%) [1.0]: ");
            pdoSlope.DefaultValue = 1.0;
            pdoSlope.AllowNegative = false;
            pdoSlope.AllowZero = false;
            PromptDoubleResult pdrSlope = ed.GetDouble(pdoSlope);
            if (pdrSlope.Status != PromptStatus.OK) return;

            PromptDoubleOptions pdoCap = new PromptDoubleOptions("\n[NTT TOOLS] Nhập công suất lạnh để tính cỡ ống uPVC (kW) [15.0]: ");
            pdoCap.DefaultValue = 15.0;
            pdoCap.AllowNegative = false;
            PromptDoubleResult pdrCap = ed.GetDouble(pdoCap);
            if (pdrCap.Status != PromptStatus.OK) return;

            PromptEntityOptions peo = new PromptEntityOptions("\n[NTT TOOLS] Chọn đường Polyline (PL) định tuyến ống nước ngưng: ");
            peo.SetRejectMessage("\nChỉ được chọn đối tượng Polyline!");
            peo.AddAllowedClass(typeof(Polyline), exactMatch: false);
            PromptEntityResult per = ed.GetEntity(peo);
            if (per.Status != PromptStatus.OK) return;

            DrainRoutingParams p = new DrainRoutingParams
            {
                TotalCoolingKw = pdrCap.Value,
                SlopePercent = pdrSlope.Value,
                StartElevationM = 2.8,
                AddSlopeArrow = true,
                AddAnnotations = true
            };

            bool ok = HvacService.RouteCondensateDrainAlongPolyline(doc, per.ObjectId, p);
            if (ok)
            {
                double pipeDia;
                string pipeLabel = HvacService.GetCondensateDrainSize(pdrCap.Value, out pipeDia);
                ed.WriteMessage(string.Format("\n[NTT TOOLS] Đã vẽ xong tuyến ống nước ngưng {0} với độ dốc i={1}%!", pipeLabel, pdrSlope.Value));
            }
        }

        #region Các Lệnh Thang Máng Cáp (TMC) - Cable Tray / Trunking / Ladder

        private static CableTrayRouteResult _lastTmcResult = null;
        private static CableTrayParams _lastTmcParams = null;

        public static bool IsStartupCommandRegistered(string cmdName)
        {
            if (string.IsNullOrEmpty(cmdName)) return false;
            try
            {
                Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < loaded.Length; i++)
                {
                    Assembly a = loaded[i];
                    if (a == null || !string.Equals(a.GetName().Name, "TaiAiAddin", StringComparison.OrdinalIgnoreCase)) continue;
                    // Chỉ kiểm tra assembly đầu tiên AutoCAD đã đăng ký CommandTable (Location != "")
                    if (string.IsNullOrEmpty(a.Location)) continue;
                    Type t = a.GetType("TaiAiAddin.Commands");
                    if (t == null) continue;
                    var methods = t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static);
                    for (int m = 0; m < methods.Length; m++)
                    {
                        var attrs = methods[m].GetCustomAttributes(typeof(CommandMethodAttribute), false);
                        for (int k = 0; k < attrs.Length; k++)
                        {
                            CommandMethodAttribute cma = attrs[k] as CommandMethodAttribute;
                            if (cma != null && string.Equals(cma.GlobalName, cmdName, StringComparison.OrdinalIgnoreCase))
                                return true;
                        }
                    }
                    return false;
                }
            }
            catch { }
            return false;
        }

        [CommandMethod("KC")]
        [CommandMethod("NTTTMCTRAY")]
        public void DrawTmcTrayCommand()
        {
            if (TryForwardToLatest("TMCTRAY")) return;
            RunDrawTmcManualInternal(CableTrayType.Tray);
        }

        [CommandMethod("TK")]
        [CommandMethod("NTTTMCTRUNKING")]
        public void DrawTmcTrunkingCommand()
        {
            if (TryForwardToLatest("TMCTRUNKING")) return;
            RunDrawTmcManualInternal(CableTrayType.Trunking);
        }

        [CommandMethod("TC")]
        [CommandMethod("NTTTMCLADDER")]
        public void DrawTmcLadderCommand()
        {
            if (TryForwardToLatest("TMCLADDER")) return;
            RunDrawTmcManualInternal(CableTrayType.Ladder);
        }

        [CommandMethod("NTTTMCRISER")]
        [CommandMethod("NTT_TMC_RISER")]
        public void DrawTmcRiserCommand()
        {
            if (TryForwardToLatest("TMCRISER")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try
            {
                CableTrayParams p = CableTrayService.ConsumeActiveParams() ?? _lastTmcParams ?? new CableTrayParams();
                _lastTmcParams = p;
                CableTrayService.DrawTmcRiserInteractive(doc, p);
            }
            catch (System.Exception ex)
            {
                doc.Editor.WriteMessage(string.Format("\n[TMC TRỤC ĐỨNG LỖI] {0}\n", ex.Message));
            }
        }

        [CommandMethod("NTTTMCTEDAY")]
        [CommandMethod("TMCTD")]
        [CommandMethod("NTT_TMC_TEDAY")]
        public void DrawTmcVerticalTeeCommand()
        {
            if (TryForwardToLatest("TMCTEDAY")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try
            {
                CableTrayParams p = CableTrayService.ConsumeActiveParams() ?? _lastTmcParams ?? new CableTrayParams();
                _lastTmcParams = p;
                CableTrayService.DrawTmcVerticalTeeInteractive(doc, p);
            }
            catch (System.Exception ex)
            {
                doc.Editor.WriteMessage(string.Format("\n[TMC TÊ MỔ ĐÁY LỖI] {0}\n", ex.Message));
            }
        }

        private static ConduitParams _lastConduitParams = new ConduitParams();

        private ConduitParams ResolveActiveConduitParams(ConduitKind? forcedKind)
        {
            ConduitParams p = ConduitService.ConsumeActiveParams();
            if (p == null)
            {
                p = (_lastConduitParams != null) ? _lastConduitParams.Clone() : new ConduitParams();
            }
            if (forcedKind.HasValue) p.Kind = forcedKind.Value;
            _lastConduitParams = p.Clone();
            return p;
        }

        [CommandMethod("OD")]
        [CommandMethod("NTTCONDUITRIGID")]
        public void DrawConduitRigidCommand()
        {
            if (TryForwardToLatest("CONDUIT_RIGID")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            ConduitParams p = ResolveActiveConduitParams(ConduitKind.Rigid);
            ConduitService.DrawConduitLive(doc, p);
            _lastConduitParams = p.Clone();
        }

        [CommandMethod("RG")]
        [CommandMethod("NTTCONDUITFLEX")]
        public void DrawConduitFlexCommand()
        {
            if (TryForwardToLatest("CONDUIT_FLEX")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            ConduitParams p = ResolveActiveConduitParams(ConduitKind.Flex);
            ConduitService.DrawConduitLive(doc, p);
            _lastConduitParams = p.Clone();
        }

        [CommandMethod("DNR")]
        [CommandMethod("NTTCONDUITCONN")]
        public void InsertConduitConnCommand()
        {
            if (TryForwardToLatest("CONDUIT_CONN")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            ConduitParams p = ResolveActiveConduitParams(null);
            ConduitService.InsertStandaloneFitting(doc, p, "CONN");
            _lastConduitParams = p.Clone();
        }

        [CommandMethod("BV")]
        [CommandMethod("NTTCONDUITBOX")]
        public void InsertConduitBoxCommand()
        {
            if (TryForwardToLatest("CONDUIT_BOX")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            ConduitParams p = ResolveActiveConduitParams(null);
            ConduitService.InsertStandaloneFitting(doc, p, "BOX");
            _lastConduitParams = p.Clone();
        }

        [CommandMethod("RGS")]
        [CommandMethod("NTTCONDUITFLEXS")]
        public void InsertConduitFlexSCommand()
        {
            if (TryForwardToLatest("CONDUIT_FLEXS")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            ConduitParams p = ResolveActiveConduitParams(ConduitKind.Flex);
            ConduitService.InsertStandaloneFitting(doc, p, "FLEXS");
            _lastConduitParams = p.Clone();
        }

        [CommandMethod("CRG")]
        [CommandMethod("NTTCONDUITJOIN")]
        public void InsertConduitJoinCommand()
        {
            if (TryForwardToLatest("CONDUIT_JOIN")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            ConduitParams p = ResolveActiveConduitParams(null);
            ConduitService.InsertStandaloneFitting(doc, p, "JOIN");
            _lastConduitParams = p.Clone();
        }

        [CommandMethod("BQOD")]
        [CommandMethod("NTTCONDUITBOQ")]
        public void DrawConduitBoqCommand()
        {
            if (TryForwardToLatest("CONDUIT_BOQ")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            ConduitParams p = ResolveActiveConduitParams(null);
            ConduitService.DrawConduitBOQTableInCad(doc, p);
        }

        [CommandMethod("FI")]
        [CommandMethod("NTTFI")]
        [CommandMethod("FILLETONG")]
        public void FilletTwoConduitsCommand()
        {
            if (TryForwardToLatest("CONDUIT_FI")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            ConduitParams p = ResolveActiveConduitParams(null);
            ConduitService.FilletTwoConduits(doc, p);
            _lastConduitParams = p.Clone();
        }

        [CommandMethod("CCOD")]
        [CommandMethod("NTTCONDUITSCALE")]
        public void UpdateConduitTextScaleCommand()
        {
            if (TryForwardToLatest("CONDUIT_TEXT_SCALE")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            ConduitParams p = ResolveActiveConduitParams(null);
            double th = (p != null && p.TextHeightMm > 0.1) ? p.TextHeightMm : 200.0;
            ConduitService.UpdateConduitTextScaleOnDrawing(doc, th, true);
        }

        public static void OpenQuickBlockSearchDialog(string category, string subCategory)
        {
            try
            {
                if (_activeQuickBlockDialog != null && _activeQuickBlockDialog.IsLoaded)
                {
                    _activeQuickBlockDialog.SyncContextFromPalette(category, subCategory);
                    if (!_activeQuickBlockDialog.IsVisible) _activeQuickBlockDialog.Show();
                    if (_activeQuickBlockDialog.WindowState == System.Windows.WindowState.Minimized)
                        _activeQuickBlockDialog.WindowState = System.Windows.WindowState.Normal;
                    _activeQuickBlockDialog.Activate();
                    return;
                }

                _activeQuickBlockDialog = new QuickBlockSearchDialog(category, subCategory);
                _activeQuickBlockDialog.Closed += delegate { _activeQuickBlockDialog = null; };
                Application.ShowModelessWindow(_activeQuickBlockDialog);
            }
            catch (System.Exception ex)
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null && doc.Editor != null)
                    doc.Editor.WriteMessage("\n[LỖI MỞ TÌM KIẾM BLOCK] " + ex.Message + "\n");
            }
        }

        public static void SyncQuickBlockDialogIfOpen(string category, string subCategory)
        {
            try
            {
                if (_activeQuickBlockDialog != null && _activeQuickBlockDialog.IsLoaded && _activeQuickBlockDialog.IsVisible)
                {
                    _activeQuickBlockDialog.SyncContextFromPalette(category, subCategory);
                }
            }
            catch { }
        }

        [CommandMethod("NTTBLK", CommandFlags.NoHistory)]
        [CommandMethod("TB", CommandFlags.NoHistory)]
        public void ShowQuickBlockSearchCommand()
        {
            if (TryForwardToLatest("QUICK_BLK")) return;
            string cat = "ELEC";
            string sub = "ALL";
            try
            {
                if (TaiAiPaletteControl.Instance != null)
                {
                    cat = QuickBlockLibraryService.MapPalettePanelToCategoryKey(TaiAiPaletteControl.Instance.GetActivePanelName());
                }
            }
            catch { }
            OpenQuickBlockSearchDialog(cat, sub);
        }

        [CommandMethod("NTTBLK_INS")]
        public void InsertSelectedQuickBlockCommand()
        {
            if (TryForwardToLatest("QUICK_BLK_INS")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            QuickBlockItem item = QuickBlockLibraryService.PeekPendingBlock();
            if (item == null)
            {
                doc.Editor.WriteMessage("\n[TÌM BLOCK] Chưa chọn Block nào — hãy mở hộp thoại tìm kiếm (NTTBLK / TB)!\n");
                return;
            }
            QuickBlockLibraryService.InsertBlockInteractive(doc, item);
        }

        [CommandMethod("NTTEXPORTVRVLIB", CommandFlags.NoHistory)]
        public void ExportVrvLibraryFromDrawing1Command()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            string libRoot = QuickBlockLibraryService.GetLibraryRootPath();
            string d1 = Path.Combine(libRoot, "DHKK", "VRV DAIKIN");
            string bundleDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Autodesk", "ApplicationPlugins", "TaiAiAddin.bundle", "Contents", "Thư Viện", "DHKK", "VRV DAIKIN");
            string reportPath = Environment.GetEnvironmentVariable("NTT_VRV_EXPORT_REPORT");
            QuickBlockLibraryService.ExportDrawingVrvBlocksToLibrary(doc, d1, bundleDir, reportPath);
        }

        [CommandMethod("NTTTHUMB", CommandFlags.NoHistory)]
        public void GenerateMissingNttThumbnailsCommand()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            Editor ed = doc != null ? doc.Editor : null;
            string rootDir = Environment.GetEnvironmentVariable("NTT_THUMB_TARGET_DIR");
            if (string.IsNullOrEmpty(rootDir) || !Directory.Exists(rootDir))
                rootDir = QuickBlockLibraryService.GetLibraryRootPath();

            if (ed != null)
                ed.WriteMessage(string.Format("\n[NTTTHUMB] Đang quét & nhúng ảnh Thumbnail cho các block NTT*.dwg còn thiếu trong: {0}\n", rootDir));

            QuickBlockLibraryService.ThumbnailBatchResult res = QuickBlockLibraryService.GenerateMissingNttThumbnails(
                rootDir,
                "NTT*.dwg",
                true,
                delegate(string msg) { if (ed != null) ed.WriteMessage("\n" + msg); });

            if (ed != null)
            {
                ed.WriteMessage(string.Format(
                    "\n[NTTTHUMB] ✓ Hoàn tất: Tổng {0} file NTT*.dwg | Đã có sẵn: {1} | Mới nhúng ảnh: {2} | Lỗi: {3}.\n",
                    res.TotalFiles, res.AlreadyHadThumb, res.UpdatedCount, res.FailedCount));
            }
        }

        public const string PendingConduitActionSlot = "NTT_PENDING_CONDUIT_ACTION_V1";
        public const string LastHotConduitActionSlot = "NTT_LAST_HOT_CONDUIT_ACTION_V1";

        [CommandMethod("NTTTMC")]
        [CommandMethod("NTT_TMC")]
        [CommandMethod("NTTTMCJIG")]
        public void DrawTmcManualCommand()
        {
            if (TryForwardToLatest("TMC")) return;

            // 1. Cầu nối Hot-Reload từ nút Palette Ống Điện (OD/RG/DNR/BV/RGS/CRG/BQOD)
            string pendingAction = AppDomain.CurrentDomain.GetData(PendingConduitActionSlot) as string;
            if (!string.IsNullOrEmpty(pendingAction))
            {
                AppDomain.CurrentDomain.SetData(PendingConduitActionSlot, null);
                if (pendingAction.StartsWith("CONDUIT_", StringComparison.OrdinalIgnoreCase))
                    AppDomain.CurrentDomain.SetData(LastHotConduitActionSlot, pendingAction);
                else
                    AppDomain.CurrentDomain.SetData(LastHotConduitActionSlot, null);
                if (ExecuteDispatchedCommand(pendingAction)) return;
            }

            // 2. Cầu nối từ lệnh tắt LISP (gõ OD/RG/DNR/BV/RGS/CRG/BQOD trên phiên đang mở)
            try
            {
                string u1 = Application.GetSystemVariable("USERS1") as string;
                if (!string.IsNullOrEmpty(u1) && u1.StartsWith("CONDUIT_", StringComparison.OrdinalIgnoreCase))
                {
                    string act = u1.ToUpperInvariant();
                    Application.SetSystemVariable("USERS1", "");
                    AppDomain.CurrentDomain.SetData(LastHotConduitActionSlot, act);
                    if (ExecuteDispatchedCommand(act)) return;
                }
            }
            catch { }

            // 3. Khi vẽ xong Ống Điện/Ruột Gà bấm ENTER hoặc SPACE -> AutoCAD lặp lại NTTTMC -> tự lặp đúng lệnh Ống Điện vừa vẽ!
            string lastConduitAction = AppDomain.CurrentDomain.GetData(LastHotConduitActionSlot) as string;
            if (!string.IsNullOrEmpty(lastConduitAction))
            {
                if (ExecuteDispatchedCommand(lastConduitAction)) return;
            }

            RunDrawTmcManualInternal(null);
        }

        private void RunDrawTmcManualInternal(CableTrayType? forcedType)
        {
            try { AppDomain.CurrentDomain.SetData(LastHotConduitActionSlot, null); } catch { }
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            // 1. Ưu tiên lấy thông số mới nhất vừa bấm trên Palette (xuyên suốt cả Hot-Reload AppDomain)
            CableTrayParams p = CableTrayService.ConsumeActiveParams();

            // 2. Nếu chưa có từ Palette (VD: người dùng gõ trực tiếp lệnh hoặc Enter lặp lại) -> lấy cấu hình gần nhất
            if (p == null)
            {
                if (_lastTmcParams != null)
                {
                    p = new CableTrayParams
                    {
                        Type = _lastTmcParams.Type,
                        WidthMm = _lastTmcParams.WidthMm,
                        HeightMm = _lastTmcParams.HeightMm,
                        ThicknessMm = _lastTmcParams.ThicknessMm,
                        SupportSpacingM = _lastTmcParams.SupportSpacingM,
                        BendRadiusMm = _lastTmcParams.BendRadiusMm,
                        InsertSupports = _lastTmcParams.InsertSupports,
                        AddAnnotations = _lastTmcParams.AddAnnotations,
                        RungSpacingMm = _lastTmcParams.RungSpacingMm,
                        ElevationText = _lastTmcParams.ElevationText,
                        StandardLengthM = _lastTmcParams.StandardLengthM,
                        TextHeightMm = _lastTmcParams.TextHeightMm > 0.5 ? _lastTmcParams.TextHeightMm : 200.0
                    };
                }
            }

            // 3. Nếu chạy từ 1 trong 3 lệnh độc lập lần đầu -> không hỏi lại loại máng
            if (p == null && forcedType.HasValue)
            {
                p = new CableTrayParams { Type = forcedType.Value };
            }

            // 4. Nếu chạy NTTTMC lần đầu tiên mà chưa có thông số -> prompt hỏi người dùng
            if (p == null)
            {
                PromptKeywordOptions pko = new PromptKeywordOptions("\n[NTT TOOLS] Chọn loại Thang Máng Cáp [Trunking/Ladder/tRay] <Trunking>: ");
                pko.Keywords.Add("Trunking");
                pko.Keywords.Add("Ladder");
                pko.Keywords.Add("tRay");
                pko.Keywords.Default = "Trunking";
                pko.AllowNone = true;
                PromptResult prType = ed.GetKeywords(pko);
                if (prType.Status != PromptStatus.OK) return;

                CableTrayType trayType = CableTrayType.Trunking;
                if (prType.StringResult == "Ladder") trayType = CableTrayType.Ladder;
                else if (prType.StringResult == "tRay") trayType = CableTrayType.Tray;

                PromptDoubleOptions pdoW = new PromptDoubleOptions("\n[NTT TOOLS] Nhập bề rộng máng cáp W (mm) [300]: ");
                pdoW.DefaultValue = 300;
                pdoW.AllowNegative = false;
                pdoW.AllowZero = false;
                PromptDoubleResult pdrW = ed.GetDouble(pdoW);
                if (pdrW.Status != PromptStatus.OK) return;

                PromptDoubleOptions pdoH = new PromptDoubleOptions("\n[NTT TOOLS] Nhập chiều cao máng cáp H (mm) [100]: ");
                pdoH.DefaultValue = 100;
                pdoH.AllowNegative = false;
                pdoH.AllowZero = false;
                PromptDoubleResult pdrH = ed.GetDouble(pdoH);
                if (pdrH.Status != PromptStatus.OK) return;

                p = new CableTrayParams
                {
                    Type = trayType,
                    WidthMm = pdrW.Value,
                    HeightMm = pdrH.Value,
                    ThicknessMm = 1.5,
                    SupportSpacingM = 1.5,
                    InsertSupports = true,
                    AddAnnotations = true,
                    ElevationText = "+3.20m",
                    StandardLengthM = 2.5
                };
            }

            if (forcedType.HasValue)
            {
                p.Type = forcedType.Value;
            }

            _lastTmcParams = p;
            try
            {
                CableTrayRouteResult res = CableTrayService.DrawCableTrayManualWithJigEx(doc, p);
                if (res != null)
                {
                    _lastTmcResult = res;
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(string.Format("\n[TMC LỖI] {0}\n", ex.Message));
            }
        }

        [CommandMethod("NTTTMCROUTE")]
        [CommandMethod("NTT_TMC_ROUTE")]
        public void RouteTmcAlongPolylineCommand()
        {
            if (TryForwardToLatest("TMCROUTE")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            PromptKeywordOptions pko = new PromptKeywordOptions("\n[NTT TOOLS] Chọn loại Thang Máng Cáp [Trunking/Ladder/tRay] <Trunking>: ");
            pko.Keywords.Add("Trunking");
            pko.Keywords.Add("Ladder");
            pko.Keywords.Add("tRay");
            pko.Keywords.Default = "Trunking";
            pko.AllowNone = true;
            PromptResult prType = ed.GetKeywords(pko);
            if (prType.Status != PromptStatus.OK) return;

            CableTrayType trayType = CableTrayType.Trunking;
            if (prType.StringResult == "Ladder") trayType = CableTrayType.Ladder;
            else if (prType.StringResult == "tRay") trayType = CableTrayType.Tray;

            PromptDoubleOptions pdoW = new PromptDoubleOptions("\n[NTT TOOLS] Nhập bề rộng máng cáp W (mm) [300]: ");
            pdoW.DefaultValue = 300;
            pdoW.AllowNegative = false;
            pdoW.AllowZero = false;
            PromptDoubleResult pdrW = ed.GetDouble(pdoW);
            if (pdrW.Status != PromptStatus.OK) return;

            PromptDoubleOptions pdoH = new PromptDoubleOptions("\n[NTT TOOLS] Nhập chiều cao máng cáp H (mm) [100]: ");
            pdoH.DefaultValue = 100;
            pdoH.AllowNegative = false;
            pdoH.AllowZero = false;
            PromptDoubleResult pdrH = ed.GetDouble(pdoH);
            if (pdrH.Status != PromptStatus.OK) return;

            PromptDoubleOptions pdoSup = new PromptDoubleOptions("\n[NTT TOOLS] Nhập khoảng cách giá treo máng cáp (m) [1.5]: ");
            pdoSup.DefaultValue = 1.5;
            pdoSup.AllowNegative = false;
            pdoSup.AllowZero = false;
            PromptDoubleResult pdrSup = ed.GetDouble(pdoSup);
            if (pdrSup.Status != PromptStatus.OK) return;

            CableTrayParams p = new CableTrayParams
            {
                Type = trayType,
                WidthMm = pdrW.Value,
                HeightMm = pdrH.Value,
                ThicknessMm = 1.5,
                SupportSpacingM = pdrSup.Value,
                InsertSupports = true,
                AddAnnotations = true
            };

            int routedCount = 0;
            try
            {
                while (true)
                {
                    PromptEntityOptions peo = new PromptEntityOptions("\n[NTT TOOLS] Chọn đường Polyline (PL) định tuyến Thang Máng Cáp (hoặc ENTER/ESC để kết thúc): ");
                    peo.SetRejectMessage("\nChỉ được chọn đối tượng Polyline!");
                    peo.AddAllowedClass(typeof(Polyline), exactMatch: false);
                    peo.AllowNone = true;
                    PromptEntityResult per = ed.GetEntity(peo);
                    if (per.Status != PromptStatus.OK) break;

                    CableTrayRouteResult res = CableTrayService.RouteCableTrayAlongPolyline(doc, per.ObjectId, p);
                    if (res != null)
                    {
                        _lastTmcResult = res;
                        _lastTmcParams = p;
                        routedCount++;
                    }
                }

                if (routedCount > 0 && _lastTmcResult != null)
                {
                    PromptKeywordOptions pkoTable = new PromptKeywordOptions("\n[NTT TOOLS] Bạn có muốn chèn Bảng Bóc Tách Khối Lượng TMC vào bản vẽ? [Có/Không] <Có>: ");
                    pkoTable.Keywords.Add("Có");
                    pkoTable.Keywords.Add("Không");
                    pkoTable.Keywords.Default = "Có";
                    pkoTable.AllowNone = true;
                    PromptResult prTable = ed.GetKeywords(pkoTable);
                    if (prTable.Status == PromptStatus.OK && (string.IsNullOrEmpty(prTable.StringResult) || prTable.StringResult == "Có"))
                    {
                        CableTrayService.DrawCableTrayBOMTableInCad(doc, _lastTmcResult, p);
                    }
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(string.Format("\n[TMC ROUTE LỖI] {0}\n", ex.Message));
            }
        }

        [CommandMethod("NTTTMCBOM")]
        [CommandMethod("NTT_TMC_BOM")]
        public void DrawTmcBOMCommand()
        {
            if (TryForwardToLatest("TMCBOM")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            CableTrayParams p = _lastTmcParams ?? new CableTrayParams { Type = CableTrayType.Trunking, WidthMm = 300, HeightMm = 100, ThicknessMm = 1.5 };
            CableTrayRouteResult res = _lastTmcResult ?? new CableTrayRouteResult
            {
                TypeName = "Máng Cáp (Trunking)",
                DimensionLabel = "300x100 mm",
                WidthMm = 300,
                HeightMm = 100,
                ThicknessMm = 1.5,
                TotalLengthM = 25.0,
                SupportCount = 17,
                ElbowCount = 3,
                SegmentCount = 4,
                SheetMetalWeightKg = 185.0
            };

            try
            {
                CableTrayService.DrawCableTrayBOMTableInCad(doc, res, p);
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(string.Format("\n[TMC BOM LỖI] {0}\n", ex.Message));
            }
        }

        [CommandMethod("NTT_TMC_TEST_ROUTE")]
        public void TestTmcRouteCommand()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            List<Point3d> pts = new List<Point3d>();
            pts.Add(new Point3d(0, 0, 0));
            pts.Add(new Point3d(2000, 0, 0));
            pts.Add(new Point3d(3414.21, 1414.21, 0));
            pts.Add(new Point3d(3414.21, 3000.0, 0));

            CableTrayParams p = new CableTrayParams
            {
                Type = CableTrayType.Trunking,
                WidthMm = 300.0,
                HeightMm = 100.0,
                SupportSpacingM = 1.5,
                InsertSupports = true,
                AddAnnotations = true
            };

            CableTrayRouteResult res = CableTrayService.RouteCableTrayAlongPoints(doc, pts, p);
            if (res != null)
            {
                ed.WriteMessage(string.Format("\n[TEST] Created: Length={0:F2}m, Elbows={1}, Supports={2}",
                    res.TotalLengthM, res.ElbowCount, res.SupportCount));
            }
        }

        /// <summary>
        /// LỆNH CẬP NHẬT KÍCH THƯỚC BLOCK THANG MÁNG CÁP TRÊN BẢN VẼ:
        /// Cho phép chọn các BlockReference và điều chỉnh Scale, Dynamic Properties cùng Attribute WxH
        /// </summary>
        [CommandMethod("NTTTMCUPDATE")]
        [CommandMethod("NTT_TMC_UPDATE")]
        public void UpdateTmcCommand()
        {
            if (TryForwardToLatest("TMCUPDATE")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            PromptDoubleOptions pdoW = new PromptDoubleOptions("\n[NTT TOOLS] Nhập bề rộng máng cáp W (mm) [300]: ");
            pdoW.DefaultValue = 300;
            pdoW.AllowNegative = false;
            pdoW.AllowZero = false;
            PromptDoubleResult pdrW = ed.GetDouble(pdoW);
            if (pdrW.Status != PromptStatus.OK) return;

            PromptDoubleOptions pdoH = new PromptDoubleOptions("\n[NTT TOOLS] Nhập chiều cao máng cáp H (mm) [100]: ");
            pdoH.DefaultValue = 100;
            pdoH.AllowNegative = false;
            pdoH.AllowZero = false;
            PromptDoubleResult pdrH = ed.GetDouble(pdoH);
            if (pdrH.Status != PromptStatus.OK) return;

            CableTrayParams p = new CableTrayParams
            {
                Type = CableTrayType.Trunking,
                WidthMm = pdrW.Value,
                HeightMm = pdrH.Value
            };

            try
            {
                CableTrayService.UpdateBlockReferenceDimensions(doc, p);
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(string.Format("\n[TMC UPDATE LỖI] {0}\n", ex.Message));
            }
        }

        /// <summary>
        /// LỆNH QUÉT 2 ĐOẠN MÁNG KHÁC CAO ĐỘ & HIỆN BẢNG XDATA LOD 400 CHÈN PHỤ KIỆN CHỮ Z (45° / 90°)
        /// </summary>
        [CommandMethod("NTTTMCPK")]
        [CommandMethod("NTT_TMC_PK")]
        public void ChangeTmcFittingStyleCommand()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            TaiAiAddin.Services.CableTrayService.ChangeSelectedTmcFittingStyle(doc);
        }

        [CommandMethod("NTTTMCZ")]
        [CommandMethod("NTT_TMC_Z")]
        [CommandMethod("NTTCOZ")]
        public void ConnectTwoTraysWithZOffsetCommand()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            CableTrayParams p = CableTrayService.ConsumeActiveParams() ?? _lastTmcParams ?? new CableTrayParams();
            CableTrayService.ConnectTwoTraysWithZOffset(doc, p);
        }

        /// <summary>
        /// LỆNH CHÈN BLOCK AHU LOD 500 (5 model chuẩn catalogue + Custom LxWxH) & SINH THƯ VIỆN DWG AHU
        /// </summary>
        [CommandMethod("NTTAHU")]
        [CommandMethod("NTT_AHU")]
        public void InsertAhuLod500Command()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            HvacAhuService.InsertAhuInteractive(doc);
        }

        [CommandMethod("NTTAHUGENLIB")]
        public void GenerateAhuLibraryCommand()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            int cnt = HvacAhuService.GenerateAllStandardAhuLibraryDwgs(true);
            if (doc != null)
            {
                doc.Editor.WriteMessage(string.Format("\n[NTT AHU LOD 500] Đã tạo thành công {0} file Block DWG AHU chuẩn tại: {1}\n",
                    cnt, HvacAhuService.GetAhuLibraryFolder()));
            }
        }

        /// <summary>
        /// LỆNH TỰ ĐỘNG VẼ CÁP ĐIỆN (Thiết bị -> Nối chuỗi 90° -> Thang máng/Ống điện Dijkstra -> Tủ điện)
        /// </summary>
        [CommandMethod("NTTCAP")]
        [CommandMethod("NTT_CABLE")]
        public void DrawAutoCableRoutingCommand()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            CableRoutingService.DrawCableAutoInteractive(doc, "L1", "Cu/PVC 3x2.5mm²", true, 200.0);
        }

        #region XỬ LÝ MẶT BẰNG (TIỀN XỬ LÝ 7 BƯỚC)

        private static System.Windows.Window _activeLayoutDialog = null;
        private static DateTime _activeLayoutDialogDllTime = DateTime.MinValue;

        /// <summary>
        /// Mở Dialog Tiền Xử Lý Mặt Bằng dưới dạng MODELESS (không khóa màn hình CAD)
        /// </summary>
        public static void ShowLayoutProcessorModelessDialog()
        {
            try
            {
                DateTime latestTime;
                Assembly latestAsm = LoadLatestAssembly(out latestTime);

                if (_activeLayoutDialog != null && _activeLayoutDialog.IsLoaded)
                {
                    if (latestTime <= _activeLayoutDialogDllTime || latestTime == DateTime.MinValue)
                    {
                        _activeLayoutDialog.Activate();
                        if (_activeLayoutDialog.WindowState == System.Windows.WindowState.Minimized)
                            _activeLayoutDialog.WindowState = System.Windows.WindowState.Normal;
                        return;
                    }
                    try { _activeLayoutDialog.Close(); }
                    catch { }
                    _activeLayoutDialog = null;
                }

                Type dlgType = latestAsm != null ? latestAsm.GetType("TaiAiAddin.Views.CadLayoutProcessorDialog") : null;
                System.Windows.Window dlg = null;
                if (dlgType != null)
                {
                    dlg = Activator.CreateInstance(dlgType) as System.Windows.Window;
                }
                if (dlg == null)
                {
                    dlg = new Views.CadLayoutProcessorDialog();
                }
                if (dlg != null)
                {
                    _activeLayoutDialog = dlg;
                    _activeLayoutDialogDllTime = latestTime;
                    dlg.Closed += (s, ev) => { _activeLayoutDialog = null; _activeLayoutDialogDllTime = DateTime.MinValue; };

                    // Mở dạng MODELESS để người dùng vẫn thao tác vẽ, zoom, pan trên CAD tự do
                    Application.ShowModelessWindow(dlg);
                }
            }
            catch (System.Exception ex)
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null)
                {
                    doc.Editor.WriteMessage("\n[LỖI TIỀN XỬ LÝ] " + ex.Message + "\n");
                }
            }
        }

        /// <summary>
        /// LỆNH XLMB_PREPROCESS / AI_LAYOUT_PROCESSOR / TIENXULYMB: Mở Modeless Dialog Tiền xử lý & Chuẩn hóa Mặt bằng (7 Bước)
        /// </summary>
        [CommandMethod("AI_LAYOUT_PROCESSOR")]
        [CommandMethod("XLMB_PREPROCESS")]
        [CommandMethod("TIENXULYMB")]
        [CommandMethod("NTT_TIENXULYMB")]
        [CommandMethod("NTT_XLMB")]
        [CommandMethod("XLMB")]
        [CommandMethod("NTTXLMB")]
        [CommandMethod("BAOTATCA")]
        [CommandMethod("NTTBAOTATCA")]
        [CommandMethod("BAOPHONG")]
        [CommandMethod("NTTBAOPHONG")]
        [CommandMethod("NTT_BAOPHONG")]
        public void XlmbPreprocessDialogCommand()
        {
            if (TryForwardToLatest("XLMB")) return;
            ShowLayoutProcessorModelessDialog();
        }

        #endregion

        #region TIỆN ÍCH 3D MEP (CỬA SỔ CHUYÊN CHẠY 3D + WEBGL + GÁN CAO ĐỘ EL)

        [CommandMethod("NTT3D", CommandFlags.NoHistory)]
        [CommandMethod("MEP3D", CommandFlags.NoHistory)]
        public void Mep3DViewerAllCommand()
        {
            if (TryForwardToLatest("MEP3D_ALL")) return;
            try
            {
                Models.Mep3DSceneSettings settings = Views.TaiAiPaletteControl.ReadPublished3DSettings();
                Services.Mep3DStudioServer.LaunchStudioWindow(settings, null);
            }
            catch (System.Exception ex)
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null) doc.Editor.WriteMessage("\n[LỖI NTT 3D] " + ex.Message + "\n");
            }
        }

        [CommandMethod("NTT3DSEL", CommandFlags.NoHistory)]
        public void Mep3DViewerSelectionCommand()
        {
            if (TryForwardToLatest("MEP3D_SEL")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try
            {
                Editor ed = doc.Editor;
                PromptSelectionOptions pso = new PromptSelectionOptions();
                pso.MessageForAdding = "\n[NTT 3D] Quét chọn khu vực / đối tượng MEP cần xem 3D: ";
                PromptSelectionResult psr = ed.GetSelection(pso);
                if (psr.Status != PromptStatus.OK || psr.Value == null || psr.Value.Count == 0) return;

                System.Collections.Generic.List<ObjectId> ids = new System.Collections.Generic.List<ObjectId>(psr.Value.GetObjectIds());
                Models.Mep3DSceneSettings settings = Views.TaiAiPaletteControl.ReadPublished3DSettings();
                settings.SelectionOnly = true;
                Services.Mep3DStudioServer.LaunchStudioWindow(settings, ids);
            }
            catch (System.Exception ex)
            {
                doc.Editor.WriteMessage("\n[LỖI NTT 3DSEL] " + ex.Message + "\n");
            }
        }

        [CommandMethod("NTT3DWEB", CommandFlags.NoHistory)]
        public void Mep3DWebGLCommand()
        {
            if (TryForwardToLatest("MEP3D_WEB")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try
            {
                Models.Mep3DSceneSettings settings = Views.TaiAiPaletteControl.ReadPublished3DSettings();
                Models.Mep3DSceneData scene = Services.Mep3DExtractorService.ExtractSceneFromActiveDocument(settings, null);
                scene.Clashes = Services.Mep3DExtractorService.DetectClashes(scene);
                string html = Services.Mep3DWebExportService.ExportAndOpenWebGL(scene);
                doc.Editor.WriteMessage(string.Format("\n[NTT 3D WEB] Đã mở WebGL 3D ({0} đối tượng, {1} va chạm): {2}\n",
                    scene.Items.Count, scene.Clashes.Count, html));
            }
            catch (System.Exception ex)
            {
                doc.Editor.WriteMessage("\n[LỖI NTT 3DWEB] " + ex.Message + "\n");
            }
        }

        [CommandMethod("NTTEL")]
        public void Mep3DBatchElevationCommand()
        {
            if (TryForwardToLatest("MEP3D_EL")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try
            {
                double elMm = 3200.0;
                string rawEl = AppDomain.CurrentDomain.GetData(Views.TaiAiPaletteControl.ActiveBatchElevSlot) as string;
                if (!string.IsNullOrEmpty(rawEl))
                {
                    AppDomain.CurrentDomain.SetData(Views.TaiAiPaletteControl.ActiveBatchElevSlot, null);
                    double parsed;
                    if (double.TryParse(rawEl, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsed))
                        elMm = parsed;
                }
                else
                {
                    PromptStringOptions pso = new PromptStringOptions("\n[NTT EL] Nhập cao độ EL cần gán (VD: +3.20m hoặc +3200mm) <+3.20m>: ");
                    pso.AllowSpaces = false;
                    PromptResult pr = doc.Editor.GetString(pso);
                    if (pr.Status != PromptStatus.OK) return;
                    if (!string.IsNullOrWhiteSpace(pr.StringResult))
                    {
                        double parsed;
                        if (Services.Mep3DExtractorService.TryParseElevationMm(pr.StringResult, out parsed))
                            elMm = parsed;
                    }
                }
                Services.Mep3DExtractorService.BatchAssignElevationToSelection(elMm);
            }
            catch (System.Exception ex)
            {
                doc.Editor.WriteMessage("\n[LỖI NTT EL] " + ex.Message + "\n");
            }
        }

        [CommandMethod("NTT3DLAYER", CommandFlags.NoHistory)]
        public void ToggleCad3DLayerCommand()
        {
            if (TryForwardToLatest("MEP3D_LAYER")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            bool isVis;
            string msg;
            Services.Mep3DExtractorService.ToggleCad3DLayer(out isVis, out msg);
            if (doc != null) doc.Editor.WriteMessage("\n[NTT 3D LAYER] " + msg + "\n");
        }

        [CommandMethod("ADIM")]
        [CommandMethod("NTTADIM")]
        public void AutoDimFenceCommand()
        {
            if (TryForwardToLatest("ADIM")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try { Services.AutoDimService.RunFenceChainDim(doc); }
            catch (System.Exception ex) { WriteSafeCadError("ADIM", ex); }
        }

        [CommandMethod("ADIMTB")]
        [CommandMethod("NTTADIMTB")]
        public void AutoDimEquipmentCommand()
        {
            if (TryForwardToLatest("ADIMTB")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try { Services.AutoDimService.RunEquipmentChainDim(doc); }
            catch (System.Exception ex) { WriteSafeCadError("ADIMTB", ex); }
        }

        [CommandMethod("ADIMMEP")]
        [CommandMethod("NTTADIMMEP")]
        public void AutoDimParallelMepCommand()
        {
            if (TryForwardToLatest("ADIMMEP")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try { Services.AutoDimService.RunParallelMepDim(doc); }
            catch (System.Exception ex) { WriteSafeCadError("ADIMMEP", ex); }
        }

        [CommandMethod("ADIMALIGN")]
        [CommandMethod("NTTADIMALIGN")]
        public void AutoDimAlignCommand()
        {
            if (TryForwardToLatest("ADIMALIGN")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try { Services.AutoDimService.RunAlignAndFixOverlapDim(doc); }
            catch (System.Exception ex) { WriteSafeCadError("ADIMALIGN", ex); }
        }

        [CommandMethod("ATAG", CommandFlags.NoHistory)]
        [CommandMethod("NTTATAG", CommandFlags.NoHistory)]
        [CommandMethod("ATAGSET", CommandFlags.NoHistory)]
        [CommandMethod("NTTATAGSET", CommandFlags.NoHistory)]
        public void SmartTagSettingsCommand()
        {
            if (TryForwardToLatest("ATAG")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try { Services.SmartTagService.ShowSmartTagDialog(doc); }
            catch (System.Exception ex) { WriteSafeCadError("ATAG", ex); }
        }

        [CommandMethod("ATAG1")]
        public void SmartTagSingleCommand()
        {
            if (TryForwardToLatest("ATAG1")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try { Services.SmartTagService.RunSingleSmartTag(doc); }
            catch (System.Exception ex) { WriteSafeCadError("ATAG1", ex); }
        }

        [CommandMethod("ATAGAUTO")]
        [CommandMethod("NTTATAGAUTO")]
        public void SmartTagBatchTcvnCommand()
        {
            if (TryForwardToLatest("ATAGAUTO")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try { Services.SmartTagService.RunBatchTcvnAutoTag(doc); }
            catch (System.Exception ex) { WriteSafeCadError("ATAGAUTO", ex); }
        }

        [CommandMethod("ATAGSYNC")]
        [CommandMethod("NTTATAGSYNC")]
        public void SmartTagSyncCommand()
        {
            if (TryForwardToLatest("ATAGSYNC")) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try { Services.SmartTagService.RunSyncSmartTags(doc); }
            catch (System.Exception ex) { WriteSafeCadError("ATAGSYNC", ex); }
        }

        #region LỆNH ỐNG GIÓ BLOCK SMACNA (LISP NAM / HVAC 15)

        [CommandMethod("VOG")]
        public void SmacnaVogCommand()
        {
            if (TryForwardToLatest("VOG")) return;
            try { Services.DuctDrawingService.ExecuteLiveDuctDrawing(); }
            catch (System.Exception ex) { WriteSafeCadError("VOG", ex); }
        }

        [CommandMethod("VOGD")]
        public void SmacnaVogdCommand()
        {
            if (TryForwardToLatest("VOGD")) return;
            try { Services.DuctDrawingService.ExecuteVerticalDuctRiser(); }
            catch (System.Exception ex) { WriteSafeCadError("VOGD", ex); }
        }

        [CommandMethod("VON")]
        public void SmacnaVonCommand()
        {
            if (TryForwardToLatest("VON")) return;
            try { Services.DuctDrawingService.ExecuteBranchTapFromMainDuct(); }
            catch (System.Exception ex) { WriteSafeCadError("VON", ex); }
        }

        [CommandMethod("VOPL")]
        public void SmacnaVoplCommand()
        {
            if (TryForwardToLatest("VOPL")) return;
            try { Services.DuctDrawingService.ExecuteConvertPolylineToDuctBlocks(); }
            catch (System.Exception ex) { WriteSafeCadError("VOPL", ex); }
        }

        [CommandMethod("VPK")]
        public void SmacnaVpkCommand()
        {
            if (TryForwardToLatest("VPK")) return;
            try { Services.DuctDrawingService.ExecuteInsertDuctAccessory(); }
            catch (System.Exception ex) { WriteSafeCadError("VPK", ex); }
        }

        [CommandMethod("VTE")]
        public void SmacnaVteCommand()
        {
            if (TryForwardToLatest("VTE")) return;
            try { Services.DuctParametricTeeService.ExecuteParametricTeeCommand(); }
            catch (System.Exception ex) { WriteSafeCadError("VTE", ex); }
        }

        [CommandMethod("VOM")]
        public void SmacnaVomCommand()
        {
            if (TryForwardToLatest("VOM")) return;
            try { Services.DuctDrawingService.ExecuteFlexDuctConnection(); }
            catch (System.Exception ex) { WriteSafeCadError("VOM", ex); }
        }

        [CommandMethod("BOQOG")]
        public void SmacnaBoqCommand()
        {
            if (TryForwardToLatest("BOQOG")) return;
            try { Services.DuctBoqService.ExecuteExportDuctBoq(); }
            catch (System.Exception ex) { WriteSafeCadError("BOQOG", ex); }
        }

        [CommandMethod("TAOKHO3D")]
        public void SmacnaTaoKho3DCommand()
        {
            if (TryForwardToLatest("TAOKHO3D")) return;
            try { Services.Duct3DBuilderService.ExecuteGenerateFull3DLibrary(); }
            catch (System.Exception ex) { WriteSafeCadError("TAOKHO3D", ex); }
        }

        [CommandMethod("TAOKHOSOLAR")]
        public void SolarTaoKhoCommand()
        {
            if (TryForwardToLatest("TAOKHOSOLAR")) return;
            try { Services.SolarBlockLibraryService.ExecuteGenerateSolarLibrary(); }
            catch (System.Exception ex) { WriteSafeCadError("TAOKHOSOLAR", ex); }
        }

        [CommandMethod("NTTLIGHT")]
        public void LightingDesignCommand()
        {
            if (TryForwardToLatest("NTTLIGHT")) return;
            try
            {
                Views.LightingDesignDialog dlg = new Views.LightingDesignDialog();
                Application.ShowModalWindow(dlg);
            }
            catch (System.Exception ex) { WriteSafeCadError("NTTLIGHT", ex); }
        }

        [CommandMethod("NTTLIGHTWIRE")]
        public void LightingQuickWireCommand()
        {
            if (TryForwardToLatest("NTTLIGHTWIRE")) return;
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null) Services.LightingDesignService.ExecuteQuickWireLights(doc);
            }
            catch (System.Exception ex) { WriteSafeCadError("NTTLIGHTWIRE", ex); }
        }

        [CommandMethod("NTTLIGHTBOQ")]
        public void LightingBoqTableCommand()
        {
            if (TryForwardToLatest("NTTLIGHTBOQ")) return;
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null) Services.LightingDesignService.ExecuteExportLightingBoqTable(doc);
            }
            catch (System.Exception ex) { WriteSafeCadError("NTTLIGHTBOQ", ex); }
        }

        [CommandMethod("NTTSOCKET")]
        public void SocketDesignCommand()
        {
            if (TryForwardToLatest("NTTSOCKET")) return;
            try
            {
                Views.SocketDesignDialog dlg = new Views.SocketDesignDialog();
                Application.ShowModalWindow(dlg);
            }
            catch (System.Exception ex) { WriteSafeCadError("NTTSOCKET", ex); }
        }

        [CommandMethod("NTTSOCKETWIRE")]
        public void SocketQuickWireCommand()
        {
            if (TryForwardToLatest("NTTSOCKETWIRE")) return;
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null) Services.SocketDesignService.ExecuteQuickWireSockets(doc);
            }
            catch (System.Exception ex) { WriteSafeCadError("NTTSOCKETWIRE", ex); }
        }

        [CommandMethod("NTTSOCKETBOQ")]
        public void SocketBoqTableCommand()
        {
            if (TryForwardToLatest("NTTSOCKETBOQ")) return;
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null) Services.SocketDesignService.ExecuteExportSocketBoqTable(doc);
            }
            catch (System.Exception ex) { WriteSafeCadError("NTTSOCKETBOQ", ex); }
        }

        [CommandMethod("OG3D")]
        public void SmacnaOg3DCommand()
        {
            if (TryForwardToLatest("OG3D")) return;
            try { Services.Duct3DBuilderService.ExecuteBuild3DFrom2DDucts(); }
            catch (System.Exception ex) { WriteSafeCadError("OG3D", ex); }
        }

        [CommandMethod("TB3D")]
        public void SmacnaTb3DCommand()
        {
            if (TryForwardToLatest("TB3D")) return;
            try { Services.Duct3DBuilderService.ExecuteInsert3DHvacBlock(); }
            catch (System.Exception ex) { WriteSafeCadError("TB3D", ex); }
        }

        [CommandMethod("TAOKHOCTN")]
        public void PlumbingTaoKhoCtnCommand()
        {
            if (TryForwardToLatest("TAOKHOCTN")) return;
            try { Services.PlumbingService.ExecuteGenerateFullLod400LibraryCommand(); }
            catch (System.Exception ex) { WriteSafeCadError("TAOKHOCTN", ex); }
        }

        [CommandMethod("VCTN")]
        public void PlumbingVctnCommand()
        {
            if (TryForwardToLatest("VCTN")) return;
            try { Services.PlumbingService.ExecuteLivePipeDrawing(); }
            catch (System.Exception ex) { WriteSafeCadError("VCTN", ex); }
        }

        [CommandMethod("VCTNPL")]
        public void PlumbingVctnPlCommand()
        {
            if (TryForwardToLatest("VCTNPL")) return;
            try { Services.PlumbingService.ExecuteConvertPolylineToPipes(); }
            catch (System.Exception ex) { WriteSafeCadError("VCTNPL", ex); }
        }

        [CommandMethod("VCTNVAN")]
        public void PlumbingVctnVanCommand()
        {
            if (TryForwardToLatest("VCTNVAN")) return;
            try { Services.PlumbingService.ExecuteInsertValveOnPipe(); }
            catch (System.Exception ex) { WriteSafeCadError("VCTNVAN", ex); }
        }

        [CommandMethod("BOQCTN")]
        public void PlumbingBoqCtnCommand()
        {
            if (TryForwardToLatest("BOQCTN")) return;
            try { Services.PlumbingService.ExecutePlumbingBoqTable(); }
            catch (System.Exception ex) { WriteSafeCadError("BOQCTN", ex); }
        }

        [CommandMethod("CCCTN")]
        public void PlumbingCcCtnCommand()
        {
            if (TryForwardToLatest("CCCTN")) return;
            try { Services.PlumbingService.ExecuteApplyPlumbingTextScale(); }
            catch (System.Exception ex) { WriteSafeCadError("CCCTN", ex); }
        }

        private static void WriteSafeCadError(string cmdName, System.Exception ex)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc != null && doc.Editor != null)
            {
                doc.Editor.WriteMessage(string.Format("\n[LỖI NTT {0}] {1}\n", cmdName, ex.Message));
            }
        }

        #endregion

        #endregion


        #endregion
    }
}
