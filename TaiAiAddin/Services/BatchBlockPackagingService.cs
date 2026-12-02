using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    public class SampleFixtureProfile
    {
        public Point2d Center { get; set; }
        public double CanonicalAngle { get; set; }
        public double MajorSpan { get; set; }
        public double MinorSpan { get; set; }
        public double MaxSingleSegLength { get; set; }
        public double TotalLength { get; set; }
        public int SegCount { get; set; }
        public int ArcCount { get; set; }
        public int CircleCount { get; set; }
        public int EmbeddedBlockCount { get; set; }
        public int DetectedSelectionClusters { get; set; }
        public bool IsSingleBlockReference { get; set; }
        public string SampleBlockName { get; set; }
        public HashSet<string> SourceLayers { get; set; }
        public List<double> SortedSegLengths { get; set; }
        public List<double> SortedRadialDistances { get; set; }
        public List<Point2d> CanonicalDensePoints { get; set; }
        public List<ObjectId> SampleEntityIds { get; set; }

        public SampleFixtureProfile()
        {
            DetectedSelectionClusters = 1;
            SourceLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            SortedSegLengths = new List<double>();
            SortedRadialDistances = new List<double>();
            CanonicalDensePoints = new List<Point2d>();
            SampleEntityIds = new List<ObjectId>();
        }
    }

    public class MatchedFixtureInstance
    {
        public List<ObjectId> SourceIds { get; set; }
        public bool IsBlockReference { get; set; }
        public string OriginalBlockName { get; set; }
        public string OriginalLayer { get; set; }
        public Point2d Center { get; set; }
        public double Rotation { get; set; }
        public bool IsMirrored { get; set; }
        public double MatchScore { get; set; }

        public MatchedFixtureInstance()
        {
            SourceIds = new List<ObjectId>();
        }
    }

    /// <summary>
    /// Đóng gói hàng loạt từng thiết bị / đèn độc lập theo hình dạng tương tự mẫu chọn,
    /// chỉ xử lý trong phạm vi Khung Bao Mặt Bằng (AI_XD_KHUNG_BAO).
    /// Hỗ trợ cả BlockReference vô danh/khác tên (*U..., A$C...) lẫn cụm nét rời (Exploded),
    /// tự động nhận diện góc xoay 0°..360° & đối xứng gương (Mirror).
    /// </summary>
    public static class BatchBlockPackagingService
    {
        private class GeomBundle
        {
            public List<ObjectId> SourceIds = new List<ObjectId>();
            public List<Tuple<Point2d, Point2d, double>> Segs = new List<Tuple<Point2d, Point2d, double>>();
            public List<Point2d> DensePts = new List<Point2d>();
            public int ArcCount;
            public int CircleCount;
            public int EmbeddedBlockCount;
            public double TotalLength;
            public double MaxSegLen;
            public double MinX = double.MaxValue, MinY = double.MaxValue;
            public double MaxX = double.MinValue, MaxY = double.MinValue;
            public bool IsBlockRef;
            public string BlockName = "";
            public string Layer = "0";
            public HashSet<string> Layers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private static bool IsSystemOrNonFixtureLayer(string layUp, HashSet<string> allowedLayers)
        {
            if (string.IsNullOrEmpty(layUp)) return false;
            if (layUp == CadLayoutProcessorService.LayerKhungBao ||
                layUp == CadLayoutProcessorService.LayerDuongBao ||
                layUp == CadLayoutProcessorService.LayerDuongBaoText ||
                layUp == CoPilotRoomBoundaryService.LAYER_DIEM_NOI ||
                layUp == CadLayoutProcessorService.LayerDimText ||
                layUp == CadLayoutProcessorService.LayerGrid)
            {
                return true;
            }
            if (allowedLayers != null && allowedLayers.Contains(layUp)) return false;

            if (layUp.Contains("WIRE") || layUp.Contains("GRID") || layUp.Contains("AXIS") ||
                layUp.Contains("LEGEND") || layUp.Contains("DM_LGD") || layUp.Contains("KHUNG_TEN"))
            {
                return true;
            }
            return false;
        }

        public static SampleFixtureProfile BuildSampleProfile(Document doc, IEnumerable<ObjectId> sampleIds)
        {
            if (doc == null || sampleIds == null) return null;
            List<ObjectId> validIds = sampleIds.Where(id => !id.IsNull && !id.IsErased).Distinct().ToList();
            if (validIds.Count == 0) return null;

            Database db = doc.Database;
            List<GeomBundle> looseSel = new List<GeomBundle>();
            List<GeomBundle> blockSel = new List<GeomBundle>();

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                // Nếu chọn nhiều đối tượng (VD: quét nhiều đèn hoặc đèn + dây E-WIRE), lọc bỏ lớp dây điện/khung bao/grid nếu có hình học đèn khác
                bool hasNonNoise = false;
                foreach (ObjectId id in validIds)
                {
                    Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null || !ent.Visible) continue;
                    if (ent is DBText || ent is MText || ent is Dimension || ent is Leader || ent is Table || ent is Hatch || ent is Solid) continue;
                    string layUp = (ent.Layer ?? "").Trim().ToUpperInvariant();
                    if (!IsSystemOrNonFixtureLayer(layUp, null))
                    {
                        hasNonNoise = true;
                        break;
                    }
                }

                foreach (ObjectId id in validIds)
                {
                    Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null || !ent.Visible) continue;
                    if (ent is DBText || ent is MText || ent is Dimension || ent is Leader || ent is Table || ent is Hatch || ent is Solid) continue;

                    string layUp = (ent.Layer ?? "").Trim().ToUpperInvariant();
                    if (layUp == CadLayoutProcessorService.LayerKhungBao) continue;
                    if (hasNonNoise && IsSystemOrNonFixtureLayer(layUp, null)) continue;

                    if (ent is BlockReference)
                    {
                        BlockReference br = (BlockReference)ent;
                        GeomBundle brB = new GeomBundle
                        {
                            IsBlockRef = true,
                            BlockName = GetEffectiveBlockName(br, tr),
                            Layer = br.Layer ?? "0"
                        };
                        brB.SourceIds.Add(id);
                        brB.Layers.Add(brB.Layer);
                        ExtractBlockReferenceGeometry(br, Matrix3d.Identity, brB, tr, 0);
                        if (brB.DensePts.Count > 0 && brB.Segs.Count > 0)
                        {
                            blockSel.Add(brB);
                        }
                    }
                    else
                    {
                        GeomBundle lg = new GeomBundle { Layer = ent.Layer ?? "0" };
                        lg.SourceIds.Add(id);
                        lg.Layers.Add(lg.Layer);
                        ExtractSingleEntityIntoBundle(ent, Matrix3d.Identity, lg);
                        if (lg.DensePts.Count > 0 && lg.Segs.Count > 0)
                        {
                            looseSel.Add(lg);
                        }
                    }
                }
                tr.Commit();
            }

            if (looseSel.Count == 0 && blockSel.Count == 0) return null;

            // Tách vùng chọn thành các cụm đèn lai (nét rời + Block nhỏ lọt lòng), chống gộp nhầm nhiều đèn vào 1
            HashSet<ObjectId> consumedBlocks;
            List<GeomBundle> looseClusters = BuildHybridLooseClusters(looseSel, blockSel, 5.0, 200, 0.0, out consumedBlocks);

            List<GeomBundle> candidateClusters = new List<GeomBundle>();
            candidateClusters.AddRange(looseClusters);
            foreach (var bb in blockSel)
            {
                if (!consumedBlocks.Contains(bb.SourceIds[0]))
                {
                    candidateClusters.Add(bb);
                }
            }

            if (candidateClusters.Count == 0) return null;

            GeomBundle chosen = PickRepresentativeCluster(candidateClusters);
            SampleFixtureProfile prof = ComputeSignatureFromBundle(chosen);
            if (prof == null) return null;

            double cCos = Math.Cos(-prof.CanonicalAngle);
            double cSin = Math.Sin(-prof.CanonicalAngle);
            foreach (var p in chosen.DensePts)
            {
                double dx = p.X - prof.Center.X;
                double dy = p.Y - prof.Center.Y;
                prof.CanonicalDensePoints.Add(new Point2d(dx * cCos - dy * cSin, dx * cSin + dy * cCos));
            }

            prof.IsSingleBlockReference = chosen.IsBlockRef && chosen.SourceIds.Count == 1;
            prof.SampleBlockName = chosen.BlockName;
            prof.EmbeddedBlockCount = chosen.EmbeddedBlockCount;
            prof.DetectedSelectionClusters = candidateClusters.Count;
            foreach (var ly in chosen.Layers)
            {
                if (!string.IsNullOrEmpty(ly)) prof.SourceLayers.Add(ly.Trim().ToUpperInvariant());
            }
            prof.SampleEntityIds.AddRange(chosen.SourceIds);
            return prof;
        }

        private static GeomBundle PickRepresentativeCluster(List<GeomBundle> clusters)
        {
            if (clusters.Count == 1) return clusters[0];

            // Ưu tiên nhóm kích thước xuất hiện nhiều nhất và có nhiều chi tiết nhất (bỏ qua đoạn thẳng rời đơn lẻ)
            GeomBundle best = clusters[0];
            int bestRank = int.MinValue;
            foreach (var c in clusters)
            {
                int similarCount = 0;
                double cSpan = Math.Max(c.MaxX - c.MinX, c.MaxY - c.MinY);
                foreach (var other in clusters)
                {
                    double oSpan = Math.Max(other.MaxX - other.MinX, other.MaxY - other.MinY);
                    if (Math.Abs(cSpan - oSpan) <= Math.Max(20.0, cSpan * 0.12) &&
                        c.ArcCount == other.ArcCount && c.CircleCount == other.CircleCount)
                    {
                        similarCount++;
                    }
                }
                int detailBonus = (c.Segs.Count >= 2 || c.ArcCount > 0 || c.CircleCount > 0 || c.IsBlockRef) ? 100 : 0;
                int rank = similarCount * 20 + detailBonus + Math.Min(40, c.Segs.Count);
                if (rank > bestRank)
                {
                    bestRank = rank;
                    best = c;
                }
            }
            return best;
        }

        public static List<MatchedFixtureInstance> FindSimilarFixturesInPlan(
            Document doc, SampleFixtureProfile sample, Extents3d? planBounds)
        {
            List<MatchedFixtureInstance> matches = new List<MatchedFixtureInstance>();
            if (doc == null || sample == null) return matches;

            Database db = doc.Database;
            List<GeomBundle> allBlockBundles = new List<GeomBundle>();
            List<GeomBundle> looseEntities = new List<GeomBundle>();
            List<Extents3d> colBoxes = new List<Extents3d>();
            List<Extents3d> wallHatchBoxes = new List<Extents3d>();

            double maxAllowedEntityLen = Math.Max(sample.MaxSingleSegLength * 1.35 + 120.0, sample.MajorSpan * 1.40 + 120.0);

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);

                foreach (ObjectId id in ms)
                {
                    Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null || !ent.Visible) continue;

                    string layUp = (ent.Layer ?? "").Trim().ToUpperInvariant();
                    if (IsSystemOrNonFixtureLayer(layUp, sample.SourceLayers))
                    {
                        continue;
                    }

                    // Nếu có Khung Bao (AI_XD_KHUNG_BAO) -> chỉ xử lý bên trong; không có -> quét tự do trên mặt bằng ModelSpace
                    if (planBounds.HasValue && !IsEntityOverlappingBounds(ent, planBounds.Value, 60.0))
                    {
                        continue;
                    }

                    if (layUp == CadLayoutProcessorService.LayerCot && !sample.SourceLayers.Contains(layUp))
                    {
                        try { colBoxes.Add(ent.GeometricExtents); } catch { }
                        continue;
                    }

                    if (ent is Hatch)
                    {
                        Hatch ht = (Hatch)ent;
                        string patUp = (ht.PatternName ?? "").ToUpperInvariant();
                        if (patUp == "SOLID" || patUp.Contains("ANSI") || patUp.Contains("BRICK") || patUp.Contains("AR-"))
                        {
                            try { wallHatchBoxes.Add(ht.GeometricExtents); } catch { }
                        }
                        continue;
                    }

                    if (ent is DBText || ent is MText || ent is Dimension || ent is Leader || ent is Table || ent is Solid)
                    {
                        continue;
                    }

                    if (ent is BlockReference)
                    {
                        BlockReference br = (BlockReference)ent;
                        if (layUp == CadLayoutProcessorService.LayerCua && !sample.SourceLayers.Contains(layUp)) continue;

                        string effName = GetEffectiveBlockName(br, tr);
                        string effUp = (effName ?? "").ToUpperInvariant();
                        if (!string.Equals(effName, sample.SampleBlockName, StringComparison.OrdinalIgnoreCase))
                        {
                            if (!planBounds.HasValue && (effUp.Contains("DM_LGD") || effUp.Contains("LEGEND") || effUp.Contains("KHUNG_TEN")))
                            {
                                continue;
                            }
                        }

                        try
                        {
                            Extents3d bExt = br.GeometricExtents;
                            double bw = Math.Abs(bExt.MaxPoint.X - bExt.MinPoint.X);
                            double bh = Math.Abs(bExt.MaxPoint.Y - bExt.MinPoint.Y);
                            double bMax = Math.Max(bw, bh);
                            // Giữ cả Block nhỏ lọt lòng (>= 8mm) để ghép cụm lai và loại trừ XREF kiến trúc khổng lồ
                            if (bMax > Math.Max(4500.0, sample.MajorSpan * 1.8) || bMax < 8.0)
                            {
                                continue;
                            }
                        }
                        catch { }

                        GeomBundle brBundle = new GeomBundle
                        {
                            IsBlockRef = true,
                            BlockName = effName,
                            Layer = br.Layer ?? "0"
                        };
                        brBundle.SourceIds.Add(id);
                        brBundle.Layers.Add(brBundle.Layer);
                        ExtractBlockReferenceGeometry(br, Matrix3d.Identity, brBundle, tr, 0);
                        if (brBundle.DensePts.Count > 0 && brBundle.Segs.Count > 0)
                        {
                            allBlockBundles.Add(brBundle);
                        }
                        continue;
                    }

                    if (layUp == CadLayoutProcessorService.LayerCua && sample.ArcCount == 0)
                    {
                        if (ent is Arc && ((Arc)ent).Radius >= 420.0) continue;
                    }

                    GeomBundle lg = new GeomBundle { Layer = ent.Layer ?? "0" };
                    lg.SourceIds.Add(id);
                    lg.Layers.Add(lg.Layer);
                    ExtractSingleEntityIntoBundle(ent, Matrix3d.Identity, lg);
                    if (lg.DensePts.Count == 0 || lg.Segs.Count == 0) continue;

                    double lgSpan = Math.Max(lg.MaxX - lg.MinX, lg.MaxY - lg.MinY);
                    if (lg.MaxSegLen > maxAllowedEntityLen || lgSpan > maxAllowedEntityLen)
                    {
                        continue;
                    }
                    looseEntities.Add(lg);
                }

                tr.Commit();
            }

            // 1. Gom cụm nét rời (chống tường/cột) + HỢP NHẤT VỎ ĐÈN & MINI-BLOCK LỌT LÒNG (VD: LF_Led Tube 60x10)
            List<GeomBundle> filteredLoose = new List<GeomBundle>();
            foreach (var lg in looseEntities)
            {
                if (IsInsideAnyBox2D(lg, colBoxes, 2.0)) continue;
                if (string.Equals(lg.Layer, CadLayoutProcessorService.LayerTuong, StringComparison.OrdinalIgnoreCase) &&
                    lg.MaxSegLen >= 1000.0 &&
                    IsNearAnyBox2D(lg, wallHatchBoxes, 5.0))
                {
                    continue;
                }
                filteredLoose.Add(lg);
            }

            int maxClusterEnts = Math.Max(48, sample.SegCount * 2 + 16);
            HashSet<ObjectId> consumedBlockIds;
            List<GeomBundle> hybridLooseClusters = BuildHybridLooseClusters(
                filteredLoose, allBlockBundles, 5.0, maxClusterEnts, sample.MajorSpan, out consumedBlockIds);

            // 2. So khớp các BlockReference độc lập (chưa bị nuốt vào cụm lai)
            double minStandaloneSpan = Math.Max(15.0, sample.MajorSpan * 0.45);
            foreach (var brb in allBlockBundles)
            {
                if (consumedBlockIds.Contains(brb.SourceIds[0])) continue;
                double bSpan = Math.Max(brb.MaxX - brb.MinX, brb.MaxY - brb.MinY);
                if (bSpan < minStandaloneSpan) continue;

                SampleFixtureProfile sig = ComputeSignatureFromBundle(brb);
                if (sig == null) continue;
                double err;
                if (SignaturesMatch(sig, sample, out err))
                {
                    var inst = AlignAndBuildInstance(brb, sig, sample, err);
                    matches.Add(inst);
                }
            }

            // 3. So khớp các cụm đèn lai / nét rời đã hợp nhất
            foreach (var merged in hybridLooseClusters)
            {
                SampleFixtureProfile sig = ComputeSignatureFromBundle(merged);
                if (sig == null) continue;
                double err;
                if (SignaturesMatch(sig, sample, out err))
                {
                    bool dup = matches.Any(m => m.Center.GetDistanceTo(sig.Center) <= Math.Max(20.0, sample.MinorSpan * 0.25));
                    if (!dup)
                    {
                        matches.Add(AlignAndBuildInstance(merged, sig, sample, err));
                    }
                }
            }

            return matches;
        }

        private static List<GeomBundle> BuildHybridLooseClusters(
            List<GeomBundle> looseEntities,
            List<GeomBundle> blockBundles,
            double touchTol,
            int maxClusterEnts,
            double referenceMajorSpan,
            out HashSet<ObjectId> consumedBlockIds)
        {
            consumedBlockIds = new HashSet<ObjectId>();
            List<List<GeomBundle>> rawGroups = ClusterBundles(looseEntities, touchTol, maxClusterEnts);
            List<GeomBundle> clusters = new List<GeomBundle>();
            for (int i = 0; i < rawGroups.Count; i++)
            {
                clusters.Add(MergeBundleGroup(rawGroups[i]));
            }

            // Sắp xếp vỏ lớn trước -> vỏ nhỏ sau để gộp các nét/mini-block nằm lọt lòng vào vỏ đèn ngoài
            clusters.Sort(delegate(GeomBundle a, GeomBundle b)
            {
                double sa = Math.Max(a.MaxX - a.MinX, a.MaxY - a.MinY);
                double sb = Math.Max(b.MaxX - b.MinX, b.MaxY - b.MinY);
                return sb.CompareTo(sa);
            });

            bool[] mergedLoose = new bool[clusters.Count];
            for (int i = 0; i < clusters.Count; i++)
            {
                if (mergedLoose[i]) continue;
                GeomBundle outer = clusters[i];
                double outerSpan = Math.Max(outer.MaxX - outer.MinX, outer.MaxY - outer.MinY);
                if (referenceMajorSpan > 1.0 && (outerSpan < referenceMajorSpan * 0.45 || outerSpan > referenceMajorSpan * 1.40))
                {
                    continue;
                }

                // A. Hợp nhất các cụm nét rời nhỏ nằm lọt lòng bên trong OBB xoay của vỏ đèn (kể cả có khe hở > 5mm)
                for (int j = i + 1; j < clusters.Count; j++)
                {
                    if (mergedLoose[j]) continue;
                    GeomBundle inner = clusters[j];
                    double innerSpan = Math.Max(inner.MaxX - inner.MinX, inner.MaxY - inner.MinY);
                    if (innerSpan >= outerSpan * 0.96) continue;

                    if (IsBundleInsideOrientedBox(outer, inner, 12.0))
                    {
                        MergeIntoBundle(outer, inner);
                        mergedLoose[j] = true;
                    }
                }

                // B. Hợp nhất các BlockReference nhỏ nằm lọt lòng vỏ đèn (VD: block 60x10 làm ty treo / chấm tròn)
                if (blockBundles != null && blockBundles.Count > 0)
                {
                    for (int k = 0; k < blockBundles.Count; k++)
                    {
                        GeomBundle blk = blockBundles[k];
                        if (blk.SourceIds.Count == 0 || consumedBlockIds.Contains(blk.SourceIds[0])) continue;

                        double blkSpan = Math.Max(blk.MaxX - blk.MinX, blk.MaxY - blk.MinY);
                        if (blkSpan >= outerSpan * 0.96) continue;

                        if (IsBundleInsideOrientedBox(outer, blk, 12.0))
                        {
                            MergeIntoBundle(outer, blk);
                            outer.EmbeddedBlockCount++;
                            for (int s = 0; s < blk.SourceIds.Count; s++)
                            {
                                consumedBlockIds.Add(blk.SourceIds[s]);
                            }
                        }
                    }
                }
            }

            List<GeomBundle> result = new List<GeomBundle>();
            for (int i = 0; i < clusters.Count; i++)
            {
                if (!mergedLoose[i]) result.Add(clusters[i]);
            }
            return result;
        }

        private static bool IsBundleInsideOrientedBox(GeomBundle outer, GeomBundle inner, double pad)
        {
            if (outer == null || inner == null || outer.DensePts.Count == 0 || inner.DensePts.Count == 0)
                return false;

            if (inner.MaxX < outer.MinX - pad || inner.MinX > outer.MaxX + pad ||
                inner.MaxY < outer.MinY - pad || inner.MinY > outer.MaxY + pad)
            {
                return false;
            }

            double cx = 0.0, cy = 0.0;
            for (int i = 0; i < outer.DensePts.Count; i++)
            {
                cx += outer.DensePts[i].X;
                cy += outer.DensePts[i].Y;
            }
            cx /= outer.DensePts.Count;
            cy /= outer.DensePts.Count;

            double sxx = 0.0, syy = 0.0, sxy = 0.0;
            for (int i = 0; i < outer.DensePts.Count; i++)
            {
                double dx = outer.DensePts[i].X - cx;
                double dy = outer.DensePts[i].Y - cy;
                sxx += dx * dx;
                syy += dy * dy;
                sxy += dx * dy;
            }
            double ang = 0.5 * Math.Atan2(2.0 * sxy, sxx - syy);
            double ux = Math.Cos(ang), uy = Math.Sin(ang);
            double vx = -uy, vy = ux;

            double minU = double.MaxValue, maxU = double.MinValue;
            double minV = double.MaxValue, maxV = double.MinValue;
            for (int i = 0; i < outer.DensePts.Count; i++)
            {
                double dx = outer.DensePts[i].X - cx;
                double dy = outer.DensePts[i].Y - cy;
                double pu = dx * ux + dy * uy;
                double pv = dx * vx + dy * vy;
                if (pu < minU) minU = pu; if (pu > maxU) maxU = pu;
                if (pv < minV) minV = pv; if (pv > maxV) maxV = pv;
            }

            double icx = 0.0, icy = 0.0;
            for (int i = 0; i < inner.DensePts.Count; i++)
            {
                icx += inner.DensePts[i].X;
                icy += inner.DensePts[i].Y;
            }
            icx /= inner.DensePts.Count;
            icy /= inner.DensePts.Count;

            double idx = icx - cx, idy = icy - cy;
            double ipu = idx * ux + idy * uy;
            double ipv = idx * vx + idy * vy;
            return ipu >= minU - pad && ipu <= maxU + pad && ipv >= minV - pad && ipv <= maxV + pad;
        }

        private static void MergeIntoBundle(GeomBundle target, GeomBundle add)
        {
            target.SourceIds.AddRange(add.SourceIds);
            target.Segs.AddRange(add.Segs);
            target.DensePts.AddRange(add.DensePts);
            target.ArcCount += add.ArcCount;
            target.CircleCount += add.CircleCount;
            target.TotalLength += add.TotalLength;
            if (add.MaxSegLen > target.MaxSegLen) target.MaxSegLen = add.MaxSegLen;
            if (add.MinX < target.MinX) target.MinX = add.MinX;
            if (add.MinY < target.MinY) target.MinY = add.MinY;
            if (add.MaxX > target.MaxX) target.MaxX = add.MaxX;
            if (add.MaxY > target.MaxY) target.MaxY = add.MaxY;
            foreach (var ly in add.Layers)
            {
                if (!string.IsNullOrEmpty(ly)) target.Layers.Add(ly);
            }
        }

        /// <summary>
        /// Đóng gói từng cụm/block khớp mẫu thành các BlockReference độc lập chia sẻ 1 định nghĩa Block chuẩn
        /// (gốc tại tâm đèn, xoay & mirror khớp chính xác 100% vị trí từng đèn 1).
        /// </summary>
        public static int PackageSimilarFixturesIndividually(
            Document doc, SampleFixtureProfile sample, List<MatchedFixtureInstance> matches,
            string requestedBlockName, string targetLayer, out string finalBlockName)
        {
            finalBlockName = requestedBlockName;
            if (doc == null || sample == null || matches == null || matches.Count == 0) return 0;

            Database db = doc.Database;
            int packagedCount = 0;

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                CadLayoutProcessorService.EnsureStandardLayers(db, tr);
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);

                if (string.IsNullOrEmpty(requestedBlockName))
                {
                    requestedBlockName = string.Format("AI_DEN_{0:F0}x{1:F0}", sample.MajorSpan, sample.MinorSpan);
                }
                string uniqueName = requestedBlockName;
                int suffix = 1;
                while (bt.Has(uniqueName))
                {
                    uniqueName = string.Format("{0}_{1:D2}", requestedBlockName, suffix++);
                }
                finalBlockName = uniqueName;

                // Ma trận đưa hình học đèn mẫu về gốc (0, 0) thẳng hàng theo trục +X
                Matrix3d worldToCanon =
                    Matrix3d.Rotation(-sample.CanonicalAngle, Vector3d.ZAxis, Point3d.Origin) *
                    Matrix3d.Displacement(Point3d.Origin - new Point3d(sample.Center.X, sample.Center.Y, 0));

                BlockTableRecord btrNew = new BlockTableRecord { Name = uniqueName, Origin = Point3d.Origin };
                bt.Add(btrNew);
                tr.AddNewlyCreatedDBObject(btrNew, true);

                Color byLayerColor = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                foreach (ObjectId sId in sample.SampleEntityIds)
                {
                    if (sId.IsNull || sId.IsErased) continue;
                    Entity sEnt = tr.GetObject(sId, OpenMode.ForRead) as Entity;
                    if (sEnt == null) continue;
                    string layUp = (sEnt.Layer ?? "").ToUpperInvariant();
                    if (layUp == CadLayoutProcessorService.LayerKhungBao) continue;

                    AppendTransformedClonesToBlock(sEnt, worldToCanon, btrNew, tr, byLayerColor, 0);
                }

                // Chèn lại từng BlockReference độc lập cho mỗi đèn khớp mẫu và xóa đối tượng cũ
                HashSet<ObjectId> erasedSet = new HashSet<ObjectId>();
                foreach (var m in matches)
                {
                    if (m == null || m.SourceIds == null || m.SourceIds.Count == 0) continue;

                    bool anyValidSource = false;
                    foreach (ObjectId oldId in m.SourceIds)
                    {
                        if (oldId.IsNull || oldId.IsErased || erasedSet.Contains(oldId)) continue;
                        Entity oldEnt = tr.GetObject(oldId, OpenMode.ForWrite) as Entity;
                        if (oldEnt != null && !oldEnt.IsErased)
                        {
                            oldEnt.Erase();
                            erasedSet.Add(oldId);
                            anyValidSource = true;
                        }
                    }

                    if (!anyValidSource) continue;

                    BlockReference newBr = new BlockReference(new Point3d(m.Center.X, m.Center.Y, 0), btrNew.ObjectId);
                    newBr.SetDatabaseDefaults(db);
                    newBr.Rotation = m.Rotation;
                    newBr.ScaleFactors = m.IsMirrored ? new Scale3d(1.0, -1.0, 1.0) : new Scale3d(1.0, 1.0, 1.0);
                    if (!string.IsNullOrEmpty(targetLayer))
                    {
                        newBr.Layer = targetLayer;
                    }
                    ms.AppendEntity(newBr);
                    tr.AddNewlyCreatedDBObject(newBr, true);
                    packagedCount++;
                }

                tr.Commit();
            }

            return packagedCount;
        }

        private static void AppendTransformedClonesToBlock(
            Entity src, Matrix3d worldToCanon, BlockTableRecord targetBtr,
            Transaction tr, Color byLayerColor, int depth)
        {
            if (src == null || depth > 5) return;

            if (src is BlockReference)
            {
                DBObjectCollection exploded = new DBObjectCollection();
                try
                {
                    src.Explode(exploded);
                }
                catch { }

                foreach (DBObject obj in exploded)
                {
                    Entity sub = obj as Entity;
                    if (sub == null)
                    {
                        obj.Dispose();
                        continue;
                    }
                    if (sub is BlockReference)
                    {
                        AppendTransformedClonesToBlock(sub, worldToCanon, targetBtr, tr, byLayerColor, depth + 1);
                        sub.Dispose();
                    }
                    else
                    {
                        try
                        {
                            sub.TransformBy(worldToCanon);
                            sub.Layer = "0";
                            sub.Color = byLayerColor;
                            targetBtr.AppendEntity(sub);
                            tr.AddNewlyCreatedDBObject(sub, true);
                        }
                        catch
                        {
                            sub.Dispose();
                        }
                    }
                }
                return;
            }

            try
            {
                Entity clone = (Entity)src.Clone();
                clone.TransformBy(worldToCanon);
                clone.Layer = "0";
                clone.Color = byLayerColor;
                targetBtr.AppendEntity(clone);
                tr.AddNewlyCreatedDBObject(clone, true);
            }
            catch { }
        }

        private static MatchedFixtureInstance AlignAndBuildInstance(
            GeomBundle b, SampleFixtureProfile sig, SampleFixtureProfile sample, double matchErr)
        {
            double bestRot = sig.CanonicalAngle;
            bool bestMirror = false;
            double bestChamfer = double.MaxValue;

            double[] baseAngles = new double[] { sig.CanonicalAngle, sig.CanonicalAngle + Math.PI };
            bool[] mirrors = new bool[] { false, true };

            foreach (double ang in baseAngles)
            {
                double cs = Math.Cos(ang);
                double sn = Math.Sin(ang);
                foreach (bool mir in mirrors)
                {
                    double sy = mir ? -1.0 : 1.0;
                    double err = ComputeChamferDistanceSq(sample.CanonicalDensePoints, b.DensePts, sig.Center, cs, sn, sy);
                    if (err < bestChamfer)
                    {
                        bestChamfer = err;
                        bestRot = ang;
                        bestMirror = mir;
                    }
                }
            }

            return new MatchedFixtureInstance
            {
                SourceIds = new List<ObjectId>(b.SourceIds),
                IsBlockReference = b.IsBlockRef,
                OriginalBlockName = b.BlockName,
                OriginalLayer = b.Layer,
                Center = sig.Center,
                Rotation = bestRot,
                IsMirrored = bestMirror,
                MatchScore = matchErr
            };
        }

        private static double ComputeChamferDistanceSq(
            List<Point2d> canonPts, List<Point2d> targetPts,
            Point2d center, double cs, double sn, double sy)
        {
            if (canonPts == null || targetPts == null || canonPts.Count == 0 || targetPts.Count == 0)
                return double.MaxValue;

            int stepA = Math.Max(1, canonPts.Count / 36);
            int stepB = Math.Max(1, targetPts.Count / 36);

            List<Point2d> transformed = new List<Point2d>();
            for (int i = 0; i < canonPts.Count; i += stepA)
            {
                Point2d q = canonPts[i];
                double qy = sy * q.Y;
                double wx = center.X + (q.X * cs - qy * sn);
                double wy = center.Y + (q.X * sn + qy * cs);
                transformed.Add(new Point2d(wx, wy));
            }

            double sum = 0.0;
            for (int i = 0; i < transformed.Count; i++)
            {
                Point2d tp = transformed[i];
                double minD2 = double.MaxValue;
                for (int j = 0; j < targetPts.Count; j += stepB)
                {
                    double dx = tp.X - targetPts[j].X;
                    double dy = tp.Y - targetPts[j].Y;
                    double d2 = dx * dx + dy * dy;
                    if (d2 < minD2) minD2 = d2;
                }
                sum += minD2;
            }
            return sum / Math.Max(1, transformed.Count);
        }

        private static SampleFixtureProfile ComputeSignatureFromBundle(GeomBundle b)
        {
            if (b == null || b.DensePts.Count == 0 || b.Segs.Count == 0) return null;

            double cx = 0.0, cy = 0.0;
            foreach (var p in b.DensePts) { cx += p.X; cy += p.Y; }
            cx /= b.DensePts.Count;
            cy /= b.DensePts.Count;
            Point2d center = new Point2d(cx, cy);

            double sxx = 0.0, syy = 0.0, sxy = 0.0;
            foreach (var p in b.DensePts)
            {
                double dx = p.X - cx, dy = p.Y - cy;
                sxx += dx * dx;
                syy += dy * dy;
                sxy += dx * dy;
            }
            double angle = 0.5 * Math.Atan2(2.0 * sxy, sxx - syy);
            Vector2d uAxis = new Vector2d(Math.Cos(angle), Math.Sin(angle));
            Vector2d vAxis = new Vector2d(-uAxis.Y, uAxis.X);

            double minU = double.MaxValue, maxU = double.MinValue;
            double minV = double.MaxValue, maxV = double.MinValue;
            foreach (var p in b.DensePts)
            {
                double dx = p.X - cx, dy = p.Y - cy;
                double pu = dx * uAxis.X + dy * uAxis.Y;
                double pv = dx * vAxis.X + dy * vAxis.Y;
                if (pu < minU) minU = pu; if (pu > maxU) maxU = pu;
                if (pv < minV) minV = pv; if (pv > maxV) maxV = pv;
            }

            double spanU = maxU - minU;
            double spanV = maxV - minV;
            if (spanV > spanU)
            {
                angle += Math.PI * 0.5;
                double tmp = spanU; spanU = spanV; spanV = tmp;
            }

            List<double> sortedLens = new List<double>(b.Segs.Count);
            List<double> radials = new List<double>(b.Segs.Count);
            foreach (var sg in b.Segs)
            {
                sortedLens.Add(Math.Round(sg.Item3, 1));
                double mx = (sg.Item1.X + sg.Item2.X) * 0.5;
                double my = (sg.Item1.Y + sg.Item2.Y) * 0.5;
                double rx = mx - cx, ry = my - cy;
                radials.Add(Math.Round(Math.Sqrt(rx * rx + ry * ry), 1));
            }
            sortedLens.Sort((a, c) => c.CompareTo(a));
            radials.Sort((a, c) => c.CompareTo(a));

            return new SampleFixtureProfile
            {
                Center = center,
                CanonicalAngle = angle,
                MajorSpan = Math.Round(spanU, 1),
                MinorSpan = Math.Round(spanV, 1),
                MaxSingleSegLength = Math.Round(b.MaxSegLen, 1),
                TotalLength = Math.Round(b.TotalLength, 1),
                SegCount = b.Segs.Count,
                ArcCount = b.ArcCount,
                CircleCount = b.CircleCount,
                SortedSegLengths = sortedLens,
                SortedRadialDistances = radials
            };
        }

        private static bool SignaturesMatch(SampleFixtureProfile a, SampleFixtureProfile b, out double errScore)
        {
            errScore = double.MaxValue;
            if (a == null || b == null) return false;
            if (a.ArcCount != b.ArcCount || a.CircleCount != b.CircleCount) return false;

            int maxSegs = Math.Max(a.SegCount, b.SegCount);
            if (Math.Abs(a.SegCount - b.SegCount) > Math.Max(1, (int)Math.Round(maxSegs * 0.12))) return false;

            double majTol = Math.Max(15.0, b.MajorSpan * 0.08);
            double minTol = Math.Max(15.0, b.MinorSpan * 0.08);
            if (Math.Abs(a.MajorSpan - b.MajorSpan) > majTol) return false;
            if (Math.Abs(a.MinorSpan - b.MinorSpan) > minTol) return false;

            double totTol = Math.Max(25.0, b.TotalLength * 0.10);
            if (Math.Abs(a.TotalLength - b.TotalLength) > totTol) return false;

            double segDiff = CompareFeatureLists(a.SortedSegLengths, b.SortedSegLengths);
            if (segDiff > 0.12) return false;

            double radDiff = CompareFeatureLists(a.SortedRadialDistances, b.SortedRadialDistances);
            if (radDiff > 0.14) return false;

            errScore = Math.Abs(a.MajorSpan - b.MajorSpan) / Math.Max(1.0, b.MajorSpan)
                     + Math.Abs(a.TotalLength - b.TotalLength) / Math.Max(1.0, b.TotalLength)
                     + segDiff + radDiff;
            return true;
        }

        private static double CompareFeatureLists(List<double> a, List<double> b)
        {
            if (a == null || b == null || a.Count == 0 || b.Count == 0) return 1.0;
            int n = Math.Min(24, Math.Min(a.Count, b.Count));
            double sumRel = 0.0;
            for (int k = 0; k < n; k++)
            {
                int ia = (int)Math.Floor((double)k * a.Count / n);
                int ib = (int)Math.Floor((double)k * b.Count / n);
                double va = a[Math.Min(ia, a.Count - 1)];
                double vb = b[Math.Min(ib, b.Count - 1)];
                double denom = Math.Max(15.0, Math.Max(va, vb));
                sumRel += Math.Abs(va - vb) / denom;
            }
            return sumRel / n;
        }

        private static string GetEffectiveBlockName(BlockReference br, Transaction tr)
        {
            try
            {
                if (br.IsDynamicBlock)
                {
                    BlockTableRecord btr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (btr != null) return btr.Name;
                }
            }
            catch { }
            return br.Name ?? "";
        }

        private static void ExtractBlockReferenceGeometry(
            BlockReference br, Matrix3d parentMat, GeomBundle bundle, Transaction tr, int depth)
        {
            if (br == null || depth > 6) return;
            Matrix3d mat = parentMat * br.BlockTransform;
            BlockTableRecord btr = null;
            try { btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord; }
            catch { }
            if (btr == null) return;

            foreach (ObjectId id in btr)
            {
                Entity sub = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (sub == null || !sub.Visible) continue;
                if (sub is BlockReference)
                {
                    ExtractBlockReferenceGeometry((BlockReference)sub, mat, bundle, tr, depth + 1);
                }
                else
                {
                    ExtractSingleEntityIntoBundle(sub, mat, bundle);
                }
            }
        }

        private static void ExtractSingleEntityIntoBundle(Entity ent, Matrix3d mat, GeomBundle bundle)
        {
            if (ent == null) return;

            if (ent is Line)
            {
                Line ln = (Line)ent;
                Point3d p1 = ln.StartPoint.TransformBy(mat);
                Point3d p2 = ln.EndPoint.TransformBy(mat);
                AddLinearSeg(bundle, new Point2d(p1.X, p1.Y), new Point2d(p2.X, p2.Y));
            }
            else if (ent is Polyline)
            {
                Polyline pl = (Polyline)ent;
                for (int i = 0; i < pl.NumberOfVertices; i++)
                {
                    int next = (i + 1) % pl.NumberOfVertices;
                    if (next == 0 && !pl.Closed) break;
                    Point3d wp1 = pl.GetPoint3dAt(i).TransformBy(mat);
                    Point3d wp2 = pl.GetPoint3dAt(next).TransformBy(mat);
                    double bulge = pl.GetBulgeAt(i);
                    Point2d a = new Point2d(wp1.X, wp1.Y);
                    Point2d b = new Point2d(wp2.X, wp2.Y);
                    double chord = a.GetDistanceTo(b);
                    if (Math.Abs(bulge) > 1e-4 && chord > 0.5)
                    {
                        bundle.ArcCount++;
                        double theta = 4.0 * Math.Atan(Math.Abs(bulge));
                        double r = chord / (2.0 * Math.Sin(theta * 0.5));
                        double arcLen = r * theta;
                        bundle.Segs.Add(Tuple.Create(a, b, arcLen));
                        bundle.TotalLength += arcLen;
                        if (arcLen > bundle.MaxSegLen) bundle.MaxSegLen = arcLen;
                        try
                        {
                            CircularArc2d ca = pl.GetArcSegment2dAt(i);
                            for (int k = 0; k <= 4; k++)
                            {
                                Point2d sp = ca.EvaluatePoint((double)k / 4.0);
                                Point3d ws = new Point3d(sp.X, sp.Y, 0).TransformBy(mat);
                                AddDensePt(bundle, new Point2d(ws.X, ws.Y));
                            }
                        }
                        catch
                        {
                            AddDenseSegPts(bundle, a, b);
                        }
                    }
                    else
                    {
                        AddLinearSeg(bundle, a, b);
                    }
                }
            }
            else if (ent is Arc)
            {
                Arc arc = (Arc)ent;
                bundle.ArcCount++;
                Point3d ps = arc.StartPoint.TransformBy(mat);
                Point3d pe = arc.EndPoint.TransformBy(mat);
                Point3d pc = arc.Center.TransformBy(mat);
                double len = ps.DistanceTo(pe);
                try { len = Math.Abs(arc.Length) * GetScaleEstimate(mat); }
                catch { }
                if (len < 0.5) return;

                Point2d a = new Point2d(ps.X, ps.Y);
                Point2d b = new Point2d(pe.X, pe.Y);
                bundle.Segs.Add(Tuple.Create(a, b, len));
                bundle.TotalLength += len;
                if (len > bundle.MaxSegLen) bundle.MaxSegLen = len;
                AddDensePt(bundle, new Point2d(pc.X, pc.Y));

                double sa = arc.StartAngle, ea = arc.EndAngle;
                if (ea < sa) ea += 2.0 * Math.PI;
                for (int k = 0; k <= 5; k++)
                {
                    try
                    {
                        double param = arc.StartParam + (arc.EndParam - arc.StartParam) * k / 5.0;
                        Point3d pt = arc.GetPointAtParameter(param).TransformBy(mat);
                        AddDensePt(bundle, new Point2d(pt.X, pt.Y));
                    }
                    catch { }
                }
            }
            else if (ent is Circle)
            {
                Circle c = (Circle)ent;
                bundle.CircleCount++;
                Point3d pc = c.Center.TransformBy(mat);
                double r = c.Radius * GetScaleEstimate(mat);
                double len = 2.0 * Math.PI * r;
                Point2d cp = new Point2d(pc.X, pc.Y);
                bundle.Segs.Add(Tuple.Create(new Point2d(cp.X - r, cp.Y), new Point2d(cp.X + r, cp.Y), len));
                bundle.TotalLength += len;
                if (len > bundle.MaxSegLen) bundle.MaxSegLen = len;
                for (int k = 0; k < 6; k++)
                {
                    double ang = k * Math.PI / 3.0;
                    AddDensePt(bundle, new Point2d(cp.X + r * Math.Cos(ang), cp.Y + r * Math.Sin(ang)));
                }
                AddDensePt(bundle, cp);
            }
            else if (ent is Curve)
            {
                Curve cv = (Curve)ent;
                try
                {
                    double len = Math.Abs(cv.GetDistanceAtParameter(cv.EndParam) - cv.GetDistanceAtParameter(cv.StartParam)) * GetScaleEstimate(mat);
                    if (len < 0.5) return;
                    Point3d p1 = cv.StartPoint.TransformBy(mat);
                    Point3d p2 = cv.EndPoint.TransformBy(mat);
                    Point2d a = new Point2d(p1.X, p1.Y);
                    Point2d b = new Point2d(p2.X, p2.Y);
                    bundle.Segs.Add(Tuple.Create(a, b, len));
                    bundle.TotalLength += len;
                    if (len > bundle.MaxSegLen) bundle.MaxSegLen = len;
                    for (int k = 0; k <= 4; k++)
                    {
                        double prm = cv.StartParam + (cv.EndParam - cv.StartParam) * k / 4.0;
                        Point3d pt = cv.GetPointAtParameter(prm).TransformBy(mat);
                        AddDensePt(bundle, new Point2d(pt.X, pt.Y));
                    }
                }
                catch { }
            }
        }

        private static void AddLinearSeg(GeomBundle bundle, Point2d a, Point2d b)
        {
            double len = a.GetDistanceTo(b);
            if (len < 0.5) return;
            bundle.Segs.Add(Tuple.Create(a, b, len));
            bundle.TotalLength += len;
            if (len > bundle.MaxSegLen) bundle.MaxSegLen = len;
            AddDenseSegPts(bundle, a, b);
        }

        private static void AddDenseSegPts(GeomBundle bundle, Point2d a, Point2d b)
        {
            AddDensePt(bundle, a);
            AddDensePt(bundle, new Point2d((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5));
            AddDensePt(bundle, b);
        }

        private static void AddDensePt(GeomBundle bundle, Point2d p)
        {
            bundle.DensePts.Add(p);
            if (p.X < bundle.MinX) bundle.MinX = p.X;
            if (p.Y < bundle.MinY) bundle.MinY = p.Y;
            if (p.X > bundle.MaxX) bundle.MaxX = p.X;
            if (p.Y > bundle.MaxY) bundle.MaxY = p.Y;
        }

        private static double GetScaleEstimate(Matrix3d mat)
        {
            Vector3d ex = Vector3d.XAxis.TransformBy(mat);
            Vector3d ey = Vector3d.YAxis.TransformBy(mat);
            double s = (ex.Length + ey.Length) * 0.5;
            return s > 1e-4 ? s : 1.0;
        }

        private static List<List<GeomBundle>> ClusterBundles(
            List<GeomBundle> items, double touchTol, int maxSize)
        {
            List<List<GeomBundle>> res = new List<List<GeomBundle>>();
            if (items == null || items.Count == 0) return res;

            bool[] vis = new bool[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                if (vis[i]) continue;
                vis[i] = true;
                List<GeomBundle> comp = new List<GeomBundle> { items[i] };
                Queue<int> q = new Queue<int>();
                q.Enqueue(i);

                while (q.Count > 0 && comp.Count < maxSize)
                {
                    int curIdx = q.Dequeue();
                    var cur = items[curIdx];
                    for (int j = 0; j < items.Count; j++)
                    {
                        if (vis[j]) continue;
                        var nxt = items[j];
                        if (nxt.MaxX < cur.MinX - touchTol || nxt.MinX > cur.MaxX + touchTol ||
                            nxt.MaxY < cur.MinY - touchTol || nxt.MinY > cur.MaxY + touchTol)
                        {
                            continue;
                        }
                        if (BundlesTouch(cur, nxt, touchTol))
                        {
                            vis[j] = true;
                            comp.Add(nxt);
                            q.Enqueue(j);
                            if (comp.Count >= maxSize) break;
                        }
                    }
                }
                res.Add(comp);
            }
            return res;
        }

        private static bool BundlesTouch(GeomBundle a, GeomBundle b, double tol)
        {
            foreach (var sa in a.Segs)
            {
                foreach (var sb in b.Segs)
                {
                    if (ArchitecturalKnowledgeService.DistanceSegmentToSegment2D(sa.Item1, sa.Item2, sb.Item1, sb.Item2) <= tol)
                        return true;
                }
            }
            return false;
        }

        private static GeomBundle MergeBundleGroup(List<GeomBundle> group)
        {
            GeomBundle m = new GeomBundle();
            foreach (var g in group)
            {
                MergeIntoBundle(m, g);
            }
            return m;
        }

        private static bool IsEntityOverlappingBounds(Entity ent, Extents3d bounds, double tol)
        {
            try
            {
                Extents3d ext = ent.GeometricExtents;
                return ext.MaxPoint.X >= bounds.MinPoint.X - tol && ext.MinPoint.X <= bounds.MaxPoint.X + tol &&
                       ext.MaxPoint.Y >= bounds.MinPoint.Y - tol && ext.MinPoint.Y <= bounds.MaxPoint.Y + tol;
            }
            catch { return true; }
        }

        private static bool IsInsideAnyBox2D(GeomBundle g, List<Extents3d> boxes, double tol)
        {
            double cx = (g.MinX + g.MaxX) * 0.5;
            double cy = (g.MinY + g.MaxY) * 0.5;
            foreach (var b in boxes)
            {
                if (cx >= b.MinPoint.X - tol && cx <= b.MaxPoint.X + tol &&
                    cy >= b.MinPoint.Y - tol && cy <= b.MaxPoint.Y + tol)
                    return true;
            }
            return false;
        }

        private static bool IsNearAnyBox2D(GeomBundle g, List<Extents3d> boxes, double tol)
        {
            foreach (var b in boxes)
            {
                if (g.MaxX >= b.MinPoint.X - tol && g.MinX <= b.MaxPoint.X + tol &&
                    g.MaxY >= b.MinPoint.Y - tol && g.MinY <= b.MaxPoint.Y + tol)
                    return true;
            }
            return false;
        }
    }
}
