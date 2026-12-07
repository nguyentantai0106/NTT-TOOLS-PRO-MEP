using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaiRevitAddin.Core;

namespace TaiRevitAddin.Engines
{
    public class SldCircuitItem
    {
        public string Code { get; set; } = "L1";
        public string Name { get; set; } = "Chiếu sáng tầng 1";
        public double PowerKw { get; set; } = 2.0;
        public double CosPhi { get; set; } = 0.85;
        public int Phases { get; set; } = 1; // 1 hoặc 3
        public double LengthM { get; set; } = 25.0;
        public string AssignedPhase { get; set; } = "L1";
        public double CurrentA { get; set; }
        public string BreakerSpec { get; set; } = "MCB 1P-16A 6kA";
        public string CableSpec { get; set; } = "Cu/PVC 2x2.5 + E2.5";
        public double VoltageDropPct { get; set; }
    }

    public class SldPanelSpec
    {
        public string PanelName { get; set; } = "DB-T1";
        public string SupplyFrom { get; set; } = "MSB";
        public double DemandFactor { get; set; } = 0.8;
        public int VoltageV { get; set; } = 380;
        public double TotalInstalledKw { get; set; }
        public double TotalDemandKw { get; set; }
        public double TotalCurrentA { get; set; }
        public string MainBreaker { get; set; } = "MCCB 3P-100A 25kA";
        public string MainCable { get; set; } = "Cu/XLPE/PVC 4x25 + E16";
        public double PhaseL1Kw { get; set; }
        public double PhaseL2Kw { get; set; }
        public double PhaseL3Kw { get; set; }
        public double UnbalancePct { get; set; }
        public List<SldCircuitItem> Circuits { get; set; } = new List<SldCircuitItem>();
    }

    /// <summary>
    /// Bộ máy Tính Toán Phụ Tải Điện (TCVN / IEC 60228), Cân Pha Tự Động 3 Pha
    /// và Vẽ Sơ Đồ Nguyên Lý Tủ Điện (SLD) trực tiếp vào Revit Drafting View!
    /// </summary>
    public static class RevitElectricalCalcAndSldEngine
    {
        private static readonly int[] StdBreakers = { 10, 16, 20, 25, 32, 40, 50, 63, 80, 100, 125, 160, 200, 250, 320, 400, 500, 630, 800, 1000, 1250, 1600 };
        private static readonly (string Size, double Ampacity, double ResOhmPerKm)[] StdCables =
        {
            ("1.5",  17,  14.8),
            ("2.5",  24,  8.91),
            ("4",    32,  5.57),
            ("6",    41,  3.71),
            ("10",   57,  2.24),
            ("16",   76,  1.41),
            ("25",   101, 0.889),
            ("35",   125, 0.641),
            ("50",   151, 0.473),
            ("70",   192, 0.328),
            ("95",   232, 0.236),
            ("120",  269, 0.188),
            ("150",  309, 0.153),
            ("185",  353, 0.123),
            ("240",  415, 0.094),
            ("300",  477, 0.077)
        };

        public static SldPanelSpec CreateSamplePanel()
        {
            var p = new SldPanelSpec
            {
                PanelName = "DB-T1",
                SupplyFrom = "MSB",
                DemandFactor = 0.8,
                VoltageV = 380,
                Circuits = new List<SldCircuitItem>
                {
                    new SldCircuitItem { Code = "L1", Name = "Chiếu sáng khu vực chung", PowerKw = 1.8, CosPhi = 0.9, Phases = 1, LengthM = 28 },
                    new SldCircuitItem { Code = "L2", Name = "Chiếu sáng hành lang & Exit", PowerKw = 1.2, CosPhi = 0.9, Phases = 1, LengthM = 35 },
                    new SldCircuitItem { Code = "S1", Name = "Ổ cắm văn phòng nhóm 1", PowerKw = 2.5, CosPhi = 0.85, Phases = 1, LengthM = 25 },
                    new SldCircuitItem { Code = "S2", Name = "Ổ cắm văn phòng nhóm 2", PowerKw = 2.5, CosPhi = 0.85, Phases = 1, LengthM = 32 },
                    new SldCircuitItem { Code = "AC1", Name = "Điều hòa FCU / Cassette 1", PowerKw = 3.2, CosPhi = 0.85, Phases = 1, LengthM = 22 },
                    new SldCircuitItem { Code = "AC2", Name = "Điều hòa VRV Outdoor 3P", PowerKw = 12.0, CosPhi = 0.88, Phases = 3, LengthM = 40 },
                    new SldCircuitItem { Code = "P1", Name = "Bơm cấp nước / Quạt thông gió", PowerKw = 5.5, CosPhi = 0.82, Phases = 3, LengthM = 30 },
                    new SldCircuitItem { Code = "SP1", Name = "Dự phòng (SPARE)", PowerKw = 2.0, CosPhi = 0.85, Phases = 1, LengthM = 20 }
                }
            };
            CalculateAndBalance(p);
            return p;
        }

        public static void CalculateAndBalance(SldPanelSpec panel)
        {
            if (panel == null) return;
            double l1 = 0, l2 = 0, l3 = 0;

            // 1. Cân pha tự động LPT cho tải 1 pha
            var singlePhase = panel.Circuits.Where(c => c.Phases == 1).OrderByDescending(c => c.PowerKw).ToList();
            foreach (var c in panel.Circuits.Where(x => x.Phases == 3))
            {
                c.AssignedPhase = "3P";
                l1 += c.PowerKw / 3.0;
                l2 += c.PowerKw / 3.0;
                l3 += c.PowerKw / 3.0;
            }
            foreach (var c in singlePhase)
            {
                if (l1 <= l2 && l1 <= l3) { c.AssignedPhase = "L1"; l1 += c.PowerKw; }
                else if (l2 <= l1 && l2 <= l3) { c.AssignedPhase = "L2"; l2 += c.PowerKw; }
                else { c.AssignedPhase = "L3"; l3 += c.PowerKw; }
            }

            // 2. Tính dòng, chọn Aptomat, chọn Cáp & sụt áp từng lộ
            foreach (var c in panel.Circuits)
            {
                double cos = Math.Max(0.6, Math.Min(1.0, c.CosPhi));
                double sin = Math.Sqrt(Math.Max(0, 1.0 - cos * cos));
                double iA = c.Phases == 3
                    ? (c.PowerKw * 1000.0) / (Math.Sqrt(3.0) * 380.0 * cos)
                    : (c.PowerKw * 1000.0) / (220.0 * cos);
                c.CurrentA = Math.Round(iA, 1);

                int cb = StdBreakers.FirstOrDefault(b => b >= iA * 1.25);
                if (cb == 0) cb = 1600;
                string pole = c.Phases == 3 ? "3P" : "1P";
                string brType = cb <= 63 ? "MCB" : "MCCB";
                string ka = cb <= 63 ? "6kA" : (cb <= 250 ? "25kA" : "36kA");
                c.BreakerSpec = $"{brType} {pole}-{cb}A {ka}";

                var cab = StdCables.FirstOrDefault(x => x.Ampacity >= cb * 1.05);
                if (string.IsNullOrEmpty(cab.Size)) cab = StdCables.Last();
                // Nếu sụt áp > 3% tự động nâng 1 cấp dây
                double vd = CalcVoltageDropPct(c.Phases, iA, c.LengthM, cab.ResOhmPerKm, cos, sin);
                if (vd > 3.0)
                {
                    int idx = Array.FindIndex(StdCables, x => x.Size == cab.Size);
                    if (idx >= 0 && idx + 1 < StdCables.Length)
                    {
                        cab = StdCables[idx + 1];
                        vd = CalcVoltageDropPct(c.Phases, iA, c.LengthM, cab.ResOhmPerKm, cos, sin);
                    }
                }
                c.VoltageDropPct = Math.Round(vd, 2);
                string earth = double.TryParse(cab.Size, NumberStyles.Any, CultureInfo.InvariantCulture, out double cs) && cs > 16
                    ? (cs / 2.0).ToString("0")
                    : cab.Size;
                c.CableSpec = c.Phases == 3
                    ? $"Cu/XLPE/PVC 4x{cab.Size} + E{earth}"
                    : $"Cu/PVC 2x{cab.Size} + E{earth}";
            }

            // 3. Tổng hợp tủ
            panel.PhaseL1Kw = Math.Round(l1, 2);
            panel.PhaseL2Kw = Math.Round(l2, 2);
            panel.PhaseL3Kw = Math.Round(l3, 2);
            double maxP = Math.Max(l1, Math.Max(l2, l3));
            double minP = Math.Min(l1, Math.Min(l2, l3));
            panel.UnbalancePct = maxP > 0.01 ? Math.Round((maxP - minP) / maxP * 100.0, 1) : 0;

            panel.TotalInstalledKw = Math.Round(panel.Circuits.Sum(c => c.PowerKw), 2);
            panel.TotalDemandKw = Math.Round(panel.TotalInstalledKw * panel.DemandFactor, 2);
            double avgCos = 0.85;
            panel.TotalCurrentA = Math.Round((panel.TotalDemandKw * 1000.0) / (Math.Sqrt(3.0) * 380.0 * avgCos), 1);

            int mainCb = StdBreakers.FirstOrDefault(b => b >= panel.TotalCurrentA * 1.25);
            if (mainCb == 0) mainCb = 1600;
            string mainKa = mainCb <= 100 ? "25kA" : (mainCb <= 400 ? "36kA" : "50kA");
            panel.MainBreaker = $"MCCB 3P-{mainCb}A {mainKa}";

            var mainCab = StdCables.FirstOrDefault(x => x.Ampacity >= mainCb * 1.05);
            if (string.IsNullOrEmpty(mainCab.Size)) mainCab = StdCables.Last();
            panel.MainCable = $"Cu/XLPE/PVC 4x{mainCab.Size} + E{mainCab.Size}";
        }

        private static double CalcVoltageDropPct(int phases, double iA, double lenM, double rOhmKm, double cos, double sin)
        {
            double xOhmKm = 0.08;
            double k = phases == 3 ? Math.Sqrt(3.0) : 2.0;
            double uV = phases == 3 ? 380.0 : 220.0;
            double du = k * iA * (lenM / 1000.0) * (rOhmKm * cos + xOhmKm * sin);
            return (du / uV) * 100.0;
        }

        /// <summary>
        /// Vẽ Sơ Đồ Nguyên Lý Tủ Điện (SLD) trực tiếp vào 1 Drafting View mới trong Revit 2025!
        /// </summary>
        public static string DrawSldInDraftingView(UIDocument uidoc, SldPanelSpec panel)
        {
            Document doc = uidoc.Document;
            CalculateAndBalance(panel);

            ViewFamilyType vft = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType))
                .Cast<ViewFamilyType>()
                .FirstOrDefault(x => x.ViewFamily == ViewFamily.Drafting);
            if (vft == null) return "Không tìm thấy ViewFamilyType Drafting View trong dự án.";

            TextNoteType textType = new FilteredElementCollector(doc)
                .OfClass(typeof(TextNoteType))
                .Cast<TextNoteType>()
                .FirstOrDefault();
            if (textType == null) return "Không tìm thấy TextNoteType trong dự án.";

            ViewDrafting sldView = null;
            string viewName = $"SLD - {panel.PanelName} ({DateTime.Now:HHmmss})";

            using (Transaction t = new Transaction(doc, $"NTT Điện - Vẽ SLD {panel.PanelName}"))
            {
                t.Start();
                sldView = ViewDrafting.Create(doc, vft.Id);
                try { sldView.Name = viewName; } catch { }
                sldView.Scale = 20;

                double M(double mm) => RevitUnitUtils.MmToFeet(mm);
                void DrawLine(double x1, double y1, double x2, double y2)
                {
                    if (Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1)) < 0.5) return;
                    doc.Create.NewDetailCurve(sldView, Line.CreateBound(new XYZ(M(x1), M(y1), 0), new XYZ(M(x2), M(y2), 0)));
                }
                void DrawBox(double x, double y, double w, double h)
                {
                    DrawLine(x, y, x + w, y);
                    DrawLine(x + w, y, x + w, y + h);
                    DrawLine(x + w, y + h, x, y + h);
                    DrawLine(x, y + h, x, y);
                }
                void PutText(double x, double y, string txt)
                {
                    if (string.IsNullOrWhiteSpace(txt)) return;
                    TextNote.Create(doc, sldView.Id, new XYZ(M(x), M(y), 0), txt, textType.Id);
                }

                int n = Math.Max(1, panel.Circuits.Count);
                double rowStep = 260.0;
                double totalH = Math.Max(1200, n * rowStep + 400);
                double busX = 1100.0;
                double busYBot = 200.0;
                double busYTop = busYBot + n * rowStep;

                // Khung bao tủ điện
                DrawBox(0, 0, 3600, totalH + 350);
                PutText(120, totalH + 260, $"SƠ ĐỒ NGUYÊN LÝ TỦ ĐIỆN: {panel.PanelName}   |   NGUỒN CẤP TỪ: {panel.SupplyFrom}");
                PutText(120, totalH + 150, $"P_đặt = {panel.TotalInstalledKw} kW  |  Kđt = {panel.DemandFactor}  |  P_tt = {panel.TotalDemandKw} kW  |  I_tt = {panel.TotalCurrentA} A  |  Cân pha: L1={panel.PhaseL1Kw} / L2={panel.PhaseL2Kw} / L3={panel.PhaseL3Kw} kW (Lệch {panel.UnbalancePct}%)");
                DrawLine(0, totalH + 40, 3600, totalH + 40);

                // Nguồn cấp đầu vào & Aptomat tổng MCCB (bên trái thanh cái)
                double midY = (busYBot + busYTop) * 0.5;
                DrawLine(150, midY, 550, midY);
                DrawBox(550, midY - 70, 260, 140);
                DrawLine(810, midY, busX, midY);
                PutText(150, midY + 130, $"TỪ {panel.SupplyFrom}\n{panel.MainCable}");
                PutText(560, midY + 45, panel.MainBreaker);

                // Thanh cái đồng Busbar đứng (vẽ 2 nét dày song song)
                DrawLine(busX - 10, busYBot - 80, busX - 10, busYTop + 80);
                DrawLine(busX + 10, busYBot - 80, busX + 10, busYTop + 80);
                PutText(busX - 90, busYTop + 170, "BUSBAR Cu 3P+N+E");

                // Vẽ từng mạch nhánh đi ra bên phải
                for (int i = 0; i < panel.Circuits.Count; i++)
                {
                    var c = panel.Circuits[i];
                    double y = busYTop - i * rowStep;

                    // Đường từ thanh cái -> MCB -> Ra tải
                    DrawLine(busX + 10, y, busX + 260, y);
                    DrawBox(busX + 260, y - 55, 220, 110);
                    DrawLine(busX + 480, y, busX + 1250, y);
                    // Mũi tên ra tải
                    DrawLine(busX + 1250, y, busX + 1190, y + 35);
                    DrawLine(busX + 1250, y, busX + 1190, y - 35);

                    PutText(busX + 270, y + 35, $"{c.Code}: {c.BreakerSpec}");
                    PutText(busX + 520, y + 85, $"{c.CableSpec} (L={c.LengthM}m | ΔU={c.VoltageDropPct}%)");
                    PutText(busX + 1300, y + 55, $"[{c.AssignedPhase}] {c.Name} — {c.PowerKw} kW ({c.CurrentA} A)");
                }

                t.Commit();
            }

            if (sldView != null)
            {
                uidoc.ActiveView = sldView;
                try
                {
                    var uiv = uidoc.GetOpenUIViews().FirstOrDefault(x => x.ViewId == sldView.Id);
                    uiv?.ZoomToFit();
                }
                catch { }
            }

            return $"Đã vẽ hoàn chỉnh Sơ Đồ Nguyên Lý (SLD) tủ '{panel.PanelName}' vào Drafting View '{viewName}'!";
        }
    }
}
