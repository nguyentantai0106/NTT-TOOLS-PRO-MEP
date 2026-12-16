using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using TaiAiAddin.Models;

namespace TaiAiAddin.Views
{
    public partial class SmartTagDialog : Window
    {
        private SmartTagConfig _cfg;
        private bool _isBinding = false;
        private TextBox _activeTemplateBox = null;

        public SmartTagConfig ResultConfig { get; private set; }
        public string RequestedAction { get; private set; }

        public SmartTagDialog(SmartTagConfig initialConfig)
        {
            InitializeComponent();
            _cfg = (initialConfig ?? SmartTagConfig.CreateTcvnDefault()).Clone();
            RequestedAction = "";
            _activeTemplateBox = txtLine1;
            BindConfigToUi();
        }

        private void BindConfigToUi()
        {
            _isBinding = true;
            try
            {
                lstDisciplines.ItemsSource = null;
                lstDisciplines.ItemsSource = _cfg.Rules;
                if (_cfg.Rules.Count > 0) lstDisciplines.SelectedIndex = 0;

                if (_cfg.ScaleRatio == 50) cbScale.SelectedIndex = 0;
                else if (_cfg.ScaleRatio == 200) cbScale.SelectedIndex = 2;
                else cbScale.SelectedIndex = 1;

                rbMLeader.IsChecked = (_cfg.Style == SmartTagStyle.MLeader);
                rbMText.IsChecked = (_cfg.Style == SmartTagStyle.MText);
                rbDot.IsChecked = (_cfg.ArrowStyle == SmartTagArrowStyle.Dot);
                rbArrow.IsChecked = (_cfg.ArrowStyle == SmartTagArrowStyle.Arrow);
                if (rbAnchorCenter != null) rbAnchorCenter.IsChecked = !_cfg.AnchorAtEdge;
                if (rbAnchorEdge != null) rbAnchorEdge.IsChecked = _cfg.AnchorAtEdge;
                chkAntiOverlap.IsChecked = _cfg.AntiOverlap;
                if (chkIncludeFittings != null) chkIncludeFittings.IsChecked = _cfg.IncludeFittingsInBatch;
            }
            finally { _isBinding = false; }

            BindSelectedRule();
            RenderLivePreview();
        }

        private DisciplineTagRule GetSelectedRule()
        {
            return lstDisciplines.SelectedItem as DisciplineTagRule;
        }

        private void BindSelectedRule()
        {
            DisciplineTagRule r = GetSelectedRule();
            if (r == null) return;
            _isBinding = true;
            try
            {
                txtCurrentDisciplineTitle.Text = "CẤU HÌNH MẪU TAG — " + (r.DisplayName ?? "").ToUpperInvariant();
                txtLine1.Text = r.Line1Template ?? "";
                txtLine2.Text = r.Line2Template ?? "";
                txtLayer.Text = r.LayerName ?? "MEP_TAG";
                txtColorIndex.Text = r.ColorIndex.ToString(CultureInfo.InvariantCulture);
                txtPrefix.Text = r.Prefix ?? "";
                txtStartNum.Text = r.StartNumber.ToString("D2", CultureInfo.InvariantCulture);
            }
            finally { _isBinding = false; }
        }

        private void LstDisciplines_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isBinding) return;
            BindSelectedRule();
            RenderLivePreview();
        }

        private void OnGlobalOptionChanged(object sender, RoutedEventArgs e)
        {
            if (_isBinding || _cfg == null) return;
            ComboBoxItem cbi = cbScale.SelectedItem as ComboBoxItem;
            if (cbi != null && cbi.Tag != null)
            {
                int sc;
                if (int.TryParse(cbi.Tag.ToString(), out sc) && sc > 0) _cfg.ScaleRatio = sc;
            }
            _cfg.Style = (rbMText.IsChecked == true) ? SmartTagStyle.MText : SmartTagStyle.MLeader;
            _cfg.ArrowStyle = (rbArrow.IsChecked == true) ? SmartTagArrowStyle.Arrow : SmartTagArrowStyle.Dot;
            if (rbAnchorEdge != null) _cfg.AnchorAtEdge = (rbAnchorEdge.IsChecked == true);
            _cfg.AntiOverlap = (chkAntiOverlap.IsChecked == true);
            if (chkIncludeFittings != null) _cfg.IncludeFittingsInBatch = (chkIncludeFittings.IsChecked == true);
            RenderLivePreview();
        }

        private void OnRuleFieldChanged(object sender, TextChangedEventArgs e)
        {
            if (_isBinding) return;
            DisciplineTagRule r = GetSelectedRule();
            if (r == null) return;
            r.Line1Template = txtLine1.Text ?? "";
            r.Line2Template = txtLine2.Text ?? "";
            r.LayerName = string.IsNullOrWhiteSpace(txtLayer.Text) ? "MEP_TAG" : txtLayer.Text.Trim();
            int aci;
            if (int.TryParse(txtColorIndex.Text, out aci) && aci >= 1 && aci <= 255) r.ColorIndex = aci;
            r.Prefix = txtPrefix.Text ?? "";
            int st;
            if (int.TryParse(txtStartNum.Text, out st) && st >= 1) r.StartNumber = st;
            RenderLivePreview();
        }

        private void TxtTemplate_GotFocus(object sender, RoutedEventArgs e)
        {
            TextBox tb = sender as TextBox;
            if (tb != null) _activeTemplateBox = tb;
        }

        private void BtnInsertVar_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            if (btn == null || btn.Content == null) return;
            TextBox target = _activeTemplateBox ?? txtLine1;
            string token = btn.Content.ToString();
            int caret = target.CaretIndex;
            string cur = target.Text ?? "";
            if (caret < 0 || caret > cur.Length) caret = cur.Length;
            target.Text = cur.Insert(caret, token);
            target.CaretIndex = caret + token.Length;
            target.Focus();
        }

        private void BtnLoadTcvnPreset_Click(object sender, RoutedEventArgs e)
        {
            _cfg = SmartTagConfig.CreateTcvnDefault();
            BindConfigToUi();
            txtStatusBar.Text = "Đã nạp bộ mẫu chuẩn thiết kế TCVN cho cả 5 phân hệ.";
        }

        private void BtnSaveJson_Click(object sender, RoutedEventArgs e)
        {
            _cfg.SaveToDisk();
            ResultConfig = _cfg.Clone();
            txtStatusBar.Text = "Đã lưu vĩnh viễn JSON: " + SmartTagConfig.GetConfigFilePath();
        }

        private void DispatchTagCommandToCad(string hotActionKey, string fallbackCmd, string statusMsg)
        {
            _cfg.SaveToDisk();
            ResultConfig = _cfg.Clone();
            TaiAiAddin.Services.SmartTagService.SaveConfig(_cfg);
            txtStatusBar.Text = statusMsg;

            Autodesk.AutoCAD.ApplicationServices.Document doc =
                Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                txtStatusBar.Text = "Không có bản vẽ AutoCAD nào đang mở.";
                return;
            }

            try
            {
                System.Windows.Input.Keyboard.ClearFocus();
                Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
            }
            catch { }

            try
            {
                AppDomain.CurrentDomain.SetData(Commands.PendingConduitActionSlot, hotActionKey);
                doc.SendStringToExecute("\x03\x03NTTTMC ", true, false, false);
            }
            catch
            {
                doc.SendStringToExecute("\x03\x03" + fallbackCmd + " ", true, false, false);
            }
        }

        private void BtnRunSingle_Click(object sender, RoutedEventArgs e)
        {
            DispatchTagCommandToCad("ATAG1", "ATAG1", "Đang chạy Gắn Tag 1-click trên CAD (vẫn giữ cửa sổ mở)...");
        }

        private void BtnRunBatch_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Autodesk.AutoCAD.ApplicationServices.Document doc =
                    Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
                if (doc != null)
                {
                    Autodesk.AutoCAD.EditorInput.PromptSelectionResult imp = doc.Editor.SelectImplied();
                    TaiAiAddin.Services.SmartTagService.PreCapturedSelectionIds =
                        (imp.Status == Autodesk.AutoCAD.EditorInput.PromptStatus.OK && imp.Value != null && imp.Value.Count > 0)
                        ? imp.Value.GetObjectIds()
                        : null;
                }
            }
            catch { TaiAiAddin.Services.SmartTagService.PreCapturedSelectionIds = null; }
            DispatchTagCommandToCad("ATAGAUTO", "ATAGAUTO", "Đang tự động đánh Tag 1-click toàn bản vẽ / vùng chọn...");
        }

        private void BtnRunSync_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Autodesk.AutoCAD.ApplicationServices.Document doc =
                    Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
                if (doc != null)
                {
                    Autodesk.AutoCAD.EditorInput.PromptSelectionResult imp = doc.Editor.SelectImplied();
                    TaiAiAddin.Services.SmartTagService.PreCapturedSelectionIds =
                        (imp.Status == Autodesk.AutoCAD.EditorInput.PromptStatus.OK && imp.Value != null && imp.Value.Count > 0)
                        ? imp.Value.GetObjectIds()
                        : null;
                }
            }
            catch { TaiAiAddin.Services.SmartTagService.PreCapturedSelectionIds = null; }
            DispatchTagCommandToCad("ATAGSYNC", "ATAGSYNC", "Đang đồng bộ Tag cũ, xóa Tag mồ côi & gắn Tag phần CAD vừa vẽ...");
        }

        private void CvPreview_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            RenderLivePreview();
        }

        private void RenderLivePreview()
        {
            if (cvPreview == null) return;
            cvPreview.Children.Clear();
            DisciplineTagRule r = GetSelectedRule();
            if (r == null) return;

            double cw = cvPreview.ActualWidth > 100 ? cvPreview.ActualWidth : 640;
            double ch = cvPreview.ActualHeight > 80 ? cvPreview.ActualHeight : 180;

            // Tạo dữ liệu mẫu thực tế cho từng phân hệ
            Dictionary<string, string> sample = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            sample["Prefix"] = string.IsNullOrEmpty(r.Prefix) ? "TB-" : r.Prefix;
            sample["Num"] = r.StartNumber.ToString("D2", CultureInfo.InvariantCulture);

            Color objStroke = Color.FromRgb(230, 130, 25);
            if (r.Discipline == SmartTagDiscipline.Tmc)
            {
                sample["Type"] = "Khay cáp"; sample["W"] = "300"; sample["H"] = "100"; sample["T"] = "1.5";
                sample["Mat"] = "STĐ"; sample["D"] = "20"; sample["Sys"] = "TMC"; sample["Slope"] = ""; sample["BOP"] = "3200"; sample["EL"] = "3200";
                objStroke = Color.FromRgb(255, 145, 0);
            }
            else if (r.Discipline == SmartTagDiscipline.Conduit)
            {
                sample["Type"] = "Ống cứng"; sample["W"] = "20"; sample["H"] = "20"; sample["T"] = "1.5";
                sample["Mat"] = "PVC"; sample["D"] = "20"; sample["Sys"] = "ĐIỆN"; sample["Slope"] = ""; sample["BOP"] = "3200"; sample["EL"] = "3200";
                objStroke = Color.FromRgb(0, 230, 118);
            }
            else if (r.Discipline == SmartTagDiscipline.Duct)
            {
                sample["Type"] = "Ống gió"; sample["W"] = "500"; sample["H"] = "300"; sample["T"] = "0.75";
                sample["Mat"] = "Tole"; sample["D"] = "250"; sample["Sys"] = "SAD"; sample["Slope"] = ""; sample["BOP"] = "3100"; sample["EL"] = "3100";
                objStroke = Color.FromRgb(0, 229, 255);
            }
            else if (r.Discipline == SmartTagDiscipline.Plumbing)
            {
                sample["Type"] = "Ống CTN"; sample["W"] = "110"; sample["H"] = "110"; sample["T"] = "3.2";
                sample["Mat"] = "uPVC"; sample["D"] = "110"; sample["Sys"] = "WP"; sample["Slope"] = "2"; sample["BOP"] = "2850"; sample["EL"] = "2850";
                objStroke = Color.FromRgb(56, 189, 248);
            }
            else
            {
                sample["Type"] = "FCU"; sample["W"] = "900"; sample["H"] = "450"; sample["T"] = "1.0";
                sample["Mat"] = "Daikin"; sample["D"] = "20"; sample["Sys"] = "HVAC"; sample["Slope"] = ""; sample["BOP"] = "3100"; sample["EL"] = "3100";
                objStroke = Color.FromRgb(0, 230, 118);
            }

            string l1 = r.Line1Template ?? "";
            string l2 = r.Line2Template ?? "";
            foreach (KeyValuePair<string, string> kv in sample)
            {
                l1 = l1.Replace("{" + kv.Key + "}", kv.Value);
                l2 = l2.Replace("{" + kv.Key + "}", kv.Value);
            }

            // Vẽ đối tượng MEP mô phỏng bên trái
            double boxX = 36, boxY = ch * 0.56, boxW = 190, boxH = 38;
            Rectangle rect = new Rectangle
            {
                Width = boxW,
                Height = boxH,
                Stroke = new SolidColorBrush(objStroke),
                StrokeThickness = 2,
                Fill = new SolidColorBrush(Color.FromArgb(40, objStroke.R, objStroke.G, objStroke.B))
            };
            Canvas.SetLeft(rect, boxX);
            Canvas.SetTop(rect, boxY);
            cvPreview.Children.Add(rect);

            double ax = boxX + boxW * 0.5;
            double ay = _cfg.AnchorAtEdge ? boxY : (boxY + boxH * 0.5);
            double lx = boxX + boxW + 65;
            double ly = ch * 0.34;
            SolidColorBrush cyanBr = new SolidColorBrush(Color.FromRgb(0, 229, 255));

            if (_cfg.Style == SmartTagStyle.MLeader)
            {
                // Đường dẫn
                Line ld = new Line { X1 = ax, Y1 = ay, X2 = lx, Y2 = ly, Stroke = cyanBr, StrokeThickness = 1.6 };
                cvPreview.Children.Add(ld);
                Line land = new Line { X1 = lx, Y1 = ly, X2 = Math.Min(cw - 20, lx + 310), Y2 = ly, Stroke = cyanBr, StrokeThickness = 1.6 };
                cvPreview.Children.Add(land);

                if (_cfg.ArrowStyle == SmartTagArrowStyle.Dot)
                {
                    Ellipse dot = new Ellipse { Width = 10, Height = 10, Fill = cyanBr };
                    Canvas.SetLeft(dot, ax - 5);
                    Canvas.SetTop(dot, ay - 5);
                    cvPreview.Children.Add(dot);
                }
                else
                {
                    Polygon arr = new Polygon
                    {
                        Fill = cyanBr,
                        Points = new PointCollection { new Point(ax, ay), new Point(ax + 12, ay - 8), new Point(ax + 14, ay - 1) }
                    };
                    cvPreview.Children.Add(arr);
                }

                TextBlock tb1 = new TextBlock
                {
                    Text = l1,
                    Foreground = Brushes.White,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 14,
                    FontWeight = FontWeights.Bold
                };
                Canvas.SetLeft(tb1, lx + 6);
                Canvas.SetTop(tb1, ly - 22);
                cvPreview.Children.Add(tb1);

                TextBlock tb2 = new TextBlock
                {
                    Text = l2,
                    Foreground = cyanBr,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 13,
                    FontWeight = FontWeights.Bold
                };
                Canvas.SetLeft(tb2, lx + 6);
                Canvas.SetTop(tb2, ly + 4);
                cvPreview.Children.Add(tb2);
            }
            else
            {
                TextBlock tb1 = new TextBlock
                {
                    Text = l1 + (string.IsNullOrWhiteSpace(l2) ? "" : ("\n" + l2)),
                    Foreground = cyanBr,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 13.5,
                    FontWeight = FontWeights.Bold
                };
                Canvas.SetLeft(tb1, boxX + 8);
                Canvas.SetTop(tb1, boxY - 42);
                cvPreview.Children.Add(tb1);
            }
        }
    }
}
