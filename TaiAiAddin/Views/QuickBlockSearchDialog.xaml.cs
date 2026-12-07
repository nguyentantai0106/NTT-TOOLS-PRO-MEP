using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.AutoCAD.ApplicationServices;
using TaiAiAddin.Models;
using TaiAiAddin.Services;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace TaiAiAddin.Views
{
    public partial class QuickBlockSearchDialog : Window
    {
        private string _activeCategory = "ELEC";
        private string _activeSubCategory = "Ống điện";
        private List<QuickBlockItem> _allLibItems = new List<QuickBlockItem>();
        private List<QuickBlockItem> _drawingItems = new List<QuickBlockItem>();
        private int _thumbRequestSeq = 0;

        public QuickBlockSearchDialog(string initialCategory, string initialSubCategory)
        {
            InitializeComponent();
            _activeCategory = string.IsNullOrEmpty(initialCategory) ? "ELEC" : initialCategory;
            _activeSubCategory = string.IsNullOrEmpty(initialSubCategory) ? "ALL" : initialSubCategory;

            this.Loaded += delegate
            {
                LoadData(false);
                UpdateChipHighlight();
                RebuildSubCategoryChips();
                ApplyFilter();
                RebuildRecentChips();
                txtSearch.Focus();
            };
        }

        /// <summary>
        /// Đồng bộ tức thì danh mục tìm kiếm khi kỹ sư chuyển Tab phân hệ trên Palette.
        /// </summary>
        public void SyncContextFromPalette(string category, string subCategory)
        {
            if (string.IsNullOrEmpty(category)) return;
            _activeCategory = category;
            _activeSubCategory = string.IsNullOrEmpty(subCategory) ? "ALL" : subCategory;

            if (_activeCategory == "DRAWING")
            {
                _drawingItems = QuickBlockLibraryService.GetCurrentDrawingBlocks(AcadApp.DocumentManager.MdiActiveDocument);
            }
            UpdateChipHighlight();
            RebuildSubCategoryChips();
            ApplyFilter();
            RebuildRecentChips();
        }

        private void LoadData(bool forceRefresh)
        {
            _allLibItems = QuickBlockLibraryService.GetLibraryBlocks(forceRefresh);
            _drawingItems = QuickBlockLibraryService.GetCurrentDrawingBlocks(AcadApp.DocumentManager.MdiActiveDocument);
        }

        private void UpdateChipHighlight()
        {
            string activeTag = _activeCategory + "|" + _activeSubCategory;
            string catFallbackTag = _activeCategory + "|ALL";
            bool exactMatched = false;

            Brush activeBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#133447"));
            Brush activeBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
            Brush activeFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
            Brush normalBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E2433"));
            Brush normalBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#333D54"));
            Brush normalFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));

            foreach (UIElement child in pnlCategoryChips.Children)
            {
                Button btn = child as Button;
                if (btn == null) continue;
                string tag = btn.Tag as string;
                if (string.Equals(tag, activeTag, StringComparison.OrdinalIgnoreCase)) exactMatched = true;
            }

            foreach (UIElement child in pnlCategoryChips.Children)
            {
                Button btn = child as Button;
                if (btn == null) continue;
                string tag = btn.Tag as string;
                bool isSel = exactMatched
                    ? string.Equals(tag, activeTag, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(tag, catFallbackTag, StringComparison.OrdinalIgnoreCase);
                btn.Background = isSel ? activeBg : normalBg;
                btn.BorderBrush = isSel ? activeBorder : normalBorder;
                btn.Foreground = isSel ? activeFg : normalFg;
            }

            string ctxLabel = "TẤT CẢ MEP";
            if (_activeCategory == "ELEC") ctxLabel = "HỆ ĐIỆN";
            else if (_activeCategory == "HVAC") ctxLabel = "ĐHKK (HVAC)";
            else if (_activeCategory == "CTN") ctxLabel = "CẤP THOÁT NƯỚC";
            else if (_activeCategory == "PCCC") ctxLabel = "PHÒNG CHÁY CHỮA CHÁY (PCCC)";
            else if (_activeCategory == "DRAWING") ctxLabel = "BLOCK TRONG BẢN VẼ HIỆN TẠI";

            if (!string.IsNullOrEmpty(_activeSubCategory) && _activeSubCategory != "ALL")
                ctxLabel += "  ▸  " + _activeSubCategory.ToUpperInvariant();

            txtActiveContextBadge.Text = "PHÂN HỆ: " + ctxLabel;
        }

        private void RebuildSubCategoryChips()
        {
            pnlSubCategoryChips.Children.Clear();
            if (_activeCategory == "ALL" || _activeCategory == "DRAWING")
            {
                pnlSubCategorySection.Visibility = Visibility.Collapsed;
                return;
            }

            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int totalInCat = 0;
            for (int i = 0; i < _allLibItems.Count; i++)
            {
                QuickBlockItem it = _allLibItems[i];
                if (!string.Equals(it.Category, _activeCategory, StringComparison.OrdinalIgnoreCase)) continue;
                totalInCat++;
                string sub = string.IsNullOrEmpty(it.SubCategory) ? "Khác" : it.SubCategory;
                int c;
                counts.TryGetValue(sub, out c);
                counts[sub] = c + 1;
            }

            if (counts.Count <= 1)
            {
                pnlSubCategorySection.Visibility = Visibility.Collapsed;
                return;
            }

            List<string> subKeys = new List<string>(counts.Keys);
            subKeys.Sort(StringComparer.OrdinalIgnoreCase);

            AddSubChip("Tất cả nhóm (" + totalInCat + ")", "ALL");
            for (int i = 0; i < subKeys.Count; i++)
            {
                string sk = subKeys[i];
                AddSubChip(string.Format("{0} ({1})", sk, counts[sk]), sk);
            }
            pnlSubCategorySection.Visibility = Visibility.Visible;
        }

        private void AddSubChip(string label, string subKey)
        {
            bool isSel = string.Equals(_activeSubCategory ?? "ALL", subKey, StringComparison.OrdinalIgnoreCase);
            Button b = new Button();
            b.Style = (Style)this.FindResource("ChipButtonStyle");
            b.Content = label;
            b.FontSize = 10.5;
            b.Padding = new Thickness(8, 3, 8, 3);
            b.Tag = subKey;
            b.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(isSel ? "#253047" : "#161B26"));
            b.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(isSel ? "#FF9100" : "#2D364A"));
            b.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(isSel ? "#FF9100" : "#94A3B8"));
            b.Click += delegate(object s, RoutedEventArgs ev)
            {
                Button btn = s as Button;
                string sk = (btn != null) ? (btn.Tag as string) : "ALL";
                _activeSubCategory = string.IsNullOrEmpty(sk) ? "ALL" : sk;
                UpdateChipHighlight();
                RebuildSubCategoryChips();
                ApplyFilter();
                RebuildRecentChips();
                txtSearch.Focus();
            };
            pnlSubCategoryChips.Children.Add(b);
        }

        private void ApplyFilter()
        {
            string q = (txtSearch != null) ? txtSearch.Text : "";
            txtSearchPlaceholder.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;
            btnClearSearch.Visibility = string.IsNullOrEmpty(q) ? Visibility.Collapsed : Visibility.Visible;

            List<QuickBlockItem> src;
            if (_activeCategory == "DRAWING")
            {
                src = _drawingItems;
            }
            else if (_activeCategory == "ALL")
            {
                src = new List<QuickBlockItem>(_allLibItems.Count + _drawingItems.Count);
                src.AddRange(_allLibItems);
                src.AddRange(_drawingItems);
            }
            else
            {
                src = _allLibItems;
            }

            List<QuickBlockItem> filtered = QuickBlockLibraryService.FilterBlocks(
                src,
                (_activeCategory == "DRAWING") ? "DRAWING" : _activeCategory,
                (_activeCategory == "DRAWING" || _activeCategory == "ALL") ? "ALL" : _activeSubCategory,
                q);

            lstBlocks.ItemsSource = filtered;
            txtCountStatus.Text = string.Format("Tìm thấy {0} Block phù hợp (Tổng thư viện: {1} DWG + {2} trong bản vẽ)",
                filtered.Count, _allLibItems.Count, _drawingItems.Count);

            if (filtered.Count > 0)
            {
                lstBlocks.SelectedIndex = 0;
            }
            else
            {
                UpdatePreview(null);
            }
        }

        private void RebuildRecentChips()
        {
            pnlRecentChips.Children.Clear();
            List<QuickBlockItem> recent = QuickBlockLibraryService.LoadRecentBlocks();
            List<QuickBlockItem> matched = new List<QuickBlockItem>();

            // Ưu tiên hiển thị các Block gần đây cùng phân hệ hiện tại trước
            for (int i = 0; i < recent.Count; i++)
            {
                QuickBlockItem r = recent[i];
                bool sameCat = (_activeCategory == "ALL") || string.Equals(r.Category, _activeCategory, StringComparison.OrdinalIgnoreCase);
                bool sameSub = (_activeSubCategory == "ALL") || string.Equals(r.SubCategory, _activeSubCategory, StringComparison.OrdinalIgnoreCase);
                if (sameCat && sameSub) matched.Add(r);
            }
            if (matched.Count == 0) matched = recent;

            int maxShow = Math.Min(6, matched.Count);
            for (int i = 0; i < maxShow; i++)
            {
                QuickBlockItem item = matched[i];
                Button chip = new Button();
                chip.Style = (Style)this.FindResource("ChipButtonStyle");
                chip.Content = "⚡ " + item.BlockName;
                chip.ToolTip = item.DisplayName + " — Click để chèn ngay";
                chip.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F8FAFC"));
                chip.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF9100"));
                chip.Tag = item;
                chip.Click += delegate(object s, RoutedEventArgs ev)
                {
                    Button b = s as Button;
                    QuickBlockItem target = (b != null) ? (b.Tag as QuickBlockItem) : null;
                    if (target != null) TriggerInsertBlock(target);
                };
                pnlRecentChips.Children.Add(chip);
            }

            pnlRecentSection.Visibility = (maxShow > 0) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdatePreview(QuickBlockItem item)
        {
            int seq = ++_thumbRequestSeq;
            if (item == null)
            {
                imgPreview.Source = null;
                pnlPreviewEmpty.Visibility = Visibility.Visible;
                txtPreviewPlaceholder.Text = "Không có Block được chọn";
                txtDetailTitle.Text = "Chưa chọn Block";
                txtDetailCode.Text = "";
                txtDetailMeta.Text = "";
                btnInsertSelected.IsEnabled = false;
                btnOpenFolder.IsEnabled = false;
                return;
            }

            txtDetailTitle.Text = item.DisplayName;
            txtDetailCode.Text = "Block: " + item.BlockName;
            string layInfo = string.IsNullOrEmpty(item.DefaultLayer) ? "Theo Layer hiện hành" : item.DefaultLayer;
            string srcInfo = item.IsFromDrawing ? "Nguồn: Block trong bản vẽ hiện tại" : ("Nhóm: " + item.SubCategory);
            txtDetailMeta.Text = srcInfo + "\nLayer chuẩn: " + layInfo;
            btnInsertSelected.IsEnabled = true;
            btnOpenFolder.IsEnabled = (!item.IsFromDrawing && !string.IsNullOrEmpty(item.FilePath) && File.Exists(item.FilePath));

            if (item.IsFromDrawing || string.IsNullOrEmpty(item.FilePath))
            {
                imgPreview.Source = null;
                pnlPreviewEmpty.Visibility = Visibility.Visible;
                txtPreviewPlaceholder.Text = "Block nội bộ trong bản vẽ";
                return;
            }

            string pathCopy = item.FilePath;
            imgPreview.Source = null;
            pnlPreviewEmpty.Visibility = Visibility.Visible;
            txtPreviewPlaceholder.Text = "Đang tải ảnh xem trước...";

            Task.Factory.StartNew(delegate
            {
                BitmapImage bmp = QuickBlockLibraryService.GetDwgThumbnail(pathCopy);
                this.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (seq != _thumbRequestSeq) return;
                    if (bmp != null)
                    {
                        imgPreview.Source = bmp;
                        pnlPreviewEmpty.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        imgPreview.Source = null;
                        pnlPreviewEmpty.Visibility = Visibility.Visible;
                        txtPreviewPlaceholder.Text = "File DWG không có ảnh nhúng";
                    }
                }));
            });
        }

        private void TriggerInsertBlock(QuickBlockItem item)
        {
            if (item == null) return;
            QuickBlockLibraryService.PublishPendingBlock(item);
            QuickBlockLibraryService.RecordRecentBlock(item);
            RebuildRecentChips();

            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc != null)
            {
                try
                {
                    // Trả tiêu điểm cho cửa sổ AutoCAD và gửi lệnh NTTBLK_INS để AutoCAD nhớ lịch sử Enter/Space
                    AcadApp.MainWindow.Focus();
                }
                catch { }
                doc.SendStringToExecute("NTTBLK_INS ", true, false, true);
            }
        }

        private void BtnCategoryChip_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            if (btn == null) return;
            string tag = btn.Tag as string;
            if (string.IsNullOrEmpty(tag)) return;
            string[] parts = tag.Split('|');
            _activeCategory = parts[0];
            _activeSubCategory = (parts.Length >= 2) ? parts[1] : "ALL";
            if (_activeCategory == "DRAWING")
                _drawingItems = QuickBlockLibraryService.GetCurrentDrawingBlocks(AcadApp.DocumentManager.MdiActiveDocument);
            UpdateChipHighlight();
            RebuildSubCategoryChips();
            ApplyFilter();
            RebuildRecentChips();
            txtSearch.Focus();
        }

        private void BtnRefreshLib_Click(object sender, RoutedEventArgs e)
        {
            LoadData(true);
            RebuildSubCategoryChips();
            ApplyFilter();
            RebuildRecentChips();
        }

        private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyFilter();
        }

        private void TxtSearch_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Down)
            {
                if (lstBlocks.Items.Count > 0)
                {
                    int next = Math.Min(lstBlocks.Items.Count - 1, lstBlocks.SelectedIndex + 1);
                    lstBlocks.SelectedIndex = next;
                    lstBlocks.ScrollIntoView(lstBlocks.SelectedItem);
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Up)
            {
                if (lstBlocks.Items.Count > 0)
                {
                    int prev = Math.Max(0, lstBlocks.SelectedIndex - 1);
                    lstBlocks.SelectedIndex = prev;
                    lstBlocks.ScrollIntoView(lstBlocks.SelectedItem);
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                QuickBlockItem sel = lstBlocks.SelectedItem as QuickBlockItem;
                if (sel != null) TriggerInsertBlock(sel);
                e.Handled = true;
            }
        }

        private void BtnClearSearch_Click(object sender, RoutedEventArgs e)
        {
            txtSearch.Text = "";
            txtSearch.Focus();
        }

        private void LstBlocks_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdatePreview(lstBlocks.SelectedItem as QuickBlockItem);
        }

        private void LstBlocks_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            QuickBlockItem sel = lstBlocks.SelectedItem as QuickBlockItem;
            if (sel != null) TriggerInsertBlock(sel);
        }

        private void BtnInsertSelected_Click(object sender, RoutedEventArgs e)
        {
            QuickBlockItem sel = lstBlocks.SelectedItem as QuickBlockItem;
            if (sel != null) TriggerInsertBlock(sel);
        }

        private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
        {
            QuickBlockItem sel = lstBlocks.SelectedItem as QuickBlockItem;
            if (sel == null || string.IsNullOrEmpty(sel.FilePath) || !File.Exists(sel.FilePath)) return;
            try
            {
                Process.Start("explorer.exe", "/select,\"" + sel.FilePath + "\"");
            }
            catch { }
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                this.Hide();
                e.Handled = true;
            }
        }
    }
}
