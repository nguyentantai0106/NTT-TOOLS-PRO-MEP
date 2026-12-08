using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using TaiAiAddin.Models;

namespace TaiAiAddin.Views
{
    public partial class DuctParametricTeeDialog : Window
    {
        private readonly DuctTeeParams _params;
        private readonly bool _hasExistingTarget;
        private bool _isLoading = true;

        public DuctTeeParams ResultParams { get; private set; }
        public bool RequestedPickExisting { get; private set; }
        public bool ApplyToExisting { get; private set; }

        public DuctParametricTeeDialog(DuctTeeParams initial, bool hasExistingTarget)
        {
            InitializeComponent();
            _params = initial != null ? initial.Clone() : new DuctTeeParams();
            _params.Normalize();
            _hasExistingTarget = hasExistingTarget;

            if (_hasExistingTarget)
            {
                TxtModeBadge.Text = "CHẾ ĐỘ: SỬA BLOCK ĐANG CHỌN";
                TxtModeBadge.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF9100"));
                BtnUpdateExisting.Visibility = Visibility.Visible;
            }

            BindParamsToUi();
            _isLoading = false;
            RedrawPreview();
        }

        private void BindParamsToUi()
        {
            TxtW1.Text = _params.W1.ToString("0", CultureInfo.InvariantCulture);
            TxtH1.Text = _params.H1.ToString("0", CultureInfo.InvariantCulture);
            TxtW2.Text = _params.W2.ToString("0", CultureInfo.InvariantCulture);
            TxtH2.Text = _params.H2.ToString("0", CultureInfo.InvariantCulture);
            TxtW3.Text = _params.W3.ToString("0", CultureInfo.InvariantCulture);
            TxtH3.Text = _params.H3.ToString("0", CultureInfo.InvariantCulture);
            TxtR.Text = _params.InnerRadius.ToString("0", CultureInfo.InvariantCulture);
            TxtMainL.Text = _params.MainLen.ToString("0", CultureInfo.InvariantCulture);
            TxtBrL.Text = (_params.Style == DuctTeeStyle.RoundLateralWye45 ? _params.BranchLen : _params.CollarLen).ToString("0", CultureInfo.InvariantCulture);
            TxtBop.Text = _params.BopMm.ToString("0", CultureInfo.InvariantCulture);
            CboVertAlign.SelectedIndex = (int)_params.VertAlign;
            ChkFlip.IsChecked = _params.FlipSide;

            UpdateStyleButtons();
            UpdateSystemButtons();
        }

        private void UpdateStyleButtons()
        {
            Brush activeBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F2A3A"));
            Brush activeBd = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
            Brush normalBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#12161F"));
            Brush normalBd = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#333D54"));

            Button[] btns = new Button[] { BtnStyle1, BtnStyle2, BtnStyle3 };
            for (int i = 0; i < btns.Length; i++)
            {
                bool on = ((int)_params.Style == i + 1);
                btns[i].Background = on ? activeBg : normalBg;
                btns[i].BorderBrush = on ? activeBd : normalBd;
                btns[i].Foreground = on ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
            }

            bool isRound = _params.Style == DuctTeeStyle.RoundLateralWye45;
            PnlH1.Visibility = isRound ? Visibility.Collapsed : Visibility.Visible;
            PnlH2.Visibility = isRound ? Visibility.Collapsed : Visibility.Visible;
            PnlH3.Visibility = isRound ? Visibility.Collapsed : Visibility.Visible;
            CboVertAlign.IsEnabled = !isRound;
            ChkFlip.Visibility = _params.Style == DuctTeeStyle.PantsWye1 ? Visibility.Collapsed : Visibility.Visible;

            if (_params.Style == DuctTeeStyle.PantsWye1)
            {
                LblW1.Text = "Cửa vào W1:";
                LblW2.Text = "Nhánh phải W2:";
                LblW3.Text = "Nhánh trái W3:";
                LblR.Text = "Bo trong R:";
                LblMainL.Text = "Dài tổng (Auto):";
                LblBrL.Text = "Cổ bích L:";
                TxtMainL.IsEnabled = false;
                TxtR.IsEnabled = true;
            }
            else if (_params.Style == DuctTeeStyle.RadiusBranchTee2)
            {
                LblW1.Text = "Cửa vào W1:";
                LblW2.Text = "Đầu thẳng W2:";
                LblW3.Text = "Nhánh rẽ 90° W3:";
                LblR.Text = "Bo trong R:";
                LblMainL.Text = "Dài thân L:";
                LblBrL.Text = "Cổ bích:";
                TxtMainL.IsEnabled = true;
                TxtR.IsEnabled = true;
            }
            else
            {
                LblW1.Text = "Đường kính chính ØD1:";
                LblW2.Text = "Đầu ra thẳng ØD2:";
                LblW3.Text = "Nhánh nghiêng 45° ØD3:";
                LblR.Text = "Góc rẽ (°):";
                LblMainL.Text = "Dài thân L:";
                LblBrL.Text = "Dài nhánh L1:";
                TxtMainL.IsEnabled = true;
                TxtR.IsEnabled = false;
            }
        }

        private void UpdateSystemButtons()
        {
            string code = SmacnaStandards.GetSystemCode(_params.SystemType);
            Button[] btns = new Button[] { BtnSysSA, BtnSysRA, BtnSysFA, BtnSysEA, BtnSysSEA };
            Brush normalBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#12161F"));
            Brush normalBd = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#333D54"));
            Brush activeBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#222B3E"));

            for (int i = 0; i < btns.Length; i++)
            {
                bool on = string.Equals(btns[i].Tag as string, code, StringComparison.OrdinalIgnoreCase);
                btns[i].Background = on ? activeBg : normalBg;
                btns[i].BorderBrush = on ? btns[i].Foreground : normalBd;
            }
        }

        private bool ReadUiIntoParams()
        {
            _params.W1 = ParseDouble(TxtW1.Text, _params.W1);
            _params.H1 = ParseDouble(TxtH1.Text, _params.H1);
            _params.W2 = ParseDouble(TxtW2.Text, _params.W2);
            _params.H2 = ParseDouble(TxtH2.Text, _params.H2);
            _params.W3 = ParseDouble(TxtW3.Text, _params.W3);
            _params.H3 = ParseDouble(TxtH3.Text, _params.H3);
            _params.InnerRadius = ParseDouble(TxtR.Text, _params.InnerRadius);
            _params.MainLen = ParseDouble(TxtMainL.Text, _params.MainLen);
            double brVal = ParseDouble(TxtBrL.Text, 60.0);
            if (_params.Style == DuctTeeStyle.RoundLateralWye45) _params.BranchLen = brVal;
            else _params.CollarLen = brVal;
            _params.BopMm = ParseDouble(TxtBop.Text, _params.BopMm);
            if (CboVertAlign.SelectedIndex >= 0) _params.VertAlign = (DuctVerticalAlign)CboVertAlign.SelectedIndex;
            _params.FlipSide = ChkFlip.IsChecked == true;
            return true;
        }

        private static double ParseDouble(string text, double fallback)
        {
            double v;
            if (double.TryParse((text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v) && v > 0.0)
                return v;
            return fallback;
        }

        private Color GetActiveSystemColor()
        {
            string code = SmacnaStandards.GetSystemCode(_params.SystemType);
            string hex = "#00E5FF";
            if (code == "RA") hex = "#FF9100";
            else if (code == "FA") hex = "#00E676";
            else if (code == "EA") hex = "#FF5252";
            else if (code == "SEA") hex = "#E879F9";
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        private void RedrawPreview()
        {
            if (PreviewCanvas == null || PreviewCanvas.ActualWidth < 40 || PreviewCanvas.ActualHeight < 40) return;
            PreviewCanvas.Children.Clear();

            DuctTeeParams p = _params.Clone();
            p.Normalize();

            double cw = PreviewCanvas.ActualWidth;
            double ch = PreviewCanvas.ActualHeight;
            Brush stroke = new SolidColorBrush(GetActiveSystemColor());
            Brush flangeBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
            Brush dimBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CBD5E1"));

            List<Point[]> segs = new List<Point[]>();
            List<Point[]> flgSegs = new List<Point[]>();
            List<Tuple<Point, string>> labels = new List<Tuple<Point, string>>();

            if (p.Style == DuctTeeStyle.PantsWye1)
            {
                TxtPreviewSummary.Text = string.Format("W1={0:0}×{1:0} | W2={2:0}×{3:0} | W3={4:0}×{5:0}", p.W1, p.H1, p.W2, p.H2, p.W3, p.H3);
                double hw1 = p.W1 * 0.5, r = p.InnerRadius, col = p.CollarLen;
                double ySplit = -hw1 + p.W1 * (p.W2 / Math.Max(1.0, p.W2 + p.W3));
                double yOutR = -(hw1 + r + col), yOutL = +(hw1 + r + col);

                segs.Add(new Point[] { new Point(0, -hw1), new Point(col, -hw1) });
                segs.Add(new Point[] { new Point(0, hw1), new Point(col, hw1) });
                AddArcSegs(segs, col, -hw1 - r, r, Math.PI * 0.5, 0.0, 10);
                AddArcSegs(segs, col, hw1 + r, r, -Math.PI * 0.5, 0.0, 10);
                AddCubicSegs(segs, new Point(col, ySplit), new Point(col + (r + p.W2) * 0.62, ySplit),
                    new Point(col + r + p.W2, -hw1 - r + (ySplit + hw1 + r) * 0.45), new Point(col + r + p.W2, -hw1 - r), 10);
                AddCubicSegs(segs, new Point(col, ySplit), new Point(col + (r + p.W3) * 0.62, ySplit),
                    new Point(col + r + p.W3, hw1 + r - (hw1 + r - ySplit) * 0.45), new Point(col + r + p.W3, hw1 + r), 10);
                segs.Add(new Point[] { new Point(col + r, -hw1 - r), new Point(col + r, yOutR) });
                segs.Add(new Point[] { new Point(col + r + p.W2, -hw1 - r), new Point(col + r + p.W2, yOutR) });
                segs.Add(new Point[] { new Point(col + r, hw1 + r), new Point(col + r, yOutL) });
                segs.Add(new Point[] { new Point(col + r + p.W3, hw1 + r), new Point(col + r + p.W3, yOutL) });

                flgSegs.Add(new Point[] { new Point(0, -hw1 - 24), new Point(0, hw1 + 24) });
                flgSegs.Add(new Point[] { new Point(col + r - 24, yOutR), new Point(col + r + p.W2 + 24, yOutR) });
                flgSegs.Add(new Point[] { new Point(col + r - 24, yOutL), new Point(col + r + p.W3 + 24, yOutL) });

                labels.Add(Tuple.Create(new Point(-30, 0), string.Format("W1:{0:0}×{1:0}", p.W1, p.H1)));
                labels.Add(Tuple.Create(new Point(col + r + p.W2 * 0.5, yOutR - 35), string.Format("W2:{0:0}×{1:0}", p.W2, p.H2)));
                labels.Add(Tuple.Create(new Point(col + r + p.W3 * 0.5, yOutL + 35), string.Format("W3:{0:0}×{1:0}", p.W3, p.H3)));
            }
            else if (p.Style == DuctTeeStyle.RadiusBranchTee2)
            {
                TxtPreviewSummary.Text = string.Format("W1={0:0}×{1:0} → W2={2:0}×{3:0} | W3={4:0}×{5:0}", p.W1, p.H1, p.W2, p.H2, p.W3, p.H3);
                double hw1 = p.W1 * 0.5, rIn = p.InnerRadius, rOut = rIn + p.W3, col = p.CollarLen, sgn = p.FlipSide ? -1.0 : 1.0;
                double yBack = -sgn * hw1, yBr1 = sgn * hw1, yBr2 = yBack + sgn * p.W2;
                double cx = col, cy = yBr1 + sgn * rIn, yOut3 = cy + sgn * col;
                double dy = Math.Abs(cy - yBr2);
                double ratio = Math.Max(0.0, Math.Min(0.97, dy / Math.Max(1.0, rOut)));
                double dxHit = Math.Sqrt(Math.Max(1.0, rOut * rOut - (ratio * rOut) * (ratio * rOut)));
                double xHit = cx + dxHit;
                double mainL = Math.Max(p.MainLen, Math.Max(cx + rOut + col, xHit + 180.0));
                double aHit = -sgn * Math.Asin(ratio);

                segs.Add(new Point[] { new Point(0, yBack), new Point(mainL, yBack) });
                segs.Add(new Point[] { new Point(0, yBr1), new Point(cx, yBr1) });
                AddArcSegs(segs, cx, cy, rIn, sgn > 0 ? -Math.PI * 0.5 : Math.PI * 0.5, 0.0, 16);
                segs.Add(new Point[] { new Point(cx + rIn, cy), new Point(cx + rIn, yOut3) });
                segs.Add(new Point[] { new Point(cx + rOut, yOut3), new Point(cx + rOut, cy) });
                AddArcSegs(segs, cx, cy, rOut, 0.0, aHit, 16);
                segs.Add(new Point[] { new Point(cx + rOut * Math.Cos(aHit), yBr2), new Point(mainL, yBr2) });

                flgSegs.Add(new Point[] { new Point(0, -hw1 - 24), new Point(0, hw1 + 24) });
                flgSegs.Add(new Point[] { new Point(mainL, Math.Min(yBack, yBr2) - 24), new Point(mainL, Math.Max(yBack, yBr2) + 24) });
                flgSegs.Add(new Point[] { new Point(cx + rIn - 24, yOut3), new Point(cx + rOut + 24, yOut3) });

                labels.Add(Tuple.Create(new Point(-30, 0), string.Format("W1:{0:0}×{1:0}", p.W1, p.H1)));
                labels.Add(Tuple.Create(new Point(mainL + 35, 0.5 * (yBack + yBr2)), string.Format("W2:{0:0}×{1:0}", p.W2, p.H2)));
                labels.Add(Tuple.Create(new Point(cx + rIn + p.W3 * 0.5, yOut3 + sgn * 35), string.Format("W3:{0:0}×{1:0}", p.W3, p.H3)));
            }
            else
            {
                TxtPreviewSummary.Text = string.Format("ØD1={0:0} → ØD2={1:0} | Nhánh 45° ØD3={2:0}", p.W1, p.W2, p.W3);
                double r1 = p.W1 * 0.5, r2 = p.W2 * 0.5, r3 = p.W3 * 0.5, col = p.CollarLen, sgn = p.FlipSide ? -1.0 : 1.0;
                double mainL = p.MainLen, brL = p.BranchLen;
                double x0 = col + r1 * 0.65 + r3 * 0.65;
                double c45 = 0.70710678, s45 = sgn * 0.70710678, nx = -s45, ny = c45;
                double bx = x0 + c45 * brL, by = s45 * brL;

                segs.Add(new Point[] { new Point(0, r1), new Point(mainL, r2) });
                segs.Add(new Point[] { new Point(0, -r1), new Point(mainL, -r2) });
                segs.Add(new Point[] { new Point(x0 + nx * r3, ny * r3), new Point(bx + nx * r3, by + ny * r3) });
                segs.Add(new Point[] { new Point(x0 - nx * r3, -ny * r3), new Point(bx - nx * r3, by - ny * r3) });
                flgSegs.Add(new Point[] { new Point(0, -r1), new Point(0, r1) });
                flgSegs.Add(new Point[] { new Point(mainL, -r2), new Point(mainL, r2) });
                flgSegs.Add(new Point[] { new Point(bx - nx * r3, by - ny * r3), new Point(bx + nx * r3, by + ny * r3) });

                labels.Add(Tuple.Create(new Point(-30, 0), string.Format("Ø{0:0}", p.W1)));
                labels.Add(Tuple.Create(new Point(mainL + 35, 0), string.Format("Ø{0:0}", p.W2)));
                labels.Add(Tuple.Create(new Point(bx + c45 * 35, by + s45 * 35), string.Format("Ø{0:0} (45°)", p.W3)));
            }

            // Tính khung bao để auto-fit vào Canvas
            double minX = 1e9, maxX = -1e9, minY = 1e9, maxY = -1e9;
            Action<Point> acc = pt =>
            {
                if (pt.X < minX) minX = pt.X;
                if (pt.X > maxX) maxX = pt.X;
                if (pt.Y < minY) minY = pt.Y;
                if (pt.Y > maxY) maxY = pt.Y;
            };
            for (int i = 0; i < segs.Count; i++) { acc(segs[i][0]); acc(segs[i][1]); }
            for (int i = 0; i < flgSegs.Count; i++) { acc(flgSegs[i][0]); acc(flgSegs[i][1]); }

            double spanX = Math.Max(100.0, maxX - minX);
            double spanY = Math.Max(100.0, maxY - minY);
            double pad = 54.0;
            double scale = Math.Min((cw - pad * 2.0) / spanX, (ch - pad * 2.0) / spanY);
            double cxW = 0.5 * (minX + maxX);
            double cyW = 0.5 * (minY + maxY);

            Func<Point, Point> toScreen = pt => new Point(
                cw * 0.5 + (pt.X - cxW) * scale,
                ch * 0.5 - (pt.Y - cyW) * scale);

            for (int i = 0; i < segs.Count; i++)
            {
                Point a = toScreen(segs[i][0]), b = toScreen(segs[i][1]);
                PreviewCanvas.Children.Add(new Line { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = stroke, StrokeThickness = 2.0 });
            }
            for (int i = 0; i < flgSegs.Count; i++)
            {
                Point a = toScreen(flgSegs[i][0]), b = toScreen(flgSegs[i][1]);
                PreviewCanvas.Children.Add(new Line { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = flangeBrush, StrokeThickness = 3.0 });
            }
            for (int i = 0; i < labels.Count; i++)
            {
                Point sp = toScreen(labels[i].Item1);
                TextBlock tb = new TextBlock
                {
                    Text = labels[i].Item2,
                    Foreground = dimBrush,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    FontFamily = new FontFamily("Consolas")
                };
                Canvas.SetLeft(tb, Math.Max(6, Math.Min(cw - 88, sp.X - 30)));
                Canvas.SetTop(tb, Math.Max(6, Math.Min(ch - 20, sp.Y - 8)));
                PreviewCanvas.Children.Add(tb);
            }
        }

        private static void AddArcSegs(List<Point[]> segs, double cx, double cy, double r, double a0, double a1, int n)
        {
            Point prev = new Point(cx + r * Math.Cos(a0), cy + r * Math.Sin(a0));
            for (int i = 1; i <= n; i++)
            {
                double a = a0 + (a1 - a0) * i / n;
                Point cur = new Point(cx + r * Math.Cos(a), cy + r * Math.Sin(a));
                segs.Add(new Point[] { prev, cur });
                prev = cur;
            }
        }

        private static void AddCubicSegs(List<Point[]> segs, Point p0, Point p1, Point p2, Point p3, int n)
        {
            Point prev = p0;
            for (int i = 1; i <= n; i++)
            {
                double t = (double)i / n, mt = 1.0 - t;
                Point cur = new Point(
                    mt * mt * mt * p0.X + 3 * mt * mt * t * p1.X + 3 * mt * t * t * p2.X + t * t * t * p3.X,
                    mt * mt * mt * p0.Y + 3 * mt * mt * t * p1.Y + 3 * mt * t * t * p2.Y + t * t * t * p3.Y);
                segs.Add(new Point[] { prev, cur });
                prev = cur;
            }
        }

        private void BtnStyle1_Click(object sender, RoutedEventArgs e)
        {
            _params.Style = DuctTeeStyle.PantsWye1;
            _isLoading = true;
            BindParamsToUi();
            _isLoading = false;
            RedrawPreview();
        }

        private void BtnStyle2_Click(object sender, RoutedEventArgs e)
        {
            _params.Style = DuctTeeStyle.RadiusBranchTee2;
            _isLoading = true;
            BindParamsToUi();
            _isLoading = false;
            RedrawPreview();
        }

        private void BtnStyle3_Click(object sender, RoutedEventArgs e)
        {
            _params.Style = DuctTeeStyle.RoundLateralWye45;
            if (_params.W1 > 600) _params.W1 = 400;
            if (_params.W2 > _params.W1) _params.W2 = _params.W1;
            if (_params.W3 > _params.W1) _params.W3 = Math.Max(150, _params.W1 - 100);
            _params.Normalize();
            _isLoading = true;
            BindParamsToUi();
            _isLoading = false;
            RedrawPreview();
        }

        private void BtnSys_Click(object sender, RoutedEventArgs e)
        {
            Button b = sender as Button;
            string tag = b != null ? (b.Tag as string) : "SA";
            if (tag == "RA") _params.SystemType = DuctSystemType.RA;
            else if (tag == "FA") _params.SystemType = DuctSystemType.FA;
            else if (tag == "EA") _params.SystemType = DuctSystemType.EA;
            else if (tag == "SEA") _params.SystemType = DuctSystemType.SEA;
            else _params.SystemType = DuctSystemType.SA;
            UpdateSystemButtons();
            RedrawPreview();
        }

        private void OnParamChanged(object sender, TextChangedEventArgs e)
        {
            if (_isLoading) return;
            ReadUiIntoParams();
            RedrawPreview();
        }

        private void OnComboChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;
            ReadUiIntoParams();
            RedrawPreview();
        }

        private void OnCheckChanged(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            ReadUiIntoParams();
            RedrawPreview();
        }

        private void PreviewCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!_isLoading) RedrawPreview();
        }

        private void BtnPickExisting_Click(object sender, RoutedEventArgs e)
        {
            RequestedPickExisting = true;
            DialogResult = true;
            Close();
        }

        private void BtnUpdateExisting_Click(object sender, RoutedEventArgs e)
        {
            ReadUiIntoParams();
            _params.Normalize();
            ResultParams = _params.Clone();
            ApplyToExisting = true;
            DialogResult = true;
            Close();
        }

        private void BtnInsertNew_Click(object sender, RoutedEventArgs e)
        {
            ReadUiIntoParams();
            _params.Normalize();
            ResultParams = _params.Clone();
            ApplyToExisting = false;
            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
