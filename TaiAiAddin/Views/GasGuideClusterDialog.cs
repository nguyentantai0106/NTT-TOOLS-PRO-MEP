using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TaiAiAddin.Views
{
    public enum GasGuideDialogAction
    {
        Cancel = 0,
        DrawGuide = 1,
        RouteAll = 2,
        ManualSelect = 3
    }

    public class GasGuideClusterDialog : Window
    {
        public GasGuideDialogAction SelectedAction { get; private set; }
        public string ClusterName { get; private set; }

        private TextBox _txtClusterName;

        public GasGuideClusterDialog(
            string suggestedClusterName,
            List<KeyValuePair<string, int>> existingClusters,
            bool pickNameOnly)
        {
            SelectedAction = GasGuideDialogAction.Cancel;
            ClusterName = string.IsNullOrWhiteSpace(suggestedClusterName) ? "CUM1" : suggestedClusterName.Trim();

            Title = pickNameOnly ? "Đổi Tên Cụm PL Mồi" : "Quản Lý PL Mồi & Vẽ Cụm Ống Gas VRV";
            Width = 440;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            Background = BrushFromHex("#12161F");
            Foreground = BrushFromHex("#F8FAFC");
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI, sans-serif");

            Border rootBorder = new Border();
            rootBorder.Background = BrushFromHex("#12161F");
            rootBorder.BorderBrush = BrushFromHex("#333D54");
            rootBorder.BorderThickness = new Thickness(1);
            rootBorder.Padding = new Thickness(16);

            StackPanel root = new StackPanel();

            // Header
            TextBlock tbTitle = new TextBlock();
            tbTitle.Text = pickNameOnly
                ? "🏷️ CHỌN / NHẬP TÊN CỤM PL MỒI MỚI"
                : "🚀 VẼ PL MỒI PHÂN CỤM & CHUYỂN ỐNG GAS";
            tbTitle.FontSize = 14;
            tbTitle.FontWeight = FontWeights.Bold;
            tbTitle.Foreground = BrushFromHex("#00E5FF");
            tbTitle.Margin = new Thickness(0, 0, 0, 4);
            root.Children.Add(tbTitle);

            TextBlock tbSub = new TextBlock();
            tbSub.Text = "Mỗi cụm tự tạo Layer riêng (MEP_HVAC_PL_MOI_<TÊN>) & gọi thẳng lệnh PLINE gốc AutoCAD. Vẽ xong gõ [VG] + Enter để nối toàn bản vẽ (hoặc quét chọn sẵn rồi gõ VG để nối nhanh).";
            tbSub.FontSize = 11;
            tbSub.Foreground = BrushFromHex("#94A3B8");
            tbSub.TextWrapping = TextWrapping.Wrap;
            tbSub.Margin = new Thickness(0, 0, 0, 12);
            root.Children.Add(tbSub);

            // Card nhập tên cụm
            Border cardInput = new Border();
            cardInput.Background = BrushFromHex("#1E2433");
            cardInput.BorderBrush = BrushFromHex("#333D54");
            cardInput.BorderThickness = new Thickness(1);
            cardInput.CornerRadius = new CornerRadius(8);
            cardInput.Padding = new Thickness(12);
            cardInput.Margin = new Thickness(0, 0, 0, 12);

            StackPanel cardPanel = new StackPanel();

            TextBlock lblName = new TextBlock();
            lblName.Text = "Tên cụm (VD: CUM1, CUM2, VRV1...):";
            lblName.FontSize = 11;
            lblName.FontWeight = FontWeights.SemiBold;
            lblName.Foreground = BrushFromHex("#F8FAFC");
            lblName.Margin = new Thickness(0, 0, 0, 6);
            cardPanel.Children.Add(lblName);

            _txtClusterName = new TextBox();
            _txtClusterName.Text = ClusterName;
            _txtClusterName.FontFamily = new FontFamily("Cascadia Code, Consolas, Segoe UI");
            _txtClusterName.FontSize = 13;
            _txtClusterName.FontWeight = FontWeights.Bold;
            _txtClusterName.Background = BrushFromHex("#12161F");
            _txtClusterName.Foreground = BrushFromHex("#00E5FF");
            _txtClusterName.CaretBrush = BrushFromHex("#00E5FF");
            _txtClusterName.BorderBrush = BrushFromHex("#333D54");
            _txtClusterName.BorderThickness = new Thickness(1);
            _txtClusterName.Padding = new Thickness(8, 6, 8, 6);
            _txtClusterName.Margin = new Thickness(0, 0, 0, 8);
            _txtClusterName.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    ConfirmAction(GasGuideDialogAction.DrawGuide);
                }
                else if (e.Key == Key.Escape)
                {
                    SelectedAction = GasGuideDialogAction.Cancel;
                    DialogResult = false;
                }
            };
            cardPanel.Children.Add(_txtClusterName);

            // Nút chọn nhanh CUM1..CUM5
            WrapPanel quickPills = new WrapPanel();
            quickPills.Margin = new Thickness(0, 0, 0, 4);
            string[] presets = new string[] { "CUM1", "CUM2", "CUM3", "CUM4", "CUM5", "CUM6" };
            for (int i = 0; i < presets.Length; i++)
            {
                string presetName = presets[i];
                Button pill = CreateStyledButton(presetName, "#2A3246", "#F8FAFC", "#333D54", 11, FontWeights.SemiBold);
                pill.Padding = new Thickness(10, 4, 10, 4);
                pill.Margin = new Thickness(0, 0, 6, 4);
                pill.Click += (s, e) =>
                {
                    _txtClusterName.Text = presetName;
                    _txtClusterName.Focus();
                    _txtClusterName.SelectAll();
                };
                quickPills.Children.Add(pill);
            }
            cardPanel.Children.Add(quickPills);

            // Hiển thị các cụm PL mồi hiện có trên bản vẽ
            if (existingClusters != null && existingClusters.Count > 0)
            {
                int totalPls = 0;
                List<string> items = new List<string>();
                for (int i = 0; i < existingClusters.Count; i++)
                {
                    totalPls += existingClusters[i].Value;
                    items.Add(string.Format("{0} ({1} PL)", existingClusters[i].Key, existingClusters[i].Value));
                }
                TextBlock tbExist = new TextBlock();
                tbExist.Text = string.Format("📌 Đang có trên bản vẽ ({0} cụm / {1} PL): {2}",
                    existingClusters.Count, totalPls, string.Join(" | ", items.ToArray()));
                tbExist.FontSize = 10.5;
                tbExist.Foreground = BrushFromHex("#00E676");
                tbExist.TextWrapping = TextWrapping.Wrap;
                tbExist.Margin = new Thickness(0, 6, 0, 0);
                cardPanel.Children.Add(tbExist);
            }
            else
            {
                TextBlock tbNone = new TextBlock();
                tbNone.Text = "Chưa có đường PL mồi nào (MEP_HVAC_PL_MOI_*) trên bản vẽ.";
                tbNone.FontSize = 10.5;
                tbNone.Foreground = BrushFromHex("#94A3B8");
                tbNone.Margin = new Thickness(0, 6, 0, 0);
                cardPanel.Children.Add(tbNone);
            }

            cardInput.Child = cardPanel;
            root.Children.Add(cardInput);

            // Các nút hành động
            Button btnDrawGuide = CreateStyledButton(
                pickNameOnly ? "✓ Xác Nhận & Tiếp Tục Vẽ PL Mồi" : "✏️ Vẽ Đường PL Mồi Cho Cụm Này",
                "#00E5FF", "#12161F", "#00E5FF", 12, FontWeights.Bold);
            btnDrawGuide.Padding = new Thickness(12, 9, 12, 9);
            btnDrawGuide.Margin = new Thickness(0, 0, 0, 8);
            btnDrawGuide.Click += (s, e) => ConfirmAction(GasGuideDialogAction.DrawGuide);
            root.Children.Add(btnDrawGuide);

            if (!pickNameOnly)
            {
                Button btnRouteAll = CreateStyledButton(
                    "🚀 Vẽ Ống Gas Toàn Bản Vẽ Theo PL Mồi (Lệnh VG)",
                    "#FF9100", "#12161F", "#FF9100", 12, FontWeights.Bold);
                btnRouteAll.Padding = new Thickness(12, 9, 12, 9);
                btnRouteAll.Margin = new Thickness(0, 0, 0, 8);
                btnRouteAll.Click += (s, e) => ConfirmAction(GasGuideDialogAction.RouteAll);
                root.Children.Add(btnRouteAll);

                Button btnManual = CreateStyledButton(
                    "🎯 Chọn Thủ Công Đường PL Có Sẵn (Cách Cũ)",
                    "#1E2433", "#F8FAFC", "#333D54", 11.5, FontWeights.SemiBold);
                btnManual.Padding = new Thickness(12, 8, 12, 8);
                btnManual.Margin = new Thickness(0, 0, 0, 8);
                btnManual.Click += (s, e) => ConfirmAction(GasGuideDialogAction.ManualSelect);
                root.Children.Add(btnManual);
            }

            Button btnCancel = CreateStyledButton("Hủy (ESC)", "#12161F", "#94A3B8", "#333D54", 11, FontWeights.Normal);
            btnCancel.Padding = new Thickness(10, 6, 10, 6);
            btnCancel.Click += (s, e) =>
            {
                SelectedAction = GasGuideDialogAction.Cancel;
                DialogResult = false;
            };
            root.Children.Add(btnCancel);

            rootBorder.Child = root;
            Content = rootBorder;

            Loaded += (s, e) =>
            {
                _txtClusterName.Focus();
                _txtClusterName.SelectAll();
            };
        }

        private void ConfirmAction(GasGuideDialogAction action)
        {
            ClusterName = string.IsNullOrWhiteSpace(_txtClusterName.Text) ? "CUM1" : _txtClusterName.Text.Trim();
            SelectedAction = action;
            DialogResult = true;
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            Color c = (Color)ColorConverter.ConvertFromString(hex);
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static Button CreateStyledButton(string text, string bgHex, string fgHex, string borderHex, double fontSize, FontWeight weight)
        {
            Button btn = new Button();
            btn.Content = text;
            btn.Background = BrushFromHex(bgHex);
            btn.Foreground = BrushFromHex(fgHex);
            btn.BorderBrush = BrushFromHex(borderHex);
            btn.BorderThickness = new Thickness(1);
            btn.FontSize = fontSize;
            btn.FontWeight = weight;
            btn.Cursor = Cursors.Hand;
            btn.HorizontalContentAlignment = HorizontalAlignment.Center;
            return btn;
        }
    }
}
