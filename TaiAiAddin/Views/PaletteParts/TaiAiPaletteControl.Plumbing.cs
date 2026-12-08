using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;
using TaiAiAddin.Services;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace TaiAiAddin.Views
{
    public partial class TaiAiPaletteControl : UserControl
    {

        #region Nghiệp Vụ Phân Hệ Cấp Thoát Nước (Plumbing & Xử Lý Nước)



        private void BtnOpenPlumbingFolder_Click(object sender, RoutedEventArgs e)
        {
            PlumbingService.OpenLibraryFolder();
        }

        private void BtnBuildPlumbingLod400Lib_Click(object sender, RoutedEventArgs e)
        {
            SendPlumbingCommand("TAOKHOCTN", "Đang kích hoạt lệnh TAOKHOCTN (Kho 473 Block CTN LOD 400)...");
        }

        private void SendPlumbingCommand(string cmdName, string statusMsg)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ AutoCAD nào đang mở!";
                    return;
                }
                SyncPlumbingPipeConfigFromUi();
                Application.MainWindow.Focus();
                doc.SendStringToExecute(cmdName + " ", true, false, true);
                if (txtStatus != null) txtStatus.Text = statusMsg;
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi lệnh {0}: {1}", cmdName, ex.Message);
            }
        }

        private bool _updatingCtnUi = false;

        private void SyncPlumbingPipeConfigFromUi()
        {
            if (_updatingCtnUi) return;
            PlumbingPipeConfig cfg = PlumbingService.ActivePipeConfig;
            if (cfg == null)
            {
                cfg = new PlumbingPipeConfig();
                PlumbingService.ActivePipeConfig = cfg;
            }
            if (cbCtnPipeMaterial != null && cbCtnPipeMaterial.SelectedItem is ComboBoxItem)
            {
                string mTag = (((ComboBoxItem)cbCtnPipeMaterial.SelectedItem).Tag ?? "PPR").ToString();
                cfg.Material = PlumbingService.EnsureValidMaterialForSystem(cfg.SystemType,
                    PlumbingService.ParseMaterialFromString(mTag, cfg.SystemType));
            }
            if (cbCtnPipeDia != null && cbCtnPipeDia.SelectedItem is ComboBoxItem)
            {
                string raw = (((ComboBoxItem)cbCtnPipeDia.SelectedItem).Content ?? "").ToString().Replace("Ø", "").Replace("DN", "").Trim();
                double d;
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 15.0)
                    cfg.DiameterMm = d;
            }
            if (txtCtnPipeEl != null)
            {
                double el;
                if (double.TryParse(txtCtnPipeEl.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out el))
                    cfg.ElevationMm = el;
            }
            if (txtCtnPipeSlope != null)
            {
                double sl;
                if (double.TryParse(txtCtnPipeSlope.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out sl) && sl >= 0.0)
                    cfg.SlopePercent = sl;
            }
            if (txtCtnTextHeight != null)
            {
                double th;
                if (double.TryParse(txtCtnTextHeight.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out th) && th >= 1.0)
                    cfg.TextHeightMm = th;
            }
            if (chkCtnAutoLabel != null)
            {
                cfg.AutoLabel = (chkCtnAutoLabel.IsChecked == true);
            }
        }

        private void ReloadCtnPipeDiametersUi(PlumbingSystemType sys, PlumbingPipeMaterial mat, double targetDia)
        {
            if (cbCtnPipeDia == null) return;
            _updatingCtnUi = true;
            try
            {
                double[] std = PlumbingService.GetStandardDiameters(sys, mat);
                int snapped = PlumbingService.SnapDiameterToCatalog(sys, mat, targetDia);
                cbCtnPipeDia.Items.Clear();
                int selIdx = 0;
                for (int i = 0; i < std.Length; i++)
                {
                    string lbl = PlumbingService.FormatDiameterTag(mat, std[i]);
                    cbCtnPipeDia.Items.Add(new ComboBoxItem { Content = lbl });
                    if ((int)Math.Round(std[i]) == snapped) selIdx = i;
                }
                if (cbCtnPipeDia.Items.Count > 0) cbCtnPipeDia.SelectedIndex = selIdx;
                PlumbingService.ActivePipeConfig.DiameterMm = snapped;
            }
            finally { _updatingCtnUi = false; }
        }

        private void BtnCtnSelectSystem_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            if (btn == null || btn.Tag == null) return;
            string code = btn.Tag.ToString().ToUpperInvariant();
            PlumbingSystemType sys = PlumbingSystemType.CW;
            if (code == "HW") sys = PlumbingSystemType.HW;
            else if (code == "WP") sys = PlumbingSystemType.WP;
            else if (code == "SP") sys = PlumbingSystemType.SP;
            else if (code == "RW") sys = PlumbingSystemType.RW;
            else if (code == "VP") sys = PlumbingSystemType.VP;

            PlumbingPipeConfig cfg = PlumbingService.ActivePipeConfig;
            cfg.SystemType = sys;
            cfg.Material = PlumbingService.EnsureValidMaterialForSystem(sys, cfg.Material);
            cfg.SlopePercent = PlumbingService.GetDefaultSlopeForSystem(sys);
            cfg.DiameterMm = (sys == PlumbingSystemType.SP) ? 110.0 : (PlumbingService.IsPprSystem(sys) ? 32.0 : 90.0);
            if (txtCtnPipeSlope != null) txtCtnPipeSlope.Text = cfg.SlopePercent.ToString("0.#", CultureInfo.InvariantCulture);

            if (cbCtnPipeMaterial != null)
            {
                _updatingCtnUi = true;
                try
                {
                    string targetTag = cfg.Material == PlumbingPipeMaterial.uPVC ? "UPVC"
                        : (cfg.Material == PlumbingPipeMaterial.HDPE ? "HDPE"
                        : (cfg.Material == PlumbingPipeMaterial.GI ? "GI"
                        : (cfg.Material == PlumbingPipeMaterial.Inox304 ? "INOX304" : "PPR")));
                    for (int i = 0; i < cbCtnPipeMaterial.Items.Count; i++)
                    {
                        ComboBoxItem ci = cbCtnPipeMaterial.Items[i] as ComboBoxItem;
                        if (ci != null && string.Equals((ci.Tag ?? "").ToString(), targetTag, StringComparison.OrdinalIgnoreCase))
                        {
                            cbCtnPipeMaterial.SelectedIndex = i;
                            break;
                        }
                    }
                }
                finally { _updatingCtnUi = false; }
            }

            ReloadCtnPipeDiametersUi(sys, cfg.Material, cfg.DiameterMm);

            if (txtStatus != null)
                txtStatus.Text = string.Format("✓ Đã chọn hệ {0} ({1}) | {2} | i={3:0.#}%",
                    PlumbingService.GetPipeSystemNameVi(sys),
                    PlumbingService.GetPipeMaterialLabel(sys, cfg.Material),
                    PlumbingService.FormatDiameterTag(cfg.Material, cfg.DiameterMm),
                    cfg.SlopePercent);
        }

        private void CbCtnPipeMaterial_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingCtnUi || cbCtnPipeMaterial == null || !(cbCtnPipeMaterial.SelectedItem is ComboBoxItem)) return;
            PlumbingPipeConfig cfg = PlumbingService.ActivePipeConfig;
            string mTag = (((ComboBoxItem)cbCtnPipeMaterial.SelectedItem).Tag ?? "PPR").ToString();
            PlumbingPipeMaterial reqMat = PlumbingService.ParseMaterialFromString(mTag, cfg.SystemType);
            PlumbingPipeMaterial validMat = PlumbingService.EnsureValidMaterialForSystem(cfg.SystemType, reqMat);
            cfg.Material = validMat;
            if (validMat != reqMat)
            {
                if (txtStatus != null)
                    txtStatus.Text = string.Format("⚠ Hệ {0} không dùng {1} -> giữ chuẩn {2}!",
                        PlumbingService.GetPipeSystemCode(cfg.SystemType),
                        PlumbingService.GetPipeMaterialShortCode(reqMat),
                        PlumbingService.GetPipeMaterialShortCode(validMat));
            }
            ReloadCtnPipeDiametersUi(cfg.SystemType, cfg.Material, cfg.DiameterMm);
            if (txtStatus != null && validMat == reqMat)
                txtStatus.Text = string.Format("✓ Vật liệu ống: {0} ({1}, cây {2:0}m)",
                    PlumbingService.GetPipeMaterialLabel(cfg.SystemType, cfg.Material),
                    PlumbingService.FormatDiameterTag(cfg.Material, cfg.DiameterMm),
                    PlumbingService.GetCommercialStickLengthMm(cfg.Material) / 1000.0);
        }

        private void CbCtnDrawScale_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingCtnUi || cbCtnDrawScale == null || !(cbCtnDrawScale.SelectedItem is ComboBoxItem)) return;
            string tag = (((ComboBoxItem)cbCtnDrawScale.SelectedItem).Tag ?? "100").ToString();
            double h;
            if (double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out h) && h >= 1.0)
            {
                PlumbingService.ActivePipeConfig.TextHeightMm = h;
                if (txtCtnTextHeight != null) txtCtnTextHeight.Text = h.ToString("0.#", CultureInfo.InvariantCulture);
            }
        }

        private void TxtCtnTextHeight_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                SyncPlumbingPipeConfigFromUi();
                SendPlumbingCommand("CCCTN", string.Format("Đang áp dụng cỡ chữ {0:0.#}mm cho nhãn ống nước CTN (CCCTN)...", PlumbingService.ActivePipeConfig.TextHeightMm));
            }
        }

        private void TxtCtnTextHeight_LostFocus(object sender, RoutedEventArgs e)
        {
            SyncPlumbingPipeConfigFromUi();
        }

        private void BtnApplyCtnTextScale_Click(object sender, RoutedEventArgs e)
        {
            SyncPlumbingPipeConfigFromUi();
            SendPlumbingCommand("CCCTN", string.Format("Đang chạy CCCTN (Đổi cỡ chữ nhãn ống nước -> {0:0.#}mm)...", PlumbingService.ActivePipeConfig.TextHeightMm));
        }

        private void ChkCtnAutoLabel_Click(object sender, RoutedEventArgs e)
        {
            bool on = (chkCtnAutoLabel != null && chkCtnAutoLabel.IsChecked == true);
            PlumbingService.ActivePipeConfig.AutoLabel = on;
            if (txtStatus != null)
                txtStatus.Text = on
                    ? "✓ Đã BẬT tự động ghi nhãn & mũi tên khi vẽ ống nước CTN."
                    : "✓ Đã TẮT ghi nhãn khi vẽ ống nước CTN (chỉ vẽ ống + phụ kiện).";
        }

        private void BtnCtnToggleTextLayer_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return;
                Database db = doc.Database;
                bool isNowOff = false;
                using (DocumentLock dl = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                    if (lt.Has("MEP_CTN_TEXT"))
                    {
                        LayerTableRecord ltr = (LayerTableRecord)tr.GetObject(lt["MEP_CTN_TEXT"], OpenMode.ForWrite);
                        ltr.IsOff = !ltr.IsOff;
                        isNowOff = ltr.IsOff;
                    }
                    tr.Commit();
                }
                doc.Editor.Regen();
                if (btnCtnToggleTextLayer != null)
                    btnCtnToggleTextLayer.Content = isNowOff ? "👁️ Hiện chữ" : "👁️ Ẩn chữ";
                if (txtStatus != null)
                    txtStatus.Text = isNowOff
                        ? "✓ Đã ẨN toàn bộ nhãn chữ ống nước (Layer MEP_CTN_TEXT)."
                        : "✓ Đã HIỆN lại toàn bộ nhãn chữ ống nước (Layer MEP_CTN_TEXT).";
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = "Lỗi ẩn/hiện nhãn CTN: " + ex.Message;
            }
        }

        private void CbCtnPipeDia_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            SyncPlumbingPipeConfigFromUi();
        }

        private void BtnCtnToggleDrawMode_Click(object sender, RoutedEventArgs e)
        {
            PlumbingPipeConfig cfg = PlumbingService.ActivePipeConfig;
            cfg.DrawMode = (cfg.DrawMode == PlumbingDrawMode.DoubleLineLod400)
                ? PlumbingDrawMode.SingleLine : PlumbingDrawMode.DoubleLineLod400;
            if (btnCtnDrawModeToggle != null)
            {
                btnCtnDrawModeToggle.Content = (cfg.DrawMode == PlumbingDrawMode.DoubleLineLod400) ? "🧊 2 Nét" : "➖ Đơn Nét";
            }
            if (txtStatus != null)
            {
                txtStatus.Text = (cfg.DrawMode == PlumbingDrawMode.DoubleLineLod400)
                    ? "Chế độ vẽ: 2 Nét Block Hybrid 2D+3D LOD 400 (chia cây 4m)"
                    : "Chế độ vẽ: Đơn Nét Mặt Bằng 1:100 (bo cung R=1.5D)";
            }
        }

        private void BtnCtnDrawPipe_Click(object sender, RoutedEventArgs e)
        {
            SendPlumbingCommand("VCTN", "Đang chạy VCTN (Vẽ ống nước Live Jig 60 FPS — phím tắt [D/S/M/Z/I/F/L/U])...");
        }

        private void BtnCtnPipeFromPl_Click(object sender, RoutedEventArgs e)
        {
            SendPlumbingCommand("VCTNPL", "Đang chạy VCTNPL (Chuyển Polyline/Line thành tuyến ống CTN)...");
        }

        private void BtnCtnInsertValve_Click(object sender, RoutedEventArgs e)
        {
            SendPlumbingCommand("VCTNVAN", "Đang chạy VCTNVAN (Cắt ống & chèn Van Bi / Van 1 Chiều / Nối Mềm / Y Lọc)...");
        }

        private void BtnCtnBoq_Click(object sender, RoutedEventArgs e)
        {
            SendPlumbingCommand("BOQCTN", "Đang chạy BOQCTN (Bóc tách khối lượng Ống + Phụ kiện CTN ra Bảng CAD & CSV)...");
        }



        private void BtnReloadPlumbingCatalog_Click(object sender, RoutedEventArgs e)

        {

            try

            {

                if (txtPlumbingLibPath != null) txtPlumbingLibPath.Text = PlumbingService.GetPrimaryLibraryPath();

                if (txtStatus != null) txtStatus.Text = "Đã cập nhật lại thư mục Block CTN!";

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi: {0}", ex.Message);

            }

        }



        private void BtnInsertPlumbingBlock_Click(object sender, RoutedEventArgs e)

        {

            try

            {

                Document doc = Application.DocumentManager.MdiActiveDocument;

                if (doc == null)

                {

                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";

                    return;

                }



                string blkName = "Ban_Cau_Ket_Hop";

                string dwgFile = "Ban_Cau_Ket_Hop.dwg";



                int selIndex = cbPlumbingCatalog != null ? cbPlumbingCatalog.SelectedIndex : 0;

                List<PlumbingBlockItem> catalog = PlumbingService.GetCatalog();

                if (selIndex >= 0 && selIndex < catalog.Count)

                {

                    blkName = Path.GetFileNameWithoutExtension(catalog[selIndex].FileName);

                    dwgFile = catalog[selIndex].FileName;

                }



                Application.MainWindow.Focus();

                PlumbingService.InsertSingleBlockWithPrompt(doc, blkName, dwgFile);

                if (txtStatus != null) txtStatus.Text = string.Format("✓ Đã chèn {0} vào bản vẽ thành công!", blkName);

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi chèn block: {0}", ex.Message);

            }

        }



        private PlumbingWaterSupplyInput GetWaterSupplyInputFromUi()

        {

            int wc = 6, lav = 6, sink = 2, shower = 4, urinal = 2, wm = 2, residents = 25;

            double floors = 5.0;



            int.TryParse(txtWsfuWc != null ? txtWsfuWc.Text : "6", out wc);

            int.TryParse(txtWsfuLav != null ? txtWsfuLav.Text : "6", out lav);

            int.TryParse(txtWsfuSink != null ? txtWsfuSink.Text : "2", out sink);

            int.TryParse(txtWsfuShower != null ? txtWsfuShower.Text : "4", out shower);

            int.TryParse(txtWsfuUrinal != null ? txtWsfuUrinal.Text : "2", out urinal);

            int.TryParse(txtWsfuWm != null ? txtWsfuWm.Text : "2", out wm);

            int.TryParse(txtWsfuResidents != null ? txtWsfuResidents.Text : "25", out residents);

            double.TryParse(txtWsfuFloors != null ? txtWsfuFloors.Text : "5", out floors);



            string bldType = "Nhà ở gia đình";

            if (cbPlumbingBuildingType != null)

            {

                ComboBoxItem item = cbPlumbingBuildingType.SelectedItem as ComboBoxItem;

                if (item != null && item.Content != null) bldType = item.Content.ToString();

            }



            return new PlumbingWaterSupplyInput

            {

                BuildingType = bldType,

                CountWc = wc,

                CountLavabo = lav,

                CountKitchenSink = sink,

                CountShower = shower,

                CountUrinal = urinal,

                CountWashingMachine = wm,

                ResidentCount = residents,

                FloorCount = floors

            };

        }



        private void BtnCalcWaterSupply_Click(object sender, RoutedEventArgs e)

        {

            try

            {

                PlumbingWaterSupplyInput inp = GetWaterSupplyInputFromUi();

                PlumbingWaterSupplyResult res = PlumbingService.CalculateWaterSupply(inp);



                if (txtResSupplyFlow != null) txtResSupplyFlow.Text = string.Format("{0:F1} WSFU | {1:F2} l/s ({2:F1} m³/h)", res.TotalWsfu, res.DesignFlowLs, res.DesignFlowM3h);

                if (txtResSupplyPipe != null) txtResSupplyPipe.Text = string.Format("{0} (v = {1:F2} m/s)", res.SuggestedPipeName, res.VelocityMs);

                if (txtResSupplyTanks != null) txtResSupplyTanks.Text = string.Format("{0:F1} m³/ngày | Bể ngầm {1:F1} m³ - Mái {2:F1} m³", res.DailyDemandM3, res.UndergroundTankM3, res.RoofTankM3);

                if (txtResBooster != null) txtResBooster.Text = string.Format("Cột áp H = {0:F1} m | Công suất P = {1:F1} kW", res.BoosterHeadM, res.BoosterPowerKw);



                if (txtStatus != null) txtStatus.Text = string.Format("✓ Đã tính xong nước cấp: {0:F1} WSFU, Q={1:F2} l/s, Ống {2}", res.TotalWsfu, res.DesignFlowLs, res.SuggestedPipeName);

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi tính nước cấp: {0}", ex.Message);

            }

        }



        private void BtnDrawWaterSupplyTable_Click(object sender, RoutedEventArgs e)

        {

            try

            {

                Document doc = Application.DocumentManager.MdiActiveDocument;

                if (doc == null)

                {

                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";

                    return;

                }



                PlumbingWaterSupplyInput inp = GetWaterSupplyInputFromUi();

                PlumbingWaterSupplyResult res = PlumbingService.CalculateWaterSupply(inp);



                Application.MainWindow.Focus();

                PlumbingService.DrawWaterSupplyTableInCad(doc, res, inp);



                if (txtStatus != null) txtStatus.Text = "✓ Đã vẽ Bảng Tính Nước Cấp & Bể Chứa vào CAD thành công!";

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi vẽ bảng: {0}", ex.Message);

            }

        }



        private PlumbingDrainageInput GetDrainageInputFromUi()

        {

            int wc = 6, lav = 6, sink = 2, fd = 6, shower = 4, residents = 25;

            double slope = 2.0;



            int.TryParse(txtDfuWc != null ? txtDfuWc.Text : "6", out wc);

            int.TryParse(txtDfuLav != null ? txtDfuLav.Text : "6", out lav);

            int.TryParse(txtDfuSink != null ? txtDfuSink.Text : "2", out sink);

            int.TryParse(txtDfuFd != null ? txtDfuFd.Text : "6", out fd);

            int.TryParse(txtDfuShower != null ? txtDfuShower.Text : "4", out shower);

            double.TryParse(txtDfuSlope != null ? txtDfuSlope.Text : "2.0", out slope);

            int.TryParse(txtWsfuResidents != null ? txtWsfuResidents.Text : "25", out residents);



            return new PlumbingDrainageInput

            {

                CountWc = wc,

                CountLavabo = lav,

                CountKitchenSink = sink,

                CountFloorDrain = fd,

                CountShower = shower,

                DesignSlopePercent = slope,

                ResidentCount = residents

            };

        }



        private void BtnCalcDrainage_Click(object sender, RoutedEventArgs e)

        {

            try

            {

                PlumbingDrainageInput inp = GetDrainageInputFromUi();

                PlumbingDrainageResult res = PlumbingService.CalculateDrainage(inp);



                if (txtResDfuTotal != null) txtResDfuTotal.Text = string.Format("{0:F1} DFU", res.TotalDfu);

                if (txtResSoilStack != null) txtResSoilStack.Text = string.Format("Phân {0} | Thải {1}", res.SoilStackDia, res.WasteStackDia);

                if (txtResDrainBranch != null) txtResDrainBranch.Text = string.Format("Nhánh {0} (i={1:F1}%) | Hơi {2}", res.HorizontalBranchDia, res.RecommendedSlopePercent, res.MainVentDia);

                if (txtResSepticTank != null) txtResSepticTank.Text = string.Format("V = {0:F1} m³ ({1})", res.SepticTankVolumeM3, res.SepticTankDimensions);



                if (txtStatus != null) txtStatus.Text = string.Format("✓ Đã tính xong thoát nước: {0:F1} DFU, Bể tự hoại {1:F1} m³", res.TotalDfu, res.SepticTankVolumeM3);

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi tính thoát nước: {0}", ex.Message);

            }

        }



        private void BtnDrawDrainageTable_Click(object sender, RoutedEventArgs e)

        {

            try

            {

                Document doc = Application.DocumentManager.MdiActiveDocument;

                if (doc == null)

                {

                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";

                    return;

                }



                PlumbingDrainageInput inp = GetDrainageInputFromUi();

                PlumbingDrainageResult res = PlumbingService.CalculateDrainage(inp);



                Application.MainWindow.Focus();

                PlumbingService.DrawDrainageTableInCad(doc, res, inp);



                if (txtStatus != null) txtStatus.Text = "✓ Đã vẽ Bảng Chọn Cỡ Ống Thoát Nước vào CAD thành công!";

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi vẽ bảng: {0}", ex.Message);

            }

        }



        private void BtnQuickPlaceToilet_Click(object sender, RoutedEventArgs e)

        {

            PlaceQuickPlumbingDevice("Ban_Cau_Ket_Hop", "Ban_Cau_Ket_Hop.dwg");

        }



        private void BtnQuickPlaceLavabo_Click(object sender, RoutedEventArgs e)

        {

            PlaceQuickPlumbingDevice("Chau_Rua_Lavabo", "Chau_Rua_Lavabo.dwg");

        }



        private void BtnQuickPlaceFloorDrain_Click(object sender, RoutedEventArgs e)

        {

            PlaceQuickPlumbingDevice("Pheu_Thu_San_FloorDrain", "Pheu_Thu_San_FloorDrain.dwg");

        }



        private void BtnQuickPlaceBoosterPump_Click(object sender, RoutedEventArgs e)

        {

            PlaceQuickPlumbingDevice("Cum_Bom_Cap_Nuoc_Booster", "Cum_Bom_Cap_Nuoc_Booster.dwg");

        }



        private void PlaceQuickPlumbingDevice(string blkName, string dwgFile)

        {

            try

            {

                Document doc = Application.DocumentManager.MdiActiveDocument;

                if (doc == null) return;

                Application.MainWindow.Focus();

                PlumbingService.InsertSingleBlockWithPrompt(doc, blkName, dwgFile);

                if (txtStatus != null) txtStatus.Text = string.Format("Đã bố trí {0} thành công!", blkName);

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi bố trí: {0}", ex.Message);

            }

        }



        #endregion







    }
}
