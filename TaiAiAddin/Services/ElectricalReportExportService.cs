using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Xuất hồ sơ tính toán thiết kế điện:
    /// 1. File Excel (.xls - SpreadsheetML XML) với CÔNG THỨC SỐNG (ss:Formula R1C1) gồm 3 Sheet chuẩn thẩm tra.
    /// 2. Thuyết minh tính toán chuẩn A4 (.html) mở in PDF hoặc mở thẳng Microsoft Word giữ nguyên bảng & công thức.
    /// </summary>
    public static class ElectricalReportExportService
    {
        public static bool ExportNetworkToExcelWithFormulas(ElectricalProjectNetwork net, string filePath)
        {
            if (net == null || string.IsNullOrEmpty(filePath)) return false;

            try
            {
                PowerSourceDesignModel src = net.SourceConfig ?? new PowerSourceDesignModel();
                double uNom = src.NominalLineVoltageV > 100.0 ? src.NominalLineVoltageV : 400.0;
                double uPh = Math.Round(uNom / Math.Sqrt(3.0), 1);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
                sb.AppendLine("<?mso-application progid=\"Excel.Sheet\"?>");
                sb.AppendLine("<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\"");
                sb.AppendLine(" xmlns:o=\"urn:schemas-microsoft-com:office:office\"");
                sb.AppendLine(" xmlns:x=\"urn:schemas-microsoft-com:office:excel\"");
                sb.AppendLine(" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\">");

                // Styles
                sb.AppendLine(" <Styles>");
                sb.AppendLine("  <Style ss:ID=\"Default\" ss:Name=\"Normal\"><Alignment ss:Vertical=\"Center\"/><Font ss:FontName=\"Segoe UI\" ss:Size=\"10\" ss:Color=\"#0F172A\"/></Style>");
                sb.AppendLine("  <Style ss:ID=\"Title\"><Alignment ss:Horizontal=\"Center\" ss:Vertical=\"Center\"/><Font ss:FontName=\"Segoe UI\" ss:Size=\"14\" ss:Bold=\"1\" ss:Color=\"#003366\"/></Style>");
                sb.AppendLine("  <Style ss:ID=\"SubTitle\"><Alignment ss:Horizontal=\"Center\" ss:Vertical=\"Center\"/><Font ss:FontName=\"Segoe UI\" ss:Size=\"10\" ss:Italic=\"1\" ss:Color=\"#475569\"/></Style>");
                sb.AppendLine("  <Style ss:ID=\"Header\"><Alignment ss:Horizontal=\"Center\" ss:Vertical=\"Center\" ss:WrapText=\"1\"/><Font ss:FontName=\"Segoe UI\" ss:Size=\"9.5\" ss:Bold=\"1\" ss:Color=\"#FFFFFF\"/><Interior ss:Color=\"#0F4C81\" ss:Pattern=\"Solid\"/><Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Top\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Left\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Right\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/></Borders></Style>");
                sb.AppendLine("  <Style ss:ID=\"Cell\"><Alignment ss:Vertical=\"Center\" ss:WrapText=\"1\"/><Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Top\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Left\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Right\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/></Borders></Style>");
                sb.AppendLine("  <Style ss:ID=\"Num\"><Alignment ss:Horizontal=\"Right\" ss:Vertical=\"Center\"/><NumberFormat ss:Format=\"0.00\"/><Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Top\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Left\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Right\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/></Borders></Style>");
                sb.AppendLine("  <Style ss:ID=\"Int\"><Alignment ss:Horizontal=\"Center\" ss:Vertical=\"Center\"/><NumberFormat ss:Format=\"0\"/><Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Top\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Left\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Right\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/></Borders></Style>");
                sb.AppendLine("  <Style ss:ID=\"Pass\"><Alignment ss:Horizontal=\"Center\" ss:Vertical=\"Center\"/><Font ss:FontName=\"Segoe UI\" ss:Size=\"9.5\" ss:Bold=\"1\" ss:Color=\"#065F46\"/><Interior ss:Color=\"#D1FAE5\" ss:Pattern=\"Solid\"/><Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Top\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Left\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Right\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/></Borders></Style>");
                sb.AppendLine("  <Style ss:ID=\"Warn\"><Alignment ss:Horizontal=\"Center\" ss:Vertical=\"Center\"/><Font ss:FontName=\"Segoe UI\" ss:Size=\"9.5\" ss:Bold=\"1\" ss:Color=\"#92400E\"/><Interior ss:Color=\"#FEF3C7\" ss:Pattern=\"Solid\"/><Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Top\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Left\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Right\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/></Borders></Style>");
                sb.AppendLine("  <Style ss:ID=\"Fail\"><Alignment ss:Horizontal=\"Center\" ss:Vertical=\"Center\"/><Font ss:FontName=\"Segoe UI\" ss:Size=\"9.5\" ss:Bold=\"1\" ss:Color=\"#991B1B\"/><Interior ss:Color=\"#FEE2E2\" ss:Pattern=\"Solid\"/><Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Top\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Left\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Right\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/></Borders></Style>");
                sb.AppendLine("  <Style ss:ID=\"Total\"><Alignment ss:Horizontal=\"Right\" ss:Vertical=\"Center\"/><Font ss:FontName=\"Segoe UI\" ss:Size=\"10\" ss:Bold=\"1\" ss:Color=\"#0F172A\"/><NumberFormat ss:Format=\"0.00\"/><Interior ss:Color=\"#E2E8F0\" ss:Pattern=\"Solid\"/><Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"2\" ss:Color=\"#0F4C81\"/><Border ss:Position=\"Top\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#0F4C81\"/><Border ss:Position=\"Left\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/><Border ss:Position=\"Right\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#CBD5E1\"/></Borders></Style>");
                sb.AppendLine(" </Styles>");

                // =========================================================================
                // SHEET 1: TỔNG HỢP PHỤ TẢI, TRẠM MBA & MÁY PHÁT ĐIỆN (CÔNG THỨC SỐNG)
                // =========================================================================
                sb.AppendLine(" <Worksheet ss:Name=\"1_TongHop_Nguon_MBA_MPD\">");
                sb.AppendLine("  <Table>");
                int[] w1 = new int[] { 40, 140, 110, 85, 85, 65, 85, 95, 160, 150 };
                for (int i = 0; i < w1.Length; i++) sb.AppendLine(string.Format("   <Column ss:Width=\"{0}\"/>", w1[i]));

                sb.AppendLine("   <Row ss:Height=\"26\"><Cell ss:MergeAcross=\"9\" ss:StyleID=\"Title\"><Data ss:Type=\"String\">BẢNG TỔNG HỢP PHỤ TẢI ĐIỆN &amp; CHỌN NGUỒN MBA / MÁY PHÁT (TCVN 9206 / IEC 60364)</Data></Cell></Row>");
                sb.AppendLine(string.Format("   <Row ss:Height=\"18\"><Cell ss:MergeAcross=\"9\" ss:StyleID=\"SubTitle\"><Data ss:Type=\"String\">Dự án: {0} | Kỹ sư: {1} | Un = {2:0}V | t_mt = {3:0}°C | Ngày: {4:dd/MM/yyyy}</Data></Cell></Row>",
                    EscapeXml(src.ProjectName), EscapeXml(src.EngineerName), uNom, src.AmbientTempC, DateTime.Now));
                sb.AppendLine("   <Row ss:Height=\"10\"/>");

                // Header bảng các tủ
                sb.AppendLine("   <Row ss:Height=\"28\">");
                string[] h1 = new string[] { "STT", "Tên Tủ Điện", "Tủ Cha", "P đặt (kW)", "Kđt", "Cos φ", "P tính toán (kW)", "S tính toán (kVA)", "CB Tổng & Thanh Cái", "Isc Thanh Cái (kA)" };
                for (int i = 0; i < h1.Length; i++) sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Header\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(h1[i])));
                sb.AppendLine("   </Row>");

                int pCount = net.Panels != null ? net.Panels.Count : 0;
                for (int i = 0; i < pCount; i++)
                {
                    ElectricalPanel p = net.Panels[i];
                    sb.AppendLine("   <Row ss:Height=\"21\">");
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Int\"><Data ss:Type=\"Number\">{0}</Data></Cell>", i + 1));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(p.PanelName)));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(string.IsNullOrEmpty(p.ParentPanelName) ? "TRẠM MBA" : p.ParentPanelName)));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", p.TotalInstalledPowerKW));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", p.SimultaneousFactor));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", p.PowerFactor));
                    // Công thức sống: Ptt = Pdat * Kdt
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\" ss:Formula=\"=RC[-3]*RC[-2]\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", p.TotalCalculatedPowerKW));
                    // Công thức sống: Stt = Ptt / CosPhi
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\" ss:Formula=\"=IF(RC[-2]>0,RC[-1]/RC[-2],0)\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", p.PowerFactor > 0 ? p.TotalCalculatedPowerKW / p.PowerFactor : 0));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">{0} | {1}</Data></Cell>", EscapeXml(p.MainBreakerSpec), EscapeXml(p.BusbarSizeSpec)));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.##}</Data></Cell>", p.BusbarShortCircuitMaxKA));
                    sb.AppendLine("   </Row>");
                }

                // Khối chọn MBA & MPĐ (có công thức sống)
                sb.AppendLine("   <Row ss:Height=\"14\"/>");
                sb.AppendLine("   <Row ss:Height=\"24\">");
                string[] hs = new string[] { "Hạng Mục Nguồn", "Tổng Ptt (kW)", "Cos φ", "Tổng S_tt (kVA)", "Công Suất Chọn (kVA)", "Số Máy", "% Mang Tải", "Đánh Giá", "Tụ Bù Tổng (kVAR)", "Ghi Chú Tiêu Chuẩn" };
                for (int i = 0; i < hs.Length; i++) sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Header\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(hs[i])));
                sb.AppendLine("   </Row>");

                // Dòng MBA
                sb.AppendLine("   <Row ss:Height=\"22\">");
                sb.AppendLine("    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">Trạm Biến Áp (MBA)</Data></Cell>");
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.##}</Data></Cell>", src.TotalDemandKW));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", src.SystemPowerFactor));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\" ss:Formula=\"=RC[-2]/RC[-1]\"><Data ss:Type=\"Number\">{0:0.##}</Data></Cell>", src.TotalDemandKVA));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0}</Data></Cell>", src.TransformerKVA));
                sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Int\"><Data ss:Type=\"Number\">{0}</Data></Cell>", Math.Max(1, src.TransformerCount)));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\" ss:Formula=\"=RC[-3]/(RC[-2]*RC[-1])*100\"><Data ss:Type=\"Number\">{0:0.#}</Data></Cell>", src.TransformerLoadPercent));
                sb.AppendLine(string.Format("    <Cell ss:StyleID=\"{0}\" ss:Formula=\"=IF(RC[-1]&lt;=85,&quot;ĐẠT&quot;,&quot;QUÁ TẢI&quot;)\"><Data ss:Type=\"String\">{1}</Data></Cell>",
                    src.TransformerLoadPercent <= 85.0 ? "Pass" : "Fail", src.TransformerLoadPercent <= 85.0 ? "ĐẠT" : "QUÁ TẢI"));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.#}</Data></Cell>", src.TotalCapacitorKvar));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">uk={0:0.#}%, Sk''={1:0}MVA</Data></Cell>", src.TransformerUkPercent, src.UpstreamShortCircuitMVA));
                sb.AppendLine("   </Row>");

                // Dòng MPĐ
                sb.AppendLine("   <Row ss:Height=\"22\">");
                sb.AppendLine("    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">Máy Phát Điện (MPĐ)</Data></Cell>");
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.##}</Data></Cell>", src.EssentialDemandKW));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", src.GeneratorPowerFactor));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\" ss:Formula=\"=RC[-2]/RC[-1]\"><Data ss:Type=\"Number\">{0:0.##}</Data></Cell>", src.EssentialDemandKVA));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0}</Data></Cell>", src.GeneratorKVA));
                sb.AppendLine("    <Cell ss:StyleID=\"Int\"><Data ss:Type=\"Number\">1</Data></Cell>");
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\" ss:Formula=\"=RC[-3]/(RC[-2]*RC[-1])*100\"><Data ss:Type=\"Number\">{0:0.#}</Data></Cell>", src.GeneratorLoadPercent));
                sb.AppendLine(string.Format("    <Cell ss:StyleID=\"{0}\" ss:Formula=\"=IF(RC[-1]&lt;=85,&quot;ĐẠT&quot;,&quot;CẦN NÂNG&quot;)\"><Data ss:Type=\"String\">{1}</Data></Cell>",
                    src.GeneratorLoadPercent <= 85.0 ? "Pass" : "Warn", src.GeneratorLoadPercent <= 85.0 ? "ĐẠT" : "CẦN NÂNG"));
                sb.AppendLine("    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">-</Data></Cell>");
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">Động cơ lớn nhất: {0:0.#} kW</Data></Cell>", src.LargestMotorStartKW));
                sb.AppendLine("   </Row>");

                sb.AppendLine("  </Table>");
                sb.AppendLine(" </Worksheet>");

                // =========================================================================
                // SHEET 2: BẢNG TÍNH CHỌN CÁP, CB, SỤT ÁP CỘNG DỒN (IEC 60364-5-52)
                // =========================================================================
                sb.AppendLine(" <Worksheet ss:Name=\"2_KiemToan_Cap_CB_SutAp\">");
                sb.AppendLine("  <Table>");
                int[] w2 = new int[] { 78, 52, 165, 36, 58, 48, 62, 55, 115, 42, 48, 48, 48, 42, 65, 65, 50, 62, 68, 55, 68, 175 };
                for (int i = 0; i < w2.Length; i++) sb.AppendLine(string.Format("   <Column ss:Width=\"{0}\"/>", w2[i]));

                sb.AppendLine("   <Row ss:Height=\"26\"><Cell ss:MergeAcross=\"21\" ss:StyleID=\"Title\"><Data ss:Type=\"String\">BẢNG KIỂM TOÁN CHỌN CÁP, APTOMAT &amp; SỤT ÁP CỘNG DỒN (IEC 60364-5-52 / TCVN 9207)</Data></Cell></Row>");
                sb.AppendLine("   <Row ss:Height=\"30\">");
                string[] h2 = new string[]
                {
                    "Tủ Điện", "Mạch", "Tên Phụ Tải", "Pha", "P (kW)", "Cos φ", "Ib (A)", "CB In (A)",
                    "Quy Cách Cáp", "PP", "I0 (A)", "kt", "kg", "n//", "Iz (A)", "Check Dòng",
                    "L (m)", "ΔU Đoạn (%)", "ΣΔU Nguồn (%)", "Ngưỡng (%)", "Kết Luận", "Ghi Chú Kiểm Toán"
                };
                for (int i = 0; i < h2.Length; i++) sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Header\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(h2[i])));
                sb.AppendLine("   </Row>");

                for (int i = 0; i < net.AuditRows.Count; i++)
                {
                    CircuitAuditRow r = net.AuditRows[i];
                    string stStyle = r.Status == ElectricalAuditStatus.Pass ? "Pass" : (r.Status == ElectricalAuditStatus.Warning ? "Warn" : "Fail");
                    string ibFormula = string.Format(CultureInfo.InvariantCulture,
                        "=IF(RC[-3]=&quot;3P&quot;,(RC[-2]*1000)/(SQRT(3)*{0:0.#}*RC[-1]),(RC[-2]*1000)/({1:0.#}*RC[-1]))", uNom, uPh);

                    sb.AppendLine("   <Row ss:Height=\"21\">");
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(r.PanelName)));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Int\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(r.CircuitNumber)));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(r.LoadName)));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Int\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(r.PhaseLabel)));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", r.PowerKW));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.##}</Data></Cell>", r.CosPhi));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\" ss:Formula=\"{0}\"><Data ss:Type=\"Number\">{1:0.##}</Data></Cell>", ibFormula, r.CurrentIbA));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Int\"><Data ss:Type=\"Number\">{0}</Data></Cell>", r.BreakerInA));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(r.CableSpec)));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Int\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(r.InstallMethodCode)));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.#}</Data></Cell>", r.BaseAmpacityI0A));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", r.KtFactor));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", r.KgFactor));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Int\"><Data ss:Type=\"Number\">{0}</Data></Cell>", r.ParallelRuns));
                    // Công thức sống: Iz = I0 * kt * kg * n//
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\" ss:Formula=\"=RC[-4]*RC[-3]*RC[-2]*RC[-1]\"><Data ss:Type=\"Number\">{0:0.#}</Data></Cell>", r.AllowableIzA));
                    // Công thức sống kiểm tra dòng: Ib <= In <= Iz
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"{0}\" ss:Formula=\"=IF(AND(RC[-9]&lt;=RC[-8]+0.05,RC[-8]&lt;=RC[-1]+0.05),&quot;ĐẠT&quot;,&quot;LỖI&quot;)\"><Data ss:Type=\"String\">{1}</Data></Cell>",
                        r.AmpacityOk ? "Pass" : "Fail", r.AmpacityOk ? "ĐẠT" : "LỖI"));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.#}</Data></Cell>", r.LengthM));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.##}</Data></Cell>", r.SegmentDropPercent));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.##}</Data></Cell>", r.CumulativeDropPercent));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.#}</Data></Cell>", r.MaxAllowedDropPercent));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"{0}\" ss:Formula=\"=IF(AND(RC[-5]=&quot;ĐẠT&quot;,RC[-2]&lt;=RC[-1]+0.01),&quot;ĐẠT&quot;,&quot;KIỂM TRA&quot;)\"><Data ss:Type=\"String\">{1}</Data></Cell>",
                        stStyle, EscapeXml(r.StatusText)));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(r.AuditNote)));
                    sb.AppendLine("   </Row>");
                }
                sb.AppendLine("  </Table>");
                sb.AppendLine(" </Worksheet>");

                // =========================================================================
                // SHEET 3: NGẮN MẠCH ĐA CẤP IEC 60909 (TẠI THANH CÁI TỪNG TỦ)
                // =========================================================================
                sb.AppendLine(" <Worksheet ss:Name=\"3_NganMach_IEC60909\">");
                sb.AppendLine("  <Table>");
                int[] w3 = new int[] { 120, 110, 75, 75, 75, 85, 65, 85, 85, 95, 85 };
                for (int i = 0; i < w3.Length; i++) sb.AppendLine(string.Format("   <Column ss:Width=\"{0}\"/>", w3[i]));

                sb.AppendLine("   <Row ss:Height=\"26\"><Cell ss:MergeAcross=\"10\" ss:StyleID=\"Title\"><Data ss:Type=\"String\">BẢNG TÍNH NGẮN MẠCH ĐA CẤP THEO TIÊU CHUẨN IEC 60909</Data></Cell></Row>");
                sb.AppendLine("   <Row ss:Height=\"28\">");
                string[] h3 = new string[] { "Thanh Cái Tủ", "Nguồn / Tủ Cha", "R tổng (mΩ)", "X tổng (mΩ)", "Z tổng (mΩ)", "Isc3max (kA)", "Hệ số κ", "ip Đỉnh (kA)", "Isc1min (A)", "Icu Khuyến Nghị", "ΔU Tích Lũy (%)" };
                for (int i = 0; i < h3.Length; i++) sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Header\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(h3[i])));
                sb.AppendLine("   </Row>");

                foreach (KeyValuePair<string, ShortCircuitNodeResult> kv in net.BusbarShortCircuits)
                {
                    ShortCircuitNodeResult sc = kv.Value;
                    sb.AppendLine("   <Row ss:Height=\"21\">");
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(sc.NodeName)));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Cell\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(sc.ParentNodeName)));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", sc.ResistanceMaxMOhm));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", sc.ReactanceMOhm));
                    // Z = SQRT(R^2 + X^2)
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\" ss:Formula=\"=SQRT(RC[-2]^2+RC[-1]^2)\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", sc.ImpedanceMaxMOhm));
                    // Isc3max (kA) = 1.05 * Un / (SQRT(3) * Z_mOhm)
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\" ss:Formula=\"=(1.05*{0:0.#})/(SQRT(3)*RC[-1])\"><Data ss:Type=\"Number\">{1:0.##}</Data></Cell>", uNom, sc.Isc3MaxKA));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.###}</Data></Cell>", sc.KappaFactor));
                    // ip = kappa * SQRT(2) * Isc3max
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\" ss:Formula=\"=RC[-1]*SQRT(2)*RC[-2]\"><Data ss:Type=\"Number\">{0:0.##}</Data></Cell>", sc.PeakIpKA));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Int\"><Data ss:Type=\"Number\">{0:0}</Data></Cell>", sc.Isc1MinA));
                    sb.AppendLine(string.Format("    <Cell ss:StyleID=\"Pass\"><Data ss:Type=\"String\">{0}</Data></Cell>", EscapeXml(sc.RecommendedIcu)));
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    <Cell ss:StyleID=\"Num\"><Data ss:Type=\"Number\">{0:0.##}</Data></Cell>", sc.UpstreamDropPercent));
                    sb.AppendLine("   </Row>");
                }

                sb.AppendLine("  </Table>");
                sb.AppendLine(" </Worksheet>");
                sb.AppendLine("</Workbook>");

                File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(true));
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool ExportCalculationReportHtml(ElectricalProjectNetwork net, string filePath)
        {
            if (net == null || string.IsNullOrEmpty(filePath)) return false;

            try
            {
                PowerSourceDesignModel src = net.SourceConfig ?? new PowerSourceDesignModel();
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("<!DOCTYPE html><html lang=\"vi\"><head><meta charset=\"utf-8\"/>");
                sb.AppendLine("<title>Thuyết Minh Tính Toán Thiết Kế Hệ Thống Điện - " + EscapeXml(src.ProjectName) + "</title>");
                sb.AppendLine("<style>");
                sb.AppendLine("body{font-family:'Segoe UI',Arial,sans-serif;color:#0F172A;margin:24px;line-height:1.45;font-size:12.5px;}");
                sb.AppendLine("h1{color:#0F4C81;border-bottom:2.5px solid #0F4C81;padding-bottom:6px;margin-bottom:4px;font-size:20px;}");
                sb.AppendLine("h2{color:#0F4C81;margin-top:20px;margin-bottom:8px;font-size:15px;border-left:4px solid #00A8CC;padding-left:8px;}");
                sb.AppendLine(".meta{color:#475569;font-size:11.5px;margin-bottom:16px;}");
                sb.AppendLine(".kpi-grid{display:flex;gap:10px;flex-wrap:wrap;margin:12px 0;}");
                sb.AppendLine(".kpi{flex:1;min-width:165px;border:1px solid #CBD5E1;border-radius:6px;padding:10px;background:#F8FAFC;}");
                sb.AppendLine(".kpi .lbl{font-size:10.5px;color:#64748B;text-transform:uppercase;font-weight:600;}");
                sb.AppendLine(".kpi .val{font-size:17px;font-weight:700;color:#0F4C81;margin-top:2px;}");
                sb.AppendLine("table{width:100%;border-collapse:collapse;margin:10px 0 18px 0;font-size:11.5px;}");
                sb.AppendLine("th{background:#0F4C81;color:#FFF;padding:6px 5px;border:1px solid #CBD5E1;text-align:center;}");
                sb.AppendLine("td{padding:5px;border:1px solid #CBD5E1;} .num{text-align:right;font-family:Consolas,monospace;} .ctr{text-align:center;}");
                sb.AppendLine(".pass{background:#D1FAE5;color:#065F46;font-weight:700;text-align:center;}");
                sb.AppendLine(".warn{background:#FEF3C7;color:#92400E;font-weight:700;text-align:center;}");
                sb.AppendLine(".fail{background:#FEE2E2;color:#991B1B;font-weight:700;text-align:center;}");
                sb.AppendLine(".formula-box{background:#F1F5F9;border:1px solid #CBD5E1;border-radius:5px;padding:10px 14px;margin:8px 0;font-size:12px;}");
                sb.AppendLine("@media print{body{margin:10mm;} .no-print{display:none;}}");
                sb.AppendLine("</style></head><body>");

                sb.AppendLine("<h1>THUYẾT MINH TÍNH TOÁN THIẾT KẾ HỆ THỐNG ĐIỆN</h1>");
                sb.AppendLine(string.Format("<div class=\"meta\"><strong>Dự án:</strong> {0} &nbsp;|&nbsp; <strong>Kỹ sư thực hiện:</strong> {1} &nbsp;|&nbsp; <strong>Ngày xuất:</strong> {2:dd/MM/yyyy HH:mm} &nbsp;|&nbsp; <strong>Tiêu chuẩn:</strong> TCVN 9206, TCVN 9207, TCVN 7447 (IEC 60364-5-52), IEC 60909</div>",
                    EscapeXml(src.ProjectName), EscapeXml(src.EngineerName), DateTime.Now));

                sb.AppendLine("<div class=\"kpi-grid\">");
                sb.AppendLine(string.Format("<div class=\"kpi\"><div class=\"lbl\">Tổng P đặt / P tính toán</div><div class=\"val\">{0:0.0} / {1:0.0} kW</div></div>", src.TotalInstalledKW, src.TotalDemandKW));
                sb.AppendLine(string.Format("<div class=\"kpi\"><div class=\"lbl\">Trạm Biến Áp (MBA)</div><div class=\"val\">{0}×{1:0} kVA ({2:0.#}%)</div></div>", Math.Max(1, src.TransformerCount), src.TransformerKVA, src.TransformerLoadPercent));
                sb.AppendLine(string.Format("<div class=\"kpi\"><div class=\"lbl\">Máy Phát Điện (MPĐ)</div><div class=\"val\">{0:0} kVA ({1:0.#}%)</div></div>", src.GeneratorKVA, src.GeneratorLoadPercent));
                sb.AppendLine(string.Format("<div class=\"kpi\"><div class=\"lbl\">Kết Quả Kiểm Toán Lộ</div><div class=\"val\">{0} Đạt / {1} Cảnh báo / {2} Lỗi</div></div>", net.PassCount, net.WarningCount, net.FailCount));
                sb.AppendLine("</div>");

                sb.AppendLine("<h2>1. CƠ SỞ TÍNH TOÁN &amp; CÔNG THỨC ÁP DỤNG</h2>");
                sb.AppendLine("<div class=\"formula-box\">");
                sb.AppendLine("• <b>Dòng điện tính toán:</b> 3 pha: I<sub>b</sub> = P<sub>tt</sub> / (√3 · U<sub>n</sub> · cosφ) ; 1 pha: I<sub>b</sub> = P<sub>tt</sub> / (U<sub>ph</sub> · cosφ).<br/>");
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "• <b>Chọn cáp IEC 60364-5-52:</b> I<sub>b</sub> ≤ I<sub>n</sub> ≤ I<sub>z</sub> = I<sub>0</sub> · k<sub>t</sub> · k<sub>g</sub> · n<sub>//</sub> (nhiệt độ thiết kế t<sub>mt</sub> = {0:0}°C, cách điện XLPE 90°C / PVC 70°C).<br/>", src.AmbientTempC));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "• <b>Sụt áp cộng dồn từ nguồn:</b> ΣΔU% = ΔU<sub>feeder</sub> + ΔU<sub>nhánh</sub> ≤ {0:0.#}% (Chiếu sáng) / {1:0.#}% (Động lực).<br/>", src.MaxLightingDropPercent, src.MaxPowerDropPercent));
                sb.AppendLine("• <b>Ngắn mạch IEC 60909:</b> I<sub>sc3max</sub> = (1.05 · U<sub>n</sub>) / (√3 · Z<sub>tot</sub>) ; i<sub>p</sub> = κ · √2 · I<sub>sc3max</sub> ; kiểm tra ổn định nhiệt S ≥ I<sub>sc</sub>·√t / k.");
                sb.AppendLine("</div>");

                sb.AppendLine("<h2>2. TỔNG HỢP CÂY PHÂN PHỐI &amp; NGẮN MẠCH THANH CÁI (IEC 60909)</h2>");
                sb.AppendLine("<table><thead><tr><th>Tủ Điện</th><th>Nguồn / Tủ Cha</th><th>Ptt (kW)</th><th>Itt (A)</th><th>CB Tổng &amp; Thanh Cái</th><th>Z<sub>tot</sub> (mΩ)</th><th>I<sub>sc3max</sub> (kA)</th><th>i<sub>p</sub> (kA)</th><th>I<sub>sc1min</sub> (A)</th><th>I<sub>cu</sub> Chọn</th><th>ΔU Tích Lũy (%)</th></tr></thead><tbody>");
                for (int i = 0; i < net.Panels.Count; i++)
                {
                    ElectricalPanel p = net.Panels[i];
                    ShortCircuitNodeResult sc;
                    net.BusbarShortCircuits.TryGetValue(p.PanelName ?? "", out sc);
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "<tr><td><b>{0}</b></td><td>{1}</td><td class=\"num\">{2:0.0}</td><td class=\"num\">{3:0.0}</td><td>{4}<br/><small>{5}</small></td><td class=\"num\">{6:0.00}</td><td class=\"num\"><b>{7:0.00}</b></td><td class=\"num\">{8:0.00}</td><td class=\"num\">{9:0}</td><td class=\"pass\">{10}</td><td class=\"num\">{11:0.00}%</td></tr>",
                        EscapeXml(p.PanelName),
                        EscapeXml(string.IsNullOrEmpty(p.ParentPanelName) ? "TRẠM MBA" : p.ParentPanelName),
                        p.TotalCalculatedPowerKW, p.TotalCurrentA,
                        EscapeXml(p.MainBreakerSpec), EscapeXml(p.BusbarSizeSpec),
                        sc != null ? sc.ImpedanceMaxMOhm : 0,
                        sc != null ? sc.Isc3MaxKA : 0,
                        sc != null ? sc.PeakIpKA : 0,
                        sc != null ? sc.Isc1MinA : 0,
                        EscapeXml(sc != null ? sc.RecommendedIcu : "25kA"),
                        p.UpstreamVoltageDropPercent));
                }
                sb.AppendLine("</tbody></table>");

                sb.AppendLine("<h2>3. BẢNG KIỂM TOÁN CHI TIẾT TỪNG LỘ PHỤ TẢI</h2>");
                sb.AppendLine("<table><thead><tr><th>Tủ</th><th>Mạch</th><th>Tên Phụ Tải</th><th>P (kW)</th><th>I<sub>b</sub> (A)</th><th>CB I<sub>n</sub> (A)</th><th>Cáp Chọn</th><th>PP</th><th>I<sub>z</sub> (A)</th><th>L (m)</th><th>ΣΔU (%)</th><th>I<sub>sc3</sub> (kA)</th><th>Đánh Giá</th><th>Ghi Chú</th></tr></thead><tbody>");
                for (int i = 0; i < net.AuditRows.Count; i++)
                {
                    CircuitAuditRow r = net.AuditRows[i];
                    string cls = r.Status == ElectricalAuditStatus.Pass ? "pass" : (r.Status == ElectricalAuditStatus.Warning ? "warn" : "fail");
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "<tr><td>{0}</td><td class=\"ctr\">{1}</td><td>{2}</td><td class=\"num\">{3:0.00}</td><td class=\"num\">{4:0.0}</td><td class=\"ctr\">{5}</td><td>{6}</td><td class=\"ctr\">{7}</td><td class=\"num\">{8:0.0}</td><td class=\"num\">{9:0}</td><td class=\"num\">{10:0.00}%</td><td class=\"num\">{11:0.00}</td><td class=\"{12}\">{13}</td><td>{14}</td></tr>",
                        EscapeXml(r.PanelName), EscapeXml(r.CircuitNumber), EscapeXml(r.LoadName),
                        r.PowerKW, r.CurrentIbA, r.BreakerInA, EscapeXml(r.CableSpec),
                        EscapeXml(r.InstallMethodCode), r.AllowableIzA, r.LengthM,
                        r.CumulativeDropPercent, r.Isc3EndKA, cls, EscapeXml(r.StatusText), EscapeXml(r.AuditNote)));
                }
                sb.AppendLine("</tbody></table>");

                sb.AppendLine("<div class=\"meta\" style=\"margin-top:24px;text-align:right;\"><i>Xuất tự động bởi NTT TOOLS PRO MEP AI — Hệ thống Tính toán &amp; Thiết kế Điện</i></div>");
                sb.AppendLine("</body></html>");

                File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(true));
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string EscapeXml(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
        }
    }
}
