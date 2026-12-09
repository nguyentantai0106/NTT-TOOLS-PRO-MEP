using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.UI;
using TaiRevitAddin.Engines;
using WpfGrid = System.Windows.Controls.Grid;
using WpfColor = System.Windows.Media.Color;
using WpfTextBox = System.Windows.Controls.TextBox;
using WpfBinding = System.Windows.Data.Binding;

namespace TaiRevitAddin.UI
{
    /// <summary>
    /// Cửa sổ Thiết Kế Tủ Điện, Tính Toán Phụ Tải, Cân Pha Tự Động & Vẽ Sơ Đồ Nguyên Lý (SLD) vào Revit Drafting View!
    /// (Đồng bộ giao diện OLED Black Cyberpunk của NTT TOOLS).
    /// </summary>
    public class RevitSldDesignerWindow : Window
    {
        private readonly Func<Func<UIApplication, object>, Task<object>> _runOnRevitAsync;
        private readonly SldPanelSpec _panel;
        private readonly ObservableCollection<SldCircuitItem> _circuits;

        private WpfTextBox _txtPanelName, _txtSupplyFrom, _txtDemandFactor;
        private DataGrid _grid;
        private TextBlock _lblSummary;

        public RevitSldDesignerWindow(Func<Func<UIApplication, object>, Task<object>> runOnRevitAsync)
        {
            _runOnRevitAsync = runOnRevitAsync;
            _panel = RevitElectricalCalcAndSldEngine.CreateSamplePanel();
            _circuits = new ObservableCollection<SldCircuitItem>(_panel.Circuits);

            Title = "NTT TOOLS PRO MEP — Thiết Kế Tủ Điện, Cân Pha & Vẽ Sơ Đồ Nguyên Lý (SLD) Revit";
            Width = 1040;
            Height = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(WpfColor.FromRgb(8, 10, 15));
            Foreground = Brushes.White;
            FontFamily = new FontFamily("Segoe UI");

            BuildUi();
            Recalculate();
        }

        private void BuildUi()
        {
            var root = new WpfGrid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Panel inputs
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Circuits DataGrid
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Summary banner
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Action buttons

            // Header
            var head = new Border
            {
                Background = new LinearGradientBrush(WpfColor.FromRgb(230, 81, 0), WpfColor.FromRgb(146, 64, 14), 0),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var hs = new StackPanel();
            hs.Children.Add(new TextBlock { Text = "⚡ THIẾT KẾ TỦ ĐIỆN & VẼ SƠ ĐỒ NGUYÊN LÝ (SLD) — TCVN / IEC 60228", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
            hs.Children.Add(new TextBlock { Text = "Nhập danh sách phụ tải -> Tự tính dòng điện, chọn MCB/MCCB, chọn Cáp đồng, kiểm tra Sụt áp ΔU%, Cân pha L1/L2/L3 & vẽ thẳng vào Revit Drafting View!", FontSize = 11, Foreground = new SolidColorBrush(WpfColor.FromRgb(255, 224, 178)) });
            head.Child = hs;
            WpfGrid.SetRow(head, 0);
            root.Children.Add(head);

            // Top Panel Params
            var pBar = new WpfGrid { Margin = new Thickness(0, 0, 0, 10) };
            for (int i = 0; i < 6; i++) pBar.ColumnDefinitions.Add(new ColumnDefinition { Width = (i % 2 == 0) ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });

            _txtPanelName = MakeBox(_panel.PanelName);
            _txtSupplyFrom = MakeBox(_panel.SupplyFrom);
            _txtDemandFactor = MakeBox(_panel.DemandFactor.ToString(CultureInfo.InvariantCulture));

            AddLabelBox(pBar, 0, "Tên tủ điện:", _txtPanelName);
            AddLabelBox(pBar, 2, "Nguồn cấp từ:", _txtSupplyFrom);
            AddLabelBox(pBar, 4, "Hệ số đồng thời Kđt:", _txtDemandFactor);
            WpfGrid.SetRow(pBar, 1);
            root.Children.Add(pBar);

            // Circuits DataGrid
            _grid = new DataGrid
            {
                ItemsSource = _circuits,
                AutoGenerateColumns = false,
                CanUserAddRows = true,
                CanUserDeleteRows = true,
                Background = new SolidColorBrush(WpfColor.FromRgb(16, 20, 28)),
                RowBackground = new SolidColorBrush(WpfColor.FromRgb(22, 27, 38)),
                AlternatingRowBackground = new SolidColorBrush(WpfColor.FromRgb(28, 34, 48)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(55, 65, 81)),
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HorizontalGridLinesBrush = new SolidColorBrush(WpfColor.FromRgb(45, 55, 72)),
                RowHeight = 28
            };
            _grid.Columns.Add(new DataGridTextColumn { Header = "Mã lộ", Binding = new WpfBinding("Code"), Width = 58 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Tên phụ tải", Binding = new WpfBinding("Name"), Width = new DataGridLength(1.5, DataGridLengthUnitType.Star) });
            _grid.Columns.Add(new DataGridTextColumn { Header = "P (kW)", Binding = new WpfBinding("PowerKw"), Width = 62 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Cosφ", Binding = new WpfBinding("CosPhi"), Width = 56 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Pha (1/3)", Binding = new WpfBinding("Phases"), Width = 66 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Dài L(m)", Binding = new WpfBinding("LengthM"), Width = 66 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Cân Pha", Binding = new WpfBinding("AssignedPhase"), Width = 64, IsReadOnly = true });
            _grid.Columns.Add(new DataGridTextColumn { Header = "I (A)", Binding = new WpfBinding("CurrentA"), Width = 58, IsReadOnly = true });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Aptomat (Tự chọn)", Binding = new WpfBinding("BreakerSpec"), Width = 140, IsReadOnly = true });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Cáp điện (Tự chọn)", Binding = new WpfBinding("CableSpec"), Width = 165, IsReadOnly = true });
            _grid.Columns.Add(new DataGridTextColumn { Header = "ΔU (%)", Binding = new WpfBinding("VoltageDropPct"), Width = 62, IsReadOnly = true });

            WpfGrid.SetRow(_grid, 2);
            root.Children.Add(_grid);

            // Summary Banner
            var sumBorder = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromRgb(18, 28, 38)),
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(0, 229, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 10, 0, 10)
            };
            _lblSummary = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(WpfColor.FromRgb(0, 229, 255)), TextWrapping = TextWrapping.Wrap };
            sumBorder.Child = _lblSummary;
            WpfGrid.SetRow(sumBorder, 3);
            root.Children.Add(sumBorder);

            // Footer Buttons
            var btnBar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            btnBar.Children.Add(MakeBtn("➕ Thêm Mạch Nhánh", WpfColor.FromRgb(55, 65, 81), Colors.White, (s, e) =>
            {
                _circuits.Add(new SldCircuitItem { Code = $"L{_circuits.Count + 1}", Name = "Phụ tải mới", PowerKw = 1.5, CosPhi = 0.85, Phases = 1, LengthM = 20 });
                Recalculate();
            }));
            btnBar.Children.Add(MakeBtn("⚡ Tính Toán & Cân Pha L1/L2/L3", WpfColor.FromRgb(0, 229, 255), Colors.Black, (s, e) => Recalculate()));
            btnBar.Children.Add(MakeBtn("📐 VẼ SLD VÀO REVIT DRAFTING VIEW", WpfColor.FromRgb(230, 81, 0), Colors.White, async (s, e) =>
            {
                Recalculate();
                if (_runOnRevitAsync == null) return;
                object res = await _runOnRevitAsync(ui => RevitElectricalCalcAndSldEngine.DrawSldInDraftingView(ui.ActiveUIDocument, _panel));
                MessageBox.Show(res?.ToString() ?? "Hoàn thành!", "NTT REVIT AI — SLD", MessageBoxButton.OK, MessageBoxImage.Information);
            }));
            btnBar.Children.Add(MakeBtn("Đóng", WpfColor.FromRgb(107, 114, 128), Colors.White, (s, e) => Close()));
            WpfGrid.SetRow(btnBar, 4);
            root.Children.Add(btnBar);

            Content = root;
        }

        private void Recalculate()
        {
            _panel.PanelName = string.IsNullOrWhiteSpace(_txtPanelName.Text) ? "DB-T1" : _txtPanelName.Text.Trim();
            _panel.SupplyFrom = string.IsNullOrWhiteSpace(_txtSupplyFrom.Text) ? "MSB" : _txtSupplyFrom.Text.Trim();
            if (double.TryParse(_txtDemandFactor.Text.Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out double kdt) && kdt > 0.1 && kdt <= 1.0)
                _panel.DemandFactor = kdt;

            _panel.Circuits = _circuits.ToList();
            RevitElectricalCalcAndSldEngine.CalculateAndBalance(_panel);

            _grid.Items.Refresh();
            _lblSummary.Text = $"TỔNG HỢP TỦ {_panel.PanelName}:  P_đặt = {_panel.TotalInstalledKw} kW  |  P_tt = {_panel.TotalDemandKw} kW  |  I_tt = {_panel.TotalCurrentA} A  |  AT Tổng: {_panel.MainBreaker}  |  Cáp Tổng: {_panel.MainCable}\n" +
                               $"CÂN PHA TỰ ĐỘNG:  L1 = {_panel.PhaseL1Kw} kW  •  L2 = {_panel.PhaseL2Kw} kW  •  L3 = {_panel.PhaseL3Kw} kW  (Độ lệch pha: {_panel.UnbalancePct}%)";
        }

        private void AddLabelBox(WpfGrid g, int col, string label, WpfTextBox box)
        {
            var tb = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(col == 0 ? 0 : 12, 0, 6, 0), Foreground = new SolidColorBrush(WpfColor.FromRgb(180, 190, 205)) };
            WpfGrid.SetColumn(tb, col);
            WpfGrid.SetColumn(box, col + 1);
            g.Children.Add(tb);
            g.Children.Add(box);
        }

        private WpfTextBox MakeBox(string val) => new WpfTextBox
        {
            Text = val,
            Height = 28,
            Padding = new Thickness(6, 3, 6, 3),
            Background = new SolidColorBrush(WpfColor.FromRgb(22, 27, 38)),
            Foreground = new SolidColorBrush(WpfColor.FromRgb(0, 229, 255)),
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(55, 65, 81)),
            VerticalContentAlignment = VerticalAlignment.Center
        };

        private Button MakeBtn(string text, WpfColor bg, WpfColor fg, RoutedEventHandler onClick)
        {
            var b = new Button
            {
                Content = text,
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(6, 0, 0, 0),
                Background = new SolidColorBrush(bg),
                Foreground = new SolidColorBrush(fg),
                FontWeight = FontWeights.Bold,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            b.Click += onClick;
            return b;
        }
    }
}
