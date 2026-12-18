using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using TaiAiAddin.Models;
using TaiAiAddin.Services;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace TaiAiAddin.Views
{
    public partial class LightingDesignDialog : Window
    {
        private readonly LightingDesignParams _params;
        private LightingCalcResult _lastCalc;
        private bool _updating;

        public LightingDesignParams ResultParams { get { return _params; } }

        public LightingDesignDialog()
        {
            _updating = true;
            _params = new LightingDesignParams();
            InitializeComponent();

            CboRoomPreset.ItemsSource = LightingDesignService.GetRoomPresets();
            CboRoomPreset.SelectedIndex = 0;

            CboLuminaire.ItemsSource = LightingDesignService.GetLuminaireCatalog();
            CboLuminaire.SelectedIndex = 0;

            CboSwitch.ItemsSource = LightingDesignService.GetSwitchCatalog();
            CboSwitch.SelectedIndex = 1; // Mặc định 2 Hạt

            _params.Luminaire = CboLuminaire.SelectedItem as LuminaireSpec;
            _params.Switch = CboSwitch.SelectedItem as SwitchSpec;
            _updating = false;

            Loaded += delegate { RecalculateAndRefresh(true); };
        }

        private void CboRoomPreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updating) return;
            RoomLightingPreset preset = CboRoomPreset.SelectedItem as RoomLightingPreset;
            if (preset == null) return;
            _updating = true;
            _params.RoomName = preset.Name;
            _params.TargetLux = preset.TargetLux;
            _params.WorkPlaneMm = preset.WorkPlaneM * 1000.0;
            TxtTargetLux.Text = preset.TargetLux.ToString("0", CultureInfo.InvariantCulture);
            _updating = false;
            RecalculateAndRefresh(true);
        }

        private void CboLuminaire_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updating) return;
            _params.Luminaire = CboLuminaire.SelectedItem as LuminaireSpec;
            _params.CustomBlockName = null;
            RecalculateAndRefresh(true);
        }

        private void Input_Changed(object sender, RoutedEventArgs e)
        {
            if (_updating || !IsLoaded || _params == null) return;
            ReadInputsFromUi();
            RecalculateAndRefresh(_params.AutoCalculateGrid);
        }

        private void GridManual_Changed(object sender, TextChangedEventArgs e)
        {
            if (_updating || !IsLoaded || _params == null || TxtCols == null || TxtRows == null) return;
            int c, r;
            if (int.TryParse((TxtCols.Text ?? "").Trim(), out c) && c >= 1 && c <= 30 &&
                int.TryParse((TxtRows.Text ?? "").Trim(), out r) && r >= 1 && r <= 30)
            {
                _params.AutoCalculateGrid = false;
                _params.Cols = c;
                _params.Rows = r;
                ReadInputsFromUi();
                RecalculateAndRefresh(false);
            }
        }

        private void BtnAutoCalc_Click(object sender, RoutedEventArgs e)
        {
            ReadInputsFromUi();
            _params.AutoCalculateGrid = true;
            RecalculateAndRefresh(true);
        }

        private void ReadInputsFromUi()
        {
            if (_params == null) return;
            double v;
            if (TxtTargetLux != null && double.TryParse((TxtTargetLux.Text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v) && v >= 20) _params.TargetLux = v;
            if (TxtLengthMm != null && double.TryParse((TxtLengthMm.Text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v) && v >= 500) _params.LengthMm = v;
            if (TxtWidthMm != null && double.TryParse((TxtWidthMm.Text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v) && v >= 500) _params.WidthMm = v;
            if (TxtCeilingMm != null && double.TryParse((TxtCeilingMm.Text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v) && v >= 1800) _params.CeilingHeightMm = v;
            if (TxtSwitchElMm != null && double.TryParse((TxtSwitchElMm.Text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v) && v >= 300) _params.SwitchElevationMm = v;
            if (RadShop != null) _params.LayoutMode = (RadShop.IsChecked == true) ? LightingLayoutMode.ShopDrawing : LightingLayoutMode.Concept;
            if (CboSwitch != null) _params.Switch = CboSwitch.SelectedItem as SwitchSpec;
            if (CboWireStyle != null) _params.WireStyle = (CboWireStyle.SelectedIndex == 1) ? LightingWireStyle.Orthogonal : LightingWireStyle.CurvedArc;
            if (ChkInsertSwitch != null) _params.InsertSwitch = ChkInsertSwitch.IsChecked == true;
            if (ChkDrawWiring != null) _params.DrawWiring = ChkDrawWiring.IsChecked == true;
            if (ChkShopDim != null) _params.AddShopDimensions = ChkShopDim.IsChecked == true;
            if (ChkCircuitLabel != null) _params.AddCircuitLabels = ChkCircuitLabel.IsChecked == true;
            if (ChkEmergency != null) _params.AddEmergencyLight = ChkEmergency.IsChecked == true;
        }

        private void RecalculateAndRefresh(bool autoGrid)
        {
            _params.AutoCalculateGrid = autoGrid;
            _lastCalc = LightingDesignService.CalculateLighting(_params);

            _updating = true;
            TxtCols.Text = _params.Cols.ToString(CultureInfo.InvariantCulture);
            TxtRows.Text = _params.Rows.ToString(CultureInfo.InvariantCulture);
            _updating = false;

            string blkShow = !string.IsNullOrEmpty(_params.CustomBlockName)
                ? ("Block mẫu CAD: " + _params.CustomBlockName)
                : ("Block DWG: " + (_params.Luminaire != null ? _params.Luminaire.DwgFileName : "NTT-DEN-Den cac loai.dwg"));
            TxtBlockMeta.Text = string.Format("{0}  •  EL trần: +{1:0}mm", blkShow, _params.CeilingHeightMm);

            string luxIcon = _lastCalc.MeetsLux ? "✓ ĐẠT CHUẨN LUX" : "⚠ THIẾU LUX";
            Color luxCol = _lastCalc.MeetsLux ? Color.FromRgb(0, 230, 118) : Color.FromRgb(255, 82, 82);
            TxtPillLux.Text = string.Format("{0}: {1:0} / {2:0} lx", luxIcon, _lastCalc.AchievedLux, _params.TargetLux);
            TxtPillLux.Foreground = new SolidColorBrush(luxCol);
            PillLux.BorderBrush = new SolidColorBrush(luxCol);

            TxtCanvasLux.Text = string.Format("{0:0} lx {1}", _lastCalc.AchievedLux, _lastCalc.MeetsLux ? "✓" : "!");
            TxtCanvasLux.Foreground = new SolidColorBrush(luxCol);
            BadgeCanvasLux.BorderBrush = new SolidColorBrush(luxCol);

            TxtPillGrid.Text = string.Format("Lưới: {0} × {1} = {2} đèn", _params.Cols, _params.Rows, _lastCalc.ActualCount);
            TxtPillPower.Text = string.Format("Công suất: {0:0}W ({1} mạch)", _lastCalc.TotalPowerW, _lastCalc.CircuitCount);
            TxtPillUnif.Text = string.Format("S/Hm = {0:0.00} {1}", _lastCalc.UniformityRatio,
                _lastCalc.MeetsUniformity ? "≤ 1.5 (Đồng đều tốt)" : "> 1.5 (Nên tăng đèn)");

            TxtDetail1.Text = string.Format("• S = {0:0.0} m² | Hm = {1:0.00}m | U = {2:0.00} | Công tắc EL +{3:0}mm",
                _lastCalc.AreaM2, _lastCalc.MountingHeightM, _lastCalc.UtilizationFactorU, _params.SwitchElevationMm);
            TxtDetail2.Text = string.Format("• {0} mạch ({1:0.1}A/mạch) → MCB 1P-{2}A | {3} — Ống {4}",
                _lastCalc.CircuitCount, _lastCalc.CircuitCurrentA, _lastCalc.RecommendedMcbA, _lastCalc.WireSpecText, _lastCalc.ConduitSpecText);
            if (BtnPlaceCad != null)
            {
                BtnPlaceCad.Content = string.Format("⚡ SHOP ĐÈN ĐẦY ĐỦ (ỐNG {0} + BOX + CO 90° + DIM) [Enter]", _lastCalc.ConduitSpecText);
            }

            DrawPreview();
        }

        private void BtnPickPoly_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            using (EditorUserInteraction ui = doc.Editor.StartUserInteraction(this))
            {
                if (LightingDesignService.PickRoomPolylineFromCad(doc, _params))
                {
                    _updating = true;
                    TxtLengthMm.Text = _params.LengthMm.ToString("0", CultureInfo.InvariantCulture);
                    TxtWidthMm.Text = _params.WidthMm.ToString("0", CultureInfo.InvariantCulture);
                    _updating = false;
                    TxtStatusMsg.Text = string.Format("✓ Đã quét Polyline bao phòng ({0:0}×{1:0}mm, {2} đỉnh).",
                        _params.LengthMm, _params.WidthMm, _params.PolygonWcs.Count);
                    RecalculateAndRefresh(true);
                }
            }
        }

        private void BtnPickRect_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            using (EditorUserInteraction ui = doc.Editor.StartUserInteraction(this))
            {
                if (LightingDesignService.PickRoomRectFromCad(doc, _params))
                {
                    _updating = true;
                    TxtLengthMm.Text = _params.LengthMm.ToString("0", CultureInfo.InvariantCulture);
                    TxtWidthMm.Text = _params.WidthMm.ToString("0", CultureInfo.InvariantCulture);
                    _updating = false;
                    TxtStatusMsg.Text = string.Format("✓ Đã chọn khung phòng chữ nhật ({0:0}×{1:0}mm).",
                        _params.LengthMm, _params.WidthMm);
                    RecalculateAndRefresh(true);
                }
            }
        }

        private void BtnPickBlock_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            using (EditorUserInteraction ui = doc.Editor.StartUserInteraction(this))
            {
                string picked = LightingDesignService.PickExistingBlockFromCad(doc);
                if (!string.IsNullOrEmpty(picked))
                {
                    _params.CustomBlockName = picked;
                    TxtStatusMsg.Text = string.Format("✓ Đã chọn Block đèn mẫu trên CAD: '{0}'.", picked);
                    RecalculateAndRefresh(false);
                }
            }
        }

        private void BtnExportBoq_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            using (EditorUserInteraction ui = doc.Editor.StartUserInteraction(this))
            {
                LightingDesignService.ExecuteExportLightingBoqTable(doc);
                TxtStatusMsg.Text = "✓ Đã xuất Bảng Thống Kê Chiếu Sáng (AcDb Table) vào CAD!";
            }
        }

        private void BtnPushSld_Click(object sender, RoutedEventArgs e)
        {
            ReadInputsFromUi();
            RecalculateAndRefresh(false);
            string msg = LightingDesignService.PushLightingCircuitsToSld(_params, _lastCalc);
            TxtStatusMsg.Text = "✓ " + msg;
            MessageBox.Show(msg, "Đồng bộ Tủ Điện SLD — NTT TOOLS", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnDesignConcept_Click(object sender, RoutedEventArgs e)
        {
            ReadInputsFromUi();
            _params.LayoutMode = LightingLayoutMode.Concept;
            _updating = true;
            if (RadConcept != null) RadConcept.IsChecked = true;
            _updating = false;
            ExecutePlacementFromDialog("Thiết Kế (Concept)");
        }

        private void BtnPlaceCad_Click(object sender, RoutedEventArgs e)
        {
            ReadInputsFromUi();
            _params.LayoutMode = LightingLayoutMode.ShopDrawing;
            _updating = true;
            if (RadShop != null) RadShop.IsChecked = true;
            _updating = false;
            ExecutePlacementFromDialog("Shop Đèn");
        }

        private void ExecutePlacementFromDialog(string modeLabel)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            using (EditorUserInteraction ui = doc.Editor.StartUserInteraction(this))
            {
                int placed = LightingDesignService.ExecutePlaceLightingInCad(doc, _params);
                if (placed > 0)
                {
                    TxtStatusMsg.Text = string.Format("✓ [{0}] Đã bố trí {1} đèn vào CAD! Có thể chọn phòng kế tiếp.", modeLabel, placed);
                    _params.HasCadRoom = false; // Cho phép tiếp tục chọn phòng kế tiếp
                }
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { DialogResult = false; Close(); e.Handled = true; }
            else if (e.Key == Key.Enter && !(Keyboard.FocusedElement is TextBox))
            {
                BtnPlaceCad_Click(null, null);
                e.Handled = true;
            }
        }

        private void PreviewCanvas_SizeChanged(object sender, SizeChangedEventArgs e) { DrawPreview(); }

        private void DrawPreview()
        {
            PreviewCanvas.Children.Clear();
            double cw = PreviewCanvas.ActualWidth;
            double ch = PreviewCanvas.ActualHeight;
            if (cw < 80 || ch < 80 || _lastCalc == null) return;

            double padX = 48.0, padY = 38.0;
            double availW = Math.Max(60.0, cw - padX * 2);
            double availH = Math.Max(60.0, ch - padY * 2);
            double scale = Math.Min(availW / Math.Max(1.0, _params.LengthMm), availH / Math.Max(1.0, _params.WidthMm));

            double rw = _params.LengthMm * scale;
            double rh = _params.WidthMm * scale;
            double rx = (cw - rw) * 0.5;
            double ry = (ch - rh) * 0.5;

            SolidColorBrush wallBr = new SolidColorBrush(Color.FromRgb(120, 140, 165));
            SolidColorBrush lampStroke = new SolidColorBrush(Color.FromRgb(255, 214, 0));
            SolidColorBrush lampFill = new SolidColorBrush(Color.FromRgb(42, 36, 10));
            SolidColorBrush wire1 = new SolidColorBrush(Color.FromRgb(0, 229, 255));
            SolidColorBrush wire2 = new SolidColorBrush(Color.FromRgb(255, 145, 0));
            SolidColorBrush greenBr = new SolidColorBrush(Color.FromRgb(0, 230, 118));
            SolidColorBrush mutedBr = new SolidColorBrush(Color.FromRgb(148, 163, 184));

            // Room outline
            Rectangle roomRect = new Rectangle { Width = rw, Height = rh, Stroke = wallBr, StrokeThickness = 2.0 };
            Canvas.SetLeft(roomRect, rx);
            Canvas.SetTop(roomRect, ry);
            PreviewCanvas.Children.Add(roomRect);

            AddTxt(string.Format("L = {0:0} mm (ax={1:0} | mép={2:0})", _params.LengthMm, _lastCalc.SpacingXMm, _lastCalc.SpacingXMm * 0.5),
                rx + rw * 0.5 - 105, ry - 18, mutedBr, 9.5);
            AddTxt(string.Format("W = {0:0}", _params.WidthMm), Math.Max(4, rx - 46), ry + rh * 0.5 - 8, mutedBr, 9.5);

            int cols = Math.Max(1, _params.Cols);
            int rows = Math.Max(1, _params.Rows);
            double dx = rw / cols;
            double dy = rh / rows;
            int numC = Math.Max(1, Math.Min(_lastCalc.CircuitCount, rows));
            double lampSz = Math.Max(10.0, Math.Min(24.0, Math.Min(dx, dy) * 0.34));

            Point swPt = new Point(rx + Math.Min(26.0, rw * 0.12), ry + rh - 4.0);

            // Group rows into circuits & draw wires
            List<List<Point>> circuits = new List<List<Point>>();
            for (int k = 0; k < numC; k++) circuits.Add(new List<Point>());
            for (int r = 0; r < rows; r++)
            {
                int ci = (r * numC) / rows;
                if (ci >= numC) ci = numC - 1;
                List<Point> rowPts = new List<Point>();
                for (int c = 0; c < cols; c++)
                    rowPts.Add(new Point(rx + (c + 0.5) * dx, ry + (r + 0.5) * dy));
                if (circuits[ci].Count > 0) rowPts.Reverse();
                circuits[ci].AddRange(rowPts);
            }

            if (_params.DrawWiring)
            {
                for (int ci = 0; ci < circuits.Count; ci++)
                {
                    Brush wb = (ci % 2 == 0) ? wire1 : wire2;
                    List<Point> pts = circuits[ci];
                    for (int i = 0; i < pts.Count - 1; i++)
                        DrawPreviewWire(pts[i], pts[i + 1], wb, _params.WireStyle);
                    if (_params.InsertSwitch && pts.Count > 0)
                        DrawPreviewWire(pts[pts.Count - 1], swPt, wb, _params.WireStyle);
                }
            }

            // Draw lamps + labels (đúng hình dáng Panel/Tuýp/Downlight/Highbay + Hộp Box V240 ở chế độ Shop Đèn)
            string fShape = (_params.Luminaire != null && !string.IsNullOrEmpty(_params.Luminaire.FixtureShape)) ? _params.Luminaire.FixtureShape : "PANEL";
            bool isShopPreview = (_params.LayoutMode == LightingLayoutMode.ShopDrawing);
            for (int ci = 0; ci < circuits.Count; ci++)
            {
                Brush lb = (ci % 2 == 0) ? wire1 : wire2;
                string tag = (_params.CircuitPrefix ?? "L") + (_params.StartCircuitIndex + ci);
                foreach (Point pt in circuits[ci])
                {
                    if (fShape == "DOWNLIGHT" || fShape == "HIGHBAY")
                    {
                        double rad = (fShape == "HIGHBAY") ? (lampSz * 0.55) : (lampSz * 0.42);
                        Ellipse el = new Ellipse { Width = rad * 2, Height = rad * 2, Fill = lampFill, Stroke = lampStroke, StrokeThickness = 1.6 };
                        Canvas.SetLeft(el, pt.X - rad);
                        Canvas.SetTop(el, pt.Y - rad);
                        PreviewCanvas.Children.Add(el);
                    }
                    else
                    {
                        double lw = (fShape == "TUBE") ? (lampSz * 1.55) : lampSz;
                        double lh = (fShape == "TUBE") ? (lampSz * 0.42) : lampSz;
                        Rectangle lr = new Rectangle { Width = lw, Height = lh, Fill = lampFill, Stroke = lampStroke, StrokeThickness = 1.6 };
                        Canvas.SetLeft(lr, pt.X - lw * 0.5);
                        Canvas.SetTop(lr, pt.Y - lh * 0.5);
                        PreviewCanvas.Children.Add(lr);
                        PreviewCanvas.Children.Add(new Line
                        {
                            X1 = pt.X - lw * 0.5, Y1 = pt.Y - lh * 0.5,
                            X2 = pt.X + lw * 0.5, Y2 = pt.Y + lh * 0.5,
                            Stroke = lampStroke, StrokeThickness = 1.1
                        });
                    }
                    if (isShopPreview)
                    {
                        Ellipse bx = new Ellipse { Width = 7, Height = 7, Stroke = wire1, StrokeThickness = 1.3 };
                        Canvas.SetLeft(bx, pt.X - 3.5);
                        Canvas.SetTop(bx, pt.Y - 3.5);
                        PreviewCanvas.Children.Add(bx);
                    }
                    if (_params.AddCircuitLabels) AddTxt(tag, pt.X + lampSz * 0.55 + 3, pt.Y - 7, lb, 9);
                }
            }

            if (_params.InsertSwitch)
            {
                Ellipse sw = new Ellipse { Width = 10, Height = 10, Fill = greenBr };
                Canvas.SetLeft(sw, swPt.X - 5);
                Canvas.SetTop(sw, swPt.Y - 5);
                PreviewCanvas.Children.Add(sw);
                AddTxt("CT", swPt.X - 6, swPt.Y + 6, greenBr, 9);
            }
        }

        private void DrawPreviewWire(Point a, Point b, Brush stroke, LightingWireStyle style)
        {
            if (style == LightingWireStyle.CurvedArc)
            {
                double mx = (a.X + b.X) * 0.5;
                double my = (a.Y + b.Y) * 0.5;
                double vx = b.X - a.X, vy = b.Y - a.Y;
                double len = Math.Sqrt(vx * vx + vy * vy);
                if (len < 2.0) return;
                double nx = -vy / len, ny = vx / len;
                Point ctrl = new Point(mx + nx * Math.Min(18.0, len * 0.16), my + ny * Math.Min(18.0, len * 0.16));

                PathFigure fig = new PathFigure { StartPoint = a };
                fig.Segments.Add(new QuadraticBezierSegment(ctrl, b, true));
                PathGeometry geom = new PathGeometry();
                geom.Figures.Add(fig);
                PreviewCanvas.Children.Add(new System.Windows.Shapes.Path { Data = geom, Stroke = stroke, StrokeThickness = 1.4 });
            }
            else
            {
                Point corner = new Point(b.X, a.Y);
                PreviewCanvas.Children.Add(new Line { X1 = a.X, Y1 = a.Y, X2 = corner.X, Y2 = corner.Y, Stroke = stroke, StrokeThickness = 1.4 });
                PreviewCanvas.Children.Add(new Line { X1 = corner.X, Y1 = corner.Y, X2 = b.X, Y2 = b.Y, Stroke = stroke, StrokeThickness = 1.4 });
            }
        }

        private void AddTxt(string text, double x, double y, Brush fg, double sz)
        {
            TextBlock tb = new TextBlock { Text = text, Foreground = fg, FontFamily = new FontFamily("Consolas"), FontSize = sz };
            Canvas.SetLeft(tb, x);
            Canvas.SetTop(tb, y);
            PreviewCanvas.Children.Add(tb);
        }
    }
}
