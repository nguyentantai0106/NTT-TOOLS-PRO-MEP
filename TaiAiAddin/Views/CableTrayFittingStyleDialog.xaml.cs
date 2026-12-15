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

            // --- LEFT HALF: CO NGANG 90° (tâm góc tại (0,0), 2 cổ thẳng 100mm, tiếp tuyến 0.00mm) ---
            AddLabel(14, 10, "Mặt bằng Co ngang 90° (Cổ nối 100mm)", cyan);
            double scale1 = Math.Min((w * 0.44) / 620.0, (h - 56.0) / 620.0);
            double ox1 = w * 0.20;
            double oy1 = h * 0.68;
            Func<double, double, Point> map1 = delegate(double xMm, double yMm)
            {
                return new Point(ox1 + xMm * scale1, oy1 - yMm * scale1);
            };

            Brush flangeBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFB74D"));
            DoubleCollection dashArr = new DoubleCollection { 4, 3 };
            double W = 300.0, hw = 150.0, collar = 100.0, fl = 20.0;

            if (_elbowStyle == TmcElbowStyle.Curved)
            {
                double rIn = 150.0, rMid = rIn + hw, rOut = rIn + W, fit = rMid + collar;
                PointCollection bodyPts = new PointCollection();
                bodyPts.Add(map1(fit, -hw));
                bodyPts.Add(map1(fit, hw));
                for (int i = 0; i <= 24; i++)
                {
                    double a = 1.5 * Math.PI - 0.5 * Math.PI * (i / 24.0);
                    bodyPts.Add(map1(rMid + rIn * Math.Cos(a), rMid + rIn * Math.Sin(a)));
                }
                bodyPts.Add(map1(hw, fit));
                bodyPts.Add(map1(-hw, fit));
                for (int i = 0; i <= 24; i++)
                {
                    double a = Math.PI + 0.5 * Math.PI * (i / 24.0);
                    bodyPts.Add(map1(rMid + rOut * Math.Cos(a), rMid + rOut * Math.Sin(a)));
                }
                previewCanvas.Children.Add(new Polygon { Points = bodyPts, Fill = orangeFill, Stroke = orange, StrokeThickness = 2 });

                // Nẹp thành trong & đường tim đứt nét
                PointCollection flIn = new PointCollection { map1(fit, hw - fl) };
                PointCollection flOut = new PointCollection { map1(fit, -hw + fl) };
                PointCollection clPts = new PointCollection { map1(fit, 0.0) };
                for (int i = 0; i <= 24; i++)
                {
                    double a = 1.5 * Math.PI - 0.5 * Math.PI * (i / 24.0);
                    flIn.Add(map1(rMid + (rIn + fl) * Math.Cos(a), rMid + (rIn + fl) * Math.Sin(a)));
                    flOut.Add(map1(rMid + (rOut - fl) * Math.Cos(a), rMid + (rOut - fl) * Math.Sin(a)));
                    clPts.Add(map1(rMid + rMid * Math.Cos(a), rMid + rMid * Math.Sin(a)));
                }
                flIn.Add(map1(hw - fl, fit));
                flOut.Add(map1(-hw + fl, fit));
                clPts.Add(map1(0.0, fit));
                previewCanvas.Children.Add(new Polyline { Points = flIn, Stroke = flangeBrush, StrokeThickness = 1.1 });
                previewCanvas.Children.Add(new Polyline { Points = flOut, Stroke = flangeBrush, StrokeThickness = 1.1 });
                previewCanvas.Children.Add(new Polyline { Points = clPts, Stroke = cyan, StrokeThickness = 1.0, StrokeDashArray = dashArr });
            }
            else
            {
                double chIn = (_elbowStyle == TmcElbowStyle.Square) ? 0.0 : 50.0;
                double fit = hw + chIn + collar;
                PointCollection bodyPts = new PointCollection
                {
                    map1(fit, -hw),
                    map1(fit, hw),
                    map1(hw + chIn, hw),
                    map1(hw, hw + chIn),
                    map1(hw, fit),
                    map1(-hw, fit)
                };
                if (_elbowStyle == TmcElbowStyle.MiterBoth)
                {
                    bodyPts.Add(map1(-hw, 0.0));
                    bodyPts.Add(map1(0.0, -hw));
                }
                else
                {
                    bodyPts.Add(map1(-hw, -hw));
                }
                previewCanvas.Children.Add(new Polygon { Points = bodyPts, Fill = orangeFill, Stroke = orange, StrokeThickness = 2 });

                // Đường tim
                PointCollection clPts = new PointCollection { map1(fit, 0.0), map1(0.0, 0.0), map1(0.0, fit) };
                previewCanvas.Children.Add(new Polyline { Points = clPts, Stroke = cyan, StrokeThickness = 1.0, StrokeDashArray = dashArr });
            }

            // --- RIGHT HALF: MẶT CẮT TRỤC ĐỨNG (CO LÊN/XUỐNG, CỔ 100mm) ---
            AddLabel(w * 0.54, 10, "Mặt cắt Trục đứng (Cổ nối 100mm)", green);
            double scale2 = Math.Min((w * 0.40) / 380.0, (h - 60.0) / 380.0);
            double ox2 = w * 0.68;
            double oy2 = h * 0.56;
            Func<double, double, Point> map2 = delegate(double xMm, double yMm)
            {
                return new Point(ox2 + xMm * scale2, oy2 - yMm * scale2);
            };

            double H = 100.0;
            PointCollection rPts = new PointCollection();
            PointCollection rCl = new PointCollection();
            if (_riserStyle == TmcRiserStyle.Square90)
            {
                rPts.Add(map2(-collar, H));
                rPts.Add(map2(H, H));
                rPts.Add(map2(H, -collar));
                rPts.Add(map2(0.0, -collar));
                rPts.Add(map2(0.0, 0.0));
                rPts.Add(map2(-collar, 0.0));
                rCl.Add(map2(-collar, H * 0.5));
                rCl.Add(map2(H * 0.5, H * 0.5));
                rCl.Add(map2(H * 0.5, -collar));
            }
            else if (_riserStyle == TmcRiserStyle.Curved)
            {
                double rIn = 100.0, rOut = rIn + H, rm = rIn + H * 0.5;
                rPts.Add(map2(-collar, rOut));
                rPts.Add(map2(0.0, rOut));
                for (int i = 0; i <= 20; i++)
                {
                    double a = 0.5 * Math.PI - 0.5 * Math.PI * (i / 20.0);
                    rPts.Add(map2(rOut * Math.Cos(a), rOut * Math.Sin(a)));
                }
                rPts.Add(map2(rOut, -collar));
                rPts.Add(map2(rIn, -collar));
                for (int i = 0; i <= 20; i++)
                {
                    double a = 0.5 * Math.PI * (i / 20.0);
                    rPts.Add(map2(rIn * Math.Cos(a), rIn * Math.Sin(a)));
                }
                rPts.Add(map2(-collar, rIn));

                rCl.Add(map2(-collar, rm));
                for (int i = 0; i <= 20; i++)
                {
                    double a = 0.5 * Math.PI - 0.5 * Math.PI * (i / 20.0);
                    rCl.Add(map2(rm * Math.Cos(a), rm * Math.Sin(a)));
                }
                rCl.Add(map2(rm, -collar));
            }
            else
            {
                double chIn = 35.0, chOut = 55.0;
                rPts.Add(map2(-collar, H + chIn));
                rPts.Add(map2(H + chIn - chOut, H + chIn));
                rPts.Add(map2(H + chIn, H + chIn - chOut));
                rPts.Add(map2(H + chIn, -collar));
                rPts.Add(map2(chIn, -collar));
                rPts.Add(map2(chIn, 0.0));
                rPts.Add(map2(0.0, chIn));
                rPts.Add(map2(-collar, chIn));

                rCl.Add(map2(-collar, H * 0.5 + chIn));
                rCl.Add(map2(H * 0.5 + chIn * 0.5, H * 0.5 + chIn));
                rCl.Add(map2(H * 0.5 + chIn * 0.5, -collar));
            }
            previewCanvas.Children.Add(new Polygon { Points = rPts, Fill = greenFill, Stroke = green, StrokeThickness = 2 });
            previewCanvas.Children.Add(new Polyline { Points = rCl, Stroke = cyan, StrokeThickness = 1.0, StrokeDashArray = dashArr });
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
