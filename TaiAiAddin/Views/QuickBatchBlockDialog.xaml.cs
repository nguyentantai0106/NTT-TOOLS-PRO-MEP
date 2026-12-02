using System;
using System.Collections.Generic;
using System.Windows;
using TaiAiAddin.Services;

namespace TaiAiAddin.Views
{
    public partial class QuickBatchBlockDialog : Window
    {
        public string FinalBlockName { get; private set; }
        public string FinalTargetLayer { get; private set; }

        public QuickBatchBlockDialog(string suggestedBlockName, string summaryText, string defaultLayer)
        {
            InitializeComponent();

            txtSampleSummary.Text = string.IsNullOrEmpty(summaryText)
                ? "Tự động tìm các đèn giống mẫu trên mặt bằng và đóng gói từng đèn độc lập."
                : summaryText;

            txtBlockName.Text = string.IsNullOrEmpty(suggestedBlockName) ? "DEN_740x96" : SanitizeBlockName(suggestedBlockName);

            string target = string.IsNullOrEmpty(defaultLayer) ? CadLayoutProcessorService.LayerDen : defaultLayer;
            string initDisc = CadLayoutProcessorService.GetDisciplineOfLayer(target);

            var disciplines = CadLayoutProcessorService.GetDisciplineOptions();
            cboDiscipline.ItemsSource = disciplines;
            int dIdx = 0;
            for (int i = 0; i < disciplines.Count; i++)
            {
                if (string.Equals(disciplines[i].Code, initDisc, StringComparison.OrdinalIgnoreCase))
                {
                    dIdx = i;
                    break;
                }
            }
            cboDiscipline.SelectedIndex = dIdx;
            RefreshTargetLayers(initDisc, target);

            cboDiscipline.SelectionChanged += delegate
            {
                var opt = cboDiscipline.SelectedItem as CadLayoutProcessorService.DisciplineOption;
                string code = opt != null ? opt.Code : CadLayoutProcessorService.DisciplineAll;
                RefreshTargetLayers(code, cboTargetLayer.SelectedItem as string);
            };

            this.Loaded += delegate
            {
                txtBlockName.Focus();
                txtBlockName.SelectAll();
            };
        }

        private void RefreshTargetLayers(string disciplineCode, string preferredLayer)
        {
            List<string> layers = CadLayoutProcessorService.GetTargetLayersByDiscipline(disciplineCode, false, false);
            if (!string.IsNullOrEmpty(preferredLayer) &&
                CadLayoutProcessorService.GetDisciplineOfLayer(preferredLayer) == disciplineCode &&
                !layers.Contains(preferredLayer))
            {
                layers.Insert(0, preferredLayer);
            }
            cboTargetLayer.ItemsSource = layers;
            if (!string.IsNullOrEmpty(preferredLayer) && layers.Contains(preferredLayer))
            {
                cboTargetLayer.SelectedItem = preferredLayer;
            }
            else if (layers.Count > 0)
            {
                cboTargetLayer.SelectedIndex = 0;
            }
        }

        private static string SanitizeBlockName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "DEN_AI";
            string s = raw.Trim().Replace(' ', '_');
            char[] invalid = new char[] { '<', '>', '/', '\\', '"', ':', ';', '?', '*', '|', '=', ',', '`' };
            for (int i = 0; i < invalid.Length; i++)
            {
                s = s.Replace(invalid[i], '_');
            }
            return string.IsNullOrEmpty(s) ? "DEN_AI" : s;
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            string name = SanitizeBlockName(txtBlockName.Text);
            if (string.IsNullOrEmpty(name))
            {
                MessageBox.Show("Vui lòng nhập tên Block đèn hợp lệ!", "Thiếu Tên Block", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string lay = cboTargetLayer.SelectedItem as string;
            FinalBlockName = name;
            FinalTargetLayer = string.IsNullOrEmpty(lay) ? CadLayoutProcessorService.LayerDen : lay;
            this.DialogResult = true;
            this.Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            this.DialogResult = false;
            this.Close();
        }
    }
}
