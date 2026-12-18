using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TaiAiAddin.Models;
using TaiAiAddin.Services;

namespace TaiAiAddin.Views
{
    public partial class ElectricalDesignSuiteDialog : Window
    {
        private readonly ElectricalNetworkCalculatorService _networkCalc = new ElectricalNetworkCalculatorService();
        private PowerSourceDesignModel _sourceConfig = new PowerSourceDesignModel();
        private List<ElectricalPanel> _panels = new List<ElectricalPanel>();
        private ElectricalProjectNetwork _currentNetwork = null;
        private bool _isInitializing = true;

        public ElectricalDesignSuiteDialog()
        {
            InitializeComponent();
            LoadPanelsFromStorageOrSample(false);
            _isInitializing = false;
            RunFullSolve("Đã khởi tạo Trung tâm Tính toán Thiết kế Điện (IEC 60364 / IEC 60909).");
        }

        private void LoadPanelsFromStorageOrSample(bool forceSample)
        {
            _panels = new List<ElectricalPanel>();
            if (!forceSample)
            {
                try
                {
                    PanelStorageService.EnsurePanelsLoadedFromActiveDwg();
                    List<ElectricalPanel> stored = PanelStorageService.GetAllPanels();
                    if (stored != null && stored.Count > 0)
                    {
                        for (int i = 0; i < stored.Count; i++)
                        {
                            if (stored[i] != null) _panels.Add(stored[i]);
                        }
                    }
                }
                catch { }
            }

            if (_panels.Count == 0)
            {
                _panels = ElectricalNetworkCalculatorService.CreateSampleMultiPanelProject();
            }

            PopulatePanelFilterCombo();
        }

        private void PopulatePanelFilterCombo()
        {
            if (cbFilterPanel == null) return;
            string prev = cbFilterPanel.SelectedItem as string;
            cbFilterPanel.Items.Clear();
            cbFilterPanel.Items.Add("Tất cả tủ");
            for (int i = 0; i < _panels.Count; i++)
            {
                cbFilterPanel.Items.Add(_panels[i].PanelName);
            }
            if (!string.IsNullOrEmpty(prev) && cbFilterPanel.Items.Contains(prev))
                cbFilterPanel.SelectedItem = prev;
            else
                cbFilterPanel.SelectedIndex = 0;
        }

        private void ReadSourceConfigFromUi()
        {
            if (txtProjectName != null && !string.IsNullOrWhiteSpace(txtProjectName.Text))
                _sourceConfig.ProjectName = txtProjectName.Text.Trim();

            if (cbAmbientTemp != null)
            {
                int idx = cbAmbientTemp.SelectedIndex;
                if (idx == 0) _sourceConfig.AmbientTempC = 30.0;
                else if (idx == 2) _sourceConfig.AmbientTempC = 40.0;
                else if (idx == 3) _sourceConfig.AmbientTempC = 45.0;
                else _sourceConfig.AmbientTempC = 35.0;
            }

            double val;
            if (txtSkMva != null && double.TryParse(txtSkMva.Text.Trim().Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out val) && val >= 50.0)
                _sourceConfig.UpstreamShortCircuitMVA = val;
            if (txtUkPct != null && double.TryParse(txtUkPct.Text.Trim().Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out val) && val >= 2.0 && val <= 12.0)
                _sourceConfig.TransformerUkPercent = val;

            _sourceConfig.AutoSelectTransformer = (chkAutoTrafo == null || chkAutoTrafo.IsChecked == true);
            if (!_sourceConfig.AutoSelectTransformer && txtTrafoKva != null &&
                double.TryParse(txtTrafoKva.Text.Trim().Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out val) && val >= 50.0)
            {
                _sourceConfig.TransformerKVA = val;
            }

            _sourceConfig.IsPrivateSubstation = (chkPrivateSubstation != null && chkPrivateSubstation.IsChecked == true);
            _sourceConfig.MaxLightingDropPercent = _sourceConfig.IsPrivateSubstation ? 6.0 : 3.0;
            _sourceConfig.MaxPowerDropPercent = _sourceConfig.IsPrivateSubstation ? 8.0 : 5.0;
        }

        private void RunFullSolve(string statusPrefix)
        {
            ReadSourceConfigFromUi();
            _currentNetwork = _networkCalc.SolveNetwork(_panels, _sourceConfig);

            if (txtTrafoKva != null && _sourceConfig.AutoSelectTransformer)
            {
                txtTrafoKva.Text = Math.Round(_sourceConfig.TransformerKVA).ToString(CultureInfo.InvariantCulture);
            }

            // KPI Cards
            txtKpiPower.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.0} / {1:0.0} kW", _sourceConfig.TotalInstalledKW, _sourceConfig.TotalDemandKW);
            txtKpiSva.Text = string.Format(CultureInfo.InvariantCulture, "S = {0:0.0} kVA | cosφ = {1:0.00}", _sourceConfig.TotalDemandKVA, _sourceConfig.SystemPowerFactor);

            txtKpiTrafo.Text = string.Format(CultureInfo.InvariantCulture, "{0}×{1:0} kVA", Math.Max(1, _sourceConfig.TransformerCount), _sourceConfig.TransformerKVA);
            txtKpiTrafoLoad.Text = string.Format(CultureInfo.InvariantCulture, "Mang tải: {0:0.#}% | Tụ bù: {1:0} kVAR", _sourceConfig.TransformerLoadPercent, _sourceConfig.TotalCapacitorKvar);

            txtKpiGen.Text = string.Format(CultureInfo.InvariantCulture, "{0:0} kVA", _sourceConfig.GeneratorKVA);
            txtKpiGenLoad.Text = string.Format(CultureInfo.InvariantCulture, "Tải ưu tiên: {0:0.0} kW ({1:0.#}%)", _sourceConfig.EssentialDemandKW, _sourceConfig.GeneratorLoadPercent);

            txtKpiAudit.Text = string.Format("{0} Đạt | {1} CB | {2} Lỗi", _currentNetwork.PassCount, _currentNetwork.WarningCount, _currentNetwork.FailCount);
            txtKpiDropRule.Text = string.Format(CultureInfo.InvariantCulture, "Ngưỡng ΔU: {0:0.#}% CS / {1:0.#}% ĐL", _sourceConfig.MaxLightingDropPercent, _sourceConfig.MaxPowerDropPercent);

            // TreeView & Busbar Table
            tvPanels.ItemsSource = null;
            tvPanels.ItemsSource = _currentNetwork.RootNodes;

            List<ShortCircuitNodeResult> scList = new List<ShortCircuitNodeResult>();
            foreach (KeyValuePair<string, ShortCircuitNodeResult> kv in _currentNetwork.BusbarShortCircuits)
                scList.Add(kv.Value);
            dgBusbarSc.ItemsSource = scList;

            RefreshAuditGrid();

            if (txtStatusBar != null)
            {
                txtStatusBar.Text = string.Format("{0} — Tổng {1} tủ, {2} lộ ({3} Đạt, {4} Cảnh báo, {5} Không đạt).",
                    statusPrefix, _panels.Count, _currentNetwork.AuditRows.Count,
                    _currentNetwork.PassCount, _currentNetwork.WarningCount, _currentNetwork.FailCount);
            }
        }

        private void RefreshAuditGrid()
        {
            if (_currentNetwork == null || dgAudit == null) return;
            string selectedPanel = cbFilterPanel != null ? (cbFilterPanel.SelectedItem as string) : "Tất cả tủ";
            bool onlyIssues = chkOnlyIssues != null && chkOnlyIssues.IsChecked == true;

            List<CircuitAuditRow> filtered = new List<CircuitAuditRow>();
            for (int i = 0; i < _currentNetwork.AuditRows.Count; i++)
            {
                CircuitAuditRow r = _currentNetwork.AuditRows[i];
                if (!string.IsNullOrEmpty(selectedPanel) && selectedPanel != "Tất cả tủ" &&
                    !string.Equals(r.PanelName, selectedPanel, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (onlyIssues && r.Status == ElectricalAuditStatus.Pass)
                    continue;
                filtered.Add(r);
            }
            dgAudit.ItemsSource = filtered;
        }

        private void Setting_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            RunFullSolve("Đã cập nhật thông số nguồn & tính lại toàn mạng.");
        }

        private void Filter_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            RefreshAuditGrid();
        }

        private void TvPanels_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            PanelTreeNodeItem item = tvPanels.SelectedItem as PanelTreeNodeItem;
            if (item != null && cbFilterPanel != null && cbFilterPanel.Items.Contains(item.PanelName))
            {
                cbFilterPanel.SelectedItem = item.PanelName;
            }
        }

        private void BtnSolveAll_Click(object sender, RoutedEventArgs e)
        {
            RunFullSolve("Đã hoàn tất tính toán lại toàn mạng đa tủ");
        }

        private void BtnAutoOptimize_Click(object sender, RoutedEventArgs e)
        {
            if (_currentNetwork == null) RunFullSolve("Khởi tạo");
            int nOpt = _networkCalc.AutoOptimizeNetwork(_currentNetwork);
            RunFullSolve(string.Format("Đã tự động tối ưu cáp/CB cho {0} lộ chưa đạt chuẩn", nOpt));
        }

        private void BtnReloadPanels_Click(object sender, RoutedEventArgs e)
        {
            LoadPanelsFromStorageOrSample(false);
            RunFullSolve("Đã nạp danh sách tủ điện từ bản vẽ hiện hành");
        }

        private void BtnLoadSample_Click(object sender, RoutedEventArgs e)
        {
            LoadPanelsFromStorageOrSample(true);
            RunFullSolve("Đã nạp Dự án Mẫu 3 cấp (MSB → DB-T1, DB-HVAC, DB-PCCC)");
        }

        private void BtnEditSelectedPanel_Click(object sender, RoutedEventArgs e)
        {
            PanelTreeNodeItem sel = tvPanels.SelectedItem as PanelTreeNodeItem;
            string pName = sel != null ? sel.PanelName : (_panels.Count > 0 ? _panels[0].PanelName : null);
            try
            {
                if (sel != null && sel.Panel != null)
                {
                    PanelStorageService.UpsertPanelInMemory(sel.Panel);
                }
                Window sldDlg = Commands.CreateElectricalPanelDialog(pName);
                if (sldDlg != null)
                {
                    sldDlg.ShowDialog();
                    LoadPanelsFromStorageOrSample(false);
                    RunFullSolve("Đã đồng bộ lại sau khi chỉnh sửa SLD tủ " + (pName ?? ""));
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể mở cửa sổ SLD: " + ex.Message, "NTT TOOLS", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnSaveToCad_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                for (int i = 0; i < _panels.Count; i++)
                {
                    PanelStorageService.AddOrUpdatePanel(_panels[i]);
                }
                Autodesk.AutoCAD.ApplicationServices.Document doc = Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
                if (doc != null)
                {
                    using (doc.LockDocument())
                    {
                        PanelStorageService.SavePanelsToDwg(doc.Database);
                    }
                }
                txtStatusBar.Text = string.Format("Đã lưu đồng bộ {0} tủ điện (kèm thông số IEC 60364/60909) vào bản vẽ DWG & AppData!", _panels.Count);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi lưu tủ vào bản vẽ: " + ex.Message, "NTT TOOLS", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnApplyBatchMethod_Click(object sender, RoutedEventArgs e)
        {
            if (cbBatchMethod == null || _currentNetwork == null) return;
            CableInstallationMethod meth = (CableInstallationMethod)Math.Max(0, cbBatchMethod.SelectedIndex);
            string selectedPanel = cbFilterPanel != null ? (cbFilterPanel.SelectedItem as string) : "Tất cả tủ";
            int cnt = 0;
            for (int i = 0; i < _panels.Count; i++)
            {
                ElectricalPanel p = _panels[i];
                if (!string.IsNullOrEmpty(selectedPanel) && selectedPanel != "Tất cả tủ" &&
                    !string.Equals(p.PanelName, selectedPanel, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (p.Loads == null) continue;
                for (int j = 0; j < p.Loads.Count; j++)
                {
                    p.Loads[j].InstallMethod = meth;
                    cnt++;
                }
            }
            RunFullSolve(string.Format("Đã áp dụng phương pháp lắp đặt {0} cho {1} lộ", IecCableCatalogService.GetMethodShortCode(meth), cnt));
        }

        private void BtnExportExcel_Click(object sender, RoutedEventArgs e)
        {
            if (_currentNetwork == null) RunFullSolve("Khởi tạo");
            SaveFileDialog sfd = new SaveFileDialog
            {
                Title = "Xuất Bảng Tính Toán Điện (Excel Công Thức Sống)",
                Filter = "Excel Workbook (*.xls)|*.xls",
                FileName = string.Format("BangTinhDien_IEC_{0:yyyyMMdd_HHmm}.xls", DateTime.Now)
            };
            if (sfd.ShowDialog() == true)
            {
                if (ElectricalReportExportService.ExportNetworkToExcelWithFormulas(_currentNetwork, sfd.FileName))
                {
                    txtStatusBar.Text = "Đã xuất thành công Excel công thức sống: " + sfd.FileName;
                    try { Process.Start(new ProcessStartInfo(sfd.FileName) { UseShellExecute = true }); } catch { }
                }
                else
                {
                    MessageBox.Show("Xuất Excel thất bại. Hãy kiểm tra file đích không bị mở khóa.", "NTT TOOLS", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void BtnExportHtml_Click(object sender, RoutedEventArgs e)
        {
            if (_currentNetwork == null) RunFullSolve("Khởi tạo");
            SaveFileDialog sfd = new SaveFileDialog
            {
                Title = "Xuất Thuyết Minh Tính Toán Thẩm Tra (HTML In PDF / Word)",
                Filter = "Thuyết minh HTML/PDF (*.html)|*.html",
                FileName = string.Format("ThuyetMinhTinhToanDien_{0:yyyyMMdd_HHmm}.html", DateTime.Now)
            };
            if (sfd.ShowDialog() == true)
            {
                if (ElectricalReportExportService.ExportCalculationReportHtml(_currentNetwork, sfd.FileName))
                {
                    txtStatusBar.Text = "Đã xuất thành công Thuyết minh thẩm tra (nhấn Ctrl+P để lưu PDF): " + sfd.FileName;
                    try { Process.Start(new ProcessStartInfo(sfd.FileName) { UseShellExecute = true }); } catch { }
                }
                else
                {
                    MessageBox.Show("Xuất Thuyết minh thất bại.", "NTT TOOLS", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
    }
}
