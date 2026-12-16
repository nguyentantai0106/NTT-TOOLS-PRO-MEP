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

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Động cơ Auto DIM thông minh cho các hệ MEP (Cây Tiện Ích):
    /// 1) ADIM      — Cắt quét ngang (Fence Chain DIM)
    /// 2) ADIMTB    — Chuỗi Thiết Bị (Đèn / Đầu phun / Miệng gió / Ổ cắm)
    /// 3) ADIMMEP   — Định vị Tuyến MEP Song Song + Trục lưới / Tường chuẩn
    /// 4) ADIMALIGN — Gióng thẳng hàng chân DIM & chống đè chữ (Anti-Overlap)
    /// </summary>
    public static class AutoDimService
    {
        public const string OptionsSlot = "NTT_AUTODIM_OPTIONS_V1";
        public const string DefaultDimLayer = "MEP_DIM";

        private static AutoDimOptions _activeOptions = new AutoDimOptions();

        public static AutoDimOptions GetCurrentOptions()
        {
            try
            {
                string raw = AppDomain.CurrentDomain.GetData(OptionsSlot) as string;
                if (!string.IsNullOrEmpty(raw))
                {
                    string[] p = raw.Split('|');
                    if (p.Length >= 6)
                    {
                        AutoDimOptions o = new AutoDimOptions();
                        o.DimStyleName = p[0] ?? "";
                        int sc;
                        o.ScaleRatio = (int.TryParse(p[1], out sc) && sc > 0) ? sc : 100;
                        int mm;
                        o.MeasureMode = (int.TryParse(p[2], out mm) && mm == 1) ? AutoDimMeasureMode.Edge : AutoDimMeasureMode.Centerline;
                        o.AddOverallDim = (p[3] == "1");
                        o.AntiOverlap = (p[4] == "1");
                        o.LayerName = string.IsNullOrWhiteSpace(p[5]) ? DefaultDimLayer : p[5];
                        _activeOptions = o;
                        return o.Clone();
                    }
                }
            }
            catch { }
            return (_activeOptions ?? new AutoDimOptions()).Clone();
        }

        public static void SaveCurrentOptions(AutoDimOptions opts)
        {
            if (opts == null) return;
            _activeOptions = opts.Clone();
            try
            {
                string packed = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}|{1}|{2}|{3}|{4}|{5}",
                    _activeOptions.DimStyleName ?? "",
                    _activeOptions.ScaleRatio,
                    (int)_activeOptions.MeasureMode,
                    _activeOptions.AddOverallDim ? "1" : "0",
                    _activeOptions.AntiOverlap ? "1" : "0",
                    _activeOptions.LayerName ?? DefaultDimLayer);
                AppDomain.CurrentDomain.SetData(OptionsSlot, packed);
            }
            catch { }
        }

        public static List<string> GetAvailableDimStyles(Document doc)
        {
            List<string> result = new List<string>();
            if (doc == null || doc.Database == null) return result;
            try
            {
                using (DocumentLock dl = doc.LockDocument())
                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    DimStyleTable dst = (DimStyleTable)tr.GetObject(doc.Database.DimStyleTableId, OpenMode.ForRead);
                    foreach (ObjectId id in dst)
                    {
                        if (!id.IsValid || id.IsErased) continue;
                        DimStyleTableRecord dsr = tr.GetObject(id, OpenMode.ForRead) as DimStyleTableRecord;
                        if (dsr != null && !string.IsNullOrWhiteSpace(dsr.Name) && !dsr.Name.Contains("$"))
                            result.Add(dsr.Name);
                    }
                    tr.Commit();
                }
            }
            catch { }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        /// <summary>
        /// Tạo hoặc cập nhật DimStyle chuẩn NTT theo tỷ lệ bản vẽ (VD: NTT_DIM_50, NTT_DIM_100, NTT_DIM_200).
        /// </summary>
        public static string EnsureNttDimStyle(Document doc, int scaleRatio)
        {
            if (doc == null || doc.Database == null) return "";
            if (scaleRatio <= 0) scaleRatio = 100;
            string styleName = "NTT_DIM_" + scaleRatio.ToString(CultureInfo.InvariantCulture);

            Database db = doc.Database;
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                DimStyleTable dst = (DimStyleTable)tr.GetObject(db.DimStyleTableId, OpenMode.ForRead);
                DimStyleTableRecord dsr;
                ObjectId styleId;
                if (dst.Has(styleName))
                {
                    styleId = dst[styleName];
                    dsr = (DimStyleTableRecord)tr.GetObject(styleId, OpenMode.ForWrite);
                }
                else
                {
                    dst.UpgradeOpen();
                    dsr = new DimStyleTableRecord();
                    dsr.Name = styleName;
                    styleId = dst.Add(dsr);
                    tr.AddNewlyCreatedDBObject(dsr, true);
                }

                // Thiết lập chuẩn kỹ thuật MEP (Architectural Tick, chữ 2.5mm giấy in, làm tròn mm)
                dsr.Dimscale = scaleRatio;
                dsr.Dimtxt = 2.5;
                dsr.Dimasz = 1.5;
                dsr.Dimtsz = 1.2; // Gạch chéo kỹ thuật (Architectural tick)
                dsr.Dimexe = 1.5;
                dsr.Dimexo = 1.0;
                dsr.Dimdli = 7.5;
                dsr.Dimgap = 0.8;
                dsr.Dimdec = 0;
                dsr.Dimzin = 8;
                dsr.Dimtad = 1;
                dsr.Dimtih = false;
                dsr.Dimtoh = false;
                dsr.Dimtix = false;
                dsr.Dimtofl = true;
                dsr.Dimclrd = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                dsr.Dimclre = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                dsr.Dimclrt = Color.FromColorIndex(ColorMethod.ByLayer, 256);

                try
                {
                    db.Dimstyle = styleId;
                    db.SetDimstyleData(dsr);
                }
                catch { }

                tr.Commit();
            }
            return styleName;
        }

        private static void EnsureAutoDimLayer(Database db, Transaction tr, string layerName)
        {
            if (string.IsNullOrWhiteSpace(layerName)) layerName = DefaultDimLayer;
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (!lt.Has(layerName))
            {
                lt.UpgradeOpen();
                LayerTableRecord ltr = new LayerTableRecord();
                ltr.Name = layerName;
                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, 4); // Cyan chuẩn DIM MEP
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
        }

        private static ObjectId ResolveDimStyleId(Database db, Transaction tr, AutoDimOptions opts, out double effTextHeight)
        {
            effTextHeight = 2.5 * (opts != null && opts.ScaleRatio > 0 ? opts.ScaleRatio : 100);
            ObjectId styleId = db.Dimstyle;
            DimStyleTable dst = (DimStyleTable)tr.GetObject(db.DimStyleTableId, OpenMode.ForRead);
            if (opts != null && !string.IsNullOrWhiteSpace(opts.DimStyleName) && dst.Has(opts.DimStyleName))
            {
                styleId = dst[opts.DimStyleName];
            }
            try
            {
                DimStyleTableRecord dsr = tr.GetObject(styleId, OpenMode.ForRead) as DimStyleTableRecord;
                if (dsr != null)
                {
                    double sc = dsr.Dimscale > 1e-3 ? dsr.Dimscale : (opts != null && opts.ScaleRatio > 0 ? opts.ScaleRatio : 100.0);
                    double txt = dsr.Dimtxt > 1e-3 ? dsr.Dimtxt : 2.5;
                    effTextHeight = sc * txt;
                }
            }
            catch { }
            return styleId;
        }

        private static bool TrySegmentIntersect2D(Point3d a1, Point3d a2, Point3d b1, Point3d b2, out Point3d inter)
        {
            inter = Point3d.Origin;
            double x1 = a1.X, y1 = a1.Y, x2 = a2.X, y2 = a2.Y;
            double x3 = b1.X, y3 = b1.Y, x4 = b2.X, y4 = b2.Y;
            double denom = (x1 - x2) * (y3 - y4) - (y1 - y2) * (x3 - x4);
            if (Math.Abs(denom) < 1e-6) return false;
            double t = ((x1 - x3) * (y3 - y4) - (y1 - y3) * (x3 - x4)) / denom;
            double u = -((x1 - x2) * (y1 - y3) - (y1 - y2) * (x1 - x3)) / denom;
            if (t < -0.02 || t > 1.02 || u < -0.02 || u > 1.02) return false;
            inter = new Point3d(x1 + t * (x2 - x1), y1 + t * (y2 - y1), 0.0);
            return true;
        }

        private static bool TryLineIntersect2D(Point3d p1, Vector3d d1, Point3d p2, Vector3d d2, out Point3d inter)
        {
            inter = Point3d.Origin;
            double cross = d1.X * d2.Y - d1.Y * d2.X;
            if (Math.Abs(cross) < 1e-5) return false;
            double dx = p2.X - p1.X;
            double dy = p2.Y - p1.Y;
            double t = (dx * d2.Y - dy * d2.X) / cross;
            inter = new Point3d(p1.X + d1.X * t, p1.Y + d1.Y * t, 0.0);
            return true;
        }

        /// <summary>
        /// Trích xuất điểm đo (Tâm hoặc 2 Mép) từ 1 đối tượng CAD bất kỳ (Line, Polyline, Block MEP/TMC/Ống gió/CTN/Thiết bị) cắt bởi đường Fence.
        /// </summary>
        private static void ExtractFenceIntersectionsFromEntity(
            Entity ent,
            Transaction tr,
            Point3d f1,
            Point3d f2,
            AutoDimMeasureMode mode,
            List<Point3d> outPts)
        {
            if (ent == null || ent.IsErased) return;
            Vector3d fVec = new Point3d(f2.X, f2.Y, 0.0) - new Point3d(f1.X, f1.Y, 0.0);
            if (fVec.Length < 1.0) return;
            Vector3d fDir = fVec.GetNormal();

            Line ln = ent as Line;
            if (ln != null)
            {
                Point3d inter;
                if (TrySegmentIntersect2D(f1, f2, new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0.0), new Point3d(ln.EndPoint.X, ln.EndPoint.Y, 0.0), out inter))
                    outPts.Add(inter);
                return;
            }

            Polyline pl = ent as Polyline;
            if (pl != null && pl.NumberOfVertices >= 2)
            {
                int segs = pl.Closed ? pl.NumberOfVertices : pl.NumberOfVertices - 1;
                List<Point3d> localHits = new List<Point3d>();
                for (int i = 0; i < segs; i++)
                {
                    Point3d pA = pl.GetPoint3dAt(i);
                    Point3d pB = pl.GetPoint3dAt((i + 1) % pl.NumberOfVertices);
                    Point3d inter;
                    if (TrySegmentIntersect2D(f1, f2, new Point3d(pA.X, pA.Y, 0.0), new Point3d(pB.X, pB.Y, 0.0), out inter))
                        localHits.Add(inter);
                }
                if (localHits.Count > 0)
                {
                    if (mode == AutoDimMeasureMode.Centerline && localHits.Count == 2)
                    {
                        double gap = localHits[0].DistanceTo(localHits[1]);
                        if (gap >= 25.0 && gap <= 1600.0)
                        {
                            outPts.Add(localHits[0] + (localHits[1] - localHits[0]) * 0.5);
                            return;
                        }
                    }
                    for (int i = 0; i < localHits.Count; i++) outPts.Add(localHits[i]);
                }
                return;
            }

            BlockReference br = ent as BlockReference;
            if (br != null)
            {
                // Ưu tiên đọc tâm & bề rộng W thật từ TMC hoặc hình học Block
                CableTrayParams tmcP;
                bool isTmc = CableTrayService.TryReadTmcXData(br, out tmcP) && tmcP != null && tmcP.WidthMm > 10.0;
                Point3d pos2 = new Point3d(br.Position.X, br.Position.Y, 0.0);
                Vector3d bDir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                Vector3d bNorm = new Vector3d(-bDir.Y, bDir.X, 0.0);

                if (isTmc)
                {
                    Point3d inter;
                    if (TryLineIntersect2D(f1, fDir, pos2, bDir, out inter))
                    {
                        double tOnF = (inter - f1).DotProduct(fDir);
                        if (tOnF >= -50.0 && tOnF <= fVec.Length + 50.0)
                        {
                            if (mode == AutoDimMeasureMode.Edge)
                            {
                                double hw = tmcP.WidthMm * 0.5;
                                outPts.Add(inter - bNorm * hw);
                                outPts.Add(inter + bNorm * hw);
                            }
                            else
                            {
                                outPts.Add(inter);
                            }
                            return;
                        }
                    }
                }

                // Tổng quát cho Block Ống gió / CTN / Ống điện / Thiết bị: dùng GeometricExtents chiếu lên đường cắt
                try
                {
                    Extents3d ext = br.GeometricExtents;
                    Point3d c = new Point3d((ext.MinPoint.X + ext.MaxPoint.X) * 0.5, (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5, 0.0);
                    Point3d inter;
                    if (Math.Abs(bDir.DotProduct(fDir)) < 0.85 && TryLineIntersect2D(f1, fDir, c, bDir, out inter))
                    {
                        if (mode == AutoDimMeasureMode.Edge)
                        {
                            double halfSpan = Math.Min(ext.MaxPoint.X - ext.MinPoint.X, ext.MaxPoint.Y - ext.MinPoint.Y) * 0.5;
                            if (halfSpan >= 20.0 && halfSpan <= 1200.0)
                            {
                                outPts.Add(inter - fDir * halfSpan);
                                outPts.Add(inter + fDir * halfSpan);
                                return;
                            }
                        }
                        outPts.Add(inter);
                    }
                    else
                    {
                        double proj = (c - f1).DotProduct(fDir);
                        if (proj >= -50.0 && proj <= fVec.Length + 50.0)
                            outPts.Add(f1 + fDir * proj);
                    }
                }
                catch { }
            }
        }

        private static List<Point3d> DeduplicateAndSortAlongAxis(List<Point3d> rawPts, Point3d origin, Vector3d axis, double minGapMm)
        {
            List<KeyValuePair<double, Point3d>> keyed = new List<KeyValuePair<double, Point3d>>();
            for (int i = 0; i < rawPts.Count; i++)
            {
                Point3d p = new Point3d(rawPts[i].X, rawPts[i].Y, 0.0);
                double t = (p - origin).DotProduct(axis);
                keyed.Add(new KeyValuePair<double, Point3d>(t, p));
            }
            keyed.Sort(delegate(KeyValuePair<double, Point3d> a, KeyValuePair<double, Point3d> b)
            {
                return a.Key.CompareTo(b.Key);
            });

            List<Point3d> res = new List<Point3d>();
            double lastT = double.MinValue;
            for (int i = 0; i < keyed.Count; i++)
            {
                if (res.Count == 0 || (keyed[i].Key - lastT) >= minGapMm)
                {
                    res.Add(keyed[i].Value);
                    lastT = keyed[i].Key;
                }
            }
            return res;
        }

        /// <summary>
        /// Tạo chuỗi RotatedDimension thẳng hàng + tầng DIM Tổng (nếu bật) + tự động né đè chữ (Anti-Overlap).
        /// </summary>
        private static int CreateDimensionChainInTransaction(
            Database db,
            Transaction tr,
            BlockTableRecord ms,
            List<Point3d> orderedPts,
            Vector3d dimAxis,
            Point3d dimLineBasePt,
            AutoDimOptions opts)
        {
            if (orderedPts == null || orderedPts.Count < 2) return 0;
            EnsureAutoDimLayer(db, tr, opts.LayerName);
            double effTextH;
            ObjectId styleId = ResolveDimStyleId(db, tr, opts, out effTextH);

            // Chuẩn hóa hướng dimAxis sao cho góc chữ đọc xuôi (-90° < rot <= +90°)
            Vector3d u = new Vector3d(dimAxis.X, dimAxis.Y, 0.0).GetNormal();
            double rot = Math.Atan2(u.Y, u.X);
            if (rot > Math.PI * 0.5 + 1e-4) { rot -= Math.PI; u = -u; }
            else if (rot <= -Math.PI * 0.5 + 1e-4) { rot += Math.PI; u = -u; }
            Vector3d nPerp = new Vector3d(-u.Y, u.X, 0.0);

            // Sắp xếp lại orderedPts theo u đã chuẩn hóa
            List<Point3d> pts = DeduplicateAndSortAlongAxis(orderedPts, orderedPts[0], u, 8.0);
            if (pts.Count < 2) return 0;

            int created = 0;
            int staggerIdx = 0;
            double minCleanSpan = Math.Max(150.0, effTextH * 3.4);

            for (int i = 0; i < pts.Count - 1; i++)
            {
                Point3d p1 = pts[i];
                Point3d p2 = pts[i + 1];
                double span = Math.Abs((p2 - p1).DotProduct(u));
                if (span < 8.0) continue;

                RotatedDimension dim = new RotatedDimension();
                dim.SetDatabaseDefaults(db);
                dim.Rotation = rot;
                dim.XLine1Point = p1;
                dim.XLine2Point = p2;
                dim.DimLinePoint = dimLineBasePt;
                dim.DimensionStyle = styleId;
                dim.Layer = string.IsNullOrWhiteSpace(opts.LayerName) ? DefaultDimLayer : opts.LayerName;

                // Anti-Overlap: nếu đoạn nhỏ hơn bề rộng chữ -> đẩy chữ so le lên/xuống để tuyệt đối không đè số!
                if (opts.AntiOverlap && span < minCleanSpan)
                {
                    Point3d mid = p1 + (p2 - p1) * 0.5;
                    double projOnBase = (dimLineBasePt - mid).DotProduct(nPerp);
                    Point3d onDimLine = mid + nPerp * projOnBase;
                    double dirSign = (staggerIdx % 2 == 0) ? 1.0 : -1.0;
                    double shiftDist = effTextH * (1.25 + 0.35 * (staggerIdx % 2));
                    dim.UsingDefaultTextPosition = false;
                    dim.TextPosition = onDimLine + nPerp * (dirSign * shiftDist);
                    staggerIdx++;
                }
                else
                {
                    staggerIdx = 0;
                }

                ms.AppendEntity(dim);
                tr.AddNewlyCreatedDBObject(dim, true);
                created++;
            }

            // Tầng 2: Đường DIM Tổng (Overall Dimension) nếu có >= 2 đoạn chi tiết
            if (opts.AddOverallDim && pts.Count >= 3)
            {
                Point3d pFirst = pts[0];
                Point3d pLast = pts[pts.Count - 1];
                Point3d midAll = pFirst + (pLast - pFirst) * 0.5;
                double sideSign = (dimLineBasePt - midAll).DotProduct(nPerp) >= 0.0 ? 1.0 : -1.0;
                double tierOffset = Math.Max(220.0, effTextH * 2.8);
                Point3d overallDimPt = dimLineBasePt + nPerp * (sideSign * tierOffset);

                RotatedDimension dimTotal = new RotatedDimension();
                dimTotal.SetDatabaseDefaults(db);
                dimTotal.Rotation = rot;
                dimTotal.XLine1Point = pFirst;
                dimTotal.XLine2Point = pLast;
                dimTotal.DimLinePoint = overallDimPt;
                dimTotal.DimensionStyle = styleId;
                dimTotal.Layer = string.IsNullOrWhiteSpace(opts.LayerName) ? DefaultDimLayer : opts.LayerName;

                ms.AppendEntity(dimTotal);
                tr.AddNewlyCreatedDBObject(dimTotal, true);
                created++;
            }

            return created;
        }

        private static bool TryPromptReferenceLinePoint(Editor ed, Database db, Point3d refOrigin, Vector3d measureAxis, out Point3d refPt)
        {
            refPt = Point3d.Origin;
            PromptEntityOptions peo = new PromptEntityOptions("\n[MỐC CHUẨN] Chọn đường Trục lưới hoặc đường Tường chuẩn (Line/Polyline): ");
            peo.SetRejectMessage("\nVui lòng chọn Line hoặc Polyline làm mốc chuẩn!");
            peo.AddAllowedClass(typeof(Line), false);
            peo.AddAllowedClass(typeof(Polyline), false);
            PromptEntityResult per = ed.GetEntity(peo);
            if (per.Status != PromptStatus.OK) return false;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                Entity ent = tr.GetObject(per.ObjectId, OpenMode.ForRead, false) as Entity;
                Line ln = ent as Line;
                if (ln != null)
                {
                    Vector3d lDir = (new Point3d(ln.EndPoint.X, ln.EndPoint.Y, 0.0) - new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0.0));
                    if (lDir.Length > 1.0)
                    {
                        Point3d inter;
                        if (TryLineIntersect2D(refOrigin, measureAxis, new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0.0), lDir.GetNormal(), out inter))
                        {
                            refPt = inter;
                            tr.Commit();
                            return true;
                        }
                    }
                }
                Polyline pl = ent as Polyline;
                if (pl != null && pl.NumberOfVertices >= 2)
                {
                    Point3d pickWcs = per.PickedPoint.TransformBy(ed.CurrentUserCoordinateSystem);
                    Point3d pCl = pl.GetClosestPointTo(pickWcs, false);
                    refPt = new Point3d(pCl.X, pCl.Y, 0.0);
                    tr.Commit();
                    return true;
                }
                tr.Commit();
            }
            return false;
        }

        /// <summary>
        /// Tự dò đường trục lưới (layer chứa GRID/AXIS/TRUC) hoặc tường gần nhất vuông góc phương đo.
        /// </summary>
        private static bool TryAutoFindNearestRefPoint(Database db, Transaction tr, Point3d minPt, Point3d maxPt, Vector3d measureAxis, double maxSearchDist, out Point3d foundRef)
        {
            foundRef = Point3d.Origin;
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

            Point3d mid = minPt + (maxPt - minPt) * 0.5;
            double bestDist = maxSearchDist;
            bool found = false;

            foreach (ObjectId oid in ms)
            {
                if (!oid.IsValid || oid.IsErased) continue;
                Line ln = tr.GetObject(oid, OpenMode.ForRead, false) as Line;
                if (ln == null) continue;
                string lay = (ln.Layer ?? "").ToUpperInvariant();
                bool isGridOrWall = lay.Contains("GRID") || lay.Contains("AXIS") || lay.Contains("TRUC") ||
                                    lay.Contains("WALL") || lay.Contains("TUONG") || lay.Contains("A-WALL");
                if (!isGridOrWall) continue;

                Point3d a = new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0.0);
                Point3d b = new Point3d(ln.EndPoint.X, ln.EndPoint.Y, 0.0);
                Vector3d v = b - a;
                if (v.Length < 400.0) continue;
                Vector3d lDir = v.GetNormal();
                if (Math.Abs(lDir.DotProduct(measureAxis)) > 0.15) continue; // Phải gần vuông góc phương đo

                Point3d inter;
                if (!TryLineIntersect2D(mid, measureAxis, a, lDir, out inter)) continue;

                // Kiểm tra giao điểm nằm gần đoạn trục/tường
                double tSeg = (inter - a).DotProduct(lDir);
                if (tSeg < -1500.0 || tSeg > v.Length + 1500.0) continue;

                double dToEnds = Math.Min(inter.DistanceTo(minPt), inter.DistanceTo(maxPt));
                if (dToEnds > 40.0 && dToEnds < bestDist)
                {
                    bestDist = dToEnds;
                    foundRef = inter;
                    found = true;
                }
            }
            return found;
        }

        // =========================================================================
        // 1. ADIM — CẮT QUÉT NGANG (FENCE CHAIN DIM)
        // =========================================================================
        public static void RunFenceChainDim(Document doc, AutoDimOptions opts = null)
        {
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            AutoDimOptions o = (opts ?? GetCurrentOptions()).Clone();

            while (true)
            {
                string modeTag = (o.MeasureMode == AutoDimMeasureMode.Edge) ? "Mép" : "Tâm";
                PromptPointOptions ppo1 = new PromptPointOptions(string.Format(
                    "\n[ADIM — CẮT QUÉT | {0} | 1/{1}] Chọn điểm đầu đường cắt ngang (ESC thoát) [T/M]: ", modeTag, o.ScaleRatio));
                ppo1.Keywords.Add("T", "T", "T-Đo Tâm");
                ppo1.Keywords.Add("M", "M", "M-Đo Mép");
                ppo1.AllowNone = true;

                PromptPointResult ppr1 = ed.GetPoint(ppo1);
                if (ppr1.Status == PromptStatus.Keyword)
                {
                    o.MeasureMode = (ppr1.StringResult == "M") ? AutoDimMeasureMode.Edge : AutoDimMeasureMode.Centerline;
                    SaveCurrentOptions(o);
                    continue;
                }
                if (ppr1.Status != PromptStatus.OK) break;

                Point3d f1Wcs = ppr1.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                PromptPointOptions ppo2 = new PromptPointOptions("\n[ADIM] Chọn điểm cuối đường cắt ngang: ");
                ppo2.UseBasePoint = true;
                ppo2.BasePoint = ppr1.Value;
                PromptPointResult ppr2 = ed.GetPoint(ppo2);
                if (ppr2.Status != PromptStatus.OK) break;

                Point3d f2Wcs = ppr2.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                Point3d f1 = new Point3d(f1Wcs.X, f1Wcs.Y, 0.0);
                Point3d f2 = new Point3d(f2Wcs.X, f2Wcs.Y, 0.0);
                if (f1.DistanceTo(f2) < 20.0) continue;

                Vector3d fDir = (f2 - f1).GetNormal();
                Point3dCollection fenceUcs = new Point3dCollection();
                fenceUcs.Add(ppr1.Value);
                fenceUcs.Add(ppr2.Value);

                PromptSelectionResult psr = ed.SelectFence(fenceUcs);
                if (psr.Status != PromptStatus.OK || psr.Value == null || psr.Value.Count == 0)
                {
                    ed.WriteMessage("\n[ADIM] Không cắt qua đối tượng nào!\n");
                    continue;
                }

                List<Point3d> hits = new List<Point3d>();
                using (DocumentLock dl = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    ObjectId[] ids = psr.Value.GetObjectIds();
                    for (int i = 0; i < ids.Length; i++)
                    {
                        Entity ent = tr.GetObject(ids[i], OpenMode.ForRead, false) as Entity;
                        if (ent == null || ent is Dimension || ent is DBText || ent is MText) continue;
                        ExtractFenceIntersectionsFromEntity(ent, tr, f1, f2, o.MeasureMode, hits);
                    }
                    tr.Commit();
                }

                List<Point3d> sortedHits = DeduplicateAndSortAlongAxis(hits, f1, fDir, 10.0);
                if (sortedHits.Count < 2)
                {
                    ed.WriteMessage(string.Format("\n[ADIM] Chỉ tìm thấy {0} điểm giao (cần >= 2 điểm)!\n", sortedHits.Count));
                    continue;
                }

                // Hỏi vị trí đặt đường DIM (có thể bấm Enter đặt ngay phía trên đường cắt, hoặc [G] thêm mốc trục)
                PromptPointOptions ppoLoc = new PromptPointOptions("\n[ADIM] Click vị trí đặt chuỗi DIM (Enter đặt gần đường cắt) [G-Thêm mốc chuẩn]: ");
                ppoLoc.Keywords.Add("G", "G", "G-Thêm mốc chuẩn");
                ppoLoc.AllowNone = true;
                PromptPointResult pprLoc = ed.GetPoint(ppoLoc);

                if (pprLoc.Status == PromptStatus.Keyword && pprLoc.StringResult == "G")
                {
                    Point3d refPt;
                    if (TryPromptReferenceLinePoint(ed, db, f1, fDir, out refPt))
                    {
                        hits.Add(refPt);
                        sortedHits = DeduplicateAndSortAlongAxis(hits, f1, fDir, 10.0);
                    }
                    PromptPointOptions ppoLoc2 = new PromptPointOptions("\n[ADIM] Click vị trí đặt chuỗi DIM (Enter đặt mặc định): ");
                    ppoLoc2.AllowNone = true;
                    pprLoc = ed.GetPoint(ppoLoc2);
                }

                if (pprLoc.Status == PromptStatus.Cancel) break;

                Vector3d nPerp = new Vector3d(-fDir.Y, fDir.X, 0.0);
                Point3d dimBasePt = (pprLoc.Status == PromptStatus.OK)
                    ? new Point3d(pprLoc.Value.TransformBy(ed.CurrentUserCoordinateSystem).X, pprLoc.Value.TransformBy(ed.CurrentUserCoordinateSystem).Y, 0.0)
                    : (f1 + (f2 - f1) * 0.5 + nPerp * (4.0 * o.ScaleRatio));

                int count = 0;
                using (DocumentLock dl = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    count = CreateDimensionChainInTransaction(db, tr, ms, sortedHits, fDir, dimBasePt, o);
                    tr.Commit();
                }

                ed.WriteMessage(string.Format("\n[ADIM] Đã tạo {0} đường DIM ({1} điểm giao, Layer {2})!\n",
                    count, sortedHits.Count, o.LayerName));
            }
        }

        // =========================================================================
        // 2. ADIMTB — CHUỖI THIẾT BỊ (ĐÈN / ĐẦU PHUN / MIỆNG GIÓ / Ổ CẮM)
        // =========================================================================
        public static void RunEquipmentChainDim(Document doc, AutoDimOptions opts = null)
        {
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            AutoDimOptions o = (opts ?? GetCurrentOptions()).Clone();

            PromptSelectionOptions pso = new PromptSelectionOptions();
            pso.MessageForAdding = "\n[ADIMTB — CHUỖI THIẾT BỊ] Quét chọn cụm Block thiết bị (Đèn / Đầu phun / Miệng gió / Ổ cắm): ";
            SelectionFilter sf = new SelectionFilter(new TypedValue[] { new TypedValue((int)DxfCode.Start, "INSERT") });
            PromptSelectionResult psr = ed.GetSelection(pso, sf);
            if (psr.Status != PromptStatus.OK || psr.Value == null || psr.Value.Count < 2)
            {
                ed.WriteMessage("\n[ADIMTB] Cần chọn ít nhất 2 Block thiết bị!\n");
                return;
            }

            List<Point3d> centers = new List<Point3d>();
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                ObjectId[] ids = psr.Value.GetObjectIds();
                for (int i = 0; i < ids.Length; i++)
                {
                    BlockReference br = tr.GetObject(ids[i], OpenMode.ForRead, false) as BlockReference;
                    if (br == null) continue;
                    Point3d c = new Point3d(br.Position.X, br.Position.Y, 0.0);
                    try
                    {
                        Extents3d ext = br.GeometricExtents;
                        double w = ext.MaxPoint.X - ext.MinPoint.X;
                        double h = ext.MaxPoint.Y - ext.MinPoint.Y;
                        if (w > 1.0 && h > 1.0 && w < 5000.0 && h < 5000.0)
                            c = new Point3d((ext.MinPoint.X + ext.MaxPoint.X) * 0.5, (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5, 0.0);
                    }
                    catch { }
                    centers.Add(c);
                }
                tr.Commit();
            }

            if (centers.Count < 2) return;

            // Tự xác định hướng chính (Ngang X hay Dọc Y) hoặc gom nhóm hàng (Y gần nhau) & cột (X gần nhau)
            const double groupTol = 180.0;
            List<List<Point3d>> rows = GroupPointsByCoordinate(centers, true, groupTol);
            List<List<Point3d>> cols = GroupPointsByCoordinate(centers, false, groupTol);

            bool hasMultiRow = false;
            for (int i = 0; i < rows.Count; i++) if (rows[i].Count >= 2) { hasMultiRow = true; break; }
            bool hasMultiCol = false;
            for (int i = 0; i < cols.Count; i++) if (cols[i].Count >= 2) { hasMultiCol = true; break; }

            // Tùy chọn thêm mốc chuẩn tường/trục
            PromptKeywordOptions pko = new PromptKeywordOptions("\n[ADIMTB] Định vị tới Tường/Trục gần nhất? [TuDong/ChonMoc/Khong]: ");
            pko.Keywords.Add("TuDong");
            pko.Keywords.Add("ChonMoc");
            pko.Keywords.Add("Khong");
            pko.Keywords.Default = "TuDong";
            PromptResult pkr = ed.GetKeywords(pko);
            if (pkr.Status == PromptStatus.Cancel) return;
            string refMode = (pkr.Status == PromptStatus.OK) ? pkr.StringResult : "TuDong";

            Point3d? manualRefH = null;
            Point3d? manualRefV = null;
            if (refMode == "ChonMoc")
            {
                Point3d rp;
                if (hasMultiRow && TryPromptReferenceLinePoint(ed, db, centers[0], Vector3d.XAxis, out rp)) manualRefH = rp;
                if (hasMultiCol && TryPromptReferenceLinePoint(ed, db, centers[0], Vector3d.YAxis, out rp)) manualRefV = rp;
            }

            double dimOff = Math.Max(350.0, 5.5 * o.ScaleRatio);
            int totalDims = 0;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                // DIM 1 hàng đại diện (hàng trên cùng có nhiều thiết bị nhất) theo phương X
                if (hasMultiRow)
                {
                    List<Point3d> bestRow = null;
                    for (int i = 0; i < rows.Count; i++)
                    {
                        if (rows[i].Count >= 2 && (bestRow == null || rows[i].Count > bestRow.Count ||
                            (rows[i].Count == bestRow.Count && rows[i][0].Y > bestRow[0].Y)))
                            bestRow = rows[i];
                    }
                    if (bestRow != null)
                    {
                        List<Point3d> rowPts = DeduplicateAndSortAlongAxis(bestRow, bestRow[0], Vector3d.XAxis, 20.0);
                        if (manualRefH.HasValue) rowPts.Add(new Point3d(manualRefH.Value.X, rowPts[0].Y, 0.0));
                        else if (refMode == "TuDong")
                        {
                            Point3d autoRef;
                            if (TryAutoFindNearestRefPoint(db, tr, rowPts[0], rowPts[rowPts.Count - 1], Vector3d.XAxis, 4500.0, out autoRef))
                                rowPts.Add(new Point3d(autoRef.X, rowPts[0].Y, 0.0));
                        }
                        Point3d basePt = new Point3d(rowPts[0].X, rowPts[0].Y + dimOff, 0.0);
                        totalDims += CreateDimensionChainInTransaction(db, tr, ms, rowPts, Vector3d.XAxis, basePt, o);
                    }
                }

                // DIM 1 cột đại diện (cột ngoài cùng bên trái có nhiều thiết bị nhất) theo phương Y
                if (hasMultiCol)
                {
                    List<Point3d> bestCol = null;
                    for (int i = 0; i < cols.Count; i++)
                    {
                        if (cols[i].Count >= 2 && (bestCol == null || cols[i].Count > bestCol.Count ||
                            (cols[i].Count == bestCol.Count && cols[i][0].X < bestCol[0].X)))
                            bestCol = cols[i];
                    }
                    if (bestCol != null)
                    {
                        List<Point3d> colPts = DeduplicateAndSortAlongAxis(bestCol, bestCol[0], Vector3d.YAxis, 20.0);
                        if (manualRefV.HasValue) colPts.Add(new Point3d(colPts[0].X, manualRefV.Value.Y, 0.0));
                        else if (refMode == "TuDong")
                        {
                            Point3d autoRef;
                            if (TryAutoFindNearestRefPoint(db, tr, colPts[0], colPts[colPts.Count - 1], Vector3d.YAxis, 4500.0, out autoRef))
                                colPts.Add(new Point3d(colPts[0].X, autoRef.Y, 0.0));
                        }
                        Point3d basePt = new Point3d(colPts[0].X - dimOff, colPts[0].Y, 0.0);
                        totalDims += CreateDimensionChainInTransaction(db, tr, ms, colPts, Vector3d.YAxis, basePt, o);
                    }
                }

                tr.Commit();
            }

            ed.WriteMessage(string.Format("\n[ADIMTB] Đã tạo {0} đường DIM chuỗi thiết bị (Layer {1})!\n", totalDims, o.LayerName));
        }

        private static List<List<Point3d>> GroupPointsByCoordinate(List<Point3d> pts, bool groupByY, double tol)
        {
            List<List<Point3d>> groups = new List<List<Point3d>>();
            for (int i = 0; i < pts.Count; i++)
            {
                Point3d p = pts[i];
                double val = groupByY ? p.Y : p.X;
                bool placed = false;
                for (int g = 0; g < groups.Count; g++)
                {
                    double refVal = groupByY ? groups[g][0].Y : groups[g][0].X;
                    if (Math.Abs(val - refVal) <= tol)
                    {
                        groups[g].Add(p);
                        placed = true;
                        break;
                    }
                }
                if (!placed) groups.Add(new List<Point3d> { p });
            }
            return groups;
        }

        // =========================================================================
        // 3. ADIMMEP — ĐỊNH VỊ TUYẾN MEP SONG SONG + TRỤC / TƯỜNG CHUẨN
        // =========================================================================
        public static void RunParallelMepDim(Document doc, AutoDimOptions opts = null)
        {
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            AutoDimOptions o = (opts ?? GetCurrentOptions()).Clone();

            PromptSelectionOptions pso = new PromptSelectionOptions();
            pso.MessageForAdding = "\n[ADIMMEP — TUYẾN MEP SONG SONG] Quét chọn các tuyến TMC / Ống gió / Ống nước / Ống điện song song: ";
            PromptSelectionResult psr = ed.GetSelection(pso);
            if (psr.Status != PromptStatus.OK || psr.Value == null || psr.Value.Count < 1) return;

            Vector3d runDir = Vector3d.XAxis;
            bool hasRunDir = false;
            List<Point3d> sampleCenters = new List<Point3d>();
            List<double> halfWidths = new List<double>();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                ObjectId[] ids = psr.Value.GetObjectIds();
                for (int i = 0; i < ids.Length; i++)
                {
                    Entity ent = tr.GetObject(ids[i], OpenMode.ForRead, false) as Entity;
                    if (ent == null || ent is Dimension || ent is DBText || ent is MText) continue;

                    Vector3d dir = Vector3d.XAxis;
                    Point3d center = Point3d.Origin;
                    double hw = 0.0;
                    bool ok = false;

                    Line ln = ent as Line;
                    if (ln != null)
                    {
                        Vector3d v = new Point3d(ln.EndPoint.X, ln.EndPoint.Y, 0.0) - new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0.0);
                        if (v.Length >= 30.0)
                        {
                            dir = v.GetNormal();
                            center = new Point3d((ln.StartPoint.X + ln.EndPoint.X) * 0.5, (ln.StartPoint.Y + ln.EndPoint.Y) * 0.5, 0.0);
                            ok = true;
                        }
                    }
                    else
                    {
                        BlockReference br = ent as BlockReference;
                        if (br != null)
                        {
                            dir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                            CableTrayParams tmcP;
                            if (CableTrayService.TryReadTmcXData(br, out tmcP) && tmcP != null && tmcP.WidthMm > 10.0)
                            {
                                hw = tmcP.WidthMm * 0.5;
                            }
                            try
                            {
                                Extents3d ext = br.GeometricExtents;
                                center = new Point3d((ext.MinPoint.X + ext.MaxPoint.X) * 0.5, (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5, 0.0);
                                if (hw < 1.0)
                                    hw = Math.Min(ext.MaxPoint.X - ext.MinPoint.X, ext.MaxPoint.Y - ext.MinPoint.Y) * 0.5;
                                ok = true;
                            }
                            catch { }
                        }
                    }

                    if (!ok) continue;
                    if (!hasRunDir)
                    {
                        runDir = dir;
                        hasRunDir = true;
                    }
                    else if (Math.Abs(dir.DotProduct(runDir)) < 0.94)
                    {
                        continue; // Chỉ gom các tuyến song song cùng hướng
                    }

                    sampleCenters.Add(center);
                    halfWidths.Add(hw);
                }
                tr.Commit();
            }

            if (sampleCenters.Count < 1)
            {
                ed.WriteMessage("\n[ADIMMEP] Không tìm thấy tuyến MEP hợp lệ!\n");
                return;
            }

            Vector3d measAxis = new Vector3d(-runDir.Y, runDir.X, 0.0).GetNormal();
            PromptPointOptions ppoLoc = new PromptPointOptions("\n[ADIMMEP] Click vị trí đặt chuỗi DIM dọc theo các tuyến [G-Chọn mốc trục chuẩn / T-Tâm / M-Mép]: ");
            ppoLoc.Keywords.Add("G", "G", "G-Chọn mốc trục chuẩn");
            ppoLoc.Keywords.Add("T", "T", "T-Đo Tâm");
            ppoLoc.Keywords.Add("M", "M", "M-Đo Mép");

            Point3d? manualRef = null;
            PromptPointResult pprLoc;
            while (true)
            {
                pprLoc = ed.GetPoint(ppoLoc);
                if (pprLoc.Status == PromptStatus.Keyword)
                {
                    if (pprLoc.StringResult == "T") { o.MeasureMode = AutoDimMeasureMode.Centerline; SaveCurrentOptions(o); }
                    else if (pprLoc.StringResult == "M") { o.MeasureMode = AutoDimMeasureMode.Edge; SaveCurrentOptions(o); }
                    else if (pprLoc.StringResult == "G")
                    {
                        Point3d rp;
                        if (TryPromptReferenceLinePoint(ed, db, sampleCenters[0], measAxis, out rp)) manualRef = rp;
                    }
                    continue;
                }
                break;
            }
            if (pprLoc.Status != PromptStatus.OK) return;

            Point3d locWcs = pprLoc.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            Point3d dimBasePt = new Point3d(locWcs.X, locWcs.Y, 0.0);

            // Chiếu tất cả các tuyến về đúng đường cắt đi qua dimBasePt theo phương measAxis
            List<Point3d> dimPts = new List<Point3d>();
            for (int i = 0; i < sampleCenters.Count; i++)
            {
                double tPerp = (sampleCenters[i] - dimBasePt).DotProduct(measAxis);
                Point3d cOnLine = dimBasePt + measAxis * tPerp;
                if (o.MeasureMode == AutoDimMeasureMode.Edge && halfWidths[i] >= 15.0)
                {
                    dimPts.Add(cOnLine - measAxis * halfWidths[i]);
                    dimPts.Add(cOnLine + measAxis * halfWidths[i]);
                }
                else
                {
                    dimPts.Add(cOnLine);
                }
            }

            int created = 0;
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                if (manualRef.HasValue)
                {
                    double tRef = (manualRef.Value - dimBasePt).DotProduct(measAxis);
                    dimPts.Add(dimBasePt + measAxis * tRef);
                }
                else
                {
                    List<Point3d> tmp = DeduplicateAndSortAlongAxis(dimPts, dimBasePt, measAxis, 10.0);
                    Point3d autoRef;
                    if (tmp.Count >= 1 && TryAutoFindNearestRefPoint(db, tr, tmp[0], tmp[tmp.Count - 1], measAxis, 5000.0, out autoRef))
                    {
                        double tRef = (autoRef - dimBasePt).DotProduct(measAxis);
                        dimPts.Add(dimBasePt + measAxis * tRef);
                    }
                }

                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                created = CreateDimensionChainInTransaction(db, tr, ms, dimPts, measAxis, dimBasePt, o);
                tr.Commit();
            }

            ed.WriteMessage(string.Format("\n[ADIMMEP] Đã tạo {0} đường DIM định vị tuyến MEP (Layer {1})!\n", created, o.LayerName));
        }

        // =========================================================================
        // 4. ADIMALIGN — GIÓNG THẲNG HÀNG & CHỐNG ĐÈ CHỮ (ANTI-OVERLAP)
        // =========================================================================
        public static void RunAlignAndFixOverlapDim(Document doc, AutoDimOptions opts = null)
        {
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            AutoDimOptions o = (opts ?? GetCurrentOptions()).Clone();

            PromptSelectionOptions pso = new PromptSelectionOptions();
            pso.MessageForAdding = "\n[ADIMALIGN — GIÓNG & DỌN DIM] Quét chọn các đường DIM cần gióng thẳng hàng & chống đè chữ: ";
            SelectionFilter sf = new SelectionFilter(new TypedValue[] { new TypedValue((int)DxfCode.Start, "DIMENSION") });
            PromptSelectionResult psr = ed.GetSelection(pso, sf);
            if (psr.Status != PromptStatus.OK || psr.Value == null || psr.Value.Count == 0) return;

            PromptPointOptions ppoBase = new PromptPointOptions("\n[ADIMALIGN] Click 1 điểm chuẩn để gióng thẳng hàng toàn bộ đường DIM: ");
            PromptPointResult pprBase = ed.GetPoint(ppoBase);
            if (pprBase.Status != PromptStatus.OK) return;

            Point3d alignPtWcs = pprBase.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            Point3d alignPt = new Point3d(alignPtWcs.X, alignPtWcs.Y, 0.0);

            int updated = 0;
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                double effTextH;
                ResolveDimStyleId(db, tr, o, out effTextH);
                double minCleanSpan = Math.Max(150.0, effTextH * 3.4);

                List<RotatedDimension> rotDims = new List<RotatedDimension>();
                ObjectId[] ids = psr.Value.GetObjectIds();
                for (int i = 0; i < ids.Length; i++)
                {
                    RotatedDimension rd = tr.GetObject(ids[i], OpenMode.ForWrite, false) as RotatedDimension;
                    if (rd != null && !rd.IsErased) rotDims.Add(rd);
                }

                if (rotDims.Count > 0)
                {
                    double refRot = rotDims[0].Rotation;
                    Vector3d u = new Vector3d(Math.Cos(refRot), Math.Sin(refRot), 0.0).GetNormal();
                    Vector3d nPerp = new Vector3d(-u.Y, u.X, 0.0);

                    rotDims.Sort(delegate(RotatedDimension a, RotatedDimension b)
                    {
                        double ma = ((a.XLine1Point.X + a.XLine2Point.X) * 0.5 - alignPt.X) * u.X +
                                    ((a.XLine1Point.Y + a.XLine2Point.Y) * 0.5 - alignPt.Y) * u.Y;
                        double mb = ((b.XLine1Point.X + b.XLine2Point.X) * 0.5 - alignPt.X) * u.X +
                                    ((b.XLine1Point.Y + b.XLine2Point.Y) * 0.5 - alignPt.Y) * u.Y;
                        return ma.CompareTo(mb);
                    });

                    int staggerIdx = 0;
                    for (int i = 0; i < rotDims.Count; i++)
                    {
                        RotatedDimension rd = rotDims[i];
                        rd.DimLinePoint = alignPt;
                        double span = Math.Abs((rd.XLine2Point - rd.XLine1Point).DotProduct(u));
                        if (o.AntiOverlap && span < minCleanSpan)
                        {
                            Point3d mid = rd.XLine1Point + (rd.XLine2Point - rd.XLine1Point) * 0.5;
                            double proj = (alignPt - mid).DotProduct(nPerp);
                            Point3d onLine = mid + nPerp * proj;
                            double sign = (staggerIdx % 2 == 0) ? 1.0 : -1.0;
                            double shift = effTextH * (1.25 + 0.35 * (staggerIdx % 2));
                            rd.UsingDefaultTextPosition = false;
                            rd.TextPosition = onLine + nPerp * (sign * shift);
                            staggerIdx++;
                        }
                        else
                        {
                            rd.UsingDefaultTextPosition = true;
                            staggerIdx = 0;
                        }
                        updated++;
                    }
                }
                tr.Commit();
            }

            ed.WriteMessage(string.Format("\n[ADIMALIGN] Đã gióng thẳng hàng & chống đè chữ cho {0} đường DIM!\n", updated));
        }
    }
}
