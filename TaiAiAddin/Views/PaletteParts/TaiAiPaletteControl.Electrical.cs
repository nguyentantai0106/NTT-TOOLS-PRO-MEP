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

        #region Các Button Thiết Kế Tủ Điện & Bóc Tách Khối Lượng Dây Ống
        private void BtnOpenElecDesignSuite_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc != null)
            {
                doc.SendStringToExecute("NTTELECDESIGN ", true, false, true);
            }
            else
            {
                try
                {
                    ElectricalDesignSuiteDialog dlg = new ElectricalDesignSuiteDialog();
                    dlg.ShowDialog();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(string.Format("Lỗi mở Trung tâm Tính toán Điện: {0}", ex.Message), "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void BtnOpenLightingDialog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                LightingDesignDialog dlg = new LightingDesignDialog();
                Application.ShowModalWindow(dlg);
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format("Lỗi mở Thiết Kế Chiếu Sáng: {0}", ex.Message), "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnQuickWireLights_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return;
                Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                LightingDesignService.ExecuteQuickWireLights(doc);
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format("Lỗi đi dây đèn nhanh: {0}", ex.Message), "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnExportLightingBoq_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return;
                Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                LightingDesignService.ExecuteExportLightingBoqTable(doc);
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format("Lỗi xuất bảng thống kê đèn: {0}", ex.Message), "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnSearchLightingBlocks_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc != null) doc.SendStringToExecute("NTTBLK ", true, false, true);
        }

        private void BtnOpenElectricalDialog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Window dialog = Commands.CreateElectricalPanelDialog();
                if (dialog == null)
                {
                    throw new InvalidOperationException("Không thể khởi tạo cửa sổ Sơ đồ nguyên lý tủ điện.");
                }
                try
                {
                    new System.Windows.Interop.WindowInteropHelper(dialog).Owner = Application.MainWindow.Handle;
                }
                catch { }
                dialog.ShowDialog();
            }
            catch (Exception ex)
            {
                Exception real = ex.InnerException ?? ex;
                MessageBox.Show(string.Format("Lỗi mở giao diện Tủ điện: {0}", real.Message), "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnOpenEnclosureDialog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                EnclosureLayoutDialog dialog = new EnclosureLayoutDialog();
                dialog.ShowDialog();
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format("Lỗi mở giao diện Mặt Bằng Bố Trí Vỏ Tủ: {0}", ex.Message), "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnSelectAndCalculate_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                MessageBox.Show("Không tìm thấy bản vẽ nào đang mở!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                Application.MainWindow.Focus();

                using (DocumentLock docLock = doc.LockDocument())
                {
                    txtStatus.Text = "Đang chờ người dùng quét chọn đối tượng trên bản vẽ...";

                    _currentStats = _calculatorService.CollectAndCalculateLengths(doc, out _currentSummary);

                    if (_currentStats == null || _currentStats.Count == 0)
                    {
                        txtStatus.Text = "Không có đối tượng Line/Pline nào được chọn.";
                        return;
                    }

                    bool isMeters = rbMeters.IsChecked == true;
                    dgResults.ItemsSource = null;
                    dgResults.ItemsSource = _currentStats;

                    txtTotalCount.Text = string.Format("{0} đối tượng", _currentSummary.GrandTotalCount);
                    txtTotalLength.Text = isMeters
                        ? string.Format("{0} m", _currentSummary.FormattedGrandTotalM)
                        : string.Format("{0:N2} mm", _currentSummary.GrandTotalLength);

                    btnCreateTableOnly.IsEnabled = true;
                    txtStatus.Text = string.Format("Đã quét thành công {0} đối tượng qua {1} Layer.", _currentSummary.GrandTotalCount, _currentStats.Count);

                    if (chkAutoCreateTable.IsChecked == true)
                    {
                        txtStatus.Text = "Vui lòng click chọn điểm đặt Bảng trên bản vẽ...";
                        bool created = _calculatorService.CreateSummaryTable(doc, _currentStats, _currentSummary, isMeters);
                        if (created)
                        {
                            txtStatus.Text = "Đã tạo bảng thống kê thành công trên AutoCAD!";
                        }
                        else
                        {
                            txtStatus.Text = "Đã hoàn thành thống kê (Chưa chèn bảng).";
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                txtStatus.Text = string.Format("Lỗi: {0}", ex.Message);
                if (doc.Editor != null)
                {
                    doc.Editor.WriteMessage(string.Format("\n[TaiAi Error] {0}\n{1}", ex.Message, ex.StackTrace));
                }
            }
        }

        private void BtnCreateTableOnly_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            if (_currentStats == null || _currentStats.Count == 0)
            {
                MessageBox.Show("Chưa có dữ liệu thống kê. Vui lòng quét chọn đối tượng trước!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                Application.MainWindow.Focus();

                using (DocumentLock docLock = doc.LockDocument())
                {
                    txtStatus.Text = "Vui lòng chọn điểm đặt Bảng trên bản vẽ...";
                    bool isMeters = rbMeters.IsChecked == true;
                    bool created = _calculatorService.CreateSummaryTable(doc, _currentStats, _currentSummary, isMeters);

                    if (created)
                    {
                        txtStatus.Text = "Đã chèn lại bảng thành công!";
                    }
                    else
                    {
                        txtStatus.Text = "Hủy thao tác chèn bảng.";
                    }
                }
            }
            catch (Exception ex)
            {
                txtStatus.Text = string.Format("Lỗi: {0}", ex.Message);
                if (doc.Editor != null)
                {
                    doc.Editor.WriteMessage(string.Format("\n[TaiAi Error] {0}", ex.Message));
                }
            }
        }
        #endregion

        #region Nghiệp Vụ Thang Máng Cáp (TMC)
        private void RegisterTmc3DSyncBridge()
        {
            CableTrayService.PaletteSettingsReader = delegate ()
            {
                if (this.Dispatcher == null) return null;
                if (this.Dispatcher.CheckAccess()) return GetCableTrayParamsFromUi();
                return (CableTrayParams)this.Dispatcher.Invoke(new Func<CableTrayParams>(GetCableTrayParamsFromUi));
            };
            CableTrayService.PaletteSettingsWriter = delegate (CableTrayParams p)
            {
                if (p == null || this.Dispatcher == null) return;
                this.Dispatcher.BeginInvoke(new Action(delegate () { ApplyCableTrayParamsToUi(p); }));
            };
        }

        private void ApplyCableTrayParamsToUi(CableTrayParams p)
        {
            if (p == null) return;
            try
            {
                if (cbTmcType != null)
                    cbTmcType.SelectedIndex = p.Type == CableTrayType.Ladder ? 1 : (p.Type == CableTrayType.Tray ? 2 : 0);
                if (cbTmcWidth != null)
                {
                    string wStr = ((int)Math.Round(p.WidthMm)).ToString();
                    cbTmcWidth.Text = wStr;
                    foreach (object item in cbTmcWidth.Items)
                    {
                        ComboBoxItem cbi = item as ComboBoxItem;
                        if (cbi != null && cbi.Content != null && cbi.Content.ToString().Trim() == wStr)
                        {
                            cbTmcWidth.SelectedItem = cbi;
                            break;
                        }
                    }
                }
                if (cbTmcHeight != null)
                {
                    string hStr = ((int)Math.Round(p.HeightMm)).ToString();
                    cbTmcHeight.Text = hStr;
                    foreach (object item in cbTmcHeight.Items)
                    {
                        ComboBoxItem cbi = item as ComboBoxItem;
                        if (cbi != null && cbi.Content != null && cbi.Content.ToString().Trim() == hStr)
                        {
                            cbTmcHeight.SelectedItem = cbi;
                            break;
                        }
                    }
                }
                if (txtTmcElevation != null && !string.IsNullOrEmpty(p.ElevationText))
                    txtTmcElevation.Text = p.ElevationText;
                if (chkTmcInsertSupports != null)
                    chkTmcInsertSupports.IsChecked = p.InsertSupports;
                if (txtTmcSupportSpacing != null && p.SupportSpacingM > 0.1)
                    txtTmcSupportSpacing.Text = p.SupportSpacingM.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                if (cbTmcMaterial != null)
                    cbTmcMaterial.SelectedIndex = (int)p.Material;
                SavePaletteSettings(false);
            }
            catch { }
        }

        private CableTrayParams GetCableTrayParamsFromUi()
        {
            CableTrayType trayType = CableTrayType.Trunking;
            if (cbTmcType != null && cbTmcType.SelectedIndex == 1)
                trayType = CableTrayType.Ladder;
            else if (cbTmcType != null && cbTmcType.SelectedIndex == 2)
                trayType = CableTrayType.Tray;

            double widthMm = 300;
            if (cbTmcWidth != null)
            {
                string wText = cbTmcWidth.Text;
                ComboBoxItem itemW = cbTmcWidth.SelectedItem as ComboBoxItem;
                if (string.IsNullOrEmpty(wText) && itemW != null && itemW.Content != null)
                    wText = itemW.Content.ToString();
                if (!string.IsNullOrEmpty(wText))
                {
                    System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(wText, @"\d+");
                    if (match.Success) double.TryParse(match.Value, out widthMm);
                }
                if (widthMm <= 0) widthMm = 300;
            }

            double heightMm = 100;
            if (cbTmcHeight != null)
            {
                string hText = cbTmcHeight.Text;
                ComboBoxItem itemH = cbTmcHeight.SelectedItem as ComboBoxItem;
                if (string.IsNullOrEmpty(hText) && itemH != null && itemH.Content != null)
                    hText = itemH.Content.ToString();
                if (!string.IsNullOrEmpty(hText))
                {
                    System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(hText, @"\d+");
                    if (match.Success) double.TryParse(match.Value, out heightMm);
                }
                if (heightMm <= 0) heightMm = 100;
            }
            // Quy chuẩn kỹ thuật TMC: Chiều cao H luôn luôn <= Bề rộng W (VD: 50W -> tự bóp H=50)
            if (heightMm > widthMm) heightMm = widthMm;

            double supportSpacingM = 1.5;
            if (txtTmcSupportSpacing != null)
            {
                double.TryParse(txtTmcSupportSpacing.Text.Replace(",", "."), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out supportSpacingM);
                if (supportSpacingM <= 0) supportSpacingM = 1.5;
            }

            double thicknessMm = 1.5;
            if (txtTmcThickness != null)
            {
                double.TryParse(txtTmcThickness.Text.Replace(",", "."), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out thicknessMm);
                if (thicknessMm <= 0) thicknessMm = 1.5;
            }

            string elevationText = "+3200mm";
            if (txtTmcElevation != null)
            {
                elevationText = (txtTmcElevation.Text ?? "").Trim();
            }

            double standardLengthM = 2.5;
            if (txtTmcStandardLength != null)
            {
                double.TryParse(txtTmcStandardLength.Text.Replace(",", "."), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out standardLengthM);
                if (standardLengthM <= 0) standardLengthM = 2.5;
            }

            bool insertSupports = (chkTmcInsertSupports != null && chkTmcInsertSupports.IsChecked == true);
            bool addAnnotations = (chkTmcAddAnnotations != null && chkTmcAddAnnotations.IsChecked == true);

            CableTrayMaterial mat = CableTrayMaterial.PowderCoatedStd;
            if (cbTmcMaterial != null && cbTmcMaterial.SelectedIndex == 1)
                mat = CableTrayMaterial.GalvanizedZinc;
            else if (cbTmcMaterial != null && cbTmcMaterial.SelectedIndex == 2)
                mat = CableTrayMaterial.HotDipGalvanized;

            string stdColorHex = "#CBD5E1";
            if (cbTmcStdColor != null)
            {
                ComboBoxItem cItem = cbTmcStdColor.SelectedItem as ComboBoxItem;
                if (cItem != null && cItem.Tag != null && !string.IsNullOrEmpty(cItem.Tag.ToString()))
                    stdColorHex = cItem.Tag.ToString().Trim();
            }

            return new CableTrayParams
            {
                Type = trayType,
                WidthMm = widthMm,
                HeightMm = heightMm,
                ThicknessMm = thicknessMm,
                SupportSpacingM = supportSpacingM,
                InsertSupports = insertSupports,
                AddAnnotations = addAnnotations,
                ElevationText = elevationText,
                StandardLengthM = standardLengthM,
                TextHeightMm = GetTextHeightFromScaleCombo(cbTmcDrawScale, 200.0),
                Material = mat,
                StdColorHex = stdColorHex
            };
        }

        private void CbTmcMaterial_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (pnlTmcStdColor == null || cbTmcMaterial == null) return;
            pnlTmcStdColor.Visibility = (cbTmcMaterial.SelectedIndex == 0) ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        }

        private void CbTmcStdColor_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (brdTmcStdColorPreview == null || cbTmcStdColor == null) return;
            ComboBoxItem cItem = cbTmcStdColor.SelectedItem as ComboBoxItem;
            if (cItem != null && cItem.Tag != null)
            {
                try
                {
                    System.Windows.Media.Color col = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(cItem.Tag.ToString());
                    brdTmcStdColorPreview.Background = new System.Windows.Media.SolidColorBrush(col);
                }
                catch { }
            }
        }

        private static double GetTextHeightFromScaleCombo(ComboBox cb, double defaultVal)
        {
            if (cb == null) return defaultVal;
            ComboBoxItem item = cb.SelectedItem as ComboBoxItem;
            if (item != null && item.Tag != null)
            {
                double val;
                if (double.TryParse(item.Tag.ToString().Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out val) && val > 0.1)
                    return val;
            }
            return defaultVal;
        }

        private void CbTmcDrawScale_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            double th = GetTextHeightFromScaleCombo(cbTmcDrawScale, 200.0);
            try
            {
                int cnt = CableTrayService.UpdateTmcTextScaleOnDrawing(doc, th, false);
                if (txtStatus != null)
                {
                    txtStatus.Text = cnt > 0
                        ? string.Format("Đã đổi cỡ chữ {0:0.#}mm cho {1} nhãn TMC trên bản vẽ!", th, cnt)
                        : string.Format("Đã đặt cỡ chữ TMC mới: {0:0.#}mm.", th);
                }
            }
            catch { }
        }

        private void BtnApplyTmcTextScale_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            double th = GetTextHeightFromScaleCombo(cbTmcDrawScale, 200.0);
            try
            {
                Application.MainWindow.Focus();
                int cnt = CableTrayService.UpdateTmcTextScaleOnDrawing(doc, th, true);
                if (txtStatus != null)
                    txtStatus.Text = string.Format("Đã áp dụng cỡ chữ {0:0.#}mm cho {1} nhãn TMC!", th, cnt);
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = "Lỗi cập nhật cỡ chữ TMC: " + ex.Message;
            }
        }

        private bool _isClampingTmcDim = false;

        public void OnTmcDimensionSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            OnTmcDimensionChanged(sender, e);
        }

        public void OnTmcDimensionChanged(object sender, RoutedEventArgs e)
        {
            if (_isClampingTmcDim) return;
            try
            {
                // Quy chuẩn kỹ thuật TMC: Chiều cao H luôn luôn <= Bề rộng W (VD: 100Wx100H nhảy sang 50W -> tự bóp 50Wx50H)
                if (cbTmcWidth != null && cbTmcHeight != null)
                {
                    double wVal = 300.0, hVal = 100.0;
                    ComboBoxItem iw = cbTmcWidth.SelectedItem as ComboBoxItem;
                    string wt = (sender == cbTmcWidth && iw != null && iw.Content != null) ? iw.Content.ToString() : cbTmcWidth.Text;
                    if (string.IsNullOrEmpty(wt) && iw != null && iw.Content != null) wt = iw.Content.ToString();
                    System.Text.RegularExpressions.Match mw = System.Text.RegularExpressions.Regex.Match(wt ?? "", @"\d+");
                    if (mw.Success) double.TryParse(mw.Value, out wVal);

                    ComboBoxItem ih = cbTmcHeight.SelectedItem as ComboBoxItem;
                    string ht = (sender == cbTmcHeight && ih != null && ih.Content != null) ? ih.Content.ToString() : cbTmcHeight.Text;
                    if (string.IsNullOrEmpty(ht) && ih != null && ih.Content != null) ht = ih.Content.ToString();
                    System.Text.RegularExpressions.Match mh = System.Text.RegularExpressions.Regex.Match(ht ?? "", @"\d+");
                    if (mh.Success) double.TryParse(mh.Value, out hVal);

                    if (wVal > 0 && hVal > wVal)
                    {
                        _isClampingTmcDim = true;
                        try
                        {
                            string clampedH = ((int)Math.Round(wVal)).ToString();
                            bool matched = false;
                            foreach (object item in cbTmcHeight.Items)
                            {
                                ComboBoxItem cbi = item as ComboBoxItem;
                                if (cbi != null && cbi.Content != null && cbi.Content.ToString().Trim() == clampedH)
                                {
                                    cbTmcHeight.SelectedItem = cbi;
                                    matched = true;
                                    break;
                                }
                            }
                            if (!matched) cbTmcHeight.SelectedIndex = -1;
                            cbTmcHeight.Text = clampedH;
                            if (txtStatus != null)
                                txtStatus.Text = string.Format("📏 Quy chuẩn H ≤ W: tự động bóp chiều cao H xuống {0}mm theo W={0}mm.", clampedH);
                        }
                        finally { _isClampingTmcDim = false; }
                    }
                }

                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return;
                Editor ed = doc.Editor;
                PromptSelectionResult psr = ed.SelectImplied();
                if (psr.Status == PromptStatus.OK && psr.Value != null && psr.Value.Count > 0)
                {
                    CableTrayParams p = GetCableTrayParamsFromUi();
                    int count = CableTrayService.UpdateBlockReferenceDimensions(doc, p, psr.Value);
                    if (count > 0 && txtStatus != null)
                    {
                        txtStatus.Text = string.Format("Đã tự động điều chỉnh {0} Block theo thông số W{1:F0}xH{2:F0}!",
                            count, p.WidthMm, p.HeightMm);
                    }
                }
            }
            catch { }
        }

        private void BtnPickTmcElev_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                MessageBox.Show("Không tìm thấy bản vẽ nào đang mở!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                CableTrayParams fallbackP = GetCableTrayParamsFromUi();
                Application.MainWindow.Focus();
                try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch { }

                string sampledElev;
                bool stampedNew;
                if (CableTrayService.PickElevationFromExistingTray(doc, fallbackP, out sampledElev, out stampedNew) &&
                    !string.IsNullOrEmpty(sampledElev))
                {
                    if (txtTmcElevation != null) txtTmcElevation.Text = sampledElev;
                    CableTrayParams updatedP = GetCableTrayParamsFromUi();
                    CableTrayService.PublishActiveParams(updatedP);
                    if (txtStatus != null)
                    {
                        txtStatus.Text = stampedNew
                            ? string.Format("💧 Đã hút cao độ EL {0} & tự đóng dấu XData cho máng hiện hữu!", sampledElev)
                            : string.Format("💧 Đã hút cao độ EL {0} từ máng hiện hữu vào Palette!", sampledElev);
                    }
                }
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = "Lỗi hút cao độ TMC: " + ex.Message;
            }
        }

        private void BtnUpdateSelectedTmc_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                MessageBox.Show("Không tìm thấy bản vẽ nào đang mở!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                CableTrayParams p = GetCableTrayParamsFromUi();
                Application.MainWindow.Focus();
                int count = CableTrayService.UpdateBlockReferenceDimensions(doc, p);
                if (count > 0 && txtStatus != null)
                {
                    txtStatus.Text = string.Format("Đã cập nhật thành công {0} Block Thang Máng Cáp theo kích thước W{1:F0}xH{2:F0}!",
                        count, p.WidthMm, p.HeightMm);
                }
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = string.Format("Lỗi cập nhật: {0}", ex.Message);
            }
        }

        private void HighlightActiveTmcButton(CableTrayType activeType)
        {
            try
            {
                Brush activeGlassBg = this.TryFindResource("MepBtnGlassActiveBg") as Brush;
                Brush activeGlassBorder = this.TryFindResource("MepBtnGlassActiveBorder") as Brush;

                Button[] btns = new Button[] { btnDrawTray, btnDrawTrunking, btnDrawLadder };
                CableTrayType[] types = new CableTrayType[] { CableTrayType.Tray, CableTrayType.Trunking, CableTrayType.Ladder };
                for (int i = 0; i < btns.Length; i++)
                {
                    if (btns[i] == null) continue;
                    bool isAct = (types[i] == activeType);
                    if (isAct)
                    {
                        if (activeGlassBg != null) btns[i].Background = activeGlassBg;
                        if (activeGlassBorder != null) btns[i].BorderBrush = activeGlassBorder;
                        btns[i].Foreground = Brushes.White;
                    }
                    else
                    {
                        btns[i].ClearValue(Button.BackgroundProperty);
                        btns[i].ClearValue(Button.BorderBrushProperty);
                        btns[i].ClearValue(Button.ForegroundProperty);
                    }
                }
            }
            catch { }
        }

        private void StartDrawTmcWithType(CableTrayType type, string typeName)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                MessageBox.Show("Không tìm thấy bản vẽ nào đang mở!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                // Đồng bộ ngầm ComboBox & làm nổi bật nút hệ đang chọn
                if (cbTmcType != null)
                {
                    if (type == CableTrayType.Trunking) cbTmcType.SelectedIndex = 0;
                    else if (type == CableTrayType.Ladder) cbTmcType.SelectedIndex = 1;
                    else if (type == CableTrayType.Tray) cbTmcType.SelectedIndex = 2;
                }
                HighlightActiveTmcButton(type);

                CableTrayParams p = GetCableTrayParamsFromUi();
                p.Type = type; // Khóa đúng loại của nút bấm độc lập
                CableTrayService.PublishActiveParams(p);

                string elevDisplay = !string.IsNullOrEmpty(p.ElevationText) ? (" | EL " + p.ElevationText) : "";
                if (txtStatus != null)
                {
                    txtStatus.Text = string.Format("⚡ Live Jig {0} (W{1:F0}xH{2:F0}{3}): Click điểm đầu hoặc mép máng chính để rẽ Tê...",
                        typeName, p.WidthMm, p.HeightMm, elevDisplay);
                }

                // Tách 3 lệnh độc lập; gửi \x03\x03 (ESC-ESC) trước để tự hủy sạch lệnh TMC cũ nếu đang dở mà không cần bấm ESC
                string targetCmd = (type == CableTrayType.Tray) ? "NTTTMCTRAY"
                    : (type == CableTrayType.Ladder ? "NTTTMCLADDER" : "NTTTMCTRUNKING");
                string dispatchCmd = Commands.IsStartupCommandRegistered(targetCmd) ? targetCmd : "NTTTMC";
                doc.SendStringToExecute("\x03\x03" + dispatchCmd + " ", true, false, true);
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = "Lỗi kích hoạt Live Jig: " + ex.Message;
            }
        }

        private void BtnDrawTray_Click(object sender, RoutedEventArgs e)
        {
            StartDrawTmcWithType(CableTrayType.Tray, "Khay Cáp (Tray)");
        }

        private void BtnDrawTrunking_Click(object sender, RoutedEventArgs e)
        {
            StartDrawTmcWithType(CableTrayType.Trunking, "Trunking (Máng Cáp)");
        }

        private void BtnDrawLadder_Click(object sender, RoutedEventArgs e)
        {
            StartDrawTmcWithType(CableTrayType.Ladder, "Thang Điện (Ladder)");
        }

        private void BtnDrawTmcManual_Click(object sender, RoutedEventArgs e)
        {
            BtnDrawTrunking_Click(sender, e);
        }

        private void BtnConnectTmcZ_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                MessageBox.Show("Không tìm thấy bản vẽ nào đang mở!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                CableTrayParams p = GetCableTrayParamsFromUi();
                CableTrayService.PublishActiveParams(p);
                if (txtStatus != null)
                    txtStatus.Text = "⚡ NTTTMCZ: Quét chọn 2 đoạn máng thẳng hàng khác cao độ để mở bảng XDATA LOD 400...";
                Application.MainWindow.Focus();
                if (Commands.IsStartupCommandRegistered("NTTTMCZ"))
                {
                    doc.SendStringToExecute("\x03\x03NTTTMCZ ", true, false, true);
                }
                else
                {
                    CableTrayService.ConnectTwoTraysWithZOffset(doc, p);
                }
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = "Lỗi NTTTMCZ: " + ex.Message;
            }
        }
        #endregion

        private void BtnRouteTmcAlongPl_Click(object sender, RoutedEventArgs e)

        {

            Document doc = Application.DocumentManager.MdiActiveDocument;

            if (doc == null)

            {

                MessageBox.Show("Không tìm thấy bản vẽ nào đang mở!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);

                return;

            }

            Editor ed = doc.Editor;



            try

            {

                CableTrayParams p = GetCableTrayParamsFromUi();

                Application.MainWindow.Focus();



                int routedCount = 0;

                while (true)

                {

                    PromptEntityOptions peo = new PromptEntityOptions("\n[NTT TOOLS] Chọn đường Polyline (PL) định tuyến Thang Máng Cáp (hoặc ENTER/ESC để kết thúc): ");

                    peo.SetRejectMessage("\nChỉ được chọn đối tượng Polyline!");

                    peo.AddAllowedClass(typeof(Polyline), exactMatch: false);

                    peo.AllowNone = true;

                    PromptEntityResult per = ed.GetEntity(peo);

                    if (per.Status != PromptStatus.OK) break;



                    using (DocumentLock docLock = doc.LockDocument())

                    {

                        CableTrayRouteResult res = CableTrayService.RouteCableTrayAlongPolyline(doc, per.ObjectId, p);

                        if (res != null)

                        {

                            _paletteLastTmcResult = res;

                            _paletteLastTmcParams = p;

                            routedCount++;

                            txtStatus.Text = string.Format("Đã vẽ xong tuyến {0} {1}: {2:F2}m, {3} Co 90°, {4} Co 45°, {5} Giá đỡ.",

                                res.TypeName, res.DimensionLabel, res.TotalLengthM, res.Elbow90Count, res.Elbow45Count, res.SupportCount);

                        }

                    }

                }

            }

            catch (Exception ex)

            {

                txtStatus.Text = string.Format("Lỗi định tuyến TMC: {0}", ex.Message);

                if (ed != null)

                {

                    ed.WriteMessage(string.Format("\n[NTT Error] {0}", ex.Message));

                }

            }

        }



        private void BtnDrawTmcBOMTable_Click(object sender, RoutedEventArgs e)

        {

            Document doc = Application.DocumentManager.MdiActiveDocument;

            if (doc == null)

            {

                MessageBox.Show("Không tìm thấy bản vẽ nào đang mở!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);

                return;

            }



            try

            {

                CableTrayParams p = _paletteLastTmcParams ?? GetCableTrayParamsFromUi();

                CableTrayRouteResult res = _paletteLastTmcResult;



                if (res == null)

                {

                    res = new CableTrayRouteResult

                    {

                        TypeName = p.Type == CableTrayType.Ladder ? "Thang Cáp (Cable Ladder)" : (p.Type == CableTrayType.Tray ? "Khay Cáp (Perforated Cable Tray)" : "Máng Cáp (Cable Trunking)"),

                        DimensionLabel = string.Format("{0}x{1} mm", p.WidthMm, p.HeightMm),

                        WidthMm = p.WidthMm,

                        HeightMm = p.HeightMm,

                        ThicknessMm = p.ThicknessMm,

                        TotalLengthM = 15.0,

                        SupportCount = 11,

                        ElbowCount = 2,

                        SegmentCount = 3,

                        SheetMetalWeightKg = 110.0

                    };

                }



                Application.MainWindow.Focus();

                using (DocumentLock docLock = doc.LockDocument())

                {

                    txtStatus.Text = "Click chọn điểm đặt Bảng Bóc Tách Khối Lượng TMC trên bản vẽ...";

                    CableTrayService.DrawCableTrayBOMTableInCad(doc, res, p);

                    txtStatus.Text = "Đã xuất Bảng Bóc Tách Khối Lượng TMC vào bản vẽ CAD!";

                }

            }

            catch (Exception ex)

            {

                txtStatus.Text = string.Format("Lỗi xuất bảng BOM: {0}", ex.Message);

                if (doc.Editor != null)

                {

                    doc.Editor.WriteMessage(string.Format("\n[NTT Error] {0}", ex.Message));

                }

            }

        }



        private void BtnOpenTmcFolder_Click(object sender, RoutedEventArgs e)
        {
            CableTrayService.OpenLibraryFolder();
            if (txtStatus != null) txtStatus.Text = "Đã mở thư mục Thư Viện Thang Máng Cáp trong File Explorer.";
        }

        #region Nghiệp Vụ Ống Điện Cứng & Ống Ruột Gà (uPVC D16-D40 | Thép EMT & IMC D20-D50)

        private ConduitMaterial _selectedConduitMaterial = ConduitMaterial.Pvc;

        private void BtnConduitMaterial_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            string tag = (btn != null && btn.Tag != null) ? btn.Tag.ToString().ToUpperInvariant() : "PVC";
            ConduitMaterial mat = ConduitMaterial.Pvc;
            if (tag == "EMT") mat = ConduitMaterial.SteelEmt;
            else if (tag == "IMC") mat = ConduitMaterial.SteelImc;
            ApplyConduitMaterialToUi(mat);
        }

        private void ApplyConduitMaterialToUi(ConduitMaterial mat)
        {
            int prevDiam = ReadSelectedConduitDiameterFromCombo();
            int prevJuncIdx = (cbConduitJunctionMode != null && cbConduitJunctionMode.SelectedIndex >= 0) ? cbConduitJunctionMode.SelectedIndex : 0;
            int prevClampIdx = (cbConduitClampKind != null && cbConduitClampKind.SelectedIndex >= 0) ? cbConduitClampKind.SelectedIndex : 0;

            _selectedConduitMaterial = mat;
            bool isSteel = (mat == ConduitMaterial.SteelEmt || mat == ConduitMaterial.SteelImc);

            // 1. Làm nổi bật nút Hệ ống đang chọn
            Button[] matBtns = new Button[] { btnConduitMatPvc, btnConduitMatEmt, btnConduitMatImc };
            for (int i = 0; i < matBtns.Length; i++)
            {
                if (matBtns[i] == null) continue;
                matBtns[i].ClearValue(Button.BackgroundProperty);
                matBtns[i].ClearValue(Button.BorderBrushProperty);
                matBtns[i].ClearValue(Button.ForegroundProperty);
                matBtns[i].FontWeight = FontWeights.Normal;
            }
            Button activeMatBtn = (mat == ConduitMaterial.Pvc) ? btnConduitMatPvc
                : (mat == ConduitMaterial.SteelEmt ? btnConduitMatEmt : btnConduitMatImc);
            if (activeMatBtn != null)
            {
                Brush activeGlassBg = this.TryFindResource("MepBtnGlassActiveBg") as Brush;
                Brush activeGlassBorder = this.TryFindResource("MepBtnGlassActiveBorder") as Brush;
                if (activeGlassBg != null) activeMatBtn.Background = activeGlassBg;
                if (activeGlassBorder != null) activeMatBtn.BorderBrush = activeGlassBorder;
                activeMatBtn.Foreground = Brushes.White;
                activeMatBtn.FontWeight = FontWeights.Bold;
            }

            // 2. Đồng bộ dải đường kính theo vật liệu
            if (cbConduitDiam != null)
            {
                cbConduitDiam.Items.Clear();
                if (!isSteel)
                {
                    int[] pvcD = new int[] { 16, 20, 25, 32, 40 };
                    int pick = 1;
                    for (int i = 0; i < pvcD.Length; i++)
                    {
                        ComboBoxItem ci = new ComboBoxItem();
                        ci.Content = string.Format("D{0} (Ø{0}mm)", pvcD[i]);
                        ci.Tag = pvcD[i].ToString(CultureInfo.InvariantCulture);
                        cbConduitDiam.Items.Add(ci);
                        if (pvcD[i] == prevDiam) pick = i;
                    }
                    cbConduitDiam.SelectedIndex = pick;
                }
                else
                {
                    int[] stlD = new int[] { 20, 25, 32, 40, 50 };
                    string[] inchLbl = new string[] { "1/2\"", "3/4\"", "1\"", "1-1/4\"", "1-1/2\"" };
                    int pick = 0;
                    for (int i = 0; i < stlD.Length; i++)
                    {
                        ComboBoxItem ci = new ComboBoxItem();
                        ci.Content = string.Format("D{0} ({1})", stlD[i], inchLbl[i]);
                        ci.Tag = stlD[i].ToString(CultureInfo.InvariantCulture);
                        cbConduitDiam.Items.Add(ci);
                        if (stlD[i] == prevDiam) pick = i;
                    }
                    cbConduitDiam.SelectedIndex = pick;
                }
            }

            // 3. Đồng bộ Góc cua & Rẽ nhánh
            if (cbConduitJunctionMode != null)
            {
                cbConduitJunctionMode.Items.Clear();
                if (!isSteel)
                {
                    cbConduitJunctionMode.Items.Add(new ComboBoxItem { Content = "Uốn/Co góc + Rẽ nhánh Box V240" });
                    cbConduitJunctionMode.Items.Add(new ComboBoxItem { Content = "Toàn bộ Hộp chia ngả V240 (2L/3)" });
                }
                else
                {
                    cbConduitJunctionMode.Items.Add(new ComboBoxItem { Content = "Uốn/Co góc + Hộp chia ngả thép" });
                    cbConduitJunctionMode.Items.Add(new ComboBoxItem { Content = "Toàn bộ Hộp chia ngả thép tròn" });
                }
                cbConduitJunctionMode.SelectedIndex = Math.Min(prevJuncIdx, cbConduitJunctionMode.Items.Count - 1);
            }

            // 4. Đồng bộ Loại kẹp giữ ống (Thép bổ sung Kẹp treo ty ren SKI/Clevis)
            if (cbConduitClampKind != null)
            {
                cbConduitClampKind.Items.Clear();
                if (!isSteel)
                {
                    cbConduitClampKind.Items.Add(new ComboBoxItem { Content = "Kẹp chữ C đế vít (V280)" });
                    cbConduitClampKind.Items.Add(new ComboBoxItem { Content = "Kẹp Omega 2 tai" });
                }
                else
                {
                    cbConduitClampKind.Items.Add(new ComboBoxItem { Content = "Kẹp chữ C thép có đế" });
                    cbConduitClampKind.Items.Add(new ComboBoxItem { Content = "Kẹp Omega 2 tai thép" });
                    cbConduitClampKind.Items.Add(new ComboBoxItem { Content = "Kẹp treo ty ren (SKI / Clevis)" });
                }
                cbConduitClampKind.SelectedIndex = Math.Min(prevClampIdx, cbConduitClampKind.Items.Count - 1);
            }

            // 5. Đồng bộ chiều dài 1 cây ống chuẩn & mô tả nhãn
            if (txtConduitStickLen != null)
            {
                txtConduitStickLen.Text = isSteel ? "3.05" : "2.92";
            }
            if (chkConduitAnnot != null)
            {
                if (mat == ConduitMaterial.SteelEmt)
                    chkConduitAnnot.Content = "Tự động đánh nhãn gọn (EMT Ø / FMC Ø)";
                else if (mat == ConduitMaterial.SteelImc)
                    chkConduitAnnot.Content = "Tự động đánh nhãn gọn (IMC Ø / FMC Ø)";
                else
                    chkConduitAnnot.Content = "Tự động đánh nhãn gọn (PVC Ø / FLEX Ø)";
            }

            if (txtStatus != null)
            {
                string matName = (mat == ConduitMaterial.SteelEmt) ? "Ống thép trơn EMT + Ruột gà lõi thép FMC (D20–D50, cây 3.05m)"
                    : (mat == ConduitMaterial.SteelImc ? "Ống thép ren IMC + Ruột gà lõi thép FMC (D20–D50, cây 3.05m)"
                    : "Ống nhựa uPVC + Ruột gà nhựa (D16–D40, cây 2.92m)");
                txtStatus.Text = "Đã chuyển hệ ống: " + matName;
            }
        }

        private int ReadSelectedConduitDiameterFromCombo()
        {
            if (cbConduitDiam == null) return 20;
            ComboBoxItem selItem = cbConduitDiam.SelectedItem as ComboBoxItem;
            if (selItem != null && selItem.Tag != null)
            {
                int dTag;
                if (int.TryParse(selItem.Tag.ToString(), out dTag)) return dTag;
            }
            int idx = cbConduitDiam.SelectedIndex;
            if (_selectedConduitMaterial == ConduitMaterial.Pvc)
            {
                if (idx == 0) return 16;
                if (idx == 1) return 20;
                if (idx == 2) return 25;
                if (idx == 3) return 32;
                if (idx == 4) return 40;
            }
            else
            {
                if (idx == 0) return 20;
                if (idx == 1) return 25;
                if (idx == 2) return 32;
                if (idx == 3) return 40;
                if (idx == 4) return 50;
            }
            return 20;
        }

        private ConduitParams GetConduitParamsFromUi(ConduitKind? forcedKind = null)
        {
            int diam = ConduitParams.NormalizeDiameterForMaterial(ReadSelectedConduitDiameterFromCombo(), _selectedConduitMaterial);

            ConduitJunctionMode jMode = (cbConduitJunctionMode != null && cbConduitJunctionMode.SelectedIndex == 1)
                ? ConduitJunctionMode.JunctionBoxV240
                : ConduitJunctionMode.ElbowAndTee;

            ConduitClampKind cKind = ConduitClampKind.ClipC_V280;
            if (cbConduitClampKind != null)
            {
                if (cbConduitClampKind.SelectedIndex == 1) cKind = ConduitClampKind.Omega;
                else if (cbConduitClampKind.SelectedIndex == 2) cKind = ConduitClampKind.HangerSki;
            }

            string elev = (txtConduitElevation != null && !string.IsNullOrWhiteSpace(txtConduitElevation.Text))
                ? txtConduitElevation.Text.Trim()
                : "+3200mm";

            double clampSp = 1.2;
            if (txtConduitClampSpacing != null)
            {
                double.TryParse(txtConduitClampSpacing.Text.Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out clampSp);
                if (clampSp < 0.2) clampSp = 1.2;
            }

            double defaultStick = (_selectedConduitMaterial == ConduitMaterial.Pvc) ? 2.92 : 3.05;
            double stickM = defaultStick;
            if (txtConduitStickLen != null)
            {
                double.TryParse(txtConduitStickLen.Text.Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out stickM);
                if (stickM < 0.5) stickM = defaultStick;
            }

            return new ConduitParams
            {
                Material = _selectedConduitMaterial,
                Kind = forcedKind.HasValue ? forcedKind.Value : ConduitKind.Rigid,
                DiameterMm = diam,
                JunctionMode = jMode,
                ClampKind = cKind,
                ElevationText = elev,
                ClampSpacingM = clampSp,
                StickLengthM = stickM,
                InsertCouplings = chkConduitCouplings == null || chkConduitCouplings.IsChecked == true,
                InsertClamps = chkConduitClamps == null || chkConduitClamps.IsChecked == true,
                AddAnnotations = chkConduitAnnot == null || chkConduitAnnot.IsChecked == true,
                TextHeightMm = GetActiveConduitTextHeightMm()
            };
        }

        private bool _syncingConduitTextHeight = false;

        private double GetActiveConduitTextHeightMm()
        {
            if (txtConduitTextHeight != null && !string.IsNullOrWhiteSpace(txtConduitTextHeight.Text))
            {
                double customH;
                if (double.TryParse(txtConduitTextHeight.Text.Trim().Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out customH) && customH > 0.1)
                    return customH;
            }
            return GetTextHeightFromScaleCombo(cbConduitDrawScale, 200.0);
        }

        private void ApplyConduitTextHeightImmediately(double th)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null || th <= 0.1) return;
            try
            {
                int cnt = ConduitService.UpdateConduitTextScaleOnDrawing(doc, th, false);
                if (txtStatus != null)
                {
                    txtStatus.Text = cnt > 0
                        ? string.Format("Đã đổi cỡ chữ {0:0.#}mm cho {1} đối tượng chữ trên bản vẽ!", th, cnt)
                        : string.Format("Đã đặt cỡ chữ Ống Điện mới: {0:0.#}mm (bấm 🔄 hoặc CCOD để quét chọn chữ bất kỳ).", th);
                }
            }
            catch { }
        }

        private void CbConduitDrawScale_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _syncingConduitTextHeight) return;
            double th = GetTextHeightFromScaleCombo(cbConduitDrawScale, 200.0);
            if (txtConduitTextHeight != null)
            {
                _syncingConduitTextHeight = true;
                try { txtConduitTextHeight.Text = th.ToString("0.#", CultureInfo.InvariantCulture); }
                finally { _syncingConduitTextHeight = false; }
            }
            ApplyConduitTextHeightImmediately(th);
        }

        private void TxtConduitTextHeight_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                double th = GetActiveConduitTextHeightMm();
                ApplyConduitTextHeightImmediately(th);
                e.Handled = true;
            }
        }

        private void TxtConduitTextHeight_LostFocus(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded || _syncingConduitTextHeight) return;
            double th = GetActiveConduitTextHeightMm();
            ApplyConduitTextHeightImmediately(th);
        }

        private void BtnApplyConduitTextScale_Click(object sender, RoutedEventArgs e)
        {
            ConduitParams p = GetConduitParamsFromUi(ConduitKind.Rigid);
            DispatchConduitCommand("CONDUIT_TEXT_SCALE", "CCOD", p,
                string.Format("Quét chọn BẤT KỲ chữ/MLeader/Block nào để đổi cỡ {0:0.#}mm (hoặc ENTER toàn bộ nhãn Ống Điện — Lệnh tắt: CCOD)", p.TextHeightMm));
        }

        private void HighlightActiveConduitButton(Button activeBtn)
        {
            Button[] btns = new Button[] { btnDrawConduitRigid, btnDrawConduitFlex };
            Brush activeGlassBg = this.TryFindResource("MepBtnGlassActiveBg") as Brush;
            Brush activeGlassBorder = this.TryFindResource("MepBtnGlassActiveBorder") as Brush;
            for (int i = 0; i < btns.Length; i++)
            {
                if (btns[i] == null) continue;
                if (btns[i] == activeBtn)
                {
                    if (activeGlassBg != null) btns[i].Background = activeGlassBg;
                    if (activeGlassBorder != null) btns[i].BorderBrush = activeGlassBorder;
                    btns[i].Foreground = Brushes.White;
                }
                else
                {
                    btns[i].ClearValue(Button.BackgroundProperty);
                    btns[i].ClearValue(Button.BorderBrushProperty);
                    btns[i].ClearValue(Button.ForegroundProperty);
                }
            }
        }

        private void DispatchConduitCommand(string dispatchKey, string nativeCmd, ConduitParams p, string statusMsg)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                MessageBox.Show("Không tìm thấy bản vẽ AutoCAD nào đang mở!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                ConduitService.PublishActiveParams(p);
                if (txtStatus != null) txtStatus.Text = statusMsg;
                try { System.Windows.Input.Keyboard.ClearFocus(); } catch { }
                try { Application.MainWindow.Focus(); } catch { }
                try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch { }

                // Nếu đang chạy ở chế độ Hot-Reload (Location == ""), chuyển tiếp qua NTTTMC để chạy tức thì không cần tắt CAD
                bool isHotLoaded = string.IsNullOrEmpty(typeof(Commands).Assembly.Location);
                if (isHotLoaded)
                {
                    AppDomain.CurrentDomain.SetData(Commands.PendingConduitActionSlot, dispatchKey);
                    doc.SendStringToExecute("\x03\x03NTTTMC ", true, false, true);
                }
                else
                {
                    doc.SendStringToExecute("\x03\x03" + nativeCmd + " ", true, false, true);
                }
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = "Lỗi gọi lệnh Ống Điện: " + ex.Message;
            }
        }

        private void BtnDrawConduitRigid_Click(object sender, RoutedEventArgs e)
        {
            ConduitParams p = GetConduitParamsFromUi(ConduitKind.Rigid);
            HighlightActiveConduitButton(btnDrawConduitRigid);
            string label = (p.Material == ConduitMaterial.SteelEmt) ? "Ống Thép EMT"
                : (p.Material == ConduitMaterial.SteelImc ? "Ống Thép IMC" : "Ống Cứng uPVC");
            DispatchConduitCommand("CONDUIT_RIGID", "OD", p,
                string.Format("Đang vẽ {0} Ø{1} (EL {2}) — Lệnh tắt: OD", label, p.DiameterMm, p.ElevationText));
        }

        private void BtnDrawConduitFlex_Click(object sender, RoutedEventArgs e)
        {
            ConduitParams p = GetConduitParamsFromUi(ConduitKind.Flex);
            HighlightActiveConduitButton(btnDrawConduitFlex);
            string label = p.IsSteel ? "Ruột Gà Lõi Thép FMC" : "Ống Ruột Gà";
            DispatchConduitCommand("CONDUIT_FLEX", "RG", p,
                string.Format("Đang vẽ {0} Ø{1} (EL {2}) — Lệnh tắt: RG", label, p.DiameterMm, p.ElevationText));
        }

        private void BtnConduitConn_Click(object sender, RoutedEventArgs e)
        {
            ConduitParams p = GetConduitParamsFromUi(ConduitKind.Rigid);
            DispatchConduitCommand("CONDUIT_CONN", "DNR", p,
                string.Format("Chèn Đầu nối ren E258 / Đầu nối ruột gà Ø{0} — Lệnh tắt: DNR", p.DiameterMm));
        }

        private void BtnConduitBox_Click(object sender, RoutedEventArgs e)
        {
            ConduitParams p = GetConduitParamsFromUi(ConduitKind.Rigid);
            DispatchConduitCommand("CONDUIT_BOX", "BV", p,
                string.Format("Chèn Hộp chia ngả V240 / Nắp V240LS Ø{0} — Lệnh tắt: BV", p.DiameterMm));
        }

        private void BtnConduitFlexS_Click(object sender, RoutedEventArgs e)
        {
            ConduitParams p = GetConduitParamsFromUi(ConduitKind.Flex);
            DispatchConduitCommand("CONDUIT_FLEXS", "RGS", p,
                string.Format("Chèn Ống ruột gà cong S Ø{0} — Lệnh tắt: RGS", p.DiameterMm));
        }

        private void BtnConduitJoin_Click(object sender, RoutedEventArgs e)
        {
            ConduitParams p = GetConduitParamsFromUi(ConduitKind.Flex);
            DispatchConduitCommand("CONDUIT_JOIN", "CRG", p,
                string.Format("Chèn Khớp nối Ống cứng ↔ Ruột gà Ø{0} — Lệnh tắt: CRG", p.DiameterMm));
        }

        private void BtnConduitBoq_Click(object sender, RoutedEventArgs e)
        {
            ConduitParams p = GetConduitParamsFromUi(ConduitKind.Rigid);
            DispatchConduitCommand("CONDUIT_BOQ", "BQOD", p,
                "Quét chọn vùng thống kê BOQ Ống Điện & Phụ kiện — Lệnh tắt: BQOD");
        }

        private void ChkConduitAutoErase_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                bool enabled = (chkConduitAutoErase != null && chkConduitAutoErase.IsChecked == true);
                ConduitAutoEraseService.SetEnabled(enabled);
                if (txtStatus != null)
                {
                    txtStatus.Text = enabled
                        ? "Đã BẬT Auto-Erase: Xóa ống điện sẽ tự động xóa sạch toàn bộ phụ kiện đường đó."
                        : "Đã TẮT Auto-Erase: Xóa ống chỉ xóa riêng đối tượng đang chọn.";
                }
            }
            catch { }
        }

        private void BtnConduitFillet_Click(object sender, RoutedEventArgs e)
        {
            ConduitParams p = GetConduitParamsFromUi(ConduitKind.Rigid);
            DispatchConduitCommand("CONDUIT_FI", "FI", p,
                "Đang chạy lệnh FI — Chọn 2 đoạn ống điện rời để nối bo cong liền mạch (Lệnh tắt: FI)");
        }

        private void BtnSearchConduitBlocks_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Commands.OpenQuickBlockSearchDialog("ELEC", "Ống điện");
                if (txtStatus != null) txtStatus.Text = "Đang mở Tìm Kiếm & Chèn Nhanh 107 Block Ống Điện.";
            }
            catch (System.Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = "Lỗi mở tìm kiếm Block Ống Điện: " + ex.Message;
            }
        }

        private void BtnOpenConduitLib_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string dir = ConduitService.GetConduitLibraryPath();
                if (Directory.Exists(dir)) Process.Start("explorer.exe", dir);
                if (txtStatus != null) txtStatus.Text = "Đã mở thư mục 95 Block Ống Điện trong File Explorer.";
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = "Lỗi mở thư mục: " + ex.Message;
            }
        }

        // =========================================================================
        // HỆ THỐNG THIẾT KẾ & SHOP Ổ CẮM (1P / IP55 / ÂM SÀN / 3P-5D / 3P-4D / FCU)
        // =========================================================================
        private void BtnOpenSocketDialog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null)
                {
                    Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                    doc.SendStringToExecute("NTTSOCKET ", true, false, true);
                }
                else
                {
                    SocketDesignDialog dlg = new SocketDesignDialog();
                    Application.ShowModalWindow(dlg);
                }
                if (txtStatus != null) txtStatus.Text = "Đang chạy lệnh Thiết Kế & Shop Ổ Cắm (NTTSOCKET).";
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = "Lỗi mở cửa sổ Ổ cắm: " + ex.Message;
                MessageBox.Show("Lỗi mở cửa sổ Thiết Kế Ổ Cắm:\n" + ex.Message, "NTT TOOLS", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnQuickWireSockets_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return;
                Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                doc.SendStringToExecute("NTTSOCKETWIRE ", true, false, true);
                if (txtStatus != null) txtStatus.Text = "Đang chạy lệnh Nối dây Ổ cắm nhanh (NTTSOCKETWIRE).";
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = "Lỗi nối dây Ổ cắm: " + ex.Message;
            }
        }

        private void BtnExportSocketBoq_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return;
                Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                doc.SendStringToExecute("NTTSOCKETBOQ ", true, false, true);
                if (txtStatus != null) txtStatus.Text = "Đang chạy lệnh Xuất Bảng Thống Kê Ổ Cắm (NTTSOCKETBOQ).";
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = "Lỗi xuất bảng Ổ cắm: " + ex.Message;
            }
        }

        private void BtnSearchSocketBlocks_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Commands.OpenQuickBlockSearchDialog("ELEC", "NTT-OCam");
                if (txtStatus != null) txtStatus.Text = "Đang mở Tìm Kiếm & Chèn Nhanh Block Ổ Cắm / Điện Nhẹ.";
            }
            catch (Exception ex)
            {
                if (txtStatus != null) txtStatus.Text = "Lỗi mở thư viện Block Ổ cắm: " + ex.Message;
            }
        }

        #endregion

    }
}
