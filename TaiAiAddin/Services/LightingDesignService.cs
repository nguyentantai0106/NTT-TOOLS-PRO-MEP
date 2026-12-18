using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Dịch vụ Thiết Kế & Shopdrawing Hệ Thống Chiếu Sáng chuẩn TCVN 7114-1:2008:
    /// - Tính toán độ rọi Lux, hệ số sử dụng U, lưới đèn M×N (chừa tường a/2), tiết diện dây & cỡ ống luồn dây theo Spec Ống Điện.
    /// - Chèn 100% Block DWG thư viện (NTT-DEN-Den cac loai.dwg tự chuyển đúng Visibility State, NTT-DENSUCO, NTT-CongTac-*).
    /// - Chế độ Shop Đèn Đầy Đủ: tự sinh Ống điện + Hộp Box chia ngả + Co 90° qua ConduitService + Ống đứng xuống Công tắc + Auto DIM định vị + Nhãn dây/ống.
    /// - Toàn bộ Layer mang tiền tố chuẩn NTT_ (NTT_ELEC_LIGHT, NTT_ELEC_LIGHT_EM, NTT_ELEC_LIGHT_SW, NTT_ELEC_LIGHT_WIRE, NTT_ELEC_LIGHT_DIM, NTT_ELEC_LIGHT_TEXT).
    /// </summary>
    public static class LightingDesignService
    {
        public const string LayerLight = "NTT_ELEC_LIGHT";
        public const string LayerLightEm = "NTT_ELEC_LIGHT_EM";
        public const string LayerSwitch = "NTT_ELEC_LIGHT_SW";
        public const string LayerWire = "NTT_ELEC_LIGHT_WIRE";
        public const string LayerDim = "NTT_ELEC_LIGHT_DIM";
        public const string LayerText = "NTT_ELEC_LIGHT_TEXT";
        public const string RegAppLight = "NTT_LIGHT_DATA";
        public const string RegAppMep3DEl = "NTT_MEP3D_EL";

        public static List<RoomLightingPreset> GetRoomPresets()
        {
            return new List<RoomLightingPreset>
            {
                new RoomLightingPreset { Name = "Văn phòng làm việc", TargetLux = 400, WorkPlaneM = 0.80, StandardRef = "TCVN 7114-1" },
                new RoomLightingPreset { Name = "Phòng họp / Hội trường", TargetLux = 500, WorkPlaneM = 0.80, StandardRef = "TCVN 7114-1" },
                new RoomLightingPreset { Name = "Nhà xưởng lắp ráp / Sản xuất", TargetLux = 300, WorkPlaneM = 0.85, StandardRef = "TCVN 7114-1" },
                new RoomLightingPreset { Name = "Nhà xưởng cơ khí chính xác", TargetLux = 500, WorkPlaneM = 0.85, StandardRef = "TCVN 7114-1" },
                new RoomLightingPreset { Name = "Kho bãi / Lưu trữ", TargetLux = 150, WorkPlaneM = 0.00, StandardRef = "TCVN 7114-1" },
                new RoomLightingPreset { Name = "Hành lang / Cầu thang", TargetLux = 100, WorkPlaneM = 0.00, StandardRef = "TCVN 7114-1" },
                new RoomLightingPreset { Name = "Sảnh lễ tân / Showroom", TargetLux = 300, WorkPlaneM = 0.80, StandardRef = "TCVN 7114-1" },
                new RoomLightingPreset { Name = "Phòng học / Đào tạo", TargetLux = 300, WorkPlaneM = 0.75, StandardRef = "TCVN 7114-1" },
                new RoomLightingPreset { Name = "Phòng kỹ thuật điện / Bơm", TargetLux = 200, WorkPlaneM = 0.80, StandardRef = "TCVN 7114-1" },
                new RoomLightingPreset { Name = "Bãi đỗ xe / Tầng hầm", TargetLux = 75, WorkPlaneM = 0.00, StandardRef = "TCVN 7114-1" },
                new RoomLightingPreset { Name = "WC / Khu vệ sinh", TargetLux = 200, WorkPlaneM = 0.80, StandardRef = "TCVN 7114-1" }
            };
        }

        public static List<LuminaireSpec> GetLuminaireCatalog()
        {
            return new List<LuminaireSpec>
            {
                new LuminaireSpec { Code = "PN600-40W", DisplayName = "LED Panel 600×600 âm trần", PowerW = 40, Lumen = 4000, DefaultScale = 1.0, FixtureWidthMm = 600, FixtureDepthMm = 600, FixtureHeightMm = 45, FixtureShape = "PANEL", VisibilityKeywords = "600|PANEL|VUONG|AM TRAN", BlockName = "NTT-DEN-Den cac loai", DwgFileName = "NTT-DEN-Den cac loai.dwg" },
                new LuminaireSpec { Code = "PN312-40W", DisplayName = "LED Panel 300×1200 âm trần", PowerW = 40, Lumen = 4200, DefaultScale = 1.0, FixtureWidthMm = 1200, FixtureDepthMm = 300, FixtureHeightMm = 45, FixtureShape = "PANEL", VisibilityKeywords = "300X1200|1200X300|PANEL", BlockName = "NTT-DEN-Den cac loai", DwgFileName = "NTT-DEN-Den cac loai.dwg" },
                new LuminaireSpec { Code = "DL-12W", DisplayName = "LED Downlight âm trần Ø110", PowerW = 12, Lumen = 1080, DefaultScale = 1.0, FixtureWidthMm = 160, FixtureDepthMm = 160, FixtureHeightMm = 55, FixtureShape = "DOWNLIGHT", VisibilityKeywords = "DOWNLIGHT|DL|TRON|AM TRAN", BlockName = "NTT-DEN-Den cac loai", DwgFileName = "NTT-DEN-Den cac loai.dwg" },
                new LuminaireSpec { Code = "DL-9W", DisplayName = "LED Downlight âm trần Ø90", PowerW = 9, Lumen = 810, DefaultScale = 1.0, FixtureWidthMm = 140, FixtureDepthMm = 140, FixtureHeightMm = 50, FixtureShape = "DOWNLIGHT", VisibilityKeywords = "DOWNLIGHT|DL|TRON", BlockName = "NTT-DEN-Den cac loai", DwgFileName = "NTT-DEN-Den cac loai.dwg" },
                new LuminaireSpec { Code = "T8-18W", DisplayName = "Đèn Tuýp LED đơn 1m2 (1×18W)", PowerW = 18, Lumen = 1900, DefaultScale = 1.0, FixtureWidthMm = 1200, FixtureDepthMm = 120, FixtureHeightMm = 65, FixtureShape = "TUBE", VisibilityKeywords = "1X18|1M2|DON|TUYP|T8|BATTEN", BlockName = "NTT-DEN-Den cac loai", DwgFileName = "NTT-DEN-Den cac loai.dwg" },
                new LuminaireSpec { Code = "T8-36W", DisplayName = "Đèn Tuýp LED đôi 1m2 (2×18W)", PowerW = 36, Lumen = 3800, DefaultScale = 1.0, FixtureWidthMm = 1200, FixtureDepthMm = 180, FixtureHeightMm = 70, FixtureShape = "TUBE", VisibilityKeywords = "2X18|2X36|DOI|1M2|TUYP|T8", BlockName = "NTT-DEN-Den cac loai", DwgFileName = "NTT-DEN-Den cac loai.dwg" },
                new LuminaireSpec { Code = "IP65-36W", DisplayName = "Đèn Chống ẩm IP65 1m2 (2×18W)", PowerW = 36, Lumen = 3600, DefaultScale = 1.0, FixtureWidthMm = 1260, FixtureDepthMm = 160, FixtureHeightMm = 90, FixtureShape = "TUBE", VisibilityKeywords = "IP65|CHONG AM|CHONG THAM|2X18", BlockName = "NTT-DEN-Den cac loai", DwgFileName = "NTT-DEN-Den cac loai.dwg" },
                new LuminaireSpec { Code = "HB-100W", DisplayName = "Đèn Highbay Nhà xưởng 100W", PowerW = 100, Lumen = 13500, DefaultScale = 1.0, FixtureWidthMm = 380, FixtureDepthMm = 380, FixtureHeightMm = 210, FixtureShape = "HIGHBAY", VisibilityKeywords = "HIGHBAY|NHA XUONG|UFO|CHAO", BlockName = "NTT-DEN-Den cac loai", DwgFileName = "NTT-DEN-Den cac loai.dwg" },
                new LuminaireSpec { Code = "HB-150W", DisplayName = "Đèn Highbay Nhà xưởng 150W", PowerW = 150, Lumen = 20500, DefaultScale = 1.0, FixtureWidthMm = 420, FixtureDepthMm = 420, FixtureHeightMm = 230, FixtureShape = "HIGHBAY", VisibilityKeywords = "HIGHBAY|NHA XUONG|UFO|CHAO", BlockName = "NTT-DEN-Den cac loai", DwgFileName = "NTT-DEN-Den cac loai.dwg" },
                new LuminaireSpec { Code = "HB-200W", DisplayName = "Đèn Highbay Nhà xưởng 200W", PowerW = 200, Lumen = 27000, DefaultScale = 1.0, FixtureWidthMm = 460, FixtureDepthMm = 460, FixtureHeightMm = 250, FixtureShape = "HIGHBAY", VisibilityKeywords = "HIGHBAY|NHA XUONG|UFO|CHAO", BlockName = "NTT-DEN-Den cac loai", DwgFileName = "NTT-DEN-Den cac loai.dwg" },
                new LuminaireSpec { Code = "EM-5W", DisplayName = "Đèn Sự cố / Exit tự nạp", PowerW = 5, Lumen = 400, DefaultScale = 1.0, FixtureWidthMm = 350, FixtureDepthMm = 120, FixtureHeightMm = 150, FixtureShape = "EMERGENCY", VisibilityKeywords = "EXIT|SU CO|EMERGENCY", BlockName = "NTT-DENSUCO-Den su co cac loai", DwgFileName = "NTT-DENSUCO-Den su co cac loai.dwg", IsEmergency = true }
            };
        }

        public static List<SwitchSpec> GetSwitchCatalog()
        {
            return new List<SwitchSpec>
            {
                new SwitchSpec { DisplayName = "Công tắc 1 Hạt (1 mạch)", Gangs = 1, BlockName = "NTT-CongTac-1Hat-70x120", DwgFileName = "NTT-CongTac-1Hat-70x120.dwg" },
                new SwitchSpec { DisplayName = "Công tắc 2 Hạt (2 mạch)", Gangs = 2, BlockName = "NTT-CongTac-2Hat-70x120", DwgFileName = "NTT-CongTac-2Hat-70x120.dwg" },
                new SwitchSpec { DisplayName = "Công tắc 3 Hạt (3 mạch)", Gangs = 3, BlockName = "NTT-CongTac-3Hat-70x120", DwgFileName = "NTT-CongTac-3Hat-70x120.dwg" },
                new SwitchSpec { DisplayName = "Công tắc 2 Chiều (Cầu thang)", Gangs = 1, BlockName = "NTT-CongTac-2Chieu-70x120", DwgFileName = "NTT-CongTac-2Chieu-70x120.dwg" },
                new SwitchSpec { DisplayName = "Công tắc Dimmer chiết áp", Gangs = 1, BlockName = "NTT-CongTac-Dimmer-70x120", DwgFileName = "NTT-CongTac-Dimmer-70x120.dwg" }
            };
        }

        /// <summary>
        /// Tính toán độ rọi Lux (TCVN 7114-1:2008) + tiết diện dây (IEC 60364 / TCVN) + cỡ ống luồn dây theo Spec Ống Điện đang chọn.
        /// </summary>
        public static LightingCalcResult CalculateLighting(LightingDesignParams p)
        {
            LightingCalcResult res = new LightingCalcResult();
            if (p == null) return res;

            double lenM = Math.Max(0.5, p.LengthMm * 0.001);
            double widM = Math.Max(0.5, p.WidthMm * 0.001);
            double area = lenM * widM;
            if (p.PolygonWcs != null && p.PolygonWcs.Count >= 3)
            {
                double polyArea = ComputePolygonAreaMm2(p.PolygonWcs) * 1e-6;
                if (polyArea > 0.25) area = polyArea;
            }

            double hm = Math.Max(0.8, (p.CeilingHeightMm - p.WorkPlaneMm) * 0.001);
            double k = (lenM * widM) / (hm * (lenM + widM));
            double u = 0.48 + 0.30 * (1.0 - Math.Exp(-0.85 * k));
            u = Math.Max(0.45, Math.Min(0.82, u));
            double mf = (p.MaintenanceFactor >= 0.5 && p.MaintenanceFactor <= 0.95) ? p.MaintenanceFactor : 0.80;

            double lumen = (p.Luminaire != null && p.Luminaire.Lumen > 10.0) ? p.Luminaire.Lumen : 4000.0;
            double powerW = (p.Luminaire != null && p.Luminaire.PowerW > 0.5) ? p.Luminaire.PowerW : 40.0;

            int reqN = (int)Math.Ceiling((p.TargetLux * area) / Math.Max(1.0, lumen * u * mf));
            if (reqN < 1) reqN = 1;

            if (p.AutoCalculateGrid)
            {
                double aspect = lenM / widM;
                int bestC = Math.Max(1, (int)Math.Round(Math.Sqrt(reqN * aspect)));
                int bestR = Math.Max(1, (int)Math.Ceiling((double)reqN / bestC));
                int bestTotal = bestC * bestR;
                for (int c = Math.Max(1, bestC - 1); c <= bestC + 2; c++)
                {
                    int r = Math.Max(1, (int)Math.Ceiling((double)reqN / c));
                    int tot = c * r;
                    double ratioDiff = Math.Abs((double)c / r - aspect);
                    double curDiff = Math.Abs((double)bestC / bestR - aspect);
                    if (tot < bestTotal || (tot == bestTotal && ratioDiff < curDiff))
                    {
                        bestC = c; bestR = r; bestTotal = tot;
                    }
                }
                p.Cols = bestC;
                p.Rows = bestR;
            }

            int cols = Math.Max(1, p.Cols);
            int rows = Math.Max(1, p.Rows);
            int actualN = cols * rows;
            double achievedLux = (actualN * lumen * u * mf) / Math.Max(0.1, area);
            double sxMm = p.LengthMm / cols;
            double syMm = p.WidthMm / rows;
            double maxSpaceM = Math.Max(sxMm, syMm) * 0.001;
            double unif = maxSpaceM / hm;

            int gangs = (p.Switch != null && p.Switch.Gangs > 0) ? p.Switch.Gangs : 1;
            int minByPower = Math.Max(1, (int)Math.Ceiling((actualN * powerW) / 1200.0));
            int circuits = Math.Max(gangs, minByPower);
            if (circuits > rows) circuits = Math.Max(1, Math.Min(actualN, circuits));

            // Tính toán dòng mỗi mạch, chọn MCB, tiết diện dây & cỡ ống theo Spec Ống Điện đang chọn trên Palette
            double wPerCircuit = (actualN * powerW) / Math.Max(1, circuits);
            double iCircuit = wPerCircuit / (220.0 * 0.90);
            double wireMm2 = 1.5;
            int mcbA = 10;
            if (iCircuit > 14.0) { wireMm2 = 4.0; mcbA = 20; }
            else if (iCircuit > 9.0) { wireMm2 = 2.5; mcbA = 16; }

            ConduitParams activeCond = ConduitService.PeekActiveParams();
            ConduitMaterial mat = (activeCond != null) ? activeCond.Material : ConduitMaterial.Pvc;
            string matName = (mat == ConduitMaterial.SteelEmt) ? "EMT"
                : (mat == ConduitMaterial.SteelImc ? "IMC" : "uPVC");

            // Chọn cỡ ống theo số dây thực tế đi trong ống (L + N + E + dây khiển công tắc) với hệ số lấp đầy <= 40%
            int wiresInDrop = 2 + Math.Max(1, gangs); // 1 dây nguồn L + N + các dây khiển mạch về công tắc
            int rawDia = 16;
            if (wireMm2 >= 4.0 || wiresInDrop >= 6) rawDia = 25;
            else if (wireMm2 >= 2.5 || wiresInDrop >= 4) rawDia = 20;
            int normDia = ConduitParams.NormalizeDiameterForMaterial(rawDia, mat);

            res.AreaM2 = area;
            res.MountingHeightM = hm;
            res.RoomIndexK = k;
            res.UtilizationFactorU = u;
            res.RequiredCount = reqN;
            res.ActualCount = actualN;
            res.AchievedLux = achievedLux;
            res.TotalPowerW = actualN * powerW;
            res.SpacingXMm = sxMm;
            res.SpacingYMm = syMm;
            res.UniformityRatio = unif;
            res.MeetsLux = achievedLux >= p.TargetLux * 0.95;
            res.MeetsUniformity = unif <= 1.55;
            res.CircuitCount = circuits;
            res.CircuitCurrentA = iCircuit;
            res.WireSectionMm2 = wireMm2;
            res.RecommendedMcbA = mcbA;
            res.WireSpecText = string.Format(CultureInfo.InvariantCulture, "Cu/PVC 2×{0:0.#}+E{0:0.#}mm²", wireMm2);
            res.ConduitMaterialName = matName;
            res.ConduitDiameterMm = normDia;
            res.ConduitSpecText = string.Format("{0} Ø{1}", matName, normDia);
            return res;
        }

        private static double ComputePolygonAreaMm2(List<LightingPoint2D> pts)
        {
            if (pts == null || pts.Count < 3) return 0.0;
            double sum = 0.0;
            for (int i = 0; i < pts.Count; i++)
            {
                LightingPoint2D a = pts[i];
                LightingPoint2D b = pts[(i + 1) % pts.Count];
                sum += (a.X * b.Y - b.X * a.Y);
            }
            return Math.Abs(sum) * 0.5;
        }

        private static bool IsPointInPolygon(double px, double py, List<LightingPoint2D> poly)
        {
            if (poly == null || poly.Count < 3) return true;
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                double xi = poly[i].X, yi = poly[i].Y;
                double xj = poly[j].X, yj = poly[j].Y;
                bool intersect = ((yi > py) != (yj > py)) &&
                    (px < (xj - xi) * (py - yi) / ((yj - yi) == 0.0 ? 1e-9 : (yj - yi)) + xi);
                if (intersect) inside = !inside;
            }
            return inside;
        }

        public static string FindLightingBlockPath(string dwgFileName)
        {
            if (string.IsNullOrEmpty(dwgFileName)) return null;
            List<string> dirs = new List<string>();
            try
            {
                string asmLoc = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(asmLoc))
                {
                    DirectoryInfo di = new DirectoryInfo(Path.GetDirectoryName(asmLoc));
                    for (int i = 0; i < 6 && di != null; i++)
                    {
                        dirs.Add(Path.Combine(di.FullName, @"Thư Viện\Điện\BOX ĐIỆN"));
                        dirs.Add(Path.Combine(di.FullName, @"Thư Viện\Điện"));
                        di = di.Parent;
                    }
                }
            }
            catch { }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            dirs.Add(Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thư Viện\Điện\BOX ĐIỆN"));
            dirs.Add(@"C:\Users\User\.gemini\antigravity\worktrees\00.BAI 1_TOOLS\sync_github_data\Thư Viện\Điện\BOX ĐIỆN");

            for (int i = 0; i < dirs.Count; i++)
            {
                string p = Path.Combine(dirs[i], dwgFileName);
                if (File.Exists(p)) return p;
            }
            return null;
        }

        private static ObjectId EnsureLightingBlockId(Database db, string blockName, string dwgFileName)
        {
            if (db == null || string.IsNullOrEmpty(blockName)) return ObjectId.Null;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                if (bt.Has(blockName))
                {
                    ObjectId id = bt[blockName];
                    tr.Commit();
                    return id;
                }
                tr.Commit();
            }

            string path = FindLightingBlockPath(dwgFileName);
            if (!string.IsNullOrEmpty(path))
            {
                return CadHelper.EnsureBlockFromDwg(db, blockName, path);
            }
            return ObjectId.Null;
        }

        private static void TryApplyDynamicVisibilityState(BlockReference br, string keywordsPipeSeparated)
        {
            if (br == null || !br.IsDynamicBlock || string.IsNullOrEmpty(keywordsPipeSeparated)) return;
            try
            {
                string[] kws = keywordsPipeSeparated.ToUpperInvariant().Split('|');
                foreach (DynamicBlockReferenceProperty prop in br.DynamicBlockReferencePropertyCollection)
                {
                    if (prop == null || prop.ReadOnly) continue;
                    string pn = (prop.PropertyName ?? "").ToUpperInvariant();
                    if (!pn.Contains("VISIBILITY") && !pn.Contains("LOAI") && !pn.Contains("TYPE")) continue;
                    object[] allowed = prop.GetAllowedValues();
                    if (allowed == null || allowed.Length == 0) continue;

                    string bestVal = null;
                    int bestScore = 0;
                    for (int ai = 0; ai < allowed.Length; ai++)
                    {
                        string av = (allowed[ai] != null) ? allowed[ai].ToString() : "";
                        string avUp = av.ToUpperInvariant();
                        int score = 0;
                        for (int ki = 0; ki < kws.Length; ki++)
                        {
                            if (!string.IsNullOrEmpty(kws[ki]) && avUp.Contains(kws[ki]))
                                score += (kws.Length - ki) * 2;
                        }
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestVal = av;
                        }
                    }
                    if (!string.IsNullOrEmpty(bestVal))
                    {
                        prop.Value = bestVal;
                        break;
                    }
                }
            }
            catch { }
        }

        public static bool PickRoomPolylineFromCad(Document doc, LightingDesignParams p)
        {
            if (doc == null || p == null) return false;
            Editor ed = doc.Editor;
            PromptEntityOptions peo = new PromptEntityOptions("\n[NTTLIGHT] Chọn Polyline kín bao phòng cần bố trí chiếu sáng (ESC hủy): ");
            peo.SetRejectMessage("\n  Chỉ chọn Polyline (LWPOLYLINE) bao phòng!");
            peo.AddAllowedClass(typeof(Polyline), true);
            PromptEntityResult per = ed.GetEntity(peo);
            if (per.Status != PromptStatus.OK) return false;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                Polyline pl = tr.GetObject(per.ObjectId, OpenMode.ForRead) as Polyline;
                if (pl == null || pl.NumberOfVertices < 3) { tr.Commit(); return false; }

                List<LightingPoint2D> poly = new List<LightingPoint2D>();
                double minX = double.MaxValue, minY = double.MaxValue;
                double maxX = double.MinValue, maxY = double.MinValue;
                for (int i = 0; i < pl.NumberOfVertices; i++)
                {
                    Point3d pt = pl.GetPoint3dAt(i);
                    poly.Add(new LightingPoint2D(pt.X, pt.Y));
                    if (pt.X < minX) minX = pt.X;
                    if (pt.X > maxX) maxX = pt.X;
                    if (pt.Y < minY) minY = pt.Y;
                    if (pt.Y > maxY) maxY = pt.Y;
                }
                tr.Commit();

                double len = maxX - minX;
                double wid = maxY - minY;
                if (len < 300.0 || wid < 300.0) return false;

                p.HasCadRoom = true;
                p.OriginX = minX;
                p.OriginY = minY;
                p.LengthMm = Math.Round(len);
                p.WidthMm = Math.Round(wid);
                p.RoomAngleRad = 0.0;
                p.PolygonWcs = poly;
                return true;
            }
        }

        public static bool PickRoomRectFromCad(Document doc, LightingDesignParams p)
        {
            if (doc == null || p == null) return false;
            Editor ed = doc.Editor;
            PromptPointOptions p1Opt = new PromptPointOptions("\n[NTTLIGHT] Click góc thứ 1 của phòng: ");
            PromptPointResult p1Res = ed.GetPoint(p1Opt);
            if (p1Res.Status != PromptStatus.OK) return false;

            PromptCornerOptions p2Opt = new PromptCornerOptions("\n[NTTLIGHT] Click góc đối diện của phòng: ", p1Res.Value);
            PromptPointResult p2Res = ed.GetCorner(p2Opt);
            if (p2Res.Status != PromptStatus.OK) return false;

            Matrix3d ucsToWcs = ed.CurrentUserCoordinateSystem;
            Point3d a = p1Res.Value.TransformBy(ucsToWcs);
            Point3d b = p2Res.Value.TransformBy(ucsToWcs);

            double minX = Math.Min(a.X, b.X), maxX = Math.Max(a.X, b.X);
            double minY = Math.Min(a.Y, b.Y), maxY = Math.Max(a.Y, b.Y);
            if (maxX - minX < 300.0 || maxY - minY < 300.0) return false;

            p.HasCadRoom = true;
            p.OriginX = minX;
            p.OriginY = minY;
            p.LengthMm = Math.Round(maxX - minX);
            p.WidthMm = Math.Round(maxY - minY);
            p.RoomAngleRad = 0.0;
            p.PolygonWcs = new List<LightingPoint2D>
            {
                new LightingPoint2D(minX, minY),
                new LightingPoint2D(maxX, minY),
                new LightingPoint2D(maxX, maxY),
                new LightingPoint2D(minX, maxY)
            };
            return true;
        }

        public static string PickExistingBlockFromCad(Document doc)
        {
            if (doc == null) return null;
            Editor ed = doc.Editor;
            PromptEntityOptions peo = new PromptEntityOptions("\n[NTTLIGHT] Click chọn Block đèn mẫu có sẵn trên bản vẽ CAD: ");
            peo.SetRejectMessage("\n  Chỉ chọn đối tượng Block (BlockReference)!");
            peo.AddAllowedClass(typeof(BlockReference), true);
            PromptEntityResult per = ed.GetEntity(peo);
            if (per.Status != PromptStatus.OK) return null;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                BlockReference br = tr.GetObject(per.ObjectId, OpenMode.ForRead) as BlockReference;
                string name = (br != null) ? CadHelper.GetEffectiveBlockName(br, tr) : null;
                tr.Commit();
                return name;
            }
        }

        /// <summary>
        /// Thực thi bố trí Đèn + Công tắc (Spec 3D) + Đi dây/Ống điện/Box/Co 90° + Auto DIM + XDATA vào AutoCAD.
        /// </summary>
        public static int ExecutePlaceLightingInCad(Document doc, LightingDesignParams p)
        {
            if (doc == null || p == null) return 0;
            Editor ed = doc.Editor;
            Database db = doc.Database;

            if (!p.HasCadRoom)
            {
                if (!PickRoomRectFromCad(doc, p)) return 0;
            }

            Point3d switchPtWcs = new Point3d(p.OriginX + Math.Min(450.0, p.LengthMm * 0.12), p.OriginY + 120.0, 0.0);
            if (p.InsertSwitch)
            {
                PromptPointOptions swOpt = new PromptPointOptions("\n[NTTLIGHT] Click vị trí đặt Công tắc gần cửa (Enter đặt tự động góc dưới-trái): ");
                swOpt.AllowNone = true;
                PromptPointResult swRes = ed.GetPoint(swOpt);
                if (swRes.Status == PromptStatus.Cancel) return 0;
                if (swRes.Status == PromptStatus.OK)
                {
                    Point3d pw = swRes.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                    switchPtWcs = new Point3d(pw.X, pw.Y, 0.0);
                }
            }

            LightingCalcResult calc = CalculateLighting(p);
            int cols = Math.Max(1, p.Cols);
            int rows = Math.Max(1, p.Rows);
            double dx = p.LengthMm / cols;
            double dy = p.WidthMm / rows;

            string lampBlkName = !string.IsNullOrEmpty(p.CustomBlockName)
                ? p.CustomBlockName
                : (p.Luminaire != null ? p.Luminaire.BlockName : "NTT-DEN-Den cac loai");
            string lampDwg = (p.Luminaire != null) ? p.Luminaire.DwgFileName : "NTT-DEN-Den cac loai.dwg";

            ObjectId lampBlkId, emBlkId, swBlkId;
            using (DocumentLock dlPre = doc.LockDocument())
            {
                lampBlkId = EnsureLightingBlockId(db, lampBlkName, lampDwg);
                emBlkId = p.AddEmergencyLight
                    ? EnsureLightingBlockId(db, "NTT-DENSUCO-Den su co cac loai", "NTT-DENSUCO-Den su co cac loai.dwg")
                    : ObjectId.Null;
                swBlkId = (p.InsertSwitch && p.Switch != null)
                    ? EnsureLightingBlockId(db, p.Switch.BlockName, p.Switch.DwgFileName)
                    : ObjectId.Null;
            }

            if (lampBlkId.IsNull)
            {
                ed.WriteMessage(string.Format("\n[NTTLIGHT] Không tìm thấy Block đèn '{0}' trong thư viện!\n", lampBlkName));
                return 0;
            }

            int placedCount = 0;
            string lampCode = (p.Luminaire != null) ? p.Luminaire.Code : "LED";
            double lampW = (p.Luminaire != null) ? p.Luminaire.PowerW : 40.0;
            double fwMm = (p.Luminaire != null && p.Luminaire.FixtureWidthMm > 10.0) ? p.Luminaire.FixtureWidthMm : 600.0;
            double fdMm = (p.Luminaire != null && p.Luminaire.FixtureDepthMm > 10.0) ? p.Luminaire.FixtureDepthMm : 600.0;
            double fhMm = (p.Luminaire != null && p.Luminaire.FixtureHeightMm > 10.0) ? p.Luminaire.FixtureHeightMm : 50.0;
            string fShape = (p.Luminaire != null && !string.IsNullOrEmpty(p.Luminaire.FixtureShape)) ? p.Luminaire.FixtureShape : "PANEL";
            string visKw = (p.Luminaire != null) ? p.Luminaire.VisibilityKeywords : "";

            double rotRad = p.BlockRotationDeg * Math.PI / 180.0;
            double sc = Math.Max(0.1, p.BlockScale);
            bool isEmLamp = (p.Luminaire != null && p.Luminaire.IsEmergency);
            string lampLayer = isEmLamp ? LayerLightEm : LayerLight;
            bool isShopMode = (p.LayoutMode == LightingLayoutMode.ShopDrawing);

            List<List<Point3d>> circuits = new List<List<Point3d>>();
            List<Point3d> firstRowPts = new List<Point3d>();
            List<Point3d> firstColPts = new List<Point3d>();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                CadHelper.EnsureLayer(db, tr, LayerLight, 2);
                CadHelper.EnsureLayer(db, tr, LayerLightEm, 1);
                CadHelper.EnsureLayer(db, tr, LayerSwitch, 3);
                CadHelper.EnsureLayer(db, tr, LayerWire, 4);
                CadHelper.EnsureLayer(db, tr, LayerDim, 3);
                CadHelper.EnsureLayer(db, tr, LayerText, 7);
                CadHelper.EnsureRegApp(db, tr, RegAppLight);
                CadHelper.EnsureRegApp(db, tr, RegAppMep3DEl);

                ObjectId textStyleId = EnsureArialTextStyle(db, tr);
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                List<List<Point3d>> rowPoints = new List<List<Point3d>>();
                for (int r = rows - 1; r >= 0; r--)
                {
                    List<Point3d> rowPts = new List<Point3d>();
                    for (int c = 0; c < cols; c++)
                    {
                        double lx = p.OriginX + (c + 0.5) * dx;
                        double ly = p.OriginY + (r + 0.5) * dy;
                        if (p.PolygonWcs != null && p.PolygonWcs.Count >= 3 && !IsPointInPolygon(lx, ly, p.PolygonWcs))
                            continue;
                        Point3d pt = new Point3d(lx, ly, 0.0);
                        rowPts.Add(pt);
                        if (r == rows - 1) firstRowPts.Add(pt);
                        if (c == 0) firstColPts.Add(pt);
                    }
                    if (rowPts.Count > 0) rowPoints.Add(rowPts);
                }

                int numCircuits = Math.Max(1, Math.Min(calc.CircuitCount, Math.Max(1, rowPoints.Count)));
                for (int k = 0; k < numCircuits; k++) circuits.Add(new List<Point3d>());

                int[] circuitRowCount = new int[numCircuits];
                for (int ri = 0; ri < rowPoints.Count; ri++)
                {
                    int ci = (ri * numCircuits) / Math.Max(1, rowPoints.Count);
                    if (ci >= numCircuits) ci = numCircuits - 1;
                    bool reverseRow = (circuitRowCount[ci] % 2 == 1);
                    circuitRowCount[ci]++;
                    if (reverseRow) rowPoints[ri].Reverse();
                    circuits[ci].AddRange(rowPoints[ri]);
                }

                string prefix = string.IsNullOrEmpty(p.CircuitPrefix) ? "L" : p.CircuitPrefix.Trim();
                // Chế độ Shop Đèn: Spec Ống đi cao bằng Trần (CeilingHeightMm), Đèn lắp cách ống 500mm ở dưới!
                double lampInstallElMm = isShopMode ? Math.Max(1000.0, p.CeilingHeightMm - 500.0) : p.CeilingHeightMm;

                // 1. Chèn từng đèn + đồng bộ Dynamic Visibility State + nhãn mạch + dây Concept (nếu không phải Shop)
                for (int ci = 0; ci < circuits.Count; ci++)
                {
                    List<Point3d> cPts = circuits[ci];
                    if (cPts.Count == 0) continue;
                    string cLabel = prefix + (p.StartCircuitIndex + ci).ToString(CultureInfo.InvariantCulture);
                    short wireColor = (short)((ci % 2 == 0) ? 4 : 30);

                    for (int pi = 0; pi < cPts.Count; pi++)
                    {
                        Point3d pt = cPts[pi];
                        BlockReference br = new BlockReference(pt, lampBlkId);
                        br.Layer = lampLayer;
                        br.ScaleFactors = new Scale3d(sc, sc, sc);
                        br.Rotation = rotRad;
                        ms.AppendEntity(br);
                        tr.AddNewlyCreatedDBObject(br, true);

                        // Chuyển đúng trạng thái Visibility State của Block động đèn (Panel/Tuýp/Downlight/Highbay)
                        if (string.IsNullOrEmpty(p.CustomBlockName))
                            TryApplyDynamicVisibilityState(br, visKw);

                        StampLightingXData(br, lampCode, lampW, lampInstallElMm, cLabel, p.RoomName, fwMm, fdMm, fhMm, fShape);
                        placedCount++;

                        if (p.AddCircuitLabels)
                        {
                            double lblOffX = Math.Max(180.0, fwMm * 0.5 + 80.0);
                            double lblOffY = Math.Max(140.0, fdMm * 0.5 + 40.0);
                            AddCircuitLabel(ms, tr, cLabel, new Point3d(pt.X + lblOffX, pt.Y + lblOffY, 0.0), 140.0, textStyleId);
                        }
                    }

                    // Nếu chế độ Shop Đèn -> gắn nhãn thông số dây & ống ngay trên đoạn đầu tiên của mạch
                    if (isShopMode && cPts.Count >= 2)
                    {
                        Point3d mid = new Point3d((cPts[0].X + cPts[1].X) * 0.5, (cPts[0].Y + cPts[1].Y) * 0.5 + 220.0, 0.0);
                        string shopSpecTxt = string.Format("{0}: {1} — {2}", cLabel, calc.WireSpecText, calc.ConduitSpecText);
                        AddCircuitLabel(ms, tr, shopSpecTxt, mid, 130.0, textStyleId);
                    }

                    // Chế độ Concept: vẽ nét dây Polyline cong Arc / Vuông góc
                    if (p.DrawWiring && !isShopMode)
                    {
                        for (int pi = 0; pi < cPts.Count - 1; pi++)
                            DrawWireSegment(ms, tr, cPts[pi], cPts[pi + 1], p.WireStyle, wireColor);
                        if (p.InsertSwitch)
                        {
                            Point3d nearest = FindNearestPoint(cPts, switchPtWcs);
                            DrawWireSegment(ms, tr, nearest, switchPtWcs, p.WireStyle, wireColor);
                        }
                    }
                }

                // 2. Chèn Công tắc theo đúng Spec 3D (EL = SwitchElevationMm)
                if (p.InsertSwitch && !swBlkId.IsNull)
                {
                    BlockReference brSw = new BlockReference(switchPtWcs, swBlkId);
                    brSw.Layer = LayerSwitch;
                    brSw.ScaleFactors = new Scale3d(sc, sc, sc);
                    ms.AppendEntity(brSw);
                    tr.AddNewlyCreatedDBObject(brSw, true);
                    StampLightingXData(brSw, "SWITCH", 0.0, p.SwitchElevationMm, prefix + p.StartCircuitIndex, p.RoomName, 70, 50, 120, "SWITCH");

                    if (p.AddCircuitLabels)
                    {
                        string swLbl = (circuits.Count <= 1)
                            ? string.Format("{0}{1} (EL +{2:0}mm)", prefix, p.StartCircuitIndex, p.SwitchElevationMm)
                            : string.Format("{0}{1}-{0}{2} (EL +{3:0}mm)", prefix, p.StartCircuitIndex, p.StartCircuitIndex + circuits.Count - 1, p.SwitchElevationMm);
                        AddCircuitLabel(ms, tr, swLbl, new Point3d(switchPtWcs.X + 200.0, switchPtWcs.Y - 180.0, 0.0), 130.0, textStyleId);
                    }
                }

                // 3. Chèn Đèn sự cố / Exit (nếu bật)
                if (p.AddEmergencyLight && !emBlkId.IsNull)
                {
                    Point3d emPt = new Point3d(switchPtWcs.X + 450.0, switchPtWcs.Y + 450.0, 0.0);
                    BlockReference brEm = new BlockReference(emPt, emBlkId);
                    brEm.Layer = LayerLightEm;
                    brEm.ScaleFactors = new Scale3d(sc, sc, sc);
                    ms.AppendEntity(brEm);
                    tr.AddNewlyCreatedDBObject(brEm, true);
                    StampLightingXData(brEm, "EM-5W", 5.0, lampInstallElMm, "EM", p.RoomName, 350, 120, 150, "EMERGENCY");
                }

                // 4. Auto DIM định vị lưới đèn (Chế độ Shop Đèn)
                if (isShopMode && p.AddShopDimensions && firstRowPts.Count > 0)
                {
                    DrawShopLampDimensions(db, tr, ms, p, firstRowPts, firstColPts, textStyleId);
                }

                tr.Commit();
            }

            // 5. CHẾ ĐỘ SHOP ĐÈN:
            //    - Dùng JunctionMode = ElbowAndTee (uốn ống liền mạch 2D+3D + Co 90° bẻ cua chuẩn, KHÔNG bị thiếu block)
            //    - Chèn ĐÚNG 1 Hộp Box chia ngả V240/thép tại MỖI ĐÈN (1 ngả / 2 ngả thẳng / 2L góc 90°)
            //    - Tự động bẻ cua 90° & tạo ống đứng (NTT_OngLenXuong_D*_DN_*) đi xuống Công tắc (EL trần -> EL công tắc Spec 3D)
            if (isShopMode && p.DrawWiring && circuits.Count > 0)
            {
                // Tự nâng Spec ống luôn cao bằng trần (CeilingHeightMm); Đèn lắp cách ống 500mm ở dưới -> 0 va chạm 3D!
                double conduitElMm = p.CeilingHeightMm;
                ConduitParams activeSpec = ConduitService.PeekActiveParams();
                if (activeSpec != null)
                {
                    activeSpec.ElevationText = string.Format("+{0:0}mm", conduitElMm);
                }
                ConduitParams shopCond = (activeSpec != null) ? activeSpec.Clone() : new ConduitParams();
                shopCond.Kind = ConduitKind.Rigid;
                shopCond.DiameterMm = calc.ConduitDiameterMm;
                shopCond.ElevationText = string.Format("+{0:0}mm", conduitElMm);
                shopCond.JunctionMode = ConduitJunctionMode.ElbowAndTee;
                shopCond.AddAnnotations = false;

                string ceilElTxt = string.Format("+{0:0}mm", conduitElMm);
                // Dừng ống thả đứng vừa chạm mép trên Công tắc (+65mm từ tâm hộp 120mm) -> 0 va chạm đỏ tại Công tắc!
                double swTopElMm = p.SwitchElevationMm + 65.0;
                string swElTxt = string.Format("+{0:0}mm", p.SwitchElevationMm);
                double dropDz = Math.Abs(conduitElMm - swTopElMm);
                bool switchDropPlaced = false;
                int normD = ConduitParams.NormalizeDiameterForMaterial(shopCond.DiameterMm, shopCond.Material);
                // Khoảng lùi chính xác từ tâm Box V240/Thép ra miệng cổ nối (khớp 0.00mm với ComputeV240Geometry!)
                double boxTrimMm = Math.Max(32.5, 1.32 * normD) + 0.85 * normD;

                bool multiCircuitSwitchMerge = (p.InsertSwitch && circuits.Count >= 2);
                List<Point3d> circuitLastLamps = new List<Point3d>();
                Vector3d globalDropRefDir = new Vector3d(0.0, -1.0, 0.0);

                for (int ci = 0; ci < circuits.Count; ci++)
                {
                    List<Point3d> cPts = new List<Point3d>(circuits[ci]);
                    if (cPts.Count == 0) continue;

                    // Đảo chiều mạch nếu Công tắc gần đèn đầu hơn đèn cuối -> tuyến ống về công tắc ngắn & gọn nhất
                    if (p.InsertSwitch && cPts.Count >= 2)
                    {
                        double dFirst = cPts[0].DistanceTo(switchPtWcs);
                        double dLast = cPts[cPts.Count - 1].DistanceTo(switchPtWcs);
                        if (dFirst < dLast) cPts.Reverse();
                    }

                    // Dựng danh sách đỉnh vuông góc tuyệt đối (CHỈ ngang ±X hoặc dọc ±Y) + đánh dấu đỉnh nào là Đèn (có Box)
                    List<Point3d> routePts = new List<Point3d>();
                    List<bool> isLampNode = new List<bool>();
                    for (int pi = 0; pi < cPts.Count; pi++)
                    {
                        if (pi > 0)
                        {
                            Point3d prev = routePts[routePts.Count - 1];
                            Point3d cur = cPts[pi];
                            if (Math.Abs(prev.X - cur.X) > 20.0 && Math.Abs(prev.Y - cur.Y) > 20.0)
                            {
                                routePts.Add(new Point3d(cur.X, prev.Y, 0.0));
                                isLampNode.Add(false);
                            }
                        }
                        routePts.Add(cPts[pi]);
                        isLampNode.Add(true);
                    }

                    // Nối tuyến ống ngang trên trần về Công tắc:
                    // - Nếu CHỈ CÓ 1 mạch: nối thẳng lastLamp -> cornerPt -> switchPtWcs
                    // - Nếu CÓ >= 2 mạch: chỉ lưu đèn cuối để gom chung qua Hộp Box chia ngả 3 ngả rồi đi ĐÚNG 1 ỐNG về Công tắc!
                    Point3d lastLampPt = routePts[routePts.Count - 1];
                    Point3d trunkTargetPt = new Point3d(switchPtWcs.X, lastLampPt.Y, 0.0);
                    if (multiCircuitSwitchMerge)
                    {
                        circuitLastLamps.Add(lastLampPt);
                    }
                    else if (p.InsertSwitch && routePts.Count > 0)
                    {
                        if (Math.Abs(lastLampPt.X - switchPtWcs.X) > 20.0 && Math.Abs(lastLampPt.Y - switchPtWcs.Y) > 20.0)
                        {
                            routePts.Add(trunkTargetPt);
                            isLampNode.Add(false);
                            Vector3d dv = switchPtWcs - trunkTargetPt;
                            if (dv.Length > 1.0) globalDropRefDir = dv.GetNormal();
                        }
                        else
                        {
                            Vector3d dv = switchPtWcs - lastLampPt;
                            if (dv.Length > 1.0) globalDropRefDir = dv.GetNormal();
                        }
                        routePts.Add(switchPtWcs);
                        isLampNode.Add(false);
                    }

                    // 5a. Chèn ĐÚNG 1 Hộp Box chia ngả tại MỖI ĐÈN dựa trên hướng thực tế của các đoạn ống vuông góc nối vào đỉnh đèn đó
                    //     -> Tuyệt đối KHÔNG xoay xéo, đúng 1 ngả / 2 ngả thẳng / 2L góc 90° theo đúng topology thực!
                    for (int k = 0; k < routePts.Count; k++)
                    {
                        if (!isLampNode[k]) continue;
                        Point3d lp = routePts[k];
                        int mask = 0;
                        if (k > 0)
                        {
                            Vector3d vPrev = routePts[k - 1] - lp;
                            if (vPrev.Length > 1.0) mask |= GetOrthoPortMaskBit(vPrev);
                        }
                        if (k < routePts.Count - 1)
                        {
                            Vector3d vNext = routePts[k + 1] - lp;
                            if (vNext.Length > 1.0) mask |= GetOrthoPortMaskBit(vNext);
                        }
                        else if (multiCircuitSwitchMerge)
                        {
                            // Đèn cuối của mạch nhiều nhánh: mở thêm ngả hướng về trục Hộp Box gom (trunkTargetPt)
                            Vector3d vTrunk = trunkTargetPt - lp;
                            if (vTrunk.Length > 20.0) mask |= GetOrthoPortMaskBit(vTrunk);
                            else
                            {
                                Vector3d vSw = switchPtWcs - lp;
                                if (vSw.Length > 1.0) mask |= GetOrthoPortMaskBit(vSw);
                            }
                        }
                        if (mask == 0) mask = 1; // Mặc định 1 ngả hướng +X nếu chỉ có 1 đèn độc lập

                        string boxVar;
                        double boxRot;
                        ResolveShopBoxVariantAndRot(mask, out boxVar, out boxRot);
                        try
                        {
                            ConduitService.InsertRoundJunctionBoxAtPoint(doc, lp, boxVar, boxRot, shopCond);
                        }
                        catch { }
                    }

                    // 5b. Tách tuyến ống thành từng đoạn độc lập giữa các Hộp Box & CẮT LÙI ĐÚNG CỔ BOX (boxTrimMm)
                    //     -> 0 ống chạy xuyên qua bên trong Box, 0 co uốn đè lên Box 2L, 0 kẹp ống nhân đôi sát nhau!
                    int segStart = 0;
                    for (int k = 1; k < routePts.Count; k++)
                    {
                        bool endHere = isLampNode[k] || (k == routePts.Count - 1);
                        if (!endHere) continue;

                        List<Point3d> subPts = new List<Point3d>();
                        for (int j = segStart; j <= k; j++) subPts.Add(routePts[j]);

                        DrawTrimmedShopSubRun(doc, ed, subPts, isLampNode[segStart], isLampNode[k], boxTrimMm, shopCond);
                        segStart = k;
                    }
                }

                // 5b-2. GOM NHIỀU MẠCH QUA HỘP BOX 3 NGẢ TẠI GIAO ĐIỂM TRỤC CÔNG TẮC -> CHỈ ĐI ĐÚNG 1 ỐNG DUY NHẤT VỀ CÔNG TẮC!
                if (multiCircuitSwitchMerge && circuitLastLamps.Count >= 2)
                {
                    // Sắp xếp các mạch theo khoảng cách từ xa Công tắc -> gần Công tắc dọc theo trục X = switchPtWcs.X
                    circuitLastLamps.Sort(delegate(Point3d a, Point3d b)
                    {
                        double da = Math.Abs(a.Y - switchPtWcs.Y);
                        double dbDist = Math.Abs(b.Y - switchPtWcs.Y);
                        return dbDist.CompareTo(da);
                    });

                    for (int idx = 0; idx < circuitLastLamps.Count; idx++)
                    {
                        Point3d lp = circuitLastLamps[idx];
                        Point3d tp = new Point3d(switchPtWcs.X, lp.Y, 0.0);
                        Point3d nextTarget = (idx < circuitLastLamps.Count - 1)
                            ? new Point3d(switchPtWcs.X, circuitLastLamps[idx + 1].Y, 0.0)
                            : switchPtWcs;
                        bool nextIsHubBox = (idx < circuitLastLamps.Count - 1);

                        if (idx == 0)
                        {
                            // Mạch xa nhất (VD: L1): bẻ cua mượt 90° từ đèn cuối -> trục X công tắc -> đi thẳng vào cổ trên Hộp Box gom (nextTarget)
                            List<Point3d> l1Run = new List<Point3d>();
                            l1Run.Add(lp);
                            if (lp.DistanceTo(tp) > 20.0) l1Run.Add(tp);
                            if (tp.DistanceTo(nextTarget) > 20.0) l1Run.Add(nextTarget);
                            DrawTrimmedShopSubRun(doc, ed, l1Run, true, nextIsHubBox, boxTrimMm, shopCond);
                        }
                        else
                        {
                            // Mạch tiếp theo (VD: L2 tại giao điểm trục Công tắc): chèn HỘP BOX GOM (3 ngả: Trên + Nhánh đèn + Dưới về Công tắc)
                            Point3d prevTp = new Point3d(switchPtWcs.X, circuitLastLamps[idx - 1].Y, 0.0);
                            int hubMask = 0;
                            if (prevTp.DistanceTo(tp) > 20.0) hubMask |= GetOrthoPortMaskBit(prevTp - tp);
                            if (lp.DistanceTo(tp) > 20.0) hubMask |= GetOrthoPortMaskBit(lp - tp);
                            if (nextTarget.DistanceTo(tp) > 20.0) hubMask |= GetOrthoPortMaskBit(nextTarget - tp);
                            if (hubMask == 0) hubMask = 1;

                            string hubVar;
                            double hubRot;
                            ResolveShopBoxVariantAndRot(hubMask, out hubVar, out hubRot);
                            try
                            {
                                ConduitService.InsertRoundJunctionBoxAtPoint(doc, tp, hubVar, hubRot, shopCond);
                            }
                            catch { }

                            // Ống ngang từ đèn cuối mạch L2 -> cổ bên Hộp Box gom (cắt lùi cả 2 đầu Box)
                            if (lp.DistanceTo(tp) > 20.0)
                            {
                                List<Point3d> branchRun = new List<Point3d> { lp, tp };
                                DrawTrimmedShopSubRun(doc, ed, branchRun, true, true, boxTrimMm, shopCond);
                            }

                            // CHỈ 1 ỐNG DUY NHẤT từ cổ dưới Hộp Box gom -> Hộp Box gom kế tiếp (hoặc thẳng xuống Công tắc)
                            if (tp.DistanceTo(nextTarget) > 20.0)
                            {
                                List<Point3d> downRun = new List<Point3d> { tp, nextTarget };
                                DrawTrimmedShopSubRun(doc, ed, downRun, true, nextIsHubBox, boxTrimMm, shopCond);
                                if (!nextIsHubBox)
                                {
                                    Vector3d dv = switchPtWcs - tp;
                                    if (dv.Length > 1.0) globalDropRefDir = dv.GetNormal();
                                }
                            }
                        }
                    }
                }

                // 5c. Ống bẻ cua 90° đi xuống Công tắc (từ EL trần -> EL công tắc + 65mm, 1 ống duy nhất)
                if (p.InsertSwitch && !switchDropPlaced && dropDz >= 50.0)
                {
                    try
                    {
                        ConduitService.InsertElevationDropSymbol(doc, switchPtWcs, globalDropRefDir, shopCond, ceilElTxt, swElTxt, dropDz, false);
                        switchDropPlaced = true;
                    }
                    catch { }
                }
            }

            ed.WriteMessage(string.Format(
                "\n[NTTLIGHT | {0}] Đã bố trí {1} đèn ({2}, EL +{3:0}mm) | {4} — {5} | Công tắc EL +{6:0}mm | Đạt {7:0} lx!\n",
                isShopMode ? "SHOP ĐÈN" : "CONCEPT", placedCount, lampCode, p.CeilingHeightMm,
                calc.WireSpecText, calc.ConduitSpecText, p.SwitchElevationMm, calc.AchievedLux));
            return placedCount;
        }

        private static void DrawTrimmedShopSubRun(
            Document doc,
            Editor ed,
            List<Point3d> subPts,
            bool trimStart,
            bool trimEnd,
            double boxTrimMm,
            ConduitParams shopCond)
        {
            if (subPts == null || subPts.Count < 2) return;
            if (trimStart)
            {
                Vector3d v0 = subPts[1] - subPts[0];
                double len0 = v0.Length;
                if (len0 > boxTrimMm * 1.2 + 20.0)
                    subPts[0] = subPts[0] + v0.GetNormal() * boxTrimMm;
                else if (subPts.Count == 2)
                    return;
            }
            if (trimEnd && subPts.Count >= 2)
            {
                int lastI = subPts.Count - 1;
                Vector3d v1 = subPts[lastI] - subPts[lastI - 1];
                double len1 = v1.Length;
                if (len1 > boxTrimMm * 1.2 + 20.0)
                    subPts[lastI] = subPts[lastI] - v1.GetNormal() * boxTrimMm;
                else if (subPts.Count == 2)
                    return;
            }
            if (subPts.Count < 2) return;
            try
            {
                ConduitService.DrawConduitAlongPoints(doc, subPts, shopCond, null, true, true);
            }
            catch (Exception ex)
            {
                if (ed != null) ed.WriteMessage(string.Format("\n  [Cảnh báo ống đèn] {0}\n", ex.Message));
            }
        }

        private static int GetOrthoPortMaskBit(Vector3d v)
        {
            // Khóa chuẩn 4 hướng vuông góc 0° (+X = bit 0), 90° (+Y = bit 1), 180° (-X = bit 2), 270° (-Y = bit 3)
            if (Math.Abs(v.X) >= Math.Abs(v.Y))
                return (v.X >= 0.0) ? 1 : 4;
            return (v.Y >= 0.0) ? 2 : 8;
        }

        private static void ResolveShopBoxVariantAndRot(int mask, out string variant, out double rotRad)
        {
            variant = "1";
            rotRad = 0.0;
            int m4 = mask & 0xF;
            int cnt = 0;
            for (int k = 0; k < 4; k++) if ((m4 & (1 << k)) != 0) cnt++;

            if (cnt <= 1)
            {
                variant = "1";
                for (int k = 0; k < 4; k++)
                {
                    if ((m4 & (1 << k)) != 0) { rotRad = k * (Math.PI / 2.0); return; }
                }
                return;
            }
            if (cnt == 2)
            {
                if (m4 == 0x5) { variant = "2"; rotRad = 0.0; return; }            // +X & -X
                if (m4 == 0xA) { variant = "2"; rotRad = Math.PI / 2.0; return; }  // +Y & -Y
                // 2 ngả vuông góc 90°: block 2L có 2 cổ local tại 0° và +90°
                for (int k = 0; k < 4; k++)
                {
                    int next = (k + 1) % 4;
                    if ((m4 & (1 << k)) != 0 && (m4 & (1 << next)) != 0)
                    {
                        variant = "2L";
                        rotRad = k * (Math.PI / 2.0);
                        return;
                    }
                }
            }
            if (cnt == 3)
            {
                // Block 3 ngả có 3 cổ local tại 0°, +90°, 180° (thiếu 270° = slot 3)
                for (int miss = 0; miss < 4; miss++)
                {
                    if ((m4 & (1 << miss)) == 0)
                    {
                        variant = "3";
                        rotRad = ((miss + 1) % 4) * (Math.PI / 2.0);
                        return;
                    }
                }
            }
            variant = "4";
            rotRad = 0.0;
        }

        private static ObjectId EnsureLightingDimStyle(Database db, Transaction tr, ObjectId textStyleId, double scaleRatio)
        {
            string dsName = string.Format("NTT_LIGHT_DIM_{0:0}", scaleRatio);
            DimStyleTable dst = (DimStyleTable)tr.GetObject(db.DimStyleTableId, OpenMode.ForRead);
            if (dst.Has(dsName)) return dst[dsName];

            dst.UpgradeOpen();
            DimStyleTableRecord dsr = new DimStyleTableRecord();
            dsr.Name = dsName;
            dsr.Dimscale = scaleRatio; // Tỷ lệ chuẩn (VD: 50 -> chữ cao 2.5*50 = 125mm, KHÔNG bị nhân kép 150*100!)
            dsr.Dimtxt = 2.5;
            dsr.Dimasz = 1.5;
            dsr.Dimtsz = 1.2;          // Gạch chéo kiến trúc mảnh đẹp (Architectural tick)
            dsr.Dimexe = 1.5;
            dsr.Dimexo = 1.0;
            dsr.Dimdli = 7.0;
            dsr.Dimgap = 0.8;
            dsr.Dimdec = 0;
            dsr.Dimzin = 8;
            dsr.Dimtad = 1;            // Chữ nằm trên đường gióng
            dsr.Dimtih = false;
            dsr.Dimtoh = false;
            dsr.Dimclrd = Color.FromColorIndex(ColorMethod.ByAci, 3);  // Đường kích thước Xanh lá
            dsr.Dimclre = Color.FromColorIndex(ColorMethod.ByAci, 8);  // Đường gióng Xám mảnh
            dsr.Dimclrt = Color.FromColorIndex(ColorMethod.ByAci, 7);  // Chữ Trắng sắc nét
            if (!textStyleId.IsNull) dsr.Dimtxsty = textStyleId;

            ObjectId id = dst.Add(dsr);
            tr.AddNewlyCreatedDBObject(dsr, true);
            return id;
        }

        private static void DrawShopLampDimensions(
            Database db, Transaction tr, BlockTableRecord ms,
            LightingDesignParams p, List<Point3d> rowPts, List<Point3d> colPts, ObjectId textStyleId)
        {
            try
            {
                // Tự chọn tỷ lệ DIM chuẩn theo kích thước phòng (phòng nhỏ <=12m dùng 1/50 -> chữ 125mm; phòng lớn nhà xưởng dùng 1/100 -> chữ 250mm)
                double dimScale = (Math.Max(p.LengthMm, p.WidthMm) > 15000.0) ? 100.0 : 50.0;
                ObjectId dimStyleId = EnsureLightingDimStyle(db, tr, textStyleId, dimScale);
                double offsetMm = dimScale * 7.0;

                // Chuỗi DIM phương X (phía trên phòng)
                double dimY = p.OriginY + p.WidthMm + offsetMm;
                List<double> xs = new List<double>();
                xs.Add(p.OriginX);
                rowPts.Sort(delegate(Point3d a, Point3d b) { return a.X.CompareTo(b.X); });
                for (int i = 0; i < rowPts.Count; i++) xs.Add(rowPts[i].X);
                xs.Add(p.OriginX + p.LengthMm);

                for (int i = 0; i < xs.Count - 1; i++)
                {
                    if (xs[i + 1] - xs[i] < 50.0) continue;
                    RotatedDimension dim = new RotatedDimension(
                        0.0,
                        new Point3d(xs[i], p.OriginY + p.WidthMm, 0.0),
                        new Point3d(xs[i + 1], p.OriginY + p.WidthMm, 0.0),
                        new Point3d((xs[i] + xs[i + 1]) * 0.5, dimY, 0.0),
                        "", dimStyleId);
                    dim.Layer = LayerDim;
                    ms.AppendEntity(dim);
                    tr.AddNewlyCreatedDBObject(dim, true);
                }

                // Chuỗi DIM phương Y (bên trái phòng)
                double dimX = p.OriginX - offsetMm;
                List<double> ys = new List<double>();
                ys.Add(p.OriginY);
                colPts.Sort(delegate(Point3d a, Point3d b) { return a.Y.CompareTo(b.Y); });
                for (int i = 0; i < colPts.Count; i++) ys.Add(colPts[i].Y);
                ys.Add(p.OriginY + p.WidthMm);

                for (int i = 0; i < ys.Count - 1; i++)
                {
                    if (ys[i + 1] - ys[i] < 50.0) continue;
                    RotatedDimension dim = new RotatedDimension(
                        Math.PI * 0.5,
                        new Point3d(p.OriginX, ys[i], 0.0),
                        new Point3d(p.OriginX, ys[i + 1], 0.0),
                        new Point3d(dimX, (ys[i] + ys[i + 1]) * 0.5, 0.0),
                        "", dimStyleId);
                    dim.Layer = LayerDim;
                    ms.AppendEntity(dim);
                    tr.AddNewlyCreatedDBObject(dim, true);
                }
            }
            catch { }
        }

        private static Point3d FindNearestPoint(List<Point3d> pts, Point3d target)
        {
            Point3d best = pts[0];
            double minD = best.DistanceTo(target);
            for (int i = 1; i < pts.Count; i++)
            {
                double d = pts[i].DistanceTo(target);
                if (d < minD) { minD = d; best = pts[i]; }
            }
            return best;
        }

        private static void DrawWireSegment(BlockTableRecord ms, Transaction tr, Point3d a, Point3d b, LightingWireStyle style, short colorIndex)
        {
            if (a.DistanceTo(b) < 5.0) return;
            Polyline pl = new Polyline();
            if (style == LightingWireStyle.CurvedArc)
            {
                pl.AddVertexAt(0, new Point2d(a.X, a.Y), -0.22, 0.0, 0.0);
                pl.AddVertexAt(1, new Point2d(b.X, b.Y), 0.0, 0.0, 0.0);
            }
            else
            {
                pl.AddVertexAt(0, new Point2d(a.X, a.Y), 0.0, 0.0, 0.0);
                if (Math.Abs(a.X - b.X) > 10.0 && Math.Abs(a.Y - b.Y) > 10.0)
                {
                    pl.AddVertexAt(1, new Point2d(b.X, a.Y), 0.0, 0.0, 0.0);
                    pl.AddVertexAt(2, new Point2d(b.X, b.Y), 0.0, 0.0, 0.0);
                }
                else
                {
                    pl.AddVertexAt(1, new Point2d(b.X, b.Y), 0.0, 0.0, 0.0);
                }
            }
            pl.Layer = LayerWire;
            pl.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
            ms.AppendEntity(pl);
            tr.AddNewlyCreatedDBObject(pl, true);
        }

        private static void AddCircuitLabel(BlockTableRecord ms, Transaction tr, string text, Point3d pos, double height, ObjectId styleId)
        {
            DBText t = new DBText();
            t.TextString = text;
            t.Height = height;
            t.Position = pos;
            t.Layer = LayerText;
            if (!styleId.IsNull) t.TextStyleId = styleId;
            ms.AppendEntity(t);
            tr.AddNewlyCreatedDBObject(t, true);
        }

        private static void StampLightingXData(Entity ent, string code, double powerW, double elevMm, string circuit, string roomName,
            double fwMm, double fdMm, double fhMm, string shape)
        {
            try
            {
                string payload = string.Format(CultureInfo.InvariantCulture,
                    "CODE={0}|W={1:0.##}|EL=+{2:0}mm|CIR={3}|ROOM={4}|FW={5:0}|FD={6:0}|FH={7:0}|SHAPE={8}",
                    code ?? "", powerW, elevMm, circuit ?? "", roomName ?? "", fwMm, fdMm, fhMm, shape ?? "PANEL");
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppLight),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    ent.XData = rb;
                }
                using (ResultBuffer rbEl = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppMep3DEl),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, string.Format(CultureInfo.InvariantCulture, "EL=+{0:0}mm", elevMm))))
                {
                    ent.XData = rbEl;
                }
            }
            catch { }
        }

        private static ObjectId EnsureArialTextStyle(Database db, Transaction tr)
        {
            const string styleName = "NTT_TAG_ARIAL";
            TextStyleTable tst = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
            if (tst.Has(styleName)) return tst[styleName];
            tst.UpgradeOpen();
            TextStyleTableRecord tstr = new TextStyleTableRecord();
            tstr.Name = styleName;
            tstr.Font = new Autodesk.AutoCAD.GraphicsInterface.FontDescriptor("Arial", false, false, 0, 0);
            tstr.TextSize = 0.0;
            tstr.XScale = 0.85;
            ObjectId id = tst.Add(tstr);
            tr.AddNewlyCreatedDBObject(tstr, true);
            return id;
        }

        public static void ExecuteQuickWireLights(Document doc)
        {
            if (doc == null) return;
            Editor ed = doc.Editor;
            Database db = doc.Database;

            PromptSelectionOptions pso = new PromptSelectionOptions();
            pso.MessageForAdding = "\n[NTTLIGHTWIRE] Chọn các Block Đèn & Công tắc cần đi dây nối mạch: ";
            SelectionFilter sf = new SelectionFilter(new TypedValue[] { new TypedValue((int)DxfCode.Start, "INSERT") });
            PromptSelectionResult psr = ed.GetSelection(pso, sf);
            if (psr.Status != PromptStatus.OK || psr.Value.Count < 2) return;

            List<Point3d> pts = new List<Point3d>();
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                CadHelper.EnsureLayer(db, tr, LayerWire, 4);
                foreach (SelectedObject so in psr.Value)
                {
                    BlockReference br = tr.GetObject(so.ObjectId, OpenMode.ForRead) as BlockReference;
                    if (br != null) pts.Add(new Point3d(br.Position.X, br.Position.Y, 0.0));
                }

                List<Point3d> ordered = new List<Point3d>();
                ordered.Add(pts[0]);
                pts.RemoveAt(0);
                while (pts.Count > 0)
                {
                    Point3d cur = ordered[ordered.Count - 1];
                    int bestIdx = 0;
                    double bestD = cur.DistanceTo(pts[0]);
                    for (int i = 1; i < pts.Count; i++)
                    {
                        double d = cur.DistanceTo(pts[i]);
                        if (d < bestD) { bestD = d; bestIdx = i; }
                    }
                    ordered.Add(pts[bestIdx]);
                    pts.RemoveAt(bestIdx);
                }

                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                for (int i = 0; i < ordered.Count - 1; i++)
                {
                    DrawWireSegment(ms, tr, ordered[i], ordered[i + 1], LightingWireStyle.CurvedArc, 4);
                }
                tr.Commit();
            }

            ed.WriteMessage(string.Format("\n[NTTLIGHTWIRE] Đã nối dây chiếu sáng cong Arc cho {0} điểm trên layer {1}!\n",
                psr.Value.Count, LayerWire));
        }

        public static void ExecuteExportLightingBoqTable(Document doc)
        {
            if (doc == null) return;
            Editor ed = doc.Editor;
            Database db = doc.Database;

            PromptSelectionOptions pso = new PromptSelectionOptions();
            pso.MessageForAdding = "\n[NTTLIGHTBOQ] Quét vùng chứa Đèn & Công tắc (Enter để thống kê toàn bản vẽ): ";
            PromptSelectionResult psr = ed.GetSelection(pso);
            if (psr.Status == PromptStatus.Cancel) return;

            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, double> unitWatts = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                List<ObjectId> ids = new List<ObjectId>();
                if (psr.Status == PromptStatus.OK && psr.Value != null && psr.Value.Count > 0)
                    ids.AddRange(psr.Value.GetObjectIds());
                else
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    foreach (ObjectId oid in ms) ids.Add(oid);
                }

                for (int i = 0; i < ids.Count; i++)
                {
                    BlockReference br = tr.GetObject(ids[i], OpenMode.ForRead, false) as BlockReference;
                    if (br == null || br.IsErased) continue;
                    string lyr = (br.Layer ?? "").ToUpperInvariant();
                    string bName = CadHelper.GetEffectiveBlockName(br, tr);
                    string bUp = (bName ?? "").ToUpperInvariant();

                    bool isLight = lyr.StartsWith("NTT_ELEC_LIGHT") || bUp.Contains("DEN") || bUp.Contains("CONGTAC") || bUp.Contains("LIGHT");
                    if (!isLight) continue;

                    string key = bName;
                    double watt = 0.0;
                    try
                    {
                        ResultBuffer rb = br.GetXDataForApplication(RegAppLight);
                        if (rb != null)
                        {
                            foreach (TypedValue tv in rb)
                            {
                                string s = tv.Value as string;
                                if (string.IsNullOrEmpty(s)) continue;
                                foreach (string part in s.Split('|'))
                                {
                                    if (part.StartsWith("CODE=")) key = part.Substring(5) + " (" + bName + ")";
                                    else if (part.StartsWith("W=")) double.TryParse(part.Substring(2), NumberStyles.Any, CultureInfo.InvariantCulture, out watt);
                                }
                            }
                        }
                    }
                    catch { }

                    if (!counts.ContainsKey(key)) counts[key] = 0;
                    counts[key]++;
                    if (!unitWatts.ContainsKey(key) || watt > 0.0) unitWatts[key] = watt;
                }
                tr.Commit();
            }

            if (counts.Count == 0)
            {
                ed.WriteMessage("\n[NTTLIGHTBOQ] Không tìm thấy thiết bị chiếu sáng / công tắc nào!\n");
                return;
            }

            PromptPointOptions ptOpt = new PromptPointOptions("\n[NTTLIGHTBOQ] Click điểm đặt Bảng Thống Kê Chiếu Sáng: ");
            PromptPointResult ptRes = ed.GetPoint(ptOpt);
            if (ptRes.Status != PromptStatus.OK) return;
            Point3d insPt = ptRes.Value.TransformBy(ed.CurrentUserCoordinateSystem);

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                CadHelper.EnsureLayer(db, tr, LayerText, 7);
                ObjectId styleId = EnsureArialTextStyle(db, tr);
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                Table tb = new Table();
                tb.SetDatabaseDefaults(db);
                tb.Position = insPt;
                tb.Layer = LayerText;
                tb.SetSize(counts.Count + 3, 5);
                tb.SetRowHeight(450);
                tb.Columns[0].Width = 700;
                tb.Columns[1].Width = 4200;
                tb.Columns[2].Width = 1100;
                tb.Columns[3].Width = 1200;
                tb.Columns[4].Width = 1400;

                tb.Cells[0, 0].TextString = "BẢNG THỐNG KÊ HỆ THỐNG CHIẾU SÁNG (NTT TOOLS)";
                tb.Cells[0, 0].TextHeight = 240;
                tb.Cells[0, 0].TextStyleId = styleId;

                string[] headers = new string[] { "STT", "LOẠI ĐÈN / CÔNG TẮC", "ĐVT", "SỐ LƯỢNG", "TỔNG W" };
                for (int c = 0; c < 5; c++)
                {
                    tb.Cells[1, c].TextString = headers[c];
                    tb.Cells[1, c].TextHeight = 180;
                    tb.Cells[1, c].TextStyleId = styleId;
                    tb.Cells[1, c].Alignment = CellAlignment.MiddleCenter;
                }

                int row = 2;
                int grandQty = 0;
                double grandW = 0.0;
                foreach (KeyValuePair<string, int> kv in counts)
                {
                    double w = unitWatts.ContainsKey(kv.Key) ? unitWatts[kv.Key] : 0.0;
                    double totW = w * kv.Value;
                    grandQty += kv.Value;
                    grandW += totW;

                    tb.Cells[row, 0].TextString = (row - 1).ToString();
                    tb.Cells[row, 1].TextString = kv.Key;
                    tb.Cells[row, 2].TextString = "Bộ";
                    tb.Cells[row, 3].TextString = kv.Value.ToString();
                    tb.Cells[row, 4].TextString = totW > 0.1 ? string.Format("{0:0} W", totW) : "-";
                    for (int c = 0; c < 5; c++)
                    {
                        tb.Cells[row, c].TextHeight = 160;
                        tb.Cells[row, c].TextStyleId = styleId;
                        tb.Cells[row, c].Alignment = (c == 1) ? CellAlignment.MiddleLeft : CellAlignment.MiddleCenter;
                    }
                    row++;
                }

                tb.Cells[row, 1].TextString = "TỔNG CỘNG";
                tb.Cells[row, 3].TextString = grandQty.ToString();
                tb.Cells[row, 4].TextString = string.Format("{0:0} W ({1:0.00} kW)", grandW, grandW / 1000.0);
                for (int c = 0; c < 5; c++)
                {
                    tb.Cells[row, c].TextHeight = 175;
                    tb.Cells[row, c].TextStyleId = styleId;
                    tb.Cells[row, c].Alignment = (c == 1) ? CellAlignment.MiddleLeft : CellAlignment.MiddleCenter;
                }

                tb.GenerateLayout();
                ms.AppendEntity(tb);
                tr.AddNewlyCreatedDBObject(tb, true);
                tr.Commit();
            }

            ed.WriteMessage(string.Format("\n[NTTLIGHTBOQ] Đã xuất Bảng Thống Kê Chiếu Sáng ({0} chủng loại) thành công!\n", counts.Count));
        }

        public static string PushLightingCircuitsToSld(LightingDesignParams p, LightingCalcResult calc)
        {
            if (p == null || calc == null) return "Chưa có dữ liệu chiếu sáng.";
            List<ElectricalPanel> panels = PanelStorageService.GetAllPanels();
            ElectricalPanel target = (panels != null && panels.Count > 0) ? panels[0] : ElectricalCalculator.CreateDefaultHvacPanel();
            if (target.Loads == null) target.Loads = new List<ElectricalLoad>();

            int numC = Math.Max(1, calc.CircuitCount);
            double kwPerCircuit = Math.Max(0.05, Math.Round((calc.TotalPowerW / 1000.0) / numC, 2));
            string prefix = string.IsNullOrEmpty(p.CircuitPrefix) ? "L" : p.CircuitPrefix.Trim();

            for (int i = 0; i < numC; i++)
            {
                string cName = string.Format("Chiếu sáng {0} ({1}{2}) [{3}]", p.RoomName, prefix, p.StartCircuitIndex + i, calc.ConduitSpecText);
                ElectricalLoad load = new ElectricalLoad
                {
                    LoadName = cName,
                    LoadType = "Chiếu sáng",
                    Phase = PhaseType.SinglePhase,
                    PowerKW = kwPerCircuit
                };
                target.Loads.Add(load);
            }

            PanelStorageService.AddOrUpdatePanel(target);
            return string.Format("Đã đẩy {0} lộ chiếu sáng ({1:0.00} kW/lộ, {2}, {3}) vào tủ '{4}'!",
                numC, kwPerCircuit, calc.WireSpecText, calc.ConduitSpecText, target.PanelName);
        }
    }
}
