using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using TaiAiAddin.Models;

namespace TaiAiAddin.Views
{
    public enum FcuSupplyConnType
    {
        SmoothReducer = 0,
        SupplyBox = 1,
        Straight = 2
    }

    public enum FcuReturnPlenumMode
    {
        Compact250 = 0,
        WithSpigots = 1,
        None = 2
    }

    public partial class FcuDuctConnectionDialog : Window
    {
        // Ghi nhớ lựa chọn gần nhất xuyên suốt phiên làm việc AutoCAD
        private static FcuSupplyConnType _lastSupplyType = FcuSupplyConnType.SmoothReducer;
        private static DuctJustification _lastAlign = DuctJustification.Center;
        private static FcuReturnPlenumMode _lastReturnMode = FcuReturnPlenumMode.Compact250;
        private static bool _lastCanvasOn = true;
        private static double _lastCanvasLen = 100.0;
        private static double _lastReducerLen = 500.0;
        private static double _lastBoxLen = 300.0;

        private bool _isInit;

        public FcuSupplyConnType SupplyType { get; private set; }
        public DuctJustification Alignment { get; private set; }
        public FcuReturnPlenumMode ReturnMode { get; private set; }
        public bool IncludeCanvas { get; private set; }
        public double CanvasLengthMm { get; private set; }
        public double CollarWidthMm { get; private set; }
        public double CollarHeightMm { get; private set; }
        public double OutWidthMm { get; private set; }
        public double OutHeightMm { get; private set; }
        public double TransitionLengthMm { get; private set; }
        public double FcuElevationMm { get; private set; }

        public FcuDuctConnectionDialog(
            string fcuName,
            double collarWMm, double collarHMm,
            double outWMm, double outHMm,
            double fcuElMm)
        {
            _isInit = true;
            InitializeComponent();

            txtFcuHeader.Text = "FCU: " + (string.IsNullOrEmpty(fcuName) ? "Dàn lạnh giấu trần" : fcuName);
            txtCollarW.Text = Math.Round(collarWMm).ToString(CultureInfo.InvariantCulture);
            txtCollarH.Text = Math.Round(collarHMm).ToString(CultureInfo.InvariantCulture);
            txtOutW.Text = Math.Round(outWMm).ToString(CultureInfo.InvariantCulture);
            txtOutH.Text = Math.Round(outHMm).ToString(CultureInfo.InvariantCulture);
            txtElevMm.Text = Math.Round(fcuElMm).ToString(CultureInfo.InvariantCulture);

            rbTypeReducer.IsChecked = (_lastSupplyType == FcuSupplyConnType.SmoothReducer);
            rbTypeBox.IsChecked = (_lastSupplyType == FcuSupplyConnType.SupplyBox);
            rbTypeStraight.IsChecked = (_lastSupplyType == FcuSupplyConnType.Straight);

            rbAlignCenter.IsChecked = (_lastAlign == DuctJustification.Center);
            rbAlignLeft.IsChecked = (_lastAlign == DuctJustification.Left);
            rbAlignRight.IsChecked = (_lastAlign == DuctJustification.Right);

            rbRetCompact.IsChecked = (_lastReturnMode == FcuReturnPlenumMode.Compact250);
            rbRetWithSpigot.IsChecked = (_lastReturnMode == FcuReturnPlenumMode.WithSpigots);
            rbRetNone.IsChecked = (_lastReturnMode == FcuReturnPlenumMode.None);

            chkCanvas.IsChecked = _lastCanvasOn;
            txtCanvasLen.Text = Math.Round(_lastCanvasLen).ToString(CultureInfo.InvariantCulture);

            double initLen = _lastSupplyType == FcuSupplyConnType.SupplyBox
                ? _lastBoxLen
                : Math.Max(_lastReducerLen, Math.Round(Math.Max(450.0, Math.Abs(collarWMm - outWMm) * 0.85) / 50.0) * 50.0);
            txtTransLen.Text = Math.Round(initLen).ToString(CultureInfo.InvariantCulture);

            _isInit = false;
            this.Loaded += delegate { RedrawPreview(); };
        }

        private void OnOptionChanged(object sender, RoutedEventArgs e)
        {
            if (_isInit) return;
            if (sender == rbTypeBox && rbTypeBox.IsChecked == true)
            {
                txtTransLen.Text = Math.Round(_lastBoxLen).ToString(CultureInfo.InvariantCulture);
            }
            else if (sender == rbTypeReducer && rbTypeReducer.IsChecked == true)
            {
                txtTransLen.Text = Math.Round(_lastReducerLen).ToString(CultureInfo.InvariantCulture);
            }
            RedrawPreview();
        }

        private void OnTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isInit) return;
            RedrawPreview();
        }

        private static double ParseVal(TextBox tb, double fallback, double minV)
        {
            double v;
            if (tb != null && double.TryParse((tb.Text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v) && v >= minV)
                return v;
            return fallback;
        }

        private void RedrawPreview()
        {
            if (cvPreview == null) return;
            cvPreview.Children.Clear();

            double cw = cvPreview.ActualWidth > 40 ? cvPreview.ActualWidth : 260.0;
            double ch = cvPreview.ActualHeight > 40 ? cvPreview.ActualHeight : 300.0;
            double cx = cw * 0.5;

            double w1 = ParseVal(txtCollarW, 1000.0, 200.0);
            double w2 = ParseVal(txtOutW, 500.0, 100.0);
            double tLen = ParseVal(txtTransLen, 500.0, 150.0);
            bool hasCanv = chkCanvas.IsChecked == true;
            double cLen = hasCanv ? ParseVal(txtCanvasLen, 100.0, 50.0) : 0.0;

            FcuSupplyConnType sType = rbTypeBox.IsChecked == true ? FcuSupplyConnType.SupplyBox
                : (rbTypeStraight.IsChecked == true ? FcuSupplyConnType.Straight : FcuSupplyConnType.SmoothReducer);
            DuctJustification align = rbAlignLeft.IsChecked == true ? DuctJustification.Left
                : (rbAlignRight.IsChecked == true ? DuctJustification.Right : DuctJustification.Center);
            FcuReturnPlenumMode rMode = rbRetNone.IsChecked == true ? FcuReturnPlenumMode.None
                : (rbRetWithSpigot.IsChecked == true ? FcuReturnPlenumMode.WithSpigots : FcuReturnPlenumMode.Compact250);

            double sc = Math.Min((cw - 48.0) / Math.Max(w1, w2), (ch - 40.0) / 1950.0);
            double fcuW = w1 * sc;
            double fcuD = 680.0 * sc;
            double outW = (sType == FcuSupplyConnType.Straight ? w1 : w2) * sc;
            double yTop = 26.0;

            Brush bCyan = new SolidColorBrush(Color.FromRgb(0, 229, 255));
            Brush bCyanFill = new SolidColorBrush(Color.FromArgb(35, 0, 229, 255));
            Brush bAmb = new SolidColorBrush(Color.FromRgb(255, 145, 0));
            Brush bAmbFill = new SolidColorBrush(Color.FromArgb(35, 255, 145, 0));
            Brush bGrn = new SolidColorBrush(Color.FromRgb(0, 230, 118));
            Brush bFcu = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            Brush bFcuFill = new SolidColorBrush(Color.FromArgb(45, 148, 163, 184));

            // 1. Box gió hồi phía trên (mặt sau FCU)
            if (rMode != FcuReturnPlenumMode.None)
            {
                double rD = (rMode == FcuReturnPlenumMode.Compact250 ? 250.0 : 300.0) * sc;
                AddRect(cx - fcuW * 0.5, yTop, fcuW, rD, bAmb, bAmbFill, 1.6);
                if (rMode == FcuReturnPlenumMode.WithSpigots)
                {
                    AddRect(cx - fcuW * 0.25, yTop - 10, fcuW * 0.5, 10, bAmb, bAmbFill, 1.2);
                    AddRect(cx - fcuW * 0.5 - 12, yTop + rD * 0.25, 12, rD * 0.5, bGrn, null, 1.4);
                }
                yTop += rD;
            }

            // 2. Thân FCU
            AddRect(cx - fcuW * 0.5, yTop, fcuW, fcuD, bFcu, bFcuFill, 1.8);
            TextBlock tbFcu = new TextBlock { Text = "FCU", Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.Bold };
            Canvas.SetLeft(tbFcu, cx - 12);
            Canvas.SetTop(tbFcu, yTop + fcuD * 0.5 - 8);
            cvPreview.Children.Add(tbFcu);
            yTop += fcuD;

            // 3. Khớp nối mềm Canvas
            if (hasCanv)
            {
                double chPx = Math.Max(8.0, cLen * sc);
                AddRect(cx - fcuW * 0.5, yTop, fcuW, chPx, bCyan, new SolidColorBrush(Color.FromArgb(65, 100, 116, 139)), 1.4);
                yTop += chPx;
            }

            // Tính lệch trái/phải của ống ra (nhìn từ FCU hướng xuống dưới: Trái = -X màn hình hoặc +X; đặt chuẩn trực quan: Lệch Trái = sát cạnh trái màn hình)
            double outLeft = cx - outW * 0.5;
            if (align == DuctJustification.Left) outLeft = cx - fcuW * 0.5;
            else if (align == DuctJustification.Right) outLeft = cx + fcuW * 0.5 - outW;

            // 4. Đầu chuyển tiếp (Côn / Box / Thẳng)
            if (sType == FcuSupplyConnType.SmoothReducer)
            {
                double rH = Math.Max(18.0, tLen * sc);
                Polygon poly = new Polygon
                {
                    Stroke = bCyan,
                    Fill = bCyanFill,
                    StrokeThickness = 1.6,
                    Points = new PointCollection
                    {
                        new Point(cx - fcuW * 0.5, yTop),
                        new Point(cx + fcuW * 0.5, yTop),
                        new Point(outLeft + outW, yTop + rH),
                        new Point(outLeft, yTop + rH)
                    }
                };
                cvPreview.Children.Add(poly);
                yTop += rH;
            }
            else if (sType == FcuSupplyConnType.SupplyBox)
            {
                double bH = Math.Max(16.0, tLen * sc);
                AddRect(cx - fcuW * 0.5, yTop, fcuW, bH, bCyan, bCyanFill, 1.6);
                yTop += bH;
            }

            // 5. Ống gió chính ra (không chia đoạn)
            double ductLenPx = Math.Max(30.0, ch - yTop - 16.0);
            AddRect(outLeft, yTop, outW, ductLenPx, bCyan, bCyanFill, 1.8);

            string sLbl = sType == FcuSupplyConnType.SmoothReducer ? string.Format("Côn {0:0}", tLen)
                        : (sType == FcuSupplyConnType.SupplyBox ? string.Format("Box {0:0}", tLen) : "Thẳng");
            txtPreviewSummary.Text = string.Format("{0}{1} -> {2:0}x{3:0}",
                hasCanv ? string.Format("Canvas {0:0} + ", cLen) : "",
                sLbl,
                sType == FcuSupplyConnType.Straight ? w1 : w2,
                ParseVal(txtOutH, 250.0, 100.0));
        }

        private void AddRect(double x, double y, double w, double h, Brush stroke, Brush fill, double thick)
        {
            Rectangle r = new Rectangle
            {
                Width = Math.Max(2.0, w),
                Height = Math.Max(2.0, h),
                Stroke = stroke,
                Fill = fill,
                StrokeThickness = thick
            };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            cvPreview.Children.Add(r);
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            SupplyType = rbTypeBox.IsChecked == true ? FcuSupplyConnType.SupplyBox
                : (rbTypeStraight.IsChecked == true ? FcuSupplyConnType.Straight : FcuSupplyConnType.SmoothReducer);
            Alignment = rbAlignLeft.IsChecked == true ? DuctJustification.Left
                : (rbAlignRight.IsChecked == true ? DuctJustification.Right : DuctJustification.Center);
            ReturnMode = rbRetNone.IsChecked == true ? FcuReturnPlenumMode.None
                : (rbRetWithSpigot.IsChecked == true ? FcuReturnPlenumMode.WithSpigots : FcuReturnPlenumMode.Compact250);

            IncludeCanvas = chkCanvas.IsChecked == true;
            CanvasLengthMm = ParseVal(txtCanvasLen, 100.0, 50.0);
            CollarWidthMm = ParseVal(txtCollarW, 1000.0, 200.0);
            CollarHeightMm = ParseVal(txtCollarH, 245.0, 100.0);
            OutWidthMm = ParseVal(txtOutW, 500.0, 100.0);
            OutHeightMm = ParseVal(txtOutH, 250.0, 100.0);
            TransitionLengthMm = ParseVal(txtTransLen, SupplyType == FcuSupplyConnType.SupplyBox ? 300.0 : 500.0, 150.0);
            FcuElevationMm = ParseVal(txtElevMm, 2800.0, -5000.0);

            _lastSupplyType = SupplyType;
            _lastAlign = Alignment;
            _lastReturnMode = ReturnMode;
            _lastCanvasOn = IncludeCanvas;
            _lastCanvasLen = CanvasLengthMm;
            if (SupplyType == FcuSupplyConnType.SupplyBox) _lastBoxLen = TransitionLengthMm;
            else if (SupplyType == FcuSupplyConnType.SmoothReducer) _lastReducerLen = TransitionLengthMm;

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
