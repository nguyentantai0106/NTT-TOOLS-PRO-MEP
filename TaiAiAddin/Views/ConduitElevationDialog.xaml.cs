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
    public class ConduitElevationDialogResult
    {
        public bool Confirmed { get; set; }
        public bool CrossOverOnly { get; set; }
        public bool UseOldElevation { get; set; }
        public CableTrayZOffsetKind Kind { get; set; }
        public double Z1Mm { get; set; }
        public double Z2Mm { get; set; }
        public double LeadDistMm { get; set; }
        public bool AddAnnotations { get; set; }
    }

    public partial class ConduitElevationDialog : Window
    {
        private readonly double _initZ1Mm;
        private readonly double _initZ2Mm;
        private readonly double _initLeadMm;
        private readonly int _diamMm;
        private readonly bool _isFlex;
        private readonly bool _targetIsTray;
        private readonly string _targetLabel;

        private bool _useOldElevation = false;
        private CableTrayZOffsetKind _selectedKind = CableTrayZOffsetKind.Z45;
        private bool _isElevView = true;
        private bool _isInitializing = true;

        public ConduitElevationDialogResult Result { get; private set; }

        public ConduitElevationDialog(
            string targetLabel,
            string targetMeta,
            string targetTag,
            double z1Mm,
            double z2Mm,
            int diamMm,
            string matTag,
            string conduitMeta,
            bool isFlex,
            bool targetIsTray,
            double leadDistMm = 300.0,
            bool defaultAddAnnotations = true)
        {
            InitializeComponent();
            _initZ1Mm = z1Mm;
            _initZ2Mm = z2Mm;
            _initLeadMm = Math.Max(150.0, leadDistMm);
            _diamMm = diamMm > 10 ? diamMm : 20;
            _isFlex = isFlex;
            _targetIsTray = targetIsTray;
            _targetLabel = !string.IsNullOrEmpty(targetLabel) ? targetLabel : "Máng / Ống hiện hữu";

            Result = new ConduitElevationDialogResult { Confirmed = false, CrossOverOnly = true };

            if (txtTargetTitle != null) txtTargetTitle.Text = _targetLabel;
            if (txtTargetMeta != null) txtTargetMeta.Text = !string.IsNullOrEmpty(targetMeta) ? targetMeta : "";
            if (txtTargetTag != null) txtTargetTag.Text = !string.IsNullOrEmpty(targetTag) ? targetTag : "XDATA Z1";
            if (txtConduitMatTag != null) txtConduitMatTag.Text = !string.IsNullOrEmpty(matTag) ? matTag : ("Ø" + _diamMm);
            if (txtConduitMeta != null) txtConduitMeta.Text = !string.IsNullOrEmpty(conduitMeta) ? conduitMeta : ("Ống điện Ø" + _diamMm);
            if (txtTargetBadge != null)
            {
                txtTargetBadge.Text = _targetIsTray
                    ? (_isFlex ? "✓ Đầu nối ruột gà ↔ Thành máng" : "✓ Đầu nối ren E258 ↔ Thành máng")
                    : "✓ Hộp nối / Tê chia ngả ống điện";
            }
            if (chkAddText != null) chkAddText.IsChecked = defaultAddAnnotations;

            txtZ1.Text = Math.Round(_initZ1Mm).ToString(CultureInfo.InvariantCulture);
            txtZ2.Text = Math.Round(_initZ2Mm).ToString(CultureInfo.InvariantCulture);
            txtLeadMm.Text = Math.Round(_initLeadMm).ToString(CultureInfo.InvariantCulture);

            _isInitializing = false;
            RefreshUiAndPreview();
        }

        private double ParseDouble(TextBox tb, double fallback)
        {
            double v;
            if (tb != null && double.TryParse((tb.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                return v;
            return fallback;
        }

        private void RefreshUiAndPreview()
        {
            if (_isInitializing) return;

            double z1 = ParseDouble(txtZ1, _initZ1Mm);
            double z2 = ParseDouble(txtZ2, _initZ2Mm);
            double lead = Math.Max(150.0, Math.Min(1200.0, ParseDouble(txtLeadMm, _initLeadMm)));
            double dz = z2 - z1;
            double absDz = Math.Abs(dz);

            string dirStr = absDz < 1.0 ? "Đồng mức" : (dz > 0 ? "Lên cao" : "Hạ xuống");
            txtDeltaZ.Text = string.Format("ΔZ = {0}{1:F0} mm ({2})", dz > 0 ? "+" : "", dz, dirStr);
            txtLeadBadge.Text = _useOldElevation ? "Đoạn ra = 0 mm (Đồng mức)" : string.Format("Đoạn ra = {0:F0} mm", lead);

            txtTitleZ45.Text = string.Format("Hút Z1 → Ra {0:F0}mm → Đá Z 45° về Z2", lead);
            txtSubZ45.Text = string.Format("{0} → {1:F0}mm ở Z1 → NTT_DaZ_D{2} (45°) về Z2",
                _isFlex ? "Đầu ruột gà" : "Đầu răng E258", lead, _diamMm);

            txtTitleZ90.Text = string.Format("Hút Z1 → Ra {0:F0}mm → Co Đứng 90° về Z2", lead);
            txtSubZ90.Text = string.Format("{0} → {1:F0}mm ở Z1 → Co đứng 90° (Lên/Xuống)",
                _isFlex ? "Đầu ruột gà" : "Đầu răng E258", lead);

            txtSubUseOld.Text = string.Format("Hút EL {0}{1:0.00}m từ {2} • Nối thẳng đồng mức",
                z1 >= 0 ? "+" : "", z1 / 1000.0, _targetLabel);

            bool is45 = !_useOldElevation && _selectedKind == CableTrayZOffsetKind.Z45;
            bool is90 = !_useOldElevation && _selectedKind == CableTrayZOffsetKind.Z90;

            ApplyCardStyle(cardUseOld, badgeUseOld, txtBadgeUseOld, _useOldElevation);
            ApplyCardStyle(cardZ45, badgeZ45, txtBadgeZ45, is45);
            ApplyCardStyle(cardZ90, badgeZ90, txtBadgeZ90, is90);

            if (_useOldElevation)
            {
                txtSelectedTitle.Text = "Hút & Dùng Cao Độ Cũ (Đồng mức Z1)";
                txtSelectedMeta.Text = string.Format("Đồng bộ EL = {0}{1:0.00}m • Đấu nối trực tiếp không Đá Z",
                    z1 >= 0 ? "+" : "", z1 / 1000.0);
                btnConfirm.Content = string.Format("💧 Hút EL Cũ ({0}{1:0.00}m) & Đấu Nối [Enter]",
                    z1 >= 0 ? "+" : "", z1 / 1000.0);
            }
            else if (is45)
            {
                txtSelectedTitle.Text = string.Format("Hút Z1 → Ra {0:F0}mm → Đá Z 45° về Z2", lead);
                txtSelectedMeta.Text = string.Format("Block: NTT_DaZ_D{0} • Nghiêng 45° (L_ngang = {1:F0}mm)",
                    _diamMm, Math.Max(Math.Max(120.0, 5.0 * _diamMm), Math.Min(600.0, absDz)));
                btnConfirm.Content = string.Format("⚡ Hút {0:0.00}m → Ra {1:F0}mm → Đá Z 45° về {2:0.00}m [Enter]",
                    z1 / 1000.0, lead, z2 / 1000.0);
            }
            else
            {
                txtSelectedTitle.Text = string.Format("Hút Z1 → Ra {0:F0}mm → Co Đứng 90° về Z2", lead);
                txtSelectedMeta.Text = string.Format("Ký hiệu Co Đứng 90° ({0} {1:0.00}m → {2:0.00}m)",
                    dz >= 0 ? "LÊN" : "XUỐNG", z1 / 1000.0, z2 / 1000.0);
                btnConfirm.Content = string.Format("⚡ Hút {0:0.00}m → Ra {1:F0}mm → Co 90° về {2:0.00}m [Enter]",
                    z1 / 1000.0, lead, z2 / 1000.0);
            }

            btnView2D.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_isElevView ? "#0D1117" : "#00E5FF"));
            btnView2D.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_isElevView ? "#94A3B8" : "#06080D"));
            btnViewElev.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_isElevView ? "#00E5FF" : "#0D1117"));
            btnViewElev.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_isElevView ? "#06080D" : "#94A3B8"));
            txtPreviewCaption.Text = _isElevView ? "Mặt cắt đứng • Mô phỏng Ống Điện" : "Mặt bằng 2D • Mô phỏng Đầu răng + Đá Z";

            DrawConduitPreview(z1, z2, lead, dz);
        }

        private static void ApplyCardStyle(Border card, Border badge, TextBlock badgeText, bool selected)
        {
            if (selected)
            {
                card.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#152834"));
                card.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
                badge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
                badgeText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#06080D"));
            }
            else
            {
                card.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0D1117"));
                card.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#263044"));
                badge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A3246"));
                badgeText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
            }
        }

        private void DrawConduitPreview(double z1, double z2, double lead, double dz)
        {
            if (previewCanvas == null) return;
            previewCanvas.Children.Clear();

            double w = previewCanvas.ActualWidth;
            double h = previewCanvas.ActualHeight;
            if (w < 80 || h < 80) return;

            Brush gridBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#172030"));
            for (double gx = 20; gx < w; gx += 28)
            {
                previewCanvas.Children.Add(new Line { X1 = gx, Y1 = 0, X2 = gx, Y2 = h, Stroke = gridBrush, StrokeThickness = 1 });
            }
            for (double gy = 20; gy < h; gy += 28)
            {
                previewCanvas.Children.Add(new Line { X1 = 0, Y1 = gy, X2 = w, Y2 = gy, Stroke = gridBrush, StrokeThickness = 1 });
            }

            Brush trayStroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF9100"));
            Brush trayFill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#33FF9100"));
            Brush connFill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E676"));
            Brush pipeStroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFD600"));
            Brush dazStroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
            Brush dimBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
            Brush whiteBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F8FAFC"));

            double pipeThick = _isFlex ? 8.0 : 10.0;

            if (_isElevView)
            {
                // MẶT CẮT ĐỨNG: Khay/Ống Z1 bên trái -> Đầu răng -> Đoạn ra 300mm -> Đá Z / Co 90° -> Ống Z2
                double xLeft = 24;
                double xMouth = 104;
                double yZ1 = (_useOldElevation || Math.Abs(dz) < 10.0) ? h * 0.50 : (dz > 0 ? h * 0.68 : h * 0.30);
                double yZ2 = (_useOldElevation || Math.Abs(dz) < 10.0) ? yZ1 : (dz > 0 ? h * 0.30 : h * 0.68);

                if (_targetIsTray)
                {
                    Rectangle trayRect = new Rectangle { Width = xMouth - xLeft, Height = 36, Fill = trayFill, Stroke = trayStroke, StrokeThickness = 2 };
                    Canvas.SetLeft(trayRect, xLeft);
                    Canvas.SetTop(trayRect, yZ1 - 18);
                    previewCanvas.Children.Add(trayRect);
                    AddCanvasText(xLeft + 8, yZ1 - 36, string.Format("Khay/Máng EL {0:+0.00;-0.00;+0.00}m", z1 / 1000.0), trayStroke, 10.5, true);
                }
                else
                {
                    Ellipse pipeEnd = new Ellipse { Width = 18, Height = 18, Fill = trayFill, Stroke = trayStroke, StrokeThickness = 2 };
                    Canvas.SetLeft(pipeEnd, xMouth - 18);
                    Canvas.SetTop(pipeEnd, yZ1 - 9);
                    previewCanvas.Children.Add(pipeEnd);
                    AddCanvasText(xLeft + 4, yZ1 - 28, string.Format("Ống chính {0:+0.00;-0.00;+0.00}m", z1 / 1000.0), trayStroke, 10.5, true);
                }

                // Đầu nối ren E258 / Ruột gà
                Rectangle conn = new Rectangle { Width = 16, Height = pipeThick + 6, Fill = connFill, Stroke = whiteBrush, StrokeThickness = 1 };
                Canvas.SetLeft(conn, xMouth);
                Canvas.SetTop(conn, yZ1 - (pipeThick + 6) / 2.0);
                previewCanvas.Children.Add(conn);

                double xStartPipe = xMouth + 16;
                if (_useOldElevation)
                {
                    double xEnd = w - 26;
                    DrawPipeSeg(xStartPipe, yZ1, xEnd, yZ1, pipeThick, pipeStroke);
                    AddCanvasText((xStartPipe + xEnd) * 0.5 - 50, yZ1 - 24, string.Format("Đồng mức EL {0:+0.00;-0.00;+0.00}m", z1 / 1000.0), connFill, 11, true);
                }
                else
                {
                    double xLeadEnd = xStartPipe + Math.Max(65.0, Math.Min(115.0, (w - xStartPipe) * 0.28));
                    double xTransEnd = (_selectedKind == CableTrayZOffsetKind.Z90) ? xLeadEnd : (xLeadEnd + Math.Abs(yZ2 - yZ1) * 0.95);
                    double xRight = w - 24;

                    // Đoạn ra (lead) ở Z1
                    DrawPipeSeg(xStartPipe, yZ1, xLeadEnd, yZ1, pipeThick, pipeStroke);
                    // Đường gióng kích thước đoạn ra
                    double dimY = yZ1 + (dz > 0 ? 24 : -28);
                    previewCanvas.Children.Add(new Line { X1 = xMouth, Y1 = dimY, X2 = xLeadEnd, Y2 = dimY, Stroke = dimBrush, StrokeThickness = 1 });
                    AddCanvasText((xMouth + xLeadEnd) * 0.5 - 24, dimY + (dz > 0 ? 4 : -15), string.Format("{0:F0}mm", lead), connFill, 10.5, true);

                    // Đá Z 45° hoặc Co đứng 90°
                    DrawPipeSeg(xLeadEnd, yZ1, xTransEnd, yZ2, pipeThick, dazStroke);
                    AddCanvasText((xLeadEnd + xTransEnd) * 0.5 - 24, (yZ1 + yZ2) * 0.5 - 8,
                        _selectedKind == CableTrayZOffsetKind.Z90 ? "Co 90°" : "Đá Z 45°", dazStroke, 11, true);

                    // Đoạn cài đặt ở Z2
                    DrawPipeSeg(xTransEnd, yZ2, xRight, yZ2, pipeThick, pipeStroke);
                    AddCanvasText(xTransEnd + 10, yZ2 - 24, string.Format("EL cài đặt {0:+0.00;-0.00;+0.00}m", z2 / 1000.0), connFill, 10.5, true);
                }
            }
            else
            {
                // MẶT BẰNG 2D
                double xLeft = 24;
                double xMouth = 104;
                double yMid = h * 0.52;

                Rectangle trayPlan = new Rectangle { Width = xMouth - xLeft, Height = 86, Fill = trayFill, Stroke = trayStroke, StrokeThickness = 2 };
                Canvas.SetLeft(trayPlan, xLeft);
                Canvas.SetTop(trayPlan, yMid - 43);
                previewCanvas.Children.Add(trayPlan);

                Rectangle conn = new Rectangle { Width = 14, Height = pipeThick + 6, Fill = connFill, Stroke = whiteBrush, StrokeThickness = 1 };
                Canvas.SetLeft(conn, xMouth);
                Canvas.SetTop(conn, yMid - (pipeThick + 6) / 2.0);
                previewCanvas.Children.Add(conn);

                double xStartPipe = xMouth + 14;
                double xRight = w - 24;
                if (_useOldElevation)
                {
                    DrawPipeSeg(xStartPipe, yMid, xRight, yMid, pipeThick, pipeStroke);
                    AddCanvasText((xStartPipe + xRight) * 0.5 - 40, yMid - 26, "Chạy thẳng đồng mức Z1", connFill, 11, true);
                }
                else
                {
                    double xLeadEnd = xStartPipe + 88;
                    double xTransEnd = (_selectedKind == CableTrayZOffsetKind.Z90) ? (xLeadEnd + 24) : (xLeadEnd + 115);
                    DrawPipeSeg(xStartPipe, yMid, xLeadEnd, yMid, pipeThick, pipeStroke);
                    DrawPipeSeg(xLeadEnd, yMid, xTransEnd, yMid, pipeThick + 2, dazStroke);
                    if (_selectedKind == CableTrayZOffsetKind.Z45)
                    {
                        previewCanvas.Children.Add(new Line { X1 = xLeadEnd + 22, Y1 = yMid - 12, X2 = xLeadEnd + 34, Y2 = yMid + 12, Stroke = dazStroke, StrokeThickness = 2 });
                        previewCanvas.Children.Add(new Line { X1 = xTransEnd - 34, Y1 = yMid - 12, X2 = xTransEnd - 22, Y2 = yMid + 12, Stroke = dazStroke, StrokeThickness = 2 });
                    }
                    else
                    {
                        previewCanvas.Children.Add(new Ellipse { Width = 18, Height = 18, Fill = dazStroke, Stroke = whiteBrush, StrokeThickness = 1.5, Margin = new Thickness(xLeadEnd + 3, yMid - 9, 0, 0) });
                    }
                    DrawPipeSeg(xTransEnd, yMid, xRight, yMid, pipeThick, pipeStroke);

                    AddCanvasText(xStartPipe + 12, yMid + 14, string.Format("{0:F0}mm (Z1)", lead), pipeStroke, 10.5, true);
                    AddCanvasText(xLeadEnd + 16, yMid - 28, _selectedKind == CableTrayZOffsetKind.Z90 ? "Co Đứng 90°" : "Đá Z 45°", dazStroke, 11, true);
                    AddCanvasText(xTransEnd + 14, yMid + 14, string.Format("Ống ở Z2 ({0:+0.00;-0.00;+0.00}m)", z2 / 1000.0), connFill, 10.5, true);
                }
            }
        }

        private void DrawPipeSeg(double x1, double y1, double x2, double y2, double thick, Brush stroke)
        {
            previewCanvas.Children.Add(new Line
            {
                X1 = x1,
                Y1 = y1,
                X2 = x2,
                Y2 = y2,
                Stroke = stroke,
                StrokeThickness = thick,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            });
            previewCanvas.Children.Add(new Line
            {
                X1 = x1,
                Y1 = y1,
                X2 = x2,
                Y2 = y2,
                Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0D1117")),
                StrokeThickness = Math.Max(1.0, thick - 4.0)
            });
        }

        private void AddCanvasText(double x, double y, string text, Brush fg, double size, bool bold)
        {
            TextBlock tb = new TextBlock
            {
                Text = text,
                Foreground = fg,
                FontSize = size,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                FontFamily = new FontFamily("JetBrains Mono, Consolas, Segoe UI")
            };
            Canvas.SetLeft(tb, x);
            Canvas.SetTop(tb, y);
            previewCanvas.Children.Add(tb);
        }

        private void Input_TextChanged(object sender, TextChangedEventArgs e)
        {
            RefreshUiAndPreview();
        }

        private void PreviewCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            RefreshUiAndPreview();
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

        private void BtnView2D_Click(object sender, RoutedEventArgs e)
        {
            _isElevView = false;
            RefreshUiAndPreview();
        }

        private void BtnViewElev_Click(object sender, RoutedEventArgs e)
        {
            _isElevView = true;
            RefreshUiAndPreview();
        }

        private void BtnCrossOver_Click(object sender, RoutedEventArgs e)
        {
            Result = new ConduitElevationDialogResult
            {
                Confirmed = false,
                CrossOverOnly = true
            };
            DialogResult = false;
            Close();
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            double z1 = ParseDouble(txtZ1, _initZ1Mm);
            double z2 = ParseDouble(txtZ2, _initZ2Mm);
            double lead = Math.Max(150.0, Math.Min(1200.0, ParseDouble(txtLeadMm, _initLeadMm)));
            Result = new ConduitElevationDialogResult
            {
                Confirmed = true,
                CrossOverOnly = false,
                UseOldElevation = _useOldElevation,
                Kind = _selectedKind,
                Z1Mm = z1,
                Z2Mm = z2,
                LeadDistMm = lead,
                AddAnnotations = chkAddText != null && chkAddText.IsChecked == true
            };
            DialogResult = true;
            Close();
        }
    }
}
