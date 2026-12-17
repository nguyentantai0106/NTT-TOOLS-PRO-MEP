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
    public partial class CableTrayReducerDialog : Window
    {
        private readonly double _w1;
        private readonly double _h1;
        private readonly string _categoryVi;
        private readonly string _elevText;
        private readonly string _layerName;
        private readonly bool _lockOutputSize;

        private double _w2;
        private double _h2;
        private TmcReducerAlign _align;
        private bool _updatingText = true;

        public double SelectedWidth2Mm { get { return _w2; } }
        public double SelectedHeight2Mm { get { return _h2; } }
        public TmcReducerAlign SelectedAlign { get { return _align; } }

        public CableTrayReducerDialog(
            double w1Mm,
            double h1Mm,
            double defaultW2Mm,
            double defaultH2Mm,
            TmcReducerAlign defaultAlign,
            string categoryVi,
            string elevText,
            string layerName,
            bool lockOutputSize)
        {
            InitializeComponent();

            _w1 = Math.Max(50.0, w1Mm);
            _h1 = Math.Max(25.0, h1Mm);
            _w2 = Math.Max(50.0, Math.Min(1500.0, defaultW2Mm));
            _h2 = Math.Max(25.0, Math.Min(_w2, defaultH2Mm));
            _align = defaultAlign;
            _categoryVi = string.IsNullOrEmpty(categoryVi) ? "Khay cáp (Tray)" : categoryVi;
            _elevText = string.IsNullOrEmpty(elevText) ? "+3200mm" : elevText;
            _layerName = string.IsNullOrEmpty(layerName) ? "MEP_ELEC_TMC" : layerName;
            _lockOutputSize = lockOutputSize;

            TxtSystemBadge.Text = string.Format("PHÂN HỆ: HỆ ĐIỆN ▸ {0}", _categoryVi.ToUpperInvariant());
            TxtInMeta.Text = string.Format("{0} • EL {1}", _categoryVi, _elevText);
            TxtW1.Text = string.Format("{0:0}", _w1);
            TxtH1.Text = string.Format("{0:0}", _h1);

            _updatingText = true;
            TxtW2.Text = string.Format("{0:0}", _w2);
            TxtH2.Text = string.Format("{0:0}", _h2);
            _updatingText = false;

            if (_lockOutputSize)
            {
                TxtW2.IsReadOnly = true;
                TxtH2.IsReadOnly = true;
                TxtW2.Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255));
                TxtH2.Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255));
                TxtOutMeta.Text = "Khóa theo XDATA máng đích (FI)";
                PanelQuickChips.Visibility = Visibility.Collapsed;
                TxtLeftCaption.Text = "Dữ liệu XDATA từ 2 đoạn máng (FI) — chọn kiểu căn mép côn thu:";
            }

            Loaded += delegate
            {
                RefreshUi();
                if (!_lockOutputSize)
                {
                    TxtW2.Focus();
                    TxtW2.SelectAll();
                }
            };
        }

        private void TxtSize_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_updatingText || _lockOutputSize || TxtW2 == null || TxtH2 == null || TxtWarning == null) return;
            double parsedW, parsedH;
            bool okW = double.TryParse((TxtW2.Text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out parsedW);
            bool okH = double.TryParse((TxtH2.Text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out parsedH);
            if (!okW || parsedW < 50.0) return;

            _w2 = Math.Max(50.0, Math.Min(1500.0, parsedW));
            double candH = okH && parsedH >= 25.0 ? parsedH : _h2;
            if (candH > _w2)
            {
                candH = _w2;
                _updatingText = true;
                TxtH2.Text = string.Format("{0:0}", candH);
                _updatingText = false;
                TxtWarning.Text = string.Format("⚠ Quy chuẩn H ≤ W: tự động bóp H2 xuống {0:0}mm.", candH);
                TxtWarning.Visibility = Visibility.Visible;
            }
            else
            {
                TxtWarning.Visibility = Visibility.Collapsed;
            }
            _h2 = Math.Max(25.0, Math.Min(600.0, candH));
            RefreshUi();
        }

        private void BtnQuickW_Click(object sender, RoutedEventArgs e)
        {
            if (_lockOutputSize) return;
            Button btn = sender as Button;
            if (btn == null || btn.Tag == null) return;
            double val;
            if (!double.TryParse(btn.Tag.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out val)) return;

            _w2 = val;
            bool clamped = false;
            if (_h2 > _w2)
            {
                _h2 = _w2;
                clamped = true;
            }
            _updatingText = true;
            TxtW2.Text = string.Format("{0:0}", _w2);
            TxtH2.Text = string.Format("{0:0}", _h2);
            _updatingText = false;

            if (clamped)
            {
                TxtWarning.Text = string.Format("⚠ Quy chuẩn H ≤ W: tự động bóp H2 xuống {0:0}mm.", _h2);
                TxtWarning.Visibility = Visibility.Visible;
            }
            else
            {
                TxtWarning.Visibility = Visibility.Collapsed;
            }
            RefreshUi();
        }

        private void CardSym_Click(object sender, MouseButtonEventArgs e) { SetAlign(TmcReducerAlign.Symmetric); }
        private void CardLeft_Click(object sender, MouseButtonEventArgs e) { SetAlign(TmcReducerAlign.Left); }
        private void CardRight_Click(object sender, MouseButtonEventArgs e) { SetAlign(TmcReducerAlign.Right); }

        private void SetAlign(TmcReducerAlign align)
        {
            _align = align;
            RefreshUi();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter)
            {
                ConfirmSelection();
                e.Handled = true;
                return;
            }

            bool inTextBox = Keyboard.FocusedElement is TextBox;
            bool ctrlDown = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            if (!inTextBox || ctrlDown)
            {
                if (e.Key == Key.D1 || e.Key == Key.NumPad1) { SetAlign(TmcReducerAlign.Symmetric); e.Handled = true; }
                else if (e.Key == Key.D2 || e.Key == Key.NumPad2) { SetAlign(TmcReducerAlign.Left); e.Handled = true; }
                else if (e.Key == Key.D3 || e.Key == Key.NumPad3) { SetAlign(TmcReducerAlign.Right); e.Handled = true; }
            }
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e) { ConfirmSelection(); }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void ConfirmSelection()
        {
            if (!_lockOutputSize)
            {
                double pw, ph;
                if (double.TryParse((TxtW2.Text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out pw) && pw >= 50.0)
                    _w2 = Math.Max(50.0, Math.Min(1500.0, pw));
                if (double.TryParse((TxtH2.Text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out ph) && ph >= 25.0)
                    _h2 = Math.Max(25.0, Math.Min(600.0, ph));
                if (_h2 > _w2) _h2 = _w2;
            }

            if (Math.Abs(_w2 - _w1) < 1.0 && Math.Abs(_h2 - _h1) < 1.0)
            {
                TxtWarning.Text = "⚠ Kích thước W2×H2 đang trùng với W1×H1 — hãy nhập kích thước khác hoặc nhấn ESC để hủy.";
                TxtWarning.Visibility = Visibility.Visible;
                return;
            }

            DialogResult = true;
            Close();
        }

        private string BuildBlockName(TmcReducerAlign align)
        {
            string prefix = (align == TmcReducerAlign.Left) ? "NTT_ReducerL"
                : (align == TmcReducerAlign.Right ? "NTT_ReducerR" : "NTT_Reducer");
            string hSuf = (Math.Abs(_h1 - _h2) > 1.0) ? string.Format("_H{0:0}x{1:0}", _h1, _h2) : "";
            return string.Format("{0}_{1:0}x{2:0}{3}", prefix, _w1, _w2, hSuf);
        }

        private void RefreshUi()
        {
            bool isSym = (_align == TmcReducerAlign.Symmetric);
            bool isLeft = (_align == TmcReducerAlign.Left);
            bool isRight = (_align == TmcReducerAlign.Right);

            string alignShort = isLeft ? "Lệch trái (Mép trái 0.00mm)"
                : (isRight ? "Lệch phải (Mép phải 0.00mm)" : "Đồng tâm (Cân đều 2 mép)");
            TxtPillAlign.Text = "✓ " + alignShort;
            TxtPillW.Text = string.Format("W: {0:0} → {1:0} mm", _w1, _w2);
            TxtPillH.Text = string.Format("H: {0:0} → {1:0} mm (BOP Đáy bằng)", _h1, _h2);

            TxtSymDesc.Text = BuildBlockName(TmcReducerAlign.Symmetric) + " • Thu cân đều hai mép";
            TxtLeftDesc.Text = BuildBlockName(TmcReducerAlign.Left) + " • Mép trái thẳng 0.00mm";
            TxtRightDesc.Text = BuildBlockName(TmcReducerAlign.Right) + " • Mép phải thẳng 0.00mm";

            ApplyCardStyle(CardSym, BadgeSym, TxtBadgeSym, TxtSymDesc, isSym);
            ApplyCardStyle(CardLeft, BadgeLeft, TxtBadgeLeft, TxtLeftDesc, isLeft);
            ApplyCardStyle(CardRight, BadgeRight, TxtBadgeRight, TxtRightDesc, isRight);

            // Highlight matching quick chip
            foreach (UIElement child in PanelQuickChips.Children)
            {
                Button btn = child as Button;
                if (btn == null || btn.Tag == null) continue;
                double cv;
                bool active = double.TryParse(btn.Tag.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out cv)
                    && Math.Abs(cv - _w2) < 0.5;
                btn.Background = new SolidColorBrush(active ? Color.FromRgb(0, 62, 74) : Color.FromRgb(13, 17, 23));
                btn.BorderBrush = new SolidColorBrush(active ? Color.FromRgb(0, 229, 255) : Color.FromRgb(38, 48, 68));
                btn.Foreground = new SolidColorBrush(active ? Color.FromRgb(0, 229, 255) : Color.FromRgb(203, 213, 225));
            }

            string alignTitle = isLeft ? "Côn thu Lệch trái (Flush Left)"
                : (isRight ? "Côn thu Lệch phải (Flush Right)" : "Côn thu Đồng tâm (Symmetric)");
            TxtSummaryTitle.Text = string.Format("{0} • {1}", alignTitle, _categoryVi);
            TxtSummaryBlock.Text = "Block: " + BuildBlockName(_align);

            double latShift = isLeft ? ((_w1 - _w2) * 0.5) : (isRight ? (-(_w1 - _w2) * 0.5) : 0.0);
            string shiftNote = Math.Abs(latShift) > 0.5
                ? string.Format("Tự dịch tâm tuyến mới {0:+0;-0;0}mm", latShift)
                : "Giữ nguyên đường tim tuyến";
            TxtSummaryNote.Text = string.Format("Layer chuẩn: {0} • {1}", _layerName, shiftNote);

            string btnAlign = isLeft ? "Lệch Trái" : (isRight ? "Lệch Phải" : "Đồng Tâm");
            BtnConfirm.Content = string.Format("⚡ Chèn Côn Thu {0} ({1:0}×{2:0} → {3:0}×{4:0}) [Enter]",
                btnAlign, _w1, _h1, _w2, _h2);

            DrawPreview();
        }

        private static void ApplyCardStyle(Border card, Border badge, TextBlock badgeTxt, TextBlock descTxt, bool selected)
        {
            card.Background = new SolidColorBrush(selected ? Color.FromRgb(20, 44, 56) : Color.FromRgb(13, 17, 23));
            card.BorderBrush = new SolidColorBrush(selected ? Color.FromRgb(0, 229, 255) : Color.FromRgb(38, 48, 68));
            card.BorderThickness = new Thickness(selected ? 1.8 : 1.0);

            badge.Background = new SolidColorBrush(selected ? Color.FromRgb(0, 229, 255) : Color.FromRgb(13, 17, 23));
            badge.BorderBrush = new SolidColorBrush(selected ? Color.FromRgb(0, 229, 255) : Color.FromRgb(70, 84, 110));
            badgeTxt.Foreground = new SolidColorBrush(selected ? Color.FromRgb(12, 18, 28) : Color.FromRgb(203, 213, 225));
            descTxt.Foreground = new SolidColorBrush(selected ? Color.FromRgb(0, 229, 255) : Color.FromRgb(148, 163, 184));
        }

        private void PreviewCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            DrawPreview();
        }

        private void DrawPreview()
        {
            PreviewCanvas.Children.Clear();
            double cw = PreviewCanvas.ActualWidth;
            double ch = PreviewCanvas.ActualHeight;
            if (cw < 80 || ch < 80) return;

            SolidColorBrush trayFill = new SolidColorBrush(Color.FromRgb(36, 46, 62));
            SolidColorBrush trayStroke = new SolidColorBrush(Color.FromRgb(145, 170, 200));
            SolidColorBrush redFill = new SolidColorBrush(Color.FromRgb(22, 74, 92));
            SolidColorBrush cyanBrush = new SolidColorBrush(Color.FromRgb(0, 229, 255));
            SolidColorBrush greenBrush = new SolidColorBrush(Color.FromRgb(0, 230, 118));
            SolidColorBrush amberBrush = new SolidColorBrush(Color.FromRgb(255, 168, 48));
            SolidColorBrush mutedBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            SolidColorBrush divBrush = new SolidColorBrush(Color.FromRgb(40, 48, 66));

            double marginX = 28.0;
            double usableW = Math.Max(180.0, cw - marginX * 2.0);
            double x0 = marginX;
            double x1 = x0 + usableW * 0.28;
            double x4 = x1 + usableW * 0.36;
            double x2 = x1 + (x4 - x1) / 3.0;
            double x3 = x1 + (x4 - x1) * 2.0 / 3.0;
            double x5 = x0 + usableW;

            // --- TOP HALF: PLAN VIEW ---
            double midY = ch * 0.52;
            string alignCap = (_align == TmcReducerAlign.Left) ? "LỆCH TRÁI (MÉP TRÁI PHẲNG)"
                : (_align == TmcReducerAlign.Right ? "LỆCH PHẢI (MÉP PHẢI PHẲNG)" : "ĐỒNG TÂM (SYMMETRIC)");
            AddLabel("MẶT BẰNG (PLAN VIEW) — " + alignCap, 6, 4, mutedBrush, 10);

            double maxW = Math.Max(_w1, _w2);
            double maxDrawW = Math.Max(42.0, Math.Min(92.0, midY - 68.0));
            double pW1 = Math.Max(14.0, (_w1 / maxW) * maxDrawW);
            double pW2 = Math.Max(14.0, (_w2 / maxW) * maxDrawW);

            double planCy = 26.0 + (midY - 38.0) * 0.5;
            double y1Top, y1Bot, y2Top, y2Bot;
            if (_align == TmcReducerAlign.Left)
            {
                // Flush Left = Top edge aligned
                double flushY = planCy - maxDrawW * 0.5;
                y1Top = flushY; y1Bot = flushY + pW1;
                y2Top = flushY; y2Bot = flushY + pW2;
            }
            else if (_align == TmcReducerAlign.Right)
            {
                // Flush Right = Bottom edge aligned
                double flushY = planCy + maxDrawW * 0.5;
                y1Bot = flushY; y1Top = flushY - pW1;
                y2Bot = flushY; y2Top = flushY - pW2;
            }
            else
            {
                y1Top = planCy - pW1 * 0.5; y1Bot = planCy + pW1 * 0.5;
                y2Top = planCy - pW2 * 0.5; y2Bot = planCy + pW2 * 0.5;
            }

            // Incoming tray
            AddRect(x0, y1Top, x1 - x0, pW1, trayFill, trayStroke, 1.5);
            // Reducer 3-zone polygon
            PointCollection pPoly = new PointCollection
            {
                new Point(x1, y1Top), new Point(x2, y1Top), new Point(x3, y2Top), new Point(x4, y2Top),
                new Point(x4, y2Bot), new Point(x3, y2Bot), new Point(x2, y1Bot), new Point(x1, y1Bot)
            };
            PreviewCanvas.Children.Add(new Polygon
            {
                Points = pPoly,
                Fill = redFill,
                Stroke = cyanBrush,
                StrokeThickness = 1.8
            });
            // Outgoing tray
            AddRect(x4, y2Top, x5 - x4, pW2, trayFill, trayStroke, 1.5);

            // Dashed centerlines
            AddDashedLine(x0, (y1Top + y1Bot) * 0.5, x1, (y1Top + y1Bot) * 0.5, amberBrush, 1.1);
            AddDashedLine(x4, (y2Top + y2Bot) * 0.5, x5, (y2Top + y2Bot) * 0.5, amberBrush, 1.1);

            // Flush highlight line
            if (_align == TmcReducerAlign.Left)
            {
                AddLine(x0 - 8, y1Top, x5 + 8, y1Top, greenBrush, 2.0);
                AddLabel("Mép trái phẳng 0.00mm", x1 + 4, y1Top - 15, greenBrush, 10);
            }
            else if (_align == TmcReducerAlign.Right)
            {
                AddLine(x0 - 8, y1Bot, x5 + 8, y1Bot, greenBrush, 2.0);
                AddLabel("Mép phải phẳng 0.00mm", x1 + 4, y1Bot + 3, greenBrush, 10);
            }

            double dimY = Math.Max(y1Bot, y2Bot) + ((_align == TmcReducerAlign.Right) ? 16 : 4);
            AddLabel(string.Format("W1={0:0}", _w1), x0 + 6, dimY, trayStroke, 10);
            AddLabel("L=300", (x1 + x4) * 0.5 - 16, dimY, cyanBrush, 10);
            AddLabel(string.Format("W2={0:0}", _w2), x4 + 10, dimY, amberBrush, 10);

            // --- DIVIDER ---
            AddLine(6, midY + 4, cw - 6, midY + 4, divBrush, 1.0);

            // --- BOTTOM HALF: SIDE ELEVATION (BOP) ---
            AddLabel(string.Format("MẶT CẮT ĐỨNG (BOP ĐÁY BẰNG) — H1={0:0} → H2={1:0}", _h1, _h2), 6, midY + 10, mutedBrush, 10);

            double maxH = Math.Max(_h1, _h2);
            double availH = Math.Max(30.0, ch - midY - 62.0);
            double maxDrawH = Math.Min(48.0, availH);
            double pH1 = Math.Max(12.0, (_h1 / maxH) * maxDrawH);
            double pH2 = Math.Max(12.0, (_h2 / maxH) * maxDrawH);
            double yBot = ch - 24.0;

            AddRect(x0, yBot - pH1, x1 - x0, pH1, trayFill, trayStroke, 1.5);
            PointCollection ePoly = new PointCollection
            {
                new Point(x1, yBot), new Point(x4, yBot),
                new Point(x4, yBot - pH2), new Point(x3, yBot - pH2),
                new Point(x2, yBot - pH1), new Point(x1, yBot - pH1)
            };
            PreviewCanvas.Children.Add(new Polygon
            {
                Points = ePoly,
                Fill = redFill,
                Stroke = cyanBrush,
                StrokeThickness = 1.8
            });
            AddRect(x4, yBot - pH2, x5 - x4, pH2, trayFill, trayStroke, 1.5);

            AddLine(x0 - 8, yBot, x5 + 8, yBot, greenBrush, 2.0);
            AddLabel(string.Format("Đáy bằng BOP (EL {0})", _elevText), x1 - 4, yBot + 4, greenBrush, 10);
            AddLabel(string.Format("H1={0:0}", _h1), x0 + 6, yBot - pH1 - 15, trayStroke, 10);
            AddLabel(string.Format("H2={0:0}", _h2), x4 + 10, yBot - pH2 - 15, amberBrush, 10);
        }

        private void AddRect(double x, double y, double w, double h, Brush fill, Brush stroke, double t)
        {
            Rectangle r = new Rectangle { Width = Math.Max(1, w), Height = Math.Max(1, h), Fill = fill, Stroke = stroke, StrokeThickness = t };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            PreviewCanvas.Children.Add(r);
        }

        private void AddLine(double x1, double y1, double x2, double y2, Brush stroke, double t)
        {
            PreviewCanvas.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = stroke, StrokeThickness = t });
        }

        private void AddDashedLine(double x1, double y1, double x2, double y2, Brush stroke, double t)
        {
            Line l = new Line
            {
                X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
                Stroke = stroke, StrokeThickness = t,
                StrokeDashArray = new DoubleCollection { 4, 3 }
            };
            PreviewCanvas.Children.Add(l);
        }

        private void AddLabel(string text, double x, double y, Brush fg, double size)
        {
            TextBlock tb = new TextBlock
            {
                Text = text,
                Foreground = fg,
                FontFamily = new FontFamily("Consolas"),
                FontSize = size
            };
            Canvas.SetLeft(tb, x);
            Canvas.SetTop(tb, y);
            PreviewCanvas.Children.Add(tb);
        }
    }
}
