using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaiRevitAddin.Engines;
using WpfGrid = System.Windows.Controls.Grid;
using WpfColor = System.Windows.Media.Color;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfTextBox = System.Windows.Controls.TextBox;
using WpfBinding = System.Windows.Data.Binding;
using WpfEllipse = System.Windows.Shapes.Ellipse;

namespace TaiRevitAddin.UI
{
    /// <summary>
    /// Giao diện Dockable Side Palette bản sao chuẩn thiết kế NTT TOOLS PRO MEP (True OLED Black + Cyberpunk Neon)
    /// biên dịch từ TaiAiAddin (AutoCAD) sang Autodesk Revit 2025.
    /// Đầy đủ 5 phân hệ: ĐHKK (HVAC), Cấp Thoát (Plumbing), Hệ Điện (Ưu tiên biên dịch full 3D), PCCC, XLMB & Setup.
    /// </summary>
    public class NttRevitSidePalette : UserControl
    {
        // Bảng màu chuẩn True OLED Black & Cyberpunk Neon của TaiAiPaletteControl.xaml
        private static readonly SolidColorBrush BgPrimary = new SolidColorBrush(WpfColor.FromRgb(0, 0, 0));
        private static readonly SolidColorBrush BgSurface = new SolidColorBrush(WpfColor.FromRgb(10, 12, 16));
        private static readonly SolidColorBrush BgSubCard = new SolidColorBrush(WpfColor.FromRgb(16, 20, 28));
        private static readonly SolidColorBrush BgHover = new SolidColorBrush(WpfColor.FromRgb(26, 32, 44));
        private static readonly SolidColorBrush BorderDivider = new SolidColorBrush(WpfColor.FromRgb(34, 40, 52));
        private static readonly SolidColorBrush AccentCyan = new SolidColorBrush(WpfColor.FromRgb(0, 229, 255));
        private static readonly SolidColorBrush AccentAmber = new SolidColorBrush(WpfColor.FromRgb(255, 145, 0));
        private static readonly SolidColorBrush TextPrimary = new SolidColorBrush(WpfColor.FromRgb(255, 255, 255));
        private static readonly SolidColorBrush TextSecondary = new SolidColorBrush(WpfColor.FromRgb(160, 168, 180));
        private static readonly SolidColorBrush StatusSuccess = new SolidColorBrush(WpfColor.FromRgb(0, 230, 118));
        private static readonly SolidColorBrush StatusWarning = new SolidColorBrush(WpfColor.FromRgb(255, 214, 0));
        private static readonly SolidColorBrush StatusDanger = new SolidColorBrush(WpfColor.FromRgb(255, 82, 82));
        private static readonly LinearGradientBrush CyberpunkBorder = new LinearGradientBrush(
            new GradientStopCollection
            {
                new GradientStop(WpfColor.FromRgb(0, 229, 255), 0.0),
                new GradientStop(WpfColor.FromRgb(59, 130, 246), 0.5),
                new GradientStop(WpfColor.FromRgb(217, 70, 239), 1.0)
            },
            new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));

        private readonly Func<Func<UIApplication, object>, Task<object>> _runOnRevitAsync;
        private readonly Func<string> _triggerHotReload;
        private readonly Func<bool> _getIsAuthorized;
        private readonly Action<bool> _setIsAuthorized;
        private readonly Func<List<string>> _getRecentLogs;

        // Header / MCP / Setup controls
        private WpfEllipse _dotMcpStatus;
        private TextBlock _txtMcpStatus;
        private Button _btnToggleMcp;
        private Border _pnlQuickSettings;
        private TextBlock _txtStatusFooter;

        // 5 System Nav Buttons & Panels
        private readonly Dictionary<string, Button> _navButtons = new Dictionary<string, Button>();
        private readonly Dictionary<string, UIElement> _systemPanels = new Dictionary<string, UIElement>();

        // Electrical (TMC, Conduit, Lighting, BOQ) inputs
        private WpfComboBox _cbTmcWidth;
        private WpfComboBox _cbTmcHeight;
        private WpfTextBox _txtTmcSpacing;
        private WpfTextBox _txtTmcElevation;

        private WpfComboBox _cbConduitType;
        private WpfComboBox _cbConduitDia;
        private WpfTextBox _txtConduitElev;
        private WpfTextBox _txtConduitClampSp;
        private CheckBox _chkConduitClamps;

        private WpfTextBox _txtLightStepX;
        private WpfTextBox _txtLightStepY;
        private WpfTextBox _txtLightElev;
        private WpfComboBox _cbElecDevice;

        private RadioButton _rbMeters;
        private DataGrid _dgElecBoq;
        private TextBlock _txtBoqSummary;
        private WpfComboBox _cbAutoTagCat;

        // Other systems inputs
        private WpfTextBox _txtDuctW, _txtDuctH, _txtDuctElev;
        private WpfTextBox _txtPipeD, _txtPipeElev;
        private WpfTextBox _txtFirePipeD, _txtFireElev;
        private WpfTextBox _txtBatchElev, _txtClashOffset;

        public NttRevitSidePalette(
            Func<Func<UIApplication, object>, Task<object>> runOnRevitAsync,
            Func<string> triggerHotReload,
            Func<bool> getIsAuthorized,
            Action<bool> setIsAuthorized,
            Func<List<string>> getRecentLogs)
        {
            _runOnRevitAsync = runOnRevitAsync;
            _triggerHotReload = triggerHotReload;
            _getIsAuthorized = getIsAuthorized;
            _setIsAuthorized = setIsAuthorized;
            _getRecentLogs = getRecentLogs;

            Background = BgPrimary;
            Foreground = TextPrimary;
            FontFamily = new FontFamily("Segoe UI, Roboto, sans-serif");
            FontSize = 11.5;

            BuildRootLayout();
            SwitchSystem("ELEC");
            RefreshMcpHeader();
        }

        private void BuildRootLayout()
        {
            var root = new WpfGrid { Margin = new Thickness(8, 8, 8, 6) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 0: Header Banner
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 1: Scrollable Body
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 2: Status Footer

            // =========================================================================
            // 0. HEADER BANNER (NTT TOOLS PRO MEP — CLONE TAIAIPALETTECONTROL)
            // =========================================================================
            var headerCard = MakeNeonCard(12, new Thickness(10, 9, 10, 9), new Thickness(0, 0, 0, 8));
            var hGrid = new WpfGrid();
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel();
            var titleRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock { Text = "⚡ ", FontSize = 14, Foreground = AccentCyan, VerticalAlignment = VerticalAlignment.Center });
            titleRow.Children.Add(new TextBlock { Text = "NTT TOOLS", FontWeight = FontWeights.Bold, FontSize = 14, Foreground = TextPrimary, VerticalAlignment = VerticalAlignment.Center });
            var proBadge = new Border { Background = AccentCyan, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            proBadge.Child = new TextBlock { Text = "PRO MEP", FontSize = 8.5, FontWeight = FontWeights.Black, Foreground = BgPrimary };
            titleRow.Children.Add(proBadge);
            titleStack.Children.Add(titleRow);

            titleStack.Children.Add(new TextBlock
            {
                Text = "TRỢ LÝ KỸ THUẬT CƠ ĐIỆN MEP AI (REVIT)",
                FontSize = 9.5,
                Foreground = AccentCyan,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 2, 0, 0)
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = "Kỹ sư: Nguyễn Tấn Tài • " + CoreEntryPoint.VersionTag,
                FontSize = 9,
                Foreground = TextSecondary,
                Margin = new Thickness(0, 1, 0, 0)
            });
            hGrid.Children.Add(titleStack);

            var topBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var btnReload = MakeIconSquareBtn("🔄", "Hot-Reload nóng giao diện & code mới nhất (KHÔNG cần tắt Revit!)", (s, e) =>
            {
                string msg = _triggerHotReload?.Invoke() ?? "Hot-Reload hoàn tất!";
                SetStatus(msg);
            });
            btnReload.Margin = new Thickness(0, 0, 4, 0);
            var btnSettings = MakeIconSquareBtn("⚙️", "Mở/Ẩn Bảng Setup Nhanh Revit (Hệ Mét mm, Hiện Full Hệ Điện, 3D, Nạp 72 Family)", (s, e) =>
            {
                _pnlQuickSettings.Visibility = _pnlQuickSettings.Visibility == System.Windows.Visibility.Visible
                    ? System.Windows.Visibility.Collapsed
                    : System.Windows.Visibility.Visible;
            });
            topBtns.Children.Add(btnReload);
            topBtns.Children.Add(btnSettings);
            WpfGrid.SetColumn(topBtns, 1);
            hGrid.Children.Add(topBtns);

            headerCard.Child = hGrid;
            WpfGrid.SetRow(headerCard, 0);
            root.Children.Add(headerCard);

            // =========================================================================
            // 1. SCROLLABLE BODY
            // =========================================================================
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var body = new StackPanel { Margin = new Thickness(0, 0, 2, 0) };

            // --- 1A. AI MCP REMOTE CONTROL CARD ---
            var mcpCard = MakeNeonCard(10, new Thickness(10, 8, 10, 8), new Thickness(0, 0, 0, 8));
            var mcpGrid = new WpfGrid();
            mcpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            mcpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            mcpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            mcpGrid.Children.Add(new TextBlock { Text = "🤖", FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });

            var mcpInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            mcpInfo.Children.Add(new TextBlock { Text = "AI MCP REMOTE CONTROL (5006)", FontWeight = FontWeights.Bold, FontSize = 10.5, Foreground = AccentCyan });
            var stRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            _dotMcpStatus = new WpfEllipse { Width = 8, Height = 8, Fill = StatusSuccess, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
            _txtMcpStatus = new TextBlock { Text = "Đang mở quyền AI", FontSize = 9.5, Foreground = TextSecondary };
            stRow.Children.Add(_dotMcpStatus);
            stRow.Children.Add(_txtMcpStatus);
            mcpInfo.Children.Add(stRow);
            WpfGrid.SetColumn(mcpInfo, 1);
            mcpGrid.Children.Add(mcpInfo);

            _btnToggleMcp = MakeCompactBtn("KHÓA", WpfColor.FromRgb(220, 38, 38), (s, e) =>
            {
                bool next = !(_getIsAuthorized?.Invoke() ?? true);
                _setIsAuthorized?.Invoke(next);
                RefreshMcpHeader();
                SetStatus(next ? "Đã MỞ KHÓA quyền AI điều khiển Revit (Port 5006)." : "Đã KHÓA quyền điều khiển AI.");
            });
            WpfGrid.SetColumn(_btnToggleMcp, 2);
            mcpGrid.Children.Add(_btnToggleMcp);
            mcpCard.Child = mcpGrid;
            body.Children.Add(mcpCard);

            // --- 1B. QUICK VIEW SWITCHER BAR (2D / 3D / HIỆN FULL) ---
            var viewBar = new WpfGrid { Margin = new Thickness(0, 0, 0, 8) };
            for (int c = 0; c < 5; c++)
                viewBar.ColumnDefinitions.Add(new ColumnDefinition { Width = (c % 2 == 0) ? new GridLength(1, GridUnitType.Star) : new GridLength(5) });

            var btn2D = MakeSolidBtn("📐 Về 2D", WpfColor.FromRgb(0, 131, 143), Colors.White, () =>
                RunRevit(ui => RevitQuickSetupEngine.OpenOrCreateElectrical2DPlanView(ui.ActiveUIDocument)));
            btn2D.Margin = new Thickness(0);
            WpfGrid.SetColumn(btn2D, 0);

            var btn3D = MakeSolidBtn("🧊 Sang 3D", WpfColor.FromRgb(37, 99, 235), Colors.White, () =>
                RunRevit(ui => RevitQuickSetupEngine.OpenOrCreateElectrical3DView(ui.ActiveUIDocument)));
            btn3D.Margin = new Thickness(0);
            WpfGrid.SetColumn(btn3D, 2);

            var btnShow = MakeSolidBtn("👁 Hiện Full", WpfColor.FromRgb(16, 185, 129), Colors.Black, () =>
                RunRevit(ui => RevitQuickSetupEngine.FixActiveViewShowAllElectrical(ui.ActiveUIDocument.Document)));
            btnShow.Margin = new Thickness(0);
            WpfGrid.SetColumn(btnShow, 4);

            viewBar.Children.Add(btn2D);
            viewBar.Children.Add(btn3D);
            viewBar.Children.Add(btnShow);
            body.Children.Add(viewBar);

            // --- 1B2. QUICK SETUP PANEL (COLLAPSED BY DEFAULT, TOGGLED VIA ⚙️) ---
            _pnlQuickSettings = BuildQuickSettingsCard();
            _pnlQuickSettings.Visibility = System.Windows.Visibility.Collapsed;
            body.Children.Add(_pnlQuickSettings);

            // --- 1C. 5-BUTTON MEP SYSTEM SELECTOR CARD (EXACT 1:1:1:1:1 GRID) ---
            var navCard = MakeNeonCard(10, new Thickness(9, 8, 9, 9), new Thickness(0, 0, 0, 8));
            var navStack = new StackPanel();
            var navHead = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            navHead.Children.Add(new TextBlock { Text = "🏗️ TRUY CẬP PHÂN HỆ CƠ ĐIỆN (MEP)", FontWeight = FontWeights.Bold, FontSize = 11, Foreground = AccentCyan });
            navStack.Children.Add(navHead);

            var navGrid = new WpfGrid();
            for (int c = 0; c < 9; c++)
                navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = (c % 2 == 0) ? new GridLength(1, GridUnitType.Star) : new GridLength(3) });

            AddNavBtn(navGrid, 0, "HVAC", "❄️", "ĐHKK", false);
            AddNavBtn(navGrid, 2, "PLUMB", "💧", "Cấp Thoát", false);
            AddNavBtn(navGrid, 4, "ELEC", "⚡", "Hệ Điện", true);
            AddNavBtn(navGrid, 6, "FIRE", "🔥", "PCCC", false);
            AddNavBtn(navGrid, 8, "XLMB", "📐", "XLMB", false);

            navStack.Children.Add(navGrid);
            navCard.Child = navStack;
            body.Children.Add(navCard);

            // --- 1D. ALL 5 SYSTEM PANELS ---
            var pElec = BuildElectricalModulePanel();
            var pHvac = BuildHvacModulePanel();
            var pPlumb = BuildPlumbingModulePanel();
            var pFire = BuildFireModulePanel();
            var pXlmb = BuildXlmbAndSetupPanel();

            _systemPanels["ELEC"] = pElec;
            _systemPanels["HVAC"] = pHvac;
            _systemPanels["PLUMB"] = pPlumb;
            _systemPanels["FIRE"] = pFire;
            _systemPanels["XLMB"] = pXlmb;

            foreach (var p in _systemPanels.Values) body.Children.Add(p);

            scroll.Content = body;
            WpfGrid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            // =========================================================================
            // 2. STATUS BAR FOOTER
            // =========================================================================
            var foot = new Border
            {
                Background = BgSubCard,
                BorderBrush = BorderDivider,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 6, 0, 0)
            };
            _txtStatusFooter = new TextBlock
            {
                Text = "⚡ Hệ Điện sẵn sàng! Chọn kích thước WxH rồi bấm Khay Cáp / Trunking / Thang.",
                FontSize = 10.5,
                Foreground = StatusSuccess,
                TextWrapping = TextWrapping.Wrap
            };
            foot.Child = _txtStatusFooter;
            WpfGrid.SetRow(foot, 2);
            root.Children.Add(foot);

            Content = root;
        }

        // =========================================================================
        // PHÂN HỆ ƯU TIÊN #1: ⚡ HỆ ĐIỆN (FULL REVIT 3D PORT TỪ TAIAIADDIN)
        // =========================================================================
        private UIElement BuildElectricalModulePanel()
        {
            var container = new StackPanel();

            // --- ACCORDION 1: THIẾT KẾ & VẼ THANG MÁNG CÁP (TMC) ---
            var tmcBody = new StackPanel();

            // Nút Hero Xanh Ngọc viền Cyan (clone nút LIVE JIG)
            tmcBody.Children.Add(MakeHeroButton(
                "⚡", "VẼ THANG MÁNG CÁP 3D (CHỌN ĐIỂM)",
                "Click điểm 1 rồi rê chuột kéo thả 3D tức thì -> Tự bo Co vát góc VN chuẩn thực tế",
                "3D LIVE", WpfColor.FromRgb(0, 77, 64), AccentCyan,
                () => RunDrawTmc("TRUNKING")));

            // Kích thước W x H
            var whGrid = MakeTwoColGrid();
            _cbTmcWidth = MakeDarkCombo(new[] { "100", "150", "200", "250", "300", "350", "400", "450", "500", "600", "800", "1000" }, 4);
            _cbTmcHeight = MakeDarkCombo(new[] { "50", "75", "100", "150", "200" }, 2);
            whGrid.Children.Add(WrapLabeled("Bề rộng W (mm):", _cbTmcWidth, 0));
            whGrid.Children.Add(WrapLabeled("Chiều cao H (mm):", _cbTmcHeight, 2));
            tmcBody.Children.Add(whGrid);

            // Nút cập nhật kích thước đang chọn (#00838F)
            tmcBody.Children.Add(MakeSolidBtn("🔄 Cập Nhật Cỡ Máng Đang Chọn", WpfColor.FromRgb(0, 131, 143), Colors.White, () =>
            {
                double w = ReadDoubleCombo(_cbTmcWidth, 300);
                double h = ReadDoubleCombo(_cbTmcHeight, 100);
                double el = ReadDoubleBox(_txtTmcElevation, 2700);
                RunRevit(ui => RevitElectricalInteractiveEngine.UpdateSelectedCableTrays(ui.ActiveUIDocument, w, h, el));
            }));

            // Khoảng cách giá treo (dùng khi bấm thủ công) & Cao độ EL
            var specGrid = MakeTwoColGrid();
            _txtTmcSpacing = MakeDarkTextBox("1.5");
            _txtTmcElevation = MakeDarkTextBox("2700");
            specGrid.Children.Add(WrapLabeled("Bước giá treo (m):", _txtTmcSpacing, 0));
            specGrid.Children.Add(WrapLabeled("Cao độ EL (mm):", _txtTmcElevation, 2));
            tmcBody.Children.Add(specGrid);

            // 3 Nút Cyan 1 hàng ngang: Khay Cáp [KC] | Trunking [TK] | Thang [TC]
            var row3 = new WpfGrid { Margin = new Thickness(0, 3, 0, 7) };
            for (int c = 0; c < 5; c++)
                row3.ColumnDefinitions.Add(new ColumnDefinition { Width = (c % 2 == 0) ? new GridLength(1, GridUnitType.Star) : new GridLength(5) });

            row3.Children.Add(MakeCyanTriBtn("📐", "Khay Cáp [KC]", 0, () => RunDrawTmc("TRAY")));
            row3.Children.Add(MakeCyanTriBtn("⚡", "Trunking [TK]", 2, () => RunDrawTmc("TRUNKING")));
            row3.Children.Add(MakeCyanTriBtn("🚀", "Thang [TC]", 4, () => RunDrawTmc("LADDER")));
            tmcBody.Children.Add(row3);

            // Nút cam #E65100: Vẽ Tuyến TMC Theo Nét Line / CAD Link Đang Chọn
            tmcBody.Children.Add(MakeSolidBtn("📐 Vẽ TMC Theo Line / CAD Link", WpfColor.FromRgb(230, 81, 0), Colors.White, () =>
            {
                double w = ReadDoubleCombo(_cbTmcWidth, 300);
                double h = ReadDoubleCombo(_cbTmcHeight, 100);
                double el = ReadDoubleBox(_txtTmcElevation, 2700);
                double sp = ReadDoubleBox(_txtTmcSpacing, 1.5);
                RunRevit(ui => RevitElectricalInteractiveEngine.RouteCableTrayAlongSelectedLines(ui.ActiveUIDocument, "TRUNKING", w, h, el, sp, false));
            }));

            var subRow = MakeTwoColGrid();
            var bSup = MakeOutlineBtn("🪜 Rải Giá Treo", () =>
            {
                double sp = ReadDoubleBox(_txtTmcSpacing, 1.5);
                RunRevit(ui => RevitElectricalInteractiveEngine.InsertSupportsOnSelectedTrays(ui.ActiveUIDocument, sp));
            });
            WpfGrid.SetColumn(bSup, 0);
            var bConn = MakeOutlineBtn("🔗 Nối Co / Tê Máng", () => RunRevit(ui =>
            {
                var ids = ui.ActiveUIDocument.Selection.GetElementIds().Select(x => x.Value).ToArray();
                if (ids.Length < 2) return "Chọn 2 hoặc 3 đoạn máng trước khi bấm nối!";
                using var j = JsonDocument.Parse(JsonSerializer.Serialize(new { element_ids = ids }));
                return JsonSerializer.Serialize(RevitMepDrawEngine.ConnectMepElements(ui.ActiveUIDocument.Document, j.RootElement));
            }));
            WpfGrid.SetColumn(bConn, 2);
            subRow.Children.Add(bSup);
            subRow.Children.Add(bConn);
            tmcBody.Children.Add(subRow);

            var subRow2 = MakeTwoColGrid();
            var bMesh = MakeOutlineBtn("🕸️ Vẽ Máng Lưới", () => RunDrawTmc("WIREMESH"));
            WpfGrid.SetColumn(bMesh, 0);
            var bLib = MakeOutlineBtn("⚡ Nạp 72 Family VN", () => RunRevit(ui => RevitQuickSetupEngine.LoadAllVnElectricalFamilies(ui.ActiveUIDocument.Document)));
            WpfGrid.SetColumn(bLib, 2);
            subRow2.Children.Add(bMesh);
            subRow2.Children.Add(bLib);
            tmcBody.Children.Add(subRow2);

            container.Children.Add(MakeAccordion("⚡ THANG MÁNG CÁP (TMC)", "3D", AccentAmber, tmcBody, isExpanded: true));

            // --- ACCORDION 2: THIẾT KẾ & VẼ ỐNG ĐIỆN CỨNG & RUỘT GÀ (CONDUIT 3D) ---
            var cndBody = new StackPanel();
            _cbConduitType = MakeDarkCombo(new[]
            {
                "uPVC Chiếu Sáng (CS)",
                "uPVC Ổ Cắm (OC)",
                "uPVC Điện Nhẹ (ELV)",
                "Ống Thép Trơn EMT",
                "Ống Thép Ren IMC",
                "Ống Thép Dày RMC",
                "Ống Thép Báo Cháy",
                "Ống Ruột Gà Lõi Thép",
                "Ống Xoắn HDPE Đi Ngầm"
            }, 0);
            cndBody.Children.Add(WrapLabeled("Chủng loại ống điện (9 hệ VN):", _cbConduitType, 0));

            var cndDim = new WpfGrid { Margin = new Thickness(0, 0, 0, 4) };
            for (int c = 0; c < 5; c++)
                cndDim.ColumnDefinitions.Add(new ColumnDefinition { Width = (c % 2 == 0) ? new GridLength(1, GridUnitType.Star) : new GridLength(5) });
            _cbConduitDia = MakeDarkCombo(new[] { "16", "20", "25", "32", "40", "50", "65", "80", "100" }, 1);
            _txtConduitElev = MakeDarkTextBox("2750");
            _txtConduitClampSp = MakeDarkTextBox("1.2");
            cndDim.Children.Add(WrapLabeled("Cỡ ống D (mm):", _cbConduitDia, 0));
            cndDim.Children.Add(WrapLabeled("Cao độ (mm):", _txtConduitElev, 2));
            cndDim.Children.Add(WrapLabeled("Bước kẹp (m):", _txtConduitClampSp, 4));
            cndBody.Children.Add(cndDim);

            _chkConduitClamps = new CheckBox { Content = "Tự động rải Kẹp Omega khi vẽ ống", IsChecked = false, Foreground = TextPrimary, FontSize = 10.5, Margin = new Thickness(0, 0, 0, 6) };
            cndBody.Children.Add(_chkConduitClamps);

            // 2 Nút chính y hệt AutoCAD: Ống Cứng [OD] | Ống Ruột Gà [RG]
            var cndDrawRow = MakeTwoColGrid();
            var bRigid = MakeSolidBtn("🔌 Ống Cứng [OD]", WpfColor.FromRgb(0, 229, 255), Colors.Black, () =>
            {
                string typeKw = (_cbConduitType.SelectedItem?.ToString() ?? "uPVC").Split('(')[0].Trim();
                double dia = ReadDoubleCombo(_cbConduitDia, 20);
                double el = ReadDoubleBox(_txtConduitElev, 2750);
                double sp = ReadDoubleBox(_txtConduitClampSp, 1.2);
                bool cl = _chkConduitClamps?.IsChecked == true;
                RunRevit(ui => RevitElectricalInteractiveEngine.DrawConduitInteractive(ui, typeKw, dia, el, cl, sp));
            });
            WpfGrid.SetColumn(bRigid, 0);
            var bFlex = MakeSolidBtn("🌀 Ruột Gà [RG]", WpfColor.FromRgb(255, 145, 0), Colors.Black, () =>
            {
                double dia = ReadDoubleCombo(_cbConduitDia, 20);
                double el = ReadDoubleBox(_txtConduitElev, 2750);
                RunRevit(ui => RevitElectricalInteractiveEngine.DrawConduitInteractive(ui, "Ruột Gà", dia, el, false, 1.2));
            });
            WpfGrid.SetColumn(bFlex, 2);
            cndDrawRow.Children.Add(bRigid);
            cndDrawRow.Children.Add(bFlex);
            cndBody.Children.Add(cndDrawRow);

            cndBody.Children.Add(MakeSolidBtn("🔄 Đổi Đường Kính Ống Đang Chọn", WpfColor.FromRgb(0, 131, 143), Colors.White, () =>
            {
                double dia = ReadDoubleCombo(_cbConduitDia, 20);
                double el = ReadDoubleBox(_txtConduitElev, 2750);
                RunRevit(ui => RevitElectricalInteractiveEngine.UpdateSelectedConduits(ui.ActiveUIDocument, dia, el));
            }));

            // Hàng 3 nút phụ kiện ống y hệt CAD: Đầu Nối [DNR] | Hộp Nối [BV] | Kẹp [KCL]
            var cndAcc = new WpfGrid { Margin = new Thickness(0, 0, 0, 2) };
            for (int c = 0; c < 5; c++)
                cndAcc.ColumnDefinitions.Add(new ColumnDefinition { Width = (c % 2 == 0) ? new GridLength(1, GridUnitType.Star) : new GridLength(4) });
            var bDnr = MakeOutlineBtn("🔩 Nối [DNR]", () => RunRevit(ui => { RevitQuickSetupEngine.QuickPlaceFamilyByKeyword(ui.ActiveUIDocument, "DropOut"); return "Đang đặt Đầu nối Máng->Ống (ESC dừng)."; }));
            WpfGrid.SetColumn(bDnr, 0);
            var bBox = MakeOutlineBtn("📦 Hộp [BV]", () => RunRevit(ui => { RevitQuickSetupEngine.QuickPlaceFamilyByKeyword(ui.ActiveUIDocument, "PullBox"); return "Đang đặt Hộp chia ngã / Pull Box (ESC dừng)."; }));
            WpfGrid.SetColumn(bBox, 2);
            var bClamp = MakeOutlineBtn("🔧 Kẹp [KCL]", () => RunRevit(ui => { RevitQuickSetupEngine.QuickPlaceFamilyByKeyword(ui.ActiveUIDocument, "Saddle_Clamp"); return "Đang đặt Kẹp Omega giữ ống (ESC dừng)."; }));
            WpfGrid.SetColumn(bClamp, 4);
            cndAcc.Children.Add(bDnr);
            cndAcc.Children.Add(bBox);
            cndAcc.Children.Add(bClamp);
            cndBody.Children.Add(cndAcc);

            container.Children.Add(MakeAccordion("🔌 ỐNG ĐIỆN & RUỘT GÀ", "9 HỆ VN", AccentCyan, cndBody, isExpanded: false));

            // --- ACCORDION 3: TỦ ĐIỆN (SLD), CHIẾU SÁNG & NỐI DÂY ---
            var eqBody = new StackPanel();
            eqBody.Children.Add(MakeHeroButton(
                "⚡", "Vẽ Sơ Đồ Nguyên Lý Tủ Điện (SLD) & Cân Pha",
                "Tính tải, cân pha L1/L2/L3, chọn MCB/MCCB/Cáp/ΔU% & vẽ SLD vào Revit Drafting View",
                "SLD PRO", WpfColor.FromRgb(230, 81, 0), StatusWarning,
                () =>
                {
                    var sldWin = new RevitSldDesignerWindow(_runOnRevitAsync);
                    sldWin.Show();
                }));

            // Rải lưới đèn tự động 2 góc phòng
            var lgtGrid = new WpfGrid { Margin = new Thickness(0, 0, 0, 6) };
            for (int c = 0; c < 5; c++)
                lgtGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = (c % 2 == 0) ? new GridLength(1, GridUnitType.Star) : new GridLength(5) });
            _txtLightStepX = MakeDarkTextBox("2400");
            _txtLightStepY = MakeDarkTextBox("2400");
            _txtLightElev = MakeDarkTextBox("2800");
            lgtGrid.Children.Add(WrapLabeled("Bước X (mm):", _txtLightStepX, 0));
            lgtGrid.Children.Add(WrapLabeled("Bước Y (mm):", _txtLightStepY, 2));
            lgtGrid.Children.Add(WrapLabeled("Cao độ (mm):", _txtLightElev, 4));
            eqBody.Children.Add(lgtGrid);

            eqBody.Children.Add(MakeHeroButton(
                "💡", "Rải Lưới Đèn LED Tự Động (Pick 2 Góc Phòng)",
                "Chọn 2 góc chéo bất kỳ -> Tự chia đều & rải ma trận đèn LED tại cao độ trần",
                "AUTO", WpfColor.FromRgb(106, 27, 154), new SolidColorBrush(WpfColor.FromRgb(225, 190, 231)),
                () =>
                {
                    double sx = ReadDoubleBox(_txtLightStepX, 2400);
                    double sy = ReadDoubleBox(_txtLightStepY, 2400);
                    double el = ReadDoubleBox(_txtLightElev, 2800);
                    RunRevit(ui => RevitElectricalInteractiveEngine.LayoutGridByTwoCorners(ui.ActiveUIDocument, "Light_Downlight", sx, sy, el));
                }));

            // Nối dây mạch đèn / ổ cắm cong đẹp mắt trên mặt bằng 2D
            eqBody.Children.Add(MakeSolidBtn("〰️ Nối Dây Cong Mạch Đèn / Ổ Cắm", WpfColor.FromRgb(0, 121, 107), Colors.White, () =>
                RunRevit(ui => RevitElectricalInteractiveEngine.ConnectSelectedFixturesWithArcWire(ui.ActiveUIDocument))));

            _cbElecDevice = MakeDarkCombo(new[]
            {
                "VN_E_Panel_MSB_ATS_Standing | Tủ Điện Tổng MSB / ATS / Tụ Bù / DB",
                "VN_E_Light_Downlight_LED | Đèn LED Downlight D90-D200",
                "M_Plain Recessed Lighting | Đèn LED Panel 600x600 / 300x1200",
                "VN_E_Light_LED_Batten | Đèn LED Tuýp / Batten IP65",
                "VN_E_Light_Exit_Sign | Đèn Chỉ Dẫn Thoát Hiểm EXIT",
                "VN_E_Light_Emergency_Twin | Đèn Sự Cố 2 Mắt Cóc",
                "M_Duplex Receptacle | Ổ Cắm Đôi Dân Dụng / GFCI",
                "VN_E_Socket_Industrial_IP66 | Ổ Cắm IP66 / 3 Pha Công Nghiệp",
                "M_Lighting Switches | Công Tắc Đèn 1/2/3 Chiều",
                "VN_E_Earthing_TestBox | Hộp Kiểm Tra Tiếp Địa",
                "VN_E_CableTray_WallBracket | Tay Đỡ Công Xôn Tường",
                "VN_E_CableTray_EndCap | Nắp Bịt Đầu Máng Cáp"
            }, 0);
            eqBody.Children.Add(WrapLabeled("Đặt nhanh thiết bị / phụ kiện Điện VN:", _cbElecDevice, 0));
            eqBody.Children.Add(MakeSolidBtn("📍 Đặt Thiết Bị Đang Chọn Vào Revit", WpfColor.FromRgb(0, 180, 120), Colors.Black, () =>
            {
                string key = (_cbElecDevice.SelectedItem?.ToString() ?? "").Split('|')[0].Trim();
                RunRevit(ui => { RevitQuickSetupEngine.QuickPlaceFamilyByKeyword(ui.ActiveUIDocument, key); return $"Đang đặt '{key}' (Click đặt, ESC dừng)."; });
            }));

            container.Children.Add(MakeAccordion("⚡ TỦ ĐIỆN (SLD) & CHIẾU SÁNG", "PRO", StatusSuccess, eqBody, isExpanded: false));

            // --- ACCORDION 4: BÓC TÁCH KHỐI LƯỢNG & AUTO TAG ---
            var boqBody = new StackPanel();
            var unitRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            unitRow.Children.Add(new TextBlock { Text = "Đơn vị:", Foreground = TextSecondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            _rbMeters = new RadioButton { Content = "Mét (m)", IsChecked = true, Foreground = TextPrimary, Margin = new Thickness(0, 0, 12, 0) };
            var rbMm = new RadioButton { Content = "Milimét (mm)", Foreground = TextPrimary };
            unitRow.Children.Add(_rbMeters);
            unitRow.Children.Add(rbMm);
            boqBody.Children.Add(unitRow);

            boqBody.Children.Add(MakeSolidBtn("🔍 Quét Khối Lượng Hệ Điện", WpfColor.FromRgb(0, 229, 255), Colors.Black, () =>
            {
                bool useM = _rbMeters.IsChecked == true;
                RunRevit(ui =>
                {
                    var rows = RevitElectricalInteractiveEngine.ScanElectricalBoqRows(ui.ActiveUIDocument.Document, useM);
                    int totCnt = rows.Sum(r => r.Count);
                    double totLen = rows.Sum(r => r.LengthM);
                    Dispatcher.Invoke(() =>
                    {
                        _dgElecBoq.ItemsSource = null;
                        _dgElecBoq.ItemsSource = rows;
                        _txtBoqSummary.Text = $"Tổng: {totCnt} đối tượng | Chiều dài tuyến: {(useM ? $"{totLen:F2} m" : $"{totLen * 1000:N0} mm")}";
                    });
                    return $"Đã quét xong {totCnt} đối tượng Hệ Điện ({rows.Count} chủng loại).";
                });
            }));

            _txtBoqSummary = new TextBlock { Text = "Chưa quét dữ liệu.", FontSize = 10.5, Foreground = AccentAmber, Margin = new Thickness(0, 2, 0, 4), FontWeight = FontWeights.SemiBold };
            boqBody.Children.Add(_txtBoqSummary);

            _dgElecBoq = new DataGrid
            {
                Height = 145,
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                Background = BgSubCard,
                RowBackground = BgSurface,
                AlternatingRowBackground = BgSubCard,
                Foreground = TextPrimary,
                BorderBrush = BorderDivider,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HorizontalGridLinesBrush = BorderDivider,
                FontSize = 10,
                RowHeight = 22,
                Margin = new Thickness(0, 0, 0, 6)
            };
            _dgElecBoq.Columns.Add(new DataGridTextColumn { Header = "#", Binding = new WpfBinding("Stt"), Width = 26 });
            _dgElecBoq.Columns.Add(new DataGridTextColumn { Header = "Chủng loại", Binding = new WpfBinding("TypeName"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            _dgElecBoq.Columns.Add(new DataGridTextColumn { Header = "SL", Binding = new WpfBinding("Count"), Width = 34 });
            _dgElecBoq.Columns.Add(new DataGridTextColumn { Header = "Dài", Binding = new WpfBinding("LengthText"), Width = 58 });
            boqBody.Children.Add(_dgElecBoq);

            _cbAutoTagCat = MakeDarkCombo(new[] { "Cable Trays", "Conduits", "Lighting Fixtures", "Electrical Equipment", "Electrical Fixtures" }, 0);
            boqBody.Children.Add(WrapLabeled("Category Auto Tag trên View 2D:", _cbAutoTagCat, 0));

            var tagBoqRow = MakeTwoColGrid();
            var bTag = MakeOutlineBtn("🏷 Auto Tag View", () =>
            {
                string cat = _cbAutoTagCat.SelectedItem?.ToString() ?? "Cable Trays";
                RunRevit(ui =>
                {
                    using var j = JsonDocument.Parse(JsonSerializer.Serialize(new { category = cat, add_leader = true, offset_mm = 300 }));
                    return JsonSerializer.Serialize(RevitDocsBoqEngine.AutoTagView(ui.ActiveUIDocument.Document, j.RootElement));
                });
            });
            WpfGrid.SetColumn(bTag, 0);
            var bCsv = MakeSolidBtn("📋 Xuất BOQ Excel", WpfColor.FromRgb(230, 81, 0), Colors.White, () => ExportBoqAction(""));
            WpfGrid.SetColumn(bCsv, 2);
            tagBoqRow.Children.Add(bTag);
            tagBoqRow.Children.Add(bCsv);
            boqBody.Children.Add(tagBoqRow);

            container.Children.Add(MakeAccordion("📊 BÓC TÁCH BOQ & AUTO TAG", "EXCEL", AccentCyan, boqBody, isExpanded: false));

            return container;
        }

        // =========================================================================
        // PHÂN HỆ 2: ❄️ ĐHKK (HVAC)
        // =========================================================================
        private UIElement BuildHvacModulePanel()
        {
            var body = new StackPanel();
            var g = new WpfGrid { Margin = new Thickness(0, 0, 0, 6) };
            for (int c = 0; c < 5; c++)
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = (c % 2 == 0) ? new GridLength(1, GridUnitType.Star) : new GridLength(5) });
            _txtDuctW = MakeDarkTextBox("400");
            _txtDuctH = MakeDarkTextBox("250");
            _txtDuctElev = MakeDarkTextBox("3100");
            g.Children.Add(WrapLabeled("Rộng W:", _txtDuctW, 0));
            g.Children.Add(WrapLabeled("Cao H:", _txtDuctH, 2));
            g.Children.Add(WrapLabeled("EL (mm):", _txtDuctElev, 4));
            body.Children.Add(g);

            body.Children.Add(MakeSolidBtn("❄️ Vẽ Tuyến Ống Gió 3D (Chọn Điểm + Tự Bo Co)", WpfColor.FromRgb(0, 229, 255), Colors.Black, () =>
            {
                double w = ReadDoubleBox(_txtDuctW, 400), h = ReadDoubleBox(_txtDuctH, 250), el = ReadDoubleBox(_txtDuctElev, 3100);
                RunRevit(ui => RevitElectricalInteractiveEngine.DrawMepCurveInteractive(ui, "HVAC", w, h, el));
            }));
            body.Children.Add(MakeOutlineBtn("⬆ Bẻ Né Va Chạm Ống Gió 45° (+350mm)", () => RunAvoidClash(350, true)));
            body.Children.Add(MakeOutlineBtn("🏷 Auto Tag Ống Gió View Hiện Hành", () => RunAutoTag("Ducts")));
            body.Children.Add(MakeOutlineBtn("📊 Xuất Bảng BOQ HVAC Ra Excel", () => ExportBoqAction("Duct")));

            return MakeAccordion("❄️ PHÂN HỆ ĐIỀU HÒA KHÔNG KHÍ (ĐHKK)", "REVIT 3D", AccentCyan, body, isExpanded: true);
        }

        // =========================================================================
        // PHÂN HỆ 3: 💧 CẤP THOÁT NƯỚC (PLUMBING)
        // =========================================================================
        private UIElement BuildPlumbingModulePanel()
        {
            var body = new StackPanel();
            var g = MakeTwoColGrid();
            _txtPipeD = MakeDarkTextBox("50");
            _txtPipeElev = MakeDarkTextBox("2950");
            g.Children.Add(WrapLabeled("Đường kính DN (mm):", _txtPipeD, 0));
            g.Children.Add(WrapLabeled("Cao độ EL (mm):", _txtPipeElev, 2));
            body.Children.Add(g);

            body.Children.Add(MakeSolidBtn("💧 Vẽ Tuyến Ống Nước 3D (Chọn Điểm + Tự Bo Co)", WpfColor.FromRgb(59, 130, 246), Colors.White, () =>
            {
                double d = ReadDoubleBox(_txtPipeD, 50), el = ReadDoubleBox(_txtPipeElev, 2950);
                RunRevit(ui => RevitElectricalInteractiveEngine.DrawMepCurveInteractive(ui, "PLUMBING", d, 0, el));
            }));
            body.Children.Add(MakeOutlineBtn("⬇ Bẻ Né Va Chạm Ống Nước 45° (-350mm)", () => RunAvoidClash(350, false)));
            body.Children.Add(MakeOutlineBtn("🏷 Auto Tag Ống Nước View Hiện Hành", () => RunAutoTag("Pipes")));
            body.Children.Add(MakeOutlineBtn("📊 Xuất Bảng BOQ Cấp Thoát Nước Ra Excel", () => ExportBoqAction("Pipe")));

            return MakeAccordion("💧 PHÂN HỆ CẤP THOÁT NƯỚC (PLUMBING)", "REVIT 3D", new SolidColorBrush(WpfColor.FromRgb(59, 130, 246)), body, isExpanded: true);
        }

        // =========================================================================
        // PHÂN HỆ 4: 🔥 PCCC (FIRE PROTECTION)
        // =========================================================================
        private UIElement BuildFireModulePanel()
        {
            var body = new StackPanel();
            var g = MakeTwoColGrid();
            _txtFirePipeD = MakeDarkTextBox("65");
            _txtFireElev = MakeDarkTextBox("3000");
            g.Children.Add(WrapLabeled("Ống Chữa Cháy DN:", _txtFirePipeD, 0));
            g.Children.Add(WrapLabeled("Cao độ EL (mm):", _txtFireElev, 2));
            body.Children.Add(g);

            body.Children.Add(MakeSolidBtn("🔥 Vẽ Ống Chữa Cháy 3D (Chọn Điểm + Tự Bo Co)", WpfColor.FromRgb(220, 38, 38), Colors.White, () =>
            {
                double d = ReadDoubleBox(_txtFirePipeD, 65), el = ReadDoubleBox(_txtFireElev, 3000);
                RunRevit(ui => RevitElectricalInteractiveEngine.DrawMepCurveInteractive(ui, "FIRE", d, 0, el));
            }));
            body.Children.Add(MakeOutlineBtn("🔔 Đặt Đầu Báo Khói Quang (Fire Alarm)", () =>
                RunRevit(ui => { RevitQuickSetupEngine.QuickPlaceFamilyByKeyword(ui.ActiveUIDocument, "SmokeDetector"); return "Đang đặt Đầu báo khói quang (ESC dừng)."; })));
            body.Children.Add(MakeOutlineBtn("🚨 Đặt Tổ Hợp Chuông Đèn Nút Nhấn MCP", () =>
                RunRevit(ui => { RevitQuickSetupEngine.QuickPlaceFamilyByKeyword(ui.ActiveUIDocument, "Bell_Strobe_MCP"); return "Đang đặt Tổ hợp báo cháy MCP (ESC dừng)."; })));
            body.Children.Add(MakeOutlineBtn("📊 Xuất Bảng BOQ PCCC Ra Excel", () => ExportBoqAction("Fire")));

            return MakeAccordion("🔥 PHÂN HỆ PHÒNG CHÁY CHỮA CHÁY (PCCC)", "REVIT 3D", StatusDanger, body, isExpanded: true);
        }

        // =========================================================================
        // PHÂN HỆ 5: 📐 XLMB & SETUP CƠ BẢN + SỬA NHANH HÀNG LOẠT
        // =========================================================================
        private UIElement BuildXlmbAndSetupPanel()
        {
            var container = new StackPanel();
            container.Children.Add(BuildQuickSettingsCard());

            var editBody = new StackPanel();
            var eRow = MakeTwoColGrid();
            _txtBatchElev = MakeDarkTextBox("3000");
            _txtClashOffset = MakeDarkTextBox("350");
            eRow.Children.Add(WrapLabeled("Cao độ hàng loạt (mm):", _txtBatchElev, 0));
            eRow.Children.Add(WrapLabeled("Độ cao né 45° (mm):", _txtClashOffset, 2));
            editBody.Children.Add(eRow);

            editBody.Children.Add(MakeSolidBtn("📐 Áp Cao Độ Hàng Loạt Cho Đối Tượng Chọn", WpfColor.FromRgb(124, 58, 237), Colors.White, () =>
            {
                double mm = ReadDoubleBox(_txtBatchElev, 3000);
                RunRevit(ui =>
                {
                    using var j = JsonDocument.Parse(JsonSerializer.Serialize(new { elevation_mm = mm }));
                    return JsonSerializer.Serialize(RevitBatchEditEngine.SetElevation(ui.ActiveUIDocument.Document, ui.ActiveUIDocument, j.RootElement));
                });
            }));

            var clRow = MakeTwoColGrid();
            var bUp = MakeOutlineBtn("⬆ Né Lên (+45°)", () => RunAvoidClash(ReadDoubleBox(_txtClashOffset, 350), true));
            WpfGrid.SetColumn(bUp, 0);
            var bDn = MakeOutlineBtn("⬇ Né Xuống (-45°)", () => RunAvoidClash(ReadDoubleBox(_txtClashOffset, 350), false));
            WpfGrid.SetColumn(bDn, 2);
            clRow.Children.Add(bUp);
            clRow.Children.Add(bDn);
            editBody.Children.Add(clRow);

            var mvRow = MakeTwoColGrid();
            var bRot = MakeOutlineBtn("🔄 Xoay 90°", () => RunRevit(ui =>
            {
                using var j = JsonDocument.Parse("{\"mode\":\"rotate\",\"angle_deg\":90}");
                return JsonSerializer.Serialize(RevitBatchEditEngine.MoveRotateCopy(ui.ActiveUIDocument.Document, ui.ActiveUIDocument, j.RootElement));
            }));
            WpfGrid.SetColumn(bRot, 0);
            var bDel = MakeSolidBtn("🗑 Xóa Đang Chọn", WpfColor.FromRgb(185, 28, 28), Colors.White, () => RunRevit(ui =>
            {
                using var j = JsonDocument.Parse("{}");
                return JsonSerializer.Serialize(RevitBatchEditEngine.DeleteElements(ui.ActiveUIDocument.Document, ui.ActiveUIDocument, j.RootElement));
            }));
            WpfGrid.SetColumn(bDel, 2);
            mvRow.Children.Add(bRot);
            mvRow.Children.Add(bDel);
            editBody.Children.Add(mvRow);

            container.Children.Add(MakeAccordion("🛠️ CHỈNH SỬA & NÉ VA CHẠM HÀNG LOẠT", "PRO", AccentCyan, editBody, isExpanded: true));
            return container;
        }

        private Border BuildQuickSettingsCard()
        {
            var card = MakeNeonCard(10, new Thickness(9, 8, 9, 8), new Thickness(0, 0, 0, 8));
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = "⚙️ SETUP NHANH REVIT CHO NGƯỜI MỚI (1-CLICK)", FontWeight = FontWeights.Bold, FontSize = 11, Foreground = AccentCyan, Margin = new Thickness(0, 0, 0, 6) });
            sp.Children.Add(MakeSolidBtn("📏 1. Đổi Đơn Vị Sang Hệ Mét (mm / m²)", WpfColor.FromRgb(14, 116, 144), Colors.White,
                () => RunRevit(ui => RevitQuickSetupEngine.SetProjectUnitsToMillimeters(ui.ActiveUIDocument.Document))));
            sp.Children.Add(MakeSolidBtn("👁 2. Hiện Full Hệ Điện Trên View Đang Mở", WpfColor.FromRgb(0, 150, 100), Colors.White,
                () => RunRevit(ui => RevitQuickSetupEngine.FixActiveViewShowAllElectrical(ui.ActiveUIDocument.Document))));
            sp.Children.Add(MakeSolidBtn("🧊 3. Mở View 3D Hệ Điện (Fine + Shaded)", WpfColor.FromRgb(37, 99, 235), Colors.White,
                () => RunRevit(ui => RevitQuickSetupEngine.OpenOrCreateElectrical3DView(ui.ActiveUIDocument))));
            sp.Children.Add(MakeSolidBtn("⚡ 4. Nạp Full 72 Family Hệ Điện VN (.rfa)", WpfColor.FromRgb(230, 81, 0), Colors.White,
                () => RunRevit(ui => RevitQuickSetupEngine.LoadAllVnElectricalFamilies(ui.ActiveUIDocument.Document))));
            card.Child = sp;
            return card;
        }

        // =========================================================================
        // ACTION HELPERS
        // =========================================================================
        private void RunDrawTmc(string trayKind)
        {
            double w = ReadDoubleCombo(_cbTmcWidth, 300);
            double h = ReadDoubleCombo(_cbTmcHeight, 100);
            double el = ReadDoubleBox(_txtTmcElevation, 2700);
            double sp = ReadDoubleBox(_txtTmcSpacing, 1.5);
            RunRevit(ui => RevitElectricalInteractiveEngine.DrawCableTrayInteractive(ui, trayKind, w, h, el, sp, false, false));
        }

        private void RunAvoidClash(double mm, bool goUp)
        {
            RunRevit(ui =>
            {
                using var j = JsonDocument.Parse(JsonSerializer.Serialize(new { offset_mm = mm, span_mm = 1200, go_up = goUp }));
                return JsonSerializer.Serialize(RevitBatchEditEngine.AvoidClashUpDown(ui.ActiveUIDocument.Document, ui.ActiveUIDocument, j.RootElement));
            });
        }

        private void RunAutoTag(string cat)
        {
            RunRevit(ui =>
            {
                using var j = JsonDocument.Parse(JsonSerializer.Serialize(new { category = cat, add_leader = true, offset_mm = 300 }));
                return JsonSerializer.Serialize(RevitDocsBoqEngine.AutoTagView(ui.ActiveUIDocument.Document, j.RootElement));
            });
        }

        private void ExportBoqAction(string catFilter)
        {
            RunRevit(ui =>
            {
                using var j = JsonDocument.Parse(JsonSerializer.Serialize(new { category = catFilter }));
                object res = RevitDocsBoqEngine.ExportBoqCsv(ui.ActiveUIDocument.Document, j.RootElement);
                string json = JsonSerializer.Serialize(res);
                using var parsed = JsonDocument.Parse(json);
                string csvPath = parsed.RootElement.GetProperty("output_csv").GetString();
                int total = parsed.RootElement.GetProperty("total_elements_scanned").GetInt32();
                try { Process.Start("explorer.exe", $"/select,\"{csvPath}\""); } catch { }
                return $"Đã xuất BOQ ({total} đối tượng) -> {System.IO.Path.GetFileName(csvPath)}";
            });
        }

        private async void RunRevit(Func<UIApplication, string> work)
        {
            if (_runOnRevitAsync == null) { SetStatus("Dispatcher chưa sẵn sàng."); return; }
            SetStatus("⏳ Đang thực thi trên Revit 2025...");
            try
            {
                object res = await _runOnRevitAsync(ui =>
                {
                    if (ui.ActiveUIDocument?.Document == null) return "Chưa có bản vẽ Revit (.rvt) nào đang mở!";
                    return work(ui);
                });
                SetStatus(res?.ToString() ?? "Hoàn thành!");
            }
            catch (Exception ex)
            {
                SetStatus("Lỗi: " + ex.Message);
            }
        }

        private void SwitchSystem(string key)
        {
            foreach (var kv in _systemPanels)
                kv.Value.Visibility = kv.Key == key ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

            foreach (var kv in _navButtons)
            {
                bool active = kv.Key == key;
                kv.Value.Background = active ? BgHover : BgSurface;
                kv.Value.BorderBrush = active ? AccentCyan : BorderDivider;
                kv.Value.BorderThickness = new Thickness(active ? 1.5 : 1.0);
            }
        }

        private void RefreshMcpHeader()
        {
            bool on = _getIsAuthorized?.Invoke() ?? true;
            _dotMcpStatus.Fill = on ? StatusSuccess : StatusDanger;
            _txtMcpStatus.Text = on ? "Đang mở quyền AI (Online)" : "Đang khóa (Chờ bật)";
            _btnToggleMcp.Content = on ? "KHÓA" : "BẬT QUYỀN";
            _btnToggleMcp.Background = new SolidColorBrush(on ? WpfColor.FromRgb(220, 38, 38) : WpfColor.FromRgb(0, 180, 100));
        }

        private void SetStatus(string msg) => Dispatcher.Invoke(() => _txtStatusFooter.Text = msg);

        // =========================================================================
        // UI FACTORY (CLONE STYLES CỦA TAIAIPALETTECONTROL.XAML)
        // =========================================================================
        private Border MakeNeonCard(double radius, Thickness pad, Thickness margin)
        {
            var b = new Border
            {
                Background = BgSurface,
                CornerRadius = new CornerRadius(radius),
                Padding = pad,
                Margin = margin,
                BorderBrush = BorderDivider,
                BorderThickness = new Thickness(1)
            };
            b.MouseEnter += (s, e) => b.BorderBrush = CyberpunkBorder;
            b.MouseLeave += (s, e) => b.BorderBrush = BorderDivider;
            return b;
        }

        private Expander MakeAccordion(string title, string badgeText, Brush badgeBg, UIElement content, bool isExpanded)
        {
            var head = new DockPanel();
            head.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold, FontSize = 11, Foreground = AccentCyan, VerticalAlignment = VerticalAlignment.Center });
            if (!string.IsNullOrEmpty(badgeText))
            {
                var badge = new Border { Background = badgeBg, CornerRadius = new CornerRadius(3), Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(6, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                badge.Child = new TextBlock { Text = badgeText, FontSize = 8, FontWeight = FontWeights.Bold, Foreground = BgPrimary };
                DockPanel.SetDock(badge, Dock.Right);
                head.Children.Add(badge);
            }

            var exp = new Expander
            {
                Header = head,
                IsExpanded = isExpanded,
                Background = BgSurface,
                Foreground = TextPrimary,
                BorderBrush = isExpanded ? CyberpunkBorder : BorderDivider,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 5, 6, 8),
                Margin = new Thickness(0, 0, 0, 7),
                Content = new Border { Padding = new Thickness(2, 6, 2, 2), Child = content }
            };
            exp.Expanded += (s, e) => exp.BorderBrush = CyberpunkBorder;
            exp.Collapsed += (s, e) => exp.BorderBrush = BorderDivider;
            return exp;
        }

        private void AddNavBtn(WpfGrid grid, int col, string key, string icon, string label, bool highlightYellow)
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = icon, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Foreground = highlightYellow ? StatusWarning : TextPrimary });
            sp.Children.Add(new TextBlock { Text = label, FontSize = 9.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, Foreground = TextPrimary });

            var btn = new Button
            {
                Content = sp,
                Padding = new Thickness(2, 6, 2, 6),
                Background = BgSurface,
                BorderBrush = BorderDivider,
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.Click += (s, e) => SwitchSystem(key);
            WpfGrid.SetColumn(btn, col);
            grid.Children.Add(btn);
            _navButtons[key] = btn;
        }

        private Button MakeHeroButton(string icon, string title, string sub, string badgeTxt, WpfColor bg, Brush accent, Action onClick)
        {
            var g = new WpfGrid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            g.Children.Add(new TextBlock { Text = icon, FontSize = 16, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = StatusWarning });

            var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            st.Children.Add(new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = TextPrimary, TextWrapping = TextWrapping.Wrap });
            st.Children.Add(new TextBlock { Text = sub, FontSize = 9, Foreground = new SolidColorBrush(WpfColor.FromRgb(203, 213, 225)), TextWrapping = TextWrapping.Wrap });
            WpfGrid.SetColumn(st, 1);
            g.Children.Add(st);

            var badge = new Border { Background = accent, CornerRadius = new CornerRadius(3), Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            badge.Child = new TextBlock { Text = badgeTxt, FontSize = 8, FontWeight = FontWeights.Bold, Foreground = BgPrimary };
            WpfGrid.SetColumn(badge, 2);
            g.Children.Add(badge);

            var btn = new Button
            {
                Content = g,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = new SolidColorBrush(bg),
                BorderBrush = accent,
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(8, 7, 8, 7),
                Margin = new Thickness(0, 0, 0, 7),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.Click += (s, e) => onClick();
            return btn;
        }

        private Button MakeCyanTriBtn(string icon, string text, int col, Action onClick)
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = icon, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = text, FontSize = 10, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });

            var btn = new Button
            {
                Content = sp,
                Background = AccentCyan,
                Foreground = BgPrimary,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(2, 7, 2, 7),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.Click += (s, e) => onClick();
            WpfGrid.SetColumn(btn, col);
            return btn;
        }

        private Button MakeSolidBtn(string text, WpfColor bg, WpfColor fg, Action onClick)
        {
            var b = new Button
            {
                Content = text,
                Background = new SolidColorBrush(bg),
                Foreground = new SolidColorBrush(fg),
                FontWeight = FontWeights.Bold,
                FontSize = 11,
                Padding = new Thickness(8, 7, 8, 7),
                Margin = new Thickness(0, 0, 0, 6),
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            b.Click += (s, e) => onClick();
            return b;
        }

        private Button MakeOutlineBtn(string text, Action onClick)
        {
            var b = new Button
            {
                Content = text,
                Background = BgHover,
                Foreground = TextPrimary,
                FontWeight = FontWeights.SemiBold,
                FontSize = 10.5,
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 5),
                BorderBrush = BorderDivider,
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            b.MouseEnter += (s, e) => b.BorderBrush = CyberpunkBorder;
            b.MouseLeave += (s, e) => b.BorderBrush = BorderDivider;
            b.Click += (s, e) => onClick();
            return b;
        }

        private Button MakeIconSquareBtn(string icon, string tooltip, RoutedEventHandler onClick)
        {
            var b = new Button
            {
                Content = icon,
                ToolTip = tooltip,
                Width = 28,
                Height = 28,
                Background = BgHover,
                Foreground = TextPrimary,
                BorderBrush = BorderDivider,
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            b.MouseEnter += (s, e) => b.BorderBrush = CyberpunkBorder;
            b.MouseLeave += (s, e) => b.BorderBrush = BorderDivider;
            b.Click += onClick;
            return b;
        }

        private Button MakeCompactBtn(string text, WpfColor bg, RoutedEventHandler onClick)
        {
            var b = new Button
            {
                Content = text,
                Background = new SolidColorBrush(bg),
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 9.5,
                Padding = new Thickness(8, 4, 8, 4),
                Height = 26,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            b.Click += onClick;
            return b;
        }

        private WpfGrid MakeTwoColGrid()
        {
            var g = new WpfGrid { Margin = new Thickness(0, 0, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return g;
        }

        private StackPanel WrapLabeled(string label, UIElement input, int col)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
            sp.Children.Add(new TextBlock { Text = label, FontSize = 9.5, Foreground = TextSecondary, Margin = new Thickness(0, 0, 0, 2) });
            sp.Children.Add(input);
            WpfGrid.SetColumn(sp, col);
            return sp;
        }

        private WpfComboBox MakeDarkCombo(string[] items, int selectedIdx)
        {
            var cb = new WpfComboBox { Height = 26, FontSize = 11 };
            foreach (string it in items) cb.Items.Add(it);
            cb.SelectedIndex = Math.Min(selectedIdx, items.Length - 1);
            return cb;
        }

        private WpfTextBox MakeDarkTextBox(string text)
        {
            return new WpfTextBox
            {
                Text = text,
                Height = 26,
                Padding = new Thickness(6, 3, 6, 3),
                Background = BgSubCard,
                Foreground = AccentCyan,
                CaretBrush = AccentCyan,
                BorderBrush = BorderDivider,
                BorderThickness = new Thickness(1),
                FontFamily = new FontFamily("Consolas, Segoe UI"),
                FontSize = 11,
                VerticalContentAlignment = VerticalAlignment.Center
            };
        }

        private static double ReadDoubleCombo(WpfComboBox cb, double def)
        {
            string s = cb?.SelectedItem?.ToString() ?? cb?.Text ?? "";
            return double.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out double v) && v > 0 ? v : def;
        }

        private static double ReadDoubleBox(WpfTextBox tb, double def)
        {
            string s = (tb?.Text ?? "").Replace("+", "").Replace("m", "").Trim();
            return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out double v) ? v : def;
        }
    }
}
