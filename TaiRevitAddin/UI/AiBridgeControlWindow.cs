using System;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaiRevitAddin.Host;
using TaiRevitAddin.Services;
using WpfGrid = System.Windows.Controls.Grid;
using WpfColor = System.Windows.Media.Color;
using WpfBinding = System.Windows.Data.Binding;

namespace TaiRevitAddin.UI
{
    public class AiBridgeControlWindow : Window
    {
        private readonly UIApplication _uiApp;
        private readonly TextBlock _lblStatusBadge;
        private readonly Border _badgeBorder;
        private readonly TextBlock _lblMeta;
        private readonly Button _btnToggle;
        private readonly DataGrid _logGrid;

        public AiBridgeControlWindow(UIApplication uiApp)
        {
            _uiApp = uiApp;
            Title = "NTT REVIT AI - Trạm Điều Khiển AI Bridge & Hot-Reload (Port 5006)";
            Width = 860;
            Height = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(WpfColor.FromRgb(18, 22, 30));
            Foreground = Brushes.White;
            FontFamily = new FontFamily("Segoe UI");

            var root = new WpfGrid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new Border
            {
                Background = new LinearGradientBrush(WpfColor.FromRgb(13, 148, 136), WpfColor.FromRgb(17, 94, 89), 0),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, 12, 16, 12),
                Margin = new Thickness(0, 0, 0, 12)
            };
            var hGrid = new WpfGrid();
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hStack = new StackPanel();
            hStack.Children.Add(new TextBlock
            {
                Text = "NTT REVIT AI BRIDGE — HOT-RELOAD EDITION",
                FontSize = 15.5,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            });
            _lblMeta = new TextBlock
            {
                FontSize = 11.5,
                Foreground = new SolidColorBrush(WpfColor.FromRgb(204, 251, 241)),
                Margin = new Thickness(0, 4, 0, 0)
            };
            hStack.Children.Add(_lblMeta);
            hGrid.Children.Add(hStack);

            _badgeBorder = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 6, 12, 6),
                VerticalAlignment = VerticalAlignment.Center
            };
            _lblStatusBadge = new TextBlock { FontWeight = FontWeights.Bold, FontSize = 12, Foreground = Brushes.White };
            _badgeBorder.Child = _lblStatusBadge;
            WpfGrid.SetColumn(_badgeBorder, 1);
            hGrid.Children.Add(_badgeBorder);
            header.Child = hGrid;
            WpfGrid.SetRow(header, 0);
            root.Children.Add(header);

            var ctrlBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            ctrlBar.Children.Add(MakeBtn("⚡ Hot Reload Ngay (Không Tắt Revit)", WpfColor.FromRgb(217, 119, 6), OnHotReloadClick));
            _btnToggle = MakeBtn("Tạm Khóa AI Bridge", WpfColor.FromRgb(220, 38, 38), OnToggleClick);
            ctrlBar.Children.Add(_btnToggle);
            ctrlBar.Children.Add(MakeBtn("Xuất BOQ Dự Án Ra Excel (CSV)", WpfColor.FromRgb(14, 116, 144), OnQuickBoqClick));
            ctrlBar.Children.Add(MakeBtn("Làm Mới Nhật Ký", WpfColor.FromRgb(55, 65, 81), (s, e) => RefreshState()));
            WpfGrid.SetRow(ctrlBar, 1);
            root.Children.Add(ctrlBar);

            _logGrid = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                Background = new SolidColorBrush(WpfColor.FromRgb(27, 32, 43)),
                RowBackground = new SolidColorBrush(WpfColor.FromRgb(32, 38, 51)),
                AlternatingRowBackground = new SolidColorBrush(WpfColor.FromRgb(38, 45, 60)),
                Foreground = Brushes.White,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HorizontalGridLinesBrush = new SolidColorBrush(WpfColor.FromRgb(55, 65, 81)),
                RowHeight = 26
            };
            _logGrid.Columns.Add(new DataGridTextColumn { Header = "Giờ", Binding = new WpfBinding("Time"), Width = new DataGridLength(75) });
            _logGrid.Columns.Add(new DataGridTextColumn { Header = "Lệnh AI (Action)", Binding = new WpfBinding("Action"), Width = new DataGridLength(170) });
            _logGrid.Columns.Add(new DataGridTextColumn { Header = "Trạng Thái", Binding = new WpfBinding("Status"), Width = new DataGridLength(90) });
            _logGrid.Columns.Add(new DataGridTextColumn { Header = "Chi Tiết", Binding = new WpfBinding("Detail"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            WpfGrid.SetRow(_logGrid, 2);
            root.Children.Add(_logGrid);

            var footer = new TextBlock
            {
                Text = "MCP Server: ntt-revit-bridge | Endpoint: http://127.0.0.1:5006 | Hỗ trợ Hot-Reload nóng TaiRevitCore.dll (0s restart)",
                FontSize = 11,
                Foreground = new SolidColorBrush(WpfColor.FromRgb(156, 163, 175)),
                Margin = new Thickness(0, 8, 0, 0)
            };
            WpfGrid.SetRow(footer, 3);
            root.Children.Add(footer);

            Content = root;
            RefreshState();
        }

        private Button MakeBtn(string text, WpfColor bg, RoutedEventHandler onClick)
        {
            var b = new Button
            {
                Content = text,
                Padding = new Thickness(14, 7, 14, 7),
                Margin = new Thickness(0, 0, 8, 4),
                Background = new SolidColorBrush(bg),
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            b.Click += onClick;
            return b;
        }

        private void RefreshState()
        {
            var srv = RevitMcpBridgeServer.Instance;
            var hr = HotReloadManager.Instance;
            Document doc = _uiApp?.ActiveUIDocument?.Document;
            bool active = srv.IsRunning && srv.IsAuthorized;
            _badgeBorder.Background = new SolidColorBrush(active ? WpfColor.FromRgb(16, 185, 129) : WpfColor.FromRgb(239, 68, 68));
            _lblStatusBadge.Text = active ? $"● ONLINE — PORT {srv.Port}" : "● ĐANG KHÓA";
            _btnToggle.Content = active ? "Khóa / Tắt Quyền AI Bridge" : "Mở Khóa / Bật Quyền AI Bridge";
            _btnToggle.Background = new SolidColorBrush(active ? WpfColor.FromRgb(220, 38, 38) : WpfColor.FromRgb(16, 185, 129));
            _lblMeta.Text = $"Dự án: {doc?.Title ?? "N/A"} | Hot-Reload: #{hr.ReloadCount} ({hr.LastLoadedTime}) | Lệnh AI: {srv.CommandsProcessed}";
            _logGrid.ItemsSource = null;
            _logGrid.ItemsSource = srv.GetRecentLogs();
        }

        private void OnHotReloadClick(object sender, RoutedEventArgs e)
        {
            HotReloadManager.Instance.Reload(out string msg);
            RefreshState();
            MessageBox.Show(msg, "NTT REVIT AI - Hot Reload", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void OnToggleClick(object sender, RoutedEventArgs e)
        {
            var srv = RevitMcpBridgeServer.Instance;
            if (!srv.IsRunning) srv.Start();
            srv.SetAuthorized(!srv.IsAuthorized, "Người dùng bấm trên Bảng Điều Khiển");
            RefreshState();
        }

        private void OnQuickBoqClick(object sender, RoutedEventArgs e)
        {
            if (_uiApp?.ActiveUIDocument?.Document == null) return;
            string json = HotReloadManager.Instance.ExecuteActionJson(_uiApp, "export_boq", "{}");
            using var outDoc = JsonDocument.Parse(json);
            if (outDoc.RootElement.TryGetProperty("output_csv", out var pCsv))
            {
                int total = outDoc.RootElement.GetProperty("total_elements_scanned").GetInt32();
                MessageBox.Show($"Đã bóc tách {total} đối tượng MEP và xuất file BOQ chuẩn Excel:\n{pCsv.GetString()}", "NTT REVIT AI - BOQ", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            RefreshState();
        }
    }
}
