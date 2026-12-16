using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using TaiAiAddin.Models;
using TaiAiAddin.Services;

namespace TaiAiAddin.Views
{
    public partial class TaiAiPaletteControl
    {
        public const string Active3DSettingsSlot = "NTT_MEP3D_SETTINGS_V1";
        public const string ActiveBatchElevSlot = "NTT_MEP3D_BATCH_ELEV_V1";

        private void BtnMepUtilities_Click(object sender, RoutedEventArgs e)
        {
            ShowPanel(pnlMepUtilities, btnMepUtilities, "Tiện ích MEP: Cửa sổ Xem & Kiểm tra 3D (TMC, Ống điện, ĐHKK, PCCC, CTN) & Gán cao độ EL.");
        }

        private void UpdateStatus(string msg)
        {
            try
            {
                if (txtStatus != null && !string.IsNullOrEmpty(msg))
                    txtStatus.Text = msg;
            }
            catch { }
        }

        private Mep3DSceneSettings Build3DSettingsFromPalette()
        {
            Mep3DSceneSettings s = new Mep3DSceneSettings();
            double v;
            if (txt3DElevTmc != null && Mep3DExtractorService.TryParseElevationMm(txt3DElevTmc.Text, out v)) s.DefaultTmcElevMm = v;
            if (txt3DElevConduit != null && Mep3DExtractorService.TryParseElevationMm(txt3DElevConduit.Text, out v)) s.DefaultConduitElevMm = v;
            if (txt3DElevDuct != null && Mep3DExtractorService.TryParseElevationMm(txt3DElevDuct.Text, out v)) s.DefaultDuctElevMm = v;
            if (txt3DElevHvacPipe != null && Mep3DExtractorService.TryParseElevationMm(txt3DElevHvacPipe.Text, out v)) s.DefaultHvacPipeElevMm = v;
            if (txt3DElevFire != null && Mep3DExtractorService.TryParseElevationMm(txt3DElevFire.Text, out v)) s.DefaultFireElevMm = v;
            if (txt3DElevSupply != null && Mep3DExtractorService.TryParseElevationMm(txt3DElevSupply.Text, out v)) s.DefaultPlumbSupplyElevMm = v;
            if (txt3DElevDrain != null && Mep3DExtractorService.TryParseElevationMm(txt3DElevDrain.Text, out v)) s.DefaultPlumbDrainElevMm = v;
            if (txt3DCeilingHeight != null && Mep3DExtractorService.TryParseElevationMm(txt3DCeilingHeight.Text, out v)) s.CeilingHeightMm = v;
            if (txt3DClashTol != null && double.TryParse((txt3DClashTol.Text ?? "").Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out v) && v >= 0.0)
                s.ClashToleranceMm = v;
            if (chk3DIncludeArch != null)
                s.IncludeArchitecture2D = (chk3DIncludeArch.IsChecked == true);

            Publish3DSettings(s);
            return s;
        }

        public static void Publish3DSettings(Mep3DSceneSettings s)
        {
            if (s == null) return;
            try
            {
                string packed = string.Format(CultureInfo.InvariantCulture,
                    "M3DS|{0:0.##}|{1:0.##}|{2:0.##}|{3:0.##}|{4:0.##}|{5:0.##}|{6:0.##}|{7:0.##}|{8:0.##}|{9}",
                    s.DefaultTmcElevMm, s.DefaultConduitElevMm, s.DefaultDuctElevMm, s.DefaultHvacPipeElevMm,
                    s.DefaultFireElevMm, s.DefaultPlumbSupplyElevMm, s.DefaultPlumbDrainElevMm,
                    s.CeilingHeightMm, s.ClashToleranceMm, s.IncludeArchitecture2D ? "1" : "0");
                AppDomain.CurrentDomain.SetData(Active3DSettingsSlot, packed);
            }
            catch { }
        }

        public static Mep3DSceneSettings ReadPublished3DSettings()
        {
            Mep3DSceneSettings s = new Mep3DSceneSettings();
            try
            {
                string raw = AppDomain.CurrentDomain.GetData(Active3DSettingsSlot) as string;
                if (string.IsNullOrEmpty(raw) || !raw.StartsWith("M3DS|")) return s;
                string[] p = raw.Split('|');
                if (p.Length < 11) return s;
                double v;
                if (double.TryParse(p[1], NumberStyles.Any, CultureInfo.InvariantCulture, out v)) s.DefaultTmcElevMm = v;
                if (double.TryParse(p[2], NumberStyles.Any, CultureInfo.InvariantCulture, out v)) s.DefaultConduitElevMm = v;
                if (double.TryParse(p[3], NumberStyles.Any, CultureInfo.InvariantCulture, out v)) s.DefaultDuctElevMm = v;
                if (double.TryParse(p[4], NumberStyles.Any, CultureInfo.InvariantCulture, out v)) s.DefaultHvacPipeElevMm = v;
                if (double.TryParse(p[5], NumberStyles.Any, CultureInfo.InvariantCulture, out v)) s.DefaultFireElevMm = v;
                if (double.TryParse(p[6], NumberStyles.Any, CultureInfo.InvariantCulture, out v)) s.DefaultPlumbSupplyElevMm = v;
                if (double.TryParse(p[7], NumberStyles.Any, CultureInfo.InvariantCulture, out v)) s.DefaultPlumbDrainElevMm = v;
                if (double.TryParse(p[8], NumberStyles.Any, CultureInfo.InvariantCulture, out v)) s.CeilingHeightMm = v;
                if (double.TryParse(p[9], NumberStyles.Any, CultureInfo.InvariantCulture, out v)) s.ClashToleranceMm = v;
                s.IncludeArchitecture2D = (p[10] == "1");
            }
            catch { }
            return s;
        }

        private void BtnOpenMep3DAll_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Mep3DSceneSettings settings = Build3DSettingsFromPalette();
                Mep3DStudioServer.LaunchStudioWindow(settings, null);
                UpdateStatus("🧊 Đã mở BIM 3D Studio chuẩn Revit (GPU WebGL2 PBR + Đồng bộ 2 chiều AutoCAD).");
            }
            catch (Exception ex)
            {
                UpdateStatus("Lỗi mở BIM 3D Studio: " + ex.Message);
            }
        }

        private void BtnOpenMep3DSelection_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Build3DSettingsFromPalette();
                DispatchUtilitiesCommand("MEP3D_SEL", "NTT3DSEL", "Hãy quét chọn vùng MEP trên bản vẽ AutoCAD để dựng 3D...");
            }
            catch (Exception ex)
            {
                UpdateStatus("Lỗi quét vùng chọn 3D: " + ex.Message);
            }
        }

        private void BtnOpenMep3DWebGL_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Mep3DSceneSettings settings = Build3DSettingsFromPalette();
                Mep3DViewerWindow.ShowOrRefresh(settings, null);
                UpdateStatus("🪟 Đã mở Cửa sổ WPF 3D Native (Chế độ Offline trực tiếp trong AutoCAD).");
            }
            catch (Exception ex)
            {
                UpdateStatus("Lỗi mở WPF 3D Offline: " + ex.Message);
            }
        }

        private void BtnToggleCad3DLayer_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                bool isVis;
                string msg;
                if (Mep3DExtractorService.ToggleCad3DLayer(out isVis, out msg))
                    UpdateStatus((isVis ? "🧊 " : "📐 ") + msg);
                else
                    UpdateStatus("⚠️ " + msg);
            }
            catch (Exception ex)
            {
                UpdateStatus("Lỗi bật/tắt lớp 3D CAD: " + ex.Message);
            }
        }

        private void BtnBatchAssignElev_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                double elMm;
                if (txtBatchElevAssign == null || !Mep3DExtractorService.TryParseElevationMm(txtBatchElevAssign.Text, out elMm))
                {
                    UpdateStatus("Cao độ không hợp lệ (VD: +3.20m hoặc +3200mm).");
                    return;
                }
                AppDomain.CurrentDomain.SetData(ActiveBatchElevSlot, elMm.ToString("0.##", CultureInfo.InvariantCulture));
                DispatchUtilitiesCommand("MEP3D_EL", "NTTEL", string.Format("Chọn các đối tượng MEP trên CAD để gán cao độ {0}...", Mep3DExtractorService.FormatElevationText(elMm)));
            }
            catch (Exception ex)
            {
                UpdateStatus("Lỗi gán cao độ: " + ex.Message);
            }
        }

        private void DispatchUtilitiesCommand(string hotActionKey, string fallbackCadCmd, string statusMsg)
        {
            Document doc = Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                UpdateStatus("Không có bản vẽ AutoCAD nào đang mở.");
                return;
            }

            try
            {
                Keyboard.ClearFocus();
                Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
            }
            catch { }

            try
            {
                // Dùng cầu nối NTTTMC để chạy ngay lập tức sau NTTRELOAD không cần khởi động lại AutoCAD
                AppDomain.CurrentDomain.SetData(Commands.PendingConduitActionSlot, hotActionKey);
                doc.SendStringToExecute("\x03\x03NTTTMC ", true, false, false);
                UpdateStatus(statusMsg);
            }
            catch
            {
                doc.SendStringToExecute("\x03\x03" + fallbackCadCmd + " ", true, false, false);
                UpdateStatus(statusMsg);
            }
        }

        // =========================================================================
        // AUTO DIM THÔNG MINH MEP (CÂY TIỆN ÍCH)
        // =========================================================================

        private bool _isLoadingAutoDimStyles = false;

        private void ExpUtilitiesAutoDim_Expanded(object sender, RoutedEventArgs e)
        {
            if (cbAutoDimStyle != null && cbAutoDimStyle.Items.Count == 0)
                RefreshAutoDimStylesList(null);
        }

        private void BtnRefreshDimStyles_Click(object sender, RoutedEventArgs e)
        {
            RefreshAutoDimStylesList(null);
        }

        private void RefreshAutoDimStylesList(string selectStyleName)
        {
            if (cbAutoDimStyle == null) return;
            _isLoadingAutoDimStyles = true;
            try
            {
                Document doc = Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
                string prevSel = selectStyleName ?? (cbAutoDimStyle.SelectedItem as string);
                cbAutoDimStyle.Items.Clear();
                cbAutoDimStyle.Items.Add("(DimStyle hiện hành)");
                if (doc != null)
                {
                    var styles = AutoDimService.GetAvailableDimStyles(doc);
                    for (int i = 0; i < styles.Count; i++) cbAutoDimStyle.Items.Add(styles[i]);
                }
                if (!string.IsNullOrEmpty(prevSel) && cbAutoDimStyle.Items.Contains(prevSel))
                    cbAutoDimStyle.SelectedItem = prevSel;
                else
                    cbAutoDimStyle.SelectedIndex = 0;
            }
            catch { }
            finally { _isLoadingAutoDimStyles = false; }
            PushAutoDimOptionsFromUi();
        }

        private int GetSelectedAutoDimScale()
        {
            if (cbAutoDimScale != null)
            {
                var item = cbAutoDimScale.SelectedItem as System.Windows.Controls.ComboBoxItem;
                if (item != null && item.Tag != null)
                {
                    int sc;
                    if (int.TryParse(item.Tag.ToString(), out sc) && sc > 0) return sc;
                }
            }
            return 100;
        }

        private void PushAutoDimOptionsFromUi()
        {
            if (_isLoadingAutoDimStyles) return;
            try
            {
                string styleSel = (cbAutoDimStyle != null && cbAutoDimStyle.SelectedIndex > 0)
                    ? (cbAutoDimStyle.SelectedItem as string ?? "")
                    : "";
                AutoDimOptions opts = new AutoDimOptions
                {
                    DimStyleName = styleSel,
                    ScaleRatio = GetSelectedAutoDimScale(),
                    MeasureMode = (rbAutoDimEdge != null && rbAutoDimEdge.IsChecked == true)
                        ? AutoDimMeasureMode.Edge
                        : AutoDimMeasureMode.Centerline,
                    AddOverallDim = (chkAutoDimOverall == null || chkAutoDimOverall.IsChecked == true),
                    AntiOverlap = (chkAutoDimAntiOverlap == null || chkAutoDimAntiOverlap.IsChecked == true),
                    LayerName = AutoDimService.DefaultDimLayer
                };
                AutoDimService.SaveCurrentOptions(opts);
            }
            catch { }
        }

        private void OnAutoDimOptionChanged(object sender, RoutedEventArgs e)
        {
            PushAutoDimOptionsFromUi();
        }

        private void BtnCreateNttDimStyle_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Document doc = Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    UpdateStatus("Không có bản vẽ AutoCAD nào đang mở.");
                    return;
                }
                int sc = GetSelectedAutoDimScale();
                string created = AutoDimService.EnsureNttDimStyle(doc, sc);
                if (!string.IsNullOrEmpty(created))
                {
                    RefreshAutoDimStylesList(created);
                    UpdateStatus(string.Format("Đã tạo & chọn DimStyle chuẩn {0} (tỷ lệ 1/{1}).", created, sc));
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("Lỗi tạo DimStyle NTT: " + ex.Message);
            }
        }

        private void BtnAutoDimFence_Click(object sender, RoutedEventArgs e)
        {
            PushAutoDimOptionsFromUi();
            DispatchUtilitiesCommand("ADIM", "ADIM", "ADIM — Kéo đường cắt ngang qua các tuyến MEP / Trục lưới để tạo chuỗi DIM...");
        }

        private void BtnAutoDimEquip_Click(object sender, RoutedEventArgs e)
        {
            PushAutoDimOptionsFromUi();
            DispatchUtilitiesCommand("ADIMTB", "ADIMTB", "ADIMTB — Quét chọn cụm Block thiết bị (Đèn/Đầu phun/Miệng gió) để DIM chuỗi...");
        }

        private void BtnAutoDimMep_Click(object sender, RoutedEventArgs e)
        {
            PushAutoDimOptionsFromUi();
            DispatchUtilitiesCommand("ADIMMEP", "ADIMMEP", "ADIMMEP — Quét chọn các tuyến MEP song song để DIM định vị...");
        }

        private void BtnAutoDimAlign_Click(object sender, RoutedEventArgs e)
        {
            PushAutoDimOptionsFromUi();
            DispatchUtilitiesCommand("ADIMALIGN", "ADIMALIGN", "ADIMALIGN — Quét chọn các đường DIM cần gióng thẳng hàng & chống đè chữ...");
        }

        // =========================================================================
        // ĐÁNH TAG THÔNG MINH MEP — CHUẨN TCVN (CỬA SỔ MODELESS 1 NÚT ATAG)
        // =========================================================================

        private void BtnSmartTagOpen_Click(object sender, RoutedEventArgs e)
        {
            DispatchUtilitiesCommand("ATAG", "ATAG", "Mở cửa sổ Đánh Tag Thông Minh MEP [ATAG] (Modeless — thao tác trực tiếp trên CAD)...");
        }
    }
}
