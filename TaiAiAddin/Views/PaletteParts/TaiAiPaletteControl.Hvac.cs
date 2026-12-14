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

        #region Nghiệp Vụ Phân Hệ Điều Hòa Không Khí (ĐHKK & Thông Gió)

        private List<HvacBlockItem> _allHvacCatalog = new List<HvacBlockItem>();
        private bool _isUpdatingHvacFilter = false;

        private void BtnOpenHvacFolder_Click(object sender, RoutedEventArgs e)
        {
            HvacService.OpenLibraryFolder();
        }

        public void ReloadHvacCatalog()
        {
            try
            {
                string libPath = HvacService.GetPrimaryLibraryPath();
                if (txtHvacLibPath != null) txtHvacLibPath.Text = libPath;

                _allHvacCatalog = HvacService.GetCatalog() ?? new List<HvacBlockItem>();

                _isUpdatingHvacFilter = true;
                try
                {
                    if (cbHvacCategory != null)
                    {
                        string prevCat = "";
                        ComboBoxItem prevCbi = cbHvacCategory.SelectedItem as ComboBoxItem;
                        if (prevCbi != null && prevCbi.Tag != null) prevCat = prevCbi.Tag.ToString();

                        cbHvacCategory.Items.Clear();

                        ComboBoxItem allItem = new ComboBoxItem();
                        allItem.Content = string.Format("Tất cả ({0})", _allHvacCatalog.Count);
                        allItem.Tag = "";
                        cbHvacCategory.Items.Add(allItem);

                        Dictionary<string, int> catCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        foreach (HvacBlockItem item in _allHvacCatalog)
                        {
                            string cat = string.IsNullOrEmpty(item.Category) ? "ĐHKK" : item.Category;
                            if (!catCounts.ContainsKey(cat)) catCounts[cat] = 0;
                            catCounts[cat]++;
                        }

                        List<string> sortedCats = catCounts.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
                        int selCatIdx = 0;
                        for (int i = 0; i < sortedCats.Count; i++)
                        {
                            string cat = sortedCats[i];
                            ComboBoxItem cbi = new ComboBoxItem();
                            cbi.Content = string.Format("{0} ({1})", cat, catCounts[cat]);
                            cbi.Tag = cat;
                            cbHvacCategory.Items.Add(cbi);
                            if (!string.IsNullOrEmpty(prevCat) && cat.Equals(prevCat, StringComparison.OrdinalIgnoreCase))
                            {
                                selCatIdx = i + 1;
                            }
                        }

                        cbHvacCategory.SelectedIndex = selCatIdx;
                    }
                }
                finally
                {
                    _isUpdatingHvacFilter = false;
                }

                ApplyHvacCatalogFilter(true);
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi nạp thư viện ĐHKK: {0}", ex.Message);
            }
        }

        private void ApplyHvacCatalogFilter(bool announceStatus)
        {
            if (_allHvacCatalog == null) _allHvacCatalog = new List<HvacBlockItem>();

            string selectedCat = "";
            if (cbHvacCategory != null)
            {
                ComboBoxItem catCbi = cbHvacCategory.SelectedItem as ComboBoxItem;
                if (catCbi != null && catCbi.Tag != null) selectedCat = catCbi.Tag.ToString();
            }

            string keyword = txtHvacSearch != null && txtHvacSearch.Text != null
                ? txtHvacSearch.Text.Trim()
                : "";

            List<HvacBlockItem> filtered = new List<HvacBlockItem>();
            foreach (HvacBlockItem item in _allHvacCatalog)
            {
                if (!string.IsNullOrEmpty(selectedCat) &&
                    !string.Equals(item.Category, selectedCat, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(keyword))
                {
                    bool match = (!string.IsNullOrEmpty(item.FileName) && item.FileName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                              || (!string.IsNullOrEmpty(item.Name) && item.Name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                              || (!string.IsNullOrEmpty(item.Category) && item.Category.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!match) continue;
                }

                filtered.Add(item);
            }

            if (cbHvacCatalog != null)
            {
                cbHvacCatalog.Items.Clear();
                foreach (HvacBlockItem item in filtered)
                {
                    ComboBoxItem cbi = new ComboBoxItem();
                    cbi.Content = string.Format("[{0}] {1}", item.Category, item.FileName);
                    cbi.Tag = item;
                    cbHvacCatalog.Items.Add(cbi);
                }
                if (cbHvacCatalog.Items.Count > 0)
                {
                    cbHvacCatalog.SelectedIndex = 0;
                }
            }

            if (badgeHvacBlockCount != null)
            {
                badgeHvacBlockCount.Text = filtered.Count == _allHvacCatalog.Count
                    ? string.Format("{0} BLOCKS", _allHvacCatalog.Count)
                    : string.Format("{0}/{1} BLOCKS", filtered.Count, _allHvacCatalog.Count);
            }

            if (announceStatus && txtStatus != null)
            {
                txtStatus.Text = string.Format("✓ Đã nạp thành công {0} Block ĐHKK từ thư viện!", _allHvacCatalog.Count);
            }
        }

        private void CbHvacCategory_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingHvacFilter || !IsLoaded) return;
            ApplyHvacCatalogFilter(false);
        }

        private void TxtHvacSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingHvacFilter || !IsLoaded) return;
            ApplyHvacCatalogFilter(false);
        }

        private void BtnReloadHvacCatalog_Click(object sender, RoutedEventArgs e)
        {
            ReloadHvacCatalog();
        }



                private void BtnRouteDuctAlongPl_Click(object sender, RoutedEventArgs e)

        {

            try

            {

                Document doc = Application.DocumentManager.MdiActiveDocument;

                if (doc == null)

                {

                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";

                    return;

                }



                // Đọc thông số UI trước khi chuyển focus sang AutoCAD

                string sysLayer = "Gió cấp";

                if (cbDuctSystemLayer != null)

                {

                    ComboBoxItem item = cbDuctSystemLayer.SelectedItem as ComboBoxItem;

                    if (item != null && item.Content != null) sysLayer = item.Content.ToString();

                }



                double q0 = 3000.0, v = 6.0, h = 300.0, stepDown = 20.0;

                double.TryParse(txtDuctFlowCmh != null ? txtDuctFlowCmh.Text : "3000", out q0);

                double.TryParse(txtDuctVelocity != null ? txtDuctVelocity.Text : "6.0", out v);

                double.TryParse(txtDuctHeight != null ? txtDuctHeight.Text : "300", out h);



                if (cbDuctStepDown != null)

                {

                    switch (cbDuctStepDown.SelectedIndex)

                    {

                        case 0: stepDown = 0.0; break;

                        case 1: stepDown = 15.0; break;

                        case 2: stepDown = 20.0; break;

                        case 3: stepDown = 25.0; break;

                        case 4: stepDown = 30.0; break;

                    }

                }



                DuctRoutingParams p = new DuctRoutingParams

                {

                    SystemType = sysLayer,

                    InitialAirFlowCmh = q0,

                    VelocityMs = v,

                    FixedHeightMm = h,

                    StepDownPercent = stepDown,

                    DrawDoubleLine = chkDuctDoubleLine == null || chkDuctDoubleLine.IsChecked == true,

                    DrawElbows = true,

                    DrawCenterline = chkDuctCenterline != null && chkDuctCenterline.IsChecked == true,

                    AddAnnotations = chkDuctAnnotations == null || chkDuctAnnotations.IsChecked == true

                };



                Application.MainWindow.Focus();

                using (DocumentLock docLock = doc.LockDocument())

                {

                    Editor ed = doc.Editor;
                    PromptSelectionOptions pso = new PromptSelectionOptions();
                    pso.MessageForAdding = "\n[ĐHKK] Quét chọn các đường Polyline / Line mồi định tuyến ống gió: ";
                    SelectionFilter filter = new SelectionFilter(new TypedValue[] {
                        new TypedValue((int)DxfCode.Start, "LWPOLYLINE,LINE,POLYLINE")
                    });
                    PromptSelectionResult psr = ed.GetSelection(pso, filter);
                    if (psr.Status != PromptStatus.OK || psr.Value == null || psr.Value.Count == 0) return;

                    List<ObjectId> plIds = new List<ObjectId>();
                    foreach (SelectedObject so in psr.Value)
                    {
                        if (so != null && !so.ObjectId.IsNull) plIds.Add(so.ObjectId);
                    }

                    bool ok = HvacService.RouteDuctAlongPolylines(doc, plIds, p);

                    if (ok && txtStatus != null)
                    {
                        txtStatus.Text = string.Format("✓ Đã vẽ tuyến ống gió ({0}, Q={1:F0} CMH, Co, Gót giày & KNM) thành công!", sysLayer, q0);
                    }

                }

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi vẽ ống gió: {0}", ex.Message);

            }

        }



        private void TxtRefCoolingKw_TextChanged(object sender, TextChangedEventArgs e)

        {

            try

            {

                if (txtRefCoolingKw == null || txtResRefnetModel == null) return;

                double kw = 28.0;

                double.TryParse(txtRefCoolingKw.Text, out kw);

                if (kw <= 0) kw = 28.0;



                DaikinRefnetSpec spec = HvacService.GetDaikinRefnetByCapacity(kw);

                txtResRefnetModel.Text = string.Format("DAIKIN {0} (<={1:F0} kW)", spec.ModelName.Replace("Bo_Chia_Gas_Daikin_", ""), spec.MaxKw);

                if (txtResGasPipe != null) txtResGasPipe.Text = string.Format("Gas: {0} (MEP_HVAC_ONG_DONG_GAS)", spec.GasPipeStr);

                if (txtResLiqPipe != null) txtResLiqPipe.Text = string.Format("Liq: {0} (MEP_HVAC_ONG_DONG_LONG)", spec.LiqPipeStr);

            }

            catch { }

        }



        private double GetSelectedRefTextHeight()
        {
            double h = 200.0;
            if (cbRefDrawScale != null && cbRefDrawScale.SelectedItem is ComboBoxItem)
            {
                ComboBoxItem item = (ComboBoxItem)cbRefDrawScale.SelectedItem;
                if (item.Tag != null)
                {
                    double parsed;
                    if (double.TryParse(item.Tag.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out parsed) && parsed > 0)
                    {
                        h = parsed;
                    }
                }
            }
            return h;
        }

        public RefrigerantRoutingParams GetRefParamsFromUi()
        {
            double kw = 28.0, spacing = 60.0;
            double.TryParse(txtRefCoolingKw != null ? txtRefCoolingKw.Text : "28.0", NumberStyles.Any, CultureInfo.InvariantCulture, out kw);
            double.TryParse(txtRefPipeSpacing != null ? txtRefPipeSpacing.Text : "60", NumberStyles.Any, CultureInfo.InvariantCulture, out spacing);
            if (kw <= 0) kw = 28.0;

            return new RefrigerantRoutingParams
            {
                TotalCoolingKw = kw,
                PipeSpacingMm = spacing,
                InsertRefnetJoints = chkInsertRefnetJoints == null || chkInsertRefnetJoints.IsChecked == true,
                DrawCombinedDrain = chkRefCombinedDrain != null && chkRefCombinedDrain.IsChecked == true,
                DrainSlopePercent = 1.0,
                AddAnnotations = chkRefAnnotations == null || chkRefAnnotations.IsChecked == true,
                TextHeight = GetSelectedRefTextHeight()
            };
        }

        private void CbRefDrawScale_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (!IsLoaded || !_isSettingsLoaded) return;
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return;

                double textH = GetSelectedRefTextHeight();
                int updated = HvacService.UpdateAllGasLabelsTextHeight(doc, textH);
                if (txtStatus != null)
                {
                    txtStatus.Text = string.Format(
                        CultureInfo.InvariantCulture,
                        "✓ Đã đổi tỷ lệ nhãn ống gas (Cỡ chữ {0:F0}mm), cập nhật {1} nhãn trên bản vẽ!",
                        textH, updated);
                }
            }
            catch { }
        }

        private void BtnDrawRefrigerantDirect_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";
                    return;
                }

                RefrigerantRoutingParams p = GetRefParamsFromUi();
                Application.MainWindow.Focus();

                bool ok = HvacService.DrawRefrigerantInteractive(doc, p);
                if (ok && txtStatus != null)
                {
                    txtStatus.Text = string.Format(
                        CultureInfo.InvariantCulture,
                        "✓ Đã vẽ trực tiếp tuyến Ống Gas (Cỡ chữ {0:F0}mm, Tự chia & Tự tính size)!",
                        p.TextHeight);
                }
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi vẽ ống gas trực tiếp: {0}", ex.Message);
            }
        }

        private void BtnRouteRefrigerantAlongPl_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";
                    return;
                }

                RefrigerantRoutingParams p = GetRefParamsFromUi();
                List<KeyValuePair<string, int>> existingClusters = HvacService.GetExistingGuideClusters(doc.Database);
                string suggestedCluster = string.Format("CUM{0}", existingClusters.Count + 1);

                GasGuideClusterDialog dlg = new GasGuideClusterDialog(suggestedCluster, existingClusters, false);
                bool? dlgRes = Application.ShowModalWindow(dlg);
                if (dlgRes != true || dlg.SelectedAction == GasGuideDialogAction.Cancel) return;

                Application.MainWindow.Focus();

                if (dlg.SelectedAction == GasGuideDialogAction.DrawGuide)
                {
                    string activeCluster = HvacService.StartNativeGuidePlineForCluster(doc, dlg.ClusterName);
                    if (txtStatus != null)
                    {
                        txtStatus.Text = string.Format(
                            "✓ Đang vẽ PLINE gốc trên layer MEP_HVAC_PL_MOI_{0}. Vẽ xong gõ [VG] + Enter để tự nối ống gas!",
                            activeCluster);
                    }
                    return;
                }

                if (dlg.SelectedAction == GasGuideDialogAction.RouteAll)
                {
                    int routedClusters, routedSegments;
                    bool ok = HvacService.RouteAllClusterGuidePolylines(doc, p, out routedClusters, out routedSegments);
                    if (txtStatus != null)
                    {
                        txtStatus.Text = ok
                            ? string.Format(
                                CultureInfo.InvariantCulture,
                                "✓ Đã chuyển đổi {0} cụm ({1} tuyến PL mồi) sang Ống Gas LWPOLYLINE & xóa sạch PL mồi!",
                                routedClusters, routedSegments)
                            : "Không tìm thấy đường PL mồi (MEP_HVAC_PL_MOI_*) nào trên bản vẽ!";
                    }
                    return;
                }

                using (DocumentLock docLock = doc.LockDocument())
                {
                    Editor ed = doc.Editor;
                    PromptSelectionOptions pso = new PromptSelectionOptions();
                    pso.MessageForAdding = "\n[ĐHKK] Quét chọn các đường Polyline / Line mồi định tuyến Ống Gas & Bộ Chia: ";
                    SelectionFilter filter = new SelectionFilter(new TypedValue[] {
                        new TypedValue((int)DxfCode.Start, "LWPOLYLINE,LINE,POLYLINE")
                    });
                    PromptSelectionResult psr = ed.GetSelection(pso, filter);
                    if (psr.Status != PromptStatus.OK || psr.Value == null || psr.Value.Count == 0) return;

                    List<ObjectId> plIds = new List<ObjectId>();
                    foreach (SelectedObject so in psr.Value)
                    {
                        if (so != null && !so.ObjectId.IsNull) plIds.Add(so.ObjectId);
                    }

                    bool ok = HvacService.RouteRefrigerantAlongPolylines(doc, plIds, p);

                    if (ok && txtStatus != null)
                    {
                        DaikinRefnetSpec spec = HvacService.GetDaikinRefnetByCapacity(p.TotalCoolingKw);
                        txtStatus.Text = string.Format(
                            CultureInfo.InvariantCulture,
                            "✓ Đã vẽ Ống Gas (Ø{0:0.##}/Ø{1:0.##}, Cỡ chữ {2:F0}mm), NTT-BOCHIAGA (R=100) & 1 Text/nhánh!",
                            spec.GasDiaMm, spec.LiqDiaMm, p.TextHeight);
                    }
                }
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi vẽ ống đồng: {0}", ex.Message);
            }
        }

        public double GetCurrentRefTextHeight()
        {
            return GetSelectedRefTextHeight();
        }

        private void ChkRefAutoFollowMove_Changed(object sender, RoutedEventArgs e)
        {
            if (!_isSettingsLoaded) return;
            try
            {
                bool enabled = chkRefAutoFollowMove != null && chkRefAutoFollowMove.IsChecked == true;
                GasTrunkDragService.SetAutoFollowEnabled(enabled);
                SavePaletteSettings();
                if (txtStatus != null)
                {
                    txtStatus.Text = enabled
                        ? "✓ Đã BẬT tự động co dãn nhánh ống gas khi dùng lệnh MOVE / STRETCH gốc!"
                        : "Đã TẮT chế độ tự động theo lệnh MOVE / STRETCH gốc (vẫn dùng lệnh DTG bình thường).";
                }
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi bật AutoFollow: {0}", ex.Message);
            }
        }

        private void BtnDragGasTrunk_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";
                    return;
                }

                Application.MainWindow.Focus();
                doc.SendStringToExecute("DTG ", true, false, true);
                if (txtStatus != null)
                {
                    txtStatus.Text = "▶ Đã kích hoạt lệnh DTG (nhấn Enter/Space để lặp lại sau khi xong).";
                }
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi dời tuyến chính ống gas: {0}", ex.Message);
            }
        }

        private void BtnCondensateIsoFromPlan_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";
                    return;
                }
                Application.MainWindow.Focus();
                doc.SendStringToExecute("ISONN ", true, false, true);
                if (txtStatus != null)
                {
                    txtStatus.Text = "▶ Đã kích hoạt lệnh ISONN (dựng Isometric 30° nước ngưng từ mặt bằng).";
                }
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi dựng Isometric nước ngưng: {0}", ex.Message);
            }
        }

        private void BtnCondensateIsoTypical_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";
                    return;
                }
                Application.MainWindow.Focus();
                doc.SendStringToExecute("ISONNMAU ", true, false, true);
                if (txtStatus != null)
                {
                    txtStatus.Text = "▶ Đã kích hoạt lệnh ISONNMAU (vẽ bộ Isometric nước ngưng điển hình).";
                }
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi vẽ Isometric nước ngưng điển hình: {0}", ex.Message);
            }
        }

        private void BtnAutoRouteRefrigerantClusters_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";
                    return;
                }

                Application.MainWindow.Focus();
                doc.SendStringToExecute("NTTAUTOGAS ", true, false, true);
                if (txtStatus != null)
                {
                    txtStatus.Text = "▶ Đã kích hoạt lệnh NTTAUTOGAS (nhấn Enter/Space để lặp lại sau khi xong).";
                }
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi tự động nối ống gas: {0}", ex.Message);
            }
        }

        private void BtnRecalcRefrigerantTree_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";
                    return;
                }

                double defaultLeafKw = 7.1;
                double textH = GetSelectedRefTextHeight();
                Application.MainWindow.Focus();

                double totalKw;
                int updatedCount;
                bool ok = HvacService.RecalculateRefrigerantNetwork(doc, defaultLeafKw, textH, out totalKw, out updatedCount);
                if (ok && txtStatus != null)
                {
                    txtStatus.Text = string.Format(
                        CultureInfo.InvariantCulture,
                        "✓ Đã tính lại toàn mạng ống gas: Tổng {0:F1} kW (~{1:F1} HP), Cỡ chữ {2:F0}mm, cập nhật {3} đoạn ống!",
                        totalKw, totalKw / 2.8, textH, updatedCount);
                }
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi tính lại mạng ống gas: {0}", ex.Message);
            }
        }



        private void BtnRouteDrainAlongPl_Click(object sender, RoutedEventArgs e)

        {

            try

            {

                Document doc = Application.DocumentManager.MdiActiveDocument;

                if (doc == null)

                {

                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";

                    return;

                }



                double slope = 1.0, startElev = 2.8, kw = 10.0;

                if (cbDrainSlope != null)

                {

                    switch (cbDrainSlope.SelectedIndex)

                    {

                        case 0: slope = 1.0; break;

                        case 1: slope = 1.5; break;

                        case 2: slope = 2.0; break;

                    }

                }

                double.TryParse(txtDrainStartElev != null ? txtDrainStartElev.Text : "2.8", out startElev);



                if (cbDrainPipeDia != null)

                {

                    switch (cbDrainPipeDia.SelectedIndex)

                    {

                        case 0: kw = 4.0; break;  // D27

                        case 1: kw = 12.0; break; // D34

                        case 2: kw = 25.0; break; // D42

                        case 3: kw = 40.0; break; // D49

                    }

                }



                DrainRoutingParams p = new DrainRoutingParams

                {

                    TotalCoolingKw = kw,

                    SlopePercent = slope,

                    StartElevationM = startElev,

                    AddSlopeArrow = chkDrainSlopeArrow == null || chkDrainSlopeArrow.IsChecked == true,

                    AddAnnotations = true

                };



                Application.MainWindow.Focus();

                using (DocumentLock docLock = doc.LockDocument())

                {

                    Editor ed = doc.Editor;

                    PromptEntityOptions peo = new PromptEntityOptions("\n[ĐHKK] Chọn đường Polyline (PL) định tuyến Ống Nước Ngưng: ");

                    peo.SetRejectMessage("\nChỉ chọn được đường Polyline (LWPOLYLINE)!");

                    peo.AddAllowedClass(typeof(Polyline), false);

                    PromptEntityResult per = ed.GetEntity(peo);

                    if (per.Status != PromptStatus.OK) return;



                    bool ok = HvacService.RouteCondensateDrainAlongPolyline(doc, per.ObjectId, p);

                    if (ok && txtStatus != null)

                    {

                        txtStatus.Text = string.Format("✓ Đã vẽ tuyến Ống Nước Ngưng (độ dốc i={0:F1}%, cao độ +{1:F2}m)!", slope, startElev);

                    }

                }

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi vẽ ống nước ngưng: {0}", ex.Message);

            }

        }



        private void BtnInsertHvacBlock_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";
                    return;
                }

                string blkName = "Mieng_Gio_Khuech_Tan_Vuong";
                string dwgFile = "Mieng_Gio_Khuech_Tan_Vuong.dwg";

                if (cbHvacCatalog != null && cbHvacCatalog.Items.Count == 0)
                {
                    if (txtStatus != null) txtStatus.Text = "Không có Block nào phù hợp với từ khóa / nhóm đang lọc!";
                    return;
                }

                ComboBoxItem selCbi = cbHvacCatalog != null ? cbHvacCatalog.SelectedItem as ComboBoxItem : null;
                HvacBlockItem tagItem = selCbi != null ? selCbi.Tag as HvacBlockItem : null;
                if (tagItem != null)
                {
                    blkName = tagItem.Name;
                    dwgFile = !string.IsNullOrEmpty(tagItem.FullPath) ? tagItem.FullPath : tagItem.FileName;
                }
                else
                {
                    int selIndex = cbHvacCatalog != null ? cbHvacCatalog.SelectedIndex : 0;
                    if (selIndex >= 0 && selIndex < _allHvacCatalog.Count)
                    {
                        blkName = _allHvacCatalog[selIndex].Name;
                        dwgFile = !string.IsNullOrEmpty(_allHvacCatalog[selIndex].FullPath) ? _allHvacCatalog[selIndex].FullPath : _allHvacCatalog[selIndex].FileName;
                    }
                }

                Application.MainWindow.Focus();
                HvacService.InsertSingleBlockWithPrompt(doc, blkName, dwgFile);
                if (txtStatus != null) txtStatus.Text = string.Format("✓ Đã chèn {0} vào bản vẽ thành công!", blkName);
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi chèn block: {0}", ex.Message);
            }
        }



        private HvacDuctCalcInput GetDuctInputFromUi()

        {

            double q = 1200.0, v = 5.5, h = 250.0, l = 15.0;

            double.TryParse(txtDuctFlowCmh != null ? txtDuctFlowCmh.Text : "1200", out q);

            double.TryParse(txtDuctVelocity != null ? txtDuctVelocity.Text : "5.5", out v);

            double.TryParse(txtDuctHeight != null ? txtDuctHeight.Text : "250", out h);

            double.TryParse(txtDuctLength != null ? txtDuctLength.Text : "15.0", out l);



            return new HvacDuctCalcInput

            {

                AirFlowCmh = q,

                VelocityMs = v,

                DuctHeightMm = h,

                DuctLengthM = l,

                DuctType = "Vuông"

            };

        }



        private void BtnCalcDuctSize_Click(object sender, RoutedEventArgs e)

        {

            try

            {

                HvacDuctCalcInput inp = GetDuctInputFromUi();

                HvacDuctCalcResult res = HvacService.CalculateDuctSize(inp);



                if (txtResDuctRect != null) txtResDuctRect.Text = string.Format("{0:F0} x {1:F0} mm (W/H={2:F1})", res.RectWidthMm, res.RectHeightMm, res.RectAspectRatio);

                if (txtResDuctRound != null) txtResDuctRound.Text = string.Format("Ø{0:F0} mm (Tính toán: Ø{1:F0} mm)", res.RoundStandardMm, res.RoundDiameterMm);

                if (txtResDuctLoss != null) txtResDuctLoss.Text = string.Format("v = {0:F2} m/s | {1:F2} Pa/m ({2:F1} Pa)", res.ActualVelocityMs, res.UnitFrictionLossPam, res.TotalFrictionLossPa);

                if (txtResDuctWeight != null) txtResDuctWeight.Text = string.Format("Tôn {0:F2}mm | {1:F1} m² (~{2:F1} kg)", res.SheetThicknessMm, res.SheetMetalAreaM2, res.SheetMetalWeightKg);



                if (txtStatus != null) txtStatus.Text = string.Format("✓ Đã tính xong ống gió: {0:F0}x{1:F0}mm, V={2:F2}m/s, Tôn {3:F1}kg", res.RectWidthMm, res.RectHeightMm, res.ActualVelocityMs, res.SheetMetalWeightKg);

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi tính ống gió: {0}", ex.Message);

            }

        }



        private void BtnDrawDuctTable_Click(object sender, RoutedEventArgs e)

        {

            try

            {

                Document doc = Application.DocumentManager.MdiActiveDocument;

                if (doc == null)

                {

                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";

                    return;

                }



                HvacDuctCalcInput inp = GetDuctInputFromUi();

                HvacDuctCalcResult res = HvacService.CalculateDuctSize(inp);



                Application.MainWindow.Focus();

                HvacService.DrawDuctSizingTableInCad(doc, res, inp);



                if (txtStatus != null) txtStatus.Text = "✓ Đã vẽ Bảng Tính Kích Thước Ống Gió vào CAD thành công!";

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi vẽ bảng: {0}", ex.Message);

            }

        }



        private void CbCoolingSpaceType_SelectionChanged(object sender, SelectionChangedEventArgs e)

        {

            if (cbCoolingSpaceType == null || txtCoolingSpecificLoad == null) return;

            switch (cbCoolingSpaceType.SelectedIndex)

            {

                case 0: txtCoolingSpecificLoad.Text = "200"; break; // Văn phòng

                case 1: txtCoolingSpecificLoad.Text = "160"; break; // Phòng ngủ / KS

                case 2: txtCoolingSpecificLoad.Text = "220"; break; // Phòng khách / Biệt thự

                case 3: txtCoolingSpecificLoad.Text = "250"; break; // TTTM

                case 4: txtCoolingSpecificLoad.Text = "320"; break; // Nhà hàng / Bếp

            }

        }



        private HvacCoolingCalcInput GetCoolingInputFromUi()

        {

            double area = 45.0, ceilingH = 3.2, specificLoad = 200.0, margin = 10.0;

            double.TryParse(txtCoolingArea != null ? txtCoolingArea.Text : "45.0", out area);

            double.TryParse(txtCoolingCeilingH != null ? txtCoolingCeilingH.Text : "3.2", out ceilingH);

            double.TryParse(txtCoolingSpecificLoad != null ? txtCoolingSpecificLoad.Text : "200", out specificLoad);

            double.TryParse(txtCoolingMargin != null ? txtCoolingMargin.Text : "10", out margin);



            string spaceType = "Văn phòng làm việc";

            if (cbCoolingSpaceType != null)

            {

                ComboBoxItem item = cbCoolingSpaceType.SelectedItem as ComboBoxItem;

                if (item != null && item.Content != null) spaceType = item.Content.ToString();

            }



            return new HvacCoolingCalcInput

            {

                SpaceType = spaceType,

                RoomAreaM2 = area,

                CeilingHeightM = ceilingH,

                CoolingIndexWPerM2 = specificLoad,

                SafetyMarginPercent = margin

            };

        }



        private void BtnCalcCooling_Click(object sender, RoutedEventArgs e)

        {

            try

            {

                HvacCoolingCalcInput inp = GetCoolingInputFromUi();

                HvacCoolingCalcResult res = HvacService.CalculateCoolingLoad(inp);



                if (txtResCoolingLoad != null) txtResCoolingLoad.Text = string.Format("{0:F2} kW (~{1:F0} BTU/h - {2:F1} RT)", res.TotalLoadKw, res.TotalLoadBtu, res.TotalLoadRt);

                if (txtResFcuModel != null) txtResFcuModel.Text = res.SuggestedFcuModel;

                if (txtResVrvOutdoor != null) txtResVrvOutdoor.Text = res.SuggestedVrvOutdoor;



                if (txtStatus != null) txtStatus.Text = string.Format("✓ Đã tính phụ tải lạnh: {0:F1} kW ({1:F0} BTU/h) cho diện tích {2:F1} m²", res.TotalLoadKw, res.TotalLoadBtu, res.RoomAreaM2);

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi tính phụ tải: {0}", ex.Message);

            }

        }



        private void BtnDrawCoolingTable_Click(object sender, RoutedEventArgs e)

        {

            try

            {

                Document doc = Application.DocumentManager.MdiActiveDocument;

                if (doc == null)

                {

                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ nào đang mở!";

                    return;

                }



                HvacCoolingCalcInput inp = GetCoolingInputFromUi();

                HvacCoolingCalcResult res = HvacService.CalculateCoolingLoad(inp);



                Application.MainWindow.Focus();

                HvacService.DrawCoolingLoadTableInCad(doc, res, inp);



                if (txtStatus != null) txtStatus.Text = "✓ Đã vẽ Bảng Tính Chọn FCU & VRV vào CAD thành công!";

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi vẽ bảng: {0}", ex.Message);

            }

        }



        private void BtnQuickPlaceDiffuser_Click(object sender, RoutedEventArgs e)

        {

            PlaceQuickHvacDevice("Mieng_Gio_Khuech_Tan_Vuong", "Mieng_Gio_Khuech_Tan_Vuong.dwg");

        }



        private void BtnQuickPlaceFcu_Click(object sender, RoutedEventArgs e)

        {

            PlaceQuickHvacDevice("Dan_Lanh_FCU_Giau_Tran", "Dan_Lanh_FCU_Giau_Tran.dwg");

        }



        private void BtnQuickPlaceVcd_Click(object sender, RoutedEventArgs e)

        {

            PlaceQuickHvacDevice("Van_Gio_Vuong_VCD", "Van_Gio_Vuong_VCD.dwg");

        }



        private void BtnQuickPlaceFireDamper_Click(object sender, RoutedEventArgs e)

        {

            PlaceQuickHvacDevice("Van_Dap_Lua_FD", "Van_Dap_Lua_FD.dwg");

        }



        private void PlaceQuickHvacDevice(string blkName, string dwgFile)

        {

            try

            {

                Document doc = Application.DocumentManager.MdiActiveDocument;

                if (doc == null) return;

                Application.MainWindow.Focus();

                HvacService.InsertSingleBlockWithPrompt(doc, blkName, dwgFile);

                if (txtStatus != null) txtStatus.Text = string.Format("Đã bố trí {0} thành công!", blkName);

            }

            catch (Exception ex)

            {

                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi bố trí: {0}", ex.Message);

            }

        }



        private const string AeroJaxDir = @"D:\01. NGUYEN TAN TAI\CODING AI\15. air flow\AeroJAX";
        private const string AeroJaxExportJson = @"D:\01. NGUYEN TAN TAI\CODING AI\15. air flow\AeroJAX\hvac_demo\autocad_addin_export.json";

        private static string EscapeJsonStr(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
        }

        private static bool IsStudioServerRunning()
        {
            try
            {
                using (System.Net.Sockets.TcpClient tc = new System.Net.Sockets.TcpClient())
                {
                    IAsyncResult ar = tc.BeginConnect("127.0.0.1", 8050, null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(350));
                    if (ok && tc.Connected)
                    {
                        tc.EndConnect(ar);
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private void LaunchAeroJaxHvac3dIfNeeded()
        {
            try
            {
                bool alreadyRunning = IsStudioServerRunning();
                if (!alreadyRunning)
                {
                    string pyExe = Path.Combine(AeroJaxDir, @".venv\Scripts\pythonw.exe");
                    if (!File.Exists(pyExe)) pyExe = Path.Combine(AeroJaxDir, @".venv\Scripts\python.exe");
                    string srvPy = Path.Combine(AeroJaxDir, @"hvac_demo\web_server.py");
                    if (File.Exists(pyExe) && File.Exists(srvPy))
                    {
                        ProcessStartInfo psi = new ProcessStartInfo
                        {
                            FileName = pyExe,
                            Arguments = string.Format("\"{0}\"", srvPy),
                            WorkingDirectory = AeroJaxDir,
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };
                        Process.Start(psi);
                        for (int i = 0; i < 20; i++)
                        {
                            System.Threading.Thread.Sleep(200);
                            if (IsStudioServerRunning()) break;
                        }
                    }
                }

                // Open Studio directly in browser (if already open, WebSocket auto-updates live!)
                if (!alreadyRunning)
                {
                    Process.Start(new ProcessStartInfo("http://localhost:8050") { UseShellExecute = true });
                }
            }
            catch { }
        }

        private void BtnOpenAeroJaxHvac3d_Click(object sender, RoutedEventArgs e)
        {
            LaunchAeroJaxHvac3dIfNeeded();
            try { Process.Start(new ProcessStartInfo("http://localhost:8050") { UseShellExecute = true }); } catch { }
            if (txtStatus != null) txtStatus.Text = "✓ Đã mở AeroJAX HVAC 3D Web Studio (http://localhost:8050)!";
        }

        private void BtnScanAndSimulateHvac3d_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    if (txtStatus != null) txtStatus.Text = "Không có bản vẽ AutoCAD nào đang mở!";
                    return;
                }

                Application.MainWindow.Focus();
                using (DocumentLock docLock = doc.LockDocument())
                {
                    Editor ed = doc.Editor;
                    PromptSelectionOptions pso = new PromptSelectionOptions();
                    pso.MessageForAdding = "\n[NTT HVAC 3D] Quét chọn vùng phòng ĐHKK (FCU, Ống gió, Miệng cấp/hồi, Text kích thước): ";
                    PromptSelectionResult psr = ed.GetSelection(pso);
                    if (psr.Status != PromptStatus.OK || psr.Value == null || psr.Value.Count == 0)
                    {
                        if (txtStatus != null) txtStatus.Text = "Đã hủy quét mô phỏng HVAC 3D.";
                        return;
                    }

                    Database db = doc.Database;
                    StringBuilder sb = new StringBuilder();
                    sb.Append("{\n");
                    sb.AppendFormat(CultureInfo.InvariantCulture, "  \"doc_name\": \"{0}\",\n", EscapeJsonStr(Path.GetFileName(doc.Name)));
                    sb.Append("  \"entities\": [\n");

                    int exported = 0;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                        foreach (SelectedObject so in psr.Value)
                        {
                            if (so == null || so.ObjectId.IsNull) continue;
                            Entity ent = tr.GetObject(so.ObjectId, OpenMode.ForRead) as Entity;
                            if (ent == null) continue;

                            string etype = ent.GetType().Name;
                            string layer = ent.Layer ?? "0";
                            int aci = ent.ColorIndex;
                            if (aci == 256 && lt.Has(layer))
                            {
                                LayerTableRecord ltr = tr.GetObject(lt[layer], OpenMode.ForRead) as LayerTableRecord;
                                if (ltr != null) aci = ltr.Color.ColorIndex;
                            }

                            string bname = "";
                            string textVal = "";
                            BlockReference br = ent as BlockReference;
                            DBText dbt = ent as DBText;
                            MText mt = ent as MText;
                            if (br != null)
                            {
                                BlockTableRecord btr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                                bname = btr != null ? btr.Name : br.Name;
                            }
                            else if (dbt != null)
                            {
                                textVal = dbt.TextString ?? "";
                            }
                            else if (mt != null)
                            {
                                textVal = mt.Text ?? "";
                            }

                            double x0 = 0, y0 = 0, x1 = 0, y1 = 0;
                            bool hasBox = false;
                            try
                            {
                                Extents3d ext = ent.GeometricExtents;
                                x0 = ext.MinPoint.X; y0 = ext.MinPoint.Y;
                                x1 = ext.MaxPoint.X; y1 = ext.MaxPoint.Y;
                                hasBox = true;
                            }
                            catch { }

                            if (!hasBox && string.IsNullOrEmpty(textVal)) continue;

                            // Export exact 2D vertices for Polyline boxes/reducers (3..16 vertices)
                            // OR smoothed 10-point centerline ("flex_pts") for corrugated flex duct Polylines (>16 vertices) & Splines!
                            string ptsJson = "";
                            Polyline plEnt = ent as Polyline;
                            Spline spEnt = ent as Spline;
                            if (plEnt != null && plEnt.NumberOfVertices >= 3 && plEnt.NumberOfVertices <= 16)
                            {
                                StringBuilder psb = new StringBuilder();
                                psb.Append(",\"pts\":[");
                                for (int vi = 0; vi < plEnt.NumberOfVertices; vi++)
                                {
                                    Point2d pv = plEnt.GetPoint2dAt(vi);
                                    if (vi > 0) psb.Append(",");
                                    psb.AppendFormat(CultureInfo.InvariantCulture, "[{0:F3},{1:F3}]", pv.X, pv.Y);
                                }
                                psb.Append("]");
                                ptsJson = psb.ToString();
                            }
                            else if (plEnt != null && plEnt.NumberOfVertices > 16)
                            {
                                // Moving-average bin centerline cancels corrugated rib zig-zags and extracts exact L/U/S flex curve!
                                int nVerts = plEnt.NumberOfVertices;
                                int bins = 10;
                                StringBuilder psb = new StringBuilder();
                                psb.Append(",\"flex_pts\":[");
                                for (int bi = 0; bi < bins; bi++)
                                {
                                    int i0 = (bi * nVerts) / bins;
                                    int i1 = ((bi + 1) * nVerts) / bins;
                                    if (i1 <= i0) i1 = Math.Min(nVerts, i0 + 1);
                                    double sx = 0, sy = 0;
                                    int cnt = 0;
                                    for (int vi = i0; vi < i1; vi++)
                                    {
                                        Point2d pv = plEnt.GetPoint2dAt(vi);
                                        sx += pv.X; sy += pv.Y; cnt++;
                                    }
                                    if (cnt > 0)
                                    {
                                        if (bi > 0) psb.Append(",");
                                        psb.AppendFormat(CultureInfo.InvariantCulture, "[{0:F3},{1:F3}]", sx / cnt, sy / cnt);
                                    }
                                }
                                psb.Append("]");
                                ptsJson = psb.ToString();
                            }
                            else if (spEnt != null)
                            {
                                try
                                {
                                    double p0 = spEnt.StartParam;
                                    double p1 = spEnt.EndParam;
                                    int samples = 10;
                                    StringBuilder psb = new StringBuilder();
                                    psb.Append(",\"flex_pts\":[");
                                    for (int si = 0; si < samples; si++)
                                    {
                                        double prm = p0 + (p1 - p0) * si / (samples - 1);
                                        Point3d pt = spEnt.GetPointAtParameter(prm);
                                        if (si > 0) psb.Append(",");
                                        psb.AppendFormat(CultureInfo.InvariantCulture, "[{0:F3},{1:F3}]", pt.X, pt.Y);
                                    }
                                    psb.Append("]");
                                    ptsJson = psb.ToString();
                                }
                                catch { }
                            }

                            if (exported > 0) sb.Append(",\n");
                            sb.AppendFormat(
                                CultureInfo.InvariantCulture,
                                "    {{\"type\":\"{0}\",\"layer\":\"{1}\",\"color\":{2},\"block\":\"{3}\",\"text\":\"{4}\",\"bbox\":[{5:F3},{6:F3},{7:F3},{8:F3}]{9}}}",
                                EscapeJsonStr(etype), EscapeJsonStr(layer), aci, EscapeJsonStr(bname), EscapeJsonStr(textVal),
                                x0, y0, x1, y1, ptsJson
                            );
                            exported++;
                        }
                        tr.Commit();
                    }

                    sb.Append("\n  ]\n}\n");

                    string outDir = Path.GetDirectoryName(AeroJaxExportJson);
                    if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
                    File.WriteAllText(AeroJaxExportJson, sb.ToString(), new UTF8Encoding(false));

                    ed.WriteMessage(string.Format("\n[NTT HVAC 3D] Đã xuất {0} đối tượng sang AeroJAX HVAC 3D!\n", exported));
                    if (txtStatus != null)
                        txtStatus.Text = string.Format("✓ Đã quét {0} đối tượng ĐHKK → Đang mô phỏng trên AeroJAX 3D!", exported);

                    LaunchAeroJaxHvac3dIfNeeded();
                }
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi quét mô phỏng HVAC 3D: {0}", ex.Message);
            }
        }



        #region Phân Hệ Ống Gió Block Chuẩn SMACNA + TCVN 5687:2024 (VOG / VON / VOPL / VPK / VOM / BOQOG)

        private void SyncSmacnaDuctConfigFromUi(DuctShape? forcedShape = null)
        {
            DuctDesignConfig cfg = DuctDrawingService.ActiveConfig ?? new DuctDesignConfig();

            double val;
            if (txtSmacnaW != null && double.TryParse(txtSmacnaW.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out val) && val >= 50.0)
                cfg.WidthMm = val;
            if (txtSmacnaH != null && double.TryParse(txtSmacnaH.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out val) && val >= 50.0)
                cfg.HeightMm = val;
            if (txtSmacnaD != null && double.TryParse(txtSmacnaD.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out val) && val >= 50.0)
                cfg.DiameterMm = val;
            if (txtSmacnaElev != null && !string.IsNullOrWhiteSpace(txtSmacnaElev.Text))
            {
                double elevMm;
                if (CadHelper.TryParseElevationMm(txtSmacnaElev.Text.Trim(), out elevMm))
                    cfg.BopElevationMm = elevMm;
            }
            if (chkSmacnaNoSplit != null)
                cfg.NoSplitSegments = (chkSmacnaNoSplit.IsChecked == true);
            if (chkSmacnaInsul != null)
                cfg.HasInsulation = (chkSmacnaInsul.IsChecked == true);
            if (cbSmacnaElbowStyle != null)
            {
                ComboBoxItem selItem = cbSmacnaElbowStyle.SelectedItem as ComboBoxItem;
                string tag = (selItem != null && selItem.Tag != null) ? selItem.Tag.ToString() : "RAD";
                cfg.ElbowStyle = string.Equals(tag, "SQ", StringComparison.OrdinalIgnoreCase)
                    ? DuctElbowStyle.SquareVanes
                    : DuctElbowStyle.RadiusStandard;
            }
            if (forcedShape.HasValue)
                cfg.Shape = forcedShape.Value;

            cfg.FlangeType = SmacnaStandards.GetRecommendedFlange(
                cfg.Shape == DuctShape.Round ? cfg.DiameterMm : Math.Max(cfg.WidthMm, cfg.HeightMm),
                cfg.Shape);
            DuctDrawingService.ActiveConfig = cfg;
        }

        private void ChkSmacnaNoSplit_Changed(object sender, RoutedEventArgs e)
        {
            if (DuctDrawingService.ActiveConfig == null) DuctDrawingService.ActiveConfig = new DuctDesignConfig();
            bool noSplit = (chkSmacnaNoSplit != null && chkSmacnaNoSplit.IsChecked == true);
            DuctDrawingService.ActiveConfig.NoSplitSegments = noSplit;
            if (txtStatus != null)
            {
                txtStatus.Text = noSplit
                    ? "✓ Chế độ vẽ ống gió: KHÔNG CHIA ĐOẠN (ống liền)."
                    : "✓ Chế độ vẽ ống gió: CHIA ĐỐT SMACNA (1180mm).";
            }
        }

        private void BtnSmacnaQuickSys_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            if (btn == null || btn.Tag == null) return;
            DuctDesignConfig cfg = DuctDrawingService.ActiveConfig ?? new DuctDesignConfig();
            DuctSystemType parsed;
            if (Enum.TryParse<DuctSystemType>(btn.Tag.ToString(), true, out parsed))
            {
                cfg.SystemType = parsed;
                DuctDrawingService.ActiveConfig = cfg;
                if (txtStatus != null)
                {
                    txtStatus.Text = string.Format("✓ Đã chọn hệ ống gió: {0} ({1})",
                        SmacnaStandards.GetSystemDuctPrefix(parsed), SmacnaStandards.GetSystemDisplayName(parsed));
                }
            }
            // Gọi thẳng VOG luôn cho thao tác 1-click siêu nhanh
            RunSmacnaCadCommand("VOG", string.Format("🌀 Vẽ ống gió {0} (VOG)...", SmacnaStandards.GetSystemDuctPrefix(cfg.SystemType)));
        }

        private void RunSmacnaCadCommand(string cmdName, string statusMsg, DuctShape? forcedShape = null)
        {
            SyncSmacnaDuctConfigFromUi(forcedShape);
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            if (txtStatus != null) txtStatus.Text = statusMsg;
            doc.SendStringToExecute("\x03\x03" + cmdName + " ", true, false, true);
        }

        private void BtnSmacnaVog_Click(object sender, RoutedEventArgs e)
        {
            RunSmacnaCadCommand("VOG", "🌀 Đang kích hoạt Live Jig vẽ ống gió Block SMACNA (VOG)...");
        }

        private void BtnSmacnaVogRect_Click(object sender, RoutedEventArgs e)
        {
            RunSmacnaCadCommand("VOG", "📐 Vẽ Ống Gió Vuông Live Jig (VOG)...", DuctShape.Rectangular);
        }

        private void BtnSmacnaVogRound_Click(object sender, RoutedEventArgs e)
        {
            RunSmacnaCadCommand("VOG", "⭕ Vẽ Ống Gió Tròn xoắn Live Jig (VOG)...", DuctShape.Round);
        }

        private void BtnSmacnaVogd_Click(object sender, RoutedEventArgs e)
        {
            SyncSmacnaDuctConfigFromUi();
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            if (txtStatus != null) txtStatus.Text = "⚡ VOGD: Chọn đầu ống gió ngang hoặc điểm đặt trục đứng...";
            if (Commands.IsStartupCommandRegistered("VOGD"))
            {
                doc.SendStringToExecute("\x03\x03VOGD ", true, false, true);
            }
            else
            {
                Application.MainWindow.Focus();
                DuctDrawingService.ExecuteVerticalDuctRiser();
            }
        }

        private void BtnPickSmacnaElev_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            DuctDesignConfig cfg = DuctDrawingService.ActiveConfig ?? new DuctDesignConfig();
            Application.MainWindow.Focus();
            string summary;
            if (DuctDrawingService.PickDuctElevationAndSize(doc, cfg, out summary))
            {
                if (txtSmacnaElev != null)
                    txtSmacnaElev.Text = string.Format(CultureInfo.InvariantCulture, "+{0:0.00}m", cfg.BopElevationMm / 1000.0);
                if (txtSmacnaW != null)
                    txtSmacnaW.Text = string.Format(CultureInfo.InvariantCulture, "{0:0}", cfg.WidthMm);
                if (txtSmacnaH != null)
                    txtSmacnaH.Text = string.Format(CultureInfo.InvariantCulture, "{0:0}", cfg.HeightMm);
                if (txtSmacnaD != null)
                    txtSmacnaD.Text = string.Format(CultureInfo.InvariantCulture, "{0:0}", cfg.DiameterMm);
                if (txtStatus != null) txtStatus.Text = summary;
            }
        }

        private void BtnSmacnaVon_Click(object sender, RoutedEventArgs e)
        {
            RunSmacnaCadCommand("VON", "🔀 Đang kích hoạt lệnh rẽ nhánh ShoeTap/Tê/Y từ ống chính (VON)...");
        }

        private void BtnSmacnaVopl_Click(object sender, RoutedEventArgs e)
        {
            RunSmacnaCadCommand("VOPL", "📐 Đang kích hoạt lệnh chuyển đường PL sang tuyến Block SMACNA (VOPL)...");
        }

        private void BtnSmacnaVpk_Click(object sender, RoutedEventArgs e)
        {
            RunSmacnaCadCommand("VPK", "🔧 Đang kích hoạt lệnh chèn Van gió / Cổ bạt / Co Z / Nắp bịt (VPK)...");
        }

        private void BtnSmacnaVom_Click(object sender, RoutedEventArgs e)
        {
            RunSmacnaCadCommand("VOM", "〰 Đang kích hoạt lệnh nối Ống mềm Flex tới miệng gió (VOM)...");
        }

        private void BtnSmacnaBoq_Click(object sender, RoutedEventArgs e)
        {
            RunSmacnaCadCommand("BOQOG", "📊 Đang tổng hợp BOQ tôn ống gió SMACNA & xuất bảng CAD + Excel (BOQOG)...");
        }

        private void BtnSmacnaOg3D_Click(object sender, RoutedEventArgs e)
        {
            RunSmacnaCadCommand("OG3D", "🧊 Đang dựng/đồng bộ mô hình BIM 3D LOD 300 từ tuyến 2D (OG3D)...");
        }

        private void BtnSmacnaTb3D_Click(object sender, RoutedEventArgs e)
        {
            RunSmacnaCadCommand("TB3D", "🌀 Đang mở tra cứu 464 Block Hybrid 2D+3D Quạt/FCU/AHU/Van/Miệng gió (TB3D)...");
        }

        private void BtnSmacnaTaoKho3D_Click(object sender, RoutedEventArgs e)
        {
            RunSmacnaCadCommand("TAOKHO3D", "📦 Đang khởi tạo kho 464 file Block Hybrid 2D+3D (NTT-3D-...)...");
        }

        private void BtnQuickSearchHvac3D_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Commands.OpenQuickBlockSearchDialog("HVAC", "Ống gió 3D");
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi mở Tìm nhanh Block Ống gió 3D: {0}", ex.Message);
            }
        }

        private void BtnOpenHvac3DFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string folder = Duct3DBlockLibraryService.Get3DLibraryRoot();
                Process.Start("explorer.exe", folder);
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi mở thư mục Ống gió 3D: {0}", ex.Message);
            }
        }

        #endregion

        #endregion




    }
}
