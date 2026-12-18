using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Động cơ Tính Toán Điện Toàn Mạng Đa Tủ theo chuẩn IEC 60364-5-52 / IEC 60909 / TCVN 9206-9207:
    /// - Lượt 1 (Bottom-Up): Tổng hợp công suất Pđặt / Ptt / Qtt / cos(phi) từ các tủ con lên tủ cha & MSB -> Chọn MBA, MPĐ, Thanh cái, Tụ bù.
    /// - Lượt 2 (Top-Down): Lan truyền tổng trở (R, X) từ Lưới trung áp -> MBA -> MSB -> DB -> SDB -> Lộ tải cuối:
    ///   tính Isc3max, ip, Isc1min, sụt áp cộng dồn ΣΔU%, kiểm tra dòng cho phép Iz (kt*kg), ổn định nhiệt I²t <= k²S² & bảo vệ chạm vỏ.
    /// </summary>
    public class ElectricalNetworkCalculatorService
    {
        private readonly ElectricalCalculator _singlePanelCalc = new ElectricalCalculator();

        public ElectricalProjectNetwork SolveNetwork(List<ElectricalPanel> panels, PowerSourceDesignModel sourceConfig)
        {
            ElectricalProjectNetwork net = new ElectricalProjectNetwork();
            net.SourceConfig = sourceConfig ?? new PowerSourceDesignModel();
            if (panels != null)
            {
                for (int i = 0; i < panels.Count; i++)
                {
                    if (panels[i] != null) net.Panels.Add(panels[i]);
                }
            }

            if (net.SourceConfig.IsPrivateSubstation)
            {
                if (net.SourceConfig.MaxLightingDropPercent < 5.5) net.SourceConfig.MaxLightingDropPercent = 6.0;
                if (net.SourceConfig.MaxPowerDropPercent < 7.5) net.SourceConfig.MaxPowerDropPercent = 8.0;
            }
            else
            {
                if (net.SourceConfig.MaxLightingDropPercent <= 0.1 || net.SourceConfig.MaxLightingDropPercent > 5.5) net.SourceConfig.MaxLightingDropPercent = 3.0;
                if (net.SourceConfig.MaxPowerDropPercent <= 0.1 || net.SourceConfig.MaxPowerDropPercent > 7.5) net.SourceConfig.MaxPowerDropPercent = 5.0;
            }

            if (net.Panels.Count == 0) return net;

            // Map tên tủ -> ElectricalPanel
            Dictionary<string, ElectricalPanel> panelMap = new Dictionary<string, ElectricalPanel>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < net.Panels.Count; i++)
            {
                string key = (net.Panels[i].PanelName ?? "").Trim();
                if (!string.IsNullOrEmpty(key) && !panelMap.ContainsKey(key))
                {
                    panelMap[key] = net.Panels[i];
                }
            }

            // Xây dựng danh sách con trực tiếp cho mỗi tủ (bảo vệ chống vòng lặp)
            Dictionary<string, List<ElectricalPanel>> childrenMap = new Dictionary<string, List<ElectricalPanel>>(StringComparer.OrdinalIgnoreCase);
            List<ElectricalPanel> roots = new List<ElectricalPanel>();
            for (int i = 0; i < net.Panels.Count; i++)
            {
                ElectricalPanel p = net.Panels[i];
                string parentName = (p.ParentPanelName ?? "").Trim();
                if (!string.IsNullOrEmpty(parentName) &&
                    !string.Equals(parentName, p.PanelName, StringComparison.OrdinalIgnoreCase) &&
                    panelMap.ContainsKey(parentName))
                {
                    if (!childrenMap.ContainsKey(parentName)) childrenMap[parentName] = new List<ElectricalPanel>();
                    childrenMap[parentName].Add(p);
                }
                else
                {
                    roots.Add(p);
                }
            }
            if (roots.Count == 0) roots.Add(net.Panels[0]);

            // LƯỢT 1 (BOTTOM-UP): Tính từng tủ từ lá lên gốc để đồng bộ phụ tải tủ con vào lộ tủ cha
            HashSet<string> visitedBottomUp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < roots.Count; i++)
            {
                SolveBottomUpRecursive(roots[i], childrenMap, visitedBottomUp, net.SourceConfig);
            }
            // Đảm bảo các tủ lẻ không thuộc root cũng được tính
            for (int i = 0; i < net.Panels.Count; i++)
            {
                if (!visitedBottomUp.Contains(net.Panels[i].PanelName ?? ""))
                {
                    SolveBottomUpRecursive(net.Panels[i], childrenMap, visitedBottomUp, net.SourceConfig);
                }
            }

            // TỔNG HỢP CÔNG SUẤT TOÀN DỰ ÁN & CHỌN MBA / MÁY PHÁT ĐIỆN
            ComputeProjectSources(roots, net.Panels, net.SourceConfig);

            // KHỞI TẠO TỔNG TRỞ NGUỒN (LƯỚI TRUNG ÁP + TRẠM MBA QUY ĐỔI VỀ 0.4kV, ĐƠN VỊ mΩ)
            double uNom = net.SourceConfig.NominalLineVoltageV > 100.0 ? net.SourceConfig.NominalLineVoltageV : 400.0;
            double sKppMVA = Math.Max(50.0, net.SourceConfig.UpstreamShortCircuitMVA);
            double zGridMOhm = (1.05 * uNom * uNom) / (sKppMVA * 1000.0); // mΩ
            double xGridMOhm = 0.995 * zGridMOhm;
            double rGridMOhm = 0.10 * xGridMOhm;

            double sTrafoKva = Math.Max(100.0, net.SourceConfig.TransformerKVA);
            int nTrafo = Math.Max(1, net.SourceConfig.TransformerCount);
            double ukPct = Math.Max(3.0, Math.Min(10.0, net.SourceConfig.TransformerUkPercent));
            double pkPct = Math.Max(0.5, Math.Min(ukPct * 0.6, net.SourceConfig.TransformerPkPercent));

            double zTrafoMOhm = ((ukPct / 100.0) * (uNom * uNom) / sTrafoKva) / nTrafo; // mΩ
            double rTrafoMOhm = ((pkPct / 100.0) * (uNom * uNom) / sTrafoKva) / nTrafo; // mΩ
            double xTrafoMOhm = Math.Sqrt(Math.Max(0.0, zTrafoMOhm * zTrafoMOhm - rTrafoMOhm * rTrafoMOhm));

            double rSourceMOhm = rGridMOhm + rTrafoMOhm;
            double xSourceMOhm = xGridMOhm + xTrafoMOhm;

            // LƯỢT 2 (TOP-DOWN): Lan truyền tổng trở ngắn mạch & sụt áp cộng dồn từ Nguồn -> Tủ -> Lộ Tải
            HashSet<string> visitedTopDown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < roots.Count; i++)
            {
                PanelTreeNodeItem rootNode = PropagateTopDownRecursive(
                    roots[i], "TRẠM MBA", rSourceMOhm, xSourceMOhm, 0.0,
                    childrenMap, visitedTopDown, net);
                if (rootNode != null) net.RootNodes.Add(rootNode);
            }

            // Đếm tổng kết Đạt / Cảnh báo / Không đạt
            int pass = 0, warn = 0, fail = 0;
            for (int i = 0; i < net.AuditRows.Count; i++)
            {
                if (net.AuditRows[i].Status == ElectricalAuditStatus.Pass) pass++;
                else if (net.AuditRows[i].Status == ElectricalAuditStatus.Warning) warn++;
                else fail++;
            }
            net.PassCount = pass;
            net.WarningCount = warn;
            net.FailCount = fail;

            return net;
        }

        private void SolveBottomUpRecursive(
            ElectricalPanel panel,
            Dictionary<string, List<ElectricalPanel>> childrenMap,
            HashSet<string> visited,
            PowerSourceDesignModel srcCfg)
        {
            if (panel == null) return;
            string pKey = panel.PanelName ?? "";
            if (visited.Contains(pKey)) return;
            visited.Add(pKey);

            // 1. Giải toàn bộ các tủ con trước
            List<ElectricalPanel> children;
            if (childrenMap.TryGetValue(pKey, out children) && children != null)
            {
                for (int i = 0; i < children.Count; i++)
                {
                    ElectricalPanel child = children[i];
                    SolveBottomUpRecursive(child, childrenMap, visited, srcCfg);

                    // Đồng bộ công suất tủ con lên lộ tương ứng trong tủ cha (nếu có lộ liên kết)
                    if (panel.Loads != null)
                    {
                        ElectricalLoad linkedLoad = FindLinkedFeederLoad(panel, child.PanelName);
                        if (linkedLoad != null)
                        {
                            linkedLoad.TargetChildPanelName = child.PanelName;
                            linkedLoad.Phase = child.PanelPhaseSystem;
                            linkedLoad.PowerKW = Math.Round(child.TotalCalculatedPowerKW, 3);
                            linkedLoad.LoadCosPhi = child.PowerFactor > 0.4 ? child.PowerFactor : 0.85;
                            linkedLoad.IsEssentialLoad = linkedLoad.IsEssentialLoad || child.IsEssentialPanel;
                            if (child.FeederLengthM > 0.5) linkedLoad.CableLength = child.FeederLengthM;
                        }
                    }
                }
            }

            // 2. Đồng bộ nhiệt độ thiết kế cho các lộ chưa tùy biến
            if (panel.Loads != null)
            {
                for (int i = 0; i < panel.Loads.Count; i++)
                {
                    ElectricalLoad ld = panel.Loads[i];
                    if (ld == null) continue;
                    if (ld.AmbientTempC <= 10.0) ld.AmbientTempC = srcCfg.AmbientTempC;
                    if (ld.LoadCosPhi <= 0.4)
                    {
                        ld.LoadCosPhi = IsLightingLoad(ld) ? 0.95 : (panel.PowerFactor > 0.4 ? panel.PowerFactor : 0.85);
                    }
                    if (ld.ParallelRuns < 1) ld.ParallelRuns = 1;
                    ld.InsulationType = IecCableCatalogService.InferInsulationFromCableType(ld.CableType);
                }
            }

            // 3. Chạy tính toán tủ đơn lẻ & thanh cái
            panel.TransformerKVA = srcCfg.TransformerKVA;
            _singlePanelCalc.CalculatePanel(panel);

            int mainCbA = ParseBreakerAmps(panel.MainBreakerSpec, (int)Math.Ceiling(panel.TotalCurrentA * 1.25));
            panel.BusbarSizeSpec = IecCableCatalogService.SuggestCopperBusbarSpec(mainCbA);

            // 4. Đồng bộ cáp nguồn xuất tuyến từ tủ cha (MSB -> DB) sang MainCableSpec của tủ con để trùng khớp 100% ΔU% & Isc
            if (children != null && panel.Loads != null)
            {
                for (int i = 0; i < children.Count; i++)
                {
                    ElectricalPanel child = children[i];
                    ElectricalLoad linkedLoad = FindLinkedFeederLoad(panel, child.PanelName);
                    if (linkedLoad != null && !string.IsNullOrEmpty(linkedLoad.FullCableString))
                    {
                        child.MainCableSpec = linkedLoad.FullCableString;
                        if (linkedLoad.CableLength > 0.5) child.FeederLengthM = linkedLoad.CableLength;
                    }
                }
            }
        }

        private static ElectricalLoad FindLinkedFeederLoad(ElectricalPanel parent, string childPanelName)
        {
            if (parent == null || parent.Loads == null || string.IsNullOrEmpty(childPanelName)) return null;
            for (int i = 0; i < parent.Loads.Count; i++)
            {
                ElectricalLoad l = parent.Loads[i];
                if (l == null) continue;
                if (!string.IsNullOrEmpty(l.TargetChildPanelName) &&
                    string.Equals(l.TargetChildPanelName.Trim(), childPanelName.Trim(), StringComparison.OrdinalIgnoreCase))
                    return l;
            }
            for (int i = 0; i < parent.Loads.Count; i++)
            {
                ElectricalLoad l = parent.Loads[i];
                if (l == null || string.IsNullOrEmpty(l.LoadName)) continue;
                string ln = l.LoadName.Trim();
                if (string.Equals(ln, childPanelName.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    ln.IndexOf(childPanelName.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                    return l;
            }
            return null;
        }

        private static void ComputeProjectSources(List<ElectricalPanel> roots, List<ElectricalPanel> allPanels, PowerSourceDesignModel src)
        {
            double sumInstKW = 0.0;
            double sumDemandKW = 0.0;
            double sumDemandKvar = 0.0;
            double sumEssentialKW = 0.0;
            double maxMotorKW = src.LargestMotorStartKW;
            double sumCapKvar = 0.0;

            for (int i = 0; i < roots.Count; i++)
            {
                ElectricalPanel r = roots[i];
                if (r == null) continue;
                sumInstKW += r.TotalInstalledPowerKW;
                sumDemandKW += r.TotalCalculatedPowerKW;
                double pf = Math.Max(0.6, Math.Min(0.99, r.PowerFactor > 0.4 ? r.PowerFactor : 0.85));
                sumDemandKvar += r.TotalCalculatedPowerKW * Math.Tan(Math.Acos(pf));
                sumCapKvar += r.CapacitorBankKvar;
            }

            // Tính tải ưu tiên (chạy Máy Phát Điện) trên toàn hệ thống (ưu tiên lấy ở roots để tránh cộng trùng)
            for (int i = 0; i < roots.Count; i++)
            {
                ElectricalPanel r = roots[i];
                if (r == null) continue;
                if (r.IsEssentialPanel)
                {
                    sumEssentialKW += r.TotalCalculatedPowerKW;
                }
                else if (r.Loads != null)
                {
                    for (int j = 0; j < r.Loads.Count; j++)
                    {
                        ElectricalLoad l = r.Loads[j];
                        if (l == null || l.IsSpare) continue;
                        bool isPcccOrEss = l.IsEssentialLoad ||
                            (!string.IsNullOrEmpty(l.LoadName) &&
                             (l.LoadName.ToUpperInvariant().Contains("PCCC") ||
                              l.LoadName.ToUpperInvariant().Contains("CHỮA CHÁY") ||
                              l.LoadName.ToUpperInvariant().Contains("SỰ CỐ") ||
                              l.LoadName.ToUpperInvariant().Contains("THANG MÁY") ||
                              l.LoadName.ToUpperInvariant().Contains("ƯU TIÊN")));
                        if (isPcccOrEss)
                        {
                            sumEssentialKW += l.PowerKW * (r.SimultaneousFactor > 0 ? r.SimultaneousFactor : 0.85);
                        }
                        if (l.PowerKW > maxMotorKW && !string.IsNullOrEmpty(l.LoadType) && l.LoadType.IndexOf("Động cơ", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            maxMotorKW = l.PowerKW;
                        }
                    }
                }
            }

            if (sumEssentialKW < 1.0 && sumDemandKW > 0.0)
            {
                // Nếu chưa đánh dấu tải ưu tiên, ước lượng sơ bộ 35% tổng phụ tải tính toán
                sumEssentialKW = sumDemandKW * 0.35;
            }

            double totalS = Math.Sqrt(sumDemandKW * sumDemandKW + sumDemandKvar * sumDemandKvar);
            double sysPf = totalS > 0.01 ? (sumDemandKW / totalS) : 0.85;

            src.TotalInstalledKW = Math.Round(sumInstKW, 2);
            src.TotalDemandKW = Math.Round(sumDemandKW, 2);
            src.TotalReactiveKvar = Math.Round(sumDemandKvar, 2);
            src.TotalDemandKVA = Math.Round(totalS, 2);
            src.SystemPowerFactor = Math.Round(sysPf, 3);
            src.TotalCapacitorKvar = Math.Round(sumCapKvar, 1);

            double targetRatio = Math.Max(0.5, Math.Min(0.95, src.TransformerTargetLoadRatio > 0 ? src.TransformerTargetLoadRatio : 0.80));
            int nTrafo = Math.Max(1, src.TransformerCount);
            double reqTrafoPerUnit = (totalS / targetRatio) / nTrafo;
            src.RecommendedTransformerKVA = IecCableCatalogService.SelectStandardTransformerKVA(reqTrafoPerUnit);
            if (src.AutoSelectTransformer)
            {
                src.TransformerKVA = src.RecommendedTransformerKVA;
            }
            src.TransformerLoadPercent = (src.TransformerKVA * nTrafo > 1.0)
                ? Math.Round((totalS / (src.TransformerKVA * nTrafo)) * 100.0, 1)
                : 0.0;

            double genPf = Math.Max(0.7, Math.Min(0.95, src.GeneratorPowerFactor > 0 ? src.GeneratorPowerFactor : 0.80));
            double essKva = sumEssentialKW / genPf;
            // Kiểm tra bước khởi động động cơ lớn nhất (giới hạn sụt áp MPĐ <= 15%): Sgen_min >= 2.2 * Pmotor_max
            double reqGenKva = Math.Max(essKva / 0.80, maxMotorKW * 2.5);
            src.EssentialDemandKW = Math.Round(sumEssentialKW, 2);
            src.EssentialDemandKVA = Math.Round(essKva, 2);
            src.LargestMotorStartKW = Math.Round(maxMotorKW, 2);
            src.RecommendedGeneratorKVA = IecCableCatalogService.SelectStandardGeneratorKVA(reqGenKva);
            if (src.AutoSelectTransformer && src.HasGenerator)
            {
                src.GeneratorKVA = src.RecommendedGeneratorKVA;
            }
            src.GeneratorLoadPercent = (src.GeneratorKVA > 1.0)
                ? Math.Round((essKva / src.GeneratorKVA) * 100.0, 1)
                : 0.0;
        }

        private PanelTreeNodeItem PropagateTopDownRecursive(
            ElectricalPanel panel,
            string parentNodeName,
            double rUpMOhm,
            double xUpMOhm,
            double upDropPercent,
            Dictionary<string, List<ElectricalPanel>> childrenMap,
            HashSet<string> visited,
            ElectricalProjectNetwork net)
        {
            if (panel == null) return null;
            string pKey = panel.PanelName ?? "DB";
            if (visited.Contains(pKey)) return null;
            visited.Add(pKey);

            double uNom = net.SourceConfig.NominalLineVoltageV > 100.0 ? net.SourceConfig.NominalLineVoltageV : 400.0;
            bool isSinglePhase = panel.IsSinglePhasePanel;

            // Tính tổng trở cáp cấp nguồn (Feeder) từ nút cha đến thanh cái tủ này
            string feederSize;
            int feederParallel;
            ParseCableSizeAndParallel(panel.MainCableSpec, out feederSize, out feederParallel);
            double feederLenM = Math.Max(0.0, panel.FeederLengthM);
            CableInsulationType feederIns = IecCableCatalogService.InferInsulationFromCableType(panel.MainCableSpec);
            double feederOpTemp = (feederIns == CableInsulationType.PVC_70C) ? 70.0 : 90.0;

            double rFeeder20MOhm = (feederLenM > 0.1)
                ? (IecCableCatalogService.GetResistanceOhmPerKm(feederSize, 20.0) * feederLenM / feederParallel)
                : 0.0;
            double xFeederMOhm = (feederLenM > 0.1)
                ? (IecCableCatalogService.GetReactanceOhmPerKm(feederSize) * feederLenM / feederParallel)
                : 0.0;

            double rBusMOhm = rUpMOhm + rFeeder20MOhm;
            double xBusMOhm = xUpMOhm + xFeederMOhm;
            double zBusMOhm = Math.Sqrt(rBusMOhm * rBusMOhm + xBusMOhm * xBusMOhm);

            // Ngắn mạch 3 pha cực đại IEC 60909 tại thanh cái tủ: Isc3max = (cmax * Un) / (sqrt(3) * Z)
            double isc3BusA = (zBusMOhm > 1e-4) ? ((1.05 * uNom * 1000.0) / (Math.Sqrt(3.0) * zBusMOhm)) : 50000.0;
            double isc3BusKA = Math.Round(isc3BusA / 1000.0, 2);
            double rxRatio = (xBusMOhm > 1e-4) ? (rBusMOhm / xBusMOhm) : 1.0;
            double kappa = 1.02 + 0.98 * Math.Exp(-3.0 * rxRatio);
            double ipKA = Math.Round(kappa * Math.Sqrt(2.0) * isc3BusKA, 2);

            // Ngắn mạch 1 pha cực tiểu tại thanh cái (hệ số nhiệt 1.25, vòng pha + PE)
            double rLoopBusMOhm = rUpMOhm * 1.25 + rFeeder20MOhm * 2.5;
            double xLoopBusMOhm = xUpMOhm + xFeederMOhm * 2.0;
            double zLoopBusMOhm = Math.Sqrt(rLoopBusMOhm * rLoopBusMOhm + xLoopBusMOhm * xLoopBusMOhm);
            double uPhase = uNom / Math.Sqrt(3.0);
            double isc1BusMinA = (zLoopBusMOhm > 1e-4) ? ((0.95 * uPhase * 1000.0) / zLoopBusMOhm) : 20000.0;

            // Sụt áp đoạn cáp nguồn (Feeder) đến tủ này
            double feederDropPct = 0.0;
            if (feederLenM > 0.1 && panel.TotalCurrentA > 0.1)
            {
                double rOp = IecCableCatalogService.GetResistanceOhmPerKm(feederSize, feederOpTemp) / feederParallel;
                double xOp = IecCableCatalogService.GetReactanceOhmPerKm(feederSize) / feederParallel;
                double pf = Math.Max(0.5, Math.Min(1.0, panel.PowerFactor > 0.4 ? panel.PowerFactor : 0.85));
                double sinP = Math.Sqrt(1.0 - pf * pf);
                double lKm = feederLenM / 1000.0;
                double dU = isSinglePhase
                    ? (2.0 * panel.TotalCurrentA * lKm * (rOp * pf + xOp * sinP))
                    : (Math.Sqrt(3.0) * panel.TotalCurrentA * lKm * (rOp * pf + xOp * sinP));
                double baseV = isSinglePhase ? (uNom / Math.Sqrt(3.0)) : uNom;
                feederDropPct = (dU / baseV) * 100.0;
            }
            double totalUpDropPct = Math.Round(upDropPercent + feederDropPct, 2);

            string recIcu = SelectRecommendedIcu(isc3BusKA);
            panel.UpstreamVoltageDropPercent = totalUpDropPct;
            panel.BusbarShortCircuitMaxKA = isc3BusKA;
            panel.BusbarShortCircuitMinA = Math.Round(isc1BusMinA, 0);
            panel.ShortCircuitKA = isc3BusKA;
            panel.SuggestedMainIcu = recIcu;

            ShortCircuitNodeResult scNode = new ShortCircuitNodeResult
            {
                NodeName = pKey,
                ParentNodeName = parentNodeName,
                ResistanceMaxMOhm = Math.Round(rBusMOhm, 3),
                ReactanceMOhm = Math.Round(xBusMOhm, 3),
                ImpedanceMaxMOhm = Math.Round(zBusMOhm, 3),
                Isc3MaxKA = isc3BusKA,
                PeakIpKA = ipKA,
                KappaFactor = Math.Round(kappa, 3),
                Isc1MinA = Math.Round(isc1BusMinA, 0),
                RecommendedIcu = recIcu,
                UpstreamDropPercent = totalUpDropPct
            };
            net.BusbarShortCircuits[pKey] = scNode;

            // Kiểm toán từng lộ trong tủ này
            int failInPanel = 0;
            int warnInPanel = 0;
            if (panel.Loads != null)
            {
                for (int i = 0; i < panel.Loads.Count; i++)
                {
                    ElectricalLoad ld = panel.Loads[i];
                    if (ld == null || ld.IsSpare) continue;
                    CircuitAuditRow row = AuditSingleCircuit(panel, ld, rBusMOhm, xBusMOhm, totalUpDropPct, net.SourceConfig);
                    net.AuditRows.Add(row);
                    if (row.Status == ElectricalAuditStatus.Fail) failInPanel++;
                    else if (row.Status == ElectricalAuditStatus.Warning) warnInPanel++;
                }
            }

            string badge = (failInPanel > 0) ? string.Format("LỖI ({0})", failInPanel)
                : (warnInPanel > 0 ? string.Format("CẢNH BÁO ({0})", warnInPanel) : "ĐẠT");

            PanelTreeNodeItem nodeItem = new PanelTreeNodeItem
            {
                PanelName = pKey,
                ParentName = parentNodeName,
                Panel = panel,
                ShortCircuit = scNode,
                StatusBadge = badge,
                SummaryLine = string.Format(CultureInfo.InvariantCulture,
                    "Ptt={0:0.0}kW | Itt={1:0.0}A | Isc={2:0.0}kA (Icu≥{3}) | ΔU={4:0.00}%",
                    panel.TotalCalculatedPowerKW, panel.TotalCurrentA, isc3BusKA, recIcu, totalUpDropPct)
            };

            // Đệ quy xuống các tủ con
            List<ElectricalPanel> children;
            if (childrenMap.TryGetValue(pKey, out children) && children != null)
            {
                for (int i = 0; i < children.Count; i++)
                {
                    PanelTreeNodeItem childNode = PropagateTopDownRecursive(
                        children[i], pKey, rBusMOhm, xBusMOhm, totalUpDropPct,
                        childrenMap, visited, net);
                    if (childNode != null) nodeItem.Children.Add(childNode);
                }
            }

            return nodeItem;
        }

        private CircuitAuditRow AuditSingleCircuit(
            ElectricalPanel panel,
            ElectricalLoad load,
            double rBusMOhm,
            double xBusMOhm,
            double upstreamDropPct,
            PowerSourceDesignModel srcCfg)
        {
            double uNom = srcCfg.NominalLineVoltageV > 100.0 ? srcCfg.NominalLineVoltageV : 400.0;
            bool is3P = (load.Phase == PhaseType.ThreePhase && !panel.IsSinglePhasePanel);
            double pf = Math.Max(0.5, Math.Min(1.0, load.LoadCosPhi > 0.4 ? load.LoadCosPhi : (panel.PowerFactor > 0.4 ? panel.PowerFactor : 0.85)));
            double ku = Math.Max(0.1, load.UsageFactorKu > 0.05 ? load.UsageFactorKu : 1.0);
            double pEffKW = load.PowerKW * ku;

            double uBase = is3P ? uNom : (uNom / Math.Sqrt(3.0));
            double ibA = is3P
                ? ((pEffKW * 1000.0) / (Math.Sqrt(3.0) * uBase * pf))
                : ((pEffKW * 1000.0) / (uBase * pf));
            load.CurrentA = Math.Round(ibA, 2);

            int inA = ParseBreakerAmps(load.BreakerSpec, SelectNextBreakerRating(ibA * 1.15));
            string condSize = !string.IsNullOrEmpty(load.ConductorSize) ? load.ConductorSize : "2.5";
            int parallel = Math.Max(1, load.ParallelRuns);
            CableInstallationMethod method = load.InstallMethod;
            CableInsulationType ins = IecCableCatalogService.InferInsulationFromCableType(load.CableType);
            load.InsulationType = ins;

            double tempC = (method == CableInstallationMethod.MethodD1_BuriedDuct)
                ? srcCfg.GroundTempC
                : (load.AmbientTempC > 10.0 ? load.AmbientTempC : srcCfg.AmbientTempC);

            double i0 = IecCableCatalogService.GetBaseAmpacityI0(condSize, method, ins, is3P);
            double kt = IecCableCatalogService.GetTemperatureFactorKt(tempC, ins, method);
            double kg = IecCableCatalogService.GetGroupingFactorKg(Math.Max(1, load.GroupedCircuitsCount), method);
            double iz = Math.Round(i0 * kt * kg * parallel, 1);

            load.AllowableCurrentIz = iz;
            load.CorrectionFactorTotal = Math.Round(kt * kg, 3);

            // Kiểm tra điều kiện dòng cho phép IEC 60364-4-43: Ib <= In <= Iz
            bool ampOk = (ibA <= inA + 0.05) && (inA <= iz + 0.05);

            // Tính sụt áp đoạn nhánh + cộng dồn từ nguồn
            double lenM = Math.Max(0.0, load.CableLength);
            double opTemp = (ins == CableInsulationType.PVC_70C) ? 70.0 : 90.0;
            double rOpKm = IecCableCatalogService.GetResistanceOhmPerKm(condSize, opTemp) / parallel;
            double xOpKm = IecCableCatalogService.GetReactanceOhmPerKm(condSize) / parallel;
            double sinP = Math.Sqrt(Math.Max(0.0, 1.0 - pf * pf));
            double lKm = lenM / 1000.0;

            double dU = is3P
                ? (Math.Sqrt(3.0) * ibA * lKm * (rOpKm * pf + xOpKm * sinP))
                : (2.0 * ibA * lKm * (rOpKm * pf + xOpKm * sinP));
            double segDropPct = (uBase > 10.0) ? ((dU / uBase) * 100.0) : 0.0;
            double cumDropPct = upstreamDropPct + segDropPct;
            double maxDrop = IsLightingLoad(load) ? srcCfg.MaxLightingDropPercent : srcCfg.MaxPowerDropPercent;

            load.VoltageDropPercent = Math.Round(segDropPct, 2);
            load.CumulativeVoltageDropPercent = Math.Round(cumDropPct, 2);
            bool vDropOk = (cumDropPct <= maxDrop + 0.01);
            load.IsVoltageDropExceeded = !vDropOk;

            // Tính ngắn mạch cuối tuyến (IEC 60909)
            double rBranch20MOhm = (lenM > 0.1)
                ? (IecCableCatalogService.GetResistanceOhmPerKm(condSize, 20.0) * lenM / parallel)
                : 0.0;
            double xBranchMOhm = (lenM > 0.1)
                ? (IecCableCatalogService.GetReactanceOhmPerKm(condSize) * lenM / parallel)
                : 0.0;

            double rEndMOhm = rBusMOhm + rBranch20MOhm;
            double xEndMOhm = xBusMOhm + xBranchMOhm;
            double zEndMOhm = Math.Sqrt(rEndMOhm * rEndMOhm + xEndMOhm * xEndMOhm);
            double isc3EndKA = (zEndMOhm > 1e-4) ? Math.Round(((1.05 * uNom * 1000.0) / (Math.Sqrt(3.0) * zEndMOhm)) / 1000.0, 2) : 0.0;

            string peSize = !string.IsNullOrEmpty(load.GroundSize) ? load.GroundSize : IecCableCatalogService.SuggestGroundSizeIec542(condSize);
            double rPe20MOhm = (lenM > 0.1)
                ? (IecCableCatalogService.GetResistanceOhmPerKm(peSize, 20.0) * lenM / parallel)
                : 0.0;
            double rLoopEndMOhm = rBusMOhm * 1.25 + (rBranch20MOhm + rPe20MOhm) * 1.25;
            double xLoopEndMOhm = xBusMOhm + xBranchMOhm * 2.0;
            double zLoopEndMOhm = Math.Sqrt(rLoopEndMOhm * rLoopEndMOhm + xLoopEndMOhm * xLoopEndMOhm);
            double isc1EndMinA = (zLoopEndMOhm > 1e-4) ? Math.Round((0.95 * (uNom / Math.Sqrt(3.0)) * 1000.0) / zLoopEndMOhm, 0) : 0.0;

            load.ShortCircuit3PhaseKA = isc3EndKA;
            load.ShortCircuit1PhaseMinA = isc1EndMinA;

            // Kiểm tra ổn định nhiệt cáp ngắn mạch tại đầu tuyến (IEC 60364-4-43): S >= Isc_bus * sqrt(t) / k
            double tClearS = (inA <= 63) ? 0.02 : (inA <= 250 ? 0.05 : 0.10);
            double kThermal = IecCableCatalogService.GetThermalConstantK(ins);
            double iscBusA = (Math.Sqrt(rBusMOhm * rBusMOhm + xBusMOhm * xBusMOhm) > 1e-4)
                ? ((1.05 * uNom * 1000.0) / (Math.Sqrt(3.0) * Math.Sqrt(rBusMOhm * rBusMOhm + xBusMOhm * xBusMOhm)))
                : 10000.0;
            // Giới hạn năng lượng cắt nhanh của MCB (let-through energy) nếu là MCB <= 63A
            double minThermalS = (inA <= 63)
                ? Math.Min(6.0, (Math.Min(iscBusA, 6000.0) * Math.Sqrt(tClearS)) / kThermal)
                : ((iscBusA * Math.Sqrt(tClearS)) / kThermal);
            double actualTotalS = IecCableCatalogService.ParseSizeMm2(condSize) * parallel;
            bool thermalOk = (actualTotalS >= minThermalS - 0.05);
            load.ThermalCheckPassed = thermalOk;

            // Kiểm tra cắt bảo vệ chạm vỏ (Isc1min >= Im ≈ 10*In cho MCB C / MCCB từ nhiệt)
            double magTripA = (inA <= 63) ? (inA * 10.0) : (inA * 8.0);
            bool protOk = (isc1EndMinA >= magTripA);

            List<string> notes = new List<string>();
            if (!ampOk) notes.Add(string.Format(CultureInfo.InvariantCulture, "Cáp thiếu tải (In={0}A > Iz={1:0.0}A)", inA, iz));
            if (!vDropOk) notes.Add(string.Format(CultureInfo.InvariantCulture, "Vượt sụt áp (ΣΔU={0:0.00}% > {1:0.#}%)", cumDropPct, maxDrop));
            if (!thermalOk) notes.Add(string.Format(CultureInfo.InvariantCulture, "Không đạt ổn định nhiệt (S={0:0.#} < {1:0.0}mm²)", actualTotalS, minThermalS));
            if (!protOk) notes.Add(string.Format(CultureInfo.InvariantCulture, "Isc1min={0:0}A < Im={1:0}A (nên dùng RCBO/tăng cỡ cáp)", isc1EndMinA, magTripA));

            ElectricalAuditStatus st = ElectricalAuditStatus.Pass;
            string stTxt = "ĐẠT";
            if (!ampOk || !thermalOk)
            {
                st = ElectricalAuditStatus.Fail;
                stTxt = "KHÔNG ĐẠT";
            }
            else if (!vDropOk || !protOk)
            {
                st = ElectricalAuditStatus.Warning;
                stTxt = "CẢNH BÁO";
            }

            load.AuditStatus = st;
            load.AuditMessage = notes.Count > 0 ? string.Join("; ", notes.ToArray()) : "Đạt chuẩn IEC 60364 / TCVN 9207";

            return new CircuitAuditRow
            {
                PanelName = panel.PanelName,
                CircuitNumber = load.CircuitNumber,
                LoadName = load.LoadName,
                LoadType = load.LoadType,
                PhaseLabel = is3P ? "3P" : "1P",
                PowerKW = load.PowerKW,
                CosPhi = pf,
                CurrentIbA = Math.Round(ibA, 2),
                BreakerInA = inA,
                BreakerSpec = load.BreakerSpec,
                InstallMethodCode = IecCableCatalogService.GetMethodShortCode(method),
                InsulationLabel = (ins == CableInsulationType.PVC_70C) ? "PVC 70°C" : "XLPE 90°C",
                ParallelRuns = parallel,
                ConductorSize = condSize,
                CableSpec = load.FullCableString,
                BaseAmpacityI0A = i0,
                KtFactor = kt,
                KgFactor = kg,
                AllowableIzA = iz,
                LengthM = lenM,
                SegmentDropPercent = Math.Round(segDropPct, 2),
                CumulativeDropPercent = Math.Round(cumDropPct, 2),
                MaxAllowedDropPercent = maxDrop,
                Isc3EndKA = isc3EndKA,
                Isc1MinEndA = isc1EndMinA,
                MinThermalAreaMm2 = Math.Round(minThermalS, 1),
                ActualAreaMm2 = actualTotalS,
                AmpacityOk = ampOk,
                VoltageDropOk = vDropOk,
                ThermalOk = thermalOk,
                ProtectionOk = protOk,
                Status = st,
                StatusText = stTxt,
                AuditNote = load.AuditMessage,
                SourceLoad = load,
                SourcePanel = panel
            };
        }

        /// <summary>
        /// Tự động nâng tiết diện cáp / số sợi song song cho toàn bộ các lộ chưa đạt (Iz, ΣΔU%, I²t, bảo vệ chạm vỏ)
        /// </summary>
        public int AutoOptimizeNetwork(ElectricalProjectNetwork net)
        {
            if (net == null || net.AuditRows == null) return 0;
            int optimizedCount = 0;

            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < net.AuditRows.Count; i++)
                {
                    CircuitAuditRow row = net.AuditRows[i];
                    if (row == null || row.SourceLoad == null || row.Status == ElectricalAuditStatus.Pass) continue;

                    ElectricalLoad ld = row.SourceLoad;
                    int curIdx = IecCableCatalogService.GetSizeIndex(ld.ConductorSize);
                    bool changed = false;

                    // Nếu In < Ib -> nâng CB lên bậc kế tiếp
                    if (row.CurrentIbA > row.BreakerInA)
                    {
                        int nextCb = SelectNextBreakerRating(row.CurrentIbA * 1.15);
                        ld.IsBreakerUserDefined = false;
                        ld.UpdateBreakerSpecFromType(nextCb);
                        changed = true;
                    }

                    // Tăng tiết diện dần cho tới khi thỏa Iz, ΣΔU% và ổn định nhiệt
                    int guard = 0;
                    while (guard < 16)
                    {
                        guard++;
                        ShortCircuitNodeResult scBus;
                        double rBus = 5.0, xBus = 10.0, upDrop = 0.0;
                        if (net.BusbarShortCircuits.TryGetValue(row.PanelName ?? "", out scBus) && scBus != null)
                        {
                            rBus = scBus.ResistanceMaxMOhm;
                            xBus = scBus.ReactanceMOhm;
                            upDrop = scBus.UpstreamDropPercent;
                        }
                        CircuitAuditRow reChk = AuditSingleCircuit(row.SourcePanel, ld, rBus, xBus, upDrop, net.SourceConfig);
                        if (reChk.AmpacityOk && reChk.VoltageDropOk && reChk.ThermalOk && reChk.ProtectionOk)
                            break;

                        if (curIdx < IecCableCatalogService.StandardSizes.Length - 2) // tối đa 300mm2 / sợi
                        {
                            curIdx++;
                            ld.ConductorSize = IecCableCatalogService.StandardSizes[curIdx];
                            ld.GroundSize = IecCableCatalogService.SuggestGroundSizeIec542(ld.ConductorSize);
                            ld.IsCableUserDefined = true;
                            ld.UpdateCableSpec();
                            changed = true;
                        }
                        else if (ld.ParallelRuns < 4)
                        {
                            ld.ParallelRuns++;
                            curIdx = IecCableCatalogService.GetSizeIndex("150");
                            ld.ConductorSize = IecCableCatalogService.StandardSizes[curIdx];
                            ld.GroundSize = IecCableCatalogService.SuggestGroundSizeIec542(ld.ConductorSize);
                            ld.IsCableUserDefined = true;
                            ld.UpdateCableSpec();
                            changed = true;
                        }
                        else
                        {
                            break;
                        }
                    }

                    if (changed) optimizedCount++;
                }

                // Giải lại toàn mạng sau khi tối ưu
                ElectricalProjectNetwork refreshed = SolveNetwork(net.Panels, net.SourceConfig);
                net.RootNodes = refreshed.RootNodes;
                net.BusbarShortCircuits = refreshed.BusbarShortCircuits;
                net.AuditRows = refreshed.AuditRows;
                net.PassCount = refreshed.PassCount;
                net.WarningCount = refreshed.WarningCount;
                net.FailCount = refreshed.FailCount;
            }

            return optimizedCount;
        }

        public static bool IsLightingLoad(ElectricalLoad load)
        {
            if (load == null) return false;
            string lt = (load.LoadType ?? "").ToUpperInvariant();
            string ln = (load.LoadName ?? "").ToUpperInvariant();
            return lt.Contains("LIGHT") || lt.Contains("CHIẾU SÁNG") || ln.Contains("CHIẾU SÁNG") || ln.Contains("ĐÈN");
        }

        public static int ParseBreakerAmps(string spec, int fallback)
        {
            if (!string.IsNullOrEmpty(spec))
            {
                Match m = Regex.Match(spec, @"(\d+)\s*A", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    int v;
                    if (int.TryParse(m.Groups[1].Value, out v) && v > 0) return v;
                }
            }
            return fallback;
        }

        public static int SelectNextBreakerRating(double targetAmps)
        {
            for (int i = 0; i < IecCableCatalogService.StandardBreakerRatingsA.Length; i++)
            {
                if (IecCableCatalogService.StandardBreakerRatingsA[i] >= targetAmps)
                    return IecCableCatalogService.StandardBreakerRatingsA[i];
            }
            return IecCableCatalogService.StandardBreakerRatingsA[IecCableCatalogService.StandardBreakerRatingsA.Length - 1];
        }

        public static string SelectRecommendedIcu(double iscKA)
        {
            if (iscKA <= 6.0) return "6kA";
            if (iscKA <= 10.0) return "10kA";
            if (iscKA <= 15.0) return "15kA";
            if (iscKA <= 25.0) return "25kA";
            if (iscKA <= 36.0) return "36kA";
            if (iscKA <= 50.0) return "50kA";
            if (iscKA <= 65.0) return "65kA";
            return "85kA";
        }

        public static void ParseCableSizeAndParallel(string cableSpec, out string sizeStr, out int parallelRuns)
        {
            sizeStr = "35";
            parallelRuns = 1;
            if (string.IsNullOrEmpty(cableSpec)) return;

            // Tách phần cáp pha trước dấu '+' (bỏ qua phần dây PE + E...mm2)
            string mainPart = cableSpec;
            int plusIdx = mainPart.IndexOf('+');
            if (plusIdx > 0) mainPart = mainPart.Substring(0, plusIdx);

            // Số sợi song song: "2x[...]" hoặc "2x(4x1Cx150mm2)" — KHÔNG nhầm "4x(Cu/XLPE/PVC 1C-50mm2)" (4 lõi đơn 3P+N)
            Match mpBracket = Regex.Match(mainPart, @"^\s*(\d+)\s*[xX×]\s*\[");
            if (mpBracket.Success)
            {
                int pr;
                if (int.TryParse(mpBracket.Groups[1].Value, out pr) && pr >= 1 && pr <= 8) parallelRuns = pr;
            }
            else
            {
                Match mpParen = Regex.Match(mainPart, @"^\s*(\d+)\s*[xX×]\s*\(\s*\d+\s*[xX×]\s*1C", RegexOptions.IgnoreCase);
                if (mpParen.Success)
                {
                    int pr;
                    if (int.TryParse(mpParen.Groups[1].Value, out pr) && pr >= 1 && pr <= 8) parallelRuns = pr;
                }
            }

            // Tiết diện pha: hỗ trợ cả "4C-25mm2", "1C-50mm2", "4Cx25mm2", "1Cx150mm2"
            Match ms = Regex.Match(mainPart, @"(?:\d+C\s*[-xX×]|[xX×-])\s*(\d+(?:[.,]\d+)?)\s*mm", RegexOptions.IgnoreCase);
            if (ms.Success)
            {
                sizeStr = ms.Groups[1].Value.Replace(",", ".");
            }
        }

        /// <summary>
        /// Tạo dự án mẫu 3 cấp (MSB -> DB-T1, DB-HVAC, DB-PCCC) để kiểm thử & minh họa ngay
        /// </summary>
        public static List<ElectricalPanel> CreateSampleMultiPanelProject()
        {
            ElectricalPanel dbT1 = new ElectricalPanel
            {
                PanelName = "DB-T1",
                ParentPanelName = "MSB",
                PanelPhaseSystem = PhaseType.ThreePhase,
                VoltageV = 400,
                SimultaneousFactor = 0.85,
                PowerFactor = 0.88,
                FeederLengthM = 35.0
            };
            dbT1.Loads.Add(new ElectricalLoad { CircuitNumber = "L1", LoadName = "Chiếu sáng Văn phòng T1", LoadType = "Chiếu sáng", Phase = PhaseType.SinglePhase, PowerKW = 1.8, LoadCosPhi = 0.95, CableLength = 30, InstallMethod = CableInstallationMethod.MethodB1_ConduitSingleCore, GroupedCircuitsCount = 3 });
            dbT1.Loads.Add(new ElectricalLoad { CircuitNumber = "L2", LoadName = "Chiếu sáng Hành lang & Sự cố", LoadType = "Chiếu sáng", Phase = PhaseType.SinglePhase, PowerKW = 1.2, LoadCosPhi = 0.95, CableLength = 42, IsEssentialLoad = true, InstallMethod = CableInstallationMethod.MethodB1_ConduitSingleCore, GroupedCircuitsCount = 3 });
            dbT1.Loads.Add(new ElectricalLoad { CircuitNumber = "S1", LoadName = "Ổ cắm khu làm việc A", LoadType = "Ổ cắm", Phase = PhaseType.SinglePhase, PowerKW = 3.2, LoadCosPhi = 0.90, CableLength = 28, InstallMethod = CableInstallationMethod.MethodB1_ConduitSingleCore, GroupedCircuitsCount = 4 });
            dbT1.Loads.Add(new ElectricalLoad { CircuitNumber = "S2", LoadName = "Ổ cắm khu làm việc B", LoadType = "Ổ cắm", Phase = PhaseType.SinglePhase, PowerKW = 3.0, LoadCosPhi = 0.90, CableLength = 36, InstallMethod = CableInstallationMethod.MethodB1_ConduitSingleCore, GroupedCircuitsCount = 4 });
            dbT1.Loads.Add(new ElectricalLoad { CircuitNumber = "AC1", LoadName = "Dàn nóng VRV-T1", LoadType = "Động cơ", Phase = PhaseType.ThreePhase, PowerKW = 16.5, LoadCosPhi = 0.85, CableLength = 40, InstallMethod = CableInstallationMethod.MethodE_TrayMultiCore, GroupedCircuitsCount = 4 });

            ElectricalPanel dbHvac = new ElectricalPanel
            {
                PanelName = "DB-HVAC",
                ParentPanelName = "MSB",
                PanelPhaseSystem = PhaseType.ThreePhase,
                VoltageV = 400,
                SimultaneousFactor = 0.85,
                PowerFactor = 0.85,
                FeederLengthM = 45.0
            };
            dbHvac.Loads.Add(new ElectricalLoad { CircuitNumber = "M1", LoadName = "Bơm nước lạnh CHWP-01", LoadType = "Động cơ", Phase = PhaseType.ThreePhase, PowerKW = 22.0, LoadCosPhi = 0.85, CableLength = 35, Starter = StarterType.StarDelta, InstallMethod = CableInstallationMethod.MethodE_TrayMultiCore, GroupedCircuitsCount = 3 });
            dbHvac.Loads.Add(new ElectricalLoad { CircuitNumber = "M2", LoadName = "Quạt cấp gió tươi PAU-01", LoadType = "Động cơ", Phase = PhaseType.ThreePhase, PowerKW = 11.0, LoadCosPhi = 0.85, CableLength = 45, Starter = StarterType.VFD, InstallMethod = CableInstallationMethod.MethodE_TrayMultiCore, GroupedCircuitsCount = 3 });
            dbHvac.Loads.Add(new ElectricalLoad { CircuitNumber = "M3", LoadName = "Quạt hút thải EAF-01", LoadType = "Động cơ", Phase = PhaseType.ThreePhase, PowerKW = 7.5, LoadCosPhi = 0.85, CableLength = 50, InstallMethod = CableInstallationMethod.MethodE_TrayMultiCore, GroupedCircuitsCount = 3 });

            ElectricalPanel dbPccc = new ElectricalPanel
            {
                PanelName = "DB-PCCC",
                ParentPanelName = "MSB",
                PanelPhaseSystem = PhaseType.ThreePhase,
                VoltageV = 400,
                SimultaneousFactor = 1.0,
                PowerFactor = 0.85,
                FeederLengthM = 28.0,
                IsEssentialPanel = true
            };
            dbPccc.Loads.Add(new ElectricalLoad { CircuitNumber = "FP1", LoadName = "Bơm chữa cháy điện chính", LoadType = "Động cơ", Phase = PhaseType.ThreePhase, PowerKW = 30.0, LoadCosPhi = 0.85, CableLength = 22, Starter = StarterType.StarDelta, IsEssentialLoad = true, InstallMethod = CableInstallationMethod.MethodE_TrayMultiCore, GroupedCircuitsCount = 2 });
            dbPccc.Loads.Add(new ElectricalLoad { CircuitNumber = "FP2", LoadName = "Quạt tăng áp cầu thang", LoadType = "Động cơ", Phase = PhaseType.ThreePhase, PowerKW = 15.0, LoadCosPhi = 0.85, CableLength = 48, IsEssentialLoad = true, InstallMethod = CableInstallationMethod.MethodE_TrayMultiCore, GroupedCircuitsCount = 2 });

            ElectricalPanel msb = new ElectricalPanel
            {
                PanelName = "MSB",
                ParentPanelName = "",
                PanelPhaseSystem = PhaseType.ThreePhase,
                VoltageV = 400,
                SimultaneousFactor = 0.85,
                PowerFactor = 0.85,
                HasCapacitorBank = true,
                TargetCosPhi = 0.95,
                Incomer = IncomerType.DualATS,
                FeederLengthM = 12.0
            };
            msb.Loads.Add(new ElectricalLoad { CircuitNumber = "F01", LoadName = "Cấp nguồn tủ DB-T1", TargetChildPanelName = "DB-T1", LoadType = "Tủ phân phối", Phase = PhaseType.ThreePhase, PowerKW = 25.0, CableLength = 35, InstallMethod = CableInstallationMethod.MethodE_TrayMultiCore, GroupedCircuitsCount = 3 });
            msb.Loads.Add(new ElectricalLoad { CircuitNumber = "F02", LoadName = "Cấp nguồn tủ DB-HVAC", TargetChildPanelName = "DB-HVAC", LoadType = "Tủ phân phối", Phase = PhaseType.ThreePhase, PowerKW = 35.0, CableLength = 45, InstallMethod = CableInstallationMethod.MethodE_TrayMultiCore, GroupedCircuitsCount = 3 });
            msb.Loads.Add(new ElectricalLoad { CircuitNumber = "F03", LoadName = "Cấp nguồn tủ DB-PCCC", TargetChildPanelName = "DB-PCCC", LoadType = "Tủ PCCC", Phase = PhaseType.ThreePhase, PowerKW = 45.0, CableLength = 28, IsEssentialLoad = true, InstallMethod = CableInstallationMethod.MethodE_TrayMultiCore, GroupedCircuitsCount = 2 });

            return new List<ElectricalPanel> { msb, dbT1, dbHvac, dbPccc };
        }
    }
}
