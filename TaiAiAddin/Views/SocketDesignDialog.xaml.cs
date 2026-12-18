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
    public partial class SocketDesignDialog : Window
    {
        private SocketDesignParams _params;
        private SocketCalcResult _lastCalc;
        private bool _updating;

        public SocketDesignDialog()
        {
            _updating = true;
            _params = new SocketDesignParams();
            InitializeComponent();
            InitializeData();
            _updating = false;
            RecalculateAndRefresh();
        }

        private void InitializeData()
        {
            List<SocketSpec> specs = SocketCatalog.GetSockets();
            CboSocketType.ItemsSource = specs;
            CboSocketType.SelectedIndex = 0;
            _params.SelectedSocket = specs[0];
            ApplySpecDefaults(specs[0]);
        }

        private void ApplySpecDefaults(SocketSpec spec)
        {
            if (spec == null) return;
            _updating = true;
            TxtElevMm.Text = spec.DefaultElevMm.ToString("0", CultureInfo.InvariantCulture);
            TxtPrefix.Text = spec.DefaultPrefix;
            TxtMaxPerCir.Text = spec.MaxPerCircuit.ToString(CultureInfo.InvariantCulture);
            for (int i = 0; i < CboRatedA.Items.Count; i++)
            {
                ComboBoxItem item = CboRatedA.Items[i] as ComboBoxItem;
                if (item != null && string.Equals(item.Content as string, spec.RatedCurrentA.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
                {
                    CboRatedA.SelectedIndex = i;
                    break;
                }
            }
            if (CboRatedA.SelectedIndex < 0) CboRatedA.SelectedIndex = 0;
            _params.CustomBlockName = "";
            _updating = false;
        }

        private void CboSocketType_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_updating || _params == null) return;
            SocketSpec spec = CboSocketType.SelectedItem as SocketSpec;
            if (spec != null)
            {
                _params.SelectedSocket = spec;
                ApplySpecDefaults(spec);
            }
            ReadInputsFromUi();
            RecalculateAndRefresh();
        }

        private void Input_Changed(object sender, RoutedEventArgs e)
        {
            if (_updating || _params == null || !IsLoaded) return;
            ReadInputsFromUi();
            RecalculateAndRefresh();
        }

        private void ReadInputsFromUi()
        {
            if (_params == null) return;
            if (CboSocketType != null && CboSocketType.SelectedItem is SocketSpec)
                _params.SelectedSocket = (SocketSpec)CboSocketType.SelectedItem;

            double v; int iv;
            if (TxtElevMm != null && double.TryParse((TxtElevMm.Text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v))
                _params.InstallElevMm = v;
            if (TxtCeilingMm != null && double.TryParse((TxtCeilingMm.Text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v) && v >= 1800)
                _params.CeilingHeightMm = v;
            if (TxtWallStep != null && double.TryParse((TxtWallStep.Text ?? "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v) && v >= 500)
                _params.WallSpacingMm = v;
            if (TxtGridCols != null && int.TryParse((TxtGridCols.Text ?? "").Trim(), out iv) && iv >= 1 && iv <= 20)
                _params.FloorGridCols = iv;
            if (TxtGridRows != null && int.TryParse((TxtGridRows.Text ?? "").Trim(), out iv) && iv >= 1 && iv <= 20)
                _params.FloorGridRows = iv;
            if (TxtMaxPerCir != null && int.TryParse((TxtMaxPerCir.Text ?? "").Trim(), out iv) && iv >= 1 && iv <= 30)
                _params.MaxSocketsPerCircuit = iv;
            if (TxtPrefix != null && !string.IsNullOrEmpty(TxtPrefix.Text))
                _params.CircuitPrefix = TxtPrefix.Text.Trim();

            if (CboRatedA != null && CboRatedA.SelectedItem is ComboBoxItem)
            {
                ComboBoxItem cbi = (ComboBoxItem)CboRatedA.SelectedItem;
                if (int.TryParse(cbi.Content as string, out iv)) _params.CustomRatedCurrentA = iv;
            }

            if (RadModePick != null && RadModePick.IsChecked == true) _params.PlacementMode = SocketPlacementMode.PickPoints;
            else if (RadModeWall != null && RadModeWall.IsChecked == true) _params.PlacementMode = SocketPlacementMode.AlongWallSpacing;
            else _params.PlacementMode = SocketPlacementMode.RoomPerimeterOrFloorGrid;

            if (CboRoutePlane != null)
            {
                if (CboRoutePlane.SelectedIndex == 1) _params.RoutingPlane = SocketRoutingPlane.UnderFloor;
                else if (CboRoutePlane.SelectedIndex == 2) _params.RoutingPlane = SocketRoutingPlane.CeilingDrop;
                else _params.RoutingPlane = SocketRoutingPlane.AutoByCategory;
            }
            if (CboWireStyle != null)
                _params.WireStyle = (CboWireStyle.SelectedIndex == 1) ? SocketWireStyle.Orthogonal : SocketWireStyle.CurvedArc;

            if (ChkDrawWiring != null) _params.DrawWiring = ChkDrawWiring.IsChecked == true;
            if (ChkWireTicks != null) _params.AddWireTicks = ChkWireTicks.IsChecked == true;
            if (ChkShopDim != null) _params.AddShopDimensions = ChkShopDim.IsChecked == true;
            if (ChkLabels != null) _params.AddCircuitLabels = ChkLabels.IsChecked == true;
        }

        private void RecalculateAndRefresh()
        {
            _lastCalc = SocketDesignService.CalculateSocketSystem(_params, 0);
            SocketSpec spec = _params.SelectedSocket ?? SocketCatalog.GetSockets()[0];

            string blkTxt = !string.IsNullOrEmpty(_params.CustomBlockName)
                ? ("Block mẫu CAD: " + _params.CustomBlockName)
                : ("Block DWG: " + spec.DwgFileName);
            TxtBlockMeta.Text = string.Format("{0}  •  {1} dây ({2})", blkTxt, spec.WireCount, spec.Phases == 3 ? "3P 380V" : (spec.Phases == 1 ? "1P 220V" : "Điện nhẹ"));

            TxtPillProtection.Text = _lastCalc.ProtectionText;
            TxtPillWire.Text = string.Format("{0} ({1} dây)", _lastCalc.WireSpecText, _lastCalc.WireCount);
            TxtPillPower.Text = string.Format("Dự kiến {0} ổ • {1:0.00} kW ({2} mạch)",
                _lastCalc.EstimatedSocketCount, _lastCalc.DemandPowerW / 1000.0, _lastCalc.CircuitCount);
            string planeTxt = _lastCalc.EffectiveUnderFloor
                ? string.Format("Âm sàn ({0:0}mm)", _lastCalc.EffectiveConduitElMm)
                : string.Format("Đi trần (+{0:0}mm)", _lastCalc.EffectiveConduitElMm);
            TxtPillRoute.Text = string.Format("Ống {0} • {1}", _lastCalc.ConduitSpecText, planeTxt);

            TxtCanvasBadge.Text = string.Format("EL +{0:0}mm • {1}", _params.InstallElevMm, planeTxt);
            TxtDetail1.Text = string.Format("• Dự kiến {0} ổ ({1} mạch) | Ptt = {2:0.00} kW (Ks={3:0.00}) | I_mạch = {4:0.1}A",
                _lastCalc.EstimatedSocketCount, _lastCalc.CircuitCount, _lastCalc.DemandPowerW / 1000.0, _lastCalc.DiversityFactorKs, _lastCalc.CircuitCurrentA);
            TxtDetail2.Text = string.Format("• Bảo vệ: {0} | Dây: {1} | Ống: {2}",
                _lastCalc.ProtectionText, _lastCalc.WireSpecText, _lastCalc.ConduitSpecText);

            if (BtnShopSocket != null)
            {
                BtnShopSocket.Content = string.Format("⚡ SHOP Ổ CẮM ĐẦY ĐỦ (ỐNG {0} + CO 90° + AUTO DIM) [Enter]", _lastCalc.ConduitSpecText);
            }

            DrawPreview();
        }

        private void BtnPickBlock_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            using (EditorUserInteraction ui = doc.Editor.StartUserInteraction(this))
            {
                string picked = SocketDesignService.PickExistingSocketBlock(doc);
                if (!string.IsNullOrEmpty(picked))
                {
                    _params.CustomBlockName = picked;
                    TxtStatusMsg.Text = string.Format("✓ Đã chọn Block ổ cắm mẫu trên CAD: '{0}'.", picked);
                    RecalculateAndRefresh();
                }
            }
        }

        private void BtnPickPoly_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try
            {
                using (EditorUserInteraction ui = doc.Editor.StartUserInteraction(this))
                {
                    Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                    if (SocketDesignService.PickRoomPolylineFromCad(doc, _params))
                    {
                        _updating = true;
                        RadModeRoom.IsChecked = true;
                        _updating = false;
                        ReadInputsFromUi();
                        TxtStatusMsg.Text = string.Format("✓ Đã quét Polyline phòng ({0:0}×{1:0}mm). Bấm Thiết Kế hoặc Shop Ổ Cắm để đặt!", _params.LengthMm, _params.WidthMm);
                        RecalculateAndRefresh();
                    }
                    else
                    {
                        TxtStatusMsg.Text = "⚠ Chưa chọn Polyline bao phòng (cần chọn Polyline khép kín ≥ 3 đỉnh).";
                    }
                }
            }
            catch (Exception ex)
            {
                TxtStatusMsg.Text = "Lỗi quét Polyline: " + ex.Message;
                MessageBox.Show("Lỗi quét Polyline:\n" + ex.Message, "NTT TOOLS", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnPickRect_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try
            {
                using (EditorUserInteraction ui = doc.Editor.StartUserInteraction(this))
                {
                    Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                    if (SocketDesignService.PickRoomRectFromCad(doc, _params))
                    {
                        _updating = true;
                        RadModeRoom.IsChecked = true;
                        _updating = false;
                        ReadInputsFromUi();
                        TxtStatusMsg.Text = string.Format("✓ Đã chọn khung phòng ({0:0}×{1:0}mm). Bấm Thiết Kế hoặc Shop Ổ Cắm để đặt!", _params.LengthMm, _params.WidthMm);
                        RecalculateAndRefresh();
                    }
                    else
                    {
                        TxtStatusMsg.Text = "⚠ Đã hủy chọn 2 góc chữ nhật.";
                    }
                }
            }
            catch (Exception ex)
            {
                TxtStatusMsg.Text = "Lỗi pick 2 góc: " + ex.Message;
                MessageBox.Show("Lỗi chọn 2 góc chữ nhật:\n" + ex.Message, "NTT TOOLS", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnExportBoq_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try
            {
                using (EditorUserInteraction ui = doc.Editor.StartUserInteraction(this))
                {
                    Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                    SocketDesignService.ExecuteExportSocketBoqTable(doc);
                    TxtStatusMsg.Text = "✓ Đã xuất Bảng Thống Kê Ổ Cắm (AcDb Table) vào CAD!";
                }
            }
            catch (Exception ex)
            {
                TxtStatusMsg.Text = "Lỗi xuất bảng BOQ: " + ex.Message;
                MessageBox.Show("Lỗi xuất Bảng Thống Kê Ổ Cắm:\n" + ex.Message, "NTT TOOLS", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnPushSld_Click(object sender, RoutedEventArgs e)
        {
            ReadInputsFromUi();
            RecalculateAndRefresh();
            string msg = SocketDesignService.PushSocketCircuitsToSld(_params, _lastCalc);
            TxtStatusMsg.Text = "✓ " + msg;
            MessageBox.Show(msg, "Đồng bộ Tủ Điện SLD — NTT TOOLS", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnDesignConcept_Click(object sender, RoutedEventArgs e)
        {
            ReadInputsFromUi();
            _params.LayoutMode = SocketLayoutMode.Concept;
            ExecutePlacementFromDialog("Thiết Kế Concept");
        }

        private void BtnShopSocket_Click(object sender, RoutedEventArgs e)
        {
            ReadInputsFromUi();
            _params.LayoutMode = SocketLayoutMode.ShopDrawing;
            ExecutePlacementFromDialog("Shop Ổ Cắm");
        }

        private void ExecutePlacementFromDialog(string modeLabel)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try
            {
                using (EditorUserInteraction ui = doc.Editor.StartUserInteraction(this))
                {
                    Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                    int placed = SocketDesignService.ExecutePlaceSocketsInCad(doc, _params);
                    if (placed > 0)
                    {
                        TxtStatusMsg.Text = string.Format("✓ [{0}] Đã bố trí {1} ổ cắm vào CAD! Có thể tiếp tục chọn vị trí kế tiếp.", modeLabel, placed);
                        _params.HasCadRoom = false;
                    }
                    else
                    {
                        TxtStatusMsg.Text = "⚠ Chưa có ổ cắm nào được đặt (hủy lệnh hoặc khoảng cách đoạn tường quá ngắn).";
                    }
                }
            }
            catch (Exception ex)
            {
                TxtStatusMsg.Text = "Lỗi bố trí ổ cắm: " + ex.Message;
                MessageBox.Show("Lỗi bố trí Ổ cắm:\n" + ex.Message, "NTT TOOLS", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e) { DialogResult = false; Close(); }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { DialogResult = false; Close(); e.Handled = true; }
            else if (e.Key == Key.Enter && !(Keyboard.FocusedElement is TextBox))
            {
                BtnShopSocket_Click(null, null);
                e.Handled = true;
            }
        }

        private void PreviewCanvas_SizeChanged(object sender, SizeChangedEventArgs e) { DrawPreview(); }

        private void DrawPreview()
        {
            if (PreviewCanvas == null || _lastCalc == null) return;
            PreviewCanvas.Children.Clear();
            double cw = PreviewCanvas.ActualWidth;
            double ch = PreviewCanvas.ActualHeight;
            if (cw < 80 || ch < 80) return;

            SocketSpec spec = _params.SelectedSocket ?? SocketCatalog.GetSockets()[0];
            double padX = 44.0, padY = 38.0;
            double rw = Math.Max(100.0, cw - padX * 2);
            double rh = Math.Max(100.0, ch - padY * 2);
            double rx = (cw - rw) * 0.5;
            double ry = (ch - rh) * 0.5;

            SolidColorBrush wallBr = new SolidColorBrush(Color.FromRgb(120, 140, 165));
            SolidColorBrush cyanBr = new SolidColorBrush(Color.FromRgb(0, 229, 255));
            SolidColorBrush amberBr = new SolidColorBrush(Color.FromRgb(255, 183, 77));
            SolidColorBrush redBr = new SolidColorBrush(Color.FromRgb(255, 92, 92));
            SolidColorBrush greenBr = new SolidColorBrush(Color.FromRgb(0, 230, 118));
            SolidColorBrush symBr = (spec.Phases == 3) ? redBr : (spec.Category == SocketCategory.FcuPower ? greenBr : amberBr);

            Rectangle room = new Rectangle { Width = rw, Height = rh, Stroke = wallBr, StrokeThickness = 2.0 };
            Canvas.SetLeft(room, rx); Canvas.SetTop(room, ry);
            PreviewCanvas.Children.Add(room);

            List<Point> pts = new List<Point>();
            if (spec.Category == SocketCategory.FloorBox || spec.Category == SocketCategory.FcuPower)
            {
                int cols = Math.Max(1, _params.FloorGridCols);
                int rows = Math.Max(1, _params.FloorGridRows);
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < cols; c++)
                        pts.Add(new Point(rx + (c + 0.5) * (rw / cols), ry + (r + 0.5) * (rh / rows)));
            }
            else
            {
                int topCnt = Math.Max(2, Math.Min(4, _lastCalc.EstimatedSocketCount));
                for (int i = 0; i < topCnt; i++)
                    pts.Add(new Point(rx + (i + 0.5) * (rw / topCnt), ry));
                if (_lastCalc.EstimatedSocketCount > topCnt)
                {
                    pts.Add(new Point(rx, ry + rh * 0.35));
                    pts.Add(new Point(rx, ry + rh * 0.72));
                }
            }

            // Vẽ dây nối + gạch chéo số dây /// theo quy chuẩn vĩnh viễn
            if (_params.DrawWiring && pts.Count >= 2)
            {
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    Point a = pts[i], b = pts[i + 1];
                    PreviewCanvas.Children.Add(new Line { X1 = a.X, Y1 = a.Y + 12, X2 = b.X, Y2 = b.Y + 12, Stroke = cyanBr, StrokeThickness = 1.5 });
                    if (_params.AddWireTicks && spec.WireCount >= 2)
                    {
                        double mx = (a.X + b.X) * 0.5, my = (a.Y + b.Y) * 0.5 + 12;
                        for (int k = 0; k < Math.Min(5, spec.WireCount); k++)
                        {
                            double ox = mx + (k - (spec.WireCount - 1) * 0.5) * 4.5;
                            PreviewCanvas.Children.Add(new Line { X1 = ox - 3, Y1 = my + 5, X2 = ox + 3, Y2 = my - 5, Stroke = cyanBr, StrokeThickness = 1.2 });
                        }
                    }
                }
            }

            // Vẽ ký hiệu ổ cắm đúng chuẩn vĩnh viễn (nửa vòng tròn áp tường + 1/2/3 vạch + vạch ngang tiếp địa / [FCU] / Âm sàn)
            for (int i = 0; i < pts.Count; i++)
            {
                Point p = pts[i];
                if (spec.Category == SocketCategory.FloorBox)
                {
                    Rectangle fb = new Rectangle { Width = 20, Height = 20, Stroke = amberBr, StrokeThickness = 1.6, Fill = new SolidColorBrush(Color.FromRgb(42, 34, 12)) };
                    Canvas.SetLeft(fb, p.X - 10); Canvas.SetTop(fb, p.Y - 10);
                    PreviewCanvas.Children.Add(fb);
                    PreviewCanvas.Children.Add(new Line { X1 = p.X - 10, Y1 = p.Y - 10, X2 = p.X + 10, Y2 = p.Y + 10, Stroke = amberBr, StrokeThickness = 1 });
                }
                else if (spec.Category == SocketCategory.FcuPower)
                {
                    Rectangle fr = new Rectangle { Width = 28, Height = 18, Stroke = greenBr, StrokeThickness = 1.6, Fill = new SolidColorBrush(Color.FromRgb(12, 38, 24)) };
                    Canvas.SetLeft(fr, p.X - 14); Canvas.SetTop(fr, p.Y - 9);
                    PreviewCanvas.Children.Add(fr);
                    AddTxt("FCU", p.X - 10, p.Y - 6, greenBr, 8.5);
                }
                else
                {
                    // Nửa vòng tròn áp tường + vạch ngang tiếp địa + số vạch (1 đơn, 2 đôi, 3 cho 3 pha)
                    PathFigure fig = new PathFigure { StartPoint = new Point(p.X - 9, p.Y) };
                    fig.Segments.Add(new ArcSegment(new Point(p.X + 9, p.Y), new Size(9, 9), 0, false, SweepDirection.Counterclockwise, true));
                    PathGeometry pg = new PathGeometry(); pg.Figures.Add(fig);
                    PreviewCanvas.Children.Add(new Path { Data = pg, Stroke = symBr, StrokeThickness = 1.8 });

                    if (spec.Phases > 0)
                        PreviewCanvas.Children.Add(new Line { X1 = p.X - 8, Y1 = p.Y + 9, X2 = p.X + 8, Y2 = p.Y + 9, Stroke = symBr, StrokeThickness = 1.4 });

                    int pins = (spec.Phases == 3) ? 3 : (spec.Code.Contains("DOI") || spec.Code.Contains("USB") ? 2 : 1);
                    for (int k = 0; k < pins; k++)
                    {
                        double ox = p.X + (k - (pins - 1) * 0.5) * 5.0;
                        PreviewCanvas.Children.Add(new Line { X1 = ox, Y1 = p.Y + 9, X2 = ox, Y2 = p.Y + 17, Stroke = symBr, StrokeThickness = 1.5 });
                    }
                }

                if (_params.AddCircuitLabels)
                {
                    string tag = (string.IsNullOrEmpty(_params.CircuitPrefix) ? spec.DefaultPrefix : _params.CircuitPrefix) + _params.StartCircuitIndex;
                    AddTxt(tag, p.X + 12, p.Y + 12, symBr, 9.0);
                }
            }
        }

        private void AddTxt(string text, double x, double y, Brush fg, double sz)
        {
            TextBlock tb = new TextBlock { Text = text, Foreground = fg, FontFamily = new FontFamily("Consolas"), FontSize = sz, FontWeight = FontWeights.Bold };
            Canvas.SetLeft(tb, x); Canvas.SetTop(tb, y);
            PreviewCanvas.Children.Add(tb);
        }
    }
}
