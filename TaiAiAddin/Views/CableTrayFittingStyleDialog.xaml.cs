using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using TaiAiAddin.Models;

namespace TaiAiAddin.Views
{
    public class CableTrayFittingStyleDialogResult
    {
        public bool Confirmed { get; set; }
        public TmcElbowStyle ElbowStyle { get; set; }
        public TmcRiserStyle RiserStyle { get; set; }
        public TmcJunctionStyle JunctionStyle { get; set; }
        public bool RememberForRoute { get; set; }
    }

    public partial class CableTrayFittingStyleDialog : Window
    {
        private TmcElbowStyle _elbowStyle;
        private TmcRiserStyle _riserStyle;
        private TmcJunctionStyle _junctionStyle;
        private bool _isInitializing = true;

        public CableTrayFittingStyleDialogResult Result { get; private set; }

        public CableTrayFittingStyleDialog(
            CableTrayType sysType,
            double widthMm,
            double heightMm,
            TmcElbowStyle initElbow = TmcElbowStyle.MiterBoth,
            TmcRiserStyle initRiser = TmcRiserStyle.Miter45,
            TmcJunctionStyle initJunction = TmcJunctionStyle.Bevel45)
        {
            InitializeComponent();
            _elbowStyle = initElbow;
            _riserStyle = initRiser;
            _junctionStyle = initJunction;
            Result = new CableTrayFittingStyleDialogResult { Confirmed = false };

            string sysName = sysType == CableTrayType.Ladder ? "THANG ĐIỆN"
                : (sysType == CableTrayType.Tray ? "KHAY CÁP" : "MÁNG CÁP");
            if (txtSysBadge != null)
            {
                txtSysBadge.Text = string.Format("PHÂN HỆ: {0} • W{1:F0}×H{2:F0} • BLOCK TĨNH 1:1", sysName, widthMm, heightMm);
            }

            TmcRiserStyle mappedRiser = MapElbowToRiser(_elbowStyle);
            if (chkSeparateRiser != null)
            {
                chkSeparateRiser.IsChecked = (_riserStyle != mappedRiser);
            }

            _isInitializing = false;
            RefreshUi();
        }

        private static TmcRiserStyle MapElbowToRiser(TmcElbowStyle el)
        {
            if (el == TmcElbowStyle.Square) return TmcRiserStyle.Square90;
            if (el == TmcElbowStyle.Curved) return TmcRiserStyle.Curved;
            return TmcRiserStyle.Miter45;
        }

        private void RefreshUi()
        {
            if (_isInitializing) return;

            bool separateRiser = chkSeparateRiser != null && chkSeparateRiser.IsChecked == true;
            if (!separateRiser)
            {
                _riserStyle = MapElbowToRiser(_elbowStyle);
            }
            if (gridRiserCards != null)
            {
                gridRiserCards.Opacity = separateRiser ? 1.0 : 0.65;
            }

            ApplyCard(cardElbowMiter, _elbowStyle == TmcElbowStyle.MiterBoth);
            ApplyCard(cardElbowInner, _elbowStyle == TmcElbowStyle.MiterInner);
            ApplyCard(cardElbowSquare, _elbowStyle == TmcElbowStyle.Square);
            ApplyCard(cardElbowCurved, _elbowStyle == TmcElbowStyle.Curved);

            ApplyCard(cardJuncBevel, _junctionStyle == TmcJunctionStyle.Bevel45);
            ApplyCard(cardJuncSquare, _junctionStyle == TmcJunctionStyle.Square90);

            ApplyCard(cardRiserM45, _riserStyle == TmcRiserStyle.Miter45);
            ApplyCard(cardRiserSq90, _riserStyle == TmcRiserStyle.Square90);
            ApplyCard(cardRiserCurved, _riserStyle == TmcRiserStyle.Curved);

            string elLabel = _elbowStyle == TmcElbowStyle.MiterBoth ? "Vát 2 bên 45°"
                : (_elbowStyle == TmcElbowStyle.MiterInner ? "Chỉ vát lòng trong"
                : (_elbowStyle == TmcElbowStyle.Square ? "Vuông 90° không vát" : "Bo tròn cung Arc"));
            string jLabel = _junctionStyle == TmcJunctionStyle.Bevel45 ? "Vát 45°" : "Vuông 90°";
            string rLabel = _riserStyle == TmcRiserStyle.Miter45 ? "Vát 45°"
                : (_riserStyle == TmcRiserStyle.Square90 ? "Vuông 90°" : "Bo tròn");

            if (txtSummaryTitle != null)
                txtSummaryTitle.Text = string.Format("Co: {0} • Tê/Chữ Thập: {1} • Trục đứng: {2}", elLabel, jLabel, rLabel);
            if (txtSummaryXData != null)
                txtSummaryXData.Text = string.Format("XDATA: FSTYLE={0} | RSTYLE={1} | TSTYLE={2}", _elbowStyle, _riserStyle, _junctionStyle);

            DrawPreview();
        }

        private static void ApplyCard(Border card, bool selected)
        {
            if (card == null) return;
            card.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(selected ? "#152834" : "#1E2433"));
            card.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(selected ? "#00E5FF" : "#333D54"));
        }

        private void DrawPreview()
        {
            if (previewCanvas == null) return;
            previewCanvas.Children.Clear();
            double w = previewCanvas.ActualWidth;
            double h = previewCanvas.ActualHeight;
            if (w < 80 || h < 80) return;

            Brush gridBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#172030"));
            for (double gx = 20; gx < w; gx += 26)
                previewCanvas.Children.Add(new Line { X1 = gx, Y1 = 0, X2 = gx, Y2 = h, Stroke = gridBrush, StrokeThickness = 1 });
            for (double gy = 20; gy < h; gy += 26)
                previewCanvas.Children.Add(new Line { X1 = 0, Y1 = gy, X2 = w, Y2 = gy, Stroke = gridBrush, StrokeThickness = 1 });

            Brush orange = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF9100"));
            Brush cyan = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
            Brush green = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E676"));
            Brush orangeFill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#26FF9100"));
            Brush greenFill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2200E676"));

            // --- LEFT HALF: CO NGANG 90° ---
            double cx1 = w * 0.27;
            double cy1 = h * 0.56;
            double s = Math.Min(w * 0.16, h * 0.24);
            double hw = s * 0.42;
            double fit = s * 0.92;

            AddLabel(14, 10, "Mặt bằng Co ngang 90°", cyan);

            if (_elbowStyle == TmcElbowStyle.Curved)
            {
                // Vẽ Co bo tròn bằng Polygon xấp xỉ mượt
                PointCollection pts = new PointCollection();
                double rIn = s * 0.35;
                double rOut = rIn + 2.0 * hw;
                double rMid = rIn + hw;
                double acx = cx1 + rMid * 0.65;
                double acy = cy1 - rMid * 0.65;
                pts.Add(new Point(cx1 + fit, cy1 + hw));
                pts.Add(new Point(cx1 + fit, cy1 - hw));
                for (int i = 0; i <= 14; i++)
                {
                    double a = Math.PI * 0.5 + (Math.PI * 0.5) * (i / 14.0);
                    pts.Add(new Point(acx + rIn * Math.Cos(a), acy + rIn * Math.Sin(a)));
                }
                pts.Add(new Point(cx1 + hw, cy1 - fit));
                pts.Add(new Point(cx1 - hw, cy1 - fit));
                for (int i = 14; i >= 0; i--)
                {
                    double a = Math.PI * 0.5 + (Math.PI * 0.5) * (i / 14.0);
                    pts.Add(new Point(acx + rOut * Math.Cos(a), acy + rOut * Math.Sin(a)));
                }
                previewCanvas.Children.Add(new Polygon { Points = pts, Fill = orangeFill, Stroke = orange, StrokeThickness = 2 });
            }
            else
            {
                double chIn = (_elbowStyle == TmcElbowStyle.Square) ? 0.0 : (hw * 0.45);
                PointCollection pts = new PointCollection
                {
                    new Point(cx1 + fit, cy1 + hw),
                    new Point(cx1 + fit, cy1 - hw),
                    new Point(cx1 + hw + chIn, cy1 - hw),
                    new Point(cx1 + hw, cy1 - hw - chIn),
                    new Point(cx1 + hw, cy1 - fit),
                    new Point(cx1 - hw, cy1 - fit)
                };
                if (_elbowStyle == TmcElbowStyle.MiterBoth)
                {
                    pts.Add(new Point(cx1 - hw, cy1));
                    pts.Add(new Point(cx1, cy1 + hw));
                }
                else
                {
                    pts.Add(new Point(cx1 - hw, cy1 + hw));
                }
                previewCanvas.Children.Add(new Polygon { Points = pts, Fill = orangeFill, Stroke = orange, StrokeThickness = 2 });
            }

            // --- RIGHT HALF: MẶT CẮT TRỤC ĐỨNG (CO LÊN/XUỐNG) ---
            double cx2 = w * 0.72;
            double cy2 = h * 0.56;
            AddLabel(w * 0.54, 10, "Mặt cắt Trục đứng (Lên/Xuống)", green);

            double hTray = s * 0.36;
            PointCollection rPts = new PointCollection();
            if (_riserStyle == TmcRiserStyle.Square90)
            {
                rPts.Add(new Point(cx2 - fit * 0.85, cy2 - hTray));
                rPts.Add(new Point(cx2 + hTray, cy2 - hTray));
                rPts.Add(new Point(cx2 + hTray, cy2 + fit * 0.78));
                rPts.Add(new Point(cx2 - hTray * 0.2, cy2 + fit * 0.78));
                rPts.Add(new Point(cx2 - hTray * 0.2, cy2));
                rPts.Add(new Point(cx2 - fit * 0.85, cy2));
            }
            else if (_riserStyle == TmcRiserStyle.Curved)
            {
                rPts.Add(new Point(cx2 - fit * 0.85, cy2 - hTray));
                rPts.Add(new Point(cx2 - hTray * 0.2, cy2 - hTray));
                for (int i = 0; i <= 10; i++)
                {
                    double a = -Math.PI * 0.5 + (Math.PI * 0.5) * (i / 10.0);
                    rPts.Add(new Point(cx2 - hTray * 0.2 + (hTray * 1.2) * Math.Cos(a), cy2 + hTray * 0.2 + (hTray * 1.2) * Math.Sin(a)));
                }
                rPts.Add(new Point(cx2 + hTray, cy2 + fit * 0.78));
                rPts.Add(new Point(cx2 - hTray * 0.1, cy2 + fit * 0.78));
                rPts.Add(new Point(cx2 - hTray * 0.1, cy2 + hTray * 0.2));
                rPts.Add(new Point(cx2 - hTray * 0.35, cy2));
                rPts.Add(new Point(cx2 - fit * 0.85, cy2));
            }
            else
            {
                // Miter 45°
                rPts.Add(new Point(cx2 - fit * 0.85, cy2 - hTray));
                rPts.Add(new Point(cx2 + hTray * 0.3, cy2 - hTray));
                rPts.Add(new Point(cx2 + hTray, cy2 - hTray * 0.3));
                rPts.Add(new Point(cx2 + hTray, cy2 + fit * 0.78));
                rPts.Add(new Point(cx2 - hTray * 0.1, cy2 + fit * 0.78));
                rPts.Add(new Point(cx2 - hTray * 0.1, cy2 + hTray * 0.25));
                rPts.Add(new Point(cx2 - hTray * 0.35, cy2));
                rPts.Add(new Point(cx2 - fit * 0.85, cy2));
            }
            previewCanvas.Children.Add(new Polygon { Points = rPts, Fill = greenFill, Stroke = green, StrokeThickness = 2 });
        }

        private void AddLabel(double x, double y, string text, Brush fg)
        {
            TextBlock tb = new TextBlock { Text = text, Foreground = fg, FontSize = 11, FontWeight = FontWeights.Bold };
            Canvas.SetLeft(tb, x);
            Canvas.SetTop(tb, y);
            previewCanvas.Children.Add(tb);
        }

        private void PreviewCanvas_SizeChanged(object sender, SizeChangedEventArgs e) { RefreshUi(); }
        private void ChkSeparateRiser_Changed(object sender, RoutedEventArgs e) { RefreshUi(); }

        private void CardElbowMiter_Click(object sender, MouseButtonEventArgs e) { _elbowStyle = TmcElbowStyle.MiterBoth; RefreshUi(); }
        private void CardElbowInner_Click(object sender, MouseButtonEventArgs e) { _elbowStyle = TmcElbowStyle.MiterInner; RefreshUi(); }
        private void CardElbowSquare_Click(object sender, MouseButtonEventArgs e) { _elbowStyle = TmcElbowStyle.Square; RefreshUi(); }
        private void CardElbowCurved_Click(object sender, MouseButtonEventArgs e) { _elbowStyle = TmcElbowStyle.Curved; RefreshUi(); }

        private void CardJuncBevel_Click(object sender, MouseButtonEventArgs e) { _junctionStyle = TmcJunctionStyle.Bevel45; RefreshUi(); }
        private void CardJuncSquare_Click(object sender, MouseButtonEventArgs e) { _junctionStyle = TmcJunctionStyle.Square90; RefreshUi(); }

        private void CardRiserM45_Click(object sender, MouseButtonEventArgs e)
        {
            if (chkSeparateRiser != null) chkSeparateRiser.IsChecked = true;
            _riserStyle = TmcRiserStyle.Miter45;
            RefreshUi();
        }
        private void CardRiserSq90_Click(object sender, MouseButtonEventArgs e)
        {
            if (chkSeparateRiser != null) chkSeparateRiser.IsChecked = true;
            _riserStyle = TmcRiserStyle.Square90;
            RefreshUi();
        }
        private void CardRiserCurved_Click(object sender, MouseButtonEventArgs e)
        {
            if (chkSeparateRiser != null) chkSeparateRiser.IsChecked = true;
            _riserStyle = TmcRiserStyle.Curved;
            RefreshUi();
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            Result = new CableTrayFittingStyleDialogResult
            {
                Confirmed = true,
                ElbowStyle = _elbowStyle,
                RiserStyle = _riserStyle,
                JunctionStyle = _junctionStyle,
                RememberForRoute = chkRememberRoute == null || chkRememberRoute.IsChecked == true
            };
            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            Result = new CableTrayFittingStyleDialogResult { Confirmed = false };
            DialogResult = false;
            Close();
        }
    }
}
