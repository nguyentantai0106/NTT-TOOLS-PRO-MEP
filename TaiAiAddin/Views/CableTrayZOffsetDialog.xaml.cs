using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using TaiAiAddin.Models;

namespace TaiAiAddin.Views
{
    public partial class CableTrayZOffsetDialog : Window
    {
        private readonly CableTrayXDataInfo _seg1;
        private readonly CableTrayXDataInfo _seg2;
        private readonly double _lateralOffsetMm;
        private readonly double _gapDistanceMm;
        private readonly bool _isBranchMode;

        private static TmcRiserStyle _lastRiserStyle = TmcRiserStyle.Miter45;

        private CableTrayZOffsetKind _selectedKind = CableTrayZOffsetKind.Z45;
        private TmcRiserStyle _selectedRiserStyle = _lastRiserStyle;
        private bool _useOldElevation = false;
        private bool _isLod400View = true;
        private bool _autoTrimSegments = true;
        private bool _isInitializing = true;

        public CableTrayZOffsetDialogResult Result { get; private set; }

        public CableTrayZOffsetDialog(
            CableTrayXDataInfo seg1,
            CableTrayXDataInfo seg2,
            double lateralOffsetMm,
            double gapDistanceMm,
            bool isBranchMode = false,
            string existingTargetLabel = null)
        {
            InitializeComponent();
            _seg1 = seg1 ?? new CableTrayXDataInfo { WidthMm = 300, HeightMm = 100, Z1Mm = 3000, Type = CableTrayType.Trunking };
            _seg2 = seg2 ?? new CableTrayXDataInfo { WidthMm = 300, HeightMm = 100, Z1Mm = 2500, Type = CableTrayType.Trunking };
            _lateralOffsetMm = lateralOffsetMm;
            _gapDistanceMm = gapDistanceMm;
            _isBranchMode = isBranchMode;
            _useOldElevation = isBranchMode; // Mặc định chọn sẵn Hút & Dùng Cao Độ Cũ (Enter ăn ngay EL cũ)

            Result = new CableTrayZOffsetDialogResult { Confirmed = false };

            if (_isBranchMode)
            {
                this.Title = "NTT TOOLS — Bảng XDATA Hút Cao Độ & Chuyển Cao Độ Nhánh";
                if (txtHeaderTitle != null) txtHeaderTitle.Text = "⚡ HÚT CAO ĐỘ & CHUYỂN CAO ĐỘ NHÁNH (XDATA)";
                if (txtXDataHeading != null) txtXDataHeading.Text = "Dữ liệu XDATA đọc từ máng hiện hữu & nhánh đang vẽ:";
                if (txtOptionHeading != null) txtOptionHeading.Text = "Chọn sử dụng cao độ cũ (đồng mức) hay chèn phụ kiện chuyển cao độ:";
                if (txtSeg1Title != null) txtSeg1Title.Text = !string.IsNullOrEmpty(existingTargetLabel) ? existingTargetLabel : "Máng hiện hữu (Cũ)";
                if (txtSeg2Title != null) txtSeg2Title.Text = "Nhánh đang vẽ (Mới)";
                if (cardUseOld != null) cardUseOld.Visibility = Visibility.Visible;
                if (gridTrimRow != null) gridTrimRow.Visibility = Visibility.Collapsed;
                if (btnRescan != null) btnRescan.Content = "↗ Đi vượt qua (Không nối)";
            }

            string t1 = GetTypeDisplayName(_seg1.Type);
            string t2 = GetTypeDisplayName(_seg2.Type);
            txtSeg1Meta.Text = string.Format("W{0:F0} × H{1:F0} • {2}", _seg1.WidthMm, _seg1.HeightMm, t1);
            txtSeg2Meta.Text = string.Format("W{0:F0} × H{1:F0} • {2}", _seg2.WidthMm, _seg2.HeightMm, t2);
            txtZ1.Text = Math.Round(_seg1.Z1Mm).ToString(CultureInfo.InvariantCulture);
            txtZ2.Text = Math.Round(_seg2.Z1Mm).ToString(CultureInfo.InvariantCulture);

            _isInitializing = false;
            RefreshUiAndPreview();
        }

        private static string GetTypeDisplayName(CableTrayType t)
        {
            if (t == CableTrayType.Ladder) return "Thang cáp (Ladder)";
            if (t == CableTrayType.Tray) return "Khay cáp (Tray)";
            return "Máng cáp (Trunking)";
        }

        private double ParseElevation(TextBox tb, double fallback)
        {
            double v;
            if (tb != null && double.TryParse(tb.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                return v;
            return fallback;
        }

        private string GetRiserStyleLabelVi(TmcRiserStyle st)
        {
            if (st == TmcRiserStyle.Square90) return "Vuông 90°";
            if (st == TmcRiserStyle.Curved) return "Bo tròn R150";
            return "Vát 45°";
        }

        private string GetNttBlockName(double dz)
        {
            string typeCode = _seg1.Type == CableTrayType.Ladder ? "Ladder" : (_seg1.Type == CableTrayType.Tray ? "Tray" : "Trunking");
            string rSuf = (_selectedRiserStyle == TmcRiserStyle.Square90) ? "_Sq"
                : (_selectedRiserStyle == TmcRiserStyle.Curved ? "_R150" : "");
            string sizeSuffix = string.Format("{0:F0}x{1:F0}{2}", _seg1.WidthMm, _seg1.HeightMm, rSuf);
            return string.Format("NTT_Elbow_{0}_{1}_{2} + NTT_Elbow_{3}_{1}_{2}",
                dz <= 0 ? "Down" : "Up", typeCode, sizeSuffix, dz <= 0 ? "Up" : "Down");
        }

        private void RefreshUiAndPreview()
        {
            if (_isInitializing) return;

            double z1 = ParseElevation(txtZ1, _seg1.Z1Mm);
            double z2 = ParseElevation(txtZ2, _seg2.Z1Mm);
            double dz = z2 - z1;
            double absDz = Math.Abs(dz);
            double collar = 100.0;
            double reqLen = (_selectedKind == CableTrayZOffsetKind.Z45)
                ? (absDz + 2.0 * collar)
                : (1.5 * (_seg1.HeightMm > 10.0 ? _seg1.HeightMm : 100.0) + 2.0 * collar);

            // Trạng thái thẳng hàng
            double maxAllowOffset = Math.Max(50.0, _seg1.WidthMm * 0.5);
            if (_lateralOffsetMm <= maxAllowOffset)
            {
                bdAlignStatus.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F2933"));
                bdAlignStatus.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
                txtAlignStatus.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
                txtAlignStatus.Text = string.Format("✓ Thẳng hàng (Lệch {0:F0} mm)", _lateralOffsetMm);
            }
            else
            {
                bdAlignStatus.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2B1C12"));
                bdAlignStatus.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFD600"));
                txtAlignStatus.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFD600"));
                txtAlignStatus.Text = string.Format("⚠ Lệch trục {0:F0} mm", _lateralOffsetMm);
            }

            string dirStr = Math.Abs(dz) < 1.0 ? "Bằng cao độ" : (dz < 0 ? "Hạ cao độ" : "Nâng cao độ");
            txtDeltaZ.Text = string.Format("ΔZ = {0}{1:F0} mm ({2})", dz > 0 ? "+" : "", dz, dirStr);
            txtJoinLength.Text = _useOldElevation
                ? "Đấu nối phẳng đồng mức • L = 0 mm"
                : string.Format("Khoảng nối L = {0:F0} mm", reqLen);

            // Cập nhật tên Block NTT
            bool isLadder = (_seg1.Type == CableTrayType.Ladder);
            string blk45 = isLadder
                ? (dz <= 0 ? "NTT_Z45_THANGCAP_DOWN" : "NTT_Z45_THANGCAP_UP")
                : (dz <= 0 ? "NTT_Z45_MANGCAP_DOWN" : "NTT_Z45_MANGCAP_UP");
            string blk90 = isLadder ? "NTT_Z90_THANGCAP" : "NTT_Z90_MANGCAP";

            string styleLabel = GetRiserStyleLabelVi(_selectedRiserStyle);
            txtSubZ45.Text = string.Format("{0} • Kiểu Co: {1} • Liền khối có nắp & lỗ bulông", blk45, styleLabel);
            txtSubZ90.Text = string.Format("{0} • 2 Co đứng 90° ({1}) + đoạn đứng", blk90, styleLabel);
            if (txtSubUseOld != null)
            {
                txtSubUseOld.Text = string.Format("Hút EL {0}{1:0}mm từ máng hiện hữu • Đấu nối Tê/Chữ Thập phẳng 0mm (ELMODE=OLD)",
                    z1 >= 0 ? "+" : "", Math.Round(z1));
            }

            // Highlight card đang chọn
            bool is45 = (!_useOldElevation && _selectedKind == CableTrayZOffsetKind.Z45);
            bool is90 = (!_useOldElevation && _selectedKind == CableTrayZOffsetKind.Z90);
            if (_isBranchMode && cardUseOld != null)
            {
                ApplyCardSelected(cardUseOld, badgeUseOld, txtBadgeUseOld, _useOldElevation);
            }
            ApplyCardSelected(cardZ45, badgeZ45, txtBadgeZ45, is45);
            ApplyCardSelected(cardZ90, badgeZ90, txtBadgeZ90, is90);

            // Highlight 3 nút chọn nhanh Kiểu góc Co (Pill buttons)
            if (bdRiserStyleRow != null)
            {
                bdRiserStyleRow.Opacity = _useOldElevation ? 0.45 : 1.0;
                ApplyRiserStylePill(btnStyleMiter45, _selectedRiserStyle == TmcRiserStyle.Miter45, "#00E5FF");
                ApplyRiserStylePill(btnStyleSquare90, _selectedRiserStyle == TmcRiserStyle.Square90, "#FF9100");
                ApplyRiserStylePill(btnStyleCurved, _selectedRiserStyle == TmcRiserStyle.Curved, "#00E676");
            }

            if (_useOldElevation)
            {
                txtSelectedTitle.Text = "Hút & Dùng Cao Độ Cũ (Đồng mức)";
                txtSelectedBlock.Text = string.Format("Đồng bộ EL = {0}{1:0}mm • Đấu nối Tê / Chữ Thập phẳng",
                    z1 >= 0 ? "+" : "", Math.Round(z1));
                btnInsert.Content = string.Format("💧 Hút EL Cũ ({0}{1:0}mm) & Đấu Nối Phẳng [Enter]",
                    z1 >= 0 ? "+" : "", Math.Round(z1));
            }
            else
            {
                txtSelectedTitle.Text = (is45 ? "Phụ kiện Chữ Z Góc 45°" : "Phụ kiện Chữ Z Góc 90°") + " • " + styleLabel;
                txtSelectedBlock.Text = "Block: " + GetNttBlockName(dz);
                if (_isBranchMode)
                {
                    btnInsert.Content = is45
                        ? string.Format("⚡ Đấu Nối & Chèn Z 45° [{0}] ({1}{2:0}mm → {3}{4:0}mm) [Enter]", styleLabel, z1 >= 0 ? "+" : "", Math.Round(z1), z2 >= 0 ? "+" : "", Math.Round(z2))
                        : string.Format("⚡ Đấu Nối & Chèn Z 90° [{0}] ({1}{2:0}mm → {3}{4:0}mm) [Enter]", styleLabel, z1 >= 0 ? "+" : "", Math.Round(z1), z2 >= 0 ? "+" : "", Math.Round(z2));
                }
                else
                {
                    btnInsert.Content = is45
                        ? string.Format("⚡ Chèn Phụ Kiện Z 45° [{0}] Vào CAD [Enter]", styleLabel)
                        : string.Format("⚡ Chèn Phụ Kiện Z 90° [{0}] Vào CAD [Enter]", styleLabel);
                }
            }

            // Cảnh báo biên
            if (!_useOldElevation && absDz < 10.0)
            {
                bdWarning.Visibility = Visibility.Visible;
                txtWarning.Text = "⚠ Cao độ Z1 và Z2 đang bằng nhau (ΔZ < 10mm). Hãy nhập cao độ khác nhau trước khi chèn phụ kiện chữ Z.";
            }
            else if (!_isBranchMode && _lateralOffsetMm > maxAllowOffset)
            {
                bdWarning.Visibility = Visibility.Visible;
                txtWarning.Text = string.Format("⚠ Hai đoạn máng lệch tim {0:F0}mm (> W/2). Phụ kiện Z sẽ căn theo tim đoạn 1.", _lateralOffsetMm);
            }
            else
            {
                bdWarning.Visibility = Visibility.Collapsed;
            }

            // Toggle 2D / LOD 400
            btnView2D.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_isLod400View ? "#0D1117" : "#00E5FF"));
            btnView2D.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_isLod400View ? "#94A3B8" : "#06080D"));
            btnViewLod400.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_isLod400View ? "#00E5FF" : "#0D1117"));
            btnViewLod400.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_isLod400View ? "#06080D" : "#94A3B8"));
            txtPreviewCaption.Text = _isLod400View ? "Mặt cắt đứng • LOD 400" : "Mặt bằng 2D • Block NTT";

            // Toggle Tự cắt nối / Giữ nguyên
            btnTrimMode.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_autoTrimSegments ? "#00E5FF" : "#0D1117"));
            btnTrimMode.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_autoTrimSegments ? "#06080D" : "#CBD5E1"));
            btnKeepMode.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(!_autoTrimSegments ? "#00E5FF" : "#0D1117"));
            btnKeepMode.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(!_autoTrimSegments ? "#06080D" : "#CBD5E1"));

            DrawPreview(z1, z2, dz, reqLen);
        }

        private static void ApplyRiserStylePill(Button btn, bool active, string accentHex)
        {
            if (btn == null) return;
            if (active)
            {
                btn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#102631"));
                btn.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accentHex));
                btn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accentHex));
                btn.FontWeight = FontWeights.Bold;
            }
            else
            {
                btn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0D1117"));
                btn.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#263044"));
                btn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
                btn.FontWeight = FontWeights.SemiBold;
            }
        }

        private static void ApplyCardSelected(Border card, Border badge, TextBlock badgeText, bool selected)
        {
            if (selected)
            {
                card.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#102631"));
                card.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
                card.BorderThickness = new Thickness(1.4);
                badge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F2933"));
                badge.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
                badgeText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
            }
            else
            {
                card.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#161C29"));
                card.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252D3D"));
                card.BorderThickness = new Thickness(1);
                badge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0D1117"));
                badge.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#263044"));
                badgeText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
            }
        }

        private void DrawPreview(double z1, double z2, double dz, double reqLen)
        {
            previewCanvas.Children.Clear();
            double cw = previewCanvas.ActualWidth;
            double ch = previewCanvas.ActualHeight;
            if (cw < 80 || ch < 60) return;

            if (_useOldElevation)
            {
                DrawFlatSameLevelPreview(cw, ch, z1);
                return;
            }

            if (!_isLod400View)
            {
                Draw2DPlanPreview(cw, ch, z1, z2, dz, reqLen);
                return;
            }

            DrawLod400ElevationPreview(cw, ch, z1, z2, dz, reqLen);
        }

        private void DrawFlatSameLevelPreview(double cw, double ch, double z1)
        {
            double midY = ch * 0.48;
            double h = Math.Min(28.0, ch * 0.18);
            double xPad = 16.0;
            double xMid = cw * 0.46;

            if (!_isLod400View)
            {
                double trayH = Math.Min(54.0, ch * 0.34);
                AddLine(xPad, midY, cw - xPad, midY, "#334155", 1.0, new DoubleCollection { 5, 3 });
                AddRect(xPad, midY - trayH / 2.0, xMid - xPad, trayH, "#1E293B", "#FF9100", 1.6);
                AddRect(xMid, midY - trayH / 2.0, cw - xPad - xMid, trayH, "#1A00E5FF", "#00E5FF", 1.8);
                AddLabel(cw / 2.0, midY - trayH / 2.0 - 22, "ĐẤU NỐI PHẲNG ĐỒNG MỨC (TÊ / CHỮ THẬP)", "#00E5FF", 10.5, true);
                AddLabel(cw / 2.0, midY + trayH / 2.0 + 8, string.Format("Đồng bộ EL = {0}{1:0.00}m • Khít 0.00mm", z1 >= 0 ? "+" : "", z1 / 1000.0), "#00E676", 10.5, true);
                return;
            }

            LinearGradientBrush steelH = CreateMetallicBrush(false, false);
            LinearGradientBrush fitMetal = CreateMetallicBrush(false, true);
            LinearGradientBrush lidMetal = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString("#FFFFFF"),
                (Color)ColorConverter.ConvertFromString("#94A3B8"), 90.0);

            AddLine(xPad, midY + h, cw - xPad, midY + h, "#253045", 0.9, new DoubleCollection { 3, 3 });
            AddRectBrush(xPad, midY, xMid - xPad, h, steelH, "#334155", 1.2);
            AddRectBrush(xPad, midY - 3, xMid - xPad, 4, lidMetal, "#475569", 0.8);
            AddRectBrush(xMid, midY, cw - xPad - xMid, h, fitMetal, "#0E7490", 1.3);
            AddRectBrush(xMid, midY - 3, cw - xPad - xMid, 4, lidMetal, "#0E7490", 0.8);
            AddLine(xMid, midY - 4, xMid, midY + h + 2, "#00E5FF", 1.6, null);

            AddLabel(xPad + (xMid - xPad) / 2.0, midY - 22, string.Format("Máng cũ: +{0:F0}", z1), "#CBD5E1", 10.5, false);
            AddLabel(xMid + (cw - xPad - xMid) / 2.0, midY - 22, string.Format("Nhánh mới: +{0:F0}", z1), "#00E5FF", 10.5, true);
            AddLabel(cw / 2.0, ch - 24, string.Format("ĐỒNG MỨC Z1 = {0}{1:0.00}m  |  ΔZ = 0 mm", z1 >= 0 ? "+" : "", z1 / 1000.0), "#00E676", 10.5, true);
        }

        private void Draw2DPlanPreview(double cw, double ch, double z1, double z2, double dz, double reqLen)
        {
            double midY = ch * 0.50;
            double trayH = Math.Min(54.0, ch * 0.34);
            double xPad = 14.0;
            double fitW = Math.Min(140.0, cw * 0.42);
            double xFitL = (cw - fitW) / 2.0;
            double xFitR = xFitL + fitW;

            // Centerline
            AddLine(xPad, midY, cw - xPad, midY, "#334155", 1.0, new DoubleCollection { 5, 3 });

            // Left & Right tray 2D
            AddRect(xPad, midY - trayH / 2.0, xFitL - xPad, trayH, "#1E293B", "#FF9100", 1.5);
            AddRect(xFitR, midY - trayH / 2.0, cw - xPad - xFitR, trayH, "#1E293B", "#FF9100", 1.5);

            // Z Fitting 2D Block
            AddRect(xFitL, midY - trayH / 2.0, fitW, trayH, "#2800E5FF", "#00E5FF", 2.0);
            double collar = fitW * 0.18;
            AddLine(xFitL + collar, midY - trayH / 2.0, xFitL + collar, midY + trayH / 2.0, "#00E5FF", 1.4, null);
            AddLine(xFitR - collar, midY - trayH / 2.0, xFitR - collar, midY + trayH / 2.0, "#00E5FF", 1.4, null);
            AddLine(xFitL + collar, midY - trayH / 2.0, xFitR - collar, midY + trayH / 2.0, "#00E5FF", 1.1, new DoubleCollection { 4, 2 });

            string dir = dz <= 0 ? "XUỐNG" : "LÊN";
            AddLabel(cw / 2.0, midY - trayH / 2.0 - 22,
                string.Format("2D BLOCK: {0} ({1})", _selectedKind == CableTrayZOffsetKind.Z45 ? "Z 45°" : "Z 90°", dir),
                "#00E5FF", 11, true);
            AddLabel(xPad + (xFitL - xPad) / 2.0, midY + trayH / 2.0 + 6, string.Format("Z1: +{0:F0}", z1), "#CBD5E1", 10.5, false);
            AddLabel(xFitR + (cw - xPad - xFitR) / 2.0, midY + trayH / 2.0 + 6, string.Format("Z2: +{0:F0}", z2), "#FF9100", 10.5, false);
            AddLabel(cw / 2.0, ch - 20, string.Format("L = {0:F0} mm • W{1:F0}×H{2:F0}", reqLen, _seg1.WidthMm, _seg1.HeightMm), "#94A3B8", 10.5, false);
        }

        private void DrawLod400ElevationPreview(double cw, double ch, double z1, double z2, double dz, double reqLen)
        {
            LinearGradientBrush steelH = CreateMetallicBrush(false, false);
            LinearGradientBrush steelV = CreateMetallicBrush(true, false);
            LinearGradientBrush fitMetal = CreateMetallicBrush(false, true);
            LinearGradientBrush lidMetal = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString("#FFFFFF"),
                (Color)ColorConverter.ConvertFromString("#94A3B8"), 90.0);

            double h = Math.Min(26.0, ch * 0.16);
            double yTop = Math.Max(26.0, ch * 0.17);
            double yBot = Math.Min(ch - 56.0, ch * 0.62);
            double y1 = dz <= 0 ? yTop : yBot;
            double y2 = dz <= 0 ? yBot : yTop;

            double xPad = 14.0;
            double x0 = cw * 0.27;
            double x3 = cw * 0.73;

            // Guide lines
            AddLine(xPad, y1 + h, cw - xPad, y1 + h, "#253045", 0.9, new DoubleCollection { 3, 3 });
            AddLine(xPad, y2 + h, cw - xPad, y2 + h, "#253045", 0.9, new DoubleCollection { 3, 3 });

            // Straight Tray 1 (Left) + Lid lip
            AddRectBrush(xPad, y1, x0 - xPad, h, steelH, "#334155", 1.2);
            AddRectBrush(xPad, y1 - 3, x0 - xPad, 4, lidMetal, "#475569", 0.8);
            AddLine(x0, y1 - 3, x0, y1 + h, "#0F172A", 1.6, null);

            // Straight Tray 2 (Right) + Lid lip
            AddRectBrush(x3, y2, cw - xPad - x3, h, steelH, "#334155", 1.2);
            AddRectBrush(x3, y2 - 3, cw - xPad - x3, 4, lidMetal, "#475569", 0.8);
            AddLine(x3, y2 - 3, x3, y2 + h, "#0F172A", 1.6, null);

            if (_selectedKind == CableTrayZOffsetKind.Z45)
            {
                // LOD 400 Z 45° (liền khối vát 45° + nắp gờ + lỗ bulông)
                double collar = (x3 - x0) * 0.20;
                double x1 = x0 + collar;
                double x2 = x3 - collar;
                double dxShift = dz <= 0 ? -10.0 : 10.0;

                PointCollection bodyPts = new PointCollection
                {
                    new Point(x0, y1), new Point(x1, y1), new Point(x2, y2), new Point(x3, y2),
                    new Point(x3, y2 + h), new Point(x2 + dxShift, y2 + h), new Point(x1 + dxShift, y1 + h), new Point(x0, y1 + h)
                };
                AddPolygon(bodyPts, fitMetal, "#0E7490", 1.4);

                PointCollection lidPts = new PointCollection
                {
                    new Point(x0, y1 - 3), new Point(x1 + 1, y1 - 3), new Point(x2 + 1, y2 - 3), new Point(x3, y2 - 3),
                    new Point(x3, y2 + 1), new Point(x2, y2 + 1), new Point(x1, y1 + 1), new Point(x0, y1 + 1)
                };
                AddPolygon(lidPts, lidMetal, "#0E7490", 0.9);

                AddLine(x1, y1, x1 + dxShift, y1 + h, "#164E63", 1.1, null);
                AddLine(x2, y2, x2 + dxShift, y2 + h, "#164E63", 1.1, null);

                DrawBoltSlots(x0 + 10, y1, h);
                DrawBoltSlots(x3 - 10, y2, h);
            }
            else
            {
                // LOD 400 Z 90° theo đúng Kiểu góc Co đang chọn (Vát 45° / Vuông 90° / Bo tròn R150)
                double midX = (x0 + x3) / 2.0;
                double xColL = midX - h / 2.0;
                double xColR = midX + h / 2.0;
                double chamfer = (_selectedRiserStyle == TmcRiserStyle.Square90) ? 0.0 : Math.Min(13.0, h * 0.48);

                if (_selectedRiserStyle == TmcRiserStyle.Curved)
                {
                    // Bo tròn cung Arc đồng tâm mượt cho Z 90°
                    double rIn = Math.Min(18.0, Math.Max(8.0, Math.Abs(y2 - y1) * 0.25));
                    double rOut = rIn + h;
                    PathFigure pf = new PathFigure { IsClosed = true, IsFilled = true };
                    if (dz <= 0)
                    {
                        pf.StartPoint = new Point(x0, y1);
                        pf.Segments.Add(new LineSegment(new Point(xColR - rOut, y1), true));
                        pf.Segments.Add(new ArcSegment(new Point(xColR, y1 + rOut), new Size(rOut, rOut), 0, false, SweepDirection.Clockwise, true));
                        pf.Segments.Add(new LineSegment(new Point(xColR, y2 - rIn), true));
                        pf.Segments.Add(new ArcSegment(new Point(xColR + rIn, y2), new Size(rIn, rIn), 0, false, SweepDirection.Counterclockwise, true));
                        pf.Segments.Add(new LineSegment(new Point(x3, y2), true));
                        pf.Segments.Add(new LineSegment(new Point(x3, y2 + h), true));
                        pf.Segments.Add(new LineSegment(new Point(xColL + rOut, y2 + h), true));
                        pf.Segments.Add(new ArcSegment(new Point(xColL, y2 + h - rOut), new Size(rOut, rOut), 0, false, SweepDirection.Clockwise, true));
                        pf.Segments.Add(new LineSegment(new Point(xColL, y1 + h + rIn), true));
                        pf.Segments.Add(new ArcSegment(new Point(xColL - rIn, y1 + h), new Size(rIn, rIn), 0, false, SweepDirection.Counterclockwise, true));
                        pf.Segments.Add(new LineSegment(new Point(x0, y1 + h), true));
                    }
                    else
                    {
                        pf.StartPoint = new Point(x0, y1 + h);
                        pf.Segments.Add(new LineSegment(new Point(xColR - rOut, y1 + h), true));
                        pf.Segments.Add(new ArcSegment(new Point(xColR, y1 + h - rOut), new Size(rOut, rOut), 0, false, SweepDirection.Counterclockwise, true));
                        pf.Segments.Add(new LineSegment(new Point(xColR, y2 + h + rIn), true));
                        pf.Segments.Add(new ArcSegment(new Point(xColR + rIn, y2 + h), new Size(rIn, rIn), 0, false, SweepDirection.Clockwise, true));
                        pf.Segments.Add(new LineSegment(new Point(x3, y2 + h), true));
                        pf.Segments.Add(new LineSegment(new Point(x3, y2), true));
                        pf.Segments.Add(new LineSegment(new Point(xColL + rOut, y2), true));
                        pf.Segments.Add(new ArcSegment(new Point(xColL, y2 + rOut), new Size(rOut, rOut), 0, false, SweepDirection.Counterclockwise, true));
                        pf.Segments.Add(new LineSegment(new Point(xColL, y1 - rIn), true));
                        pf.Segments.Add(new ArcSegment(new Point(xColL - rIn, y1), new Size(rIn, rIn), 0, false, SweepDirection.Clockwise, true));
                        pf.Segments.Add(new LineSegment(new Point(x0, y1), true));
                    }
                    PathGeometry pg = new PathGeometry();
                    pg.Figures.Add(pf);
                    System.Windows.Shapes.Path arcPath = new System.Windows.Shapes.Path
                    {
                        Data = pg,
                        Fill = fitMetal,
                        Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E676")),
                        StrokeThickness = 1.4
                    };
                    previewCanvas.Children.Add(arcPath);
                }
                else if (dz <= 0)
                {
                    double inCh = (_selectedRiserStyle == TmcRiserStyle.Square90) ? 0.0 : 5.0;
                    // Co đứng trên
                    PointCollection topElbow = new PointCollection
                    {
                        new Point(x0, y1), new Point(xColR - chamfer, y1), new Point(xColR, y1 + chamfer),
                        new Point(xColR, y1 + h + chamfer), new Point(xColL, y1 + h + chamfer),
                        new Point(xColL, y1 + h + inCh), new Point(xColL - inCh, y1 + h), new Point(x0, y1 + h)
                    };
                    AddPolygon(topElbow, fitMetal, "#0E7490", 1.3);
                    if (chamfer > 0) AddLine(xColR - chamfer, y1, xColL - inCh, y1 + h, "#164E63", 0.9, null);

                    // Đoạn đứng giữa
                    double riserTop = y1 + h + chamfer;
                    double riserH = Math.Max(8.0, (y2 - chamfer) - riserTop);
                    AddRectBrush(xColL, riserTop, xColR - xColL, riserH, steelV, "#0E7490", 1.2);

                    // Co đứng dưới
                    PointCollection botElbow = new PointCollection
                    {
                        new Point(xColL, y2 - chamfer), new Point(xColR, y2 - chamfer), new Point(xColR, y2 - inCh),
                        new Point(xColR + inCh, y2), new Point(x3, y2), new Point(x3, y2 + h),
                        new Point(xColL + chamfer, y2 + h), new Point(xColL, y2 + h - chamfer)
                    };
                    AddPolygon(botElbow, fitMetal, "#0E7490", 1.3);
                    if (chamfer > 0) AddLine(xColL + chamfer, y2 + h, xColR + inCh, y2, "#164E63", 0.9, null);

                    AddLine(xColL, y1 + h + chamfer, xColR, y1 + h + chamfer, "#0F172A", 1.5, null);
                    AddLine(xColL, y2 - chamfer, xColR, y2 - chamfer, "#0F172A", 1.5, null);
                }
                else
                {
                    double inCh = (_selectedRiserStyle == TmcRiserStyle.Square90) ? 0.0 : 5.0;
                    // Nâng cao độ (Z2 > Z1)
                    PointCollection botElbow = new PointCollection
                    {
                        new Point(x0, y1), new Point(xColL - inCh, y1), new Point(xColL, y1 - inCh),
                        new Point(xColL, y1 - chamfer), new Point(xColR, y1 - chamfer),
                        new Point(xColR, y1 + h - chamfer), new Point(xColR - chamfer, y1 + h), new Point(x0, y1 + h)
                    };
                    AddPolygon(botElbow, fitMetal, "#0E7490", 1.3);

                    double riserTop = y2 + h + chamfer;
                    double riserH = Math.Max(8.0, (y1 - chamfer) - riserTop);
                    AddRectBrush(xColL, riserTop, xColR - xColL, riserH, steelV, "#0E7490", 1.2);

                    PointCollection topElbow = new PointCollection
                    {
                        new Point(xColL, y2 + h + chamfer), new Point(xColL, y2 + chamfer), new Point(xColL + chamfer, y2),
                        new Point(x3, y2), new Point(x3, y2 + h), new Point(xColR + inCh, y2 + h),
                        new Point(xColR, y2 + h + inCh), new Point(xColR, y2 + h + chamfer)
                    };
                    AddPolygon(topElbow, fitMetal, "#0E7490", 1.3);

                    AddLine(xColL, y1 - chamfer, xColR, y1 - chamfer, "#0F172A", 1.5, null);
                    AddLine(xColL, y2 + h + chamfer, xColR, y2 + h + chamfer, "#0F172A", 1.5, null);
                }

                DrawBoltSlots(x0 + 10, y1, h);
                DrawBoltSlots(x3 - 10, y2, h);
            }

            // Dimension labels
            AddLabel(xPad + (x0 - xPad) / 2.0, y1 - 21, string.Format("Z1: +{0:F0}", z1), "#CBD5E1", 10.5, false);
            AddLabel(x3 + (cw - xPad - x3) / 2.0, y2 - 21, string.Format("Z2: +{0:F0}", z2), "#FF9100", 10.5, false);

            double dimY = ch - 24.0;
            AddLine(x0, dimY, x3, dimY, "#00E5FF", 1.2, null);
            AddLine(x0, dimY - 5, x0, dimY + 5, "#00E5FF", 1.2, null);
            AddLine(x3, dimY - 5, x3, dimY + 5, "#00E5FF", 1.2, null);
            AddLabel((x0 + x3) / 2.0, dimY + 3, string.Format("L = {0:F0} mm  |  ΔZ = {1:F0} mm", reqLen, Math.Abs(dz)), "#00E5FF", 10.5, true);
        }

        private static LinearGradientBrush CreateMetallicBrush(bool verticalAxis, bool cyanTint)
        {
            LinearGradientBrush lgb = new LinearGradientBrush();
            lgb.StartPoint = new Point(0, 0);
            lgb.EndPoint = verticalAxis ? new Point(1, 0) : new Point(0, 1);

            if (cyanTint)
            {
                lgb.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#E0F7FA"), 0.0));
                lgb.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#B2EBF2"), 0.25));
                lgb.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#80DEEA"), 0.55));
                lgb.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#4DD0E1"), 0.85));
                lgb.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#00838F"), 1.0));
            }
            else
            {
                lgb.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F1F5F9"), 0.0));
                lgb.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#CBD5E1"), 0.25));
                lgb.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#94A3B8"), 0.58));
                lgb.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#64748B"), 0.85));
                lgb.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#475569"), 1.0));
            }
            return lgb;
        }

        private void DrawBoltSlots(double x, double yTop, double h)
        {
            double[] ys = { yTop + 4, yTop + h / 2.0 - 1.5, yTop + h - 7 };
            for (int i = 0; i < ys.Length; i++)
            {
                Rectangle r = new Rectangle
                {
                    Width = 6,
                    Height = 3,
                    RadiusX = 1.5,
                    RadiusY = 1.5,
                    Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F172A")),
                    Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#64748B")),
                    StrokeThickness = 0.6
                };
                Canvas.SetLeft(r, x - 3);
                Canvas.SetTop(r, ys[i]);
                previewCanvas.Children.Add(r);
            }
        }

        private void AddLine(double x1, double y1, double x2, double y2, string colorHex, double thickness, DoubleCollection dash)
        {
            Line l = new Line
            {
                X1 = x1,
                Y1 = y1,
                X2 = x2,
                Y2 = y2,
                Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colorHex)),
                StrokeThickness = thickness
            };
            if (dash != null) l.StrokeDashArray = dash;
            previewCanvas.Children.Add(l);
        }

        private void AddRect(double x, double y, double w, double h, string fillHex, string strokeHex, double thickness)
        {
            if (w <= 0 || h <= 0) return;
            Rectangle r = new Rectangle
            {
                Width = w,
                Height = h,
                Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fillHex)),
                Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString(strokeHex)),
                StrokeThickness = thickness
            };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            previewCanvas.Children.Add(r);
        }

        private void AddRectBrush(double x, double y, double w, double h, Brush fill, string strokeHex, double thickness)
        {
            if (w <= 0 || h <= 0) return;
            Rectangle r = new Rectangle
            {
                Width = w,
                Height = h,
                Fill = fill,
                Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString(strokeHex)),
                StrokeThickness = thickness
            };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            previewCanvas.Children.Add(r);
        }

        private void AddPolygon(PointCollection pts, Brush fill, string strokeHex, double thickness)
        {
            Polygon p = new Polygon
            {
                Points = pts,
                Fill = fill,
                Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString(strokeHex)),
                StrokeThickness = thickness,
                StrokeLineJoin = PenLineJoin.Round
            };
            previewCanvas.Children.Add(p);
        }

        private void AddLabel(double centerX, double topY, string text, string colorHex, double fontSize, bool bold)
        {
            TextBlock tb = new TextBlock
            {
                Text = text,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colorHex)),
                FontFamily = new FontFamily("JetBrains Mono, Consolas"),
                FontSize = fontSize,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal
            };
            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(tb, centerX - tb.DesiredSize.Width / 2.0);
            Canvas.SetTop(tb, topY);
            previewCanvas.Children.Add(tb);
        }

        private void CardUseOld_Click(object sender, MouseButtonEventArgs e)
        {
            _useOldElevation = true;
            RefreshUiAndPreview();
        }

        private void CardZ45_Click(object sender, MouseButtonEventArgs e)
        {
            _useOldElevation = false;
            _selectedKind = CableTrayZOffsetKind.Z45;
            RefreshUiAndPreview();
        }

        private void CardZ90_Click(object sender, MouseButtonEventArgs e)
        {
            _useOldElevation = false;
            _selectedKind = CableTrayZOffsetKind.Z90;
            RefreshUiAndPreview();
        }

        private void BtnStyleMiter45_Click(object sender, RoutedEventArgs e)
        {
            _useOldElevation = false;
            _selectedRiserStyle = TmcRiserStyle.Miter45;
            _lastRiserStyle = _selectedRiserStyle;
            RefreshUiAndPreview();
        }

        private void BtnStyleSquare90_Click(object sender, RoutedEventArgs e)
        {
            _useOldElevation = false;
            _selectedRiserStyle = TmcRiserStyle.Square90;
            _lastRiserStyle = _selectedRiserStyle;
            RefreshUiAndPreview();
        }

        private void BtnStyleCurved_Click(object sender, RoutedEventArgs e)
        {
            _useOldElevation = false;
            _selectedRiserStyle = TmcRiserStyle.Curved;
            _lastRiserStyle = _selectedRiserStyle;
            RefreshUiAndPreview();
        }

        private void BtnView2D_Click(object sender, RoutedEventArgs e)
        {
            _isLod400View = false;
            RefreshUiAndPreview();
        }

        private void BtnViewLod400_Click(object sender, RoutedEventArgs e)
        {
            _isLod400View = true;
            RefreshUiAndPreview();
        }

        private void BtnTrimMode_Click(object sender, RoutedEventArgs e)
        {
            _autoTrimSegments = true;
            RefreshUiAndPreview();
        }

        private void BtnKeepMode_Click(object sender, RoutedEventArgs e)
        {
            _autoTrimSegments = false;
            RefreshUiAndPreview();
        }

        private void TxtElevation_TextChanged(object sender, TextChangedEventArgs e)
        {
            RefreshUiAndPreview();
        }

        private void PreviewCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            RefreshUiAndPreview();
        }

        private void BtnRescan_Click(object sender, RoutedEventArgs e)
        {
            Result = new CableTrayZOffsetDialogResult
            {
                Confirmed = false,
                RequestRescan = !_isBranchMode
            };
            DialogResult = false;
            Close();
        }

        private void BtnInsert_Click(object sender, RoutedEventArgs e)
        {
            ConfirmInsert();
        }

        private void ConfirmInsert()
        {
            double z1 = ParseElevation(txtZ1, _seg1.Z1Mm);
            double z2 = ParseElevation(txtZ2, _seg2.Z1Mm);
            if (!_useOldElevation && Math.Abs(z2 - z1) < 10.0)
            {
                MessageBox.Show("Cao độ Z1 và Z2 đang bằng nhau (ΔZ < 10mm). Vui lòng nhập chênh lệch cao độ trước khi chèn phụ kiện chữ Z!",
                    "NTT TOOLS — Cảnh báo XDATA", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _lastRiserStyle = _selectedRiserStyle;
            Result = new CableTrayZOffsetDialogResult
            {
                Confirmed = true,
                RequestRescan = false,
                UseOldElevation = _useOldElevation,
                Kind = _selectedKind,
                RiserStyle = _selectedRiserStyle,
                Z1Mm = z1,
                Z2Mm = z2,
                AutoTrimSegments = _autoTrimSegments,
                AddTextAnnotation = (chkAddText != null && chkAddText.IsChecked == true)
            };
            DialogResult = true;
            Close();
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Result = new CableTrayZOffsetDialogResult { Confirmed = false };
                DialogResult = false;
                Close();
            }
            else if (e.Key == Key.Enter)
            {
                ConfirmInsert();
            }
        }
    }
}
