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
using System.Windows.Media.Media3D;
using System.Text.RegularExpressions;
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
        private bool _is3DPreviewMode = false;
        private bool _userPinnedPreviewMode = false;
        private bool _isOrbiting3D = false;
        private Point _lastMouse3D;
        private double _orbitYaw = -0.65;
        private double _orbitPitch = 0.42;
        private double _orbitDist = 2.4;
        private Point3D _orbitTarget = new Point3D(0, 0, 0.5);
        private double _selectedRotDeg = 0.0;
        private bool _isWallMounted = false;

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
            Brush normalBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0D1117"));
            Brush normalBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#263044"));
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
            b.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(isSel ? "#253047" : "#0D1117"));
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
                if (_is3DPreviewMode)
                {
                    RenderSelected3DPreview(item);
                }
                else
                {
                    vp3dPreview.Visibility = Visibility.Collapsed;
                    txt3dHint.Visibility = Visibility.Collapsed;
                    pnlPreviewEmpty.Visibility = Visibility.Visible;
                    txtPreviewPlaceholder.Text = "Block nội bộ trong bản vẽ";
                }
                return;
            }

            if (_is3DPreviewMode)
            {
                RenderSelected3DPreview(item);
                return;
            }

            vp3dPreview.Visibility = Visibility.Collapsed;
            txt3dHint.Visibility = Visibility.Collapsed;
            imgPreview.Visibility = Visibility.Visible;

            string pathCopy = item.FilePath;
            imgPreview.Source = null;
            pnlPreviewEmpty.Visibility = Visibility.Visible;
            txtPreviewPlaceholder.Text = "Đang tải ảnh xem trước...";

            Task.Factory.StartNew(delegate
            {
                BitmapImage bmp = QuickBlockLibraryService.GetDwgThumbnail(pathCopy);
                this.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (seq != _thumbRequestSeq || _is3DPreviewMode) return;
                    if (bmp == null)
                    {
                        // Dự phòng dựng ảnh 2D trực tiếp từ hình học ModelSpace trên Main Thread STA
                        bmp = QuickBlockLibraryService.RenderDwg2DGeometryThumbnailOnMainThread(pathCopy);
                    }
                    if (bmp != null)
                    {
                        imgPreview.Source = bmp;
                        pnlPreviewEmpty.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        imgPreview.Source = null;
                        pnlPreviewEmpty.Visibility = Visibility.Visible;
                        txtPreviewPlaceholder.Text = "Không đọc được hình học DWG";
                    }
                }));
            });
        }

        private void BtnMode2D_Click(object sender, RoutedEventArgs e)
        {
            _userPinnedPreviewMode = true;
            _is3DPreviewMode = false;
            UpdatePreviewModeButtons();
            QuickBlockItem cur = lstBlocks.SelectedItem as QuickBlockItem;
            if (cur != null) UpdatePreview(cur);
        }

        private void BtnMode3D_Click(object sender, RoutedEventArgs e)
        {
            _userPinnedPreviewMode = true;
            _is3DPreviewMode = true;
            UpdatePreviewModeButtons();
            QuickBlockItem cur = lstBlocks.SelectedItem as QuickBlockItem;
            if (cur != null) RenderSelected3DPreview(cur);
        }

        private void UpdatePreviewModeButtons()
        {
            if (btnMode2D == null || btnMode3D == null) return;
            btnMode2D.Background = _is3DPreviewMode ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb(0, 229, 255));
            btnMode2D.Foreground = _is3DPreviewMode ? new SolidColorBrush(Color.FromRgb(148, 163, 184)) : new SolidColorBrush(Color.FromRgb(11, 17, 32));
            btnMode3D.Background = _is3DPreviewMode ? new SolidColorBrush(Color.FromRgb(0, 229, 255)) : Brushes.Transparent;
            btnMode3D.Foreground = _is3DPreviewMode ? new SolidColorBrush(Color.FromRgb(11, 17, 32)) : new SolidColorBrush(Color.FromRgb(148, 163, 184));
        }

        private void RenderSelected3DPreview(QuickBlockItem item)
        {
            imgPreview.Visibility = Visibility.Collapsed;
            if (item == null)
            {
                vp3dPreview.Visibility = Visibility.Collapsed;
                txt3dHint.Visibility = Visibility.Collapsed;
                pnlPreviewEmpty.Visibility = Visibility.Visible;
                txtPreviewPlaceholder.Text = "Chọn 1 Block để xem 3D";
                return;
            }

            List<Lod300Part> parts = HvacLod300MeshBuilder.BuildPartsByBlockName(item.BlockName);
            if (parts == null || parts.Count == 0)
            {
                parts = PlumbingService.BuildLod400PreviewPartsByBlockName(item.BlockName);
            }
            if (parts == null || parts.Count == 0)
            {
                parts = SolarBlockLibraryService.BuildLod450PreviewPartsByBlockName(item.BlockName);
            }
            if (parts == null || parts.Count == 0)
            {
                Mep3DItem m3d = BuildPreviewMep3DItem(item, _isWallMounted);
                if (m3d == null)
                {
                    vp3dPreview.Visibility = Visibility.Collapsed;
                    txt3dHint.Visibility = Visibility.Collapsed;
                    pnlPreviewEmpty.Visibility = Visibility.Visible;
                    txtPreviewPlaceholder.Text = "Block 2D thuần (chuyển sang 📐 2D để xem)";
                    return;
                }
                parts = ElectricalLod300MeshBuilder.BuildParts(m3d, 3600.0);
            }
            if (parts == null || parts.Count == 0)
            {
                vp3dPreview.Visibility = Visibility.Collapsed;
                txt3dHint.Visibility = Visibility.Collapsed;
                pnlPreviewEmpty.Visibility = Visibility.Visible;
                txtPreviewPlaceholder.Text = "Block chưa có mô hình 3D LOD300";
                return;
            }

            Model3DGroup grp = new Model3DGroup();
            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;

            for (int i = 0; i < parts.Count; i++)
            {
                Lod300Part p = parts[i];
                MeshGeometry3D mesh = (p.Type == Lod300PrimType.Cylinder)
                    ? CreateCylinderMesh3D(p.LocalX, p.LocalY, p.LocalZ, p.EndX, p.EndY, p.EndZ, p.Radius, Math.Max(8, p.Sides))
                    : (p.Type == Lod300PrimType.TorusXY
                        ? CreateTorusXYMesh3D(p.LocalX, p.LocalY, p.LocalZ, p.SizeX, p.Radius, p.SizeY, p.SizeZ, 24, 18)
                        : CreateBoxMesh3D(p.LocalX, p.LocalY, p.LocalZ, p.SizeX, p.SizeY, p.SizeZ));
                if (mesh == null) continue;

                Rect3D b = mesh.Bounds;
                if (!b.IsEmpty)
                {
                    if (b.X < minX) minX = b.X;
                    if (b.Y < minY) minY = b.Y;
                    if (b.Z < minZ) minZ = b.Z;
                    if (b.X + b.SizeX > maxX) maxX = b.X + b.SizeX;
                    if (b.Y + b.SizeY > maxY) maxY = b.Y + b.SizeY;
                    if (b.Z + b.SizeZ > maxZ) maxZ = b.Z + b.SizeZ;
                }

                Color col = Colors.LightSteelBlue;
                try { col = (Color)ColorConverter.ConvertFromString(p.ColorHex ?? "#CBD5E1"); } catch { }
                Material mat = p.IsEmissive
                    ? (Material)new EmissiveMaterial(new SolidColorBrush(col))
                    : (Material)new DiffuseMaterial(new SolidColorBrush(col));
                GeometryModel3D gm = new GeometryModel3D(mesh, mat);
                gm.BackMaterial = mat;
                grp.Children.Add(gm);
            }

            mv3dContent.Content = grp;
            if (minX < maxX)
            {
                _orbitTarget = new Point3D(0.5 * (minX + maxX), 0.5 * (minY + maxY), 0.5 * (minZ + maxZ));
                double diag = Math.Sqrt(Math.Pow(maxX - minX, 2) + Math.Pow(maxY - minY, 2) + Math.Pow(maxZ - minZ, 2));
                _orbitDist = Math.Max(0.20, diag * 1.85);
            }
            _orbitYaw = -0.68;
            _orbitPitch = 0.36;
            UpdatePreview3DCamera();

            pnlPreviewEmpty.Visibility = Visibility.Collapsed;
            vp3dPreview.Visibility = Visibility.Visible;
            txt3dHint.Visibility = Visibility.Visible;
        }

        private static Mep3DItem BuildPreviewMep3DItem(QuickBlockItem item, bool isWallMounted)
        {
            string bn = (item.BlockName ?? "").Trim();
            string up = bn.ToUpperInvariant();
            if (string.IsNullOrEmpty(up)) return null;

            Mep3DItem m = new Mep3DItem
            {
                BlockName = bn,
                WidthMm = 600,
                DepthMm = 250,
                HeightMm = 800,
                DiameterMm = 20,
                IsSteel = up.Contains("THEP") || up.Contains("EMT") || up.Contains("IMC") || up.Contains("DAUNOIREN")
            };

            Match mD = Regex.Match(up, @"_D(\d{2})");
            if (mD.Success)
            {
                double dVal;
                if (double.TryParse(mD.Groups[1].Value, out dVal)) m.DiameterMm = dVal;
            }

            if (up.Contains("TUDIEN") || up.Contains("PANEL"))
            {
                Match m3 = Regex.Match(up, @"(\d{3,4})X(\d{2,4})X(\d{3,4})");
                if (m3.Success)
                {
                    double w, d, h;
                    if (double.TryParse(m3.Groups[1].Value, out w)) m.WidthMm = w;
                    if (double.TryParse(m3.Groups[2].Value, out d)) m.DepthMm = d;
                    if (double.TryParse(m3.Groups[3].Value, out h)) m.HeightMm = h;
                }
                m.LodKind = (m.HeightMm >= 1400.0) ? ElectricalLod300Kind.PanelFloor : ElectricalLod300Kind.PanelWall;
                return m;
            }
            if (up.Contains("BOXVUONG") || up.Contains("BOXKEODAY") || up.Contains("PULLBOX") || up.Contains("DEAM"))
            {
                Match m2 = Regex.Match(up, @"(\d{2,3})X(\d{2,3})");
                if (m2.Success)
                {
                    double w, d;
                    if (double.TryParse(m2.Groups[1].Value, out w)) m.WidthMm = w;
                    if (double.TryParse(m2.Groups[2].Value, out d)) m.DepthMm = d;
                    m.HeightMm = Math.Max(55.0, Math.Min(130.0, Math.Min(m.WidthMm, m.DepthMm) * 0.55));
                }
                else { m.WidthMm = 150; m.DepthMm = 150; m.HeightMm = 85; }
                if (isWallMounted)
                {
                    double origD = m.DepthMm;
                    m.DepthMm = m.HeightMm;
                    m.HeightMm = origD;
                    m.IsWallMounted = true;
                }
                m.LodKind = ElectricalLod300Kind.PullBox;
                return m;
            }
            if (up.Contains("BOXCHIANGA") || up.Contains("BOXTRON") || up.Contains("NAPBOX") || up.StartsWith("NTT-BOX-") || up.StartsWith("NTT-HOPCHIADIEN"))
            {
                if (up.Contains("_1_") || up.Contains("1NGA")) m.LodKind = ElectricalLod300Kind.RoundBox1;
                else if (up.Contains("_2L_") || up.Contains("2NGAVUONG")) m.LodKind = ElectricalLod300Kind.RoundBox2L;
                else if (up.Contains("_2_") || up.Contains("2NGATHANG")) m.LodKind = ElectricalLod300Kind.RoundBox2;
                else if (up.Contains("_3_") || up.Contains("3NGA")) m.LodKind = ElectricalLod300Kind.RoundBox3;
                else m.LodKind = ElectricalLod300Kind.RoundBox4;
                m.IsWallMounted = isWallMounted;
                return m;
            }
            if (up.Contains("DAUNOIREN") || up.Contains("DAUNOIRUOTGA") || up.Contains("DAUNOIHOP") || up.Contains("DAURANG"))
            {
                m.LodKind = ElectricalLod300Kind.BoxConnector;
                return m;
            }
            if (up.Contains("MANGSONG") || up.Contains("KHOPNOI") || up.Contains("NOICUNGRUOTGA") || up.Contains("NOIFMC") || up.Contains("NOIGIAM"))
            {
                m.LodKind = ElectricalLod300Kind.Coupling;
                return m;
            }
            if (up.Contains("KEPSKI") || up.Contains("SKI")) { m.LodKind = ElectricalLod300Kind.ClampSki; return m; }
            if (up.Contains("KEPOMEGA") || up.Contains("OMEGA")) { m.LodKind = ElectricalLod300Kind.ClampOmega; return m; }
            if (up.Contains("KEP")) { m.LodKind = ElectricalLod300Kind.ClampC; return m; }
            if (up.Contains("DENSUCO")) { m.LodKind = ElectricalLod300Kind.EmergencyLight; m.WidthMm = 360; m.DepthMm = 60; m.HeightMm = 180; return m; }
            if (up.Contains("NTT-DEN")) { m.LodKind = ElectricalLod300Kind.LightFixture; m.WidthMm = 600; m.DepthMm = 600; m.HeightMm = 60; return m; }
            if (up.Contains("SKYAIR") || up.Contains("AC_SKY_OU") || up.Contains("RZQS") || up.Contains("RZR") || up.Contains("RZQ") || up.Contains("RZF") || up.Contains("RNQ"))
            {
                m.WidthMm = 940; m.DepthMm = 380;
                m.HeightMm = (up.Contains("100") || up.Contains("125") || up.Contains("140") || up.Contains("RZQ")) ? 1340 : 770;
                m.LodKind = ElectricalLod300Kind.SkyAirOutdoorUnit;
                return m;
            }
            if (up.Contains("HRV") || up.Contains("VAM"))
            {
                m.WidthMm = 1100; m.DepthMm = 950; m.HeightMm = 360;
                m.LodKind = ElectricalLod300Kind.HrvUnit;
                return m;
            }
            if (up.Contains("FXFQ") || up.Contains("FXZQ") || up.Contains("FXCQ") || up.Contains("FXHQ") || up.Contains("FXSQ") || up.Contains("FXDQ") || up.Contains("FXMQ") || up.Contains("FXVQ") || up.Contains("FXUQ") || up.Contains("FXA") || up.Contains("VRV-IDU") || up.Contains("VRV_IN"))
            {
                m.WidthMm = 950; m.DepthMm = 950; m.HeightMm = 288;
                Match m2 = Regex.Match(up, @"(\d{3,4})X(\d{3,4})");
                if (m2.Success)
                {
                    double w, d;
                    if (double.TryParse(m2.Groups[1].Value, out w)) m.WidthMm = w;
                    if (double.TryParse(m2.Groups[2].Value, out d)) m.DepthMm = d;
                }
                m.LodKind = ElectricalLod300Kind.VrvIndoorUnit;
                return m;
            }
            if (up.Contains("VRV") || up.Contains("RXYQ") || up.Contains("RXUQ") || up.Contains("RXQ"))
            {
                Match m3 = Regex.Match(up, @"(\d{3,4})X(\d{3,4})X(\d{3,4})");
                if (m3.Success)
                {
                    double w, d, h;
                    if (double.TryParse(m3.Groups[1].Value, out w)) m.WidthMm = w;
                    if (double.TryParse(m3.Groups[2].Value, out d)) m.DepthMm = d;
                    if (double.TryParse(m3.Groups[3].Value, out h)) m.HeightMm = h;
                }
                else
                {
                    Match m2 = Regex.Match(up, @"(\d{3,4})X(\d{3,4})");
                    if (m2.Success)
                    {
                        double w, d;
                        if (double.TryParse(m2.Groups[1].Value, out w)) m.WidthMm = w;
                        if (double.TryParse(m2.Groups[2].Value, out d)) m.DepthMm = d;
                        m.HeightMm = 1657;
                    }
                    else { m.WidthMm = 1240; m.DepthMm = 765; m.HeightMm = 1657; }
                }
                m.LodKind = ElectricalLod300Kind.VrvOutdoorUnit;
                return m;
            }
            if (up.Contains("NTT-OCAM") || up.Contains("OMANG") || up.Contains("ODIEN") || up.Contains("RJ45") || up.Contains("RJ11")) { m.LodKind = ElectricalLod300Kind.SocketWall; return m; }
            if (up.Contains("CONGTAC")) { m.LodKind = ElectricalLod300Kind.SwitchWall; return m; }
            if (up.Contains("CAMBIEN")) { m.LodKind = ElectricalLod300Kind.MotionSensor; return m; }
            return null;
        }

        private void UpdatePreview3DCamera()
        {
            if (cam3dPreview == null) return;
            double cp = Math.Cos(_orbitPitch);
            double sp = Math.Sin(_orbitPitch);
            double x = _orbitTarget.X + _orbitDist * cp * Math.Sin(_orbitYaw);
            double y = _orbitTarget.Y - _orbitDist * cp * Math.Cos(_orbitYaw);
            double z = _orbitTarget.Z + _orbitDist * sp;
            cam3dPreview.Position = new Point3D(x, y, z);
            cam3dPreview.LookDirection = new Vector3D(_orbitTarget.X - x, _orbitTarget.Y - y, _orbitTarget.Z - z);
        }

        private void Preview3D_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!_is3DPreviewMode) return;
            _isOrbiting3D = true;
            _lastMouse3D = e.GetPosition(this);
            ((UIElement)sender).CaptureMouse();
        }

        private void Preview3D_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_isOrbiting3D || !_is3DPreviewMode) return;
            Point cur = e.GetPosition(this);
            double dx = cur.X - _lastMouse3D.X;
            double dy = cur.Y - _lastMouse3D.Y;
            _lastMouse3D = cur;
            _orbitYaw -= dx * 0.012;
            _orbitPitch = Math.Max(-1.35, Math.Min(1.35, _orbitPitch + dy * 0.012));
            UpdatePreview3DCamera();
        }

        private void Preview3D_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isOrbiting3D) return;
            _isOrbiting3D = false;
            ((UIElement)sender).ReleaseMouseCapture();
        }

        private void Preview3D_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (!_is3DPreviewMode) return;
            double factor = (e.Delta > 0) ? 0.85 : 1.18;
            _orbitDist = Math.Max(0.10, Math.Min(25.0, _orbitDist * factor));
            UpdatePreview3DCamera();
            e.Handled = true;
        }

        private static MeshGeometry3D CreateTorusXYMesh3D(double cx, double cy, double cz, double rBend, double rTube, double a0, double sweep, int arcSegs, int tubeSegs)
        {
            MeshGeometry3D mesh = new MeshGeometry3D();
            if (rBend < 0.002 || rTube < 0.001 || Math.Abs(sweep) < 0.005) return mesh;
            for (int i = 0; i <= arcSegs; i++)
            {
                double u = a0 + sweep * (i / (double)arcSegs);
                double cu = Math.Cos(u), su = Math.Sin(u);
                for (int j = 0; j <= tubeSegs; j++)
                {
                    double v = 2.0 * Math.PI * j / tubeSegs;
                    double cv = Math.Cos(v), sv = Math.Sin(v);
                    double rad = rBend + rTube * cv;
                    mesh.Positions.Add(new Point3D(cx + rad * cu, cy + rad * su, cz + rTube * sv));
                }
            }
            int stride = tubeSegs + 1;
            for (int i = 0; i < arcSegs; i++)
            {
                for (int j = 0; j < tubeSegs; j++)
                {
                    int p00 = i * stride + j;
                    int p10 = (i + 1) * stride + j;
                    int p11 = (i + 1) * stride + (j + 1);
                    int p01 = i * stride + (j + 1);
                    mesh.TriangleIndices.Add(p00); mesh.TriangleIndices.Add(p10); mesh.TriangleIndices.Add(p11);
                    mesh.TriangleIndices.Add(p00); mesh.TriangleIndices.Add(p11); mesh.TriangleIndices.Add(p01);
                }
            }
            return mesh;
        }

        private static MeshGeometry3D CreateBoxMesh3D(double cx, double cy, double cz, double sx, double sy, double sz)
        {
            double hx = sx * 0.5, hy = sy * 0.5, hz = sz * 0.5;
            MeshGeometry3D m = new MeshGeometry3D();
            m.Positions.Add(new Point3D(cx - hx, cy - hy, cz - hz));
            m.Positions.Add(new Point3D(cx + hx, cy - hy, cz - hz));
            m.Positions.Add(new Point3D(cx + hx, cy + hy, cz - hz));
            m.Positions.Add(new Point3D(cx - hx, cy + hy, cz - hz));
            m.Positions.Add(new Point3D(cx - hx, cy - hy, cz + hz));
            m.Positions.Add(new Point3D(cx + hx, cy - hy, cz + hz));
            m.Positions.Add(new Point3D(cx + hx, cy + hy, cz + hz));
            m.Positions.Add(new Point3D(cx - hx, cy + hy, cz + hz));
            int[] idx = new int[]
            {
                0,2,1, 0,3,2, 4,5,6, 4,6,7,
                0,1,5, 0,5,4, 2,3,7, 2,7,6,
                1,2,6, 1,6,5, 3,0,4, 3,4,7
            };
            for (int i = 0; i < idx.Length; i++) m.TriangleIndices.Add(idx[i]);
            return m;
        }

        private static MeshGeometry3D CreateCylinderMesh3D(double x1, double y1, double z1, double x2, double y2, double z2, double r, int segs)
        {
            Vector3D axis = new Vector3D(x2 - x1, y2 - y1, z2 - z1);
            if (axis.Length < 1e-6 || r <= 1e-6) return null;
            axis.Normalize();
            Vector3D refV = Math.Abs(axis.Z) < 0.9 ? new Vector3D(0, 0, 1) : new Vector3D(1, 0, 0);
            Vector3D u = Vector3D.CrossProduct(axis, refV); u.Normalize();
            Vector3D v = Vector3D.CrossProduct(axis, u); v.Normalize();

            MeshGeometry3D m = new MeshGeometry3D();
            for (int i = 0; i < segs; i++)
            {
                double a = (2.0 * Math.PI * i) / segs;
                double ca = Math.Cos(a) * r, sa = Math.Sin(a) * r;
                m.Positions.Add(new Point3D(x1 + u.X * ca + v.X * sa, y1 + u.Y * ca + v.Y * sa, z1 + u.Z * ca + v.Z * sa));
                m.Positions.Add(new Point3D(x2 + u.X * ca + v.X * sa, y2 + u.Y * ca + v.Y * sa, z2 + u.Z * ca + v.Z * sa));
            }
            for (int i = 0; i < segs; i++)
            {
                int i0 = i * 2, i1 = i0 + 1;
                int j0 = ((i + 1) % segs) * 2, j1 = j0 + 1;
                m.TriangleIndices.Add(i0); m.TriangleIndices.Add(j0); m.TriangleIndices.Add(j1);
                m.TriangleIndices.Add(i0); m.TriangleIndices.Add(j1); m.TriangleIndices.Add(i1);
            }
            int c0Idx = m.Positions.Count;
            m.Positions.Add(new Point3D(x1, y1, z1));
            int c1Idx = m.Positions.Count;
            m.Positions.Add(new Point3D(x2, y2, z2));
            for (int i = 0; i < segs; i++)
            {
                int i0 = i * 2, i1 = i0 + 1;
                int j0 = ((i + 1) % segs) * 2, j1 = j0 + 1;
                m.TriangleIndices.Add(c0Idx); m.TriangleIndices.Add(j0); m.TriangleIndices.Add(i0);
                m.TriangleIndices.Add(c1Idx); m.TriangleIndices.Add(i1); m.TriangleIndices.Add(j1);
            }
            return m;
        }

        private void TriggerInsertBlock(QuickBlockItem item)
        {
            if (item == null) return;
            QuickBlockLibraryService.PublishPendingBlock(item);
            string elevTxt = (cboInsertElev != null && !string.IsNullOrWhiteSpace(cboInsertElev.Text))
                ? cboInsertElev.Text.Trim()
                : "Mặc định";
            QuickBlockLibraryService.SetPendingInsertOptions(_selectedRotDeg, elevTxt, _isWallMounted);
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
            QuickBlockItem sel = lstBlocks.SelectedItem as QuickBlockItem;
            if (!_userPinnedPreviewMode && sel != null && !string.IsNullOrEmpty(sel.BlockName) &&
                (sel.BlockName.StartsWith("NTT-3D-", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(sel.Category, "CTN", StringComparison.OrdinalIgnoreCase)))
            {
                // Tự động bật góc nhìn 3D xoay 360° lần đầu cho Block 3D HVAC & CTN LOD 400 (giữ nguyên nếu kỹ sư đã bấm chọn 📐 2D)
                if (!_is3DPreviewMode)
                {
                    _is3DPreviewMode = true;
                    UpdatePreviewModeButtons();
                }
            }
            UpdatePreview(sel);
        }

        private void LstBlocks_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            QuickBlockItem sel = lstBlocks.SelectedItem as QuickBlockItem;
            if (sel != null) TriggerInsertBlock(sel);
        }

        private void BtnMountPreset_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            if (btn == null || btn.Tag == null) return;
            _isWallMounted = string.Equals(btn.Tag.ToString(), "WALL", StringComparison.OrdinalIgnoreCase);
            SolidColorBrush activeBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
            SolidColorBrush activeFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0B1120"));
            SolidColorBrush idleBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0D1117"));
            SolidColorBrush idleFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CBD5E1"));
            if (btnMountFlat != null)
            {
                btnMountFlat.Background = !_isWallMounted ? activeBg : idleBg;
                btnMountFlat.Foreground = !_isWallMounted ? activeFg : idleFg;
                btnMountFlat.FontWeight = !_isWallMounted ? FontWeights.Bold : FontWeights.SemiBold;
            }
            if (btnMountWall != null)
            {
                btnMountWall.Background = _isWallMounted ? activeBg : idleBg;
                btnMountWall.Foreground = _isWallMounted ? activeFg : idleFg;
                btnMountWall.FontWeight = _isWallMounted ? FontWeights.Bold : FontWeights.SemiBold;
            }
            if (_is3DPreviewMode)
            {
                QuickBlockItem sel = lstBlocks.SelectedItem as QuickBlockItem;
                if (sel != null) UpdatePreview(sel);
            }
        }

        private void BtnRotPreset_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            if (btn == null || btn.Tag == null) return;
            double deg;
            if (!double.TryParse(btn.Tag.ToString(), out deg)) return;
            _selectedRotDeg = deg;
            UpdateRotationPresetHighlight();
            if (mv3dContent != null)
            {
                mv3dContent.Transform = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), _selectedRotDeg));
            }
            if (imgPreview != null)
            {
                imgPreview.RenderTransformOrigin = new Point(0.5, 0.5);
                imgPreview.RenderTransform = new RotateTransform(-_selectedRotDeg);
            }
        }

        private void UpdateRotationPresetHighlight()
        {
            Button[] btns = new Button[] { btnRot0, btnRot90, btnRot180, btnRot270 };
            double[] degs = new double[] { 0.0, 90.0, 180.0, 270.0 };
            SolidColorBrush activeBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5FF"));
            SolidColorBrush activeFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0B1120"));
            SolidColorBrush idleBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0D1117"));
            SolidColorBrush idleFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CBD5E1"));
            for (int i = 0; i < btns.Length; i++)
            {
                if (btns[i] == null) continue;
                bool active = Math.Abs(_selectedRotDeg - degs[i]) < 0.5;
                btns[i].Background = active ? activeBg : idleBg;
                btns[i].Foreground = active ? activeFg : idleFg;
                btns[i].FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold;
            }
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
