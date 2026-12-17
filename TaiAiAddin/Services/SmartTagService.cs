using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;
using TaiAiAddin.Views;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Động cơ Đánh Tag Thông Minh MEP (chuẩn thiết kế TCVN 8-1:2002 / TCVN 7284):
    /// - ATAGSET  : Mở cửa sổ tùy chỉnh 5 phân hệ (lưu JSON vĩnh viễn + Live Preview 1:1)
    /// - ATAG     : Click từng đối tượng -> tự đọc XData/Block -> đặt Tag 2 dòng (MLeader _DOT / MText)
    /// - ATAGAUTO : Quét hàng loạt chuẩn TCVN (Zero Leader Crossing, Anti-Overlap, tự đánh số TB)
    /// - ATAGSYNC : Đồng bộ 1-click toàn bộ Tag khi sửa kích thước / cao độ EL trên đối tượng gốc
    /// </summary>
    public static class SmartTagService
    {
        public const string RegAppSmartTag = "NTT_SMART_TAG";
        private static SmartTagConfig _cachedConfig = null;
        private static SmartTagDialog _activeDialog = null;

        public static SmartTagConfig GetConfig()
        {
            if (_cachedConfig == null)
                _cachedConfig = SmartTagConfig.LoadFromDisk();
            return _cachedConfig.Clone();
        }

        public static void SaveConfig(SmartTagConfig cfg)
        {
            if (cfg == null) return;
            _cachedConfig = cfg.Clone();
            _cachedConfig.SaveToDisk();
        }

        public static void ShowSmartTagDialog(Document doc)
        {
            if (doc == null) return;
            try
            {
                if (_activeDialog != null)
                {
                    if (_activeDialog.WindowState == System.Windows.WindowState.Minimized)
                        _activeDialog.WindowState = System.Windows.WindowState.Normal;
                    _activeDialog.Activate();
                    return;
                }
                SmartTagConfig cur = GetConfig();
                _activeDialog = new SmartTagDialog(cur);
                _activeDialog.Closed += delegate { _activeDialog = null; };
                // Mở dạng MODELESS như cửa sổ tìm Block: vừa giữ cửa sổ nổi vừa thao tác pan/zoom/chọn trên CAD tự do!
                Application.ShowModelessWindow(_activeDialog);
            }
            catch (System.Exception ex)
            {
                doc.Editor.WriteMessage("\n[LỖI MỞ SMART TAG] " + ex.Message + "\n");
            }
        }

        private static string GetEffectiveBlockName(BlockReference br, Transaction tr)
        {
            if (br == null || tr == null) return "";
            try
            {
                ObjectId btrId = br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord;
                if (btrId.IsValid && !btrId.IsErased)
                {
                    BlockTableRecord btr = tr.GetObject(btrId, OpenMode.ForRead, false) as BlockTableRecord;
                    if (btr != null) return btr.Name ?? "";
                }
            }
            catch { }
            return br.Name ?? "";
        }

        private static double ParseElevMmSafe(string elevText, double defaultMm)
        {
            if (string.IsNullOrWhiteSpace(elevText)) return defaultMm;
            double v;
            if (Mep3DExtractorService.TryParseElevationMm(elevText, out v)) return v;
            return defaultMm;
        }

        private static string FormatTemplate(string tpl, Dictionary<string, string> tokens)
        {
            if (string.IsNullOrWhiteSpace(tpl)) return "";
            string res = tpl;
            foreach (KeyValuePair<string, string> kv in tokens)
            {
                res = res.Replace("{" + kv.Key + "}", kv.Value ?? "");
            }
            // Dọn gọn các dấu thừa nếu biến rỗng (VD: "(i=%)" -> "")
            res = res.Replace(" (i=%)", "").Replace("(i=%)", "").Replace(" - ", " - ").Trim();
            while (res.Contains("  ")) res = res.Replace("  ", " ");
            if (res.EndsWith("-")) res = res.Substring(0, res.Length - 1).Trim();
            return res;
        }

        private static bool IsIgnoredFittingOrSupport(string upperName)
        {
            if (string.IsNullOrEmpty(upperName)) return false;
            return upperName.Contains("GIADO") || upperName.Contains("KEPONG") || upperName.Contains("MANGSONG") ||
                   upperName.Contains("KHOPNOI") || upperName.Contains("FLANGE") || upperName.Contains("BICH") ||
                   upperName.Contains("BOLT") || upperName.Contains("TYTREO") || upperName.Contains("ENDCAP");
        }

        private static void FormatPortsClockwiseFromMain(
            BlockReference br,
            List<KeyValuePair<Vector3d, string>> localWPorts,
            List<string> localHVals,
            out string wOut,
            out string hOut)
        {
            wOut = "";
            hOut = "";
            if (localWPorts == null || localWPorts.Count == 0) return;
            Matrix3d xf = (br != null) ? br.BlockTransform : Matrix3d.Identity;
            List<int> order = new List<int>(localWPorts.Count);
            double[] angles = new double[localWPorts.Count];
            double[] wNums = new double[localWPorts.Count];
            double maxW = -1.0;

            for (int i = 0; i < localWPorts.Count; i++)
            {
                order.Add(i);
                Vector3d wv = localWPorts[i].Key.TransformBy(xf);
                double ang = Math.Atan2(wv.Y, wv.X);
                // Sắp xếp theo chiều kim đồng hồ bắt đầu từ TRÁI qua PHẢI (9h = 0°, 12h = 90°, 3h = 180°, 6h = 270°)
                double cwFromLeft = (Math.PI - ang) % (2.0 * Math.PI);
                if (cwFromLeft < -1e-4) cwFromLeft += 2.0 * Math.PI;
                if (cwFromLeft < 0.0 || Math.Abs(cwFromLeft - 2.0 * Math.PI) < 1e-4) cwFromLeft = 0.0;
                angles[i] = cwFromLeft;

                double wn;
                double.TryParse(localWPorts[i].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out wn);
                wNums[i] = wn;
                if (wn > maxW) maxW = wn;
            }

            order.Sort(delegate(int a, int b) { return angles[a].CompareTo(angles[b]); });

            // Ưu tiên điểm đánh số đầu tiên (#1) là NHÁNH CHÍNH (cỡ W lớn nhất), nếu có nhiều nhánh chính thì lấy nhánh gần phía Trái nhất theo chiều kim đồng hồ!
            int startIdx = 0;
            for (int i = 0; i < order.Count; i++)
            {
                if (Math.Abs(wNums[order[i]] - maxW) < 0.5)
                {
                    startIdx = i;
                    break;
                }
            }

            string[] wRes = new string[order.Count];
            string[] hRes = (localHVals != null && localHVals.Count == order.Count) ? new string[order.Count] : null;
            for (int k = 0; k < order.Count; k++)
            {
                int idx = order[(startIdx + k) % order.Count];
                wRes[k] = localWPorts[idx].Value;
                if (hRes != null) hRes[k] = localHVals[idx];
            }
            wOut = string.Join("/", wRes);
            if (hRes != null) hOut = string.Join("/", hRes);
        }

        public static bool TryExtractTagInfo(
            Entity ent,
            Transaction tr,
            SmartTagConfig cfg,
            int seqNum,
            out SmartTagDiscipline disc,
            out string line1,
            out string line2,
            out Point3d anchorPt,
            out Vector3d runDir)
        {
            disc = SmartTagDiscipline.Equipment;
            line1 = "";
            line2 = "";
            anchorPt = Point3d.Origin;
            runDir = Vector3d.XAxis;
            if (ent == null || ent.IsErased || cfg == null) return false;
            if (ent is Dimension || ent is DBText || ent is MText || ent is MLeader || ent is Hatch) return false;

            string layerU = (ent.Layer ?? "").ToUpperInvariant();
            BlockReference br = ent as BlockReference;
            string bn = (br != null) ? GetEffectiveBlockName(br, tr) : "";
            string bnU = bn.ToUpperInvariant();

            if (br != null && IsIgnoredFittingOrSupport(bnU)) return false;

            // Tính tâm neo & hướng tuyến mặc định
            try
            {
                Extents3d ext = ent.GeometricExtents;
                anchorPt = new Point3d((ext.MinPoint.X + ext.MaxPoint.X) * 0.5, (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5, 0.0);
            }
            catch
            {
                if (br != null) anchorPt = new Point3d(br.Position.X, br.Position.Y, 0.0);
            }
            if (br != null) runDir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
            else if (ent is Line)
            {
                Line ln = (Line)ent;
                Vector3d v = new Point3d(ln.EndPoint.X, ln.EndPoint.Y, 0.0) - new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0.0);
                if (v.Length > 1.0) runDir = v.GetNormal();
            }

            Dictionary<string, string> tk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            tk["Type"] = "";
            tk["W"] = "300";
            tk["H"] = "100";
            tk["T"] = "1.5";
            tk["Mat"] = "STĐ";
            tk["D"] = "20";
            tk["Sys"] = "MEP";
            tk["Slope"] = "";
            tk["BOP"] = "3200";
            tk["EL"] = "3200";
            tk["Prefix"] = "";
            tk["Num"] = seqNum.ToString("D2", CultureInfo.InvariantCulture);

            // 1. NHẬN DIỆN THANG MÁNG CÁP (TMC — BAO GỒM CẢ THÂN MÁNG & TẤT CẢ PHỤ KIỆN CO / TÊ / CHỮ THẬP / CÔN THU / CO ĐỨNG)
            CableTrayParams tmcP;
            bool hasTmcXd = CableTrayService.TryReadTmcXData(ent, out tmcP) && tmcP != null && tmcP.WidthMm > 10.0;
            bool isTmcFitBlock = (br != null) && (
                bnU.StartsWith("NTT_CROSS_") || bnU.StartsWith("NTT_TEE_") || bnU.StartsWith("NTT_REDUCER_") ||
                bnU.StartsWith("NTT_ELBOW90_") || bnU.StartsWith("NTT_ELBOW45_") ||
                bnU.StartsWith("NTT_ELBOW_UP_") || bnU.StartsWith("NTT_ELBOW_DOWN_") ||
                bnU.StartsWith("NTT_VTEE_") || bnU.StartsWith("NTT_WALLTEE_") || bnU.StartsWith("NTT_WALLELBOW") ||
                bnU.StartsWith("NTT_RISERHORIZTEE") || bnU.StartsWith("NTT_VERTICALCROSS") ||
                bnU.Contains("CABLE TRAY") || bnU.Contains("LADDER") || bnU.Contains("TRUNKING"));

            if (hasTmcXd || isTmcFitBlock)
            {
                disc = SmartTagDiscipline.Tmc;
                CableTrayType sysType = hasTmcXd ? tmcP.Type
                    : (bnU.Contains("LADDER") ? CableTrayType.Ladder : (bnU.Contains("TRUNKING") ? CableTrayType.Trunking : CableTrayType.Tray));
                string typeVn = (sysType == CableTrayType.Ladder) ? "Thang cáp"
                    : (sysType == CableTrayType.Trunking ? "Máng cáp" : "Khay cáp");
                string typeLower = typeVn.ToLowerInvariant();
                string matShort = hasTmcXd
                    ? ((tmcP.Material == CableTrayMaterial.HotDipGalvanized) ? "MKN"
                        : (tmcP.Material == CableTrayMaterial.GalvanizedZinc ? "TK" : "STĐ"))
                    : "STĐ";
                double thick = (hasTmcXd && tmcP.ThicknessMm > 0.2) ? tmcP.ThicknessMm : 1.5;
                double wBase = (hasTmcXd && tmcP.WidthMm > 10.0) ? tmcP.WidthMm : 300.0;
                double hBase = (hasTmcXd && tmcP.HeightMm > 10.0) ? tmcP.HeightMm : 100.0;
                double bopMm = hasTmcXd ? ParseElevMmSafe(tmcP.ElevationText, 3200.0) : 3200.0;
                double parsedEl;
                if (!hasTmcXd && TryReadAnyElevationXData(ent, out parsedEl)) bopMm = parsedEl;

                string wDisplay = Math.Round(wBase).ToString("0", CultureInfo.InvariantCulture);
                string hDisplay = Math.Round(hBase).ToString("0", CultureInfo.InvariantCulture);
                string finalType = typeVn;

                // Phân tích tên phụ kiện & kích thước từng miệng theo chiều kim đồng hồ từ TRÁI qua PHẢI (9h -> 12h -> 3h -> 6h)
                if (bnU.StartsWith("NTT_CROSS_") || bnU.Contains("CROSS"))
                {
                    finalType = "Chữ thập " + typeLower;
                    Match mc4 = Regex.Match(bnU, @"(\d+)X(\d+)X(\d+)X(\d+)");
                    if (mc4.Success)
                    {
                        // Block NTT_Cross_{Type}_{wL}x{wR}x{wT}x{wB}: (-X)=wL, (+X)=wR, (+Y)=wT, (-Y)=wB
                        List<KeyValuePair<Vector3d, string>> ports = new List<KeyValuePair<Vector3d, string>>
                        {
                            new KeyValuePair<Vector3d, string>(new Vector3d(-1, 0, 0), mc4.Groups[1].Value),
                            new KeyValuePair<Vector3d, string>(new Vector3d(1, 0, 0), mc4.Groups[2].Value),
                            new KeyValuePair<Vector3d, string>(new Vector3d(0, 1, 0), mc4.Groups[3].Value),
                            new KeyValuePair<Vector3d, string>(new Vector3d(0, -1, 0), mc4.Groups[4].Value)
                        };
                        string dummyH;
                        FormatPortsClockwiseFromMain(br, ports, null, out wDisplay, out dummyH);
                    }
                    else
                        wDisplay = string.Format("{0}/{0}/{0}/{0}", wDisplay);
                }
                else if (bnU.StartsWith("NTT_WALLTEE") || bnU.Contains("WALLTEE"))
                {
                    finalType = "Tê áp tường " + typeLower;
                    Match mt2 = Regex.Match(bnU, @"(\d+)X(\d+)");
                    if (mt2.Success)
                        wDisplay = string.Format("{0}/{0}/{1}", mt2.Groups[1].Value, mt2.Groups[2].Value);
                    else
                        wDisplay = string.Format("{0}/{0}/{0}", wDisplay);
                }
                else if (bnU.StartsWith("NTT_VTEE") || bnU.Contains("VTEE"))
                {
                    finalType = "Tê mổ đáy " + typeLower;
                    wDisplay = string.Format("{0}/{0}/{0}", wDisplay);
                }
                else if (bnU.StartsWith("NTT_RISERHORIZTEE"))
                {
                    finalType = "Tê đứng mổ ngang " + typeLower;
                    wDisplay = string.Format("{0}/{0}/{0}", wDisplay);
                }
                else if (bnU.StartsWith("NTT_VERTICALCROSS"))
                {
                    finalType = "Thập đứng " + typeLower;
                    wDisplay = string.Format("{0}/{0}/{0}/{0}", wDisplay);
                }
                else if (bnU.StartsWith("NTT_TEE_") || bnU.Contains("TEE"))
                {
                    finalType = "Tê " + typeLower;
                    Match mt2 = Regex.Match(bnU, @"(\d+)X(\d+)");
                    if (mt2.Success)
                    {
                        // Block NTT_Tee_{Type}_{wMain}x{wBranch}: (+X)=wBranch, (+Y)=wMain, (-Y)=wMain
                        List<KeyValuePair<Vector3d, string>> ports = new List<KeyValuePair<Vector3d, string>>
                        {
                            new KeyValuePair<Vector3d, string>(new Vector3d(1, 0, 0), mt2.Groups[2].Value),
                            new KeyValuePair<Vector3d, string>(new Vector3d(0, 1, 0), mt2.Groups[1].Value),
                            new KeyValuePair<Vector3d, string>(new Vector3d(0, -1, 0), mt2.Groups[1].Value)
                        };
                        string dummyH;
                        FormatPortsClockwiseFromMain(br, ports, null, out wDisplay, out dummyH);
                    }
                    else
                        wDisplay = string.Format("{0}/{0}/{0}", wDisplay);
                }
                else if (bnU.StartsWith("NTT_REDUCERH_"))
                {
                    finalType = "Côn thu " + typeLower;
                    Match mrh = Regex.Match(bnU, @"_(\d+)X(\d+)_(\d+)X(\d+)");
                    if (mrh.Success)
                    {
                        string rw1 = mrh.Groups[1].Value, rh1 = mrh.Groups[2].Value;
                        string rw2 = mrh.Groups[3].Value, rh2 = mrh.Groups[4].Value;
                        List<KeyValuePair<Vector3d, string>> wPorts = new List<KeyValuePair<Vector3d, string>>
                        {
                            new KeyValuePair<Vector3d, string>(new Vector3d(-1, 0, 0), rw1),
                            new KeyValuePair<Vector3d, string>(new Vector3d(1, 0, 0), rw2)
                        };
                        List<string> hVals = new List<string> { rh1, rh2 };
                        string wSorted, hSorted;
                        FormatPortsClockwiseFromMain(br, wPorts, hVals, out wSorted, out hSorted);
                        wDisplay = (rw1 != rw2) ? wSorted : rw1;
                        hDisplay = (rh1 != rh2) ? hSorted : rh1;
                    }
                }
                else if (bnU.StartsWith("NTT_REDUCERL_") || bnU.StartsWith("NTT_REDUCERR_") || bnU.StartsWith("NTT_REDUCER_") || bnU.Contains("REDUCER"))
                {
                    if (bnU.StartsWith("NTT_REDUCERL_") || bnU.Contains("REDUCERL_"))
                        finalType = "Côn thu lệch trái " + typeLower;
                    else if (bnU.StartsWith("NTT_REDUCERR_") || bnU.Contains("REDUCERR_"))
                        finalType = "Côn thu lệch phải " + typeLower;
                    else
                        finalType = "Côn thu " + typeLower;
                    Match mr2 = Regex.Match(bnU, @"_(\d+)X(\d+)");
                    Match mrh = Regex.Match(bnU, @"_H(\d+)X(\d+)");
                    if (mr2.Success)
                    {
                        List<KeyValuePair<Vector3d, string>> wPorts = new List<KeyValuePair<Vector3d, string>>
                        {
                            new KeyValuePair<Vector3d, string>(new Vector3d(-1, 0, 0), mr2.Groups[1].Value),
                            new KeyValuePair<Vector3d, string>(new Vector3d(1, 0, 0), mr2.Groups[2].Value)
                        };
                        List<string> hVals = (mrh.Success && mrh.Groups[1].Value != mrh.Groups[2].Value)
                            ? new List<string> { mrh.Groups[1].Value, mrh.Groups[2].Value }
                            : null;
                        string wSorted, hSorted;
                        FormatPortsClockwiseFromMain(br, wPorts, hVals, out wSorted, out hSorted);
                        wDisplay = wSorted;
                        if (hVals != null) hDisplay = hSorted;
                    }
                }
                else if (bnU.StartsWith("NTT_WALLELBOW") || bnU.Contains("WALLELBOW"))
                {
                    finalType = "Co vuông áp tường " + typeLower;
                }
                else if (bnU.StartsWith("NTT_ELBOW_UP_") || bnU.Contains("ELBOW UP") || bnU.Contains("COLEN"))
                {
                    finalType = "Co lên " + typeLower;
                }
                else if (bnU.StartsWith("NTT_ELBOW_DOWN_") || bnU.Contains("ELBOW DOWN") || bnU.Contains("COXUONG"))
                {
                    finalType = "Co xuống " + typeLower;
                }
                else if (bnU.StartsWith("NTT_ELBOW45_") || bnU.Contains("ELBOW 45") || bnU.Contains("ELBOW45"))
                {
                    finalType = "Co 45° " + typeLower;
                }
                else if (bnU.StartsWith("NTT_ELBOW90_") || bnU.Contains("ELBOW"))
                {
                    finalType = "Co 90° " + typeLower;
                }

                tk["Type"] = finalType;
                tk["W"] = wDisplay;
                tk["H"] = hDisplay;
                tk["T"] = thick.ToString("0.#", CultureInfo.InvariantCulture);
                tk["Mat"] = matShort;
                tk["Sys"] = "TMC";
                tk["BOP"] = Math.Round(bopMm).ToString("0", CultureInfo.InvariantCulture);
                tk["EL"] = tk["BOP"];
            }
            // 2. NHẬN DIỆN ỐNG ĐIỆN (CONDUIT)
            else if (bnU.StartsWith("NTT_ONGCUNG") || bnU.StartsWith("NTT_RUOTGA") || bnU.StartsWith("NTT_THEP_") || bnU.StartsWith("NTT_FMC_") ||
                     layerU.Contains("CONDUIT") || layerU.Contains("ONG_DIEN") || layerU.Contains("ONGDIEN"))
            {
                disc = SmartTagDiscipline.Conduit;
                bool isFlex = bnU.Contains("RUOTGA") || bnU.Contains("FMC");
                bool isSteel = bnU.Contains("THEP") || bnU.Contains("EMT") || bnU.Contains("IMC") || bnU.Contains("FMC");
                int diam = 20;
                Match md = Regex.Match(bnU, @"D(\d+)");
                if (md.Success) int.TryParse(md.Groups[1].Value, out diam);

                double elMm = 3200.0;
                ResultBuffer rb = ent.GetXDataForApplication("NTT_CONDUIT_DATA");
                if (rb != null)
                {
                    foreach (TypedValue tv in rb)
                    {
                        string s = tv.Value as string;
                        if (string.IsNullOrEmpty(s)) continue;
                        string[] parts = s.Split('|');
                        if (parts.Length >= 4)
                        {
                            int xd;
                            if (int.TryParse(parts[1], out xd) && xd >= 12) diam = xd;
                            elMm = ParseElevMmSafe(parts[2], elMm);
                        }
                    }
                }

                tk["Type"] = isFlex ? "Ruột gà" : "Ống cứng";
                tk["Mat"] = isSteel ? (isFlex ? "FMC" : "EMT") : (isFlex ? "Ruột gà PVC" : "PVC");
                tk["D"] = diam.ToString(CultureInfo.InvariantCulture);
                tk["Sys"] = "ĐIỆN";
                tk["BOP"] = Math.Round(elMm).ToString("0", CultureInfo.InvariantCulture);
                tk["EL"] = tk["BOP"];
            }
            // 3. NHẬN DIỆN ỐNG GIÓ SMACNA (DUCT)
            else if (layerU.Contains("DUCT") || layerU.Contains("ONGGIO") || layerU.Contains("HVAC") ||
                     bnU.Contains("DUCT") || bnU.StartsWith("NTT-3D-RECT") || bnU.StartsWith("NTT-3D-ROUND"))
            {
                disc = SmartTagDiscipline.Duct;
                string sysCode = "SAD";
                if (layerU.Contains("RAD") || bnU.Contains("RAD")) sysCode = "RAD";
                else if (layerU.Contains("EAD") || bnU.Contains("EAD")) sysCode = "EAD";
                else if (layerU.Contains("FAD") || bnU.Contains("FAD")) sysCode = "FAD";
                else if (layerU.Contains("SEAD") || bnU.Contains("SEAD")) sysCode = "SEAD";

                double w = 400.0, h = 250.0, d = 0.0, bopMm = 3100.0;
                Match mwh = Regex.Match(bnU, @"(\d{3,4})X(\d{3,4})");
                if (mwh.Success)
                {
                    double.TryParse(mwh.Groups[1].Value, out w);
                    double.TryParse(mwh.Groups[2].Value, out h);
                }
                Match mrd = Regex.Match(bnU, @"D(\d{2,4})");
                if (!mwh.Success && mrd.Success) double.TryParse(mrd.Groups[1].Value, out d);

                // Thử đọc XData cao độ 3D / SMACNA
                double parsedEl;
                if (TryReadAnyElevationXData(ent, out parsedEl)) bopMm = parsedEl;

                tk["Type"] = (d > 10.0) ? "Ống gió tròn" : "Ống gió";
                tk["Sys"] = sysCode;
                tk["W"] = Math.Round(w).ToString("0", CultureInfo.InvariantCulture);
                tk["H"] = Math.Round(h).ToString("0", CultureInfo.InvariantCulture);
                tk["D"] = Math.Round(d > 10.0 ? d : w).ToString("0", CultureInfo.InvariantCulture);
                tk["Mat"] = "Tole";
                tk["BOP"] = Math.Round(bopMm).ToString("0", CultureInfo.InvariantCulture);
                tk["EL"] = tk["BOP"];
            }
            // 4. NHẬN DIỆN CẤP THOÁT NƯỚC (PLUMBING / CTN)
            else if (layerU.Contains("CTN") || layerU.Contains("PLUMB") || bnU.Contains("UPVC") || bnU.Contains("PPR") ||
                     bnU.Contains("HDPE") || bnU.Contains("INOX") || bnU.Contains("THEPMAKEM"))
            {
                disc = SmartTagDiscipline.Plumbing;
                string sys = "WP";
                if (layerU.Contains("CW") || bnU.Contains("PPR")) sys = "CW";
                else if (layerU.Contains("HW")) sys = "HW";
                else if (layerU.Contains("SP")) sys = "SP";
                else if (layerU.Contains("RW")) sys = "RW";
                else if (layerU.Contains("VP")) sys = "VP";

                string mat = "uPVC";
                if (bnU.Contains("PPR")) mat = "PPR";
                else if (bnU.Contains("HDPE")) mat = "HDPE";
                else if (bnU.Contains("INOX")) mat = "Inox304";
                else if (bnU.Contains("GI") || bnU.Contains("THEPMAKEM")) mat = "GI";

                int diam = 110;
                Match md = Regex.Match(bnU, @"(?:D|DN)(\d{2,3})");
                if (md.Success) int.TryParse(md.Groups[1].Value, out diam);
                double bopMm = 2850.0;
                double parsedEl;
                if (TryReadAnyElevationXData(ent, out parsedEl)) bopMm = parsedEl;

                tk["Type"] = "Ống CTN";
                tk["Sys"] = sys;
                tk["Mat"] = mat;
                tk["D"] = diam.ToString(CultureInfo.InvariantCulture);
                tk["Slope"] = (sys == "WP" || sys == "SP") ? "2" : ((sys == "RW") ? "1" : "");
                tk["BOP"] = Math.Round(bopMm).ToString("0", CultureInfo.InvariantCulture);
                tk["EL"] = tk["BOP"];
            }
            // 5. THIẾT BỊ & TỦ ĐIỆN (BLOCK REFERENCE)
            else if (br != null)
            {
                disc = SmartTagDiscipline.Equipment;
                DisciplineTagRule eqRule = cfg.GetRule(SmartTagDiscipline.Equipment);
                string cleanType = Regex.Replace(bn, @"^(NTT_|HTS_|NTT-3D-)", "", RegexOptions.IgnoreCase).Replace("_", " ").Trim();
                double elMm = 2800.0;
                double parsedEl;
                if (TryReadAnyElevationXData(ent, out parsedEl)) elMm = parsedEl;

                tk["Type"] = string.IsNullOrEmpty(cleanType) ? "TB" : cleanType;
                tk["Prefix"] = string.IsNullOrEmpty(eqRule.Prefix) ? "TB-" : eqRule.Prefix;
                tk["Num"] = seqNum.ToString("D2", CultureInfo.InvariantCulture);
                tk["EL"] = Math.Round(elMm).ToString("0", CultureInfo.InvariantCulture);
                tk["BOP"] = tk["EL"];
            }
            else
            {
                return false;
            }

            DisciplineTagRule rule = cfg.GetRule(disc);
            if (string.IsNullOrEmpty(tk["Prefix"])) tk["Prefix"] = rule.Prefix ?? "";
            line1 = FormatTemplate(rule.Line1Template, tk);
            line2 = FormatTemplate(rule.Line2Template, tk);
            if (string.IsNullOrWhiteSpace(line1) && string.IsNullOrWhiteSpace(line2)) return false;
            return true;
        }

        private static bool TryReadAnyElevationXData(Entity ent, out double elMm)
        {
            elMm = 0.0;
            if (ent == null) return false;
            string[] apps = new string[] { "NTT_MEP3D_EL", "NTT_DUCT_DATA", "NTT_CTN_DATA", "NTT_TMC_DATA" };
            for (int i = 0; i < apps.Length; i++)
            {
                try
                {
                    ResultBuffer rb = ent.GetXDataForApplication(apps[i]);
                    if (rb == null) continue;
                    foreach (TypedValue tv in rb)
                    {
                        string s = tv.Value as string;
                        if (string.IsNullOrEmpty(s)) continue;
                        Match m = Regex.Match(s, @"(?:EL|BOP)[:=]?\s*([+-]?\d+(?:\.\d+)?)\s*(mm|m)?", RegexOptions.IgnoreCase);
                        if (m.Success)
                        {
                            double val;
                            if (double.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out val))
                            {
                                string unit = m.Groups[2].Value.ToLowerInvariant();
                                elMm = (unit == "m" || (string.IsNullOrEmpty(unit) && Math.Abs(val) < 50.0)) ? (val * 1000.0) : val;
                                return true;
                            }
                        }
                    }
                }
                catch { }
            }
            return false;
        }

        private static ObjectId EnsureUnicodeTagTextStyle(Database db, Transaction tr)
        {
            const string styleName = "NTT_TAG_ARIAL";
            TextStyleTable tst = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
            if (tst.Has(styleName))
            {
                ObjectId exId = tst[styleName];
                if (exId.IsValid && !exId.IsErased) return exId;
            }
            tst.UpgradeOpen();
            TextStyleTableRecord tstr = new TextStyleTableRecord();
            tstr.Name = styleName;
            tstr.Font = new Autodesk.AutoCAD.GraphicsInterface.FontDescriptor("Arial", false, false, 0, 0);
            tstr.TextSize = 0.0;
            tstr.XScale = 0.85;
            ObjectId newId = tst.Add(tstr);
            tr.AddNewlyCreatedDBObject(tstr, true);
            return newId;
        }

        private static void EnsureTagLayer(Database db, Transaction tr, string layerName, int colorIndex)
        {
            if (string.IsNullOrWhiteSpace(layerName)) layerName = "MEP_TAG";
            if (colorIndex <= 0 || colorIndex > 255) colorIndex = 4;
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (!lt.Has(layerName))
            {
                lt.UpgradeOpen();
                LayerTableRecord ltr = new LayerTableRecord();
                ltr.Name = layerName;
                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, (short)colorIndex);
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
        }

        private static ObjectId EnsureArrowBlockId(Database db, Transaction tr, SmartTagArrowStyle arrowStyle)
        {
            if (arrowStyle == SmartTagArrowStyle.Arrow) return ObjectId.Null; // Default closed filled arrow
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            string dotName = "_Dot";
            if (bt.Has(dotName)) return bt[dotName];
            string customDot = "NTT_TAG_DOT";
            if (bt.Has(customDot)) return bt[customDot];

            bt.UpgradeOpen();
            BlockTableRecord btr = new BlockTableRecord();
            btr.Name = customDot;
            btr.Origin = Point3d.Origin;
            ObjectId id = bt.Add(btr);
            tr.AddNewlyCreatedDBObject(btr, true);

            Circle c = new Circle(Point3d.Origin, Vector3d.ZAxis, 0.5);
            btr.AppendEntity(c);
            tr.AddNewlyCreatedDBObject(c, true);

            Hatch h = new Hatch();
            h.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
            btr.AppendEntity(h);
            tr.AddNewlyCreatedDBObject(h, true);
            ObjectIdCollection loop = new ObjectIdCollection();
            loop.Add(c.ObjectId);
            h.AppendLoop(HatchLoopTypes.Outermost, loop);
            h.EvaluateHatch(true);

            return id;
        }

        private static void StampSmartTagXData(Database db, Transaction tr, Entity tagEnt, string sourceHandleHex, SmartTagDiscipline disc, int seqNum)
        {
            if (tagEnt == null) return;
            RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!rat.Has(RegAppSmartTag))
            {
                rat.UpgradeOpen();
                RegAppTableRecord ratr = new RegAppTableRecord();
                ratr.Name = RegAppSmartTag;
                rat.Add(ratr);
                tr.AddNewlyCreatedDBObject(ratr, true);
            }
            string payload = string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}", sourceHandleHex ?? "", (int)disc, seqNum);
            tagEnt.XData = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppSmartTag),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload));
        }

        private static void ApplyTagLayerAndColor(Entity ent, Database db, Transaction tr, DisciplineTagRule rule, ref bool changed)
        {
            if (ent == null || rule == null) return;
            string targetLayer = string.IsNullOrWhiteSpace(rule.LayerName) ? "MEP_TAG" : rule.LayerName;
            int targetAci = (rule.ColorIndex > 0 && rule.ColorIndex <= 255) ? rule.ColorIndex : 4;
            EnsureTagLayer(db, tr, targetLayer, targetAci);

            if (!string.Equals(ent.Layer, targetLayer, StringComparison.OrdinalIgnoreCase))
            {
                ent.Layer = targetLayer;
                changed = true;
            }

            short layerAci = (short)targetAci;
            try
            {
                LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                if (lt.Has(targetLayer))
                {
                    LayerTableRecord ltr = tr.GetObject(lt[targetLayer], OpenMode.ForRead) as LayerTableRecord;
                    if (ltr != null) layerAci = ltr.Color.ColorIndex;
                }
            }
            catch { }

            Color desiredColor = (layerAci == (short)targetAci)
                ? Color.FromColorIndex(ColorMethod.ByAci, 256)
                : Color.FromColorIndex(ColorMethod.ByAci, (short)targetAci);

            if (ent.Color == null || ent.Color.ColorIndex != desiredColor.ColorIndex || ent.Color.ColorMethod != desiredColor.ColorMethod)
            {
                ent.Color = desiredColor;
                changed = true;
            }
        }

        private static Entity CreateTagEntityInTransaction(
            Database db,
            Transaction tr,
            BlockTableRecord ms,
            SmartTagConfig cfg,
            SmartTagDiscipline disc,
            string line1,
            string line2,
            Point3d anchorPt,
            Point3d textPt,
            Vector3d runDir,
            string sourceHandleHex,
            int seqNum,
            Point3d? midElbowPt = null)
        {
            DisciplineTagRule rule = cfg.GetRule(disc);
            EnsureTagLayer(db, tr, rule.LayerName, rule.ColorIndex);

            double textH = 2.5 * (cfg.ScaleRatio > 0 ? cfg.ScaleRatio : 100);
            string fullText = string.IsNullOrWhiteSpace(line2) ? line1 : (line1 + "\\P" + line2);
            ObjectId tagStyleId = EnsureUnicodeTagTextStyle(db, tr);

            if (cfg.Style == SmartTagStyle.MText)
            {
                MText mt = new MText();
                mt.SetDatabaseDefaults(db);
                mt.TextStyleId = tagStyleId;
                bool dummyChanged = false;
                ApplyTagLayerAndColor(mt, db, tr, rule, ref dummyChanged);
                mt.TextHeight = textH;
                mt.Attachment = AttachmentPoint.BottomCenter;
                mt.Location = textPt;
                // Góc chữ đọc xuôi chuẩn TCVN 7284 (-90° < rot <= +90°)
                double rot = Math.Atan2(runDir.Y, runDir.X);
                if (rot > Math.PI * 0.5 + 1e-4) rot -= Math.PI;
                else if (rot <= -Math.PI * 0.5 + 1e-4) rot += Math.PI;
                mt.Rotation = rot;
                mt.Contents = fullText;

                ms.AppendEntity(mt);
                tr.AddNewlyCreatedDBObject(mt, true);
                StampSmartTagXData(db, tr, mt, sourceHandleHex, disc, seqNum);
                return mt;
            }
            else
            {
                MLeader ml = new MLeader();
                ml.SetDatabaseDefaults(db);
                ml.TextStyleId = tagStyleId;
                bool dummyChanged = false;
                ApplyTagLayerAndColor(ml, db, tr, rule, ref dummyChanged);
                ml.ContentType = ContentType.MTextContent;
                ml.Scale = 1.0;
                ml.EnableLanding = true;
                ml.EnableDogleg = true;
                ml.DoglegLength = 1.0; // Cổ ngang siêu nhỏ để chữ bắt đầu ngay tại Điểm 2 mà vẫn giữ hướng SetDogleg Trái/Phải chuẩn CAD!
                ml.LandingGap = textH * 0.2;
                ml.TextHeight = textH;
                Point3d refFromPt = midElbowPt.HasValue ? midElbowPt.Value : anchorPt;
                bool isRight = (textPt.X >= refFromPt.X);
                ml.TextAlignmentType = isRight ? TextAlignmentType.LeftAlignment : TextAlignmentType.RightAlignment;
                try
                {
                    ml.SetTextAttachmentType(TextAttachmentType.AttachmentBottomOfTopLine, LeaderDirectionType.LeftLeader);
                    ml.SetTextAttachmentType(TextAttachmentType.AttachmentBottomOfTopLine, LeaderDirectionType.RightLeader);
                }
                catch
                {
                    ml.TextAttachmentType = TextAttachmentType.AttachmentBottomOfTopLine;
                }

                // TCVN 8-22:2002: Chấm tròn đậm (_DOT) khi kết thúc trong thân vật thể (TMC/Ống gió/TB); Mũi tên khi chỉ vào biên/ống nhỏ
                SmartTagArrowStyle effArrow = cfg.ArrowStyle;
                if (cfg.TcvnStandard && cfg.ArrowStyle == SmartTagArrowStyle.Dot &&
                    (disc == SmartTagDiscipline.Conduit || disc == SmartTagDiscipline.Plumbing))
                {
                    effArrow = SmartTagArrowStyle.Arrow;
                }
                ml.ArrowSize = (effArrow == SmartTagArrowStyle.Dot) ? (textH * 0.55) : (textH * 0.9);
                ObjectId arrowId = EnsureArrowBlockId(db, tr, effArrow);
                if (!arrowId.IsNull) ml.ArrowSymbolId = arrowId;

                // Đảm bảo đoạn Leader đầu tiên luôn >= 2.5 * ArrowSize để AutoCAD KHÔNG BAO GIỜ tự ẩn mất đầu mũi tên (kể cả khi đặt Vào mép)!
                double minFirstSeg = ml.ArrowSize * 2.5;
                bool useMid = (midElbowPt.HasValue && midElbowPt.Value.DistanceTo(anchorPt) > 10.0 && midElbowPt.Value.DistanceTo(textPt) > 10.0);
                Point3d firstNext = useMid ? midElbowPt.Value : textPt;
                double firstLen = anchorPt.DistanceTo(firstNext);
                if (firstLen < minFirstSeg)
                {
                    Vector3d pushDir = (firstLen > 1e-3) ? (firstNext - anchorPt).GetNormal() : (isRight ? Vector3d.XAxis : -Vector3d.XAxis);
                    Vector3d pushVec = pushDir * (minFirstSeg - firstLen);
                    if (useMid) midElbowPt = midElbowPt.Value + pushVec;
                    textPt = textPt + pushVec;
                }

                // BẮT BUỘC tạo LeaderLine TRƯỚC rồi mới gán MText + Location (tránh bẫy AutoCAD đẩy chữ về gốc 0,0 hoặc thu nhỏ 0.18!)
                int ldIdx = ml.AddLeader();
                int lineIdx = ml.AddLeaderLine(ldIdx);
                ml.AddFirstVertex(lineIdx, anchorPt);
                if (useMid)
                    ml.AddLastVertex(lineIdx, midElbowPt.Value);
                ml.AddLastVertex(lineIdx, textPt);

                double dogLen = ml.DoglegLength;
                double gapLen = ml.LandingGap;

                MText mt = new MText();
                mt.SetDatabaseDefaults(db);
                mt.TextStyleId = tagStyleId;
                mt.TextHeight = textH;
                mt.Contents = fullText;
                double actualTextW = (mt.ActualWidth > 10.0)
                    ? mt.ActualWidth
                    : (Math.Max(line1.Length, line2.Length) * textH * 0.72);

                // Khi EnableDogleg=true & SetDogleg(-X), AutoCAD đã tự neo cạnh PHẢI của chữ tại TextLocation!
                // Do đó KHÔNG trừ thêm actualTextW -> chữ bên Trái kết thúc sát đúng điểm click cuối (textPt.X) đối xứng 100% với bên Phải!
                Point3d mtextPos = isRight
                    ? new Point3d(textPt.X + dogLen + gapLen, textPt.Y, 0.0)
                    : new Point3d(textPt.X - dogLen - gapLen, textPt.Y, 0.0);

                mt.Location = mtextPos;
                mt.Attachment = isRight ? AttachmentPoint.MiddleLeft : AttachmentPoint.MiddleRight;
                ml.MText = mt;
                ml.TextHeight = textH;
                try
                {
                    ml.SetDogleg(ldIdx, isRight ? Vector3d.XAxis : -Vector3d.XAxis);
                    ml.TextLocation = mtextPos;
                }
                catch { }

                ms.AppendEntity(ml);
                tr.AddNewlyCreatedDBObject(ml, true);

                // Hậu kiểm: chỉ cân phẳng trục Y (0.00°) để đoạn ngang tuyệt đối không bị đá góc!
                try
                {
                    Point3d lastV = ml.GetLastVertex(lineIdx);
                    double dyFix = textPt.Y - lastV.Y;
                    if (Math.Abs(dyFix) > 0.5)
                    {
                        ml.TextLocation = new Point3d(ml.TextLocation.X, ml.TextLocation.Y + dyFix, 0.0);
                    }
                }
                catch { }

                StampSmartTagXData(db, tr, ml, sourceHandleHex, disc, seqNum);
                return ml;
            }
        }

        // =========================================================================
        // 1. ATAG — CLICK TỪNG ĐỐI TƯỢNG ĐẶT TAG THÔNG MINH
        // =========================================================================
        public static void RunSingleSmartTag(Document doc)
        {
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            SmartTagConfig cfg = GetConfig();
            int eqCounter = cfg.GetRule(SmartTagDiscipline.Equipment).StartNumber;

            while (true)
            {
                PromptEntityOptions peo = new PromptEntityOptions(
                    "\n[ATAG — ĐÁNH TAG THÔNG MINH] Chọn đối tượng MEP / Thiết bị (ESC thoát) [CaiDat]: ");
                peo.Keywords.Add("CaiDat");
                peo.AllowNone = true;
                PromptEntityResult per = ed.GetEntity(peo);

                if (per.Status == PromptStatus.Keyword && per.StringResult == "CaiDat")
                {
                    ShowSmartTagDialog(doc);
                    cfg = GetConfig();
                    continue;
                }
                if (per.Status != PromptStatus.OK) break;

                SmartTagDiscipline disc;
                string l1, l2;
                Point3d anchorPt;
                Vector3d runDir;
                string srcHandle = "";
                bool ok;

                Extents3d entBoxSingle = new Extents3d();
                bool hasBoxSingle = false;
                bool isFitSingle = false;

                using (DocumentLock dl = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    Entity ent = tr.GetObject(per.ObjectId, OpenMode.ForRead, false) as Entity;
                    srcHandle = (ent != null) ? ent.Handle.ToString() : "";
                    ok = TryExtractTagInfo(ent, tr, cfg, eqCounter, out disc, out l1, out l2, out anchorPt, out runDir);
                    if (ok && ent != null)
                    {
                        try { entBoxSingle = ent.GeometricExtents; hasBoxSingle = true; } catch { }
                        isFitSingle = (l1 != null) && (l1.StartsWith("Tê ") || l1.StartsWith("Chữ thập ") ||
                            l1.StartsWith("Co ") || l1.StartsWith("Côn thu ") || l1.StartsWith("Thập "));
                    }
                    tr.Commit();
                }

                if (!ok)
                {
                    ed.WriteMessage("\n[ATAG] Không trích xuất được thông tin Tag từ đối tượng vừa chọn!\n");
                    continue;
                }

                // Dùng đúng điểm click làm điểm chấm mũi tên
                Point3d pickWcs = per.PickedPoint.TransformBy(ed.CurrentUserCoordinateSystem);
                Point3d dotPt = new Point3d(pickWcs.X, pickWcs.Y, 0.0);

                PromptPointOptions ppo1 = new PromptPointOptions(string.Format(
                    "\n[ATAG: {0} | {1}] Điểm 1 (kéo định hướng lên/xuống/ngang): ", l1, l2));
                ppo1.UseBasePoint = true;
                ppo1.BasePoint = per.PickedPoint;
                PromptPointResult ppr1 = ed.GetPoint(ppo1);
                if (ppr1.Status != PromptStatus.OK) break;

                Point3d p1Wcs = ppr1.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                // Khóa góc chuẩn TCVN bội số 45° (0° / 45° / 90° / 135° / 180°) cho đoạn 1 (dotPt -> pt1) để đường dẫn thẳng & nghiêng 45° cực gọn!
                double dx1 = p1Wcs.X - dotPt.X;
                double dy1 = p1Wcs.Y - dotPt.Y;
                double len1 = Math.Sqrt(dx1 * dx1 + dy1 * dy1);
                Point3d pt1;
                if (cfg.Style == SmartTagStyle.MLeader && len1 > 1.0)
                {
                    double snappedAng = Math.Round(Math.Atan2(dy1, dx1) / (Math.PI / 4.0)) * (Math.PI / 4.0);
                    pt1 = new Point3d(dotPt.X + Math.Cos(snappedAng) * len1, dotPt.Y + Math.Sin(snappedAng) * len1, 0.0);
                }
                else
                {
                    pt1 = new Point3d(p1Wcs.X, p1Wcs.Y, 0.0);
                }

                // Điểm 2 (tùy chọn): kéo ngang Trái/Phải để tạo đường dẫn gãy góc vuông chữ L đẹp, hoặc bấm Enter để chốt ngay ở Điểm 1!
                PromptPointOptions ppo2 = new PromptPointOptions(
                    "\n[ATAG] Điểm 2 định hướng chữ Trái/Phải (hoặc Enter chốt ngay tại Điểm 1): ");
                ppo2.UseBasePoint = true;
                ppo2.BasePoint = ppr1.Value;
                ppo2.AllowNone = true;
                PromptPointResult ppr2 = ed.GetPoint(ppo2);
                if (ppr2.Status == PromptStatus.Cancel) break;

                Point3d? midPt = null;
                Point3d finalTextPt = pt1;
                Vector3d effectiveRunDir = runDir;
                if (ppr2.Status == PromptStatus.OK)
                {
                    Point3d p2Wcs = ppr2.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                    Point3d pt2 = new Point3d(p2Wcs.X, p2Wcs.Y, 0.0);
                    if (pt2.DistanceTo(pt1) > 15.0)
                    {
                        if (cfg.Style == SmartTagStyle.MText)
                        {
                            // Chế độ MText: 2 điểm xác định trực tiếp góc xoay của chữ (ngang 0°, đứng 90° hoặc góc nghiêng tự do)
                            effectiveRunDir = (pt2 - pt1).GetNormal();
                            finalTextPt = pt1;
                        }
                        else
                        {
                            // Chế độ MLeader: Điểm 1 là góc bẻ chữ L, Điểm 2 khóa ngang cùng Y để chữ trải Trái/Phải siêu gọn!
                            midPt = pt1;
                            finalTextPt = new Point3d(pt2.X, pt1.Y, 0.0);
                        }
                    }
                }

                using (DocumentLock dl = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    Point3d finalDotPt = ResolveAnchorPoint(dotPt, entBoxSingle, hasBoxSingle, runDir, midPt.HasValue ? midPt.Value : finalTextPt, cfg.AnchorAtEdge, isFitSingle);
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    CreateTagEntityInTransaction(db, tr, ms, cfg, disc, l1, l2, finalDotPt, finalTextPt, effectiveRunDir, srcHandle, eqCounter, midPt);
                    tr.Commit();
                }

                if (disc == SmartTagDiscipline.Equipment) eqCounter++;
                ed.WriteMessage(string.Format("\n[ATAG] Đã gắn Tag: {0} / {1}\n", l1, l2));
            }
        }

        private static Point3d ResolveAnchorPoint(Point3d centerPt, Extents3d entBox, bool hasBox, Vector3d runDir, Point3d targetPt, bool anchorAtEdge, bool isFitting)
        {
            if (!anchorAtEdge || !hasBox) return centerPt;
            double dx = targetPt.X - centerPt.X;
            double dy = targetPt.Y - centerPt.Y;
            if (Math.Abs(dx) < 1e-3 && Math.Abs(dy) < 1e-3) return centerPt;

            if (!isFitting)
            {
                bool isHoriz = Math.Abs(runDir.X) >= Math.Abs(runDir.Y);
                if (isHoriz)
                {
                    double edgeY = (dy >= 0.0) ? entBox.MaxPoint.Y : entBox.MinPoint.Y;
                    return new Point3d(centerPt.X, edgeY, 0.0);
                }
                else
                {
                    double edgeX = (dx >= 0.0) ? entBox.MaxPoint.X : entBox.MinPoint.X;
                    return new Point3d(edgeX, centerPt.Y, 0.0);
                }
            }

            // Phụ kiện / Thiết bị: chiếu tia (centerPt -> targetPt) cắt đúng biên ngoài hộp bao đối tượng
            double bestT = double.MaxValue;
            if (Math.Abs(dx) > 1e-4)
            {
                double t1 = (entBox.MinPoint.X - centerPt.X) / dx;
                double t2 = (entBox.MaxPoint.X - centerPt.X) / dx;
                if (t1 > 0 && t1 < bestT) bestT = t1;
                if (t2 > 0 && t2 < bestT) bestT = t2;
            }
            if (Math.Abs(dy) > 1e-4)
            {
                double t3 = (entBox.MinPoint.Y - centerPt.Y) / dy;
                double t4 = (entBox.MaxPoint.Y - centerPt.Y) / dy;
                if (t3 > 0 && t3 < bestT) bestT = t3;
                if (t4 > 0 && t4 < bestT) bestT = t4;
            }
            if (bestT < double.MaxValue && bestT > 0 && bestT < 1.0)
                return new Point3d(centerPt.X + dx * bestT, centerPt.Y + dy * bestT, 0.0);
            return centerPt;
        }

        // =========================================================================
        // 2. ATAGAUTO — QUÉT HÀNG LOẠT CHUẨN THIẾT KẾ TCVN (ZERO CROSSING + ANTI-OVERLAP)
        // =========================================================================
        private class BatchTagItem
        {
            public SmartTagDiscipline Disc;
            public string Line1;
            public string Line2;
            public Point3d AnchorPt;
            public Vector3d RunDir;
            public string HandleHex;
            public int SeqNum;
            public Extents3d EntityBox;
            public bool HasBox;
        }

        public static ObjectId[] PreCapturedSelectionIds = null;

        public static void RunBatchTcvnAutoTag(Document doc)
        {
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            SmartTagConfig cfg = GetConfig();

            // Quét chọn khu vực cần đánh Tag -> Enter là tự đánh Tag ngay lập tức (KHÔNG hỏi chọn lề phụ)!
            ObjectId[] targetIds = PreCapturedSelectionIds;
            PreCapturedSelectionIds = null;
            if (targetIds == null || targetIds.Length == 0)
            {
                PromptSelectionOptions pso = new PromptSelectionOptions();
                pso.MessageForAdding = "\n[AUTO TAG] Quét chọn khu vực MEP & Thiết bị cần đánh Tag (Enter là đánh Tag ngay): ";
                PromptSelectionResult psr = ed.GetSelection(pso);
                if (psr.Status != PromptStatus.OK || psr.Value == null || psr.Value.Count == 0) return;
                targetIds = psr.Value.GetObjectIds();
            }

            List<BatchTagItem> items = new List<BatchTagItem>();
            int eqCounter = cfg.GetRule(SmartTagDiscipline.Equipment).StartNumber;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                // Bước 1: Trích xuất tất cả đối tượng hợp lệ trong khu vực vừa quét
                List<KeyValuePair<Entity, Point3d>> rawEnts = new List<KeyValuePair<Entity, Point3d>>();
                for (int i = 0; i < targetIds.Length; i++)
                {
                    Entity ent = tr.GetObject(targetIds[i], OpenMode.ForRead, false) as Entity;
                    if (ent == null || ent.IsErased) continue;
                    Point3d c = Point3d.Origin;
                    try
                    {
                        Extents3d ex = ent.GeometricExtents;
                        c = new Point3d((ex.MinPoint.X + ex.MaxPoint.X) * 0.5, (ex.MinPoint.Y + ex.MaxPoint.Y) * 0.5, 0.0);
                    }
                    catch { continue; }
                    rawEnts.Add(new KeyValuePair<Entity, Point3d>(ent, c));
                }

                // Thu thập toàn bộ hộp bao (Bounding Box) của TẤT CẢ đối tượng ModelSpace trong vùng mở rộng (±8m quanh vùng chọn)
                // để kể cả các đoạn máng kề bên chưa được quét chọn cũng KHÔNG BAO GIỜ bị chữ Tag đè lên!
                List<Extents3d> obstacleBoxes = new List<Extents3d>();
                double selMinX = double.MaxValue, selMaxX = double.MinValue;
                double selMinY = double.MaxValue, selMaxY = double.MinValue;
                for (int i = 0; i < rawEnts.Count; i++)
                {
                    try
                    {
                        Extents3d ex = rawEnts[i].Key.GeometricExtents;
                        obstacleBoxes.Add(ex);
                        if (ex.MinPoint.X < selMinX) selMinX = ex.MinPoint.X;
                        if (ex.MaxPoint.X > selMaxX) selMaxX = ex.MaxPoint.X;
                        if (ex.MinPoint.Y < selMinY) selMinY = ex.MinPoint.Y;
                        if (ex.MaxPoint.Y > selMaxY) selMaxY = ex.MaxPoint.Y;
                    }
                    catch { }
                }
                if (selMinX < selMaxX)
                {
                    Extents3d searchArea = new Extents3d(
                        new Point3d(selMinX - 8000.0, selMinY - 8000.0, 0.0),
                        new Point3d(selMaxX + 8000.0, selMaxY + 8000.0, 0.0));
                    BlockTable btObs = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord msObs = (BlockTableRecord)tr.GetObject(btObs[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    foreach (ObjectId oid in msObs)
                    {
                        if (!oid.IsValid || oid.IsErased) continue;
                        Entity eObs = tr.GetObject(oid, OpenMode.ForRead, false) as Entity;
                        if (eObs == null || eObs is MLeader || eObs is Hatch) continue;
                        try
                        {
                            Extents3d ex = eObs.GeometricExtents;
                            if (ex.MaxPoint.X >= searchArea.MinPoint.X && ex.MinPoint.X <= searchArea.MaxPoint.X &&
                                ex.MaxPoint.Y >= searchArea.MinPoint.Y && ex.MinPoint.Y <= searchArea.MaxPoint.Y)
                            {
                                double w = ex.MaxPoint.X - ex.MinPoint.X;
                                double h = ex.MaxPoint.Y - ex.MinPoint.Y;
                                if (w < 40000.0 && h < 40000.0) obstacleBoxes.Add(ex);
                            }
                        }
                        catch { }
                    }
                }

                // Chọn ưu tiên các đoạn thẳng dài nhất trước để lấy đoạn đại diện đẹp nhất cho mỗi tuyến/cỡ (chuẩn BVTC TCVN)
                rawEnts.Sort(delegate(KeyValuePair<Entity, Point3d> a, KeyValuePair<Entity, Point3d> b)
                {
                    double la = 0, lb = 0;
                    try { Extents3d ea = a.Key.GeometricExtents; la = Math.Max(ea.MaxPoint.X - ea.MinPoint.X, ea.MaxPoint.Y - ea.MinPoint.Y); } catch { }
                    try { Extents3d eb = b.Key.GeometricExtents; lb = Math.Max(eb.MaxPoint.X - eb.MinPoint.X, eb.MaxPoint.Y - eb.MinPoint.Y); } catch { }
                    return lb.CompareTo(la);
                });

                for (int i = 0; i < rawEnts.Count; i++)
                {
                    // TCVN 8-22:2002 — Lọc phụ kiện theo tùy chọn IncludeFittingsInBatch và bỏ đoạn thẳng vụn < 600mm
                    BlockReference brChk = rawEnts[i].Key as BlockReference;
                    bool isFitEnt = false;
                    if (brChk != null)
                    {
                        string bChkU = GetEffectiveBlockName(brChk, tr).ToUpperInvariant();
                        isFitEnt = bChkU.Contains("ELBOW") || bChkU.Contains("TEE") || bChkU.Contains("CROSS") ||
                                   bChkU.Contains("REDUCER") || bChkU.Contains("RISER") || bChkU.Contains("WALL");
                        if (isFitEnt && !cfg.IncludeFittingsInBatch)
                            continue;
                    }
                    try
                    {
                        Extents3d exLen = rawEnts[i].Key.GeometricExtents;
                        double spanLen = Math.Max(exLen.MaxPoint.X - exLen.MinPoint.X, exLen.MaxPoint.Y - exLen.MinPoint.Y);
                        if (!isFitEnt && brChk != null && CableTrayService.IsStraightCableTrayEntity(db, brChk.ObjectId) && spanLen < 600.0)
                            continue;
                    }
                    catch { }

                    SmartTagDiscipline disc;
                    string l1, l2;
                    Point3d anch;
                    Vector3d rDir;
                    if (!TryExtractTagInfo(rawEnts[i].Key, tr, cfg, eqCounter, out disc, out l1, out l2, out anch, out rDir))
                        continue;
                    if (!cfg.GetRule(disc).Enabled) continue;

                    // Chuẩn BVTC TCVN: Gộp chống trùng nhãn giống hệt nhau trong bán kính 4500mm (với tuyến thẳng) hoặc 1200mm (với phụ kiện)
                    bool duplicate = false;
                    double dedupRadius = (disc == SmartTagDiscipline.Equipment) ? 150.0 : (isFitEnt ? 1200.0 : 4500.0);
                    for (int j = 0; j < items.Count; j++)
                    {
                        if (items[j].Disc == disc)
                        {
                            double d = items[j].AnchorPt.DistanceTo(anch);
                            if (d < 150.0 || (disc != SmartTagDiscipline.Equipment &&
                                string.Equals(items[j].Line1, l1, StringComparison.OrdinalIgnoreCase) &&
                                string.Equals(items[j].Line2, l2, StringComparison.OrdinalIgnoreCase) &&
                                d < dedupRadius))
                            {
                                duplicate = true;
                                break;
                            }
                        }
                    }
                    if (duplicate) continue;

                    int usedSeq = eqCounter;
                    if (disc == SmartTagDiscipline.Equipment) eqCounter++;

                    Extents3d itBox = new Extents3d();
                    bool itHasBox = false;
                    try { itBox = rawEnts[i].Key.GeometricExtents; itHasBox = true; } catch { }

                    items.Add(new BatchTagItem
                    {
                        Disc = disc,
                        Line1 = l1,
                        Line2 = l2,
                        AnchorPt = anch,
                        RunDir = rDir,
                        HandleHex = rawEnts[i].Key.Handle.ToString(),
                        SeqNum = usedSeq,
                        EntityBox = itBox,
                        HasBox = itHasBox
                    });
                }

                if (items.Count == 0)
                {
                    tr.Commit();
                    ed.WriteMessage("\n[ATAGAUTO] Không tìm thấy đối tượng MEP thuộc các phân hệ đang bật!\n");
                    return;
                }

                double textH = 2.5 * (cfg.ScaleRatio > 0 ? cfg.ScaleRatio : 100);
                List<Extents3d> placedTagBoxes = new List<Extents3d>();
                List<KeyValuePair<Point3d, Point3d>> placedLeaderSegs = new List<KeyValuePair<Point3d, Point3d>>();

                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                PlaceBatchTagItems(db, tr, ms, cfg, items, obstacleBoxes, placedTagBoxes, placedLeaderSegs, selMinX, selMaxX, selMinY, selMaxY, textH);

                tr.Commit();
            }

            ed.WriteMessage(string.Format(
                "\n[ATAGAUTO — CHUẨN TCVN] Đã tự động gắn {0} Tag thẳng hàng (0 cắt chéo, chống đè chữ)!\n", items.Count));
        }

        private static bool IsFittingTagLine(string line1)
        {
            if (string.IsNullOrEmpty(line1)) return false;
            return line1.StartsWith("Tê ") || line1.StartsWith("Chữ thập ") ||
                   line1.StartsWith("Co ") || line1.StartsWith("Côn thu ") || line1.StartsWith("Thập ");
        }

        private static bool IsDuplicateTagCandidate(
            List<BatchTagItem> existingList,
            SmartTagDiscipline disc,
            string l1,
            string l2,
            Point3d anch,
            Vector3d rDir,
            bool isFitEnt)
        {
            if (existingList == null || existingList.Count == 0) return false;
            Vector3d nDir = (rDir.Length > 1e-4) ? rDir.GetNormal() : Vector3d.XAxis;

            for (int j = 0; j < existingList.Count; j++)
            {
                BatchTagItem ex = existingList[j];
                if (ex.Disc != disc) continue;
                double d = ex.AnchorPt.DistanceTo(anch);
                if (d < 150.0) return true;

                if (disc != SmartTagDiscipline.Equipment &&
                    string.Equals(ex.Line1, l1, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(ex.Line2, l2, StringComparison.OrdinalIgnoreCase))
                {
                    if (isFitEnt)
                    {
                        if (d < 1200.0) return true;
                    }
                    else
                    {
                        Vector3d exDir = (ex.RunDir.Length > 1e-4) ? ex.RunDir.GetNormal() : Vector3d.XAxis;
                        double dot = Math.Abs(nDir.X * exDir.X + nDir.Y * exDir.Y);
                        bool sameAxis = false;
                        if (dot > 0.92)
                        {
                            double vx = anch.X - ex.AnchorPt.X;
                            double vy = anch.Y - ex.AnchorPt.Y;
                            double perpDist = Math.Abs(vx * (-exDir.Y) + vy * exDir.X);
                            sameAxis = (perpDist < 300.0);
                        }
                        double dedupRadius = sameAxis ? 4500.0 : 900.0;
                        if (d < dedupRadius) return true;
                    }
                }
            }
            return false;
        }

        private static void PlaceBatchTagItems(
            Database db,
            Transaction tr,
            BlockTableRecord ms,
            SmartTagConfig cfg,
            List<BatchTagItem> items,
            List<Extents3d> obstacleBoxes,
            List<Extents3d> placedTagBoxes,
            List<KeyValuePair<Point3d, Point3d>> placedLeaderSegs,
            double selMinX,
            double selMaxX,
            double selMinY,
            double selMaxY,
            double textH)
        {
            if (items == null || items.Count == 0) return;

            double pad = textH * 0.75;

            Func<Extents3d, Extents3d, bool> boxesOverlap = delegate(Extents3d a, Extents3d b)
            {
                return !(a.MaxPoint.X < b.MinPoint.X || a.MinPoint.X > b.MaxPoint.X ||
                         a.MaxPoint.Y < b.MinPoint.Y || a.MinPoint.Y > b.MaxPoint.Y);
            };

            Func<Point3d, Extents3d, double, bool> pointInBox = delegate(Point3d p, Extents3d b, double tol)
            {
                return p.X >= b.MinPoint.X - tol && p.X <= b.MaxPoint.X + tol &&
                       p.Y >= b.MinPoint.Y - tol && p.Y <= b.MaxPoint.Y + tol;
            };

            Func<Point3d, Point3d, Point3d, Point3d, bool> segmentsIntersect = delegate(Point3d a1, Point3d a2, Point3d b1, Point3d b2)
            {
                if (a1.DistanceTo(b1) < 2.0 || a1.DistanceTo(b2) < 2.0 ||
                    a2.DistanceTo(b1) < 2.0 || a2.DistanceTo(b2) < 2.0) return false;
                double d1x = a2.X - a1.X, d1y = a2.Y - a1.Y;
                double d2x = b2.X - b1.X, d2y = b2.Y - b1.Y;
                double cross = d1x * d2y - d1y * d2x;
                if (Math.Abs(cross) < 1e-6) return false;
                double t = ((b1.X - a1.X) * d2y - (b1.Y - a1.Y) * d2x) / cross;
                double u = ((b1.X - a1.X) * d1y - (b1.Y - a1.Y) * d1x) / cross;
                return (t >= -0.01 && t <= 1.01 && u >= -0.01 && u <= 1.01);
            };

            Func<Point3d, Point3d, Extents3d, bool> segmentIntersectsBox = delegate(Point3d p1, Point3d p2, Extents3d b)
            {
                if (Math.Max(p1.X, p2.X) < b.MinPoint.X || Math.Min(p1.X, p2.X) > b.MaxPoint.X ||
                    Math.Max(p1.Y, p2.Y) < b.MinPoint.Y || Math.Min(p1.Y, p2.Y) > b.MaxPoint.Y)
                    return false;
                if (pointInBox(p1, b, 0.0) || pointInBox(p2, b, 0.0)) return true;
                Point3d bl = new Point3d(b.MinPoint.X, b.MinPoint.Y, 0.0);
                Point3d br = new Point3d(b.MaxPoint.X, b.MinPoint.Y, 0.0);
                Point3d trP = new Point3d(b.MaxPoint.X, b.MaxPoint.Y, 0.0);
                Point3d tl = new Point3d(b.MinPoint.X, b.MaxPoint.Y, 0.0);
                return segmentsIntersect(p1, p2, bl, br) || segmentsIntersect(p1, p2, br, trP) ||
                       segmentsIntersect(p1, p2, trP, tl) || segmentsIntersect(p1, p2, tl, bl);
            };

            // Sắp xếp từ Trên xuống Dưới, Trái sang Phải để đặt Tag cục bộ ngắn gọn (chữ L 90° / 45°), 0 cắt chéo leader, tự né 100% đối tượng & Tag khác!
            items.Sort(delegate(BatchTagItem a, BatchTagItem b)
            {
                if (Math.Abs(a.AnchorPt.Y - b.AnchorPt.Y) > 300.0) return b.AnchorPt.Y.CompareTo(a.AnchorPt.Y);
                return a.AnchorPt.X.CompareTo(b.AnchorPt.X);
            });

            for (int i = 0; i < items.Count; i++)
            {
                BatchTagItem it = items[i];
                int maxChars = Math.Max(it.Line1 != null ? it.Line1.Length : 0, it.Line2 != null ? it.Line2.Length : 0);
                double estW = Math.Max(textH * 11.0, maxChars * textH * 0.90);
                double estH = textH * 3.6;
                bool isHorizRun = Math.Abs(it.RunDir.X) >= Math.Abs(it.RunDir.Y);
                bool isFittingTag = IsFittingTagLine(it.Line1);
                bool isRiserFitting = (it.Line1 != null) && (
                    it.Line1.StartsWith("Co lên ") || it.Line1.StartsWith("Co xuống "));

                Point3d autoCenter = (selMinX < selMaxX)
                    ? new Point3d((selMinX + selMaxX) * 0.5, (selMinY + selMaxY) * 0.5, 0.0)
                    : it.AnchorPt;
                bool preferRight = (it.AnchorPt.X >= autoCenter.X - 100.0);
                bool preferUp = (it.AnchorPt.Y >= autoCenter.Y - 100.0);
                double sX = preferRight ? 1.0 : -1.0;
                double sY = preferUp ? 1.0 : -1.0;

                Point3d bestTextPt = new Point3d(it.AnchorPt.X + sX * textH * 4.5, it.AnchorPt.Y + sY * textH * 3.5, 0.0);
                Point3d? bestMidPt = null;
                Extents3d bestBox = new Extents3d();
                bool bestTxtRight = preferRight;
                int bestScore = int.MaxValue;

                if (cfg.AntiOverlap)
                {
                    double[] radii = new double[] { textH * 3.2, textH * 5.0, textH * 7.2, textH * 10.0, textH * 13.5, textH * 17.5 };
                    for (int ri = 0; ri < radii.Length && bestScore > 0; ri++)
                    {
                        double r = radii[ri];
                        double stub = textH * 1.6;
                        List<double[]> cands = new List<double[]>();
                        if (isRiserFitting)
                        {
                            cands.Add(new double[] { sX * r, 0, 0, sX });
                            cands.Add(new double[] { -sX * r, 0, 0, -sX });
                            cands.Add(new double[] { sX * r * 0.7, -sY * r * 0.7, sX * stub, sX });
                            cands.Add(new double[] { -sX * r * 0.7, -sY * r * 0.7, -sX * stub, -sX });
                            cands.Add(new double[] { sX * r * 0.7, sY * r * 0.7, sX * stub, sX });
                            cands.Add(new double[] { -sX * r * 0.7, sY * r * 0.7, -sX * stub, -sX });
                        }
                        else if (isFittingTag)
                        {
                            cands.Add(new double[] { sX * r * 0.7, sY * r * 0.7, sX * stub, sX });
                            cands.Add(new double[] { sX * r * 0.7, -sY * r * 0.7, sX * stub, sX });
                            cands.Add(new double[] { -sX * r * 0.7, sY * r * 0.7, -sX * stub, -sX });
                            cands.Add(new double[] { -sX * r * 0.7, -sY * r * 0.7, -sX * stub, -sX });
                            cands.Add(new double[] { 0, sY * r, sX * stub, sX });
                            cands.Add(new double[] { 0, -sY * r, sX * stub, sX });
                            cands.Add(new double[] { 0, sY * r, -sX * stub, -sX });
                            cands.Add(new double[] { 0, -sY * r, -sX * stub, -sX });
                        }
                        else if (isHorizRun)
                        {
                            cands.Add(new double[] { 0, sY * r, sX * stub, sX });
                            cands.Add(new double[] { 0, -sY * r, sX * stub, sX });
                            cands.Add(new double[] { 0, sY * r, -sX * stub, -sX });
                            cands.Add(new double[] { 0, -sY * r, -sX * stub, -sX });
                            cands.Add(new double[] { sX * r * 0.7, sY * r * 0.7, sX * stub, sX });
                            cands.Add(new double[] { sX * r * 0.7, -sY * r * 0.7, sX * stub, sX });
                            cands.Add(new double[] { -sX * r * 0.7, sY * r * 0.7, -sX * stub, -sX });
                            cands.Add(new double[] { -sX * r * 0.7, -sY * r * 0.7, -sX * stub, -sX });
                        }
                        else
                        {
                            cands.Add(new double[] { sX * r, 0, 0, sX });
                            cands.Add(new double[] { -sX * r, 0, 0, -sX });
                            cands.Add(new double[] { sX * r * 0.7, sY * r * 0.7, sX * stub, sX });
                            cands.Add(new double[] { sX * r * 0.7, -sY * r * 0.7, sX * stub, sX });
                            cands.Add(new double[] { -sX * r * 0.7, sY * r * 0.7, -sX * stub, -sX });
                            cands.Add(new double[] { -sX * r * 0.7, -sY * r * 0.7, -sX * stub, -sX });
                        }

                        for (int ci = 0; ci < cands.Count; ci++)
                        {
                            double[] cd = cands[ci];
                            Point3d midP = new Point3d(it.AnchorPt.X + cd[0], it.AnchorPt.Y + cd[1], 0.0);
                            bool hasMid = (Math.Abs(cd[2]) > 5.0);
                            Point3d txtP = hasMid ? new Point3d(midP.X + cd[2], midP.Y, 0.0) : midP;
                            bool txtRight = (cd[3] >= 0.0);

                            Point3d candAnchor = ResolveAnchorPoint(it.AnchorPt, it.EntityBox, it.HasBox, it.RunDir, hasMid ? midP : txtP, cfg.AnchorAtEdge, isFittingTag);
                            Point3d seg1Target = hasMid ? midP : txtP;
                            double minStem = textH * 2.4;
                            double stemLen = candAnchor.DistanceTo(seg1Target);
                            if (stemLen < minStem)
                            {
                                Vector3d sDir = (stemLen > 1e-3) ? (seg1Target - candAnchor).GetNormal() : new Vector3d(txtRight ? 1.0 : -1.0, 0.0, 0.0);
                                Vector3d sPush = sDir * (minStem - stemLen);
                                midP = midP + sPush;
                                txtP = txtP + sPush;
                            }

                            double bxMin = (txtRight ? txtP.X : txtP.X - estW) - pad;
                            double bxMax = (txtRight ? txtP.X + estW : txtP.X) + pad;
                            double byMin = txtP.Y - estH * 0.68 - pad;
                            double byMax = txtP.Y + estH * 0.68 + pad;
                            Extents3d candBox = new Extents3d(new Point3d(bxMin, byMin, 0.0), new Point3d(bxMax, byMax, 0.0));

                            int score = 0;
                            for (int pi = 0; pi < placedTagBoxes.Count; pi++)
                            {
                                if (boxesOverlap(candBox, placedTagBoxes[pi])) { score += 100000; break; }
                            }
                            for (int oi = 0; oi < obstacleBoxes.Count; oi++)
                            {
                                if (boxesOverlap(candBox, obstacleBoxes[oi])) { score += 10000; break; }
                            }
                            for (int li = 0; li < placedLeaderSegs.Count; li++)
                            {
                                if (segmentIntersectsBox(placedLeaderSegs[li].Key, placedLeaderSegs[li].Value, candBox))
                                { score += 3000; break; }
                            }

                            Point3d seg1A = candAnchor;
                            Point3d seg1B = hasMid ? midP : txtP;
                            for (int li = 0; li < placedLeaderSegs.Count; li++)
                            {
                                if (segmentsIntersect(seg1A, seg1B, placedLeaderSegs[li].Key, placedLeaderSegs[li].Value) ||
                                    (hasMid && segmentsIntersect(midP, txtP, placedLeaderSegs[li].Key, placedLeaderSegs[li].Value)))
                                { score += 1500; break; }
                            }
                            for (int pi = 0; pi < placedTagBoxes.Count; pi++)
                            {
                                if (segmentIntersectsBox(seg1A, seg1B, placedTagBoxes[pi]) ||
                                    (hasMid && segmentIntersectsBox(midP, txtP, placedTagBoxes[pi])))
                                { score += 1500; break; }
                            }
                            for (int oi = 0; oi < obstacleBoxes.Count; oi++)
                            {
                                if (pointInBox(it.AnchorPt, obstacleBoxes[oi], 60.0)) continue;
                                if (segmentIntersectsBox(seg1A, seg1B, obstacleBoxes[oi]) ||
                                    (hasMid && segmentIntersectsBox(midP, txtP, obstacleBoxes[oi])))
                                { score += 400; break; }
                            }

                            if (score < bestScore)
                            {
                                bestScore = score;
                                bestMidPt = hasMid ? (Point3d?)midP : null;
                                bestTextPt = txtP;
                                bestBox = candBox;
                                bestTxtRight = txtRight;
                                if (bestScore == 0) break;
                            }
                        }
                    }

                    if (bestScore >= 10000)
                    {
                        double[] sideDirs = new double[] { -sX, sX };
                        double baseOffX = textH * 4.5;
                        double stubX = textH * 1.6;
                        for (int step = 1; step <= 14 && bestScore >= 10000; step++)
                        {
                            double dyShift = step * (estH * 0.65);
                            double[] yDirs = new double[] { sY, -sY };
                            for (int yi = 0; yi < yDirs.Length && bestScore >= 10000; yi++)
                            {
                                for (int si = 0; si < sideDirs.Length && bestScore >= 10000; si++)
                                {
                                    double sx = sideDirs[si];
                                    double sy = yDirs[yi];
                                    Point3d midP = new Point3d(it.AnchorPt.X + sx * Math.Min(baseOffX, dyShift), it.AnchorPt.Y + sy * dyShift, 0.0);
                                    Point3d txtP = new Point3d(midP.X + sx * stubX, midP.Y, 0.0);
                                    bool txtRight = (sx >= 0.0);

                                    double bxMin = (txtRight ? txtP.X : txtP.X - estW) - pad;
                                    double bxMax = (txtRight ? txtP.X + estW : txtP.X) + pad;
                                    double byMin = txtP.Y - estH * 0.68 - pad;
                                    double byMax = txtP.Y + estH * 0.68 + pad;
                                    Extents3d candBox = new Extents3d(new Point3d(bxMin, byMin, 0.0), new Point3d(bxMax, byMax, 0.0));

                                    int score = 0;
                                    for (int pi = 0; pi < placedTagBoxes.Count; pi++)
                                        if (boxesOverlap(candBox, placedTagBoxes[pi])) { score += 100000; break; }
                                    for (int oi = 0; oi < obstacleBoxes.Count; oi++)
                                        if (boxesOverlap(candBox, obstacleBoxes[oi])) { score += 10000; break; }
                                    for (int li = 0; li < placedLeaderSegs.Count; li++)
                                        if (segmentIntersectsBox(placedLeaderSegs[li].Key, placedLeaderSegs[li].Value, candBox)) { score += 3000; break; }
                                    for (int li = 0; li < placedLeaderSegs.Count; li++)
                                        if (segmentsIntersect(it.AnchorPt, midP, placedLeaderSegs[li].Key, placedLeaderSegs[li].Value) ||
                                            segmentsIntersect(midP, txtP, placedLeaderSegs[li].Key, placedLeaderSegs[li].Value)) { score += 1500; break; }

                                    if (score < bestScore)
                                    {
                                        bestScore = score;
                                        bestMidPt = midP;
                                        bestTextPt = txtP;
                                        bestBox = candBox;
                                        bestTxtRight = txtRight;
                                    }
                                }
                            }
                        }
                    }
                }

                if (bestScore == int.MaxValue)
                {
                    double fx = bestTextPt.X;
                    double fy = bestTextPt.Y;
                    bestBox = new Extents3d(new Point3d(fx - estW, fy - estH, 0.0), new Point3d(fx + estW, fy + estH, 0.0));
                }

                Point3d finalAnchorPt = ResolveAnchorPoint(it.AnchorPt, it.EntityBox, it.HasBox, it.RunDir, bestMidPt.HasValue ? bestMidPt.Value : bestTextPt, cfg.AnchorAtEdge, isFittingTag);

                placedTagBoxes.Add(bestBox);
                if (bestMidPt.HasValue)
                {
                    placedLeaderSegs.Add(new KeyValuePair<Point3d, Point3d>(finalAnchorPt, bestMidPt.Value));
                    placedLeaderSegs.Add(new KeyValuePair<Point3d, Point3d>(bestMidPt.Value, bestTextPt));
                }
                else
                {
                    placedLeaderSegs.Add(new KeyValuePair<Point3d, Point3d>(finalAnchorPt, bestTextPt));
                }
                Point3d underlineEnd = new Point3d(bestTxtRight ? bestTextPt.X + estW : bestTextPt.X - estW, bestTextPt.Y, 0.0);
                placedLeaderSegs.Add(new KeyValuePair<Point3d, Point3d>(bestTextPt, underlineEnd));

                CreateTagEntityInTransaction(db, tr, ms, cfg, it.Disc, it.Line1, it.Line2, finalAnchorPt, bestTextPt, it.RunDir, it.HandleHex, it.SeqNum, bestMidPt);
            }
        }

        // =========================================================================
        // 3. ATAGSYNC — ĐỒNG BỘ TOÀN DIỆN: CẬP NHẬT TAG CŨ + XÓA MỒ CÔI + GẮN TAG CAD MỚI VẼ
        // =========================================================================
        public static void RunSyncSmartTags(Document doc)
        {
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            SmartTagConfig cfg = GetConfig();

            ObjectId[] scopedIds = PreCapturedSelectionIds;
            PreCapturedSelectionIds = null;
            if (scopedIds == null || scopedIds.Length == 0)
            {
                try
                {
                    PromptSelectionResult imp = ed.SelectImplied();
                    if (imp.Status == PromptStatus.OK && imp.Value != null && imp.Value.Count > 0)
                        scopedIds = imp.Value.GetObjectIds();
                }
                catch { }
            }

            HashSet<ObjectId> scopeSet = (scopedIds != null && scopedIds.Length > 0)
                ? new HashSet<ObjectId>(scopedIds)
                : null;

            int updated = 0;
            int deletedOrphans = 0;
            int addedNew = 0;
            double textH = 2.5 * (cfg.ScaleRatio > 0 ? cfg.ScaleRatio : 100);

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                HashSet<string> taggedHandles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                List<BatchTagItem> existingTaggedItems = new List<BatchTagItem>();
                List<Extents3d> placedTagBoxes = new List<Extents3d>();
                List<KeyValuePair<Point3d, Point3d>> placedLeaderSegs = new List<KeyValuePair<Point3d, Point3d>>();
                int nextEqSeq = cfg.GetRule(SmartTagDiscipline.Equipment).StartNumber;

                // Thu thập danh sách ObjectId hiện hữu trong ModelSpace trước khi sửa/thêm
                List<ObjectId> allMsIds = new List<ObjectId>();
                foreach (ObjectId oid in ms)
                {
                    if (oid.IsValid && !oid.IsErased) allMsIds.Add(oid);
                }

                // -----------------------------------------------------------------
                // BƯỚC 1: DỌN TAG MỒ CÔI & CẬP NHẬT TOÀN DIỆN CÁC TAG HIỆN CÓ
                // -----------------------------------------------------------------
                for (int i = 0; i < allMsIds.Count; i++)
                {
                    ObjectId oid = allMsIds[i];
                    if (!oid.IsValid || oid.IsErased) continue;
                    Entity tagEnt = tr.GetObject(oid, OpenMode.ForRead, false) as Entity;
                    if (tagEnt == null || !(tagEnt is MLeader || tagEnt is MText)) continue;

                    ResultBuffer rb = tagEnt.GetXDataForApplication(RegAppSmartTag);
                    if (rb == null) continue;

                    string payload = null;
                    foreach (TypedValue tv in rb)
                    {
                        if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString)
                        {
                            payload = tv.Value as string;
                            break;
                        }
                    }
                    if (string.IsNullOrEmpty(payload)) continue;

                    string[] parts = payload.Split('|');
                    if (parts.Length < 3) continue;
                    string srcHex = parts[0];
                    int seqNum = 1;
                    int.TryParse(parts[2], out seqNum);

                    ObjectId srcId = ObjectId.Null;
                    try
                    {
                        long hVal = Convert.ToInt64(srcHex, 16);
                        db.TryGetObjectId(new Handle(hVal), out srcId);
                    }
                    catch { }

                    bool isOrphan = (srcId.IsNull || !srcId.IsValid || srcId.IsErased);
                    Entity srcEnt = null;
                    if (!isOrphan)
                    {
                        srcEnt = tr.GetObject(srcId, OpenMode.ForRead, false) as Entity;
                        if (srcEnt == null || srcEnt.IsErased) isOrphan = true;
                    }

                    bool inScope = (scopeSet == null) ||
                                   scopeSet.Contains(oid) ||
                                   (!srcId.IsNull && scopeSet.Contains(srcId));

                    if (isOrphan)
                    {
                        if (inScope)
                        {
                            tagEnt.UpgradeOpen();
                            tagEnt.Erase();
                            deletedOrphans++;
                        }
                        continue;
                    }

                    taggedHandles.Add(srcEnt.Handle.ToString());

                    SmartTagDiscipline disc;
                    string l1, l2;
                    Point3d anch;
                    Vector3d rDir;
                    bool extracted = TryExtractTagInfo(srcEnt, tr, cfg, seqNum, out disc, out l1, out l2, out anch, out rDir);
                    if (extracted && disc == SmartTagDiscipline.Equipment && seqNum >= nextEqSeq)
                        nextEqSeq = seqNum + 1;

                    Extents3d srcBox = new Extents3d();
                    bool hasSrcBox = false;
                    try { srcBox = srcEnt.GeometricExtents; hasSrcBox = true; } catch { }

                    if (extracted && inScope)
                    {
                        DisciplineTagRule rule = cfg.GetRule(disc);
                        string newText = string.IsNullOrWhiteSpace(l2) ? l1 : (l1 + "\\P" + l2);
                        bool isFitTag = IsFittingTagLine(l1);
                        bool tagChanged = false;

                        tagEnt.UpgradeOpen();
                        ApplyTagLayerAndColor(tagEnt, db, tr, rule, ref tagChanged);

                        MLeader ml = tagEnt as MLeader;
                        if (ml != null)
                        {
                            if (Math.Abs(ml.TextHeight - textH) > 0.1)
                            {
                                ml.TextHeight = textH;
                                ml.LandingGap = textH * 0.2;
                                tagChanged = true;
                            }

                            SmartTagArrowStyle effArrow = cfg.ArrowStyle;
                            if (cfg.TcvnStandard && cfg.ArrowStyle == SmartTagArrowStyle.Dot &&
                                (disc == SmartTagDiscipline.Conduit || disc == SmartTagDiscipline.Plumbing))
                            {
                                effArrow = SmartTagArrowStyle.Arrow;
                            }
                            double targetArrowSize = (effArrow == SmartTagArrowStyle.Dot) ? (textH * 0.55) : (textH * 0.9);
                            ObjectId targetArrowId = EnsureArrowBlockId(db, tr, effArrow);
                            if (Math.Abs(ml.ArrowSize - targetArrowSize) > 0.1)
                            {
                                ml.ArrowSize = targetArrowSize;
                                tagChanged = true;
                            }
                            if (ml.ArrowSymbolId != targetArrowId)
                            {
                                ml.ArrowSymbolId = targetArrowId;
                                tagChanged = true;
                            }

                            if (ml.ContentType == ContentType.MTextContent)
                            {
                                ObjectId syncStyleId = EnsureUnicodeTagTextStyle(db, tr);
                                if (ml.TextStyleId != syncStyleId)
                                {
                                    ml.TextStyleId = syncStyleId;
                                    tagChanged = true;
                                }
                                MText mt = ml.MText;
                                if (mt != null && (mt.TextStyleId != syncStyleId || !string.Equals(mt.Contents, newText, StringComparison.Ordinal) || Math.Abs(mt.TextHeight - textH) > 0.1))
                                {
                                    mt.TextStyleId = syncStyleId;
                                    mt.Contents = newText;
                                    mt.TextHeight = textH;
                                    ml.MText = mt;
                                    tagChanged = true;
                                }
                            }

                            // Đồng bộ điểm đầu chấm Anchor khi CAD bị di chuyển, đổi bề rộng W hoặc đổi Vào tâm/Vào mép
                            try
                            {
                                System.Collections.ArrayList ldIdxs = ml.GetLeaderIndexes();
                                if (ldIdxs != null && ldIdxs.Count > 0)
                                {
                                    int ldIdx = (int)ldIdxs[0];
                                    System.Collections.ArrayList lineIdxs = ml.GetLeaderLineIndexes(ldIdx);
                                    if (lineIdxs != null && lineIdxs.Count > 0)
                                    {
                                        int lineIdx = (int)lineIdxs[0];
                                        Point3d curFirst = ml.GetFirstVertex(lineIdx);
                                        Point3d curLast = ml.GetLastVertex(lineIdx);
                                        Point3d nextPt = curLast;
                                        try
                                        {
                                            Point3d v1 = ml.GetVertex(lineIdx, 1);
                                            if (v1.DistanceTo(curFirst) > 1.0) nextPt = v1;
                                        }
                                        catch { }

                                        bool nearEntity = hasSrcBox &&
                                            curFirst.X >= srcBox.MinPoint.X - 300.0 && curFirst.X <= srcBox.MaxPoint.X + 300.0 &&
                                            curFirst.Y >= srcBox.MinPoint.Y - 300.0 && curFirst.Y <= srcBox.MaxPoint.Y + 300.0;

                                        Point3d baseAnchor = anch;
                                        if (nearEntity && !isFitTag && hasSrcBox)
                                        {
                                            bool isHoriz = Math.Abs(rDir.X) >= Math.Abs(rDir.Y);
                                            if (isHoriz && curFirst.X >= srcBox.MinPoint.X && curFirst.X <= srcBox.MaxPoint.X)
                                                baseAnchor = new Point3d(curFirst.X, anch.Y, 0.0);
                                            else if (!isHoriz && curFirst.Y >= srcBox.MinPoint.Y && curFirst.Y <= srcBox.MaxPoint.Y)
                                                baseAnchor = new Point3d(anch.X, curFirst.Y, 0.0);
                                        }

                                        Point3d targetAnchor = ResolveAnchorPoint(baseAnchor, srcBox, hasSrcBox, rDir, nextPt, cfg.AnchorAtEdge, isFitTag);
                                        if (curFirst.DistanceTo(targetAnchor) > 2.0)
                                        {
                                            if (!nearEntity)
                                            {
                                                ml.TransformBy(Matrix3d.Displacement(targetAnchor - curFirst));
                                            }
                                            else
                                            {
                                                ml.SetFirstVertex(lineIdx, targetAnchor);
                                            }
                                            tagChanged = true;
                                        }
                                    }
                                }
                            }
                            catch { }
                        }
                        else if (tagEnt is MText)
                        {
                            MText mt = (MText)tagEnt;
                            if (Math.Abs(mt.TextHeight - textH) > 0.1)
                            {
                                mt.TextHeight = textH;
                                tagChanged = true;
                            }
                            if (!string.Equals(mt.Contents, newText, StringComparison.Ordinal))
                            {
                                mt.Contents = newText;
                                tagChanged = true;
                            }
                            if (hasSrcBox)
                            {
                                double padNear = Math.Max(textH * 6.0, 500.0);
                                bool nearEnt = mt.Location.X >= srcBox.MinPoint.X - padNear && mt.Location.X <= srcBox.MaxPoint.X + padNear &&
                                               mt.Location.Y >= srcBox.MinPoint.Y - padNear && mt.Location.Y <= srcBox.MaxPoint.Y + padNear;
                                if (!nearEnt)
                                {
                                    mt.Location = new Point3d(anch.X, anch.Y + textH * 1.5, 0.0);
                                    tagChanged = true;
                                }
                            }
                        }

                        if (tagChanged) updated++;
                    }

                    // Ghi nhận vùng chiếm chỗ của Tag cũ để Bước 2 gắn Tag mới TUYỆT ĐỐI không đè chữ / không cắt chéo
                    try
                    {
                        MLeader mlRec = tagEnt as MLeader;
                        if (mlRec != null)
                        {
                            Extents3d mlEx = mlRec.GeometricExtents;
                            placedTagBoxes.Add(mlEx);
                            System.Collections.ArrayList ldIdxs = mlRec.GetLeaderIndexes();
                            if (ldIdxs != null)
                            {
                                for (int li = 0; li < ldIdxs.Count; li++)
                                {
                                    System.Collections.ArrayList lineIdxs = mlRec.GetLeaderLineIndexes((int)ldIdxs[li]);
                                    if (lineIdxs == null) continue;
                                    for (int lni = 0; lni < lineIdxs.Count; lni++)
                                    {
                                        int lIdx = (int)lineIdxs[lni];
                                        Point3d pStart = mlRec.GetFirstVertex(lIdx);
                                        Point3d pEnd = mlRec.GetLastVertex(lIdx);
                                        Point3d prevV = pStart;
                                        bool addedMid = false;
                                        try
                                        {
                                            Point3d v1 = mlRec.GetVertex(lIdx, 1);
                                            if (v1.DistanceTo(pStart) > 1.0 && v1.DistanceTo(pEnd) > 1.0)
                                            {
                                                placedLeaderSegs.Add(new KeyValuePair<Point3d, Point3d>(pStart, v1));
                                                prevV = v1;
                                                addedMid = true;
                                            }
                                        }
                                        catch { }
                                        if (addedMid || pStart.DistanceTo(pEnd) > 1.0)
                                            placedLeaderSegs.Add(new KeyValuePair<Point3d, Point3d>(prevV, pEnd));
                                    }
                                }
                            }
                        }
                        else
                        {
                            placedTagBoxes.Add(tagEnt.GeometricExtents);
                        }
                    }
                    catch { }

                    if (extracted)
                    {
                        existingTaggedItems.Add(new BatchTagItem
                        {
                            Disc = disc,
                            Line1 = l1,
                            Line2 = l2,
                            AnchorPt = anch,
                            RunDir = rDir,
                            HandleHex = srcEnt.Handle.ToString(),
                            SeqNum = seqNum,
                            EntityBox = srcBox,
                            HasBox = hasSrcBox
                        });
                    }
                }

                // -----------------------------------------------------------------
                // BƯỚC 2: QUÉT ĐỐI TƯỢNG CAD MỚI VẼ (CHƯA CÓ TAG) VÀ TỰ GẮN TAG MỚI
                // -----------------------------------------------------------------
                List<KeyValuePair<Entity, Point3d>> rawNewEnts = new List<KeyValuePair<Entity, Point3d>>();
                List<ObjectId> scanPool = (scopeSet != null) ? new List<ObjectId>(scopeSet) : allMsIds;

                for (int i = 0; i < scanPool.Count; i++)
                {
                    ObjectId oid = scanPool[i];
                    if (!oid.IsValid || oid.IsErased) continue;
                    Entity ent = tr.GetObject(oid, OpenMode.ForRead, false) as Entity;
                    if (ent == null || ent.IsErased) continue;
                    if (ent is MLeader || ent is MText || ent is DBText || ent is Hatch || ent is Dimension) continue;
                    if (ent.GetXDataForApplication(RegAppSmartTag) != null) continue;
                    if (taggedHandles.Contains(ent.Handle.ToString())) continue;

                    Point3d c = Point3d.Origin;
                    try
                    {
                        Extents3d ex = ent.GeometricExtents;
                        c = new Point3d((ex.MinPoint.X + ex.MaxPoint.X) * 0.5, (ex.MinPoint.Y + ex.MaxPoint.Y) * 0.5, 0.0);
                    }
                    catch { continue; }
                    rawNewEnts.Add(new KeyValuePair<Entity, Point3d>(ent, c));
                }

                rawNewEnts.Sort(delegate(KeyValuePair<Entity, Point3d> a, KeyValuePair<Entity, Point3d> b)
                {
                    double la = 0, lb = 0;
                    try { Extents3d ea = a.Key.GeometricExtents; la = Math.Max(ea.MaxPoint.X - ea.MinPoint.X, ea.MaxPoint.Y - ea.MinPoint.Y); } catch { }
                    try { Extents3d eb = b.Key.GeometricExtents; lb = Math.Max(eb.MaxPoint.X - eb.MinPoint.X, eb.MaxPoint.Y - eb.MinPoint.Y); } catch { }
                    return lb.CompareTo(la);
                });

                List<BatchTagItem> newItems = new List<BatchTagItem>();
                List<BatchTagItem> allKnownItems = new List<BatchTagItem>(existingTaggedItems);

                for (int i = 0; i < rawNewEnts.Count; i++)
                {
                    Entity ent = rawNewEnts[i].Key;
                    BlockReference brChk = ent as BlockReference;
                    bool isFitEnt = false;
                    if (brChk != null)
                    {
                        string bChkU = GetEffectiveBlockName(brChk, tr).ToUpperInvariant();
                        isFitEnt = bChkU.Contains("ELBOW") || bChkU.Contains("TEE") || bChkU.Contains("CROSS") ||
                                   bChkU.Contains("REDUCER") || bChkU.Contains("RISER") || bChkU.Contains("WALL");
                        if (isFitEnt && !cfg.IncludeFittingsInBatch)
                            continue;
                    }
                    try
                    {
                        Extents3d exLen = ent.GeometricExtents;
                        double spanLen = Math.Max(exLen.MaxPoint.X - exLen.MinPoint.X, exLen.MaxPoint.Y - exLen.MinPoint.Y);
                        if (!isFitEnt && brChk != null && CableTrayService.IsStraightCableTrayEntity(db, brChk.ObjectId) && spanLen < 600.0)
                            continue;
                    }
                    catch { }

                    SmartTagDiscipline disc;
                    string l1, l2;
                    Point3d anch;
                    Vector3d rDir;
                    if (!TryExtractTagInfo(ent, tr, cfg, nextEqSeq, out disc, out l1, out l2, out anch, out rDir))
                        continue;
                    if (!cfg.GetRule(disc).Enabled) continue;

                    if (IsDuplicateTagCandidate(allKnownItems, disc, l1, l2, anch, rDir, isFitEnt))
                        continue;

                    int usedSeq = nextEqSeq;
                    if (disc == SmartTagDiscipline.Equipment) nextEqSeq++;

                    Extents3d itBox = new Extents3d();
                    bool itHasBox = false;
                    try { itBox = ent.GeometricExtents; itHasBox = true; } catch { }

                    BatchTagItem newItem = new BatchTagItem
                    {
                        Disc = disc,
                        Line1 = l1,
                        Line2 = l2,
                        AnchorPt = anch,
                        RunDir = rDir,
                        HandleHex = ent.Handle.ToString(),
                        SeqNum = usedSeq,
                        EntityBox = itBox,
                        HasBox = itHasBox
                    };
                    newItems.Add(newItem);
                    allKnownItems.Add(newItem);
                }

                if (newItems.Count > 0)
                {
                    List<Extents3d> obstacleBoxes = new List<Extents3d>();
                    double selMinX = double.MaxValue, selMaxX = double.MinValue;
                    double selMinY = double.MaxValue, selMaxY = double.MinValue;
                    for (int i = 0; i < newItems.Count; i++)
                    {
                        if (!newItems[i].HasBox) continue;
                        Extents3d ex = newItems[i].EntityBox;
                        obstacleBoxes.Add(ex);
                        if (ex.MinPoint.X < selMinX) selMinX = ex.MinPoint.X;
                        if (ex.MaxPoint.X > selMaxX) selMaxX = ex.MaxPoint.X;
                        if (ex.MinPoint.Y < selMinY) selMinY = ex.MinPoint.Y;
                        if (ex.MaxPoint.Y > selMaxY) selMaxY = ex.MaxPoint.Y;
                    }
                    if (selMinX < selMaxX)
                    {
                        Extents3d searchArea = new Extents3d(
                            new Point3d(selMinX - 8000.0, selMinY - 8000.0, 0.0),
                            new Point3d(selMaxX + 8000.0, selMaxY + 8000.0, 0.0));
                        for (int i = 0; i < allMsIds.Count; i++)
                        {
                            ObjectId oid = allMsIds[i];
                            if (!oid.IsValid || oid.IsErased) continue;
                            Entity eObs = tr.GetObject(oid, OpenMode.ForRead, false) as Entity;
                            if (eObs == null || eObs is MLeader || eObs is Hatch) continue;
                            try
                            {
                                Extents3d ex = eObs.GeometricExtents;
                                if (ex.MaxPoint.X >= searchArea.MinPoint.X && ex.MinPoint.X <= searchArea.MaxPoint.X &&
                                    ex.MaxPoint.Y >= searchArea.MinPoint.Y && ex.MinPoint.Y <= searchArea.MaxPoint.Y)
                                {
                                    double w = ex.MaxPoint.X - ex.MinPoint.X;
                                    double h = ex.MaxPoint.Y - ex.MinPoint.Y;
                                    if (w < 40000.0 && h < 40000.0) obstacleBoxes.Add(ex);
                                }
                            }
                            catch { }
                        }
                    }

                    PlaceBatchTagItems(db, tr, ms, cfg, newItems, obstacleBoxes, placedTagBoxes, placedLeaderSegs, selMinX, selMaxX, selMinY, selMaxY, textH);
                    addedNew = newItems.Count;
                }

                tr.Commit();
            }

            ed.WriteMessage(string.Format(
                "\n[ATAGSYNC] Cập nhật {0} Tag cũ | Gắn mới {1} Tag CAD mới | Xóa {2} Tag mồ côi.\n",
                updated, addedNew, deletedOrphans));
        }
    }
}
