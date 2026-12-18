using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    public static class SocketDesignService
    {
        public const string LayerSocket = "NTT_ELEC_SOCKET";
        public const string LayerSocket3P = "NTT_ELEC_SOCKET_3P";
        public const string LayerSocketFcu = "NTT_ELEC_SOCKET_FCU";
        public const string LayerWire = "NTT_ELEC_SOCKET_WIRE";
        public const string LayerDim = "NTT_ELEC_SOCKET_DIM";
        public const string LayerText = "NTT_ELEC_SOCKET_TEXT";

        public const string RegAppSocket = "NTT_SOCKET_DATA";
        public const string RegAppMep3DEl = "NTT_MEP3D_EL";

        public struct SocketPlacementPoint
        {
            public Point3d Position;
            public double RotationRad;
        }

        // =========================================================================
        // 1. TÍNH TOÁN PHÂN MẠCH, TIẾT DIỆN DÂY, CB/RCBO & ỐNG (TCVN 7447 / IEC 60364)
        // =========================================================================
        public static SocketCalcResult CalculateSocketSystem(SocketDesignParams p, int overrideCount)
        {
            SocketCalcResult res = new SocketCalcResult();
            SocketSpec spec = p.SelectedSocket ?? SocketCatalog.GetSockets()[0];

            int estCount = overrideCount;
            if (estCount <= 0)
            {
                if (p.PlacementMode == SocketPlacementMode.RoomPerimeterOrFloorGrid)
                {
                    if (spec.Category == SocketCategory.FloorBox || spec.Category == SocketCategory.FcuPower)
                        estCount = Math.Max(1, p.FloorGridCols) * Math.Max(1, p.FloorGridRows);
                    else
                    {
                        double perim = 2.0 * (Math.Max(1000.0, p.LengthMm) + Math.Max(1000.0, p.WidthMm));
                        double step = Math.Max(800.0, p.WallSpacingMm);
                        estCount = Math.Max(2, (int)Math.Floor(perim / step));
                    }
                }
                else if (p.PlacementMode == SocketPlacementMode.AlongWallSpacing)
                {
                    double step = Math.Max(800.0, p.WallSpacingMm);
                    estCount = Math.Max(2, (int)Math.Round(Math.Max(2000.0, p.LengthMm) / step));
                }
                else
                {
                    estCount = (spec.Phases == 3) ? 1 : (spec.Category == SocketCategory.FcuPower ? 2 : 4);
                }
            }
            res.EstimatedSocketCount = Math.Max(1, estCount);

            int maxPerCir = Math.Max(1, p.MaxSocketsPerCircuit > 0 ? p.MaxSocketsPerCircuit : spec.MaxPerCircuit);
            res.CircuitCount = Math.Max(1, (int)Math.Ceiling((double)res.EstimatedSocketCount / maxPerCir));

            int ratedA = (p.CustomRatedCurrentA > 0) ? p.CustomRatedCurrentA : spec.RatedCurrentA;
            bool is3P = (spec.Phases == 3);
            bool isElv = (spec.Phases == 0);
            res.IsThreePhase = is3P;
            res.WireCount = spec.WireCount;

            // Tính công suất & dòng định mức theo chủng loại
            double unitW = spec.UnitPowerW;
            if (is3P)
            {
                if (ratedA <= 16) unitW = 6500.0;
                else if (ratedA <= 32) unitW = 12000.0;
                else unitW = 24000.0;
            }
            else if (spec.Category == SocketCategory.FcuPower)
            {
                unitW = (ratedA >= 25) ? 3200.0 : 2200.0;
            }

            res.TotalPowerW = res.EstimatedSocketCount * unitW;
            res.DiversityFactorKs = isElv ? 1.0 : (is3P ? 0.85 : (res.EstimatedSocketCount <= 4 ? 0.80 : 0.70));
            res.DemandPowerW = res.TotalPowerW * res.DiversityFactorKs;

            double perCirW = res.DemandPowerW / Math.Max(1, res.CircuitCount);
            if (isElv)
            {
                res.CircuitCurrentA = 0.0;
                res.RecommendedCbA = 0;
                res.IsRcbo = false;
                res.ProtectionText = "Switch / Patch Panel";
                res.WireSectionMm2 = 0.5;
                res.WireSpecText = (spec.Code == "TV-COAX") ? "Cáp đồng trục RG6" :
                    (spec.Code == "LAN-DOI" ? "2×Cat6 UTP (4 đôi)" : "1×Cat6 UTP (4 đôi)");
            }
            else if (is3P)
            {
                double iLoad = perCirW / (1.732 * 380.0 * 0.85);
                res.CircuitCurrentA = Math.Max(iLoad, ratedA * 0.75);
                if (ratedA <= 16)
                {
                    res.RecommendedCbA = 20;
                    res.WireSectionMm2 = 4.0;
                }
                else if (ratedA <= 32)
                {
                    res.RecommendedCbA = 40;
                    res.WireSectionMm2 = 6.0;
                }
                else
                {
                    res.RecommendedCbA = 63;
                    res.WireSectionMm2 = 16.0;
                }

                if (spec.Category == SocketCategory.Industrial3P5W)
                {
                    res.IsRcbo = true;
                    res.ProtectionText = string.Format("RCBO/MCCB 3P+N {0}A (30mA)", res.RecommendedCbA);
                    res.WireSpecText = string.Format("Cu/XLPE/PVC 4×{0:0.#}+E{0:0.#}mm²", res.WireSectionMm2);
                }
                else
                {
                    res.IsRcbo = false;
                    res.ProtectionText = string.Format("MCB/MCCB 3P {0}A", res.RecommendedCbA);
                    res.WireSpecText = string.Format("Cu/XLPE/PVC 3×{0:0.#}+E{0:0.#}mm²", res.WireSectionMm2);
                }
            }
            else if (spec.Category == SocketCategory.FcuPower)
            {
                res.CircuitCurrentA = perCirW / (220.0 * 0.85);
                res.RecommendedCbA = (ratedA >= 25 || res.CircuitCurrentA > 16.0) ? 25 : 20;
                res.IsRcbo = false;
                res.ProtectionText = string.Format("MCB 1P-{0}A", res.RecommendedCbA);
                res.WireSectionMm2 = (res.RecommendedCbA >= 25) ? 4.0 : 2.5;
                res.WireSpecText = string.Format("Cu/PVC 2×{0:0.#}+E{0:0.#}mm²", res.WireSectionMm2);
            }
            else
            {
                // Ổ cắm 1 pha dân dụng / IP55 / Âm sàn -> Chuẩn TCVN 7447: RCBO 1P+N 20A 30mA, dây 2x2.5+E2.5
                res.CircuitCurrentA = perCirW / (220.0 * 0.85);
                res.RecommendedCbA = (res.CircuitCurrentA > 16.0) ? 25 : 20;
                res.IsRcbo = true;
                res.ProtectionText = string.Format("RCBO 1P+N {0}A (30mA)", res.RecommendedCbA);
                res.WireSectionMm2 = (res.RecommendedCbA >= 25) ? 4.0 : 2.5;
                res.WireSpecText = string.Format("Cu/PVC 2×{0:0.#}+E{0:0.#}mm²", res.WireSectionMm2);
            }

            // Đồng bộ cỡ ống theo Spec Ống Điện hiện hành trên Palette
            ConduitParams activeCond = ConduitService.PeekActiveParams();
            int baseD = (activeCond != null && activeCond.DiameterMm >= 16) ? activeCond.DiameterMm : 20;
            int minD = is3P ? (ratedA >= 63 ? 32 : 25) : 20;
            int finalD = Math.Max(baseD, minD);
            string matName = (activeCond != null && activeCond.Material == ConduitMaterial.SteelEmt) ? "Thép EMT"
                : (activeCond != null && activeCond.Material == ConduitMaterial.SteelImc) ? "Thép IMC" : "uPVC";
            res.ConduitDiameterMm = finalD;
            res.ConduitSpecText = string.Format("{0} Ø{1}", matName, finalD);

            // Mặt phẳng đi ống hiệu lực
            if (p.RoutingPlane == SocketRoutingPlane.UnderFloor) res.EffectiveUnderFloor = true;
            else if (p.RoutingPlane == SocketRoutingPlane.CeilingDrop) res.EffectiveUnderFloor = false;
            else res.EffectiveUnderFloor = spec.DefaultUnderFloor;

            res.EffectiveConduitElMm = res.EffectiveUnderFloor ? p.FloorConduitElMm : p.CeilingHeightMm;
            return res;
        }

        // =========================================================================
        // 2. QUÉT PHÒNG / CHỌN BLOCK MẪU TỪ CAD
        // =========================================================================
        public static bool PickRoomPolylineFromCad(Document doc, SocketDesignParams p)
        {
            LightingDesignParams lp = new LightingDesignParams();
            if (!LightingDesignService.PickRoomPolylineFromCad(doc, lp)) return false;
            p.LengthMm = lp.LengthMm;
            p.WidthMm = lp.WidthMm;
            p.OriginX = lp.OriginX;
            p.OriginY = lp.OriginY;
            p.PolygonWcs = new List<Point2d>();
            if (lp.PolygonWcs != null)
            {
                for (int i = 0; i < lp.PolygonWcs.Count; i++)
                    p.PolygonWcs.Add(new Point2d(lp.PolygonWcs[i].X, lp.PolygonWcs[i].Y));
            }
            p.HasCadRoom = true;
            return true;
        }

        public static bool PickRoomRectFromCad(Document doc, SocketDesignParams p)
        {
            LightingDesignParams lp = new LightingDesignParams();
            if (!LightingDesignService.PickRoomRectFromCad(doc, lp)) return false;
            p.LengthMm = lp.LengthMm;
            p.WidthMm = lp.WidthMm;
            p.OriginX = lp.OriginX;
            p.OriginY = lp.OriginY;
            p.PolygonWcs = new List<Point2d>();
            if (lp.PolygonWcs != null)
            {
                for (int i = 0; i < lp.PolygonWcs.Count; i++)
                    p.PolygonWcs.Add(new Point2d(lp.PolygonWcs[i].X, lp.PolygonWcs[i].Y));
            }
            p.HasCadRoom = true;
            return true;
        }

        public static string PickExistingSocketBlock(Document doc)
        {
            return LightingDesignService.PickExistingBlockFromCad(doc);
        }

        // =========================================================================
        // 3. ĐẢM BẢO 100% BLOCK DWG THƯ VIỆN (BAO GỒM 3 BLOCK MỚI 3P-5D, 3P-4D, FCU)
        // =========================================================================
        private static string GetBoxDienFolder()
        {
            string[] roots = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Windows\Thư Viện\Điện\BOX ĐIỆN"),
                @"C:\Users\User\.gemini\antigravity\worktrees\00.BAI 1_TOOLS\sync_github_data\Thư Viện\Điện\BOX ĐIỆN",
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory ?? "", @"Thư Viện\Điện\BOX ĐIỆN")
            };
            for (int i = 0; i < roots.Length; i++)
            {
                if (!string.IsNullOrEmpty(roots[i]) && Directory.Exists(roots[i])) return roots[i];
            }
            try
            {
                string condDir = ConduitService.GetConduitLibraryPath();
                if (!string.IsNullOrEmpty(condDir))
                {
                    DirectoryInfo di = Directory.GetParent(condDir);
                    if (di != null)
                    {
                        string p = Path.Combine(di.FullName, "BOX ĐIỆN");
                        if (Directory.Exists(p)) return p;
                    }
                }
            }
            catch { }
            return "";
        }

        private static string EnsureSocketLibraryDwgExists(SocketSpec spec)
        {
            string folder = GetBoxDienFolder();
            if (string.IsNullOrEmpty(folder)) return "";
            string dwgName = (spec != null && !string.IsNullOrEmpty(spec.DwgFileName))
                ? spec.DwgFileName : "NTT-OCam-Doi3Cuc-70x120.dwg";
            string fullPath = Path.Combine(folder, dwgName);
            if (File.Exists(fullPath)) return fullPath;

            // Tự sinh file DWG chuẩn thư viện 1 lần duy nhất cho 3 loại mới (3P-5D, 3P-4D, FCU) theo bộ quy chuẩn ký hiệu điện vĩnh viễn!
            if (spec != null && (spec.Category == SocketCategory.Industrial3P5W ||
                                 spec.Category == SocketCategory.Industrial3P4W ||
                                 spec.Category == SocketCategory.FcuPower))
            {
                try
                {
                    CreateStandardSocketDwgOnDisk(fullPath, spec);
                    if (File.Exists(fullPath)) return fullPath;
                }
                catch { }
            }

            // Fallback sang file ổ cắm đôi chuẩn trong thư viện
            string fallback = Path.Combine(folder, "NTT-OCam-Doi3Cuc-70x120.dwg");
            return File.Exists(fallback) ? fallback : "";
        }

        private static void CreateStandardSocketDwgOnDisk(string dwgPath, SocketSpec spec)
        {
            Database prevDb = HostApplicationServices.WorkingDatabase;
            using (Database sideDb = new Database(true, true))
            {
                try
                {
                    HostApplicationServices.WorkingDatabase = sideDb;
                    using (Transaction tr = sideDb.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(sideDb.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                        if (spec.Category == SocketCategory.FcuPower)
                        {
                            // Quy chuẩn vĩnh viễn: Khung chữ nhật ghi chữ "FCU" (240x150mm, tâm (0,0)) + 2 vạch công tắc cách ly
                            Polyline rect = new Polyline(4);
                            rect.AddVertexAt(0, new Point2d(-120, -75), 0, 0, 0);
                            rect.AddVertexAt(1, new Point2d(120, -75), 0, 0, 0);
                            rect.AddVertexAt(2, new Point2d(120, 75), 0, 0, 0);
                            rect.AddVertexAt(3, new Point2d(-120, 75), 0, 0, 0);
                            rect.Closed = true;
                            ms.AppendEntity(rect);
                            rect.Layer = "0";
                            tr.AddNewlyCreatedDBObject(rect, true);

                            DBText txt = new DBText();
                            txt.TextString = "FCU";
                            txt.Height = 72.0;
                            txt.Position = new Point3d(-92, -36, 0);
                            ms.AppendEntity(txt);
                            txt.Layer = "0";
                            tr.AddNewlyCreatedDBObject(txt, true);
                        }
                        else
                        {
                            // Quy chuẩn vĩnh viễn: Nửa vòng tròn áp sát mặt tường (Y=0) + vạch ngang tiếp địa + 3 vạch pha + nhãn 5D / 4D
                            bool is5W = (spec.Category == SocketCategory.Industrial3P5W);
                            Line wallBase = new Line(new Point3d(-110, 0, 0), new Point3d(110, 0, 0));
                            ms.AppendEntity(wallBase); wallBase.Layer = "0"; tr.AddNewlyCreatedDBObject(wallBase, true);

                            Arc dome = new Arc(new Point3d(0, 0, 0), 85.0, 0.0, Math.PI);
                            ms.AppendEntity(dome); dome.Layer = "0"; tr.AddNewlyCreatedDBObject(dome, true);

                            // Vạch ngang tiếp địa đỉnh vòm
                            Line peBar = new Line(new Point3d(-65, 85, 0), new Point3d(65, 85, 0));
                            ms.AppendEntity(peBar); peBar.Layer = "0"; tr.AddNewlyCreatedDBObject(peBar, true);

                            // 3 vạch thẳng song song biểu thị ổ cắm 3 pha
                            double[] xs = new double[] { -36.0, 0.0, 36.0 };
                            for (int i = 0; i < xs.Length; i++)
                            {
                                Line pin = new Line(new Point3d(xs[i], 85, 0), new Point3d(xs[i], 155, 0));
                                ms.AppendEntity(pin); pin.Layer = "0"; tr.AddNewlyCreatedDBObject(pin, true);
                            }

                            // Nhãn nhận diện nhanh 3P-5D hoặc 3P-4D
                            DBText tag = new DBText();
                            tag.TextString = is5W ? "3P-5D" : "3P-4D";
                            tag.Height = 52.0;
                            tag.Position = new Point3d(-95, 175, 0);
                            ms.AppendEntity(tag); tag.Layer = "0"; tr.AddNewlyCreatedDBObject(tag, true);
                        }

                        tr.Commit();
                    }
                    sideDb.SaveAs(dwgPath, DwgVersion.Current);
                }
                finally
                {
                    HostApplicationServices.WorkingDatabase = prevDb;
                }
            }
        }

        private static ObjectId EnsureBlockLoaded(Document doc, Database db, string dwgPath, string customBlockName)
        {
            using (DocumentLock dlPre = doc.LockDocument())
            {
                if (!string.IsNullOrEmpty(customBlockName))
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        if (bt.Has(customBlockName))
                        {
                            ObjectId id = bt[customBlockName];
                            tr.Commit();
                            return id;
                        }
                        tr.Commit();
                    }
                }
                if (string.IsNullOrEmpty(dwgPath) || !File.Exists(dwgPath)) return ObjectId.Null;

                string blkName = Path.GetFileNameWithoutExtension(dwgPath);
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    if (bt.Has(blkName))
                    {
                        ObjectId id = bt[blkName];
                        tr.Commit();
                        return id;
                    }
                    tr.Commit();
                }

                try
                {
                    return CadHelper.EnsureBlockFromDwg(db, blkName, dwgPath);
                }
                catch
                {
                    return ObjectId.Null;
                }
            }
        }

        // =========================================================================
        // 4. THU THẬP ĐIỂM BỐ TRÍ THEO 3 CHẾ ĐỘ (CHẤM ĐIỂM / DỌC TƯỜNG / QUÉT PHÒNG)
        // =========================================================================
        public static int ExecutePlaceSocketsInCad(Document doc, SocketDesignParams p)
        {
            if (doc == null || p == null) return 0;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            SocketSpec spec = p.SelectedSocket ?? SocketCatalog.GetSockets()[0];

            List<SocketPlacementPoint> placements = new List<SocketPlacementPoint>();

            if (p.PlacementMode == SocketPlacementMode.PickPoints)
            {
                double curRot = 0.0;
                ed.WriteMessage(string.Format("\n[NTTSOCKET] Chấm điểm đặt '{0}' (EL +{1:0}mm) | [R] Xoay 90° | [U] Hoàn tác | [Enter] Hoàn tất:\n",
                    spec.Name, p.InstallElevMm));
                while (true)
                {
                    PromptPointOptions ppo = new PromptPointOptions(
                        string.Format("\nChọn điểm đặt ổ cắm #{0} (Góc {1:0}°) [R-Xoay90/U-Undo]: ",
                            placements.Count + 1, curRot * 180.0 / Math.PI));
                    ppo.AllowNone = true;
                    ppo.Keywords.Add("R", "R", "R (Xoay 90°)");
                    ppo.Keywords.Add("U", "U", "U (Hoàn tác)");
                    PromptPointResult ppr = ed.GetPoint(ppo);
                    if (ppr.Status == PromptStatus.Keyword)
                    {
                        if (ppr.StringResult.Equals("R", StringComparison.OrdinalIgnoreCase))
                            curRot = (curRot + Math.PI * 0.5) % (Math.PI * 2.0);
                        else if (ppr.StringResult.Equals("U", StringComparison.OrdinalIgnoreCase) && placements.Count > 0)
                        {
                            placements.RemoveAt(placements.Count - 1);
                            ed.WriteMessage(string.Format(" -> Đã bỏ điểm cuối (còn {0} ổ).\n", placements.Count));
                        }
                        continue;
                    }
                    if (ppr.Status != PromptStatus.OK) break;

                    Point3d wcsPt = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                    double autoRot = curRot;
                    if (TryDetectWallAngleNearPoint(doc, db, wcsPt, 350.0, out autoRot))
                        curRot = autoRot;

                    placements.Add(new SocketPlacementPoint { Position = wcsPt, RotationRad = curRot });
                    ed.WriteMessage(string.Format("  + Đã chọn điểm #{0} ({1:0}, {2:0})\n", placements.Count, wcsPt.X, wcsPt.Y));
                }
            }
            else if (p.PlacementMode == SocketPlacementMode.AlongWallSpacing)
            {
                PromptPointOptions p1Opt = new PromptPointOptions("\n[NTTSOCKET] Chọn điểm ĐẦU đoạn tường rải ổ cắm: ");
                PromptPointResult p1Res = ed.GetPoint(p1Opt);
                if (p1Res.Status != PromptStatus.OK) return 0;

                PromptPointOptions p2Opt = new PromptPointOptions("\nChọn điểm CUỐI đoạn tường: ");
                p2Opt.UseBasePoint = true;
                p2Opt.BasePoint = p1Res.Value;
                PromptPointResult p2Res = ed.GetPoint(p2Opt);
                if (p2Res.Status != PromptStatus.OK) return 0;

                Point3d a = p1Res.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                Point3d b = p2Res.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                Vector3d v = b - a;
                double dist = v.Length;
                if (dist < 10.0) return 0;

                double step = Math.Max(600.0, p.WallSpacingMm);
                int cnt = Math.Max(1, (int)Math.Round(dist / step));
                double actualStep = dist / cnt;
                Vector3d u = v.GetNormal();
                double wallRot = Math.Atan2(u.Y, u.X);

                for (int i = 0; i < cnt; i++)
                {
                    Point3d pt = a + u * ((i + 0.5) * actualStep);
                    placements.Add(new SocketPlacementPoint { Position = pt, RotationRad = wallRot });
                }
            }
            else
            {
                // Quét phòng (Polyline / 2 góc chữ nhật) -> nếu chưa quét thì hỏi chọn 2 góc ngay
                if (!p.HasCadRoom)
                {
                    if (!PickRoomRectFromCad(doc, p)) return 0;
                }

                if (spec.Category == SocketCategory.FloorBox || spec.Category == SocketCategory.FcuPower)
                {
                    // Rải lưới M×N âm sàn / FCU với khoảng cách mép a/2
                    int cols = Math.Max(1, p.FloorGridCols);
                    int rows = Math.Max(1, p.FloorGridRows);
                    double dx = p.LengthMm / cols;
                    double dy = p.WidthMm / rows;
                    for (int r = 0; r < rows; r++)
                    {
                        for (int c = 0; c < cols; c++)
                        {
                            int colIdx = (r % 2 == 1) ? (cols - 1 - c) : c;
                            double sx = p.OriginX + (colIdx + 0.5) * dx;
                            double sy = p.OriginY + (r + 0.5) * dy;
                            placements.Add(new SocketPlacementPoint
                            {
                                Position = new Point3d(sx, sy, 0.0),
                                RotationRad = 0.0
                            });
                        }
                    }
                }
                else
                {
                    // Rải đều dọc chu vi tường phòng theo bước WallSpacingMm
                    List<Point2d> poly = (p.PolygonWcs != null && p.PolygonWcs.Count >= 3)
                        ? p.PolygonWcs
                        : new List<Point2d>
                        {
                            new Point2d(p.OriginX, p.OriginY),
                            new Point2d(p.OriginX + p.LengthMm, p.OriginY),
                            new Point2d(p.OriginX + p.LengthMm, p.OriginY + p.WidthMm),
                            new Point2d(p.OriginX, p.OriginY + p.WidthMm)
                        };

                    // Tính diện tích có dấu để xác định chiều quay CW / CCW -> luôn xoay mặt ổ cắm HƯỚNG VÀO TRONG PHÒNG!
                    double signedArea2 = 0.0;
                    for (int i = 0; i < poly.Count; i++)
                    {
                        Point2d pA = poly[i];
                        Point2d pB = poly[(i + 1) % poly.Count];
                        signedArea2 += (pA.X * pB.Y - pB.X * pA.Y);
                    }
                    bool isCcw = (signedArea2 >= 0.0);

                    double step = Math.Max(800.0, p.WallSpacingMm);
                    for (int i = 0; i < poly.Count; i++)
                    {
                        Point2d pA = poly[i];
                        Point2d pB = poly[(i + 1) % poly.Count];
                        double edgeLen = pA.GetDistanceTo(pB);
                        if (edgeLen < step * 0.6) continue;
                        int cnt = Math.Max(1, (int)Math.Floor(edgeLen / step));
                        double seg = edgeLen / cnt;
                        double ux = (pB.X - pA.X) / edgeLen;
                        double uy = (pB.Y - pA.Y) / edgeLen;
                        // Pháp tuyến hướng VÀO TRONG phòng: CCW -> (-uy, ux), CW -> (uy, -ux)
                        // Block ổ cắm chuẩn có chấu nhô theo trục +Y cục bộ -> rot = atan2(inY, inX) - PI/2
                        double inX = isCcw ? -uy : uy;
                        double inY = isCcw ? ux : -ux;
                        double rot = Math.Atan2(inY, inX) - Math.PI * 0.5;
                        for (int k = 0; k < cnt; k++)
                        {
                            double t = (k + 0.5) * seg;
                            placements.Add(new SocketPlacementPoint
                            {
                                Position = new Point3d(pA.X + ux * t, pA.Y + uy * t, 0.0),
                                RotationRad = rot
                            });
                        }
                    }
                }
            }

            if (placements.Count == 0) return 0;

            SocketCalcResult calc = CalculateSocketSystem(p, placements.Count);
            bool isShopMode = (p.LayoutMode == SocketLayoutMode.ShopDrawing);

            // Preload Block DWG 100% từ thư viện (có DocumentLock + CadHelper.EnsureBlockFromDwg chống eSelfReference)
            string dwgPath = EnsureSocketLibraryDwgExists(spec);
            ObjectId blkId = EnsureBlockLoaded(doc, db, dwgPath, p.CustomBlockName);
            if (blkId.IsNull)
            {
                ed.WriteMessage("\n[NTTSOCKET] Không tìm thấy Block Ổ cắm trong thư viện!\n");
                return 0;
            }

            string targetLayer = (spec.Phases == 3) ? LayerSocket3P
                : (spec.Category == SocketCategory.FcuPower ? LayerSocketFcu : LayerSocket);
            short layerCol = (spec.Phases == 3) ? (short)1 : (spec.Category == SocketCategory.FcuPower ? (short)3 : (short)2);

            int maxPerCir = Math.Max(1, p.MaxSocketsPerCircuit > 0 ? p.MaxSocketsPerCircuit : spec.MaxPerCircuit);
            List<List<SocketPlacementPoint>> circuits = new List<List<SocketPlacementPoint>>();
            for (int i = 0; i < placements.Count; i += maxPerCir)
            {
                int take = Math.Min(maxPerCir, placements.Count - i);
                circuits.Add(placements.GetRange(i, take));
            }

            double sc = (p.BlockScale > 0.05) ? p.BlockScale : 1.0;
            string prefix = string.IsNullOrEmpty(p.CircuitPrefix) ? spec.DefaultPrefix : p.CircuitPrefix.Trim();
            int placedCount = 0;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                CadHelper.EnsureLayer(db, tr, LayerSocket, 2);
                CadHelper.EnsureLayer(db, tr, LayerSocket3P, 1);
                CadHelper.EnsureLayer(db, tr, LayerSocketFcu, 3);
                CadHelper.EnsureLayer(db, tr, LayerWire, 4);
                CadHelper.EnsureLayer(db, tr, LayerDim, 3);
                CadHelper.EnsureLayer(db, tr, LayerText, 7);
                CadHelper.EnsureRegApp(db, tr, RegAppSocket);
                CadHelper.EnsureRegApp(db, tr, RegAppMep3DEl);

                ObjectId textStyleId = EnsureArialTextStyle(db, tr);
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                for (int ci = 0; ci < circuits.Count; ci++)
                {
                    List<SocketPlacementPoint> cList = circuits[ci];
                    string cLabel = prefix + (p.StartCircuitIndex + ci).ToString(CultureInfo.InvariantCulture);
                    short wireCol = (short)((ci % 2 == 0) ? 4 : 30);

                    for (int pi = 0; pi < cList.Count; pi++)
                    {
                        SocketPlacementPoint sp = cList[pi];
                        BlockReference br = new BlockReference(sp.Position, blkId);
                        br.Layer = targetLayer;
                        br.ScaleFactors = new Scale3d(sc, sc, sc);
                        br.Rotation = sp.RotationRad;
                        ms.AppendEntity(br);
                        tr.AddNewlyCreatedDBObject(br, true);

                        StampSocketXData(br, spec, p, cLabel, calc);
                        placedCount++;

                        if (p.AddCircuitLabels)
                        {
                            string lbl = string.Format("{0} (+{1:0})", cLabel, p.InstallElevMm);
                            AddText(ms, tr, lbl, new Point3d(sp.Position.X + 160.0, sp.Position.Y + 120.0, 0.0), 125.0, textStyleId);
                        }
                    }

                    // Concept mode: vẽ dây nối giữa các ổ cắm + gạch chéo số dây (/// = 3, //// = 4, ///// = 5)
                    if (p.DrawWiring && !isShopMode && cList.Count >= 2)
                    {
                        for (int pi = 0; pi < cList.Count - 1; pi++)
                        {
                            DrawConceptWireWithTicks(ms, tr, cList[pi].Position, cList[pi + 1].Position,
                                p.WireStyle, wireCol, p.AddWireTicks ? calc.WireCount : 0);
                        }
                    }

                    // Nhãn thông số mạch (dây + ống + CB)
                    if (isShopMode && cList.Count >= 1)
                    {
                        Point3d anchor = (cList.Count >= 2)
                            ? new Point3d((cList[0].Position.X + cList[1].Position.X) * 0.5,
                                          (cList[0].Position.Y + cList[1].Position.Y) * 0.5 + 220.0, 0.0)
                            : new Point3d(cList[0].Position.X + 180.0, cList[0].Position.Y + 260.0, 0.0);
                        string specTxt = string.Format("{0}: {1} — {2} ({3})",
                            cLabel, calc.WireSpecText, calc.ConduitSpecText, calc.ProtectionText);
                        AddText(ms, tr, specTxt, anchor, 125.0, textStyleId);
                    }
                }

                // Auto DIM định vị khoảng cách giữa các ổ cắm liên tiếp (Chế độ Shop)
                if (isShopMode && p.AddShopDimensions && placements.Count >= 2)
                {
                    DrawSocketAutoDimensions(db, tr, ms, placements, textStyleId);
                }

                tr.Commit();
            }

            // 5. CHẾ ĐỘ SHOP Ổ CẮM: Đi ống cứng theo Spec Ống + Box + Ống đứng lên/xuống ổ cắm (0 va chạm 3D!)
            if (isShopMode && p.DrawWiring && circuits.Count > 0)
            {
                double conduitElMm = calc.EffectiveConduitElMm;
                ConduitParams activeSpec = ConduitService.PeekActiveParams();
                if (activeSpec != null)
                {
                    activeSpec.ElevationText = FormatElMm(conduitElMm);
                }
                ConduitParams shopCond = (activeSpec != null) ? activeSpec.Clone() : new ConduitParams();
                shopCond.Kind = ConduitKind.Rigid;
                shopCond.DiameterMm = calc.ConduitDiameterMm;
                shopCond.ElevationText = FormatElMm(conduitElMm);
                shopCond.JunctionMode = ConduitJunctionMode.ElbowAndTee;
                shopCond.AddAnnotations = false;

                bool underFloor = calc.EffectiveUnderFloor;
                string condElTxt = FormatElMm(conduitElMm);
                // Dừng ống đứng vừa chạm đáy/đỉnh hộp ổ cắm (±65mm) -> 0 va chạm đỏ trong BIM 3D Studio!
                double halfH = Math.Max(35.0, spec.HeightMm * 0.5 + 10.0);
                double targetEdgeElMm = underFloor
                    ? Math.Max(conduitElMm + 20.0, p.InstallElevMm - halfH)
                    : Math.Min(conduitElMm - 20.0, p.InstallElevMm + halfH);
                double dzMm = Math.Abs(conduitElMm - targetEdgeElMm);
                string sockElTxt = FormatElMm(targetEdgeElMm);
                int normD = ConduitParams.NormalizeDiameterForMaterial(shopCond.DiameterMm, shopCond.Material);
                double boxTrimMm = Math.Max(32.5, 1.32 * normD) + 0.85 * normD;

                for (int ci = 0; ci < circuits.Count; ci++)
                {
                    List<SocketPlacementPoint> cList = circuits[ci];
                    if (cList.Count == 0) continue;

                    List<Point3d> routePts = new List<Point3d>();
                    List<bool> isSocketNode = new List<bool>();
                    for (int pi = 0; pi < cList.Count; pi++)
                    {
                        Point3d cur = cList[pi].Position;
                        if (pi > 0)
                        {
                            Point3d prev = routePts[routePts.Count - 1];
                            if (Math.Abs(prev.X - cur.X) > 20.0 && Math.Abs(prev.Y - cur.Y) > 20.0)
                            {
                                // Bám sát góc tường phòng theo phương tiếp tuyến của ổ cắm trước đó!
                                double prevRot = cList[pi - 1].RotationRad;
                                bool prevWallHoriz = Math.Abs(Math.Cos(prevRot)) >= 0.5;
                                Point3d cornerPt = prevWallHoriz
                                    ? new Point3d(cur.X, prev.Y, 0.0)
                                    : new Point3d(prev.X, cur.Y, 0.0);
                                routePts.Add(cornerPt);
                                isSocketNode.Add(false);
                            }
                        }
                        routePts.Add(cur);
                        isSocketNode.Add(true);
                    }

                    // 5a. Chèn ĐÚNG 1 Hộp chia ngả V240/Thép tại MỖI Ổ CẮM (1 ngả / 2 ngả thẳng / 2L góc 90°, khóa 0/90/180/270°)
                    for (int k = 0; k < routePts.Count; k++)
                    {
                        if (!isSocketNode[k]) continue;
                        Point3d spPt = routePts[k];
                        int mask = 0;
                        if (k > 0)
                        {
                            Vector3d vPrev = routePts[k - 1] - spPt;
                            if (vPrev.Length > 1.0) mask |= GetOrthoMaskBit(vPrev);
                        }
                        if (k < routePts.Count - 1)
                        {
                            Vector3d vNext = routePts[k + 1] - spPt;
                            if (vNext.Length > 1.0) mask |= GetOrthoMaskBit(vNext);
                        }
                        if (mask == 0) mask = 1;

                        string boxVar;
                        double boxRot;
                        ResolveBoxVariantAndRot(mask, out boxVar, out boxRot);
                        try
                        {
                            ConduitService.InsertRoundJunctionBoxAtPoint(doc, spPt, boxVar, boxRot, shopCond);
                        }
                        catch { }
                    }

                    // 5b. Tách tuyến ống thành từng đoạn giữa các Hộp Box & CẮT LÙI ĐÚNG CỔ BOX (boxTrimMm)
                    int segStart = 0;
                    for (int k = 1; k < routePts.Count; k++)
                    {
                        bool endHere = isSocketNode[k] || (k == routePts.Count - 1);
                        if (!endHere) continue;

                        List<Point3d> subPts = new List<Point3d>();
                        for (int j = segStart; j <= k; j++) subPts.Add(routePts[j]);

                        if (isSocketNode[segStart] && subPts.Count >= 2)
                        {
                            Vector3d v0 = subPts[1] - subPts[0];
                            if (v0.Length > boxTrimMm * 1.2 + 20.0) subPts[0] = subPts[0] + v0.GetNormal() * boxTrimMm;
                            else if (subPts.Count == 2) subPts.Clear();
                        }
                        if (isSocketNode[k] && subPts.Count >= 2)
                        {
                            int lastI = subPts.Count - 1;
                            Vector3d v1 = subPts[lastI] - subPts[lastI - 1];
                            if (v1.Length > boxTrimMm * 1.2 + 20.0) subPts[lastI] = subPts[lastI] - v1.GetNormal() * boxTrimMm;
                            else if (subPts.Count == 2) subPts.Clear();
                        }

                        if (subPts.Count >= 2)
                        {
                            try
                            {
                                ConduitService.DrawConduitAlongPoints(doc, subPts, shopCond, null, true, true);
                            }
                            catch { }
                        }
                        segStart = k;
                    }

                    // 5c. Tại mỗi ổ cắm: chèn ống đứng bẻ cua 90° từ mặt phẳng ống (sàn/trần) lên/xuống ổ cắm
                    if (dzMm >= 50.0)
                    {
                        for (int pi = 0; pi < cList.Count; pi++)
                        {
                            Vector3d refDir = new Vector3d(Math.Cos(cList[pi].RotationRad), Math.Sin(cList[pi].RotationRad), 0.0);
                            if (refDir.Length < 0.1) refDir = Vector3d.XAxis;
                            try
                            {
                                ConduitService.InsertElevationDropSymbol(doc, cList[pi].Position, refDir, shopCond,
                                    condElTxt, sockElTxt, dzMm, underFloor);
                            }
                            catch { }
                        }
                    }
                }
            }

            ed.WriteMessage(string.Format(
                "\n[NTTSOCKET | {0}] Đã bố trí {1} ổ '{2}' (EL +{3:0}mm) | {4} mạch | {5} — {6} — {7}!\n",
                isShopMode ? "SHOP Ổ CẮM" : "CONCEPT", placedCount, spec.Name, p.InstallElevMm,
                calc.CircuitCount, calc.WireSpecText, calc.ConduitSpecText, calc.ProtectionText));
            return placedCount;
        }

        private static int GetOrthoMaskBit(Vector3d v)
        {
            if (Math.Abs(v.X) >= Math.Abs(v.Y)) return (v.X >= 0.0) ? 1 : 4;
            return (v.Y >= 0.0) ? 2 : 8;
        }

        private static void ResolveBoxVariantAndRot(int mask, out string variant, out double rotRad)
        {
            variant = "1";
            rotRad = 0.0;
            int m4 = mask & 0xF;
            int cnt = 0;
            for (int k = 0; k < 4; k++) if ((m4 & (1 << k)) != 0) cnt++;
            if (cnt <= 1)
            {
                variant = "1";
                for (int k = 0; k < 4; k++) if ((m4 & (1 << k)) != 0) { rotRad = k * (Math.PI * 0.5); return; }
                return;
            }
            if (cnt == 2)
            {
                if (m4 == 0x5) { variant = "2"; rotRad = 0.0; return; }
                if (m4 == 0xA) { variant = "2"; rotRad = Math.PI * 0.5; return; }
                for (int k = 0; k < 4; k++)
                {
                    int next = (k + 1) % 4;
                    if ((m4 & (1 << k)) != 0 && (m4 & (1 << next)) != 0) { variant = "2L"; rotRad = k * (Math.PI * 0.5); return; }
                }
            }
            if (cnt == 3)
            {
                for (int miss = 0; miss < 4; miss++)
                    if ((m4 & (1 << miss)) == 0) { variant = "3"; rotRad = ((miss + 1) % 4) * (Math.PI * 0.5); return; }
            }
            variant = "4";
            rotRad = 0.0;
        }

        // =========================================================================
        // 5. NỐI DÂY Ổ CẮM NHANH (NTTSOCKETWIRE) — KÈM GẠCH CHÉO SỐ DÂY ///
        // =========================================================================
        public static void ExecuteQuickWireSockets(Document doc)
        {
            if (doc == null) return;
            Editor ed = doc.Editor;
            Database db = doc.Database;

            PromptSelectionOptions pso = new PromptSelectionOptions();
            pso.MessageForAdding = "\n[NTTSOCKETWIRE] Chọn các Block Ổ cắm cần nối dây mạch nhanh: ";
            SelectionFilter flt = new SelectionFilter(new TypedValue[] { new TypedValue((int)DxfCode.Start, "INSERT") });
            PromptSelectionResult psr = ed.GetSelection(pso, flt);
            if (psr.Status != PromptStatus.OK || psr.Value.Count < 2) return;

            List<Point3d> pts = new List<Point3d>();
            int wireCnt = 3;
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                CadHelper.EnsureLayer(db, tr, LayerWire, 4);
                foreach (SelectedObject so in psr.Value)
                {
                    if (so == null) continue;
                    BlockReference br = tr.GetObject(so.ObjectId, OpenMode.ForRead) as BlockReference;
                    if (br == null) continue;
                    pts.Add(br.Position);
                    string bn = CadHelper.GetEffectiveBlockName(br, tr).ToUpperInvariant();
                    if (bn.Contains("3P5")) wireCnt = 5;
                    else if (bn.Contains("3P4")) wireCnt = 4;
                }

                // Sắp xếp đường đi ngắn nhất kiểu Nearest-Neighbor
                List<Point3d> ordered = new List<Point3d>();
                if (pts.Count > 0)
                {
                    pts.Sort(delegate(Point3d a, Point3d b)
                    {
                        int cmp = a.X.CompareTo(b.X);
                        return cmp != 0 ? cmp : a.Y.CompareTo(b.Y);
                    });
                    ordered.Add(pts[0]);
                    pts.RemoveAt(0);
                    while (pts.Count > 0)
                    {
                        Point3d last = ordered[ordered.Count - 1];
                        int bestIdx = 0;
                        double bestD = double.MaxValue;
                        for (int i = 0; i < pts.Count; i++)
                        {
                            double d = last.DistanceTo(pts[i]);
                            if (d < bestD) { bestD = d; bestIdx = i; }
                        }
                        ordered.Add(pts[bestIdx]);
                        pts.RemoveAt(bestIdx);
                    }
                }

                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                for (int i = 0; i < ordered.Count - 1; i++)
                {
                    DrawConceptWireWithTicks(ms, tr, ordered[i], ordered[i + 1], SocketWireStyle.CurvedArc, 4, wireCnt);
                }
                tr.Commit();
            }
            ed.WriteMessage(string.Format("\n[NTTSOCKETWIRE] Đã nối dây {0} ổ cắm ({1} gạch chéo dây) trên layer {2}!\n",
                psr.Value.Count, wireCnt, LayerWire));
        }

        // =========================================================================
        // 6. XUẤT BẢNG THỐNG KÊ Ổ CẮM (AcDb Table — NTTSOCKETBOQ)
        // =========================================================================
        private class SocketBoqRow
        {
            public string Code;
            public string Name;
            public string PhaseRating;
            public string ElevText;
            public int Count;
            public double TotalW;
            public string WireCb;
        }

        public static void ExecuteExportSocketBoqTable(Document doc)
        {
            if (doc == null) return;
            Editor ed = doc.Editor;
            Database db = doc.Database;

            Dictionary<string, SocketBoqRow> groups = new Dictionary<string, SocketBoqRow>(StringComparer.OrdinalIgnoreCase);
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId oid in ms)
                {
                    BlockReference br = tr.GetObject(oid, OpenMode.ForRead) as BlockReference;
                    if (br == null) continue;
                    string bName = CadHelper.GetEffectiveBlockName(br, tr);
                    string bUp = (bName ?? "").ToUpperInvariant();
                    string layUp = (br.Layer ?? "").ToUpperInvariant();

                    ResultBuffer rb = br.GetXDataForApplication(RegAppSocket);
                    if (rb == null && !layUp.StartsWith("NTT_ELEC_SOCKET") && !bUp.Contains("OCAM") && !bUp.Contains("OMANG"))
                        continue;

                    string code = bName, name = bName, phase = "1P 16A", elTxt = "+300mm", wireCb = "2×2.5+E2.5 / RCBO 20A";
                    double unitW = 300.0;
                    if (rb != null)
                    {
                        foreach (TypedValue tv in rb)
                        {
                            if (tv.TypeCode == (int)DxfCode.ExtendedDataRegAppName) continue;
                            string s = tv.Value as string;
                            if (string.IsNullOrEmpty(s)) continue;
                            foreach (string part in s.Split('|'))
                            {
                                if (part.StartsWith("CODE=")) code = part.Substring(5);
                                else if (part.StartsWith("NAME=")) name = part.Substring(5);
                                else if (part.StartsWith("PH=")) phase = part.Substring(3);
                                else if (part.StartsWith("EL=")) elTxt = part.Substring(3);
                                else if (part.StartsWith("W=")) double.TryParse(part.Substring(2), NumberStyles.Any, CultureInfo.InvariantCulture, out unitW);
                                else if (part.StartsWith("CB=")) wireCb = part.Substring(3);
                            }
                        }
                    }

                    string key = code + "|" + elTxt + "|" + phase;
                    SocketBoqRow row;
                    if (!groups.TryGetValue(key, out row))
                    {
                        row = new SocketBoqRow { Code = code, Name = name, PhaseRating = phase, ElevText = elTxt, WireCb = wireCb };
                        groups[key] = row;
                    }
                    row.Count++;
                    row.TotalW += unitW;
                }
            }

            if (groups.Count == 0)
            {
                ed.WriteMessage("\n[NTTSOCKETBOQ] Không tìm thấy ổ cắm nào trong bản vẽ!\n");
                return;
            }

            PromptPointResult ppr = ed.GetPoint("\n[NTTSOCKETBOQ] Chọn điểm chèn Bảng Thống Kê Ổ Cắm: ");
            if (ppr.Status != PromptStatus.OK) return;
            Point3d insPt = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);

            List<SocketBoqRow> rows = groups.Values.OrderBy(r => r.Code).ToList();
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                CadHelper.EnsureLayer(db, tr, LayerText, 7);
                ObjectId tsId = EnsureArialTextStyle(db, tr);
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                Table tbl = new Table();
                tbl.SetDatabaseDefaults(db);
                tbl.TableStyle = db.Tablestyle;
                tbl.Position = insPt;
                tbl.Layer = LayerText;
                tbl.SetSize(rows.Count + 3, 7);
                tbl.SetRowHeight(420.0);
                tbl.Rows[0].Height = 560.0;
                double[] widths = new double[] { 650, 1500, 3400, 1400, 1100, 1000, 2600 };
                for (int c = 0; c < widths.Length; c++) tbl.Columns[c].Width = widths[c];

                tbl.Cells[0, 0].TextString = "BẢNG THỐNG KÊ HỆ THỐNG Ổ CẮM (TCVN 7447 / IEC 60364)";
                tbl.Cells[0, 0].TextHeight = 200.0;
                tbl.Cells[0, 0].TextStyleId = tsId;

                string[] headers = new string[] { "STT", "Mã hiệu", "Chủng loại Ổ cắm", "Pha / Dòng", "Cao độ EL", "SL (Bộ)", "Dây dẫn & Bảo vệ" };
                for (int c = 0; c < headers.Length; c++)
                {
                    tbl.Cells[1, c].TextString = headers[c];
                    tbl.Cells[1, c].TextHeight = 140.0;
                    tbl.Cells[1, c].TextStyleId = tsId;
                    tbl.Cells[1, c].Alignment = CellAlignment.MiddleCenter;
                }

                int totalCnt = 0;
                double totalW = 0.0;
                for (int i = 0; i < rows.Count; i++)
                {
                    SocketBoqRow r = rows[i];
                    int rowIdx = i + 2;
                    string[] vals = new string[]
                    {
                        (i + 1).ToString(CultureInfo.InvariantCulture),
                        r.Code, r.Name, r.PhaseRating, r.ElevText,
                        r.Count.ToString(CultureInfo.InvariantCulture), r.WireCb
                    };
                    for (int c = 0; c < vals.Length; c++)
                    {
                        tbl.Cells[rowIdx, c].TextString = vals[c];
                        tbl.Cells[rowIdx, c].TextHeight = 125.0;
                        tbl.Cells[rowIdx, c].TextStyleId = tsId;
                        tbl.Cells[rowIdx, c].Alignment = (c == 2 || c == 6) ? CellAlignment.MiddleLeft : CellAlignment.MiddleCenter;
                    }
                    totalCnt += r.Count;
                    totalW += r.TotalW;
                }

                int sumRow = rows.Count + 2;
                tbl.Cells[sumRow, 0].TextString = "TỔNG";
                tbl.Cells[sumRow, 2].TextString = string.Format("Tổng công suất quy đổi: {0:0.00} kW", totalW / 1000.0);
                tbl.Cells[sumRow, 5].TextString = totalCnt.ToString(CultureInfo.InvariantCulture);
                for (int c = 0; c < 7; c++)
                {
                    tbl.Cells[sumRow, c].TextHeight = 140.0;
                    tbl.Cells[sumRow, c].TextStyleId = tsId;
                    tbl.Cells[sumRow, c].Alignment = CellAlignment.MiddleCenter;
                }

                tbl.GenerateLayout();
                ms.AppendEntity(tbl);
                tr.AddNewlyCreatedDBObject(tbl, true);
                tr.Commit();
            }
            ed.WriteMessage(string.Format("\n[NTTSOCKETBOQ] Đã xuất bảng thống kê {0} chủng loại ổ cắm!\n", rows.Count));
        }

        // =========================================================================
        // 7. ĐẨY TẢI Ổ CẮM SANG TỦ ĐIỆN SLD (PanelStorageService)
        // =========================================================================
        public static string PushSocketCircuitsToSld(SocketDesignParams p, SocketCalcResult calc)
        {
            if (p == null || calc == null) return "Chưa có dữ liệu tính toán ổ cắm.";
            SocketSpec spec = p.SelectedSocket ?? SocketCatalog.GetSockets()[0];
            if (spec.Phases == 0) return "Ổ điện nhẹ (LAN/TV) không cấp nguồn từ tủ điện SLD.";

            try
            {
                List<ElectricalPanel> panels = PanelStorageService.GetAllPanels();
                ElectricalPanel target = (panels != null && panels.Count > 0) ? panels[0] : ElectricalCalculator.CreateDefaultHvacPanel();
                if (target.Loads == null) target.Loads = new List<ElectricalLoad>();

                string prefix = string.IsNullOrEmpty(p.CircuitPrefix) ? spec.DefaultPrefix : p.CircuitPrefix.Trim();
                double perCirKw = Math.Max(0.2, Math.Round((calc.TotalPowerW / Math.Max(1, calc.CircuitCount)) / 1000.0, 2));

                for (int ci = 0; ci < calc.CircuitCount; ci++)
                {
                    string cCode = prefix + (p.StartCircuitIndex + ci).ToString(CultureInfo.InvariantCulture);
                    target.Loads.Add(new ElectricalLoad
                    {
                        LoadName = string.Format("{0} — {1} ({2}) [{3}]", cCode, spec.Name, p.RoomName, calc.ConduitSpecText),
                        LoadType = (spec.Category == SocketCategory.FcuPower) ? "Điều hòa" : "Ổ cắm",
                        Phase = calc.IsThreePhase ? PhaseType.ThreePhase : PhaseType.SinglePhase,
                        PowerKW = perCirKw
                    });
                }

                PanelStorageService.AddOrUpdatePanel(target);
                return string.Format("Đã đẩy {0} mạch ({1}, {2:0.00} kW/mạch, {3}) vào Tủ điện '{4}'!",
                    calc.CircuitCount, calc.ProtectionText, perCirKw, calc.WireSpecText, target.PanelName);
            }
            catch (Exception ex)
            {
                return "Lỗi đẩy tải sang Tủ điện SLD: " + ex.Message;
            }
        }

        // =========================================================================
        // 8. HELPERS HÌNH HỌC, XDATA, GẠCH CHÉO SỐ DÂY & AUTO DIM
        // =========================================================================
        private static bool TryDetectWallAngleNearPoint(Document doc, Database db, Point3d pt, double tolMm, out double angleRad)
        {
            angleRad = 0.0;
            double bestDist = tolMm;
            bool found = false;
            try
            {
                using (DocumentLock dl = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    int scanned = 0;
                    foreach (ObjectId oid in ms)
                    {
                        if (scanned++ > 2500) break;
                        Entity ent = tr.GetObject(oid, OpenMode.ForRead) as Entity;
                        if (ent == null) continue;
                        Curve cv = ent as Curve;
                        if (cv == null || cv is Circle || cv is Arc) continue;
                        try
                        {
                            Point3d cl = cv.GetClosestPointTo(pt, false);
                            double d = cl.DistanceTo(pt);
                            if (d < bestDist)
                            {
                                double param = cv.GetParameterAtPoint(cl);
                                Vector3d tan = cv.GetFirstDerivative(param);
                                if (tan.Length > 1e-4)
                                {
                                    bestDist = d;
                                    angleRad = Math.Atan2(tan.Y, tan.X);
                                    found = true;
                                }
                            }
                        }
                        catch { }
                    }
                    tr.Commit();
                }
            }
            catch { }
            return found;
        }

        private static void StampSocketXData(Entity ent, SocketSpec spec, SocketDesignParams p, string circuit, SocketCalcResult calc)
        {
            try
            {
                string phTxt = (spec.Phases == 0) ? "ELV" : string.Format("{0}P-{1}D {2}A", spec.Phases, spec.WireCount,
                    p.CustomRatedCurrentA > 0 ? p.CustomRatedCurrentA : spec.RatedCurrentA);
                string payload = string.Format(CultureInfo.InvariantCulture,
                    "CODE={0}|NAME={1}|CAT={2}|PH={3}|EL={4}|W={5:0.##}|CIR={6}|FW={7:0}|FD={8:0}|FH={9:0}|CB={10}",
                    spec.Code, spec.Name, spec.Category.ToString(), phTxt, FormatElMm(p.InstallElevMm),
                    spec.UnitPowerW, circuit, spec.WidthMm, spec.DepthMm, spec.HeightMm,
                    calc.WireSpecText + " / " + calc.ProtectionText);

                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppSocket),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    ent.XData = rb;
                }
                using (ResultBuffer rbEl = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppMep3DEl),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, "EL=" + FormatElMm(p.InstallElevMm))))
                {
                    ent.XData = rbEl;
                }
            }
            catch { }
        }

        private static void DrawConceptWireWithTicks(BlockTableRecord ms, Transaction tr, Point3d a, Point3d b,
            SocketWireStyle style, short colorIdx, int wireCount)
        {
            double dist = a.DistanceTo(b);
            if (dist < 10.0) return;

            Point3d midPt;
            Vector3d tangent;
            if (style == SocketWireStyle.CurvedArc)
            {
                Polyline pl = new Polyline(2);
                pl.AddVertexAt(0, new Point2d(a.X, a.Y), 0.18, 0, 0);
                pl.AddVertexAt(1, new Point2d(b.X, b.Y), 0.0, 0, 0);
                pl.Layer = LayerWire;
                pl.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIdx);
                ms.AppendEntity(pl);
                tr.AddNewlyCreatedDBObject(pl, true);
                Vector3d v = (b - a).GetNormal();
                Vector3d n = new Vector3d(-v.Y, v.X, 0.0);
                midPt = new Point3d((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5, 0.0) - n * (dist * 0.09);
                tangent = v;
            }
            else
            {
                Polyline pl = new Polyline(3);
                pl.AddVertexAt(0, new Point2d(a.X, a.Y), 0, 0, 0);
                pl.AddVertexAt(1, new Point2d(b.X, a.Y), 0, 0, 0);
                pl.AddVertexAt(2, new Point2d(b.X, b.Y), 0, 0, 0);
                pl.Layer = LayerWire;
                pl.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIdx);
                ms.AppendEntity(pl);
                tr.AddNewlyCreatedDBObject(pl, true);
                midPt = new Point3d((a.X + b.X) * 0.5, a.Y, 0.0);
                tangent = (b.X >= a.X) ? Vector3d.XAxis : -Vector3d.XAxis;
            }

            // Quy chuẩn vĩnh viễn: Gạch chéo số dây (/// = 3 dây, //// = 4 dây, ///// = 5 dây)
            if (wireCount >= 2 && dist >= 400.0)
            {
                Vector3d n = new Vector3d(-tangent.Y, tangent.X, 0.0);
                Vector3d slashDir = (n + tangent * 0.55).GetNormal();
                double spacing = 36.0;
                double halfLen = 58.0;
                double startOff = -0.5 * (wireCount - 1) * spacing;
                for (int k = 0; k < wireCount; k++)
                {
                    Point3d c = midPt + tangent * (startOff + k * spacing);
                    Line tk = new Line(c - slashDir * halfLen, c + slashDir * halfLen);
                    tk.Layer = LayerWire;
                    tk.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIdx);
                    ms.AppendEntity(tk);
                    tr.AddNewlyCreatedDBObject(tk, true);
                }
            }
        }

        private static void DrawSocketAutoDimensions(Database db, Transaction tr, BlockTableRecord ms,
            List<SocketPlacementPoint> pts, ObjectId textStyleId)
        {
            ObjectId dimStyleId = EnsureSocketDimStyle(db, tr, textStyleId, 50.0);
            for (int i = 0; i < pts.Count - 1; i++)
            {
                Point3d a = pts[i].Position;
                Point3d b = pts[i + 1].Position;
                double d = a.DistanceTo(b);
                if (d < 250.0) continue;
                bool isHoriz = Math.Abs(b.X - a.X) >= Math.Abs(b.Y - a.Y);
                if (isHoriz && Math.Abs(b.Y - a.Y) < 120.0)
                {
                    RotatedDimension dim = new RotatedDimension(0.0, a, b, new Point3d((a.X + b.X) * 0.5, a.Y + 380.0, 0.0), "", dimStyleId);
                    dim.Layer = LayerDim;
                    ms.AppendEntity(dim);
                    tr.AddNewlyCreatedDBObject(dim, true);
                }
                else if (!isHoriz && Math.Abs(b.X - a.X) < 120.0)
                {
                    RotatedDimension dim = new RotatedDimension(Math.PI * 0.5, a, b, new Point3d(a.X - 380.0, (a.Y + b.Y) * 0.5, 0.0), "", dimStyleId);
                    dim.Layer = LayerDim;
                    ms.AppendEntity(dim);
                    tr.AddNewlyCreatedDBObject(dim, true);
                }
            }
        }

        private static ObjectId EnsureSocketDimStyle(Database db, Transaction tr, ObjectId textStyleId, double scaleRatio)
        {
            string dsName = string.Format("NTT_LIGHT_DIM_{0:0}", scaleRatio);
            DimStyleTable dst = (DimStyleTable)tr.GetObject(db.DimStyleTableId, OpenMode.ForRead);
            if (dst.Has(dsName)) return dst[dsName];

            dst.UpgradeOpen();
            DimStyleTableRecord dsr = new DimStyleTableRecord();
            dsr.Name = dsName;
            dsr.Dimscale = scaleRatio;
            dsr.Dimtxt = 2.5;
            dsr.Dimasz = 1.5;
            dsr.Dimtsz = 1.2;
            dsr.Dimexe = 1.5;
            dsr.Dimexo = 1.0;
            dsr.Dimgap = 0.8;
            dsr.Dimdec = 0;
            dsr.Dimzin = 8;
            dsr.Dimtad = 1;
            dsr.Dimtih = false;
            dsr.Dimtoh = false;
            dsr.Dimclrd = Color.FromColorIndex(ColorMethod.ByAci, 3);
            dsr.Dimclre = Color.FromColorIndex(ColorMethod.ByAci, 3);
            dsr.Dimclrt = Color.FromColorIndex(ColorMethod.ByAci, 7);
            if (!textStyleId.IsNull) dsr.Dimtxsty = textStyleId;
            ObjectId id = dst.Add(dsr);
            tr.AddNewlyCreatedDBObject(dsr, true);
            return id;
        }

        private static void AddText(BlockTableRecord ms, Transaction tr, string text, Point3d pos, double height, ObjectId textStyleId)
        {
            DBText t = new DBText();
            t.TextString = text;
            t.Position = pos;
            t.Height = height;
            t.Layer = LayerText;
            if (!textStyleId.IsNull) t.TextStyleId = textStyleId;
            ms.AppendEntity(t);
            tr.AddNewlyCreatedDBObject(t, true);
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
            ObjectId id = tst.Add(tstr);
            tr.AddNewlyCreatedDBObject(tstr, true);
            return id;
        }

        private static string FormatElMm(double elMm)
        {
            return (elMm >= 0) ? string.Format("+{0:0}mm", elMm) : string.Format("{0:0}mm", elMm);
        }
    }
}
