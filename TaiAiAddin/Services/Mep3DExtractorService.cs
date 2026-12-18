using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    public static class Mep3DExtractorService
    {
        public const string RegAppMep3D = "NTT_MEP3D_DATA";
        public const string Layer3DLod300 = "NTT_3D_LOD300";
        private const string RegAppConduit = "NTT_CONDUIT_DATA";
        private const int MaxArchSegments = 6000;

        #region Public API — Trích xuất 3D từ AutoCAD (Main Thread -> POCO)

        public static Mep3DSceneData ExtractSceneFromActiveDocument(Mep3DSceneSettings settings, List<ObjectId> selectedIds)
        {
            if (settings == null) settings = new Mep3DSceneSettings();
            Mep3DSceneData scene = new Mep3DSceneData();
            scene.Settings = settings;
            scene.ExtractedAt = DateTime.Now;

            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return scene;

            scene.DrawingName = System.IO.Path.GetFileName(doc.Name);
            Database db = doc.Database;

            List<TextHint> textHints = new List<TextHint>();
            List<Mep3DSegment> rawArchSegments = new List<Mep3DSegment>();
            HashSet<long> processedHandles = new HashSet<long>();
            int itemSeq = 0;

            using (DocumentLock docLock = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                // Thu thập danh sách ObjectId cần duyệt
                List<ObjectId> idsToScan = new List<ObjectId>();
                if (selectedIds != null && selectedIds.Count > 0)
                {
                    idsToScan.AddRange(selectedIds);
                }
                else
                {
                    foreach (ObjectId id in ms)
                    {
                        idsToScan.Add(id);
                    }
                }

                // Bước 1: Quét nhanh các nhãn Text/MText (kích thước WxH, DN, EL) để bổ sung kích thước ống gió / PCCC / CTN
                foreach (ObjectId id in idsToScan)
                {
                    if (id.IsNull || id.IsErased) continue;
                    Entity ent = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                    if (ent == null || !ent.Visible) continue;

                    MText mt = ent as MText;
                    if (mt != null)
                    {
                        TextHint hint = ParseTextHint(mt.Text, mt.Location, ent.Layer);
                        if (hint != null) textHints.Add(hint);
                        continue;
                    }
                    DBText dt = ent as DBText;
                    if (dt != null)
                    {
                        TextHint hint = ParseTextHint(dt.TextString, dt.Position, ent.Layer);
                        if (hint != null) textHints.Add(hint);
                    }
                }

                // Bước 2: Quét tất cả đối tượng MEP & Nền 2D kiến trúc
                foreach (ObjectId id in idsToScan)
                {
                    if (id.IsNull || id.IsErased) continue;
                    Entity ent = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                    if (ent == null || !ent.Visible) continue;

                    long hVal = ent.Handle.Value;
                    if (processedHandles.Contains(hVal)) continue;
                    processedHandles.Add(hVal);

                    if (ent is MText || ent is DBText || ent is Dimension || ent is Hatch || ent is Table)
                        continue;

                    // Kiểm tra override 3D XData (nếu kỹ sư đã gán/chỉnh cao độ trực tiếp)
                    Mep3DOverride ov;
                    bool hasOv = TryReadMep3DOverride(ent, out ov);

                    // 2A. Thử trích xuất BlockReference
                    BlockReference bref = ent as BlockReference;
                    if (bref != null)
                    {
                        List<Mep3DItem> blkItems = TryExtractBlockEntity(tr, bref, settings, hasOv ? ov : null, textHints, ref itemSeq);
                        if (blkItems != null && blkItems.Count > 0)
                        {
                            CableTrayParams tmcMatP;
                            if (CableTrayService.TryReadTmcXData(bref, out tmcMatP) && tmcMatP != null)
                            {
                                string mTag = tmcMatP.MaterialCode;
                                string mCol = string.IsNullOrEmpty(tmcMatP.StdColorHex) ? "#CBD5E1" : tmcMatP.StdColorHex;
                                string mDisp = tmcMatP.MaterialShortLabel;
                                for (int bi = 0; bi < blkItems.Count; bi++)
                                {
                                    Mep3DItem item = blkItems[bi];
                                    if (item != null && item.System == Mep3DSystem.CableTray && item.LodKind != ElectricalLod300Kind.TraySupportUnistrut)
                                    {
                                        item.MaterialTag = mTag;
                                        item.MaterialColorHex = mCol;
                                        if (!string.IsNullOrEmpty(item.SubType) && !item.SubType.Contains("["))
                                            item.SubType = item.SubType + " [" + mDisp + "]";
                                    }
                                }
                            }
                            double rollDeg = ReadRollDeg(bref);
                            if (Math.Abs(rollDeg) > 0.1)
                            {
                                for (int ri = 0; ri < blkItems.Count; ri++)
                                {
                                    if (blkItems[ri] != null && blkItems[ri].System == Mep3DSystem.CableTray)
                                        blkItems[ri].RollDeg = rollDeg;
                                }
                            }
                            scene.Items.AddRange(blkItems);
                            continue;
                        }
                        continue;
                    }

                    // 2B. Thử trích xuất Curve (Polyline, Line, Arc, Circle)
                    Curve cv = ent as Curve;
                    if (cv != null)
                    {
                        Mep3DItem mepItem = TryExtractCurveEntity(cv, settings, textHints, hasOv ? ov : null, ref itemSeq);
                        if (mepItem != null)
                        {
                            scene.Items.Add(mepItem);
                            continue;
                        }

                        // Nếu không phải MEP -> gom vào nền kiến trúc 2D Z=0
                        if (settings.IncludeArchitecture2D && rawArchSegments.Count < MaxArchSegments * 2)
                        {
                            CollectArchSegments(cv, rawArchSegments);
                        }
                    }
                }

                tr.Commit();
            }

            // Bước 2.5: Kế thừa loại TMC (Tray đột lỗ / Ladder / Trunking) & cao độ từ đoạn thẳng lân cận cho các Co/Tê cũ chưa gắn XData
            PropagateTmcFittingTypes(scene.Items);
            AlignPlumbingFittingsToPipes(scene.Items);
            ConnectRiserExitsToHorizontalTrays(scene.Items);
            SplitVerticalShaftsAtWallFittings(scene.Items);
            AlignConduitsConnectedToTrays(scene.Items);
            AlignPullBoxesToTouchingConnectors(scene.Items);
            SmoothVerticalConduitElbows(scene.Items);

            // Bước 3: Chuẩn hóa Bounding Box, tâm gốc OriginX/OriginY (chống giật tọa độ VN2000) & lọc nền 2D gần vùng MEP
            FinalizeBoundsAndArchLines(scene, rawArchSegments);

            return scene;
        }

        /// <summary>
        /// Bo cung tròn 3D mượt (bán kính R = 6×D) tại các đỉnh gãy khúc của đường tim ống (Đá Z 45°).
        /// </summary>
        private static List<Mep3DPoint> Fillet3DPolyline(List<Mep3DPoint> pts, double radiusMm, int arcSteps)
        {
            if (pts == null || pts.Count < 3 || radiusMm < 5.0) return pts;
            if (arcSteps < 4) arcSteps = 8;
            List<Mep3DPoint> res = new List<Mep3DPoint>();
            res.Add(pts[0]);

            for (int i = 1; i < pts.Count - 1; i++)
            {
                Mep3DPoint a = pts[i - 1];
                Mep3DPoint b = pts[i];
                Mep3DPoint c = pts[i + 1];

                double v1x = a.X - b.X, v1y = a.Y - b.Y, v1z = a.Z - b.Z;
                double v2x = c.X - b.X, v2y = c.Y - b.Y, v2z = c.Z - b.Z;
                double l1 = Math.Sqrt(v1x * v1x + v1y * v1y + v1z * v1z);
                double l2 = Math.Sqrt(v2x * v2x + v2y * v2y + v2z * v2z);
                if (l1 < 5.0 || l2 < 5.0) { res.Add(b); continue; }

                double u1x = v1x / l1, u1y = v1y / l1, u1z = v1z / l1;
                double u2x = v2x / l2, u2y = v2y / l2, u2z = v2z / l2;
                double cosA = u1x * u2x + u1y * u2y + u1z * u2z;
                if (cosA > 0.998 || cosA < -0.998) { res.Add(b); continue; }

                double theta = Math.Acos(cosA);
                double halfTan = Math.Tan(theta * 0.5);
                if (halfTan < 1e-4) { res.Add(b); continue; }

                double t = radiusMm / halfTan;
                double maxT = 0.45 * Math.Min(l1, l2);
                double effR = radiusMm;
                if (t > maxT)
                {
                    t = maxT;
                    effR = t * halfTan;
                }
                if (effR < 5.0) { res.Add(b); continue; }

                double t1x = b.X + u1x * t, t1y = b.Y + u1y * t, t1z = b.Z + u1z * t;
                double t2x = b.X + u2x * t, t2y = b.Y + u2y * t, t2z = b.Z + u2z * t;

                double bx = u1x + u2x, by = u1y + u2y, bz = u1z + u2z;
                double bLen = Math.Sqrt(bx * bx + by * by + bz * bz);
                if (bLen < 1e-6) { res.Add(b); continue; }
                bx /= bLen; by /= bLen; bz /= bLen;

                double distO = effR / Math.Sin(theta * 0.5);
                double ox = b.X + bx * distO, oy = b.Y + by * distO, oz = b.Z + bz * distO;

                double r1x = t1x - ox, r1y = t1y - oy, r1z = t1z - oz;
                double r2x = t2x - ox, r2y = t2y - oy, r2z = t2z - oz;
                double e1x = r1x / effR, e1y = r1y / effR, e1z = r1z / effR;
                double proj = r2x * e1x + r2y * e1y + r2z * e1z;
                double p2x = r2x - e1x * proj, p2y = r2y - e1y * proj, p2z = r2z - e1z * proj;
                double p2Len = Math.Sqrt(p2x * p2x + p2y * p2y + p2z * p2z);
                if (p2Len < 1e-6) { res.Add(b); continue; }
                double e2x = p2x / p2Len, e2y = p2y / p2Len, e2z = p2z / p2Len;

                double dotR = (r1x * r2x + r1y * r2y + r1z * r2z) / (effR * effR);
                if (dotR > 1.0) dotR = 1.0; else if (dotR < -1.0) dotR = -1.0;
                double sweep = Math.Acos(dotR);

                for (int s = 0; s <= arcSteps; s++)
                {
                    double ang = sweep * s / arcSteps;
                    double ca = Math.Cos(ang), sa = Math.Sin(ang);
                    res.Add(new Mep3DPoint(
                        ox + (e1x * ca + e2x * sa) * effR,
                        oy + (e1y * ca + e2y * sa) * effR,
                        oz + (e1z * ca + e2z * sa) * effR));
                }
            }

            res.Add(pts[pts.Count - 1]);
            return res;
        }

        /// <summary>
        /// Bo cung tròn 90° mượt (R = 6×D) tại các điểm nối giữa ống điện ngang và ống đứng NTT_OngLenXuong_*.
        /// </summary>
        private static void SmoothVerticalConduitElbows(List<Mep3DItem> items)
        {
            if (items == null || items.Count < 2) return;
            for (int i = 0; i < items.Count; i++)
            {
                Mep3DItem vItem = items[i];
                if (vItem == null || vItem.System != Mep3DSystem.ElectricalConduit || vItem.PathPoints == null || vItem.PathPoints.Count != 2)
                    continue;
                string vBlk = (vItem.BlockName ?? "").ToUpperInvariant();
                if (!vBlk.StartsWith("NTT_ONGLENXUONG_")) continue;

                Mep3DPoint p0 = vItem.PathPoints[0];
                Mep3DPoint p1 = vItem.PathPoints[1];

                // Nếu ống đứng cắm thẳng vào tâm hộp gắn tường (IsWallMounted) HOẶC Ổ cắm / Công tắc (SocketWall / SwitchWall)
                // -> căn đầu cắm khít mép ĐÁY (nếu đi từ dưới lên) hoặc mép ĐỈNH (nếu đi từ trên xuống) -> 0 VA CHẠM ĐỎ!
                for (int bIdx = 0; bIdx < items.Count; bIdx++)
                {
                    Mep3DItem box = items[bIdx];
                    if (box == null || box.Center == null) continue;
                    bool isSocketOrSwitch = (box.LodKind == ElectricalLod300Kind.SocketWall || box.LodKind == ElectricalLod300Kind.SwitchWall);
                    if (!box.IsWallMounted && !isSocketOrSwitch) continue;
                    double bxy = Math.Sqrt((box.Center.X - p0.X) * (box.Center.X - p0.X) + (box.Center.Y - p0.Y) * (box.Center.Y - p0.Y));
                    if (bxy <= Math.Max(55.0, box.WidthMm * 0.55))
                    {
                        bool end1Closer = Math.Abs(p1.Z - box.ElevationMm) <= Math.Abs(p0.Z - box.ElevationMm);
                        double zOther = end1Closer ? p0.Z : p1.Z;
                        double halfH = Math.Max(30.0, box.HeightMm * 0.5);
                        double zSnap = (zOther < box.ElevationMm)
                            ? (box.ElevationMm - halfH - 2.0) // Đi từ dưới sàn lên -> chạm khít mép đáy ổ cắm
                            : (box.ElevationMm + halfH + 2.0); // Đi từ trên trần xuống -> chạm khít mép đỉnh ổ cắm/công tắc
                        if (end1Closer) p1.Z = zSnap;
                        else p0.Z = zSnap;
                        vItem.LengthMm = Math.Abs(p1.Z - p0.Z);
                        ComputeItemBounds(vItem);
                        break;
                    }
                }

                double vLen = Math.Abs(p1.Z - p0.Z);
                if (vLen < 60.0) continue;

                double targetR = Math.Max(60.0, vItem.DiameterMm * 6.0);
                double xyTol = Math.Max(45.0, vItem.DiameterMm * 2.5);
                double zTol = Math.Max(60.0, vItem.DiameterMm * 2.5);

                List<Mep3DPoint> startArc = null;
                List<Mep3DPoint> endArc = null;
                Mep3DItem mergeStartH = null;
                int mergeStartTouchIdx = -1;
                Mep3DItem mergeEndH = null;
                int mergeEndTouchIdx = -1;

                for (int endIdx = 0; endIdx < 2; endIdx++)
                {
                    Mep3DPoint pEnd = (endIdx == 0) ? p0 : p1;
                    Mep3DPoint pOther = (endIdx == 0) ? p1 : p0;
                    double uvz = (pOther.Z > pEnd.Z) ? 1.0 : -1.0;

                    // Nếu ngay tại đầu ống đứng (pEnd) đã có Hộp chia ngả V240 / Hộp thép tròn -> KHÔNG uốn cong bẻ cua đè qua Box!
                    // Giữ ống đứng ĐI THẲNG TỪ TÂM NẮP/ĐÁY HỘP CHIA NGẢ (chuẩn thi công thực tế)!
                    bool hasJunctionBoxAtEnd = false;
                    for (int bxIdx = 0; bxIdx < items.Count; bxIdx++)
                    {
                        Mep3DItem bx = items[bxIdx];
                        if (bx == null || bx.Center == null || bx.System != Mep3DSystem.ElectricalConduit) continue;
                        string bxBlk = (bx.BlockName ?? "").ToUpperInvariant();
                        if (!bxBlk.StartsWith("NTT_BOXCHIANGA") && !bxBlk.StartsWith("NTT_THEP_BOXTRON") && !bxBlk.StartsWith("NTT-BOX-"))
                            continue;
                        double dxy = Math.Sqrt((bx.Center.X - pEnd.X) * (bx.Center.X - pEnd.X) + (bx.Center.Y - pEnd.Y) * (bx.Center.Y - pEnd.Y));
                        double dz = Math.Abs(bx.Center.Z - pEnd.Z);
                        if (dxy <= 65.0 && dz <= 65.0)
                        {
                            hasJunctionBoxAtEnd = true;
                            pEnd.Z = bx.Center.Z + uvz * 22.0; // Bắt đầu khít mặt trên/dưới hộp V240
                            vItem.LengthMm = Math.Abs(p1.Z - p0.Z);
                            ComputeItemBounds(vItem);
                            break;
                        }
                    }
                    if (hasJunctionBoxAtEnd) continue;

                    Mep3DItem bestHItem = null;
                    int bestTouchIdx = -1;
                    int bestAdjIdx = -1;
                    double bestScore = 1e18;

                    for (int j = 0; j < items.Count; j++)
                    {
                        if (j == i) continue;
                        Mep3DItem hItem = items[j];
                        if (hItem == null || hItem.System != Mep3DSystem.ElectricalConduit || hItem.PathPoints == null || hItem.PathPoints.Count < 2)
                            continue;
                        string hBlk = (hItem.BlockName ?? "").ToUpperInvariant();
                        if (hBlk.StartsWith("NTT_ONGLENXUONG_")) continue;

                        Mep3DPoint hStart = hItem.PathPoints[0];
                        Mep3DPoint hEnd = hItem.PathPoints[hItem.PathPoints.Count - 1];
                        double d0xy = Math.Sqrt((hStart.X - pEnd.X) * (hStart.X - pEnd.X) + (hStart.Y - pEnd.Y) * (hStart.Y - pEnd.Y));
                        double d0z = Math.Abs(hStart.Z - pEnd.Z);
                        if (d0xy <= xyTol && d0z <= zTol)
                        {
                            double sc = d0xy + d0z * 0.5;
                            if (sc < bestScore) { bestScore = sc; bestHItem = hItem; bestTouchIdx = 0; bestAdjIdx = 1; }
                        }
                        double d1xy = Math.Sqrt((hEnd.X - pEnd.X) * (hEnd.X - pEnd.X) + (hEnd.Y - pEnd.Y) * (hEnd.Y - pEnd.Y));
                        double d1z = Math.Abs(hEnd.Z - pEnd.Z);
                        if (d1xy <= xyTol && d1z <= zTol)
                        {
                            double sc = d1xy + d1z * 0.5;
                            if (sc < bestScore) { bestScore = sc; bestHItem = hItem; bestTouchIdx = hItem.PathPoints.Count - 1; bestAdjIdx = hItem.PathPoints.Count - 2; }
                        }
                    }

                    if (bestHItem != null && bestTouchIdx >= 0)
                    {
                        Mep3DPoint pTouch = bestHItem.PathPoints[bestTouchIdx];
                        Mep3DPoint pAdj = bestHItem.PathPoints[bestAdjIdx];
                        double dx = pAdj.X - pTouch.X, dy = pAdj.Y - pTouch.Y;
                        double segLen = Math.Sqrt(dx * dx + dy * dy);
                        if (segLen >= 40.0)
                        {
                            double effR = Math.Min(targetR, Math.Min(segLen * 0.45, vLen * 0.38));
                            if (effR >= 18.0)
                            {
                                // Khóa cao độ đỉnh co bằng đúng Z đầu ống ngang (khít 0.00mm)
                                pEnd.Z = pTouch.Z;
                                double uhx = dx / segLen, uhy = dy / segLen;
                                Mep3DPoint tH = new Mep3DPoint(pEnd.X + uhx * effR, pEnd.Y + uhy * effR, pEnd.Z);
                                bestHItem.PathPoints[bestTouchIdx] = tH;
                                bestHItem.LengthMm = ComputePathLength(bestHItem.PathPoints);
                                ComputeItemBounds(bestHItem);

                                double ox = pEnd.X + uhx * effR;
                                double oy = pEnd.Y + uhy * effR;
                                double oz = pEnd.Z + uvz * effR;

                                const int steps = 18;
                                List<Mep3DPoint> arcPts = new List<Mep3DPoint>();
                                if (endIdx == 0)
                                {
                                    for (int s = 0; s <= steps; s++)
                                    {
                                        double ang = (Math.PI * 0.5) * s / steps;
                                        double ca = Math.Cos(ang), sa = Math.Sin(ang);
                                        arcPts.Add(new Mep3DPoint(
                                            ox - uhx * (effR * sa),
                                            oy - uhy * (effR * sa),
                                            oz - uvz * (effR * ca)));
                                    }
                                    startArc = arcPts;
                                    if (vItem.DiameterMm <= 26.0 && bestHItem.DiameterMm <= 26.0)
                                    {
                                        mergeStartH = bestHItem;
                                        mergeStartTouchIdx = bestTouchIdx;
                                    }
                                }
                                else
                                {
                                    for (int s = steps; s >= 0; s--)
                                    {
                                        double ang = (Math.PI * 0.5) * s / steps;
                                        double ca = Math.Cos(ang), sa = Math.Sin(ang);
                                        arcPts.Add(new Mep3DPoint(
                                            ox - uhx * (effR * sa),
                                            oy - uhy * (effR * sa),
                                            oz - uvz * (effR * ca)));
                                    }
                                    endArc = arcPts;
                                    if (vItem.DiameterMm <= 26.0 && bestHItem.DiameterMm <= 26.0 && bestHItem != mergeStartH)
                                    {
                                        mergeEndH = bestHItem;
                                        mergeEndTouchIdx = bestTouchIdx;
                                    }
                                }
                            }
                        }
                    }
                }

                if (startArc != null || endArc != null)
                {
                    List<Mep3DPoint> newPath = new List<Mep3DPoint>();
                    // Ống D16/D20/D25 uốn lò xo liền mạch -> gộp thẳng ống ngang + co đứng thành 1 đường ống duy nhất không vết nối!
                    if (mergeStartH != null && mergeStartH.PathPoints != null && mergeStartH.PathPoints.Count >= 2)
                    {
                        if (mergeStartTouchIdx == 0)
                        {
                            for (int k = mergeStartH.PathPoints.Count - 1; k >= 1; k--)
                                newPath.Add(mergeStartH.PathPoints[k]);
                        }
                        else
                        {
                            for (int k = 0; k < mergeStartH.PathPoints.Count - 1; k++)
                                newPath.Add(mergeStartH.PathPoints[k]);
                        }
                        mergeStartH.PathPoints.Clear();
                    }
                    if (startArc != null) newPath.AddRange(startArc); else newPath.Add(p0);
                    if (endArc != null) newPath.AddRange(endArc); else newPath.Add(p1);
                    if (mergeEndH != null && mergeEndH.PathPoints != null && mergeEndH.PathPoints.Count >= 2)
                    {
                        if (mergeEndTouchIdx == 0)
                        {
                            for (int k = 1; k < mergeEndH.PathPoints.Count; k++)
                                newPath.Add(mergeEndH.PathPoints[k]);
                        }
                        else
                        {
                            for (int k = mergeEndH.PathPoints.Count - 2; k >= 0; k--)
                                newPath.Add(mergeEndH.PathPoints[k]);
                        }
                        mergeEndH.PathPoints.Clear();
                    }
                    vItem.PathPoints = newPath;
                    vItem.LengthMm = ComputePathLength(newPath);
                    ComputeItemBounds(vItem);
                }
            }
        }

        /// <summary>
        /// Đồng bộ 3D: Mọi Đầu nối ren / Đầu nối ruột gà & Ống điện chạm mép thành máng cáp TMC (cùng cốt đáy Z_tray)
        /// có đường kính <= 50% H được tự động nâng tâm lên đúng vị trí giữa thành máng Z = Z_tray + H/2 (VD H=100 -> +50mm).
        /// </summary>
        private static void AlignPullBoxesToTouchingConnectors(List<Mep3DItem> items)
        {
            if (items == null || items.Count < 2) return;
            for (int i = 0; i < items.Count; i++)
            {
                Mep3DItem box = items[i];
                if (box == null || box.LodKind != ElectricalLod300Kind.PullBox || box.HasExplicitElevation || box.Center == null) continue;
                double halfW = Math.Max(40.0, box.WidthMm * 0.5) + 45.0;
                double halfD = Math.Max(40.0, box.DepthMm * 0.5) + 45.0;
                for (int j = 0; j < items.Count; j++)
                {
                    if (j == i) continue;
                    Mep3DItem c = items[j];
                    if (c == null || c.Center == null) continue;
                    if (c.LodKind != ElectricalLod300Kind.BoxConnector) continue;
                    if (Math.Abs(c.Center.X - box.Center.X) <= halfW && Math.Abs(c.Center.Y - box.Center.Y) <= halfD)
                    {
                        box.ElevationMm = c.ElevationMm;
                        box.ElevationText = c.ElevationText;
                        box.Center.Z = c.ElevationMm;
                        ComputeItemBounds(box);
                        break;
                    }
                }
            }

            // Tự động khử sai lệch Z nhỏ (<= 65mm, VD lỗi cũ +50mm của E258 trên Hộp vuông) giữa Đầu nối BoxConnector và Ống điện cắm vào
            for (int i = 0; i < items.Count; i++)
            {
                Mep3DItem pipe = items[i];
                if (pipe == null || pipe.System != Mep3DSystem.ElectricalConduit || pipe.Shape != Mep3DShapeType.RoundPipe ||
                    pipe.PathPoints == null || pipe.PathPoints.Count < 2) continue;
                double dTol = Math.Max(45.0, (pipe.DiameterMm > 1.0 ? pipe.DiameterMm : 20.0) * 1.8 + 25.0);
                for (int j = 0; j < items.Count; j++)
                {
                    Mep3DItem c = items[j];
                    if (c == null || c.LodKind != ElectricalLod300Kind.BoxConnector || c.Center == null) continue;
                    double dz = Math.Abs(pipe.ElevationMm - c.Center.Z);
                    if (dz < 2.0 || dz > 65.0) continue;
                    Mep3DPoint pStart = pipe.PathPoints[0];
                    Mep3DPoint pEnd = pipe.PathPoints[pipe.PathPoints.Count - 1];
                    double d0 = Math.Sqrt((pStart.X - c.Center.X) * (pStart.X - c.Center.X) + (pStart.Y - c.Center.Y) * (pStart.Y - c.Center.Y));
                    double d1 = Math.Sqrt((pEnd.X - c.Center.X) * (pEnd.X - c.Center.X) + (pEnd.Y - c.Center.Y) * (pEnd.Y - c.Center.Y));
                    if (d0 <= dTol || d1 <= dTol)
                    {
                        double oldZ = pipe.ElevationMm;
                        pipe.ElevationMm = c.Center.Z;
                        pipe.ElevationText = c.ElevationText;
                        for (int k = 0; k < pipe.PathPoints.Count; k++)
                        {
                            if (Math.Abs(pipe.PathPoints[k].Z - oldZ) <= 15.0)
                                pipe.PathPoints[k].Z = c.Center.Z;
                        }
                        ComputeItemBounds(pipe);
                        break;
                    }
                }
            }
        }

        private static void AlignConduitsConnectedToTrays(List<Mep3DItem> items)
        {
            if (items == null || items.Count < 2) return;
            List<Mep3DItem> trays = new List<Mep3DItem>();
            for (int i = 0; i < items.Count; i++)
            {
                Mep3DItem it = items[i];
                if (it != null && it.System == Mep3DSystem.CableTray && it.Shape == Mep3DShapeType.RectChannel &&
                    it.LodKind == ElectricalLod300Kind.None && it.PathPoints != null && it.PathPoints.Count >= 2)
                {
                    trays.Add(it);
                }
            }
            if (trays.Count == 0) return;

            for (int i = 0; i < items.Count; i++)
            {
                Mep3DItem it = items[i];
                if (it == null || it.System != Mep3DSystem.ElectricalConduit) continue;
                bool isConn = (it.LodKind == ElectricalLod300Kind.BoxConnector);
                bool isPipe = (it.Shape == Mep3DShapeType.RoundPipe && it.PathPoints != null && it.PathPoints.Count >= 2);
                if (!isConn && !isPipe) continue;

                double dMm = it.DiameterMm > 1.0 ? it.DiameterMm : 20.0;

                for (int ti = 0; ti < trays.Count; ti++)
                {
                    Mep3DItem tray = trays[ti];
                    double trayH = tray.HeightMm > 10.0 ? tray.HeightMm : 100.0;
                    if (dMm > trayH * 0.5 + 0.01) continue; // Vượt 50% H -> không nối vào thành máng

                    // Chỉ nâng nếu đang nằm đúng ở cốt đáy máng (chưa được nâng sẵn lên Z_tray + H/2)
                    if (Math.Abs(it.ElevationMm - tray.ElevationMm) > 15.0) continue;

                    Mep3DPoint a = tray.PathPoints[0];
                    Mep3DPoint b = tray.PathPoints[tray.PathPoints.Count - 1];
                    double dx = b.X - a.X, dy = b.Y - a.Y;
                    double len = Math.Sqrt(dx * dx + dy * dy);
                    if (len < 10.0) continue;
                    double ux = dx / len, uy = dy / len;
                    double nx = -uy, ny = ux;
                    double halfW = tray.WidthMm * 0.5;

                    bool touchesEdge = false;
                    if (isConn && it.Center != null)
                    {
                        double rx = it.Center.X - a.X, ry = it.Center.Y - a.Y;
                        double tAlong = rx * ux + ry * uy;
                        double dPerp = Math.Abs(rx * nx + ry * ny);
                        if (tAlong >= -30.0 && tAlong <= len + 30.0 && Math.Abs(dPerp - halfW) <= 45.0)
                            touchesEdge = true;
                    }
                    else if (isPipe)
                    {
                        int[] eIdx = new int[] { 0, it.PathPoints.Count - 1 };
                        for (int k = 0; k < 2; k++)
                        {
                            Mep3DPoint ep = it.PathPoints[eIdx[k]];
                            double rx = ep.X - a.X, ry = ep.Y - a.Y;
                            double tAlong = rx * ux + ry * uy;
                            double dPerp = Math.Abs(rx * nx + ry * ny);
                            if (tAlong >= -30.0 && tAlong <= len + 30.0 && Math.Abs(dPerp - halfW) <= (dMm + 45.0))
                            {
                                touchesEdge = true;
                                break;
                            }
                        }
                    }

                    if (touchesEdge)
                    {
                        double targetZ = tray.ElevationMm + trayH * 0.5;
                        it.ElevationMm = targetZ;
                        it.ElevationText = FormatElevationText(targetZ);
                        if (it.Center != null) it.Center.Z = targetZ;
                        if (it.PathPoints != null)
                        {
                            for (int pi = 0; pi < it.PathPoints.Count; pi++)
                            {
                                if (Math.Abs(it.PathPoints[pi].Z - tray.ElevationMm) <= 15.0)
                                    it.PathPoints[pi].Z = targetZ;
                            }
                        }
                        ComputeItemBounds(it);
                        break;
                    }
                }
            }
        }

        private static void ConnectRiserExitsToHorizontalTrays(List<Mep3DItem> items)
        {
            if (items == null || items.Count < 2) return;
            List<Mep3DItem> extraExits = new List<Mep3DItem>();
            int nextSeq = items.Count + 100;

            for (int i = 0; i < items.Count; i++)
            {
                Mep3DItem shaft = items[i];
                if (shaft == null || shaft.System != Mep3DSystem.CableTray) continue;
                if (shaft.LodKind != ElectricalLod300Kind.TrayVerticalShaft) continue;
                if (shaft.PathPoints == null || shaft.PathPoints.Count < 3) continue;
                // Chỉ áp dụng cho trục đứng sinh từ Co Lên/Xuống (BlockName kết thúc bằng _RISER_SHAFT)
                if (string.IsNullOrEmpty(shaft.BlockName) || !shaft.BlockName.EndsWith("_RISER_SHAFT")) continue;

                Mep3DPoint pTop = shaft.PathPoints[0];
                Mep3DPoint pBot = shaft.PathPoints[1];
                Mep3DPoint pRef = shaft.PathPoints[2];
                bool wasDown = (pBot.Z < pTop.Z);
                double zEnd = pBot.Z;
                double h = Math.Max(40.0, shaft.HeightMm);

                // Với Co Xuống: pRef = pShaft + fwd (fwd = pRef - pTop); với Co Lên: pRef = pShaft - fwd (fwd = pTop - pRef)
                double rdx = pRef.X - pTop.X;
                double rdy = pRef.Y - pTop.Y;
                double rLen = Math.Sqrt(rdx * rdx + rdy * rdy);
                if (rLen < 1.0) continue;
                double fx = wasDown ? (rdx / rLen) : (-rdx / rLen);
                double fy = wasDown ? (rdy / rLen) : (-rdy / rLen);

                double snapTol = Math.Max(220.0, h * 2.5);
                Mep3DItem bestTray = null;
                int bestEndIdx = -1;
                double bestDist = double.MaxValue;

                for (int j = 0; j < items.Count; j++)
                {
                    if (j == i) continue;
                    Mep3DItem seg = items[j];
                    if (seg == null || seg.System != Mep3DSystem.CableTray || seg.Shape != Mep3DShapeType.RectChannel) continue;
                    if (seg.LodKind != ElectricalLod300Kind.None) continue;
                    if (seg.PathPoints == null || seg.PathPoints.Count < 2) continue;
                    if (Math.Abs(seg.ElevationMm - zEnd) > 120.0) continue;

                    int[] endIndices = new int[] { 0, seg.PathPoints.Count - 1 };
                    for (int ei = 0; ei < 2; ei++)
                    {
                        int idx = endIndices[ei];
                        int adjIdx = (idx == 0) ? 1 : (seg.PathPoints.Count - 2);
                        Mep3DPoint ep = seg.PathPoints[idx];
                        Mep3DPoint adj = seg.PathPoints[adjIdx];

                        double d = Math.Sqrt(Math.Pow(ep.X - pBot.X, 2) + Math.Pow(ep.Y - pBot.Y, 2));
                        if (d > snapTol) continue;

                        double tx = adj.X - ep.X;
                        double ty = adj.Y - ep.Y;
                        double segL = Math.Sqrt(tx * tx + ty * ty);
                        if (segL < h * 2.2) continue;

                        double dot = (tx / segL) * fx + (ty / segL) * fy;
                        if (dot > 0.85 && d < bestDist)
                        {
                            bestDist = d;
                            bestTray = seg;
                            bestEndIdx = idx;
                        }
                    }
                }

                if (bestTray != null && bestEndIdx >= 0)
                {
                    // Cổ bắt vít chuẩn nhà sản xuất tối thiểu 100mm cho cả đầu đứng & đầu ngang!
                    double exitNeck = wasDown ? Math.Max(h + 100.0, 2.0 * h) : Math.Max(100.0, h);
                    double zNeck2 = wasDown ? (zEnd + exitNeck) : (zEnd - exitNeck);
                    double vRemaining = Math.Abs(pTop.Z - zNeck2);
                    if (vRemaining < 20.0) continue;

                    double exitAdvance = wasDown ? Math.Max(h + 100.0, 2.0 * h) : Math.Max(0.5 * h + 100.0, 1.5 * h);
                    Mep3DPoint pExit = new Mep3DPoint(pBot.X + fx * exitAdvance, pBot.Y + fy * exitAdvance, zEnd);

                    // 1. Cắt gọn đầu đoạn máng đứng dừng ở zNeck2
                    shaft.PathPoints[1] = new Mep3DPoint(pBot.X, pBot.Y, zNeck2);
                    shaft.ElevationMm = Math.Min(pTop.Z, zNeck2);
                    shaft.TargetElevationMm = Math.Max(pTop.Z, zNeck2);
                    shaft.LengthMm = vRemaining;
                    shaft.ElevationText = FormatElevationText(pTop.Z) + " -> " + FormatElevationText(zNeck2);
                    ComputeItemBounds(shaft);

                    // 2. Cắt gọn đầu đoạn máng ngang tại pExit
                    bestTray.PathPoints[bestEndIdx] = new Mep3DPoint(pExit.X, pExit.Y, bestTray.ElevationMm);
                    ComputeItemBounds(bestTray);

                    // 3. Tạo đối tượng Phụ kiện Co ra ngang 45° riêng biệt (Co Lên ngược cho đáy Co Xuống, Co Xuống ngược cho đỉnh Co Lên)
                    nextSeq++;
                    List<Mep3DPoint> exitPts = new List<Mep3DPoint>();
                    exitPts.Add(new Mep3DPoint(pExit.X, pExit.Y, zEnd));
                    exitPts.Add(new Mep3DPoint(pBot.X, pBot.Y, zEnd));
                    exitPts.Add(new Mep3DPoint(pBot.X, pBot.Y, zNeck2));

                    Mep3DItem exitElbow = new Mep3DItem
                    {
                        Id = "M3D_" + nextSeq,
                        EntityHandle = shaft.EntityHandle,
                        System = Mep3DSystem.CableTray,
                        Shape = Mep3DShapeType.RectChannel,
                        LodKind = wasDown ? ElectricalLod300Kind.TrayRiserUp : ElectricalLod300Kind.TrayRiserDown,
                        SubType = (wasDown ? "Co ra ngang (đáy) " : "Co ra ngang (đỉnh) ") + (shaft.IsLadder ? "Thang cáp (Ladder)" : (shaft.IsTrayPerforated ? "Khay cáp (Tray)" : "Máng cáp (Trunking)")),
                        LayerName = shaft.LayerName,
                        BlockName = shaft.BlockName + "_EXIT",
                        ColorHex = shaft.ColorHex,
                        WidthMm = shaft.WidthMm,
                        HeightMm = shaft.HeightMm,
                        ElevationMm = zEnd,
                        TargetElevationMm = zNeck2,
                        ElevationText = FormatElevationText(zEnd),
                        HasExplicitElevation = shaft.HasExplicitElevation,
                        IsLadder = shaft.IsLadder,
                        IsTrayPerforated = shaft.IsTrayPerforated,
                        IsSteel = true,
                        MaterialTag = shaft.MaterialTag,
                        MaterialColorHex = shaft.MaterialColorHex,
                        Center = new Mep3DPoint(pBot.X, pBot.Y, zEnd),
                        RotationRad = shaft.RotationRad,
                        PathPoints = exitPts,
                        LengthMm = ComputePathLength(exitPts)
                    };
                    ComputeItemBounds(exitElbow);
                    extraExits.Add(exitElbow);
                }
            }

            if (extraExits.Count > 0) items.AddRange(extraExits);
        }

        private static void SplitVerticalShaftsAtWallFittings(List<Mep3DItem> items)
        {
            if (items == null || items.Count < 2) return;
            List<Mep3DItem> wallFits = new List<Mep3DItem>();
            for (int f = 0; f < items.Count; f++)
            {
                Mep3DItem wf = items[f];
                if (wf == null || wf.System != Mep3DSystem.CableTray) continue;
                if (wf.LodKind == ElectricalLod300Kind.TrayWallTee ||
                    wf.LodKind == ElectricalLod300Kind.TrayWallElbow90 ||
                    wf.LodKind == ElectricalLod300Kind.TrayRiserHorizTee ||
                    wf.LodKind == ElectricalLod300Kind.TrayVerticalCross)
                {
                    if (wf.PathPoints != null && wf.PathPoints.Count >= 3) wallFits.Add(wf);
                }
            }
            if (wallFits.Count == 0) return;

            List<Mep3DItem> addedShafts = new List<Mep3DItem>();
            List<int> removeIndices = new List<int>();
            int nextSeq = items.Count + 500;

            for (int s = 0; s < items.Count; s++)
            {
                Mep3DItem sh = items[s];
                if (sh == null || sh.System != Mep3DSystem.CableTray || sh.LodKind != ElectricalLod300Kind.TrayVerticalShaft) continue;
                if (sh.PathPoints == null || sh.PathPoints.Count < 3) continue;

                Mep3DPoint p0 = sh.PathPoints[0];
                Mep3DPoint p1 = sh.PathPoints[1];
                Mep3DPoint pRef = sh.PathPoints[2];
                double zMin = Math.Min(p0.Z, p1.Z);
                double zMax = Math.Max(p0.Z, p1.Z);
                if (zMax - zMin < 30.0) continue;

                // Thu thập TẤT CẢ các Tê/Co đứng nằm trên cùng trục đứng này
                List<Mep3DItem> shaftFits = new List<Mep3DItem>();
                List<double> fitCenters = new List<double>();
                List<double> fitTops = new List<double>();
                List<double> fitBots = new List<double>();
                for (int fi = 0; fi < wallFits.Count; fi++)
                {
                    Mep3DItem wf = wallFits[fi];
                    Mep3DPoint wc = wf.PathPoints[0];
                    double d2d = Math.Sqrt(Math.Pow(p0.X - wc.X, 2) + Math.Pow(p0.Y - wc.Y, 2));
                    if (d2d > Math.Max(220.0, sh.WidthMm * 0.65)) continue;

                    bool isTee = wf.LodKind == ElectricalLod300Kind.TrayWallTee;
                    bool isRiserHoriz = wf.LodKind == ElectricalLod300Kind.TrayRiserHorizTee || wf.LodKind == ElectricalLod300Kind.TrayVerticalCross;
                    double hFit = Math.Max(40.0, wf.HeightMm);
                    double zCenter = wc.Z + hFit * 0.5;
                    if (zCenter < zMin - 250.0 || zCenter > zMax + 250.0) continue;

                    double brW = Math.Max(50.0, wf.BranchWidthMm > 10.0 ? wf.BranchWidthMm : wf.WidthMm);
                    string bn = (wf.BlockName ?? "").ToUpperInvariant();
                    double chamfer = isTee ? (bn.Contains("_SQ") ? 0.0 : (bn.Contains("_R150") ? 150.0 : 100.0)) : 0.0;
                    double halfSpan = isRiserHoriz ? (hFit * 0.5 + 100.0) : (brW * 0.5 + chamfer + 100.0);
                    double cBot = zCenter - halfSpan;
                    double cTop = zCenter + halfSpan;
                    if (!isTee && !isRiserHoriz)
                    {
                        bool elbowUp = (wf.PathPoints[2].Z >= wf.PathPoints[0].Z);
                        if (elbowUp) cBot = zMin - 10.0;
                        else cTop = zMax + 10.0;
                    }
                    shaftFits.Add(wf);
                    fitCenters.Add(zCenter);
                    fitBots.Add(cBot);
                    fitTops.Add(cTop);
                }

                if (shaftFits.Count == 0) continue;

                // Sắp xếp theo cao độ từ dưới lên và cắt phẳng ranh giới nếu 2 Tê đứng liền kề chồng cổ nhau (0.00mm khít, 0 Z-fighting!)
                int[] order = new int[shaftFits.Count];
                for (int oi = 0; oi < order.Length; oi++) order[oi] = oi;
                Array.Sort(order, delegate (int a, int b) { return fitCenters[a].CompareTo(fitCenters[b]); });

                for (int oi = 0; oi < order.Length - 1; oi++)
                {
                    int ia = order[oi];
                    int ib = order[oi + 1];
                    if (fitTops[ia] > fitBots[ib])
                    {
                        double zMid = (fitTops[ia] + fitBots[ib]) * 0.5;
                        double minTopA = fitCenters[ia] + Math.Max(50.0, shaftFits[ia].BranchWidthMm) * 0.5 + 10.0;
                        double maxBotB = fitCenters[ib] - Math.Max(50.0, shaftFits[ib].BranchWidthMm) * 0.5 - 10.0;
                        zMid = Math.Max(minTopA, Math.Min(maxBotB, zMid));
                        fitTops[ia] = zMid;
                        fitBots[ib] = zMid;
                    }
                }

                List<double[]> cuts = new List<double[]>();
                for (int oi = 0; oi < order.Length; oi++)
                {
                    int idx = order[oi];
                    Mep3DItem wf = shaftFits[idx];
                    double halfTop = Math.Max(20.0, fitTops[idx] - fitCenters[idx]);
                    double halfBot = Math.Max(20.0, fitCenters[idx] - fitBots[idx]);
                    // Lưu (halfTop, halfBot) đã cắt khít vào PathPoints[3] để 3D vẽ đúng 0.00mm không chồng mặt!
                    Mep3DPoint limPt = new Mep3DPoint(wf.PathPoints[0].X + halfTop, wf.PathPoints[0].Y + halfBot, 0.0);
                    if (wf.PathPoints.Count >= 4) wf.PathPoints[3] = limPt;
                    else wf.PathPoints.Add(limPt);
                    cuts.Add(new double[] { fitBots[idx], fitTops[idx] });
                }

                // Sắp xếp và trừ tất cả các khoảng cắt khỏi [zMin, zMax] -> danh sách các khúc trục đứng còn lại (0 chồng chéo, 0 Z-fighting!)
                cuts.Sort(delegate (double[] a, double[] b) { return a[0].CompareTo(b[0]); });
                List<double[]> remain = new List<double[]>();
                double cur = zMin;
                for (int ci = 0; ci < cuts.Count; ci++)
                {
                    double cb = cuts[ci][0];
                    double ct = cuts[ci][1];
                    if (cb > cur + 20.0) remain.Add(new double[] { cur, Math.Min(cb, zMax) });
                    if (ct > cur) cur = ct;
                }
                if (zMax > cur + 20.0) remain.Add(new double[] { cur, zMax });

                if (remain.Count == 0)
                {
                    removeIndices.Add(s);
                    continue;
                }

                // Khúc đầu giữ trên sh
                sh.PathPoints[0] = new Mep3DPoint(p0.X, p0.Y, remain[0][1]);
                sh.PathPoints[1] = new Mep3DPoint(p0.X, p0.Y, remain[0][0]);
                sh.PathPoints[2] = new Mep3DPoint(pRef.X, pRef.Y, remain[0][1]);
                sh.ElevationMm = remain[0][0];
                sh.LengthMm = remain[0][1] - remain[0][0];
                ComputeItemBounds(sh);

                // Các khúc còn lại tạo item mới
                for (int ri = 1; ri < remain.Count; ri++)
                {
                    nextSeq++;
                    Mep3DItem segSh = new Mep3DItem
                    {
                        Id = "M3D_WTSEG_" + nextSeq,
                        EntityHandle = sh.EntityHandle,
                        System = sh.System,
                        Shape = sh.Shape,
                        LodKind = sh.LodKind,
                        SubType = sh.SubType,
                        BlockName = sh.BlockName,
                        LayerName = sh.LayerName,
                        WidthMm = sh.WidthMm,
                        HeightMm = sh.HeightMm,
                        ElevationMm = remain[ri][0],
                        IsLadder = sh.IsLadder,
                        IsTrayPerforated = sh.IsTrayPerforated,
                        MaterialTag = sh.MaterialTag,
                        MaterialColorHex = sh.MaterialColorHex,
                        ColorHex = sh.ColorHex,
                        LengthMm = remain[ri][1] - remain[ri][0]
                    };
                    segSh.PathPoints.Add(new Mep3DPoint(p0.X, p0.Y, remain[ri][1]));
                    segSh.PathPoints.Add(new Mep3DPoint(p0.X, p0.Y, remain[ri][0]));
                    segSh.PathPoints.Add(new Mep3DPoint(pRef.X, pRef.Y, remain[ri][1]));
                    ComputeItemBounds(segSh);
                    addedShafts.Add(segSh);
                }
            }

            for (int ri = removeIndices.Count - 1; ri >= 0; ri--)
                items.RemoveAt(removeIndices[ri]);
            if (addedShafts.Count > 0) items.AddRange(addedShafts);
        }

        private static void PropagateTmcFittingTypes(List<Mep3DItem> items)
        {
            if (items == null || items.Count < 2) return;
            List<Mep3DItem> straights = new List<Mep3DItem>();
            List<Mep3DItem> fittings = new List<Mep3DItem>();

            for (int i = 0; i < items.Count; i++)
            {
                Mep3DItem it = items[i];
                if (it == null || it.System != Mep3DSystem.CableTray || it.Shape != Mep3DShapeType.RectChannel) continue;
                bool isFit = it.LodKind == ElectricalLod300Kind.TrayElbow90 ||
                             it.LodKind == ElectricalLod300Kind.TrayElbow45 ||
                             it.LodKind == ElectricalLod300Kind.TrayTee ||
                             it.LodKind == ElectricalLod300Kind.TrayCross;
                if (isFit) fittings.Add(it);
                else straights.Add(it);
            }

            if (straights.Count == 0 || fittings.Count == 0) return;

            for (int f = 0; f < fittings.Count; f++)
            {
                Mep3DItem fit = fittings[f];
                string bn = (fit.BlockName ?? "").ToUpperInvariant();
                bool hasExplicitTypeName = bn.StartsWith("NTT_TEE_TRAY_") ||
                                           bn.StartsWith("NTT_TEE_TRUNKING_") ||
                                           bn.StartsWith("NTT_TEE_LADDER_") ||
                                           bn.StartsWith("NTT_CROSS_TRAY_") ||
                                           bn.StartsWith("NTT_CROSS_TRUNKING_") ||
                                           bn.StartsWith("NTT_CROSS_LADDER_") ||
                                           bn.StartsWith("NTT_ELBOW90_") ||
                                           bn.StartsWith("NTT_ELBOW45_") ||
                                           bn.Contains("LADDER") ||
                                           bn.Contains("THANG") ||
                                           bn.Contains("KHAY") ||
                                           bn.Contains("PERFORATED");
                if (hasExplicitTypeName && fit.HasExplicitElevation) continue;

                // Lấy các điểm đầu nối từ FootprintPoly/PathPoints của fitting
                List<Mep3DPoint> fitPts = new List<Mep3DPoint>();
                if (fit.PathPoints != null) fitPts.AddRange(fit.PathPoints);
                if (fit.FootprintPoly != null) fitPts.AddRange(fit.FootprintPoly);
                if (fitPts.Count == 0) continue;

                Mep3DItem bestSeg = null;
                double bestDist = 110.0; // mm
                for (int s = 0; s < straights.Count; s++)
                {
                    Mep3DItem seg = straights[s];
                    if (seg.PathPoints == null || seg.PathPoints.Count < 2) continue;
                    Mep3DPoint sA = seg.PathPoints[0];
                    Mep3DPoint sB = seg.PathPoints[seg.PathPoints.Count - 1];
                    for (int pIdx = 0; pIdx < fitPts.Count; pIdx++)
                    {
                        Mep3DPoint fp = fitPts[pIdx];
                        double dA = Math.Sqrt((fp.X - sA.X) * (fp.X - sA.X) + (fp.Y - sA.Y) * (fp.Y - sA.Y));
                        double dB = Math.Sqrt((fp.X - sB.X) * (fp.X - sB.X) + (fp.Y - sB.Y) * (fp.Y - sB.Y));
                        double d = Math.Min(dA, dB);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            bestSeg = seg;
                        }
                    }
                }

                if (bestSeg != null)
                {
                    // Nếu Block fitting là mẫu dùng chung (VD NTT_Elbow_Cable_Tray chưa có XData) -> kế thừa Tray vs Trunking từ thân thẳng nối vào
                    if (!hasExplicitTypeName && !fit.IsLadder)
                    {
                        fit.IsTrayPerforated = bestSeg.IsTrayPerforated;
                        fit.ColorHex = bestSeg.ColorHex;
                        string prefix = fit.LodKind == ElectricalLod300Kind.TrayElbow45 ? "Co 45° "
                            : (fit.LodKind == ElectricalLod300Kind.TrayElbow90 ? "Co 90° "
                            : (fit.LodKind == ElectricalLod300Kind.TrayCross ? "Chữ thập " : "Tê rẽ nhánh "));
                        fit.SubType = prefix + (fit.IsTrayPerforated ? "Khay cáp (Tray)" : "Máng cáp (Trunking)");
                    }
                    if (!fit.HasExplicitElevation && bestSeg.HasExplicitElevation)
                    {
                        double dz = bestSeg.ElevationMm - fit.ElevationMm;
                        fit.ElevationMm = bestSeg.ElevationMm;
                        fit.ElevationText = bestSeg.ElevationText;
                        fit.HasExplicitElevation = true;
                        if (fit.Center != null) fit.Center.Z = bestSeg.ElevationMm;
                        if (fit.PathPoints != null)
                            for (int k = 0; k < fit.PathPoints.Count; k++) fit.PathPoints[k].Z = bestSeg.ElevationMm;
                        if (fit.FootprintPoly != null)
                            for (int k = 0; k < fit.FootprintPoly.Count; k++) fit.FootprintPoly[k].Z = bestSeg.ElevationMm;
                        fit.MinZ += dz;
                        fit.MaxZ += dz;
                    }
                    if (fit.HeightMm <= 10.0 && bestSeg.HeightMm > 10.0)
                    {
                        fit.HeightMm = bestSeg.HeightMm;
                    }
                }
            }
        }

        /// <summary>
        /// Khóa cao độ Z cho toàn bộ Phụ kiện/Van CTN (Cút 90°, Chếch 45°, Tê, Măng sông, Van...) ăn khớp tuyệt đối theo đầu ống nước chạm vào.
        /// Diệt triệt để tình trạng phụ kiện bay lơ lửng lệch cao độ khỏi ống (kể cả ống dốc hoặc bản vẽ cũ thiếu XData).
        /// </summary>
        private static void AlignPlumbingFittingsToPipes(List<Mep3DItem> items)
        {
            if (items == null || items.Count < 2) return;
            List<Mep3DItem> pipes = new List<Mep3DItem>();
            for (int i = 0; i < items.Count; i++)
            {
                Mep3DItem it = items[i];
                if (it == null) continue;
                if ((it.System == Mep3DSystem.PlumbingSupply || it.System == Mep3DSystem.PlumbingDrain) &&
                    it.Shape == Mep3DShapeType.RoundPipe &&
                    it.PathPoints != null && it.PathPoints.Count >= 2)
                {
                    pipes.Add(it);
                }
            }
            if (pipes.Count == 0) return;

            for (int i = 0; i < items.Count; i++)
            {
                Mep3DItem fit = items[i];
                if (fit == null || fit.Center == null) continue;
                if (fit.System != Mep3DSystem.PlumbingSupply && fit.System != Mep3DSystem.PlumbingDrain) continue;
                if (fit.Shape != Mep3DShapeType.Lod300Assembly) continue;

                double fx = fit.Center.X;
                double fy = fit.Center.Y;
                double bestDist = 260.0;
                double bestZ = fit.ElevationMm;
                bool found = false;

                for (int p = 0; p < pipes.Count; p++)
                {
                    Mep3DItem pipe = pipes[p];
                    List<Mep3DPoint> pts = pipe.PathPoints;
                    for (int k = 0; k < pts.Count - 1; k++)
                    {
                        Mep3DPoint a = pts[k];
                        Mep3DPoint b = pts[k + 1];
                        double dx = b.X - a.X;
                        double dy = b.Y - a.Y;
                        double lenSq = dx * dx + dy * dy;
                        double t = 0.0;
                        if (lenSq > 1.0)
                        {
                            t = ((fx - a.X) * dx + (fy - a.Y) * dy) / lenSq;
                            if (t < 0.0) t = 0.0;
                            else if (t > 1.0) t = 1.0;
                        }
                        double px = a.X + dx * t;
                        double py = a.Y + dy * t;
                        double d = Math.Sqrt((fx - px) * (fx - px) + (fy - py) * (fy - py));
                        if (d < bestDist)
                        {
                            bestDist = d;
                            bestZ = a.Z + (b.Z - a.Z) * t;
                            found = true;
                        }
                    }
                }

                if (found && Math.Abs(bestZ - fit.ElevationMm) > 1.0)
                {
                    fit.ElevationMm = bestZ;
                    fit.ElevationText = FormatElevationText(bestZ);
                    fit.Center.Z = bestZ;
                    fit.HasExplicitElevation = true;
                    ComputeItemBounds(fit);
                }
            }
        }

        #endregion

        #region Public API — Kiểm tra va chạm 3D (An toàn đa luồng trên POCO)

        public static List<Mep3DClash> DetectClashes(Mep3DSceneData scene)
        {
            List<Mep3DClash> clashes = new List<Mep3DClash>();
            if (scene == null || scene.Items == null || scene.Items.Count < 2) return clashes;

            double tol = scene.Settings != null ? scene.Settings.ClashToleranceMm : 10.0;
            if (tol < 0.0) tol = 0.0;

            List<Mep3DItem> items = scene.Items;
            int n = items.Count;
            int clashSeq = 0;

            for (int i = 0; i < n; i++)
            {
                Mep3DItem a = items[i];
                if (a.System == Mep3DSystem.Architecture2D || a.System == Mep3DSystem.ElectricalAccessory || a.ExcludeFromClash) continue;
                // Bỏ qua các ty ren mảnh / phụ kiện cực nhỏ khỏi báo va chạm giả
                if (a.Shape == Mep3DShapeType.Cylinder && a.DiameterMm <= 16.0) continue;

                for (int j = i + 1; j < n; j++)
                {
                    Mep3DItem b = items[j];
                    if (b.System == Mep3DSystem.Architecture2D || b.System == Mep3DSystem.ElectricalAccessory || b.ExcludeFromClash) continue;
                    if (b.Shape == Mep3DShapeType.Cylinder && b.DiameterMm <= 16.0) continue;

                    // Chỉ báo va chạm giữa các hệ MEP khác nhau (tránh báo giả giữa 2 đoạn nối tiếp cùng 1 hệ)
                    if (a.System == b.System) continue;

                    // Không báo va chạm giả giữa Ống điện và Thang máng cáp khi ống đi vào/ra máng ở đúng đầu mút
                    // (vẫn báo nếu đâm xuyên ngang thân máng ở cùng cao độ)

                    // Broad-phase AABB
                    if (a.MaxX + tol < b.MinX || b.MaxX + tol < a.MinX) continue;
                    if (a.MaxY + tol < b.MinY || b.MaxY + tol < a.MinY) continue;
                    if (a.MaxZ + tol < b.MinZ || b.MaxZ + tol < a.MinZ) continue;

                    // Narrow-phase 3D
                    Mep3DPoint hitPt;
                    double overlapMm;
                    if (CheckItemPairClash(a, b, tol, out hitPt, out overlapMm))
                    {
                        // Bỏ qua các điểm trùng vị trí rất gần nhau (< 80mm) giữa cùng cặp hệ
                        bool duplicate = false;
                        for (int k = 0; k < clashes.Count; k++)
                        {
                            Mep3DClash ex = clashes[k];
                            if ((ex.SystemA == a.System && ex.SystemB == b.System) ||
                                (ex.SystemA == b.System && ex.SystemB == a.System))
                            {
                                double dx = ex.Location.X - hitPt.X;
                                double dy = ex.Location.Y - hitPt.Y;
                                double dz = ex.Location.Z - hitPt.Z;
                                if (dx * dx + dy * dy + dz * dz < 120.0 * 120.0)
                                {
                                    duplicate = true;
                                    break;
                                }
                            }
                        }
                        if (duplicate) continue;

                        clashSeq++;
                        clashes.Add(new Mep3DClash
                        {
                            Index = clashSeq,
                            ItemAId = a.Id,
                            ItemBId = b.Id,
                            HandleA = a.EntityHandle,
                            HandleB = b.EntityHandle,
                            SystemA = a.System,
                            SystemB = b.System,
                            LabelA = string.Format("{0} ({1})", a.SubType ?? a.SystemDisplayName, a.SizeSummary),
                            LabelB = string.Format("{0} ({1})", b.SubType ?? b.SystemDisplayName, b.SizeSummary),
                            Location = hitPt,
                            OverlapMm = Math.Max(1.0, overlapMm)
                        });

                        if (clashes.Count >= 250) return clashes;
                    }
                }
            }

            clashes.Sort(delegate (Mep3DClash x, Mep3DClash y)
            {
                return y.OverlapMm.CompareTo(x.OverlapMm);
            });
            for (int i = 0; i < clashes.Count; i++) clashes[i].Index = i + 1;

            return clashes;
        }

        private static bool CheckItemPairClash(Mep3DItem a, Mep3DItem b, double tol, out Mep3DPoint hitPt, out double overlapMm)
        {
            hitPt = null;
            overlapMm = 0.0;

            // Z overlap check (một lần nữa thật chính xác theo đáy/đỉnh thực tế)
            double zMin = Math.Max(a.MinZ, b.MinZ);
            double zMax = Math.Min(a.MaxZ, b.MaxZ);
            double zOverlap = zMax - zMin + tol;
            if (zOverlap <= 0.0) return false;
            double midZ = 0.5 * (zMin + zMax);

            // Chuyển mỗi item thành danh sách đoạn tim 2D + nửa bề rộng hiệu dụng
            List<Mep3DSegment> segsA = GetItemCenterSegments(a);
            List<Mep3DSegment> segsB = GetItemCenterSegments(b);
            double radA = GetItemHorizontalHalfWidth(a);
            double radB = GetItemHorizontalHalfWidth(b);
            double limit = radA + radB + tol;

            double bestDist = double.MaxValue;
            Mep3DPoint bestPt = null;

            for (int i = 0; i < segsA.Count; i++)
            {
                Mep3DSegment sa = segsA[i];
                for (int j = 0; j < segsB.Count; j++)
                {
                    Mep3DSegment sb = segsB[j];
                    double px, py;
                    double dist = DistanceSegmentToSegment2D(
                        sa.Start.X, sa.Start.Y, sa.End.X, sa.End.Y,
                        sb.Start.X, sb.Start.Y, sb.End.X, sb.End.Y,
                        out px, out py);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestPt = new Mep3DPoint(px, py, midZ);
                    }
                }
            }

            if (bestPt != null && bestDist < limit)
            {
                hitPt = bestPt;
                double xyOverlap = limit - bestDist;
                overlapMm = Math.Min(xyOverlap, zOverlap);
                return true;
            }
            return false;
        }

        private static List<Mep3DSegment> GetItemCenterSegments(Mep3DItem item)
        {
            List<Mep3DSegment> list = new List<Mep3DSegment>();
            if (item.PathPoints != null && item.PathPoints.Count >= 2)
            {
                for (int i = 0; i < item.PathPoints.Count - 1; i++)
                {
                    list.Add(new Mep3DSegment { Start = item.PathPoints[i], End = item.PathPoints[i + 1] });
                }
            }
            else if (item.Center != null)
            {
                list.Add(new Mep3DSegment { Start = item.Center, End = item.Center });
            }
            else
            {
                Mep3DPoint c = new Mep3DPoint(0.5 * (item.MinX + item.MaxX), 0.5 * (item.MinY + item.MaxY), item.ElevationMm);
                list.Add(new Mep3DSegment { Start = c, End = c });
            }
            return list;
        }

        private static double GetItemHorizontalHalfWidth(Mep3DItem item)
        {
            if (item.Shape == Mep3DShapeType.RoundPipe || item.Shape == Mep3DShapeType.Cylinder)
                return Math.Max(8.0, item.DiameterMm * 0.5);
            if (item.WidthMm > 1.0)
                return item.WidthMm * 0.5;
            return Math.Max(15.0, 0.25 * ((item.MaxX - item.MinX) + (item.MaxY - item.MinY)));
        }

        private static double DistanceSegmentToSegment2D(
            double ax1, double ay1, double ax2, double ay2,
            double bx1, double by1, double bx2, double by2,
            out double midX, out double midY)
        {
            // Kiểm tra cắt nhau 2D trước
            double ix, iy;
            if (SegmentsIntersect2D(ax1, ay1, ax2, ay2, bx1, by1, bx2, by2, out ix, out iy))
            {
                midX = ix;
                midY = iy;
                return 0.0;
            }

            // 4 phép chiếu đầu mút -> đoạn kia
            double best = double.MaxValue;
            midX = 0.5 * (ax1 + bx1);
            midY = 0.5 * (ay1 + by1);

            double cx, cy, d;
            d = PointToSegment2D(ax1, ay1, bx1, by1, bx2, by2, out cx, out cy);
            if (d < best) { best = d; midX = 0.5 * (ax1 + cx); midY = 0.5 * (ay1 + cy); }

            d = PointToSegment2D(ax2, ay2, bx1, by1, bx2, by2, out cx, out cy);
            if (d < best) { best = d; midX = 0.5 * (ax2 + cx); midY = 0.5 * (ay2 + cy); }

            d = PointToSegment2D(bx1, by1, ax1, ay1, ax2, ay2, out cx, out cy);
            if (d < best) { best = d; midX = 0.5 * (bx1 + cx); midY = 0.5 * (by1 + cy); }

            d = PointToSegment2D(bx2, by2, ax1, ay1, ax2, ay2, out cx, out cy);
            if (d < best) { best = d; midX = 0.5 * (bx2 + cx); midY = 0.5 * (by2 + cy); }

            return best;
        }

        private static bool SegmentsIntersect2D(
            double ax1, double ay1, double ax2, double ay2,
            double bx1, double by1, double bx2, double by2,
            out double ix, out double iy)
        {
            ix = 0; iy = 0;
            double rX = ax2 - ax1, rY = ay2 - ay1;
            double sX = bx2 - bx1, sY = by2 - by1;
            double denom = rX * sY - rY * sX;
            if (Math.Abs(denom) < 1e-9) return false;
            double qpx = bx1 - ax1, qpy = by1 - ay1;
            double t = (qpx * sY - qpy * sX) / denom;
            double u = (qpx * rY - qpy * rX) / denom;
            if (t >= 0.0 && t <= 1.0 && u >= 0.0 && u <= 1.0)
            {
                ix = ax1 + t * rX;
                iy = ay1 + t * rY;
                return true;
            }
            return false;
        }

        private static double PointToSegment2D(
            double px, double py, double x1, double y1, double x2, double y2,
            out double cx, out double cy)
        {
            double dx = x2 - x1;
            double dy = y2 - y1;
            double len2 = dx * dx + dy * dy;
            if (len2 < 1e-9)
            {
                cx = x1; cy = y1;
                return Math.Sqrt((px - x1) * (px - x1) + (py - y1) * (py - y1));
            }
            double t = ((px - x1) * dx + (py - y1) * dy) / len2;
            if (t < 0.0) t = 0.0;
            else if (t > 1.0) t = 1.0;
            cx = x1 + t * dx;
            cy = y1 + t * dy;
            return Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
        }

        #endregion

        #region Public API — Đồng bộ 2 chiều về AutoCAD (Zoom, Chọn, Sửa Cao Độ EL)

        public static bool ZoomToEntityByHandle(string handleHex)
        {
            if (string.IsNullOrWhiteSpace(handleHex)) return false;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return false;

            try
            {
                long hVal = Convert.ToInt64(handleHex.Trim(), 16);
                Database db = doc.Database;
                ObjectId id;
                if (!db.TryGetObjectId(new Handle(hVal), out id) || id.IsNull || id.IsErased)
                    return false;

                Extents3d ext;
                using (DocumentLock docLock = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null) return false;
                    ext = ent.GeometricExtents;
                    tr.Commit();
                }

                ZoomCadToExtents(doc, ext.MinPoint, ext.MaxPoint, 2.5);
                try { doc.Editor.SetImpliedSelection(new ObjectId[] { id }); } catch { }
                try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch { }
                return true;
            }
            catch { return false; }
        }

        public static bool ZoomToPointInCad(double x, double y, double radiusMm)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return false;
            try
            {
                double r = Math.Max(400.0, radiusMm);
                ZoomCadToExtents(doc, new Point3d(x - r, y - r, 0), new Point3d(x + r, y + r, 0), 1.4);
                try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch { }
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Chuyển đổi chế độ Gắn trần (nằm ngang) ↔ Gắn tường (dựng đứng 90° — 2D co mặt đỉnh hộp như tủ điện).
        /// </summary>
        public static bool ToggleBlockWallMountInCad(string handleHex, out string message)
        {
            message = "";
            if (string.IsNullOrWhiteSpace(handleHex)) { message = "Thiếu Handle đối tượng."; return false; }
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) { message = "Không có bản vẽ AutoCAD nào đang mở."; return false; }
            try
            {
                long hVal = Convert.ToInt64(handleHex.Trim(), 16);
                Database db = doc.Database;
                ObjectId id;
                if (!db.TryGetObjectId(new Handle(hVal), out id) || id.IsNull || id.IsErased)
                {
                    message = "Không tìm thấy đối tượng Handle " + handleHex;
                    return false;
                }
                using (DocumentLock docLock = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockReference br = tr.GetObject(id, OpenMode.ForWrite) as BlockReference;
                    if (br == null) { message = "Đối tượng không phải BlockReference."; return false; }

                    Mep3DOverride curOv;
                    bool hasOv = TryReadMep3DOverride(br, out curOv);
                    bool newWall = !(hasOv && curOv != null && curOv.IsWallMounted);

                    EnsureRegApp(db, tr, RegAppMep3D);
                    string elTok = (hasOv && curOv != null && curOv.HasElevation)
                        ? string.Format(CultureInfo.InvariantCulture, "{0:0.##}", curOv.ElevationMm)
                        : "AUTO";
                    string payload = newWall ? ("M3D|" + elTok + "|WALL") : ("M3D|" + elTok);
                    using (ResultBuffer rb = new ResultBuffer(
                        new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppMep3D),
                        new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                    {
                        br.XData = rb;
                    }

                    // Đồng bộ hình học 2D: với mọi dạng hộp box -> chuyển trực tiếp sang block mặt đỉnh *_WALL (2 viền + lỗ đột tâm + 3 DBPoint NODE)
                    try
                    {
                        string curName = GetEffectiveBlockName(tr, br);
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        Scale3d sc = br.ScaleFactors;
                        double absX = Math.Max(0.01, Math.Abs(sc.X));
                        if (QuickBlockLibraryService.IsAnyElectricalBoxBlock(curName))
                        {
                            if (newWall)
                            {
                                ObjectId wallBtrId = QuickBlockLibraryService.EnsureWallMountedBoxBlock(db, tr, curName, br.BlockTableRecord);
                                if (!wallBtrId.IsNull) br.BlockTableRecord = wallBtrId;
                                br.ScaleFactors = new Scale3d(sc.X, absX, sc.Z);
                            }
                            else
                            {
                                string baseName = curName.EndsWith("_WALL", StringComparison.OrdinalIgnoreCase)
                                    ? curName.Substring(0, curName.Length - 5)
                                    : curName;
                                if (bt.Has(baseName)) br.BlockTableRecord = bt[baseName];
                                br.ScaleFactors = new Scale3d(sc.X, absX, sc.Z);
                            }
                        }
                        else
                        {
                            double targetY = newWall ? (absX * 0.55) : absX;
                            br.ScaleFactors = new Scale3d(sc.X, targetY, sc.Z);
                        }
                    }
                    catch { }

                    tr.Commit();
                    message = newWall ? "Đã dựng đứng Block (Gắn tường — 2D mặt đỉnh + 3D dựng 90°)." : "Đã hạ ngang Block (Gắn trần mặc định).";
                }
                doc.Editor.Regen();
                return true;
            }
            catch (System.Exception ex)
            {
                message = "Lỗi chuyển kiểu lắp: " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Xóa trực tiếp 1 đối tượng trên AutoCAD theo Handle (hỗ trợ Ctrl+Z Undo).
        /// </summary>
        public static bool DeleteEntityInCad(string handleHex, out string message)
        {
            message = "";
            if (string.IsNullOrWhiteSpace(handleHex)) { message = "Thiếu Handle đối tượng."; return false; }
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) { message = "Không có bản vẽ AutoCAD nào đang mở."; return false; }
            try
            {
                long hVal = Convert.ToInt64(handleHex.Trim(), 16);
                Database db = doc.Database;
                ObjectId id;
                if (!db.TryGetObjectId(new Handle(hVal), out id) || id.IsNull || id.IsErased)
                {
                    message = "Không tìm thấy hoặc đối tượng đã bị xóa (Handle " + handleHex + ").";
                    return false;
                }
                using (DocumentLock docLock = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    Entity ent = tr.GetObject(id, OpenMode.ForWrite, false) as Entity;
                    if (ent == null || ent.IsErased)
                    {
                        message = "Đối tượng không hợp lệ hoặc đã bị xóa.";
                        return false;
                    }
                    ent.Erase(true);
                    tr.Commit();
                }
                doc.Editor.UpdateScreen();
                message = "Đã xóa đối tượng Handle " + handleHex + " trên AutoCAD (Ctrl+Z để hoàn tác).";
                return true;
            }
            catch (System.Exception ex)
            {
                message = "Lỗi xóa đối tượng: " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Gọi lệnh Undo (_.U) trực tiếp trên bản vẽ AutoCAD hiện hành.
        /// </summary>
        public static bool UndoInCad(out string message)
        {
            message = "";
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) { message = "Không có bản vẽ AutoCAD nào đang mở."; return false; }
            try
            {
                doc.SendStringToExecute("\x1B\x1B_.U\n", true, false, false);
                message = "Đã hoàn tác (Undo) trên AutoCAD.";
                return true;
            }
            catch (System.Exception ex)
            {
                message = "Lỗi Undo trên AutoCAD: " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Gọi lệnh Redo (_.MREDO 1) trực tiếp trên bản vẽ AutoCAD hiện hành.
        /// </summary>
        public static bool RedoInCad(out string message)
        {
            message = "";
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) { message = "Không có bản vẽ AutoCAD nào đang mở."; return false; }
            try
            {
                doc.SendStringToExecute("\x1B\x1B_.MREDO 1\n", true, false, false);
                message = "Đã làm lại (Redo) trên AutoCAD.";
                return true;
            }
            catch (System.Exception ex)
            {
                message = "Lỗi Redo trên AutoCAD: " + ex.Message;
                return false;
            }
        }

        public static bool RotateEntityInCad(string handleHex, double deltaDeg, out string message)
        {
            return RotateEntityInCad(handleHex, deltaDeg, "NORMAL", out message);
        }

        private const string RegAppShaftRot = "NTT_MEP3D_SHAFTROT";
        private const string RegAppRoll = "NTT_MEP3D_ROLL";

        public static double ReadRollDeg(Entity ent)
        {
            if (ent == null) return 0.0;
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppRoll);
                if (rb == null) return 0.0;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            double val;
                            if (double.TryParse(tv.Value.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out val))
                                return val;
                        }
                    }
                }
            }
            catch { }
            return 0.0;
        }

        private static double AddRollDeg(Database db, Transaction tr, Entity ent, double deltaDeg)
        {
            if (db == null || tr == null || ent == null) return 0.0;
            double cur = ReadRollDeg(ent);
            double next = (cur + deltaDeg) % 360.0;
            if (next < 0.0) next += 360.0;
            SetRollDeg(db, tr, ent, next);
            return next;
        }

        public static void SetRollDeg(Database db, Transaction tr, Entity ent, double rollDeg)
        {
            if (db == null || tr == null || ent == null) return;
            double norm = rollDeg % 360.0;
            if (norm < 0.0) norm += 360.0;
            try
            {
                CadHelper.EnsureRegApp(db, tr, RegAppRoll);
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppRoll),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, norm.ToString("0.#", CultureInfo.InvariantCulture))))
                {
                    ent.XData = rb;
                }
            }
            catch { }
        }

        private static double ReadShaftRotationDeg(Entity ent)
        {
            if (ent == null) return 0.0;
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppShaftRot);
                if (rb == null) return 0.0;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            double val;
                            if (double.TryParse(tv.Value.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out val))
                                return val;
                        }
                    }
                }
            }
            catch { }
            return 0.0;
        }

        private static void AddShaftRotationDeg(Database db, Transaction tr, Entity ent, double deltaDeg)
        {
            if (db == null || tr == null || ent == null) return;
            try
            {
                double cur = ReadShaftRotationDeg(ent);
                double next = (cur + deltaDeg) % 360.0;
                RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
                if (!rat.Has(RegAppShaftRot))
                {
                    rat.UpgradeOpen();
                    RegAppTableRecord rec = new RegAppTableRecord();
                    rec.Name = RegAppShaftRot;
                    rat.Add(rec);
                    tr.AddNewlyCreatedDBObject(rec, true);
                }
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppShaftRot),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, next.ToString("0.###", CultureInfo.InvariantCulture))))
                {
                    ent.XData = rb;
                }
            }
            catch { }
        }

        public static bool RotateEntityInCad(string handleHex, double deltaDeg, string part, out string message)
        {
            message = "";
            if (string.IsNullOrWhiteSpace(handleHex)) { message = "Thiếu Handle đối tượng."; return false; }
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) { message = "Không có bản vẽ AutoCAD nào đang mở."; return false; }
            string partTag = (part ?? "NORMAL").Trim().ToUpperInvariant();

            try
            {
                long hVal = Convert.ToInt64(handleHex.Trim(), 16);
                Database db = doc.Database;
                ObjectId id;
                if (!db.TryGetObjectId(new Handle(hVal), out id) || id.IsNull || id.IsErased)
                {
                    message = "Không tìm thấy đối tượng trong bản vẽ hiện tại.";
                    return false;
                }

                double rad = deltaDeg * Math.PI / 180.0;
                using (DocumentLock docLock = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    Entity ent = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                    if (ent == null) { message = "Không thể mở đối tượng để xoay."; return false; }

                    if (partTag == "ROLL")
                    {
                        double newRoll = AddRollDeg(db, tr, ent, deltaDeg);
                        tr.Commit();
                        string faceLbl = (Math.Abs(newRoll - 90.0) < 1.0) ? "Áp tường (Mở trước)"
                            : (Math.Abs(newRoll - 180.0) < 1.0) ? "Úp xuống (Mở dưới)"
                            : (Math.Abs(newRoll - 270.0) < 1.0) ? "Áp tường (Mở sau)"
                            : "Ngửa lên (Mở trên)";
                        message = string.Format(CultureInfo.InvariantCulture, "Đã lật mặt cắt máng sang {0:0}° — {1}.", newRoll, faceLbl);
                        return true;
                    }

                    if (partTag == "SHAFT")
                    {
                        // Chỉ xoay riêng đoạn TMC trục đứng 3D quanh tâm của nó, giữ nguyên Co / Tê đứng yên!
                        AddShaftRotationDeg(db, tr, ent, deltaDeg);
                        tr.Commit();
                        message = string.Format(CultureInfo.InvariantCulture, "Đã xoay riêng đoạn trục đứng {0:0}° (giữ nguyên Co/Tê).", deltaDeg);
                        return true;
                    }

                    Point3d pivot = Point3d.Origin;
                    BlockReference bref = ent as BlockReference;
                    if (bref != null) pivot = bref.Position;
                    else
                    {
                        try
                        {
                            Extents3d ext = ent.GeometricExtents;
                            pivot = new Point3d(0.5 * (ext.MinPoint.X + ext.MaxPoint.X), 0.5 * (ext.MinPoint.Y + ext.MaxPoint.Y), 0.0);
                        }
                        catch { }
                    }
                    ent.TransformBy(Matrix3d.Rotation(rad, Vector3d.ZAxis, pivot));
                    if (partTag == "CO")
                    {
                        // Bù góc ngược cho đoạn trục đứng để chỉ xoay riêng Co / Tê, không kéo xoay cả cụm!
                        AddShaftRotationDeg(db, tr, ent, -deltaDeg);
                    }
                    tr.Commit();
                }

                message = string.Format(CultureInfo.InvariantCulture, "Đã xoay riêng đối tượng {0:0}° trên AutoCAD (Handle {1}).", deltaDeg, handleHex);
                return true;
            }
            catch (Exception ex)
            {
                message = "Lỗi xoay đối tượng CAD: " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Lệnh M (Move 3D): Dịch chuyển đối tượng thực trên AutoCAD theo (dx, dy) và cập nhật cao độ EL khi có dz.
        /// </summary>
        public static bool MoveEntityInCad(string handleHex, double dxMm, double dyMm, double dzMm, double baseElMm, out string message)
        {
            message = "";
            if (string.IsNullOrWhiteSpace(handleHex)) { message = "Thiếu Handle đối tượng."; return false; }
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) { message = "Không có bản vẽ AutoCAD nào đang mở."; return false; }

            try
            {
                long hVal = Convert.ToInt64(handleHex.Trim(), 16);
                Database db = doc.Database;
                ObjectId id;
                if (!db.TryGetObjectId(new Handle(hVal), out id) || id.IsNull || id.IsErased)
                {
                    message = "Không tìm thấy đối tượng trong bản vẽ hiện tại.";
                    return false;
                }

                if (Math.Abs(dxMm) >= 0.5 || Math.Abs(dyMm) >= 0.5)
                {
                    using (DocumentLock docLock = doc.LockDocument())
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        Entity ent = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                        if (ent == null) { message = "Không thể mở đối tượng để di chuyển."; return false; }
                        ent.TransformBy(Matrix3d.Displacement(new Vector3d(dxMm, dyMm, 0.0)));
                        tr.Commit();
                    }
                }

                if (Math.Abs(dzMm) >= 0.5)
                {
                    double newEl = baseElMm + dzMm;
                    string elevMsg;
                    UpdateEntityElevationInCad(handleHex, newEl, out elevMsg);
                }

                message = string.Format(CultureInfo.InvariantCulture,
                    "Đã di chuyển đối tượng Handle {0} (ΔX={1:+0;-0;0}, ΔY={2:+0;-0;0}, ΔZ={3:+0;-0;0} mm).",
                    handleHex, dxMm, dyMm, dzMm);
                return true;
            }
            catch (Exception ex)
            {
                message = "Lỗi di chuyển đối tượng CAD: " + ex.Message;
                return false;
            }
        }

        private static void ZoomCadToExtents(Document doc, Point3d minPt, Point3d maxPt, double padFactor)
        {
            using (DocumentLock docLock = doc.LockDocument())
            {
                Editor ed = doc.Editor;
                using (ViewTableRecord view = ed.GetCurrentView())
                {
                    double w = Math.Max(400.0, (maxPt.X - minPt.X) * padFactor);
                    double h = Math.Max(400.0, (maxPt.Y - minPt.Y) * padFactor);
                    double cx = 0.5 * (minPt.X + maxPt.X);
                    double cy = 0.5 * (minPt.Y + maxPt.Y);

                    view.CenterPoint = new Point2d(cx, cy);
                    view.Width = w;
                    view.Height = h;
                    ed.SetCurrentView(view);
                }
            }
        }

        public static bool UpdateEntityElevationInCad(string handleHex, double newElevationMm, out string message)
        {
            message = "";
            if (string.IsNullOrWhiteSpace(handleHex))
            {
                message = "Không tìm thấy Handle đối tượng CAD.";
                return false;
            }
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                message = "Không có bản vẽ AutoCAD nào đang mở.";
                return false;
            }

            try
            {
                long hVal = Convert.ToInt64(handleHex.Trim(), 16);
                Database db = doc.Database;
                ObjectId id;
                if (!db.TryGetObjectId(new Handle(hVal), out id) || id.IsNull || id.IsErased)
                {
                    message = "Đối tượng đã bị xóa hoặc không tồn tại trong bản vẽ hiện tại.";
                    return false;
                }

                string elevText = FormatElevationText(newElevationMm);

                using (DocumentLock docLock = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    Entity ent = tr.GetObject(id, OpenMode.ForWrite) as Entity;
                    if (ent == null)
                    {
                        message = "Không thể mở đối tượng để ghi.";
                        return false;
                    }

                    // 1. Ghi Universal XData NTT_MEP3D_DATA
                    StampMep3DOverride(db, tr, ent, newElevationMm);

                    // 2. Nếu là TMC -> đồng bộ luôn NTT_TMC_DATA
                    CableTrayParams tmcP = null;
                    if (CableTrayService.TryReadTmcXData(ent, out tmcP) && tmcP != null)
                    {
                        tmcP.ElevationText = elevText;
                        CableTrayService.StampTmcXData(db, tr, ent, tmcP);
                    }

                    // 3. Nếu là Ống điện -> đồng bộ luôn NTT_CONDUIT_DATA
                    TryUpdateConduitXDataElevation(db, tr, ent, elevText);

                    // 4. Nếu là Ống gió / Thiết bị HVAC SMACNA -> đồng bộ luôn NTT_HVAC_DUCT (BOP)
                    DuctMetadata ductMeta = DuctMetadata.ReadFromEntity(ent);
                    if (ductMeta != null)
                    {
                        ductMeta.BopMm = newElevationMm;
                        DuctMetadata.AttachToEntity(tr, db, ent, ductMeta);
                    }

                    tr.Commit();
                }

                message = string.Format(CultureInfo.InvariantCulture, "Đã lưu cao độ {0} xuống AutoCAD (Handle {1}).", elevText, handleHex);
                return true;
            }
            catch (Exception ex)
            {
                message = "Lỗi cập nhật cao độ CAD: " + ex.Message;
                return false;
            }
        }

        public static int BatchAssignElevationToSelection(double newElevationMm)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return 0;

            Editor ed = doc.Editor;
            string elevText = FormatElevationText(newElevationMm);

            PromptSelectionOptions pso = new PromptSelectionOptions();
            pso.MessageForAdding = string.Format("\nChọn các đối tượng MEP cần gán cao độ {0}: ", elevText);
            PromptSelectionResult psr = ed.GetSelection(pso);
            if (psr.Status != PromptStatus.OK || psr.Value == null) return 0;

            int updated = 0;
            Database db = doc.Database;
            using (DocumentLock docLock = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (SelectedObject so in psr.Value)
                {
                    if (so == null || so.ObjectId.IsNull) continue;
                    Entity ent = tr.GetObject(so.ObjectId, OpenMode.ForWrite, false) as Entity;
                    if (ent == null) continue;

                    StampMep3DOverride(db, tr, ent, newElevationMm);

                    CableTrayParams tmcP = null;
                    if (CableTrayService.TryReadTmcXData(ent, out tmcP) && tmcP != null)
                    {
                        tmcP.ElevationText = elevText;
                        CableTrayService.StampTmcXData(db, tr, ent, tmcP);
                    }
                    TryUpdateConduitXDataElevation(db, tr, ent, elevText);
                    DuctMetadata ductMeta = DuctMetadata.ReadFromEntity(ent);
                    if (ductMeta != null)
                    {
                        ductMeta.BopMm = newElevationMm;
                        DuctMetadata.AttachToEntity(tr, db, ent, ductMeta);
                    }
                    updated++;
                }
                tr.Commit();
            }

            ed.WriteMessage(string.Format("\n[NTT 3D] Đã gán cao độ {0} cho {1} đối tượng MEP.\n", elevText, updated));
            return updated;
        }

        public static bool ToggleCad3DLayer(out bool isNowVisible, out string message)
        {
            isNowVisible = false;
            message = "";
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                message = "Không có bản vẽ AutoCAD nào đang mở.";
                return false;
            }
            try
            {
                Database db = doc.Database;
                using (DocumentLock docLock = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                    if (!lt.Has(Layer3DLod300))
                    {
                        lt.UpgradeOpen();
                        LayerTableRecord ltr = new LayerTableRecord();
                        ltr.Name = Layer3DLod300;
                        ltr.IsOff = false;
                        ltr.IsFrozen = false;
                        lt.Add(ltr);
                        tr.AddNewlyCreatedDBObject(ltr, true);
                        isNowVisible = true;
                    }
                    else
                    {
                        LayerTableRecord ltr = (LayerTableRecord)tr.GetObject(lt[Layer3DLod300], OpenMode.ForWrite);
                        bool currentlyHidden = ltr.IsOff || ltr.IsFrozen;
                        ltr.IsOff = !currentlyHidden;
                        ltr.IsFrozen = !currentlyHidden;
                        isNowVisible = currentlyHidden;
                    }
                    tr.Commit();
                }
                try { doc.Editor.Regen(); } catch { }
                message = isNowVisible
                    ? "Đã BẬT lớp 3D khối Solid LOD300 (" + Layer3DLod300 + ") trên ModelSpace AutoCAD."
                    : "Đã TẮT & ĐÓNG BĂNG lớp 3D (" + Layer3DLod300 + ") — Bản vẽ AutoCAD trở về 2D thuần sạch đẹp.";
                return true;
            }
            catch (Exception ex)
            {
                message = "Lỗi bật/tắt lớp 3D CAD: " + ex.Message;
                return false;
            }
        }

        public static string FormatElevationText(double elevMm)
        {
            double r = Math.Round(elevMm);
            return string.Format(CultureInfo.InvariantCulture, "{0}{1:0}mm", r >= 0 ? "+" : "", r);
        }

        public static bool TryParseElevationMm(string text, out double mmVal)
        {
            return CadHelper.TryParseElevationMm(text, out mmVal);
        }

        #endregion

        #region Internal Extraction — Block & Curve

        private class Mep3DOverride
        {
            public double ElevationMm { get; set; }
            public bool HasElevation { get; set; }
            public bool IsWallMounted { get; set; }
        }

        private class TextHint
        {
            public Point3d Position { get; set; }
            public string Layer { get; set; }
            public double WidthMm { get; set; }
            public double HeightMm { get; set; }
            public double DiameterMm { get; set; }
            public double ElevationMm { get; set; }
            public bool HasElevation { get; set; }
            public double Z1Mm { get; set; }
            public double Z2Mm { get; set; }
            public bool HasZTransition { get; set; }
        }

        private static void EnsureRegApp(Database db, Transaction tr, string appName)
        {
            CadHelper.EnsureRegApp(db, tr, appName);
        }

        private static void StampMep3DOverride(Database db, Transaction tr, Entity ent, double elevMm)
        {
            EnsureRegApp(db, tr, RegAppMep3D);
            string payload = string.Format(CultureInfo.InvariantCulture, "M3D|{0:0.##}", elevMm);
            using (ResultBuffer rb = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppMep3D),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
            {
                ent.XData = rb;
            }
        }

        private static bool TryReadMep3DOverride(Entity ent, out Mep3DOverride ov)
        {
            ov = null;
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppMep3D);
                if (rb == null) return false;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string s = tv.Value.ToString();
                            if (s.StartsWith("M3D|"))
                            {
                                string[] parts = s.Split('|');
                                Mep3DOverride res = new Mep3DOverride();
                                double val;
                                if (parts.Length >= 2 && double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out val))
                                {
                                    res.ElevationMm = val;
                                    res.HasElevation = true;
                                }
                                for (int pi = 2; pi < parts.Length; pi++)
                                {
                                    if (string.Equals(parts[pi], "WALL", StringComparison.OrdinalIgnoreCase))
                                        res.IsWallMounted = true;
                                }
                                if (res.HasElevation || res.IsWallMounted)
                                {
                                    ov = res;
                                    return true;
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static void TryUpdateConduitXDataElevation(Database db, Transaction tr, Entity ent, string elevText)
        {
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppConduit);
                if (rb == null) return;
                List<TypedValue> updated = new List<TypedValue>();
                bool changed = false;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string s = tv.Value.ToString();
                            if (s.StartsWith("CDT|"))
                            {
                                string[] parts = s.Split('|');
                                if (parts.Length >= 7)
                                {
                                    parts[5] = elevText;
                                    updated.Add(new TypedValue(tv.TypeCode, string.Join("|", parts)));
                                    changed = true;
                                    continue;
                                }
                            }
                        }
                        updated.Add(tv);
                    }
                }
                if (changed)
                {
                    EnsureRegApp(db, tr, RegAppConduit);
                    using (ResultBuffer newRb = new ResultBuffer(updated.ToArray()))
                    {
                        ent.XData = newRb;
                    }
                }
            }
            catch { }
        }

        private static bool TryReadConduitXData(Entity ent, out int kindInt, out int diamMm, out string elevText, out string matTag)
        {
            kindInt = 0; diamMm = 20; elevText = ""; matTag = "PVC";
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppConduit);
                if (rb == null) return false;
                bool found = false;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string s = tv.Value.ToString();
                            if (s.StartsWith("CDT|"))
                            {
                                string[] parts = s.Split('|');
                                if (parts.Length >= 6)
                                {
                                    int k, d;
                                    if (int.TryParse(parts[1], out k)) kindInt = k;
                                    if (int.TryParse(parts[2], out d) && d > 0) diamMm = d;
                                    elevText = parts[5];
                                    found = true;
                                }
                                for (int pi = 6; pi < parts.Length; pi++)
                                {
                                    if (parts[pi].StartsWith("MAT:", StringComparison.OrdinalIgnoreCase))
                                        matTag = parts[pi].Substring(4).Trim().ToUpperInvariant();
                                }
                            }
                            else if (s.StartsWith("MAT="))
                            {
                                matTag = s.Substring(4).Trim().ToUpperInvariant();
                            }
                        }
                    }
                }
                return found;
            }
            catch { return false; }
        }

        private static void TryReadConduitTransitionXData(Entity ent, out double trueLenMm, out double z1Mm, out double z2Mm, out bool hasZPair)
        {
            trueLenMm = 0.0; z1Mm = 0.0; z2Mm = 0.0; hasZPair = false;
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppConduit);
                if (rb == null) return;
                bool hasZ1 = false, hasZ2 = false;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string s = tv.Value.ToString();
                            if (!s.StartsWith("CDT|")) continue;
                            string[] parts = s.Split('|');
                            if (parts.Length >= 7)
                            {
                                double lenVal;
                                if (double.TryParse(parts[6], NumberStyles.Any, CultureInfo.InvariantCulture, out lenVal) && lenVal > 0.0)
                                    trueLenMm = lenVal;
                            }
                            for (int pi = 7; pi < parts.Length; pi++)
                            {
                                string tok = parts[pi];
                                if (tok.StartsWith("Z1:", StringComparison.OrdinalIgnoreCase))
                                {
                                    double v;
                                    if (TryParseElevationMm(tok.Substring(3), out v)) { z1Mm = v; hasZ1 = true; }
                                }
                                else if (tok.StartsWith("Z2:", StringComparison.OrdinalIgnoreCase))
                                {
                                    double v;
                                    if (TryParseElevationMm(tok.Substring(3), out v)) { z2Mm = v; hasZ2 = true; }
                                }
                            }
                        }
                    }
                }
                hasZPair = hasZ1 && hasZ2;
            }
            catch { }
        }

        private static TextHint FindNearestZTransitionHint(List<TextHint> hints, double x, double y, double maxDist)
        {
            if (hints == null || hints.Count == 0) return null;
            TextHint best = null;
            double bestD2 = maxDist * maxDist;
            for (int i = 0; i < hints.Count; i++)
            {
                TextHint h = hints[i];
                if (h == null || !h.HasZTransition) continue;
                double dx = h.Position.X - x;
                double dy = h.Position.Y - y;
                double d2 = dx * dx + dy * dy;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    best = h;
                }
            }
            return best;
        }

        private static double MeasureLocalPlanLengthOfBlock(Transaction tr, BlockReference bref, double fallbackLen)
        {
            try
            {
                BlockTableRecord btr = tr.GetObject(bref.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                if (btr == null) return fallbackLen;
                double maxX = 0.0;
                foreach (ObjectId eid in btr)
                {
                    Line ln = tr.GetObject(eid, OpenMode.ForRead) as Line;
                    if (ln != null)
                    {
                        if (ln.StartPoint.X > maxX) maxX = ln.StartPoint.X;
                        if (ln.EndPoint.X > maxX) maxX = ln.EndPoint.X;
                    }
                }
                return (maxX >= 20.0) ? maxX : fallbackLen;
            }
            catch { return fallbackLen; }
        }

        private static string GetEffectiveBlockName(Transaction tr, BlockReference bref)
        {
            try
            {
                if (bref.IsDynamicBlock && !bref.DynamicBlockTableRecord.IsNull)
                {
                    BlockTableRecord dynRec = tr.GetObject(bref.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (dynRec != null && !string.IsNullOrEmpty(dynRec.Name)) return dynRec.Name;
                }
                return bref.Name ?? "";
            }
            catch { return bref.Name ?? ""; }
        }

        private static string DetectHvacSystemCode(string metaSysCode, string layerName, string blockName)
        {
            string m = (metaSysCode ?? "").Trim().ToUpperInvariant();
            if (m == "SA" || m == "SAD") return "SA";
            if (m == "RA" || m == "RAD") return "RA";
            if (m == "FA" || m == "FAD") return "FA";
            if (m == "EA" || m == "EAD") return "EA";
            if (m == "SEA" || m == "SEAD") return "SEA";

            string all = ((layerName ?? "") + " " + (blockName ?? "")).ToUpperInvariant();
            if (all.Contains("SEAD") || all.Contains("-SEA") || all.Contains("_SEA") || all.Contains("KHOI") || all.Contains("SMOKE")) return "SEA";
            if (all.Contains("RAD") || all.Contains("-RA") || all.Contains("_RA") || all.Contains("ONG_HOI") || all.Contains("HOI")) return "RA";
            if (all.Contains("FAD") || all.Contains("-FA") || all.Contains("_FA") || all.Contains("ONG_TUOI") || all.Contains("TUOI")) return "FA";
            if (all.Contains("EAD") || all.Contains("-EA") || all.Contains("_EA") || all.Contains("ONG_THAI") || all.Contains("THAI")) return "EA";
            return "SA";
        }

        private static string GetHvacSystemColorHex(string sysCode)
        {
            if (sysCode == "RA") return "#FF9100";  // RAD Hồi — Cam
            if (sysCode == "FA") return "#00E676";  // FAD Tươi — Xanh lá
            if (sysCode == "EA") return "#FF5252";  // EAD Thải — Đỏ
            if (sysCode == "SEA") return "#E879F9"; // SEAD Khói — Tím
            return "#00E5FF";                       // SAD Cấp — Cyan
        }

        private static Mep3DItem BuildHvacSmacnaMep3DItem(
            BlockReference bref, string bName, DuctMetadata meta,
            Mep3DSceneSettings settings, Mep3DOverride ov, ref int seq)
        {
            string bUpper = (bName ?? "").ToUpperInvariant();
            string part = meta != null && !string.IsNullOrEmpty(meta.PartType) ? meta.PartType.ToUpperInvariant() : "DEVICE";
            string sysCode = DetectHvacSystemCode(meta != null ? meta.SystemCode : null, bref.Layer, bName);
            bool isRound = (meta != null && string.Equals(meta.Shape, "ROUND", StringComparison.OrdinalIgnoreCase))
                           || bUpper.Contains("-ROUND") || bUpper.Contains("-RDUCT") || bUpper.Contains("-RELBOW")
                           || bUpper.Contains("-FLEX") || bUpper.Contains("-SFLEX");

            double bopMm = 2800.0;
            bool hasEl = false;
            if (ov != null && ov.HasElevation) { bopMm = ov.ElevationMm; hasEl = true; }
            else if (meta != null && meta.BopMm > 1.0) { bopMm = meta.BopMm; hasEl = true; }
            else if (bref.Position.Z > 10.0) { bopMm = bref.Position.Z; hasEl = true; }

            double w1 = (meta != null && meta.W1 > 10.0) ? meta.W1 : Math.Max(150.0, Math.Abs(bref.ScaleFactors.Y) * 1000.0);
            double h1 = (meta != null && meta.H1 > 10.0) ? meta.H1 : (isRound ? w1 : 250.0);
            double len = (meta != null && meta.LengthMm > 10.0) ? meta.LengthMm : Math.Max(200.0, Math.Abs(bref.ScaleFactors.X) * 1000.0);
            double w2 = (meta != null && meta.W2 > 10.0) ? meta.W2 : w1;

            string colorHex = GetHvacSystemColorHex(sysCode);

            double rot = bref.Rotation;
            double cos = Math.Cos(rot);
            double sin = Math.Sin(rot);
            Point3d p0 = bref.Position;

            seq++;
            Mep3DItem it = new Mep3DItem
            {
                Id = "HVAC_" + seq,
                EntityHandle = bref.Handle.ToString(),
                System = Mep3DSystem.HvacDuct,
                LayerName = bref.Layer,
                BlockName = bName,
                ColorHex = colorHex,
                HvacSystemCode = sysCode,
                WidthMm = w1,
                DepthMm = len,
                HeightMm = h1,
                DiameterMm = isRound ? w1 : 0.0,
                ElevationMm = bopMm,
                ElevationText = FormatElevationText(bopMm),
                HasExplicitElevation = hasEl,
                LengthMm = len,
                IsSteel = true,
                RotationRad = rot,
                SubType = string.Format("Ống gió {0} ({1})", sysCode, part)
            };

            string teeRaw = DuctTeeParams.ReadRawFromEntity(bref);
            if (!string.IsNullOrEmpty(teeRaw))
            {
                it.Shape = isRound ? Mep3DShapeType.Cylinder : Mep3DShapeType.RectBox;
                it.Center = new Mep3DPoint(p0.X, p0.Y, bopMm);
                it.WidthMm = w1;
                it.HeightMm = h1;
                it.DepthMm = len;
                it.RotationRad = rot;
                it.TeeSpecRaw = teeRaw;
                it.SubType = part == "TEE_PANTS1" ? string.Format("Chạc ba kiểu 1 — {0} ({1:0}×{2:0})", sysCode, w1, h1)
                           : (part == "TEE_RAD2" ? string.Format("Chạc ba kiểu 2 — {0} ({1:0}×{2:0})", sysCode, w1, h1)
                                                 : string.Format("Chạc Y45 tròn — {0} (Ø{1:0})", sysCode, w1));
            }
            else if (part == "RECT2ROUND")
            {
                it.Shape = Mep3DShapeType.RectBox;
                it.Center = new Mep3DPoint(p0.X, p0.Y, bopMm);
                it.WidthMm = w1;
                it.HeightMm = h1;
                it.BranchWidthMm = w2 > 10.0 ? w2 : Math.Min(w1, h1);
                it.DepthMm = len > 60.0 ? len : Math.Max(220.0, w1 * 0.55);
                it.RotationRad = rot;
                it.TeeSpecRaw = "RECT2ROUND";
                it.SubType = string.Format("Đầu nối Vuông→Tròn {0} ({1:0}x{2:0} → Ø{3:0})", sysCode, w1, h1, it.BranchWidthMm);
            }
            else if (part == "STRAIGHT" || part == "RECT_TDC" || part == "RECT_C" || part == "ROUND_SPIRAL"
                || part == "REDUCER" || part == "OFFSET_Z" || part == "ENDCAP")
            {
                it.Shape = isRound ? Mep3DShapeType.RoundPipe : Mep3DShapeType.RectBox;
                it.WidthMm = w1;
                it.HeightMm = h1;
                double h2 = (meta != null && meta.H2 > 10.0) ? meta.H2 : h1;
                if (part == "REDUCER" || part == "RECT2ROUND" || Math.Abs(w2 - w1) > 1.0 || Math.Abs(h2 - h1) > 1.0)
                {
                    it.BranchWidthMm = w2;
                    it.EndHeightMm = h2;
                    it.SubType = string.Format("Côn thu {0} ({1:0}x{2:0} -> {3:0}x{4:0})", sysCode, w1, h1, w2, h2);
                }
                double zLine = isRound ? (bopMm + w1 * 0.5) : bopMm;
                it.PathPoints.Add(new Mep3DPoint(p0.X, p0.Y, zLine));
                it.PathPoints.Add(new Mep3DPoint(p0.X + cos * len, p0.Y + sin * len, zLine));
            }
            else if (part == "ELBOW90_VANE" || part == "ELBOW90_SQUARE"
                     || bUpper.Contains("ELBOW90-SQ") || bUpper.Contains("ELBOW90V-") || bUpper.Contains("ELBOW90-VANE"))
            {
                it.Shape = Mep3DShapeType.RectBox;
                it.Center = new Mep3DPoint(p0.X, p0.Y, bopMm);
                it.WidthMm = w1;
                it.HeightMm = h1;
                it.DepthMm = 100.0; // Cổ thẳng chuẩn L = L' = 100mm
                it.RotationRad = rot;
                it.SubType = string.Format("Co vuông hướng dòng 90° {0} ({1:0}x{2:0})", sysCode, w1, h1);
            }
            else if (part == "ELBOW90" || part == "ELBOW45" || part == "ELBOW90_RECT" || part == "ELBOW45_RECT" || part == "ELBOW90_ROUND" || part == "ELBOW45_ROUND")
            {
                it.Shape = isRound ? Mep3DShapeType.RoundPipe : Mep3DShapeType.RectBox;
                bool is45 = part.Contains("45");
                double angRad = (is45 ? 45.0 : 90.0) * Math.PI / 180.0;
                double rCtr = w1;
                double zLine = isRound ? (bopMm + w1 * 0.5) : bopMm;
                int segs = is45 ? 10 : 18;
                double aStart = -Math.PI * 0.5;
                double aEnd = aStart + angRad;
                double epsAng = 0.005; // Điểm dẫn tiếp tuyến đầu/cuối để mặt cắt & bích TDC vuông góc tuyệt đối 90° với ống thẳng

                List<double> angs = new List<double>();
                angs.Add(aStart);
                angs.Add(aStart + epsAng);
                for (int i = 1; i < segs; i++)
                {
                    angs.Add(aStart + angRad * i / segs);
                }
                angs.Add(aEnd - epsAng);
                angs.Add(aEnd);

                for (int i = 0; i < angs.Count; i++)
                {
                    double a = angs[i];
                    double lx = rCtr * Math.Cos(a);
                    double ly = rCtr + rCtr * Math.Sin(a);
                    double wx = p0.X + lx * cos - ly * sin;
                    double wy = p0.Y + lx * sin + ly * cos;
                    it.PathPoints.Add(new Mep3DPoint(wx, wy, zLine));
                }
                it.SubType = string.Format("Co gió {0}° {1} ({2:0}x{3:0})", is45 ? 45 : 90, sysCode, w1, h1);
            }
            else if (part == "FLEX" || part == "FLEX_3D")
            {
                it.Shape = Mep3DShapeType.RoundPipe;
                it.IsFlexible = true;
                it.DiameterMm = w1;
                double zLine = bopMm + w1 * 0.5;

                // Ưu tiên 1: Đọc chuỗi điểm đường cong 360° thực tế từ XData NTT_HVAC_FLEX_PTS (khớp 100% với 2D!)
                ResultBuffer rbPts = bref.GetXDataForApplication(DuctDrawingService.RegAppFlexPath);
                if (rbPts != null)
                {
                    try
                    {
                        TypedValue[] tvs = rbPts.AsArray();
                        for (int i = 0; i < tvs.Length; i++)
                        {
                            if (tvs[i].TypeCode == (int)DxfCode.ExtendedDataWorldXCoordinate && tvs[i].Value is Point3d)
                            {
                                Point3d pt = (Point3d)tvs[i].Value;
                                it.PathPoints.Add(new Mep3DPoint(pt.X, pt.Y, Math.Abs(pt.Z) > 1.0 ? pt.Z : zLine));
                            }
                        }
                    }
                    finally { rbPts.Dispose(); }
                }

                // Fallback nếu là ống mềm cũ không có NTT_HVAC_FLEX_PTS
                if (it.PathPoints.Count < 2)
                {
                    double dx = len;
                    double dy = 0.0;
                    if (bUpper.StartsWith("NTT-DUCT-SFLEX-"))
                    {
                        string[] tk = bUpper.Split('-');
                        if (tk.Length >= 5)
                        {
                            double parsedDx;
                            if (double.TryParse(tk[3], NumberStyles.Any, CultureInfo.InvariantCulture, out parsedDx)) dx = parsedDx;
                            string dyStr = tk[4];
                            double parsedDy;
                            if (dyStr.Length > 1 && double.TryParse(dyStr.Substring(1), NumberStyles.Any, CultureInfo.InvariantCulture, out parsedDy))
                            {
                                dy = dyStr[0] == 'N' ? -parsedDy : parsedDy;
                            }
                        }
                    }
                    double handle = dx * 0.48;
                    int steps = 7;
                    for (int i = 0; i <= steps; i++)
                    {
                        double t = (double)i / steps;
                        double mt = 1.0 - t;
                        double lx = 3.0 * mt * mt * t * handle + 3.0 * mt * t * t * (dx - handle) + t * t * t * dx;
                        double ly = 3.0 * mt * t * t * dy + t * t * t * dy;
                        it.PathPoints.Add(new Mep3DPoint(p0.X + lx * cos - ly * sin, p0.Y + lx * sin + ly * cos, zLine));
                    }
                }
                it.SubType = string.Format("Ống mềm Flex Ø{0:0} ({1})", w1, sysCode);
            }
            else if (part == "CANVAS" || bUpper.StartsWith("NTT-3D-CANVAS"))
            {
                it.Shape = Mep3DShapeType.RectBox;
                it.Center = new Mep3DPoint(p0.X, p0.Y, bopMm);
                it.WidthMm = w1;
                it.HeightMm = h1;
                it.DepthMm = len > 40.0 ? len : 150.0;
                it.RotationRad = rot;
                it.SubType = string.Format("Khớp nối mềm Canvas {0} ({1:0}x{2:0}, L={3:0}mm)", sysCode, w1, h1, it.DepthMm);
            }
            else if (part == "PLENUM_SUP" || bUpper.StartsWith("NTT-3D-SPLENUM"))
            {
                it.Shape = Mep3DShapeType.RectBox;
                it.Center = new Mep3DPoint(p0.X, p0.Y, bopMm);
                it.WidthMm = w1;
                it.HeightMm = h1;
                it.DepthMm = len > 80.0 ? len : 320.0;
                it.RotationRad = rot;
                it.SubType = string.Format("Hộp gió cấp FCU ({0:0}x{1:0}x{2:0})", w1, h1, it.DepthMm);
            }
            else if (part == "PLENUM_RET" || bUpper.StartsWith("NTT-3D-PLENUM"))
            {
                it.Shape = Mep3DShapeType.RectBox;
                it.Center = new Mep3DPoint(p0.X, p0.Y, bopMm);
                it.WidthMm = w1;
                it.HeightMm = h1;
                it.DepthMm = len > 80.0 ? len : 300.0;
                it.RotationRad = rot;
                it.SubType = string.Format("Hộp gió hồi Plenum FCU ({0:0}x{1:0}x{2:0})", w1, h1, it.DepthMm);
            }
            else if (part == "SHOETAP" || part == "SHOETAP_RECT" || part == "SHOETAP_R2C" || part == "SHOETAP_VCD" || part == "SADDLE45_ROUND" || part == "SPININ_COLLAR")
            {
                it.Shape = Mep3DShapeType.RectBox;
                it.Center = new Mep3DPoint(p0.X, p0.Y, bopMm);
                it.WidthMm = w1;
                it.HeightMm = h1;
                it.DepthMm = Math.Max(140.0, len > 50.0 ? len : w1 * 0.7);
                it.IsWallMounted = (bref.ScaleFactors.Y < 0.0);
                it.SubType = string.Format("Gót giày {0} ({1})", bName, sysCode);
            }
            else if (part == "TEE" || part == "WYE" || part == "RADTEE")
            {
                it.Shape = Mep3DShapeType.RectBox;
                double neck = Math.Max(200.0, w1 * 0.7);
                double ny = bref.ScaleFactors.Y < 0 ? -neck : neck;
                it.PathPoints.Add(new Mep3DPoint(p0.X, p0.Y, bopMm));
                it.PathPoints.Add(new Mep3DPoint(p0.X - ny * sin, p0.Y + ny * cos, bopMm));
                it.SubType = string.Format("Rẽ nhánh {0} ({1:0}x{2:0})", part, w1, h1);
            }
            else if (part == "SLOPED")
            {
                it.Shape = isRound ? Mep3DShapeType.RoundPipe : Mep3DShapeType.RectBox;
                it.WidthMm = w1;
                it.HeightMm = h1;
                it.DiameterMm = w1;
                double z1 = bopMm;
                double z2 = bopMm;
                ResultBuffer rbSl = bref.GetXDataForApplication(DuctDrawingService.RegAppSlopeZ);
                if (rbSl != null)
                {
                    try
                    {
                        TypedValue[] tvs = rbSl.AsArray();
                        for (int k = 0; k < tvs.Length; k++)
                        {
                            if (tvs[k].TypeCode == (int)DxfCode.ExtendedDataAsciiString && tvs[k].Value is string)
                            {
                                string[] sp = ((string)tvs[k].Value).Split('|');
                                if (sp.Length >= 2)
                                {
                                    double parsed1, parsed2;
                                    if (double.TryParse(sp[0], NumberStyles.Any, CultureInfo.InvariantCulture, out parsed1)) z1 = parsed1;
                                    if (double.TryParse(sp[1], NumberStyles.Any, CultureInfo.InvariantCulture, out parsed2)) z2 = parsed2;
                                }
                            }
                        }
                    }
                    finally { rbSl.Dispose(); }
                }
                double zOff = isRound ? (w1 * 0.5) : 0.0;
                it.PathPoints.Add(new Mep3DPoint(p0.X, p0.Y, z1 + zOff));
                it.PathPoints.Add(new Mep3DPoint(p0.X + cos * len, p0.Y + sin * len, z2 + zOff));
                it.SubType = isRound
                    ? string.Format("Ống gió nghiêng {0} (Ø{1:0})", sysCode, w1)
                    : string.Format("Ống gió nghiêng {0} ({1:0}x{2:0})", sysCode, w1, h1);
            }
            else if (part == "VERT_ELBOW90" || part == "VERT_ELBOW45")
            {
                it.Shape = isRound ? Mep3DShapeType.Cylinder : Mep3DShapeType.RectBox;
                it.Center = new Mep3DPoint(p0.X, p0.Y, bopMm);
                it.WidthMm = w1;
                it.HeightMm = h1;
                it.DiameterMm = w1;
                it.DepthMm = len;
                it.RotationRad = rot;
                string rawSl = "";
                ResultBuffer rbSl = bref.GetXDataForApplication(DuctDrawingService.RegAppSlopeZ);
                if (rbSl != null)
                {
                    try
                    {
                        TypedValue[] tvs = rbSl.AsArray();
                        for (int k = 0; k < tvs.Length; k++)
                        {
                            if (tvs[k].TypeCode == (int)DxfCode.ExtendedDataAsciiString && tvs[k].Value is string)
                            {
                                rawSl = (string)tvs[k].Value;
                                break;
                            }
                        }
                    }
                    finally { rbSl.Dispose(); }
                }
                it.TeeSpecRaw = "VELB|" + part + "|" + (isRound ? "R" : "Q") + "|" + rawSl;
                it.SubType = part == "VERT_ELBOW45"
                    ? string.Format("Co lơi đứng 45° {0} ({1:0}x{2:0})", sysCode, w1, h1)
                    : string.Format("Co đứng 90° {0} ({1:0}x{2:0})", sysCode, w1, h1);
            }
            else if (part == "RISER")
            {
                bool isRoundRiser = string.Equals(meta.Shape, "ROUND", StringComparison.OrdinalIgnoreCase);
                double riserH = len > 50.0 ? len : 3200.0;
                double riserZ = len > 50.0 ? bopMm : 0.0;
                it.Shape = isRoundRiser ? Mep3DShapeType.Cylinder : Mep3DShapeType.RectBox;
                it.WidthMm = w1;
                it.DepthMm = isRoundRiser ? w1 : h1;
                it.DiameterMm = w1;
                it.HeightMm = riserH;
                it.RotationRad = rot;
                it.Center = new Mep3DPoint(p0.X, p0.Y, riserZ);
                it.ElevationMm = riserZ;
                it.SubType = isRoundRiser
                    ? string.Format("Trục đứng Riser {0} (Ø{1:0})", sysCode, w1)
                    : string.Format("Trục đứng Riser {0} ({1:0}x{2:0})", sysCode, w1, h1);
            }
            else
            {
                // Quạt, FCU, AHU, ERV, Van VCD/FD/MFD/VAV, Miệng gió, Hộp Plenum, Chụp hút bếp, Giá treo
                it.Shape = (part.Contains("AXIAL") || part.Contains("JET") || part.Contains("ROOF") || part.Contains("ROUND"))
                    ? Mep3DShapeType.Cylinder
                    : Mep3DShapeType.RectBox;
                it.Center = new Mep3DPoint(p0.X, p0.Y, bopMm);
                it.WidthMm = len;
                it.DepthMm = w1;
                it.HeightMm = h1;
                if (part == "DIFFUSER" || part == "DIFF_SLOT")
                {
                    it.WidthMm = w1;
                    it.DepthMm = h1;
                    it.HeightMm = 240.0;
                }
                it.SubType = string.Format("Thiết bị HVAC: {0}", bName);
            }

            ComputeItemBounds(it);
            return it;
        }

        private static List<Mep3DItem> TryExtractBlockEntity(Transaction tr, BlockReference bref, Mep3DSceneSettings settings, Mep3DOverride ov, List<TextHint> textHints, ref int seq)
        {
            List<Mep3DItem> results = new List<Mep3DItem>();
            string bName = GetEffectiveBlockName(tr, bref);
            string bUpper = bName.ToUpperInvariant();
            string layerUpper = (bref.Layer ?? "").ToUpperInvariant();

            // Bỏ qua các bản sao 3D đồng bộ nội bộ (NTT_HVAC_3D_SYNC) để tránh vẽ đúp khi đã trích từ Block gốc
            ResultBuffer rbSyncSkip = bref.GetXDataForApplication(Duct3DBuilderService.RegApp3DMirror);
            if (rbSyncSkip != null)
            {
                rbSyncSkip.Dispose();
                return results;
            }

            // --- 0. PHỤ KIỆN TÊ ĐỨNG / CO VUÔNG ÁP TƯỜNG (NTT_WALL_FIT) ---
            CableTrayService.WallFitData wfData;
            if (CableTrayService.TryReadWallFitXData(bref, out wfData))
            {
                CableTrayParams wfTmcP;
                bool hasWfP = CableTrayService.TryReadTmcXData(bref, out wfTmcP) && wfTmcP != null;
                bool isLad = hasWfP && wfTmcP.Type == CableTrayType.Ladder;
                bool isTr = hasWfP && wfTmcP.Type == CableTrayType.Tray;
                double zBr = (ov != null && ov.HasElevation) ? ov.ElevationMm : wfData.ZBranchMm;
                Point3d wp = bref.Position;

                ElectricalLod300Kind wfLod = wfData.FitKind == 2
                    ? ElectricalLod300Kind.TrayRiserHorizTee
                    : (wfData.FitKind == 3 ? ElectricalLod300Kind.TrayVerticalCross
                        : (wfData.IsTee ? ElectricalLod300Kind.TrayWallTee : ElectricalLod300Kind.TrayWallElbow90));
                string wfSub = wfData.FitKind == 2
                    ? "Tê Đứng Mổ Ngang Ra Trần 0°"
                    : (wfData.FitKind == 3 ? "Thập Đứng 2 Chiều (Vertical Cross)"
                        : (wfData.IsTee ? "Tê Đứng áp tường (Wall-Tee)" : "Co Vuông áp tường (Wall-Elbow 90°)"));

                seq++;
                Mep3DItem wfItem = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.CableTray,
                    Shape = Mep3DShapeType.RectChannel,
                    LodKind = wfLod,
                    SubType = wfSub,
                    BlockName = bName,
                    LayerName = bref.Layer,
                    WidthMm = Math.Max(50.0, wfData.MainWMm),
                    BranchWidthMm = Math.Max(50.0, wfData.BranchWMm),
                    HeightMm = Math.Max(40.0, wfData.HeightMm),
                    ElevationMm = zBr,
                    IsLadder = isLad,
                    IsTrayPerforated = isTr,
                    ColorHex = (hasWfP && !string.IsNullOrEmpty(wfTmcP.StdColorHex)) ? wfTmcP.StdColorHex : "#CBD5E1"
                };
                wfItem.PathPoints.Add(new Mep3DPoint(wp.X, wp.Y, zBr));
                wfItem.PathPoints.Add(new Mep3DPoint(wp.X + wfData.BranchDirX * 500.0, wp.Y + wfData.BranchDirY * 500.0, zBr));
                wfItem.PathPoints.Add(new Mep3DPoint(wp.X + wfData.BackDirX * 500.0, wp.Y + wfData.BackDirY * 500.0, zBr + (wfData.ElbowUp ? 100.0 : -100.0)));
                ComputeItemBounds(wfItem);
                results.Add(wfItem);
                return results;
            }

            CableTrayService.WallShaftData wsData;
            if (CableTrayService.TryReadWallShaftXData(bref, out wsData))
            {
                CableTrayParams wsTmcP;
                bool hasWsP = CableTrayService.TryReadTmcXData(bref, out wsTmcP) && wsTmcP != null;
                bool isLad = hasWsP && wsTmcP.Type == CableTrayType.Ladder;
                bool isTr = hasWsP && wsTmcP.Type == CableTrayType.Tray;
                double zLo = Math.Min(wsData.Z1Mm, wsData.Z2Mm);
                double zHi = Math.Max(wsData.Z1Mm, wsData.Z2Mm);
                Point3d wp = bref.Position;

                seq++;
                Mep3DItem wsItem = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.CableTray,
                    Shape = Mep3DShapeType.RectChannel,
                    LodKind = ElectricalLod300Kind.TrayVerticalShaft,
                    SubType = "Trục đứng áp tường",
                    BlockName = bName,
                    LayerName = bref.Layer,
                    WidthMm = Math.Max(50.0, wsData.WidthMm),
                    HeightMm = Math.Max(40.0, wsData.HeightMm),
                    ElevationMm = zLo,
                    LengthMm = Math.Max(50.0, zHi - zLo),
                    IsLadder = isLad,
                    IsTrayPerforated = isTr,
                    ColorHex = (hasWsP && !string.IsNullOrEmpty(wsTmcP.StdColorHex)) ? wsTmcP.StdColorHex : "#CBD5E1"
                };
                wsItem.PathPoints.Add(new Mep3DPoint(wp.X, wp.Y, zHi));
                wsItem.PathPoints.Add(new Mep3DPoint(wp.X, wp.Y, zLo));
                wsItem.PathPoints.Add(new Mep3DPoint(wp.X + wsData.OpenDirX * 500.0, wp.Y + wsData.OpenDirY * 500.0, zHi));
                ComputeItemBounds(wsItem);
                results.Add(wsItem);
                return results;
            }

            // --- 0A. ỐNG, PHỤ KIỆN & VAN CẤP THOÁT NƯỚC LOD 400 (NTT-3D-UPVC / PPR / VALVE / FLEX / STRAINER / METER) ---
            PlumbingLod400BlockSpec ctnLodSpec = PlumbingService.FindLod400SpecByName(bName);
            if (ctnLodSpec != null)
            {
                // Đoạn ống thẳng đã được dựng chuẩn từ đường tim XData NTT_CTN_PIPE (có độ dốc thực) -> bỏ qua Block ống thẳng để không tạo hộp trùng!
                if (bUpper.StartsWith("NTT-3D-UPVC-PIPE-") || bUpper.StartsWith("NTT-3D-PPR-PIPE-") ||
                    bUpper.StartsWith("NTT-3D-HDPE-PIPE-") || bUpper.StartsWith("NTT-3D-GI-PIPE-") ||
                    bUpper.StartsWith("NTT-3D-INOX-PIPE-"))
                {
                    return results;
                }

                PlumbingPipeXDataInfo ctnBlkX;
                bool hasCtnBlkX = PlumbingService.TryReadPipeXData(bref, out ctnBlkX);
                bool isSupply = hasCtnBlkX
                    ? PlumbingService.IsPprSystem(ctnBlkX.SystemType)
                    : !string.Equals(ctnLodSpec.SubFolder, "01_uPVC_TienPhong", StringComparison.OrdinalIgnoreCase);

                double ctnEl = isSupply ? settings.DefaultPlumbSupplyElevMm : settings.DefaultPlumbDrainElevMm;
                bool hasCtnEl = false;
                if (ov != null && ov.HasElevation) { ctnEl = ov.ElevationMm; hasCtnEl = true; }
                else if (hasCtnBlkX && ctnBlkX != null) { ctnEl = ctnBlkX.ElStartMm; hasCtnEl = true; }
                else if (Math.Abs(bref.Position.Z) > 50.0) { ctnEl = bref.Position.Z; hasCtnEl = true; }
                else
                {
                    TextHint nearCtnHint = FindNearestTextHint(textHints, bref.Position.X, bref.Position.Y, 1800.0);
                    if (nearCtnHint != null && nearCtnHint.HasElevation)
                    {
                        ctnEl = nearCtnHint.ElevationMm;
                        hasCtnEl = true;
                    }
                }

                seq++;
                Mep3DItem ctnItem = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = isSupply ? Mep3DSystem.PlumbingSupply : Mep3DSystem.PlumbingDrain,
                    Shape = Mep3DShapeType.Lod300Assembly,
                    SubType = ctnLodSpec.Description,
                    LayerName = bref.Layer,
                    BlockName = bName,
                    ColorHex = hasCtnBlkX && ctnBlkX != null
                        ? PlumbingService.GetPipeSystemColorHex(ctnBlkX.SystemType)
                        : (isSupply ? "#2563EB" : "#10B981"),
                    WidthMm = ctnLodSpec.D1,
                    HeightMm = ctnLodSpec.D1,
                    DepthMm = ctnLodSpec.D1,
                    DiameterMm = ctnLodSpec.D1,
                    ElevationMm = ctnEl,
                    ElevationText = FormatElevationText(ctnEl),
                    HasExplicitElevation = hasCtnEl,
                    Center = new Mep3DPoint(bref.Position.X, bref.Position.Y, ctnEl),
                    RotationRad = bref.Rotation,
                    ScaleY = bref.ScaleFactors.Y < 0.0 ? -1.0 : 1.0
                };
                ComputeItemBounds(ctnItem);
                results.Add(ctnItem);
                return results;
            }

            // --- 0B. ỐNG GIÓ, PHỤ KIỆN & THIẾT BỊ HVAC SMACNA (NTT_HVAC_DUCT / NTT-DUCT-* / NTT-3D-*) ---
            DuctMetadata ductMeta = DuctMetadata.ReadFromEntity(bref);
            bool isHvacSmacnaBlock = !bUpper.StartsWith("NTT-3D-SOLAR-") && (ductMeta != null || bUpper.StartsWith("NTT-DUCT-") || bUpper.StartsWith("NTT-3D-"));
            if (isHvacSmacnaBlock)
            {
                if (bUpper.Contains("INSUL-BAND")) return results;
                Mep3DItem hvacItem = BuildHvacSmacnaMep3DItem(bref, bName, ductMeta, settings, ov, ref seq);
                if (hvacItem != null)
                {
                    results.Add(hvacItem);
                    return results;
                }
            }

            // --- 1. THANG MÁNG CÁP (TMC) ---
            // Loại trừ rõ ràng các Block Đèn / Công tắc / Thiết bị chiếu sáng (tránh NTT-CONGTAC-* bị dính bUpper.StartsWith("NTT-CO")!)
            bool isLightOrSwitchBlock = bUpper.Contains("CONGTAC") || bUpper.Contains("SWITCH") ||
                                        bUpper.StartsWith("NTT-DEN") || bUpper.StartsWith("NTT_DEN") ||
                                        bUpper.Contains("OCAM") || bUpper.Contains("SOCKET") ||
                                        layerUpper.StartsWith("NTT_ELEC_LIGHT") || layerUpper.StartsWith("NTT_ELEC_SOCKET");
            CableTrayParams tmcP = null;
            bool hasTmcXData = !isLightOrSwitchBlock && CableTrayService.TryReadTmcXData(bref, out tmcP);
            bool isTmcBlock = !isLightOrSwitchBlock && (hasTmcXData ||
                              bUpper.StartsWith("NTT-THANG") || bUpper.StartsWith("NTT-MANG") || bUpper.StartsWith("NTT-KHAY") ||
                              bUpper.StartsWith("NTT-CO") || bUpper.StartsWith("NTT-TE") || bUpper.StartsWith("NTT-CHUTHAP") ||
                              bUpper.StartsWith("NTT-CONTHU") || bUpper.StartsWith("NTT-GIADO") ||
                              bUpper.StartsWith("NTT_LADDER") || bUpper.StartsWith("NTT_CABLE_TRAY") || bUpper.StartsWith("NTT_TRAY") ||
                              bUpper.StartsWith("NTT_TRUNKING") || bUpper.StartsWith("NTT_ELBOW") || bUpper.StartsWith("NTT_TEE") ||
                              bUpper.StartsWith("NTT_CROSS") || bUpper.StartsWith("NTT_REDUCER") || bUpper.StartsWith("NTT_GIADO") ||
                              bUpper.Contains("CABLE TRAY") || bUpper.Contains("CABLE_TRAY") || bUpper.Contains("LADDER") ||
                              layerUpper.Contains("TMC") || layerUpper.Contains("THANG_MANG") || layerUpper.Contains("CABLE_TRAY"));

            if (isTmcBlock)
            {
                // Đọc thêm Attribute trên Block (WIDTH, HEIGHT, ELEV, TYPE) phòng trường hợp phụ kiện Elbow/Tee/GIADO không có XData
                double attrW, attrH; string attrEl, attrType;
                ReadBlockTmcAttributes(tr, bref, out attrW, out attrH, out attrEl, out attrType);

                double elevMm = settings.DefaultTmcElevMm;
                bool hasEl = false;
                if (ov != null && ov.HasElevation) { elevMm = ov.ElevationMm; hasEl = true; }
                else if (hasTmcXData && tmcP != null && TryParseElevationMm(tmcP.ElevationText, out elevMm)) { hasEl = true; }
                else if (!string.IsNullOrEmpty(attrEl) && TryParseElevationMm(attrEl, out elevMm)) { hasEl = true; }

                bool isLadder = bUpper.Contains("THANG") || bUpper.Contains("LADDER") ||
                                (hasTmcXData && tmcP != null && tmcP.Type == CableTrayType.Ladder) ||
                                (!string.IsNullOrEmpty(attrType) && attrType.ToUpperInvariant().Contains("LADDER"));
                bool isTray = !isLadder && (bUpper.Contains("KHAY") || bUpper.Contains("PERFORATED") ||
                                bUpper.StartsWith("NTT_TRAY_") || bUpper.StartsWith("NTT_TEE_TRAY_") ||
                                (hasTmcXData && tmcP != null && tmcP.Type == CableTrayType.Tray) ||
                                (!string.IsNullOrEmpty(attrType) && attrType.ToUpperInvariant().Contains("TRAY")));

                double widthMm = (hasTmcXData && tmcP != null && tmcP.WidthMm > 10.0) ? tmcP.WidthMm : (attrW > 10.0 ? attrW : 300.0);
                double heightMm = (hasTmcXData && tmcP != null && tmcP.HeightMm > 10.0) ? tmcP.HeightMm : (attrH > 10.0 ? attrH : 100.0);

                // 1A. Giá treo Unistrut (NTT_GIADO / NTT-GIADO) -> LOD350 thanh C Unistrut 41x41 + 2 ty ren M10 + tán lục giác + bát trần
                if (bUpper.Contains("GIADO") || bUpper.Contains("SUPPORT"))
                {
                    double scaleX = Math.Abs(bref.ScaleFactors.X);
                    double parsedSpan = 0.0;
                    System.Text.RegularExpressions.Match supM = System.Text.RegularExpressions.Regex.Match(bUpper, @"GIADO_(\d+)");
                    if (supM.Success)
                    {
                        double.TryParse(supM.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsedSpan);
                    }
                    double span = (parsedSpan >= 200.0)
                        ? (parsedSpan * (scaleX > 0.1 ? scaleX : 1.0))
                        : ((Math.Abs(scaleX - 1.0) > 0.05 && scaleX > 0.1) ? Math.Max(220.0, scaleX * 300.0) : (widthMm + 200.0));
                    double rodTop = Math.Max(elevMm + heightMm + 200.0, settings.CeilingHeightMm);
                    seq++;
                    Mep3DItem sup = new Mep3DItem
                    {
                        Id = "M3D_" + seq,
                        EntityHandle = bref.Handle.ToString(),
                        System = Mep3DSystem.CableTray,
                        Shape = Mep3DShapeType.Lod300Assembly,
                        LodKind = ElectricalLod300Kind.TraySupportUnistrut,
                        SubType = "Giá đỡ Unistrut 41×41 & Ty ren M10",
                        LayerName = bref.Layer,
                        BlockName = bName,
                        ColorHex = "#94A3B8",
                        WidthMm = span,
                        DepthMm = 50.0,
                        HeightMm = rodTop - elevMm,
                        ElevationMm = elevMm,
                        ElevationText = FormatElevationText(elevMm),
                        HasExplicitElevation = hasEl,
                        IsSteel = true,
                        ExcludeFromClash = true,
                        Center = new Mep3DPoint(bref.Position.X, bref.Position.Y, elevMm),
                        RotationRad = bref.Rotation
                    };
                    ComputeItemBounds(sup);
                    results.Add(sup);
                    return results;
                }

                string subType = isLadder ? "Thang cáp (Ladder)" : (isTray ? "Khay cáp (Tray)" : "Máng cáp (Trunking)");
                string colorHex = isLadder ? "#00E5FF" : (isTray ? "#2DD4BF" : "#38BDF8");

                // 1A-0. Tê Mổ Đáy (Vertical Bottom-Drop Tee: NTT_VerticalTee_* / NTT Vertical Tee *)
                bool isVerticalTee = bUpper.Contains("VERTICALTEE") || bUpper.Contains("VERTICAL TEE") ||
                                     bUpper.Contains("VERTICAL_TEE") || bUpper.Contains("TEDAY") || bUpper.Contains("VTEE");
                if (isVerticalTee)
                {
                    double z1Mm = elevMm;
                    double z2Mm = Math.Max(300.0, z1Mm - 2900.0);
                    double xdZ1, xdZ2;
                    if (CableTrayService.TryReadTmcVerticalTeeXData(bref, out xdZ1, out xdZ2))
                    {
                        z1Mm = xdZ1;
                        z2Mm = xdZ2;
                        hasEl = true;
                    }

                    Matrix3d xform = bref.BlockTransform;
                    Vector3d uIn = Vector3d.XAxis.TransformBy(xform);
                    uIn = new Vector3d(uIn.X, uIn.Y, 0.0);
                    if (uIn.Length > 1e-6)
                    {
                        uIn = uIn.GetNormal();
                        Point3d pCur = bref.Position;
                        double halfL = (3.0 * Math.Max(40.0, heightMm) + 100.0) * 0.5;
                        double neckDrop = Math.Max(40.0, heightMm) * 1.5;
                        double zNeck = Math.Max(z2Mm, z1Mm - neckDrop);
                        Point3d pLeft = pCur - uIn * halfL;
                        Point3d pRight = pCur + uIn * halfL;

                        // Đối tượng 1: Phụ kiện Tê mổ đáy riêng (từ Z1 xuống cổ nối zNeck)
                        List<Mep3DPoint> vteePts = new List<Mep3DPoint>();
                        vteePts.Add(new Mep3DPoint(pLeft.X, pLeft.Y, z1Mm));
                        vteePts.Add(new Mep3DPoint(pCur.X, pCur.Y, z1Mm));
                        vteePts.Add(new Mep3DPoint(pRight.X, pRight.Y, z1Mm));
                        vteePts.Add(new Mep3DPoint(pCur.X, pCur.Y, zNeck));

                        string vSubType = isLadder ? "Thang cáp (Ladder)" : (isTray ? "Khay cáp (Tray)" : "Máng cáp (Trunking)");
                        string vColorHex = isLadder ? "#00E5FF" : (isTray ? "#2DD4BF" : "#38BDF8");

                        seq++;
                        Mep3DItem vtee = new Mep3DItem
                        {
                            Id = "M3D_" + seq,
                            EntityHandle = bref.Handle.ToString(),
                            System = Mep3DSystem.CableTray,
                            Shape = Mep3DShapeType.RectChannel,
                            LodKind = ElectricalLod300Kind.TrayVerticalTee,
                            SubType = "Tê mổ đáy " + vSubType,
                            LayerName = bref.Layer,
                            BlockName = bName,
                            ColorHex = vColorHex,
                            WidthMm = widthMm,
                            HeightMm = heightMm,
                            ElevationMm = z1Mm,
                            TargetElevationMm = zNeck,
                            ElevationText = FormatElevationText(z1Mm),
                            HasExplicitElevation = hasEl,
                            IsLadder = isLadder,
                            IsTrayPerforated = isTray,
                            IsSteel = true,
                            Center = new Mep3DPoint(pCur.X, pCur.Y, z1Mm),
                            RotationRad = bref.Rotation,
                            PathPoints = vteePts,
                            LengthMm = halfL * 2.0 + Math.Abs(z1Mm - zNeck)
                        };
                        ComputeItemBounds(vtee);
                        results.Add(vtee);

                        // Đối tượng 2: Đoạn TMC trục đứng riêng nối tiếp từ cổ Tê (zNeck) xuống cao độ đích Z2
                        if (zNeck - z2Mm > 20.0)
                        {
                            double shaftRotRad = ReadShaftRotationDeg(bref) * Math.PI / 180.0;
                            Vector3d shaftRefDir = uIn.RotateBy(shaftRotRad, Vector3d.ZAxis);
                            Point3d pShaftRef = pCur + shaftRefDir * halfL;
                            List<Mep3DPoint> shaftPts = new List<Mep3DPoint>();
                            shaftPts.Add(new Mep3DPoint(pCur.X, pCur.Y, zNeck));
                            shaftPts.Add(new Mep3DPoint(pCur.X, pCur.Y, z2Mm));
                            shaftPts.Add(new Mep3DPoint(pShaftRef.X, pShaftRef.Y, zNeck)); // vector hướng fwd của trục đứng (xoay độc lập)

                            seq++;
                            Mep3DItem shaft = new Mep3DItem
                            {
                                Id = "M3D_" + seq,
                                EntityHandle = bref.Handle.ToString(),
                                System = Mep3DSystem.CableTray,
                                Shape = Mep3DShapeType.RectChannel,
                                LodKind = ElectricalLod300Kind.TrayVerticalShaft,
                                SubType = "Trục đứng " + vSubType,
                                LayerName = bref.Layer,
                                BlockName = bName + "_SHAFT",
                                ColorHex = vColorHex,
                                WidthMm = widthMm,
                                HeightMm = heightMm,
                                ElevationMm = z2Mm,
                                TargetElevationMm = zNeck,
                                ElevationText = FormatElevationText(zNeck) + " -> " + FormatElevationText(z2Mm),
                                HasExplicitElevation = hasEl,
                                IsLadder = isLadder,
                                IsTrayPerforated = isTray,
                                IsSteel = true,
                                Center = new Mep3DPoint(pCur.X, pCur.Y, (zNeck + z2Mm) * 0.5),
                                RotationRad = bref.Rotation,
                                PathPoints = shaftPts,
                                LengthMm = zNeck - z2Mm
                            };
                            ComputeItemBounds(shaft);
                            results.Add(shaft);
                        }
                        return results;
                    }
                }

                // 1A-1. Phụ kiện Chuyển Cao Độ Chữ Z (NTT_Elbow_Down/Up cặp Z45° / Z90° mang XDATA ZOFFSET)
                if (CableTrayService.IsTmcZOffsetPartnerXData(bref))
                {
                    // Co đầu ra / đoạn nối 2D của cặp Z-Offset: bỏ qua khi dựng 3D vì brIn đã dựng nguyên cụm Z45°/Z90° liền khối
                    return results;
                }
                CableTrayZOffsetKind zKindXd;
                double z1Xd, z2Xd, zLenXd, zPortOffsetXd;
                bool hasZOffsetXd = CableTrayService.TryReadTmcZOffsetXData(bref, out zKindXd, out z1Xd, out z2Xd, out zLenXd, out zPortOffsetXd);
                if (hasZOffsetXd)
                {
                    double z1Mm = z1Xd;
                    double z2Mm = z2Xd;
                    CableTrayZOffsetKind zKind = zKindXd;
                    double horizLen = zLenXd > 50.0
                        ? zLenXd
                        : (zKind == CableTrayZOffsetKind.Z45 ? Math.Abs(z2Mm - z1Mm) + 200.0 : 500.0);

                    Matrix3d xform = bref.BlockTransform;
                    Vector3d uBlk = Vector3d.XAxis.TransformBy(xform);
                    uBlk = new Vector3d(uBlk.X, uBlk.Y, 0.0);
                    if (uBlk.Length > 1e-6)
                    {
                        // brIn (NTT_Elbow_Down/Up) có Rotation = atan2(-dir.Y, -dir.X) và Position = startPt + dir * portInX
                        Vector3d uFwd = -uBlk.GetNormal();
                        double portOffset = zPortOffsetXd > 10.0 ? zPortOffsetXd : (100.0 + Math.Max(40.0, heightMm) * 0.5);
                        Point3d pStart = bref.Position - uFwd * portOffset;
                        Point3d pEnd = pStart + uFwd * horizLen;
                        List<Mep3DPoint> zPts = new List<Mep3DPoint>();

                        string zColorHex = (hasTmcXData && tmcP != null && !string.IsNullOrEmpty(tmcP.StdColorHex))
                            ? tmcP.StdColorHex
                            : colorHex;
                        string zMatTag = (hasTmcXData && tmcP != null && !string.IsNullOrEmpty(tmcP.MaterialCode))
                            ? tmcP.MaterialCode
                            : "STD";

                        // Helper tạo từng cấu kiện độc lập (1: Co đầu vào, 2: Co đầu ra, 3: Đoạn thang/máng cáp nối giữa)
                        int localSeq = seq;
                        Action<List<Mep3DPoint>, string, double, double, double> addPart = (partPts, partSubType, partZ1, partZ2, partLen) =>
                        {
                            if (partPts == null || partPts.Count < 2) return;
                            localSeq++;
                            Mep3DPoint firstP = partPts[0];
                            Mep3DPoint lastP = partPts[partPts.Count - 1];
                            Mep3DItem partItem = new Mep3DItem
                            {
                                Id = "M3D_" + localSeq,
                                EntityHandle = bref.Handle.ToString(),
                                System = Mep3DSystem.CableTray,
                                Shape = Mep3DShapeType.RectChannel,
                                SubType = partSubType,
                                LayerName = bref.Layer,
                                BlockName = bName,
                                ColorHex = zColorHex,
                                WidthMm = widthMm,
                                HeightMm = heightMm,
                                ElevationMm = partZ1,
                                TargetElevationMm = partZ2,
                                ElevationText = FormatElevationText(partZ1) + " -> " + FormatElevationText(partZ2),
                                HasExplicitElevation = true,
                                IsLadder = isLadder,
                                IsTrayPerforated = isTray,
                                IsSteel = true,
                                Center = new Mep3DPoint((firstP.X + lastP.X) * 0.5, (firstP.Y + lastP.Y) * 0.5, (firstP.Z + lastP.Z) * 0.5),
                                RotationRad = bref.Rotation,
                                PathPoints = partPts,
                                LengthMm = partLen
                            };
                            ComputeItemBounds(partItem);
                            results.Add(partItem);
                        };

                        if (zKind == CableTrayZOffsetKind.Z45)
                        {
                            double collar = Math.Min(100.0, horizLen * 0.25);
                            Point3d pC1 = pStart + uFwd * collar;
                            Point3d pC2 = pEnd - uFwd * collar;
                            bool isZ45Curved = bUpper.Contains("_R150") || bUpper.Contains("_CURVED");
                            if (isZ45Curved)
                            {
                                List<Mep3DPoint> rawZ45 = new List<Mep3DPoint>
                                {
                                    new Mep3DPoint(pStart.X, pStart.Y, z1Mm),
                                    new Mep3DPoint(pC1.X, pC1.Y, z1Mm),
                                    new Mep3DPoint(pC2.X, pC2.Y, z2Mm),
                                    new Mep3DPoint(pEnd.X, pEnd.Y, z2Mm)
                                };
                                List<Mep3DPoint> smoothZ45 = Fillet3DPolyline(rawZ45, Math.Min(150.0, Math.Max(40.0, collar * 0.85)), 8);
                                addPart(smoothZ45, "Phụ kiện Z 45° (Bo tròn) " + subType, z1Mm, z2Mm, horizLen + Math.Abs(z2Mm - z1Mm));
                            }
                            else
                            {
                                Vector3d slopeVec = new Vector3d(pC2.X - pC1.X, pC2.Y - pC1.Y, z2Mm - z1Mm);
                                double slopeLen = slopeVec.Length;
                                double slopeCollar = Math.Min(100.0, slopeLen * 0.30);

                                if (slopeLen > slopeCollar * 2.0 + 25.0)
                                {
                                    Vector3d sDir = slopeVec.GetNormal();
                                    Point3d pS1 = new Point3d(pC1.X + sDir.X * slopeCollar, pC1.Y + sDir.Y * slopeCollar, z1Mm + sDir.Z * slopeCollar);
                                    Point3d pS2 = new Point3d(pC2.X - sDir.X * slopeCollar, pC2.Y - sDir.Y * slopeCollar, z2Mm - sDir.Z * slopeCollar);

                                    // 1. Phụ kiện Co 45° đầu vào
                                    addPart(new List<Mep3DPoint> {
                                        new Mep3DPoint(pStart.X, pStart.Y, z1Mm),
                                        new Mep3DPoint(pC1.X, pC1.Y, z1Mm),
                                        new Mep3DPoint(pS1.X, pS1.Y, pS1.Z)
                                    }, "Co nghiêng 45° (1) " + subType, z1Mm, pS1.Z, collar + slopeCollar);

                                    // 3. Đoạn thang/máng cáp nghiêng ở giữa
                                    double midSlopeLen = slopeLen - 2.0 * slopeCollar;
                                    addPart(new List<Mep3DPoint> {
                                        new Mep3DPoint(pS1.X, pS1.Y, pS1.Z),
                                        new Mep3DPoint(pS2.X, pS2.Y, pS2.Z)
                                    }, "Đoạn nghiêng 45° " + subType, pS1.Z, pS2.Z, midSlopeLen);

                                    // 2. Phụ kiện Co 45° đầu ra
                                    addPart(new List<Mep3DPoint> {
                                        new Mep3DPoint(pS2.X, pS2.Y, pS2.Z),
                                        new Mep3DPoint(pC2.X, pC2.Y, z2Mm),
                                        new Mep3DPoint(pEnd.X, pEnd.Y, z2Mm)
                                    }, "Co nghiêng 45° (2) " + subType, pS2.Z, z2Mm, collar + slopeCollar);
                                }
                                else
                                {
                                    addPart(new List<Mep3DPoint> {
                                        new Mep3DPoint(pStart.X, pStart.Y, z1Mm),
                                        new Mep3DPoint(pC1.X, pC1.Y, z1Mm),
                                        new Mep3DPoint(pC2.X, pC2.Y, z2Mm),
                                        new Mep3DPoint(pEnd.X, pEnd.Y, z2Mm)
                                    }, "Phụ kiện Z 45° " + subType, z1Mm, z2Mm, horizLen + Math.Abs(z2Mm - z1Mm));
                                }
                            }
                        }
                        else
                        {
                            // Z 90°: Cổ bắt ốc vít chuẩn nhà sản xuất tối thiểu 100mm ở CẢ 2 ĐẦU (ngang & đứng):
                            // - Co Lên 90°: cổ đứng = max(H + 100, 2*H), cổ ngang = max(H + 100, 2*H) (đảm bảo 100mm phẳng bắt vít)
                            // - Co Xuống 90°: cổ đứng = max(100, H), cổ ngang = max(0.5*H + 100, 1.5*H) (đảm bảo 100mm phẳng bắt vít)
                            Point3d pMid = pStart + uFwd * (horizLen * 0.5);
                            double dz = z2Mm - z1Mm;
                            double absDz = Math.Abs(dz);
                            double sgn = dz >= 0.0 ? 1.0 : -1.0;
                            // Đầu nối máng của Co đứng tối đa 100mm ở cả 2 đầu ngang & đứng!
                            double neck1 = (sgn > 0) ? (heightMm + 100.0) : 100.0;
                            double neck2 = (sgn > 0) ? 100.0 : (heightMm + 100.0);

                            if (absDz > neck1 + neck2 + 25.0)
                            {
                                double zJoin1 = z1Mm + sgn * neck1;
                                double zJoin2 = z2Mm - sgn * neck2;
                                double halfH = horizLen * 0.5;
                                double co1Horiz = Math.Min(halfH, (sgn > 0) ? (heightMm + 100.0) : (0.5 * heightMm + 100.0));
                                double co2Horiz = Math.Min(halfH, (sgn > 0) ? (0.5 * heightMm + 100.0) : (heightMm + 100.0));
                                Point3d pCo1Start = pMid - uFwd * co1Horiz;
                                Point3d pCo2End = pMid + uFwd * co2Horiz;

                                // Khúc máng thẳng đầu vào (nếu khoảng ngang dài hơn cổ Co chuẩn)
                                if (halfH - co1Horiz >= 15.0)
                                {
                                    addPart(new List<Mep3DPoint> {
                                        new Mep3DPoint(pStart.X, pStart.Y, z1Mm),
                                        new Mep3DPoint(pCo1Start.X, pCo1Start.Y, z1Mm)
                                    }, "Đoạn nối " + subType, z1Mm, z1Mm, halfH - co1Horiz);
                                }

                                // 1. Phụ kiện Co đứng 90° đầu vào (dùng buildTrayRiser chuẩn, cổ gọn đúng Block!)
                                localSeq++;
                                Mep3DItem co1 = new Mep3DItem
                                {
                                    Id = "M3D_" + localSeq,
                                    EntityHandle = bref.Handle.ToString(),
                                    System = Mep3DSystem.CableTray,
                                    Shape = Mep3DShapeType.RectChannel,
                                    LodKind = sgn > 0 ? ElectricalLod300Kind.TrayRiserUp : ElectricalLod300Kind.TrayRiserDown,
                                    SubType = (sgn > 0 ? "Co lên 90° " : "Co xuống 90° ") + subType,
                                    LayerName = bref.Layer,
                                    BlockName = bName,
                                    ColorHex = zColorHex,
                                    MaterialTag = zMatTag,
                                    MaterialColorHex = zColorHex,
                                    WidthMm = widthMm,
                                    HeightMm = heightMm,
                                    ElevationMm = z1Mm,
                                    TargetElevationMm = zJoin1,
                                    ElevationText = FormatElevationText(z1Mm) + " -> " + FormatElevationText(zJoin1),
                                    HasExplicitElevation = true,
                                    IsLadder = isLadder,
                                    IsTrayPerforated = isTray,
                                    IsSteel = true,
                                    Center = new Mep3DPoint(pMid.X, pMid.Y, (z1Mm + zJoin1) * 0.5),
                                    RotationRad = bref.Rotation,
                                    PathPoints = new List<Mep3DPoint>
                                    {
                                        new Mep3DPoint(pCo1Start.X, pCo1Start.Y, z1Mm),
                                        new Mep3DPoint(pMid.X, pMid.Y, z1Mm),
                                        new Mep3DPoint(pMid.X, pMid.Y, zJoin1)
                                    },
                                    LengthMm = co1Horiz + neck1
                                };
                                ComputeItemBounds(co1);
                                results.Add(co1);

                                // 3. Đoạn thang/máng cáp đứng ở giữa (dùng buildTrayVerticalShaft chuẩn với pRefFwd!)
                                Vector3d shaftRefDir = (sgn > 0) ? -uFwd : uFwd;
                                Point3d pRef = pMid + shaftRefDir * 200.0;
                                localSeq++;
                                Mep3DItem shaftMid = new Mep3DItem
                                {
                                    Id = "M3D_" + localSeq,
                                    EntityHandle = bref.Handle.ToString(),
                                    System = Mep3DSystem.CableTray,
                                    Shape = Mep3DShapeType.RectChannel,
                                    LodKind = ElectricalLod300Kind.TrayVerticalShaft,
                                    SubType = "Đoạn đứng " + subType,
                                    LayerName = bref.Layer,
                                    BlockName = bName,
                                    ColorHex = zColorHex,
                                    MaterialTag = zMatTag,
                                    MaterialColorHex = zColorHex,
                                    WidthMm = widthMm,
                                    HeightMm = heightMm,
                                    ElevationMm = Math.Min(zJoin1, zJoin2),
                                    TargetElevationMm = Math.Max(zJoin1, zJoin2),
                                    ElevationText = FormatElevationText(zJoin1) + " -> " + FormatElevationText(zJoin2),
                                    HasExplicitElevation = true,
                                    IsLadder = isLadder,
                                    IsTrayPerforated = isTray,
                                    IsSteel = true,
                                    Center = new Mep3DPoint(pMid.X, pMid.Y, (zJoin1 + zJoin2) * 0.5),
                                    RotationRad = bref.Rotation,
                                    PathPoints = new List<Mep3DPoint>
                                    {
                                        new Mep3DPoint(pMid.X, pMid.Y, Math.Max(zJoin1, zJoin2)),
                                        new Mep3DPoint(pMid.X, pMid.Y, Math.Min(zJoin1, zJoin2)),
                                        new Mep3DPoint(pRef.X, pRef.Y, Math.Max(zJoin1, zJoin2))
                                    },
                                    LengthMm = Math.Abs(zJoin2 - zJoin1)
                                };
                                ComputeItemBounds(shaftMid);
                                results.Add(shaftMid);

                                // 2. Phụ kiện Co đứng 90° đầu ra (dùng buildTrayRiser chuẩn quay ngược 180° từ pEnd -> pMid!)
                                localSeq++;
                                Mep3DItem co2 = new Mep3DItem
                                {
                                    Id = "M3D_" + localSeq,
                                    EntityHandle = bref.Handle.ToString(),
                                    System = Mep3DSystem.CableTray,
                                    Shape = Mep3DShapeType.RectChannel,
                                    LodKind = sgn > 0 ? ElectricalLod300Kind.TrayRiserDown : ElectricalLod300Kind.TrayRiserUp,
                                    SubType = (sgn > 0 ? "Co xuống 90° " : "Co lên 90° ") + subType,
                                    LayerName = bref.Layer,
                                    BlockName = bName,
                                    ColorHex = zColorHex,
                                    MaterialTag = zMatTag,
                                    MaterialColorHex = zColorHex,
                                    WidthMm = widthMm,
                                    HeightMm = heightMm,
                                    ElevationMm = z2Mm,
                                    TargetElevationMm = zJoin2,
                                    ElevationText = FormatElevationText(zJoin2) + " -> " + FormatElevationText(z2Mm),
                                    HasExplicitElevation = true,
                                    IsLadder = isLadder,
                                    IsTrayPerforated = isTray,
                                    IsSteel = true,
                                    Center = new Mep3DPoint(pMid.X, pMid.Y, (z2Mm + zJoin2) * 0.5),
                                    RotationRad = bref.Rotation + Math.PI,
                                    PathPoints = new List<Mep3DPoint>
                                    {
                                        new Mep3DPoint(pCo2End.X, pCo2End.Y, z2Mm),
                                        new Mep3DPoint(pMid.X, pMid.Y, z2Mm),
                                        new Mep3DPoint(pMid.X, pMid.Y, zJoin2)
                                    },
                                    LengthMm = co2Horiz + neck2
                                };
                                ComputeItemBounds(co2);
                                results.Add(co2);

                                // Khúc máng thẳng đầu ra (nếu khoảng ngang dài hơn cổ Co chuẩn)
                                if (halfH - co2Horiz >= 15.0)
                                {
                                    addPart(new List<Mep3DPoint> {
                                        new Mep3DPoint(pCo2End.X, pCo2End.Y, z2Mm),
                                        new Mep3DPoint(pEnd.X, pEnd.Y, z2Mm)
                                    }, "Đoạn nối " + subType, z2Mm, z2Mm, halfH - co2Horiz);
                                }
                            }
                            else
                            {
                                // Chênh cao nhỏ: dùng buildTrayRiser 4 điểm liền cụm (có Co ra ngang tự động)
                                localSeq++;
                                Mep3DItem coSingle = new Mep3DItem
                                {
                                    Id = "M3D_" + localSeq,
                                    EntityHandle = bref.Handle.ToString(),
                                    System = Mep3DSystem.CableTray,
                                    Shape = Mep3DShapeType.RectChannel,
                                    LodKind = sgn > 0 ? ElectricalLod300Kind.TrayRiserUp : ElectricalLod300Kind.TrayRiserDown,
                                    SubType = "Phụ kiện Z 90° " + subType,
                                    LayerName = bref.Layer,
                                    BlockName = bName,
                                    ColorHex = zColorHex,
                                    WidthMm = widthMm,
                                    HeightMm = heightMm,
                                    ElevationMm = z1Mm,
                                    TargetElevationMm = z2Mm,
                                    ElevationText = FormatElevationText(z1Mm) + " -> " + FormatElevationText(z2Mm),
                                    HasExplicitElevation = true,
                                    IsLadder = isLadder,
                                    IsTrayPerforated = isTray,
                                    IsSteel = true,
                                    Center = new Mep3DPoint(pMid.X, pMid.Y, (z1Mm + z2Mm) * 0.5),
                                    RotationRad = bref.Rotation,
                                    PathPoints = new List<Mep3DPoint>
                                    {
                                        new Mep3DPoint(pStart.X, pStart.Y, z1Mm),
                                        new Mep3DPoint(pMid.X, pMid.Y, z1Mm),
                                        new Mep3DPoint(pMid.X, pMid.Y, z2Mm),
                                        new Mep3DPoint(pEnd.X, pEnd.Y, z2Mm)
                                    },
                                    LengthMm = horizLen + absDz
                                };
                                ComputeItemBounds(coSingle);
                                results.Add(coSingle);
                            }
                        }

                        seq = localSeq;
                        return results;
                    }
                }

                // 1B. Co lượn 90° & Co 45° (NTT_Elbow90_*/NTT_Elbow45_* cong mượt HOẶC NTT_Elbow_* mẫu cũ): Dựng KHÍT 0.00mm!
                bool isElbow45 = bUpper.Contains("ELBOW45") || bUpper.Contains("ELBOW_45") || bUpper.Contains("ELBOW 45") || bUpper.Contains("CO45");
                bool isElbow90 = !isElbow45 && !bUpper.Contains("UP") && !bUpper.Contains("DOWN") && !bUpper.Contains("COLEN") && !bUpper.Contains("COXUONG") && !bUpper.Contains("ELBOW Z") &&
                                 (bUpper.Contains("ELBOW") || bUpper.StartsWith("NTT-CO90") || bUpper.StartsWith("NTT_CO"));

                if (isElbow90 || isElbow45)
                {
                    System.Text.RegularExpressions.Match styleMatch = System.Text.RegularExpressions.Regex.Match(
                        bUpper, @"^NTT_ELBOW(90|45)_(TRAY|TRUNKING|LADDER)_(\d+)_(MITER|INNER|SQUARE)$");
                    System.Text.RegularExpressions.Match curvedMatch = System.Text.RegularExpressions.Regex.Match(
                        bUpper, @"^NTT_ELBOW(90|45)_(TRAY|TRUNKING|LADDER)_(\d+)_R(\d+)$");

                    double sx = Math.Abs(bref.ScaleFactors.X);
                    if (styleMatch.Success)
                    {
                        double parsedW;
                        if (double.TryParse(styleMatch.Groups[3].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsedW) && parsedW >= 50.0)
                        {
                            widthMm = parsedW * (sx > 0.05 ? sx : 1.0);
                        }
                    }
                    else if (curvedMatch.Success)
                    {
                        double parsedW;
                        if (double.TryParse(curvedMatch.Groups[3].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsedW) && parsedW >= 50.0)
                        {
                            widthMm = parsedW * (sx > 0.05 ? sx : 1.0);
                        }
                    }
                    else if (attrW <= 10.0 && (!hasTmcXData || tmcP == null || tmcP.WidthMm <= 10.0) && sx > 0.05)
                    {
                        if (isElbow45) widthMm = sx * (isLadder ? 100.0 : 300.0);
                        else widthMm = sx * (isLadder ? 300.0 : 200.0);
                        if (widthMm < 50.0 || widthMm > 1500.0) widthMm = 300.0;
                    }

                    Matrix3d xform = bref.BlockTransform;
                    Vector3d uIn = Vector3d.XAxis.TransformBy(xform);
                    Vector3d uOut = Vector3d.YAxis.TransformBy(xform);
                    uIn = new Vector3d(uIn.X, uIn.Y, 0.0);
                    uOut = new Vector3d(uOut.X, uOut.Y, 0.0);
                    if (uIn.Length > 1e-6 && uOut.Length > 1e-6)
                    {
                        uIn = uIn.GetNormal();
                        uOut = uOut.GetNormal();
                        Point3d pCur = bref.Position;
                        List<Mep3DPoint> arcPts = new List<Mep3DPoint>();

                        List<Mep3DPoint> elbowPoly = new List<Mep3DPoint>();
                        List<int> elbowOpenPorts = new List<int>();

                        if (styleMatch.Success)
                        {
                            string st = styleMatch.Groups[4].Value;
                            double hw = widthMm * 0.5;
                            const double collar = 100.0;
                            double chamferIn = (st == "SQUARE") ? 0.0 : (isElbow45 ? 40.0 : 50.0);
                            double tLen = isElbow45 ? (hw * Math.Tan(Math.PI / 8.0) + chamferIn) : (hw + chamferIn);
                            double fitDist = tLen + collar;
                            double u2x = isElbow45 ? -Math.Sqrt(0.5) : 0.0;
                            double u2y = isElbow45 ? Math.Sqrt(0.5) : 1.0;
                            double n2x = -u2y;
                            double n2y = u2x;

                            Point3d pStart = pCur + uIn * fitDist;
                            Point3d pEnd = pCur + uIn * (u2x * fitDist) + uOut * (u2y * fitDist);
                            arcPts.Add(new Mep3DPoint(pStart.X, pStart.Y, elevMm));
                            arcPts.Add(new Mep3DPoint(pCur.X, pCur.Y, elevMm));
                            arcPts.Add(new Mep3DPoint(pEnd.X, pEnd.Y, elevMm));

                            double[][] localV;
                            int port2EdgeIdx;
                            if (!isElbow45)
                            {
                                if (st == "SQUARE")
                                {
                                    localV = new double[][]
                                    {
                                        new double[] { fitDist, -hw },
                                        new double[] { fitDist,  hw },
                                        new double[] { hw, hw },
                                        new double[] { hw, fitDist },
                                        new double[] { -hw, fitDist },
                                        new double[] { -hw, -hw }
                                    };
                                    port2EdgeIdx = 3;
                                }
                                else if (st == "INNER")
                                {
                                    localV = new double[][]
                                    {
                                        new double[] { fitDist, -hw },
                                        new double[] { fitDist,  hw },
                                        new double[] { hw + chamferIn, hw },
                                        new double[] { hw, hw + chamferIn },
                                        new double[] { hw, fitDist },
                                        new double[] { -hw, fitDist },
                                        new double[] { -hw, -hw }
                                    };
                                    port2EdgeIdx = 4;
                                }
                                else
                                {
                                    localV = new double[][]
                                    {
                                        new double[] { fitDist, -hw },
                                        new double[] { fitDist,  hw },
                                        new double[] { hw + chamferIn, hw },
                                        new double[] { hw, hw + chamferIn },
                                        new double[] { hw, fitDist },
                                        new double[] { -hw, fitDist },
                                        new double[] { -hw, 0.0 },
                                        new double[] { 0.0, -hw }
                                    };
                                    port2EdgeIdx = 4;
                                }
                            }
                            else
                            {
                                double outerCornerX = -hw * Math.Tan(Math.PI / 8.0);
                                if (st == "SQUARE")
                                {
                                    localV = new double[][]
                                    {
                                        new double[] { fitDist, -hw },
                                        new double[] { fitDist,  hw },
                                        new double[] { tLen, hw },
                                        new double[] { u2x * fitDist - n2x * hw, u2y * fitDist - n2y * hw },
                                        new double[] { u2x * fitDist + n2x * hw, u2y * fitDist + n2y * hw },
                                        new double[] { outerCornerX, -hw }
                                    };
                                    port2EdgeIdx = 3;
                                }
                                else if (st == "INNER")
                                {
                                    localV = new double[][]
                                    {
                                        new double[] { fitDist, -hw },
                                        new double[] { fitDist,  hw },
                                        new double[] { tLen, hw },
                                        new double[] { u2x * tLen - n2x * hw, u2y * tLen - n2y * hw },
                                        new double[] { u2x * fitDist - n2x * hw, u2y * fitDist - n2y * hw },
                                        new double[] { u2x * fitDist + n2x * hw, u2y * fitDist + n2y * hw },
                                        new double[] { outerCornerX, -hw }
                                    };
                                    port2EdgeIdx = 4;
                                }
                                else
                                {
                                    localV = new double[][]
                                    {
                                        new double[] { fitDist, -hw },
                                        new double[] { fitDist,  hw },
                                        new double[] { tLen, hw },
                                        new double[] { u2x * tLen - n2x * hw, u2y * tLen - n2y * hw },
                                        new double[] { u2x * fitDist - n2x * hw, u2y * fitDist - n2y * hw },
                                        new double[] { u2x * fitDist + n2x * hw, u2y * fitDist + n2y * hw },
                                        new double[] { n2x * hw, n2y * hw },
                                        new double[] { 0.0, -hw }
                                    };
                                    port2EdgeIdx = 4;
                                }
                            }

                            for (int vi = 0; vi < localV.Length; vi++)
                            {
                                Point3d vp = pCur + uIn * localV[vi][0] + uOut * localV[vi][1];
                                elbowPoly.Add(new Mep3DPoint(vp.X, vp.Y, elevMm));
                            }
                            elbowOpenPorts.Add(0);
                            elbowOpenPorts.Add(port2EdgeIdx);
                        }
                        else if (curvedMatch.Success)
                        {
                            double rIn = 150.0;
                            double parsedR;
                            if (double.TryParse(curvedMatch.Groups[4].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsedR) && parsedR >= 50.0)
                            {
                                rIn = parsedR;
                            }
                            double hw = widthMm * 0.5;
                            double rMid = rIn + hw;
                            double rOut = rIn + widthMm;
                            const double collar = 100.0;
                            double tLen = isElbow45 ? (rMid * Math.Tan(Math.PI / 8.0)) : rMid;
                            double fitDist = tLen + collar;
                            double cx = tLen;
                            double cy = rMid;
                            double aStart = isElbow45 ? (1.25 * Math.PI) : Math.PI;
                            double aEnd = 1.5 * Math.PI;
                            double u2x = isElbow45 ? -Math.Sqrt(0.5) : 0.0;
                            double u2y = isElbow45 ? Math.Sqrt(0.5) : 1.0;
                            double n2x = -u2y;
                            double n2y = u2x;

                            // PathPoints cong mượt cho rải nan thang quạt & lỗ đột 3D
                            arcPts.Add(new Mep3DPoint(pCur.X + uIn.X * fitDist, pCur.Y + uIn.Y * fitDist, elevMm));
                            const int arcSegs = 16;
                            for (int ai = 0; ai <= arcSegs; ai++)
                            {
                                double ang = aEnd - (aEnd - aStart) * ((double)ai / arcSegs);
                                double lx = cx + rMid * Math.Cos(ang);
                                double ly = cy + rMid * Math.Sin(ang);
                                Point3d wp = pCur + uIn * lx + uOut * ly;
                                arcPts.Add(new Mep3DPoint(wp.X, wp.Y, elevMm));
                            }
                            arcPts.Add(new Mep3DPoint(
                                pCur.X + uIn.X * (u2x * fitDist) + uOut.X * (u2y * fitDist),
                                pCur.Y + uIn.Y * (u2x * fitDist) + uOut.Y * (u2y * fitDist),
                                elevMm));

                            // FootprintPoly cong 16 phân đoạn khép kín 2 miệng mở
                            Point3d p0 = pCur + uIn * fitDist + uOut * (-hw);
                            Point3d p1 = pCur + uIn * fitDist + uOut * hw;
                            elbowPoly.Add(new Mep3DPoint(p0.X, p0.Y, elevMm));
                            elbowPoly.Add(new Mep3DPoint(p1.X, p1.Y, elevMm));
                            elbowOpenPorts.Add(0); // Cạnh 0->1: miệng Port 1 (+X)

                            for (int ai = 1; ai <= arcSegs; ai++)
                            {
                                double ang = aEnd - (aEnd - aStart) * ((double)ai / arcSegs);
                                double lx = cx + rIn * Math.Cos(ang);
                                double ly = cy + rIn * Math.Sin(ang);
                                Point3d wp = pCur + uIn * lx + uOut * ly;
                                elbowPoly.Add(new Mep3DPoint(wp.X, wp.Y, elevMm));
                            }

                            int port2StartIdx = elbowPoly.Count;
                            Point3d p2In = pCur + uIn * (u2x * fitDist - n2x * hw) + uOut * (u2y * fitDist - n2y * hw);
                            Point3d p2Out = pCur + uIn * (u2x * fitDist + n2x * hw) + uOut * (u2y * fitDist + n2y * hw);
                            elbowPoly.Add(new Mep3DPoint(p2In.X, p2In.Y, elevMm));
                            elbowPoly.Add(new Mep3DPoint(p2Out.X, p2Out.Y, elevMm));
                            elbowOpenPorts.Add(port2StartIdx); // Miệng Port 2

                            for (int ai = 0; ai <= arcSegs; ai++)
                            {
                                double ang = aStart + (aEnd - aStart) * ((double)ai / arcSegs);
                                double lx = cx + rOut * Math.Cos(ang);
                                double ly = cy + rOut * Math.Sin(ang);
                                Point3d wp = pCur + uIn * lx + uOut * ly;
                                elbowPoly.Add(new Mep3DPoint(wp.X, wp.Y, elevMm));
                            }
                        }
                        else if (isElbow90)
                        {
                            double fitDist = isLadder ? (1.0 * widthMm) : (1.25 * widthMm);
                            double hw = widthMm * 0.5;
                            double chamferKnee = isLadder ? (200.0 * (widthMm / 300.0)) : (150.0 * (widthMm / 200.0));
                            Point3d pStart = pCur + uIn * fitDist;
                            Point3d pEnd = pCur + uOut * fitDist;
                            arcPts.Add(new Mep3DPoint(pStart.X, pStart.Y, elevMm));
                            arcPts.Add(new Mep3DPoint(pCur.X, pCur.Y, elevMm));
                            arcPts.Add(new Mep3DPoint(pEnd.X, pEnd.Y, elevMm));

                            // Đa giác 7 đỉnh khớp 1:1 với NTT Elbow cable tray.dwg / NTT Elbow ladder.dwg (vát 45° cổ trong)
                            double[][] localV = new double[][]
                            {
                                new double[] { -hw, -hw },
                                new double[] { fitDist, -hw },
                                new double[] { fitDist, hw },
                                new double[] { chamferKnee, hw },
                                new double[] { hw, chamferKnee },
                                new double[] { hw, fitDist },
                                new double[] { -hw, fitDist }
                            };
                            for (int vi = 0; vi < localV.Length; vi++)
                            {
                                Point3d vp = pCur + uIn * localV[vi][0] + uOut * localV[vi][1];
                                elbowPoly.Add(new Mep3DPoint(vp.X, vp.Y, elevMm));
                            }
                            elbowOpenPorts.Add(1); // Cạnh 1->2: miệng nối uIn
                            elbowOpenPorts.Add(5); // Cạnh 5->6: miệng nối uOut
                        }
                        else
                        {
                            double fitDist = isLadder ? (0.40710678 * widthMm) : (0.70710678 * widthMm);
                            Point3d pStart = pCur + uIn * fitDist;
                            Point3d pEnd = pCur + (-uIn + uOut) * (fitDist * 0.70710678);
                            arcPts.Add(new Mep3DPoint(pStart.X, pStart.Y, elevMm));
                            arcPts.Add(new Mep3DPoint(pCur.X, pCur.Y, elevMm));
                            arcPts.Add(new Mep3DPoint(pEnd.X, pEnd.Y, elevMm));

                            // Đa giác 6 đỉnh khớp 1:1 với NTT Elbow 45 cable tray.dwg (W=300) / NTT Elbow 45 ladder.dwg (W=100)
                            double sc = isLadder ? (widthMm / 100.0) : (widthMm / 300.0);
                            double[][] localV = isLadder
                                ? new double[][]
                                {
                                    new double[] { 40.710678 * sc, 50.0 * sc },
                                    new double[] { 40.710678 * sc, -50.0 * sc },
                                    new double[] { -20.710678 * sc, -50.0 * sc },
                                    new double[] { -64.142136 * sc, -6.568542 * sc },
                                    new double[] { 6.568542 * sc, 64.142136 * sc },
                                    new double[] { 20.710678 * sc, 50.0 * sc }
                                }
                                : new double[][]
                                {
                                    new double[] { 212.132034 * sc, 150.0 * sc },
                                    new double[] { 212.132034 * sc, -150.0 * sc },
                                    new double[] { -62.132034 * sc, -150.0 * sc },
                                    new double[] { -256.066017 * sc, 43.933983 * sc },
                                    new double[] { -43.933983 * sc, 256.066017 * sc },
                                    new double[] { 62.132034 * sc, 150.0 * sc }
                                };
                            for (int vi = 0; vi < localV.Length; vi++)
                            {
                                Point3d vp = pCur + uIn * localV[vi][0] + uOut * localV[vi][1];
                                elbowPoly.Add(new Mep3DPoint(vp.X, vp.Y, elevMm));
                            }
                            elbowOpenPorts.Add(0); // Cạnh 0->1: miệng nối +uIn
                            elbowOpenPorts.Add(3); // Cạnh 3->4: miệng nối 45° (-uIn + uOut)
                        }

                        seq++;
                        Mep3DItem elbow = new Mep3DItem
                        {
                            Id = "M3D_" + seq,
                            EntityHandle = bref.Handle.ToString(),
                            System = Mep3DSystem.CableTray,
                            Shape = Mep3DShapeType.RectChannel,
                            LodKind = isElbow45 ? ElectricalLod300Kind.TrayElbow45 : ElectricalLod300Kind.TrayElbow90,
                            SubType = (isElbow45 ? "Co 45° " : "Co 90° ") + subType,
                            LayerName = bref.Layer,
                            BlockName = bName,
                            ColorHex = colorHex,
                            WidthMm = widthMm,
                            HeightMm = heightMm,
                            ElevationMm = elevMm,
                            ElevationText = FormatElevationText(elevMm),
                            HasExplicitElevation = hasEl,
                            IsLadder = isLadder,
                            IsTrayPerforated = isTray,
                            IsSteel = true,
                            Center = new Mep3DPoint(pCur.X, pCur.Y, elevMm),
                            RotationRad = bref.Rotation,
                            PathPoints = arcPts,
                            FootprintPoly = elbowPoly,
                            OpenPortEdges = elbowOpenPorts,
                            LengthMm = ComputePathLength(arcPts)
                        };
                        ComputeItemBounds(elbow);
                        results.Add(elbow);
                        return results;
                    }
                }

                // 1B-2. Co Lên / Co Xuống + Thân TMC Trục Đứng (NTT_Elbow_Up_* / NTT_Elbow_Down_* / COLEN / COXUONG)
                bool isElbowUp = bUpper.Contains("ELBOW_UP") || bUpper.Contains("ELBOW UP") || bUpper.Contains("COLEN") || bUpper.Contains("THANGCAP-UP");
                bool isElbowDown = !isElbowUp && (bUpper.Contains("ELBOW_DOWN") || bUpper.Contains("ELBOW DOWN") || bUpper.Contains("COXUONG") || bUpper.Contains("THANGCAP-DOWN"));
                if (isElbowUp || isElbowDown)
                {
                    bool riserUp = isElbowUp;
                    double z1Mm = elevMm;
                    double z2Mm = riserUp ? (z1Mm + 3000.0) : Math.Max(300.0, z1Mm - 2900.0);
                    bool xdUp;
                    double xdZ1, xdZ2;
                    if (CableTrayService.TryReadTmcRiserXData(bref, out xdUp, out xdZ1, out xdZ2))
                    {
                        riserUp = xdUp;
                        z1Mm = xdZ1;
                        z2Mm = xdZ2;
                        hasEl = true;
                    }

                    double sx = Math.Abs(bref.ScaleFactors.X);
                    if (attrW <= 10.0 && (!hasTmcXData || tmcP == null || tmcP.WidthMm <= 10.0) && sx > 0.05)
                    {
                        widthMm = sx * (isLadder ? 300.0 : 200.0);
                        if (widthMm < 50.0 || widthMm > 1500.0) widthMm = 300.0;
                    }

                    Matrix3d xform = bref.BlockTransform;
                    Vector3d uIn = Vector3d.XAxis.TransformBy(xform);
                    uIn = new Vector3d(uIn.X, uIn.Y, 0.0);
                    if (uIn.Length > 1e-6)
                    {
                        uIn = uIn.GetNormal();
                        Point3d pCur = bref.Position;
                        bool isSizedStaticRiser = Math.Abs(sx - 1.0) < 0.02 && !bref.IsDynamicBlock;
                        double sc = isSizedStaticRiser ? 1.0 : (isLadder ? (widthMm / 300.0) : (widthMm / 200.0));
                        double portLocalX = isSizedStaticRiser ? (200.0 + heightMm) : (300.0 * sc);
                        double shaftLocalX = isSizedStaticRiser ? (heightMm * 0.5) : ((isLadder ? 40.0 : 50.0) * sc);

                        // Đo chính xác khoảng cách tới miệng nối ngang dọc theo +uIn từ GeometricExtents
                        try
                        {
                            Extents3d ext = bref.GeometricExtents;
                            Point3d[] corners = new Point3d[]
                            {
                                new Point3d(ext.MinPoint.X, ext.MinPoint.Y, 0.0),
                                new Point3d(ext.MaxPoint.X, ext.MinPoint.Y, 0.0),
                                new Point3d(ext.MaxPoint.X, ext.MaxPoint.Y, 0.0),
                                new Point3d(ext.MinPoint.X, ext.MaxPoint.Y, 0.0)
                            };
                            Point3d pCur2d = new Point3d(pCur.X, pCur.Y, 0.0);
                            double maxProj = 0.0;
                            for (int ci = 0; ci < 4; ci++)
                            {
                                double pr = (corners[ci] - pCur2d).DotProduct(uIn);
                                if (pr > maxProj) maxProj = pr;
                            }
                            bool axisAligned = Math.Abs(uIn.X) < 0.01 || Math.Abs(uIn.Y) < 0.01;
                            if (axisAligned && maxProj > 50.0)
                                portLocalX = maxProj;
                        }
                        catch { }

                        Point3d pPort = pCur + uIn * portLocalX;
                        Point3d pShaft = pCur + uIn * shaftLocalX;

                        // Tách thành 2 đối tượng 3D độc lập: (1) Phụ kiện Co Lên/Xuống vát 45° riêng + (2) Đoạn TMC trục đứng riêng!
                        // Chuẩn nhà sản xuất: đầu bắt vít tối thiểu 100mm ở cả cổ ngang & cổ đứng
                        double hClamp = Math.Max(40.0, heightMm);
                        double elbowVertLen = Math.Max(hClamp + 100.0, riserUp ? (2.0 * hClamp) : (1.0 * hClamp + 100.0));
                        double totalVert = Math.Abs(z2Mm - z1Mm);
                        double zElbowEnd = (totalVert > elbowVertLen + 20.0)
                            ? (riserUp ? (z1Mm + elbowVertLen) : (z1Mm - elbowVertLen))
                            : z2Mm;

                        List<Mep3DPoint> riserPts = new List<Mep3DPoint>();
                        riserPts.Add(new Mep3DPoint(pPort.X, pPort.Y, z1Mm));
                        riserPts.Add(new Mep3DPoint(pShaft.X, pShaft.Y, z1Mm));
                        riserPts.Add(new Mep3DPoint(pShaft.X, pShaft.Y, zElbowEnd));

                        seq++;
                        Mep3DItem riser = new Mep3DItem
                        {
                            Id = "M3D_" + seq,
                            EntityHandle = bref.Handle.ToString(),
                            System = Mep3DSystem.CableTray,
                            Shape = Mep3DShapeType.RectChannel,
                            LodKind = riserUp ? ElectricalLod300Kind.TrayRiserUp : ElectricalLod300Kind.TrayRiserDown,
                            SubType = (riserUp ? "Co đứng Lên " : "Co đứng Xuống ") + subType,
                            LayerName = bref.Layer,
                            BlockName = bName,
                            ColorHex = colorHex,
                            WidthMm = widthMm,
                            HeightMm = heightMm,
                            ElevationMm = z1Mm,
                            TargetElevationMm = zElbowEnd,
                            ElevationText = FormatElevationText(z1Mm),
                            HasExplicitElevation = hasEl,
                            IsLadder = isLadder,
                            IsTrayPerforated = isTray,
                            IsSteel = true,
                            Center = new Mep3DPoint(pShaft.X, pShaft.Y, z1Mm),
                            RotationRad = bref.Rotation,
                            PathPoints = riserPts,
                            LengthMm = ComputePathLength(riserPts)
                        };
                        ComputeItemBounds(riser);
                        results.Add(riser);

                        // Đối tượng 2: Đoạn TMC trục đứng riêng nối khít 0.000mm từ zElbowEnd tới Z2
                        if (Math.Abs(z2Mm - zElbowEnd) > 20.0)
                        {
                            // Vector fwd của Co = (pShaft - pPort) = -uIn; áp dụng góc xoay độc lập SHAFTROT (nếu có)
                            double shaftRotRad = ReadShaftRotationDeg(bref) * Math.PI / 180.0;
                            Vector3d baseRefDir = riserUp ? uIn : -uIn;
                            Point3d pRef = pShaft + baseRefDir.RotateBy(shaftRotRad, Vector3d.ZAxis) * 200.0;
                            List<Mep3DPoint> shaftPts = new List<Mep3DPoint>();
                            shaftPts.Add(new Mep3DPoint(pShaft.X, pShaft.Y, zElbowEnd));
                            shaftPts.Add(new Mep3DPoint(pShaft.X, pShaft.Y, z2Mm));
                            shaftPts.Add(new Mep3DPoint(pRef.X, pRef.Y, zElbowEnd));

                            seq++;
                            Mep3DItem vShaft = new Mep3DItem
                            {
                                Id = "M3D_" + seq,
                                EntityHandle = bref.Handle.ToString(),
                                System = Mep3DSystem.CableTray,
                                Shape = Mep3DShapeType.RectChannel,
                                LodKind = ElectricalLod300Kind.TrayVerticalShaft,
                                SubType = "Trục đứng " + subType,
                                LayerName = bref.Layer,
                                BlockName = bName + "_RISER_SHAFT",
                                ColorHex = colorHex,
                                WidthMm = widthMm,
                                HeightMm = heightMm,
                                ElevationMm = Math.Min(zElbowEnd, z2Mm),
                                TargetElevationMm = Math.Max(zElbowEnd, z2Mm),
                                ElevationText = FormatElevationText(zElbowEnd) + " -> " + FormatElevationText(z2Mm),
                                HasExplicitElevation = hasEl,
                                IsLadder = isLadder,
                                IsTrayPerforated = isTray,
                                IsSteel = true,
                                Center = new Mep3DPoint(pShaft.X, pShaft.Y, (zElbowEnd + z2Mm) * 0.5),
                                RotationRad = bref.Rotation,
                                PathPoints = shaftPts,
                                LengthMm = Math.Abs(z2Mm - zElbowEnd)
                            };
                            ComputeItemBounds(vShaft);
                            results.Add(vShaft);
                        }
                        return results;
                    }
                }

                // 1C. Thân máng thẳng (Dynamic Block có Distance1 HOẶC Sized Static Block NTT_Tray_* / NTT_Ladder_*)
                double dynLen = 0.0, dynWid = 0.0;
                ReadDynamicBlockDimensions(bref, out dynLen, out dynWid);
                if (dynWid > 20.0) widthMm = dynWid;

                bool isFitting = bUpper.Contains("ELBOW") || bUpper.Contains("TEE") || bUpper.Contains("CROSS") ||
                                 bUpper.Contains("CHUTHAP") || bUpper.Contains("CONTHU") || bUpper.Contains("REDUCER") ||
                                 bUpper.Contains("CONLECH") || bUpper.Contains("CUT-") || bUpper.Contains("-Z-");

                if (!isFitting)
                {
                    double segLen = dynLen;
                    if (segLen <= 30.0)
                    {
                        // Ưu tiên đo chính xác chiều dài cục bộ (Local X) trong định nghĩa Block nhân với ScaleX
                        // -> loại bỏ 100% sai số +halfW*sin(2*rot) của AABB khi đoạn máng/thang chạy chéo 45°!
                        double localMaxX = 0.0;
                        try
                        {
                            BlockTableRecord btrSeg = tr.GetObject(bref.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                            if (btrSeg != null)
                            {
                                foreach (ObjectId eid in btrSeg)
                                {
                                    Entity subE = tr.GetObject(eid, OpenMode.ForRead, false) as Entity;
                                    if (subE == null || subE is AttributeDefinition) continue;
                                    try
                                    {
                                        Extents3d subEx = subE.GeometricExtents;
                                        if (subEx.MaxPoint.X > localMaxX) localMaxX = subEx.MaxPoint.X;
                                    }
                                    catch { }
                                }
                            }
                        }
                        catch { }
                        double scaledLocalLen = localMaxX * Math.Abs(bref.ScaleFactors.X);
                        if (scaledLocalLen > 20.0)
                        {
                            segLen = scaledLocalLen;
                        }
                        else
                        {
                            Extents3d sExt;
                            if (TryGetExtents(bref, out sExt))
                            {
                                double cosR = Math.Cos(bref.Rotation), sinR = Math.Sin(bref.Rotation);
                                double[] xs = new double[] { sExt.MinPoint.X, sExt.MaxPoint.X };
                                double[] ys = new double[] { sExt.MinPoint.Y, sExt.MaxPoint.Y };
                                double maxProj = 0.0;
                                for (int ix = 0; ix < 2; ix++)
                                {
                                    for (int iy = 0; iy < 2; iy++)
                                    {
                                        double proj = (xs[ix] - bref.Position.X) * cosR + (ys[iy] - bref.Position.Y) * sinR;
                                        if (proj > maxProj) maxProj = proj;
                                    }
                                }
                                double aabbBias = (widthMm * 0.5) * Math.Abs(Math.Sin(2.0 * bref.Rotation));
                                if (maxProj - aabbBias > 20.0) segLen = maxProj - aabbBias;
                            }
                        }
                    }

                    if (segLen > 20.0)
                    {
                        Point3d p0 = bref.Position;
                        double rot = bref.Rotation;
                        Point3d p1 = new Point3d(p0.X + Math.Cos(rot) * segLen, p0.Y + Math.Sin(rot) * segLen, 0.0);

                        seq++;
                        Mep3DItem seg = new Mep3DItem
                        {
                            Id = "M3D_" + seq,
                            EntityHandle = bref.Handle.ToString(),
                            System = Mep3DSystem.CableTray,
                            Shape = Mep3DShapeType.RectChannel,
                            SubType = subType,
                            LayerName = bref.Layer,
                            BlockName = bName,
                            ColorHex = colorHex,
                            WidthMm = widthMm,
                            HeightMm = heightMm,
                            ElevationMm = elevMm,
                            ElevationText = FormatElevationText(elevMm),
                            HasExplicitElevation = hasEl,
                            IsLadder = isLadder,
                            IsTrayPerforated = isTray,
                            IsSteel = true,
                            LengthMm = segLen
                        };
                        seg.PathPoints.Add(new Mep3DPoint(p0.X, p0.Y, elevMm));
                        seg.PathPoints.Add(new Mep3DPoint(p1.X, p1.Y, elevMm));
                        ComputeItemBounds(seg);
                        results.Add(seg);
                        return results;
                    }
                }

                // 1D. Tê / Chữ thập / Co lên-xuống-Z / Côn thu -> Dựng 10-đỉnh đa giác vát 45° quanh đúng bref.Position (khít 0.00mm!)
                if (bUpper.Contains("TEE") || bUpper.Contains("NTT-TE") || bUpper.Contains("CROSS") || bUpper.Contains("CHUTHAP"))
                {
                    bool isCross = bUpper.Contains("CROSS") || bUpper.Contains("CHUTHAP");
                    Point3d pTeeCenter = bref.Position;
                    Matrix3d tx = bref.BlockTransform;
                    Vector3d uBranch = Vector3d.XAxis.TransformBy(tx);
                    Vector3d uTrunk = Vector3d.YAxis.TransformBy(tx);
                    uBranch = new Vector3d(uBranch.X, uBranch.Y, 0.0);
                    uTrunk = new Vector3d(uTrunk.X, uTrunk.Y, 0.0);
                    if (uBranch.Length < 1e-6) uBranch = new Vector3d(Math.Cos(bref.Rotation), Math.Sin(bref.Rotation), 0.0);
                    if (uTrunk.Length < 1e-6) uTrunk = new Vector3d(-Math.Sin(bref.Rotation), Math.Cos(bref.Rotation), 0.0);
                    uBranch = uBranch.GetNormal();
                    uTrunk = uTrunk.GetNormal();

                    double wMain = widthMm;
                    double wBranch = widthMm;
                    System.Text.RegularExpressions.Match teeM = System.Text.RegularExpressions.Regex.Match(
                        bUpper, @"^NTT_TEE_(TRAY|TRUNKING|LADDER)_(\d+)X(\d+)$");
                    if (teeM.Success)
                    {
                        double wmParse, wbParse;
                        if (double.TryParse(teeM.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out wmParse) && wmParse > 10.0)
                            wMain = wmParse;
                        if (double.TryParse(teeM.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out wbParse) && wbParse > 10.0)
                            wBranch = wbParse;
                    }
                    else if (attrW > 10.0)
                    {
                        wBranch = attrW;
                    }

                    double hm = wMain * 0.5;
                    double hb = wBranch * 0.5;
                    double ch = 50.0;
                    double neck = 150.0;

                    List<Mep3DPoint> teePoly = new List<Mep3DPoint>();
                    List<int> teeOpenPorts = new List<int>();
                    if (!isCross)
                    {
                        // 10 đỉnh khớp 100% NTT Tee cable tray.dwg / NTT Tee ladder.dwg sau khi co dãn wMain x wBranch
                        double[][] localTee = new double[][]
                        {
                            new double[] { hm + neck, -hb },
                            new double[] { hm + neck, hb },
                            new double[] { hm + ch, hb },
                            new double[] { hm, hb + ch },
                            new double[] { hm, hb + neck },
                            new double[] { -hm, hb + neck },
                            new double[] { -hm, -(hb + neck) },
                            new double[] { hm, -(hb + neck) },
                            new double[] { hm, -(hb + ch) },
                            new double[] { hm + ch, -hb }
                        };
                        for (int vi = 0; vi < localTee.Length; vi++)
                        {
                            Point3d vp = pTeeCenter + uBranch * localTee[vi][0] + uTrunk * localTee[vi][1];
                            teePoly.Add(new Mep3DPoint(vp.X, vp.Y, elevMm));
                        }
                        teeOpenPorts.Add(0); // Cạnh 0->1: miệng nhánh
                        teeOpenPorts.Add(4); // Cạnh 4->5: miệng thân chính +
                        teeOpenPorts.Add(6); // Cạnh 6->7: miệng thân chính -

                        Point3d pT1 = pTeeCenter - uTrunk * (hb + neck);
                        Point3d pT2 = pTeeCenter + uTrunk * (hb + neck);
                        Point3d pBr = pTeeCenter + uBranch * (hm + neck);

                        seq++;
                        Mep3DItem teeItem = new Mep3DItem
                        {
                            Id = "M3D_" + seq,
                            EntityHandle = bref.Handle.ToString(),
                            System = Mep3DSystem.CableTray,
                            Shape = Mep3DShapeType.RectChannel,
                            LodKind = ElectricalLod300Kind.TrayTee,
                            SubType = string.Format("Tê {0:F0}→{1:F0} ", wMain, wBranch) + subType,
                            LayerName = bref.Layer,
                            BlockName = bName,
                            ColorHex = colorHex,
                            WidthMm = wMain,
                            BranchWidthMm = wBranch,
                            HeightMm = heightMm,
                            ElevationMm = elevMm,
                            ElevationText = FormatElevationText(elevMm),
                            HasExplicitElevation = hasEl,
                            IsLadder = isLadder,
                            IsTrayPerforated = isTray,
                            IsSteel = true,
                            Center = new Mep3DPoint(pTeeCenter.X, pTeeCenter.Y, elevMm),
                            RotationRad = bref.Rotation,
                            LengthMm = (hb + neck) * 2.0 + (hm + neck),
                            FootprintPoly = teePoly,
                            OpenPortEdges = teeOpenPorts
                        };
                        teeItem.PathPoints.Add(new Mep3DPoint(pT1.X, pT1.Y, elevMm));
                        teeItem.PathPoints.Add(new Mep3DPoint(pTeeCenter.X, pTeeCenter.Y, elevMm));
                        teeItem.PathPoints.Add(new Mep3DPoint(pT2.X, pT2.Y, elevMm));
                        teeItem.PathPoints.Add(new Mep3DPoint(pTeeCenter.X, pTeeCenter.Y, elevMm));
                        teeItem.PathPoints.Add(new Mep3DPoint(pBr.X, pBr.Y, elevMm));
                        ComputeItemBounds(teeItem);
                        results.Add(teeItem);
                        return results;
                    }
                    else
                    {
                        // Đọc đủ 4 bề rộng miệng độc lập (W_L x W_R x W_T x W_B) từ định danh NTT_Cross_{Tray|Trunking|Ladder}_{wL}x{wR}x{wT}x{wB}
                        double wL = wMain, wR = wMain, wT = wMain, wB = wMain;
                        System.Text.RegularExpressions.Match crossM = System.Text.RegularExpressions.Regex.Match(
                            bUpper, @"^NTT_CROSS_(TRAY|TRUNKING|LADDER)_(\d+)X(\d+)X(\d+)X(\d+)$");
                        if (crossM.Success)
                        {
                            string cTag = crossM.Groups[1].Value;
                            if (cTag == "LADDER") { isLadder = true; isTray = false; subType = "Thang cáp (Ladder)"; }
                            else if (cTag == "TRUNKING") { isLadder = false; isTray = false; subType = "Máng cáp (Trunking)"; }
                            else { isLadder = false; isTray = true; subType = "Khay cáp (Tray)"; }

                            double pwL, pwR, pwT, pwB;
                            if (double.TryParse(crossM.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out pwL) && pwL > 10.0) wL = pwL;
                            if (double.TryParse(crossM.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out pwR) && pwR > 10.0) wR = pwR;
                            if (double.TryParse(crossM.Groups[4].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out pwT) && pwT > 10.0) wT = pwT;
                            if (double.TryParse(crossM.Groups[5].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out pwB) && pwB > 10.0) wB = pwB;
                        }

                        double hL = wL * 0.5;
                        double hR = wR * 0.5;
                        double hT = wT * 0.5;
                        double hB = wB * 0.5;
                        double xR = Math.Max(hT, hB) + neck;
                        double yT = Math.Max(hL, hR) + neck;

                        // 16 đỉnh CCW khớp 100.00% StretchCrossPoint2d (uBranch = +X cục bộ, uTrunk = +Y cục bộ)
                        double[][] localCross = new double[][]
                        {
                            new double[] { xR, -hR },
                            new double[] { xR, hR },
                            new double[] { hT + ch, hR },
                            new double[] { hT, hR + ch },
                            new double[] { hT, yT },
                            new double[] { -hT, yT },
                            new double[] { -hT, hL + ch },
                            new double[] { -(hT + ch), hL },
                            new double[] { -xR, hL },
                            new double[] { -xR, -hL },
                            new double[] { -(hB + ch), -hL },
                            new double[] { -hB, -(hL + ch) },
                            new double[] { -hB, -yT },
                            new double[] { hB, -yT },
                            new double[] { hB, -(hR + ch) },
                            new double[] { hB + ch, -hR }
                        };
                        for (int vi = 0; vi < localCross.Length; vi++)
                        {
                            Point3d vp = pTeeCenter + uBranch * localCross[vi][0] + uTrunk * localCross[vi][1];
                            teePoly.Add(new Mep3DPoint(vp.X, vp.Y, elevMm));
                        }
                        teeOpenPorts.Add(0);  // Cạnh 0->1: miệng Phải (+X, wR)
                        teeOpenPorts.Add(4);  // Cạnh 4->5: miệng Trên (+Y, wT)
                        teeOpenPorts.Add(8);  // Cạnh 8->9: miệng Trái (-X, wL)
                        teeOpenPorts.Add(12); // Cạnh 12->13: miệng Dưới (-Y, wB)

                        double maxWMain = Math.Max(wL, wR);
                        double maxWBr = Math.Max(wT, wB);
                        seq++;
                        Mep3DItem crossItem = new Mep3DItem
                        {
                            Id = "M3D_" + seq,
                            EntityHandle = bref.Handle.ToString(),
                            System = Mep3DSystem.CableTray,
                            Shape = Mep3DShapeType.RectChannel,
                            LodKind = ElectricalLod300Kind.TrayCross,
                            SubType = string.Format("Chữ thập {0:0}×{1:0}×{2:0}×{3:0} ", wL, wR, wT, wB) + subType,
                            LayerName = bref.Layer,
                            BlockName = bName,
                            ColorHex = colorHex,
                            CrossWidthsRaw = string.Format(CultureInfo.InvariantCulture, "{0:0}|{1:0}|{2:0}|{3:0}", wL, wR, wT, wB),
                            WidthMm = maxWMain,
                            BranchWidthMm = maxWBr,
                            HeightMm = heightMm,
                            ElevationMm = elevMm,
                            ElevationText = FormatElevationText(elevMm),
                            HasExplicitElevation = hasEl,
                            IsLadder = isLadder,
                            IsTrayPerforated = isTray,
                            IsSteel = true,
                            Center = new Mep3DPoint(pTeeCenter.X, pTeeCenter.Y, elevMm),
                            RotationRad = bref.Rotation,
                            LengthMm = (xR + yT) * 2.0,
                            FootprintPoly = teePoly,
                            OpenPortEdges = teeOpenPorts
                        };
                        Point3d pLeft = pTeeCenter - uBranch * xR;
                        Point3d pRight = pTeeCenter + uBranch * xR;
                        Point3d pTop = pTeeCenter + uTrunk * yT;
                        Point3d pBottom = pTeeCenter - uTrunk * yT;
                        crossItem.PathPoints.Add(new Mep3DPoint(pLeft.X, pLeft.Y, elevMm));
                        crossItem.PathPoints.Add(new Mep3DPoint(pTeeCenter.X, pTeeCenter.Y, elevMm));
                        crossItem.PathPoints.Add(new Mep3DPoint(pRight.X, pRight.Y, elevMm));
                        crossItem.PathPoints.Add(new Mep3DPoint(pTeeCenter.X, pTeeCenter.Y, elevMm));
                        crossItem.PathPoints.Add(new Mep3DPoint(pTop.X, pTop.Y, elevMm));
                        crossItem.PathPoints.Add(new Mep3DPoint(pTeeCenter.X, pTeeCenter.Y, elevMm));
                        crossItem.PathPoints.Add(new Mep3DPoint(pBottom.X, pBottom.Y, elevMm));
                        ComputeItemBounds(crossItem);
                        results.Add(crossItem);
                        return results;
                    }
                }

                // Nối giảm chiều cao H (NTT_ReducerH_{Type}_{W1}x{H1}_{W2}x{H2}, L=220mm: cổ thẳng 50mm H1 -> vát 120mm -> cổ thẳng 50mm H2, phẳng đáy BOP)
                if (bUpper.Contains("REDUCERH"))
                {
                    double w1 = Math.Max(50.0, widthMm), h1 = Math.Max(40.0, heightMm);
                    double w2 = w1, h2 = Math.Max(40.0, heightMm * 0.5);
                    Match mH = Regex.Match(bUpper, @"_(\d{2,4})X(\d{2,4})_(\d{2,4})X(\d{2,4})");
                    if (mH.Success)
                    {
                        double pw1, ph1, pw2, ph2;
                        if (double.TryParse(mH.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out pw1) &&
                            double.TryParse(mH.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out ph1) &&
                            double.TryParse(mH.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out pw2) &&
                            double.TryParse(mH.Groups[4].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out ph2))
                        {
                            w1 = pw1; h1 = ph1; w2 = pw2; h2 = ph2;
                        }
                    }
                    double lenMm = 220.0;
                    Vector3d dir = new Vector3d(Math.Cos(bref.Rotation), Math.Sin(bref.Rotation), 0.0);
                    Point3d p0 = bref.Position;
                    Point3d p1 = p0 + dir * lenMm;
                    seq++;
                    Mep3DItem redH = new Mep3DItem
                    {
                        Id = "M3D_" + seq,
                        EntityHandle = bref.Handle.ToString(),
                        System = Mep3DSystem.CableTray,
                        Shape = Mep3DShapeType.RectChannel,
                        LodKind = ElectricalLod300Kind.TrayReducer,
                        SubType = string.Format("Nối giảm chiều cao {0} ({1:0}x{2:0} -> {3:0}x{4:0})", isLadder ? "Thang cáp" : "Máng cáp", w1, h1, w2, h2),
                        LayerName = bref.Layer,
                        BlockName = bName,
                        ColorHex = colorHex,
                        WidthMm = w1,
                        HeightMm = h1,
                        BranchWidthMm = w2,
                        EndHeightMm = h2,
                        ElevationMm = elevMm,
                        ElevationText = FormatElevationText(elevMm),
                        HasExplicitElevation = hasEl,
                        IsLadder = isLadder,
                        IsTrayPerforated = isTray,
                        IsSteel = true,
                        RotationRad = bref.Rotation,
                        LengthMm = lenMm
                    };
                    redH.PathPoints.Add(new Mep3DPoint(p0.X, p0.Y, elevMm));
                    redH.PathPoints.Add(new Mep3DPoint(p1.X, p1.Y, elevMm));
                    ComputeItemBounds(redH);
                    results.Add(redH);
                    return results;
                }

                // Côn thu TMC (NTT_Reducer_{Type}_{W1}x{W2} hoặc NTT Reducer ...): Polygon 8 đỉnh vát mượt khớp 1:1 với 2D!
                if (bUpper.Contains("REDUCER") || bUpper.Contains("CONTHU") || bUpper.Contains("CONLECH"))
                {
                    double w1 = Math.Max(50.0, widthMm);
                    double w2 = Math.Max(50.0, widthMm * 0.6);
                    double h1 = Math.Max(40.0, heightMm);
                    double h2 = h1;
                    Match mRed = Regex.Match(bUpper, @"_(\d{2,4})X(\d{2,4})");
                    if (mRed.Success)
                    {
                        double pw1, pw2;
                        if (double.TryParse(mRed.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out pw1) &&
                            double.TryParse(mRed.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out pw2) &&
                            pw1 >= 50.0 && pw2 >= 50.0)
                        {
                            w1 = pw1; w2 = pw2;
                        }
                    }
                    Match mRedH = Regex.Match(bUpper, @"_H(\d{2,4})X(\d{2,4})");
                    if (mRedH.Success)
                    {
                        double ph1, ph2;
                        if (double.TryParse(mRedH.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out ph1) &&
                            double.TryParse(mRedH.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out ph2) &&
                            ph1 >= 30.0 && ph2 >= 30.0)
                        {
                            h1 = ph1; h2 = ph2;
                        }
                    }
                    bool isEccLeft = bUpper.StartsWith("NTT_REDUCERL_") || bUpper.Contains("REDUCERL_");
                    bool isEccRight = !isEccLeft && (bUpper.StartsWith("NTT_REDUCERR_") || bUpper.Contains("REDUCERR_"));
                    bool hasHeightTaper = (Math.Abs(h1 - h2) > 1.0);
                    double hw1 = w1 * 0.5, hw2 = w2 * 0.5;
                    double redLen = 300.0;
                    Matrix3d rxf = bref.BlockTransform;
                    Point3d pR0 = Point3d.Origin.TransformBy(rxf);
                    Point3d pR1 = new Point3d(redLen, 0.0, 0.0).TransformBy(rxf);
                    Point3d pRMid = new Point3d(redLen * 0.5, 0.0, 0.0).TransformBy(rxf);

                    seq++;
                    if (hasHeightTaper || isEccLeft || isEccRight)
                    {
                        string eccLabel = isEccLeft ? "lệch trái " : (isEccRight ? "lệch phải " : "");
                        string dimLabel = hasHeightTaper
                            ? string.Format("{0:0}/{1:0}Wx{2:0}/{3:0}H", w1, w2, h1, h2)
                            : string.Format("{0:0}/{1:0}Wx{2:0}H", w1, w2, h1);
                        // Côn thu lệch trái / lệch phải / đổi cả W & H: dùng bộ dựng 3D 3 đoạn vát mượt phẳng đáy BOP (col=100mm, đục lỗ xuyên thấu thật)!
                        Mep3DItem redWH = new Mep3DItem
                        {
                            Id = "M3D_" + seq,
                            EntityHandle = bref.Handle.ToString(),
                            System = Mep3DSystem.CableTray,
                            Shape = Mep3DShapeType.RectChannel,
                            LodKind = ElectricalLod300Kind.TrayReducer,
                            SubType = string.Format("Côn thu {0}{1} ({2})", eccLabel, subType, dimLabel),
                            LayerName = bref.Layer,
                            BlockName = bName,
                            ColorHex = colorHex,
                            WidthMm = w1,
                            BranchWidthMm = w2,
                            HeightMm = h1,
                            EndHeightMm = h2,
                            ElevationMm = elevMm,
                            ElevationText = FormatElevationText(elevMm),
                            HasExplicitElevation = hasEl,
                            IsLadder = isLadder,
                            IsTrayPerforated = isTray,
                            IsSteel = true,
                            Center = new Mep3DPoint(pRMid.X, pRMid.Y, elevMm),
                            RotationRad = bref.Rotation,
                            LengthMm = redLen
                        };
                        redWH.PathPoints.Add(new Mep3DPoint(pR0.X, pR0.Y, elevMm));
                        redWH.PathPoints.Add(new Mep3DPoint(pR1.X, pR1.Y, elevMm));
                        ComputeItemBounds(redWH);
                        results.Add(redWH);
                        return results;
                    }

                    Point3d[] localRed = new Point3d[]
                    {
                        new Point3d(0.0, -hw1, 0.0),
                        new Point3d(0.0, hw1, 0.0),
                        new Point3d(100.0, hw1, 0.0),
                        new Point3d(200.0, hw2, 0.0),
                        new Point3d(redLen, hw2, 0.0),
                        new Point3d(redLen, -hw2, 0.0),
                        new Point3d(200.0, -hw2, 0.0),
                        new Point3d(100.0, -hw1, 0.0)
                    };
                    List<Mep3DPoint> redPoly = new List<Mep3DPoint>(localRed.Length);
                    for (int vi = 0; vi < localRed.Length; vi++)
                    {
                        Point3d vp = localRed[vi].TransformBy(rxf);
                        redPoly.Add(new Mep3DPoint(vp.X, vp.Y, elevMm));
                    }

                    Mep3DItem redItem = new Mep3DItem
                    {
                        Id = "M3D_" + seq,
                        EntityHandle = bref.Handle.ToString(),
                        System = Mep3DSystem.CableTray,
                        Shape = Mep3DShapeType.RectChannel,
                        LodKind = ElectricalLod300Kind.TrayReducer,
                        SubType = string.Format("Côn thu {0} ({1:0}→{2:0})", subType, w1, w2),
                        LayerName = bref.Layer,
                        BlockName = bName,
                        ColorHex = colorHex,
                        WidthMm = Math.Max(w1, w2),
                        BranchWidthMm = Math.Min(w1, w2),
                        HeightMm = heightMm,
                        ElevationMm = elevMm,
                        ElevationText = FormatElevationText(elevMm),
                        HasExplicitElevation = hasEl,
                        IsLadder = isLadder,
                        IsTrayPerforated = isTray,
                        IsSteel = true,
                        Center = new Mep3DPoint(pRMid.X, pRMid.Y, elevMm),
                        RotationRad = bref.Rotation,
                        LengthMm = redLen,
                        FootprintPoly = redPoly,
                        OpenPortEdges = new List<int> { 0, 4 }
                    };
                    redItem.PathPoints.Add(new Mep3DPoint(pR0.X, pR0.Y, elevMm));
                    redItem.PathPoints.Add(new Mep3DPoint(pR1.X, pR1.Y, elevMm));
                    ComputeItemBounds(redItem);
                    results.Add(redItem);
                    return results;
                }

                Extents3d fExt;
                if (TryGetExtents(bref, out fExt))
                {
                    double exW = Math.Max(40.0, fExt.MaxPoint.X - fExt.MinPoint.X);
                    double exH = Math.Max(40.0, fExt.MaxPoint.Y - fExt.MinPoint.Y);
                    double cx = 0.5 * (fExt.MinPoint.X + fExt.MaxPoint.X);
                    double cy = 0.5 * (fExt.MinPoint.Y + fExt.MaxPoint.Y);

                    ElectricalLod300Kind trayKind = (bUpper.Contains("UP") || bUpper.Contains("DOWN") || bUpper.Contains("COLEN") || bUpper.Contains("COXUONG") || bUpper.Contains("ELBOW Z") || bUpper.Contains("-Z-"))
                        ? ElectricalLod300Kind.TrayElbowUpDown : ElectricalLod300Kind.TrayReducer;
                    seq++;
                    Mep3DItem fit = new Mep3DItem
                    {
                        Id = "M3D_" + seq,
                        EntityHandle = bref.Handle.ToString(),
                        System = Mep3DSystem.CableTray,
                        Shape = Mep3DShapeType.Lod300Assembly,
                        LodKind = trayKind,
                        SubType = trayKind == ElectricalLod300Kind.TrayElbowUpDown ? "Co lên/xuống/Z TMC (LOD350)" : "Côn thu TMC (LOD350)",
                        LayerName = bref.Layer,
                        BlockName = bName,
                        ColorHex = colorHex,
                        WidthMm = exW,
                        DepthMm = exH,
                        HeightMm = heightMm,
                        ElevationMm = elevMm,
                        ElevationText = FormatElevationText(elevMm),
                        HasExplicitElevation = hasEl,
                        IsSteel = true,
                        Center = new Mep3DPoint(cx, cy, elevMm),
                        RotationRad = 0.0,
                        LengthMm = Math.Max(exW, exH)
                    };
                    ComputeItemBounds(fit);
                    results.Add(fit);
                }
                return results;
            }

            // --- 2. ỐNG ĐIỆN & ỐNG THÉP + PHỤ KIỆN LOD300 ---
            int cKind, cDiam;
            string cElevText, cMatTag;
            bool hasConduitXData = TryReadConduitXData(bref, out cKind, out cDiam, out cElevText, out cMatTag);
            bool isConduitBlock = hasConduitXData ||
                                  bUpper.StartsWith("NTT_ONGCUNGLIEN") || bUpper.StartsWith("NTT_RUOTGALIEN") || bUpper.StartsWith("NTT_RUOTGA") ||
                                  bUpper.StartsWith("NTT_DAZ_") || bUpper.StartsWith("NTT_ONGLENXUONG_") ||
                                  bUpper.StartsWith("NTT_THEP_") || bUpper.StartsWith("NTT_EMT_") ||
                                  bUpper.StartsWith("NTT_IMC_") || bUpper.StartsWith("NTT_FMC_") ||
                                  bUpper.StartsWith("NTT_BOXCHIANGA") || bUpper.StartsWith("NTT_BOXKEODAY") ||
                                  bUpper.StartsWith("NTT_BOXVUONG") || bUpper.StartsWith("NTT_NAPBOX") ||
                                  bUpper.StartsWith("NTT_DEAM") || bUpper.StartsWith("NTT_CO90") ||
                                  bUpper.StartsWith("NTT_TE_") || bUpper.StartsWith("NTT_MANGSONG") ||
                                  bUpper.StartsWith("NTT_KEP") || bUpper.StartsWith("NTT_DAURANG") ||
                                  bUpper.StartsWith("NTT_DAUNOIREN") || bUpper.StartsWith("NTT_DAUNOIRUOTGA") ||
                                  bUpper.StartsWith("NTT_NOICUNGRUOTGA") || bUpper.StartsWith("NTT_NOIGIAM_") ||
                                  bUpper.StartsWith("NTT-BOX-") || bUpper.StartsWith("NTT-HOPCHIADIEN") ||
                                  layerUpper.Contains("CONDUIT") || layerUpper.Contains("MEP_ELEC_FLEX") ||
                                  layerUpper.Contains("MEP_ELEC_STEEL") || layerUpper.Contains("MEP_ELEC_FIT");

            if (isConduitBlock)
            {
                double elevMm = settings.DefaultConduitElevMm;
                bool hasEl = false;
                if (ov != null && ov.HasElevation) { elevMm = ov.ElevationMm; hasEl = true; }
                else if (hasConduitXData && TryParseElevationMm(cElevText, out elevMm)) { hasEl = true; }

                int diam = hasConduitXData ? cDiam : ParseDiameterFromName(bUpper, 20);
                bool isFlex = (hasConduitXData && cKind == 1) || bUpper.Contains("RUOTGA") || bUpper.Contains("FMC") || layerUpper.Contains("FLEX") || layerUpper.Contains("FMC");
                bool isImc = (cMatTag == "IMC") || bUpper.Contains("IMC");
                bool isEmt = (cMatTag == "EMT") || bUpper.StartsWith("NTT_THEP_") || bUpper.StartsWith("NTT_EMT_") || layerUpper.Contains("STEEL");
                bool isSteel = isImc || isEmt;

                string colorHex = isImc ? "#3B82F6" :
                                  isEmt ? (isFlex ? "#2DD4BF" : "#22D3EE") :
                                  (isFlex ? "#FACC15" : "#FF9100");
                string subType = isImc ? (isFlex ? "Ruột gà thép FMC" : "Ống thép IMC") :
                                 isEmt ? (isFlex ? "Ruột gà thép FMC" : "Ống thép EMT") :
                                 (isFlex ? "Ống ruột gà uPVC" : "Ống cứng uPVC");

                // 2a-1. Ống Đá Z 45° chuyển cao độ (NTT_DaZ_D*_*) -> đường tim 3D 4 điểm khớp 1:1 với 2 vạch gãy 2D
                if (bUpper.StartsWith("NTT_DAZ_"))
                {
                    double planLen = MeasureLocalPlanLengthOfBlock(tr, bref, Math.Max(120.0, 5.0 * diam));
                    Matrix3d xf = bref.BlockTransform;
                    Point3d pStartW = Point3d.Origin.TransformBy(xf);
                    Point3d pBend1W = new Point3d(planLen * 0.27, 0.0, 0.0).TransformBy(xf);
                    Point3d pBend2W = new Point3d(planLen * 0.73, 0.0, 0.0).TransformBy(xf);
                    Point3d pEndW = new Point3d(planLen, 0.0, 0.0).TransformBy(xf);
                    Point3d pMidW = new Point3d(planLen * 0.5, 0.0, 0.0).TransformBy(xf);

                    double trueLenMm, z1Mm, z2Mm;
                    bool hasZPair;
                    TryReadConduitTransitionXData(bref, out trueLenMm, out z1Mm, out z2Mm, out hasZPair);
                    if (!hasZPair)
                    {
                        TextHint zHint = FindNearestZTransitionHint(textHints, pMidW.X, pMidW.Y, Math.Max(1800.0, planLen * 2.5));
                        if (zHint != null)
                        {
                            z1Mm = zHint.Z1Mm;
                            z2Mm = zHint.Z2Mm;
                            hasZPair = true;
                        }
                        else
                        {
                            double dz = (trueLenMm > planLen + 5.0)
                                ? Math.Sqrt(Math.Max(0.0, trueLenMm * trueLenMm - planLen * planLen))
                                : 500.0;
                            z2Mm = elevMm;
                            z1Mm = elevMm + dz;
                            hasZPair = true;
                        }
                    }
                    if (ov != null && ov.HasElevation)
                    {
                        double shift = ov.ElevationMm - z2Mm;
                        z1Mm += shift;
                        z2Mm += shift;
                    }

                    List<Mep3DPoint> zRaw = new List<Mep3DPoint>
                    {
                        new Mep3DPoint(pStartW.X, pStartW.Y, z1Mm),
                        new Mep3DPoint(pBend1W.X, pBend1W.Y, z1Mm),
                        new Mep3DPoint(pBend2W.X, pBend2W.Y, z2Mm),
                        new Mep3DPoint(pEndW.X, pEndW.Y, z2Mm)
                    };
                    List<Mep3DPoint> zPath = Fillet3DPolyline(zRaw, Math.Max(60.0, diam * 6.0), 8);
                    seq++;
                    Mep3DItem dazPipe = new Mep3DItem
                    {
                        Id = "M3D_" + seq,
                        EntityHandle = bref.Handle.ToString(),
                        System = Mep3DSystem.ElectricalConduit,
                        Shape = Mep3DShapeType.RoundPipe,
                        SubType = subType + (z2Mm >= z1Mm ? " (Đá Z lên)" : " (Đá Z xuống)"),
                        LayerName = bref.Layer,
                        BlockName = bName,
                        ColorHex = colorHex,
                        DiameterMm = Math.Max(16.0, diam),
                        WidthMm = Math.Max(16.0, diam),
                        HeightMm = Math.Max(16.0, diam),
                        ElevationMm = z2Mm,
                        ElevationText = FormatElevationText(z1Mm) + "→" + FormatElevationText(z2Mm),
                        HasExplicitElevation = true,
                        IsFlexible = isFlex,
                        IsSteel = isSteel,
                        PathPoints = zPath,
                        LengthMm = ComputePathLength(zPath)
                    };
                    ComputeItemBounds(dazPipe);
                    results.Add(dazPipe);
                    return results;
                }

                // 2a-2. Ống Lên / Xuống đứng 90° (NTT_OngLenXuong_D*_{UP|DN}_*) -> ống đứng 3D Z1 → Z2
                if (bUpper.StartsWith("NTT_ONGLENXUONG_"))
                {
                    Point3d pos = bref.Position;
                    double trueLenMm, z1Mm, z2Mm;
                    bool hasZPair;
                    TryReadConduitTransitionXData(bref, out trueLenMm, out z1Mm, out z2Mm, out hasZPair);
                    if (!hasZPair)
                    {
                        TextHint zHint = FindNearestZTransitionHint(textHints, pos.X, pos.Y, 1800.0);
                        if (zHint != null)
                        {
                            z1Mm = zHint.Z1Mm;
                            z2Mm = zHint.Z2Mm;
                            hasZPair = true;
                        }
                        else
                        {
                            double dz = (trueLenMm > 10.0) ? trueLenMm : 1000.0;
                            bool isUp = bUpper.Contains("_UP_");
                            z2Mm = elevMm;
                            z1Mm = isUp ? (elevMm - dz) : (elevMm + dz);
                            hasZPair = true;
                        }
                    }
                    if (ov != null && ov.HasElevation)
                    {
                        double shift = ov.ElevationMm - z2Mm;
                        z1Mm += shift;
                        z2Mm += shift;
                    }

                    List<Mep3DPoint> vPath = new List<Mep3DPoint>
                    {
                        new Mep3DPoint(pos.X, pos.Y, z1Mm),
                        new Mep3DPoint(pos.X, pos.Y, z2Mm)
                    };
                    seq++;
                    Mep3DItem vPipe = new Mep3DItem
                    {
                        Id = "M3D_" + seq,
                        EntityHandle = bref.Handle.ToString(),
                        System = Mep3DSystem.ElectricalConduit,
                        Shape = Mep3DShapeType.RoundPipe,
                        SubType = subType + (z2Mm >= z1Mm ? " (Lên đứng)" : " (Xuống đứng)"),
                        LayerName = bref.Layer,
                        BlockName = bName,
                        ColorHex = colorHex,
                        DiameterMm = Math.Max(16.0, diam),
                        WidthMm = Math.Max(16.0, diam),
                        HeightMm = Math.Max(16.0, diam),
                        ElevationMm = z2Mm,
                        ElevationText = FormatElevationText(z1Mm) + "→" + FormatElevationText(z2Mm),
                        HasExplicitElevation = true,
                        IsFlexible = isFlex,
                        IsSteel = isSteel,
                        PathPoints = vPath,
                        LengthMm = Math.Abs(z2Mm - z1Mm)
                    };
                    ComputeItemBounds(vPipe);
                    results.Add(vPipe);
                    return results;
                }

                // 2a. Ống liên tục (NTT_OngCungLien_D* / NTT_RuotGa_D*) -> Trích xuất Polyline tim mượt bên trong BlockTableRecord!
                if (bUpper.StartsWith("NTT_ONGCUNGLIEN") || bUpper.StartsWith("NTT_RUOTGA"))
                {
                    List<Mep3DPoint> path = ExtractCenterlineFromConduitBlock(tr, bref, elevMm);
                    if (path != null && path.Count >= 2)
                    {
                        seq++;
                        Mep3DItem pipe = new Mep3DItem
                        {
                            Id = "M3D_" + seq,
                            EntityHandle = bref.Handle.ToString(),
                            System = Mep3DSystem.ElectricalConduit,
                            Shape = Mep3DShapeType.RoundPipe,
                            SubType = subType,
                            LayerName = bref.Layer,
                            BlockName = bName,
                            ColorHex = colorHex,
                            DiameterMm = Math.Max(16.0, diam),
                            WidthMm = Math.Max(16.0, diam),
                            HeightMm = Math.Max(16.0, diam),
                            ElevationMm = elevMm,
                            ElevationText = FormatElevationText(elevMm),
                            HasExplicitElevation = hasEl,
                            IsFlexible = isFlex,
                            IsSteel = isSteel,
                            PathPoints = path,
                            LengthMm = ComputePathLength(path)
                        };
                        ComputeItemBounds(pipe);
                        results.Add(pipe);
                        return results;
                    }
                }

                // 2b. Phụ kiện Ống điện / Ống thép LOD300 đa vật liệu (Hộp chia ngả 1-4, Conduit Body, Đầu nối Locknut+Bushing, Kẹp, Măng sông, Co/Tê đúc, Hộp kéo dây)
                string cleanBUpper = bUpper.EndsWith("_WALL") ? bUpper.Substring(0, bUpper.Length - 5) : bUpper;
                ElectricalLod300Kind accKind = ClassifyConduitAccessoryLod300(cleanBUpper);
                if (accKind != ElectricalLod300Kind.None)
                {
                    bool isThreadedE258 = cleanBUpper.Contains("DAUNOIREN") || cleanBUpper.Contains("E258");
                    double bw = Math.Max(45.0, diam * 2.5);
                    double bd = bw;
                    double bh = Math.Max(40.0, diam * 1.65);
                    double cx = bref.Position.X;
                    double cy = bref.Position.Y;

                    if (accKind == ElectricalLod300Kind.PullBox)
                    {
                        bool parsedSize = false;
                        Match mBox = Regex.Match(cleanBUpper, @"(\d{2,3})\s*[X×]\s*(\d{2,3})");
                        if (mBox.Success)
                        {
                            double pw, pd;
                            if (double.TryParse(mBox.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out pw) &&
                                double.TryParse(mBox.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out pd) &&
                                pw >= 50.0 && pd >= 50.0)
                            {
                                bw = pw;
                                bd = pd;
                                bh = Math.Max(55.0, Math.Min(130.0, Math.Min(bw, bd) * 0.55));
                                parsedSize = true;
                            }
                        }
                        Extents3d bext;
                        if (TryGetExtents(bref, out bext))
                        {
                            if (!parsedSize)
                            {
                                bw = Math.Max(70.0, bext.MaxPoint.X - bext.MinPoint.X);
                                bd = Math.Max(70.0, bext.MaxPoint.Y - bext.MinPoint.Y);
                                bh = Math.Max(55.0, Math.Min(130.0, Math.Min(bw, bd) * 0.55));
                            }
                            cx = 0.5 * (bext.MinPoint.X + bext.MaxPoint.X);
                            cy = 0.5 * (bext.MinPoint.Y + bext.MaxPoint.Y);
                        }
                    }

                    bool isWallMount = (ov != null && ov.IsWallMounted) || bUpper.EndsWith("_WALL");
                    if (isWallMount && accKind == ElectricalLod300Kind.PullBox)
                    {
                        // Dựng đứng 90° áp tường: giữ Width=W, Depth=Sâu (bh cũ), Height=D_gốc (bd cũ)
                        double origDepth = bd;
                        bd = bh;
                        bh = origDepth;
                    }

                    seq++;
                    Mep3DItem acc = new Mep3DItem
                    {
                        Id = "M3D_" + seq,
                        EntityHandle = bref.Handle.ToString(),
                        System = Mep3DSystem.ElectricalAccessory,
                        Shape = Mep3DShapeType.Lod300Assembly,
                        LodKind = accKind,
                        SubType = GetConduitAccessoryDisplayName(accKind, isSteel || isThreadedE258) + (isWallMount ? " (Gắn tường)" : ""),
                        LayerName = bref.Layer,
                        BlockName = bName,
                        ColorHex = isSteel ? "#CBD5E1" : (isThreadedE258 ? "#94A3B8" : (isFlex ? "#FACC15" : "#FF9100")),
                        DiameterMm = diam,
                        WidthMm = bw,
                        DepthMm = bd,
                        HeightMm = bh,
                        ElevationMm = elevMm,
                        ElevationText = FormatElevationText(elevMm),
                        HasExplicitElevation = hasEl,
                        IsSteel = isSteel || isThreadedE258,
                        IsWallMounted = isWallMount,
                        ExcludeFromClash = true,
                        Center = new Mep3DPoint(cx, cy, elevMm),
                        RotationRad = bref.Rotation
                    };
                    ComputeItemBounds(acc);
                    results.Add(acc);
                    return results;
                }
            }

            // --- 2.5. TỦ ĐIỆN & THIẾT BỊ MẶT BẰNG ĐIỆN (\BOX ĐIỆN — CHUẨN CAO ĐỘ TCVN LOD300) ---
            Mep3DItem equipItem = TryExtractElectricalEquipmentBlock(bref, bName, bUpper, layerUpper, settings, ov, ref seq);
            if (equipItem != null)
            {
                results.Add(equipItem);
                return results;
            }

            // --- 3. THIẾT BỊ ĐHKK (SKYAIR THỔI NGANG / HRV / DÀN NÓNG VRV / DÀN LẠNH VRV LOD 400 / FCU) ---
            if (bUpper.Contains("SKYAIR") || bUpper.Contains("AC_SKY_OU") || bUpper.Contains("RZQS") || bUpper.Contains("RZR") || bUpper.Contains("RZQ") || bUpper.Contains("RZF") || bUpper.Contains("RNQ"))
            {
                double sw = 940.0, sd = 380.0, sh = (bUpper.Contains("100") || bUpper.Contains("125") || bUpper.Contains("140") || bUpper.Contains("RZQ")) ? 1340.0 : 770.0;
                double elevMm = (ov != null && ov.HasElevation) ? ov.ElevationMm : 0.0;
                seq++;
                Mep3DItem sky = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.HvacDuct,
                    Shape = Mep3DShapeType.Lod300Assembly,
                    LodKind = ElectricalLod300Kind.SkyAirOutdoorUnit,
                    SubType = "Dàn nóng Daikin SkyAir thổi ngang (LOD400) — " + bName,
                    LayerName = bref.Layer,
                    BlockName = bName,
                    ColorHex = "#F1F5F9",
                    WidthMm = sw,
                    DepthMm = sd,
                    HeightMm = sh,
                    ElevationMm = elevMm,
                    ElevationText = FormatElevationText(elevMm),
                    HasExplicitElevation = (ov != null && ov.HasElevation),
                    IsSteel = true,
                    Center = new Mep3DPoint(bref.Position.X, bref.Position.Y, elevMm),
                    RotationRad = bref.Rotation
                };
                ComputeItemBounds(sky);
                results.Add(sky);
                return results;
            }

            if (bUpper.Contains("HRV") || bUpper.Contains("VAM"))
            {
                double elevMm = (ov != null && ov.HasElevation) ? ov.ElevationMm : 2900.0;
                seq++;
                Mep3DItem hrv = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.HvacDuct,
                    Shape = Mep3DShapeType.Lod300Assembly,
                    LodKind = ElectricalLod300Kind.HrvUnit,
                    SubType = "Bộ thu hồi nhiệt Daikin HRV (LOD400) — " + bName,
                    LayerName = bref.Layer,
                    BlockName = bName,
                    ColorHex = "#94A3B8",
                    WidthMm = 1100.0,
                    DepthMm = 950.0,
                    HeightMm = 360.0,
                    ElevationMm = elevMm,
                    ElevationText = FormatElevationText(elevMm),
                    HasExplicitElevation = (ov != null && ov.HasElevation),
                    IsSteel = true,
                    Center = new Mep3DPoint(bref.Position.X, bref.Position.Y, elevMm),
                    RotationRad = bref.Rotation
                };
                ComputeItemBounds(hrv);
                results.Add(hrv);
                return results;
            }

            bool isVrvIndoor = bUpper.Contains("FXFQ") || bUpper.Contains("FXZQ") || bUpper.Contains("FXCQ") ||
                               bUpper.Contains("FXHQ") || bUpper.Contains("FXSQ") || bUpper.Contains("FXDQ") ||
                               bUpper.Contains("FXMQ") || bUpper.Contains("FXAQ") || bUpper.Contains("FXVQ") ||
                               bUpper.Contains("FXUQ") || bUpper.Contains("FXA") || bUpper.Contains("VRV-IDU") ||
                               bUpper.Contains("VRV_IN") || bUpper.Contains("FBA") || bUpper.Contains("FBQ") ||
                               (bUpper.Contains("FCU") && !bUpper.Contains("PLENUM") && !bUpper.Contains("OCAM") && !bUpper.Contains("SOCKET") && !layerUpper.StartsWith("NTT_ELEC_SOCKET"));
            if (isVrvIndoor)
            {
                double iw = 950.0, id = 950.0, ih = 280.0;
                double icx = bref.Position.X, icy = bref.Position.Y;
                double rot3d = bref.Rotation;
                bool isFloorIdu = bUpper.Contains("FXVQ");
                bool isWallIdu = bUpper.Contains("FXAQ") || bUpper.Contains("FXA20") || bUpper.Contains("FXA40") || bUpper.Contains("-FXA-");
                bool isCassetteOrCeiling = bUpper.Contains("FXFQ") || bUpper.Contains("FXUQ") || bUpper.Contains("FXZQ") || bUpper.Contains("FXZ20") || bUpper.Contains("FXCQ") || bUpper.Contains("FXHQ");
                bool isDuctedIdu = !isFloorIdu && !isWallIdu && !isCassetteOrCeiling;

                double fMinX, fMaxX, fMinY, fMaxY;
                if (DuctDrawingService.TryGetBlockLocalFootprint(tr, bref, out fMinX, out fMaxX, out fMinY, out fMaxY))
                {
                    iw = Math.Max(550.0, Math.Min(2400.0, fMaxX - fMinX));
                    id = Math.Max(450.0, Math.Min(2400.0, fMaxY - fMinY));
                    double cxLoc = 0.5 * (fMinX + fMaxX);
                    double cyLoc = 0.5 * (fMinY + fMaxY);
                    double cosR = Math.Cos(bref.Rotation), sinR = Math.Sin(bref.Rotation);
                    icx = bref.Position.X + cxLoc * cosR - cyLoc * sinR;
                    icy = bref.Position.Y + cxLoc * sinR + cyLoc * cosR;

                    // Tự động phát hiện hướng bích miệng cấp/hồi thật (±X như FXMQ40 vs ±Y như FBA) để 3D luôn quay đúng hướng 100% khớp 2D!
                    if (isDuctedIdu)
                    {
                        double mMinX, wMinX, mMaxX, wMaxX, mMinY, wMinY, mMaxY, wMaxY;
                        bool okMinX = DuctDrawingService.TryDetectExactMouthOnEdge(tr, bref, fMinX, fMaxX, fMinY, fMaxY, true, false, out mMinX, out wMinX);
                        bool okMaxX = DuctDrawingService.TryDetectExactMouthOnEdge(tr, bref, fMinX, fMaxX, fMinY, fMaxY, true, true, out mMaxX, out wMaxX);
                        bool okMinY = DuctDrawingService.TryDetectExactMouthOnEdge(tr, bref, fMinX, fMaxX, fMinY, fMaxY, false, false, out mMinY, out wMinY);
                        bool okMaxY = DuctDrawingService.TryDetectExactMouthOnEdge(tr, bref, fMinX, fMaxX, fMinY, fMaxY, false, true, out mMaxY, out wMaxY);

                        int scoreX = (okMinX ? 1 : 0) + (okMaxX ? 1 : 0);
                        int scoreY = (okMinY ? 1 : 0) + (okMaxY ? 1 : 0);
                        bool mouthsAlongX = (id > iw * 1.08) || (scoreX > scoreY && iw <= id * 1.25);

                        if (mouthsAlongX)
                        {
                            double tmp = iw; iw = id; id = tmp;
                            // Mặc định mặt cấp (-Y cục bộ) xoay về -X (rot - 90°) nếu miệng -X hẹp hơn hoặc bằng +X; ngược lại xoay về +X (rot + 90°)
                            bool supplyIsMinX = !(okMinX && okMaxX && wMaxX < wMinX - 15.0);
                            rot3d = bref.Rotation + (supplyIsMinX ? -Math.PI * 0.5 : Math.PI * 0.5);
                        }
                        else if (okMinY && okMaxY && wMaxY < wMinY - 15.0)
                        {
                            // Mặt cấp nằm phía +Y -> xoay 180° để mặt cấp (-Y cục bộ) hướng lên +Y
                            rot3d = bref.Rotation + Math.PI;
                        }
                    }
                }
                else
                {
                    Extents3d iExt;
                    if (TryGetExtents(bref, out iExt))
                    {
                        iw = Math.Max(550.0, Math.Min(2200.0, iExt.MaxPoint.X - iExt.MinPoint.X));
                        id = Math.Max(550.0, Math.Min(2200.0, iExt.MaxPoint.Y - iExt.MinPoint.Y));
                        icx = 0.5 * (iExt.MinPoint.X + iExt.MaxPoint.X);
                        icy = 0.5 * (iExt.MinPoint.Y + iExt.MaxPoint.Y);
                    }
                }
                if (isFloorIdu) ih = 1750.0;
                else if (isWallIdu) ih = 295.0;
                else if (bUpper.Contains("FXDQ")) ih = 200.0;
                else if (bUpper.Contains("FXSQ") || bUpper.Contains("FBA")) ih = 245.0;
                else if (bUpper.Contains("FXMQ")) ih = 300.0;
                double defElev = isFloorIdu ? 0.0 : (isWallIdu ? 2400.0 : 2800.0);
                double elevMm = (ov != null && ov.HasElevation) ? ov.ElevationMm : defElev;
                string iSub = "Dàn lạnh VRV Giấu trần nối ống gió (LOD400)";
                if (isFloorIdu) iSub = "Dàn lạnh VRV Tủ đứng đặt sàn (FXVQ — LOD400)";
                else if (isWallIdu) iSub = "Dàn lạnh VRV Treo tường (FXA — LOD400)";
                else if (bUpper.Contains("FXFQ") || bUpper.Contains("FXUQ")) iSub = "Dàn lạnh VRV Cassette 4 hướng (FXFQ — LOD400)";
                else if (bUpper.Contains("FXZQ") || bUpper.Contains("FXZ20")) iSub = "Dàn lạnh VRV Cassette 600×600 (FXZQ — LOD400)";
                else if (bUpper.Contains("FXCQ")) iSub = "Dàn lạnh VRV Cassette 2 hướng (FXCQ — LOD400)";
                else if (bUpper.Contains("FXHQ")) iSub = "Dàn lạnh VRV Áp trần (FXHQ — LOD400)";
                seq++;
                Mep3DItem idu = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.HvacDuct,
                    Shape = Mep3DShapeType.Lod300Assembly,
                    LodKind = ElectricalLod300Kind.VrvIndoorUnit,
                    SubType = iSub,
                    LayerName = bref.Layer,
                    BlockName = bName,
                    ColorHex = "#F8FAFC",
                    WidthMm = iw,
                    DepthMm = id,
                    HeightMm = ih,
                    ElevationMm = elevMm,
                    ElevationText = FormatElevationText(elevMm),
                    HasExplicitElevation = (ov != null && ov.HasElevation),
                    IsSteel = true,
                    Center = new Mep3DPoint(icx, icy, elevMm),
                    RotationRad = rot3d
                };
                ComputeItemBounds(idu);
                results.Add(idu);
                return results;
            }

            if (bUpper.Contains("VRV") || bUpper.Contains("RXYQ") || bUpper.Contains("RXUQ") || bUpper.Contains("RXQ") || bUpper.Contains("DAN_NONG") || bUpper.Contains("ODU"))
            {
                double vw = 1240.0, vd = 765.0, vh = 1657.0;
                double vcx = bref.Position.X, vcy = bref.Position.Y;
                Extents3d vExt;
                if (TryGetExtents(bref, out vExt))
                {
                    double ew = vExt.MaxPoint.X - vExt.MinPoint.X;
                    double ed = vExt.MaxPoint.Y - vExt.MinPoint.Y;
                    if (ew >= 800.0 && ew <= 4500.0 && ed >= 600.0 && ed <= 1200.0)
                    {
                        vw = ew; vd = ed;
                        vcx = 0.5 * (vExt.MinPoint.X + vExt.MaxPoint.X);
                        vcy = 0.5 * (vExt.MinPoint.Y + vExt.MaxPoint.Y);
                    }
                }
                Match m3 = Regex.Match(bUpper, @"(\d{3,4})\s*[X×]\s*(\d{3,4})\s*[X×]\s*(\d{3,4})");
                if (m3.Success)
                {
                    double.TryParse(m3.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out vw);
                    double.TryParse(m3.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out vd);
                    double.TryParse(m3.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out vh);
                }
                else if (bUpper.Contains("6HP") || bUpper.Contains("8HP") || bUpper.Contains("10HP"))
                {
                    vw = 930.0; vd = 765.0; vh = 1657.0;
                }
                else if (bUpper.Contains("32HP") || bUpper.Contains("40HP"))
                {
                    vw = 2580.0; vd = 765.0; vh = 1657.0;
                }
                else if (bUpper.Contains("60HP"))
                {
                    vw = 3920.0; vd = 765.0; vh = 1657.0;
                }
                double elevMm = (ov != null && ov.HasElevation) ? ov.ElevationMm : 0.0;
                seq++;
                Mep3DItem vrv = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.HvacDuct,
                    Shape = Mep3DShapeType.Lod300Assembly,
                    LodKind = ElectricalLod300Kind.VrvOutdoorUnit,
                    SubType = "Dàn nóng Daikin VRV (LOD400) — " + bName,
                    LayerName = bref.Layer,
                    BlockName = bName,
                    ColorHex = "#F1F5F9",
                    WidthMm = vw,
                    DepthMm = vd,
                    HeightMm = vh,
                    ElevationMm = elevMm,
                    ElevationText = FormatElevationText(elevMm),
                    HasExplicitElevation = (ov != null && ov.HasElevation),
                    IsSteel = true,
                    Center = new Mep3DPoint(vcx, vcy, elevMm),
                    RotationRad = bref.Rotation
                };
                ComputeItemBounds(vrv);
                results.Add(vrv);
                return results;
            }

            if (layerUpper.Contains("MEP_HVAC_THIET_BI") || layerUpper.Contains("MEP_HVAC_MIENG_GIO") ||
                bUpper.Contains("FCU") || bUpper.Contains("DAN_LANH") || bUpper.Contains("MIENG_GIO") || bUpper.Contains("DIFFUSER"))
            {
                Extents3d ext;
                if (TryGetExtents(bref, out ext))
                {
                    double elevMm = (ov != null && ov.HasElevation) ? ov.ElevationMm : settings.DefaultDuctElevMm;
                    bool isDiff = layerUpper.Contains("MIENG_GIO") || bUpper.Contains("MIENG_GIO") || bUpper.Contains("DIFFUSER");
                    double bw = Math.Max(150.0, ext.MaxPoint.X - ext.MinPoint.X);
                    double bd = Math.Max(150.0, ext.MaxPoint.Y - ext.MinPoint.Y);
                    double bh = isDiff ? 80.0 : 280.0;
                    double z = isDiff ? Math.Max(2600.0, elevMm - 250.0) : elevMm;

                    string eqHvacSys = DetectHvacSystemCode(null, bref.Layer, bName);
                    seq++;
                    Mep3DItem eq = new Mep3DItem
                    {
                        Id = "M3D_" + seq,
                        EntityHandle = bref.Handle.ToString(),
                        System = Mep3DSystem.HvacDuct,
                        Shape = Mep3DShapeType.RectBox,
                        SubType = isDiff ? "Miệng gió ĐHKK" : "Thiết bị ĐHKK (FCU/AC)",
                        LayerName = bref.Layer,
                        BlockName = bName,
                        ColorHex = GetHvacSystemColorHex(eqHvacSys),
                        HvacSystemCode = eqHvacSys,
                        WidthMm = bw,
                        DiameterMm = bd,
                        HeightMm = bh,
                        ElevationMm = z,
                        ElevationText = FormatElevationText(z),
                        HasExplicitElevation = (ov != null && ov.HasElevation),
                        Center = new Mep3DPoint(0.5 * (ext.MinPoint.X + ext.MaxPoint.X), 0.5 * (ext.MinPoint.Y + ext.MaxPoint.Y), z)
                    };
                    ComputeItemBounds(eq);
                    results.Add(eq);
                }
                return results;
            }

            // --- 4. ĐẦU PHUN SPRINKLER / TỦ CHỮA CHÁY (PCCC) ---
            if (layerUpper.Contains("PCCC_SPRINKLER") || layerUpper.Contains("PCCC_THIET_BI") || bUpper.Contains("SPRINKLER"))
            {
                double elevMm = (ov != null && ov.HasElevation) ? ov.ElevationMm : settings.DefaultFireElevMm;
                bool isSpk = layerUpper.Contains("SPRINKLER") || bUpper.Contains("SPRINKLER");
                seq++;
                Mep3DItem spk = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.FireProtection,
                    Shape = isSpk ? Mep3DShapeType.Cylinder : Mep3DShapeType.RectBox,
                    SubType = isSpk ? "Đầu phun Sprinkler" : "Thiết bị PCCC",
                    LayerName = bref.Layer,
                    BlockName = bName,
                    ColorHex = "#EF4444",
                    DiameterMm = isSpk ? 70.0 : 400.0,
                    WidthMm = isSpk ? 70.0 : 600.0,
                    HeightMm = isSpk ? 110.0 : 900.0,
                    ElevationMm = isSpk ? (elevMm - 110.0) : 1100.0,
                    ElevationText = FormatElevationText(isSpk ? elevMm : 1100.0),
                    HasExplicitElevation = (ov != null && ov.HasElevation),
                    Center = new Mep3DPoint(bref.Position.X, bref.Position.Y, isSpk ? (elevMm - 110.0) : 1100.0)
                };
                ComputeItemBounds(spk);
                results.Add(spk);
                return results;
            }

            return results;
        }

        private static Mep3DItem TryExtractCurveEntity(Curve cv, Mep3DSceneSettings settings, List<TextHint> textHints, Mep3DOverride ov, ref int seq)
        {
            string layerUpper = (cv.Layer ?? "").ToUpperInvariant();

            // Bỏ qua vòng bán kính bảo vệ PCCC, bảng tính & đường tim định tâm TMC (vì đã có Block TMC chính!)
            if (layerUpper.Contains("BAN_KINH") || layerUpper.Contains("COVERAGE") || layerUpper.Contains("BANG_TINH") ||
                layerUpper.Contains("TEXT") || layerUpper.Contains("TMC_TAM") || layerUpper.Contains("TMC_TIM") ||
                layerUpper.Contains("CENTERLINE") || layerUpper.Contains("GIA_DO"))
                return null;

            // Kiểm tra XData TMC hoặc Conduit trên đường Curve
            CableTrayParams tmcP = null;
            bool hasTmc = CableTrayService.TryReadTmcXData(cv, out tmcP);

            int cKind, cDiam;
            string cElevText, cMatTag;
            bool hasCdt = TryReadConduitXData(cv, out cKind, out cDiam, out cElevText, out cMatTag);
            PlumbingPipeXDataInfo ctnXData = null;
            bool hasCtnXData = PlumbingService.TryReadPipeXData(cv, out ctnXData);

            Mep3DSystem sys;
            Mep3DShapeType shape = Mep3DShapeType.RoundPipe;
            string subType = "";
            string colorHex = "";
            double widthMm = 0.0, heightMm = 0.0, diamMm = 0.0, elevMm = 3000.0;
            bool hasEl = false;
            bool isLadder = false, isTray = false, isFlex = false;

            if (hasTmc || layerUpper.Contains("TMC") || layerUpper.Contains("CABLE_TRAY") || layerUpper.Contains("THANG_MANG"))
            {
                sys = Mep3DSystem.CableTray;
                shape = Mep3DShapeType.RectChannel;
                widthMm = (hasTmc && tmcP != null && tmcP.WidthMm > 10.0) ? tmcP.WidthMm : 300.0;
                heightMm = (hasTmc && tmcP != null && tmcP.HeightMm > 10.0) ? tmcP.HeightMm : 100.0;
                isLadder = hasTmc && tmcP != null && tmcP.Type == CableTrayType.Ladder;
                isTray = hasTmc && tmcP != null && tmcP.Type == CableTrayType.Tray;
                subType = isLadder ? "Thang cáp (Ladder)" : (isTray ? "Khay cáp (Tray)" : "Máng cáp (Trunking)");
                colorHex = isLadder ? "#00E5FF" : (isTray ? "#2DD4BF" : "#38BDF8");
                elevMm = settings.DefaultTmcElevMm;
                if (hasTmc && tmcP != null && TryParseElevationMm(tmcP.ElevationText, out elevMm)) hasEl = true;
            }
            else if (hasCdt || layerUpper.Contains("MEP_ELEC_CONDUIT") || layerUpper.Contains("MEP_ELEC_FLEX") || layerUpper.Contains("MEP_ELEC_STEEL"))
            {
                sys = Mep3DSystem.ElectricalConduit;
                shape = Mep3DShapeType.RoundPipe;
                diamMm = hasCdt ? Math.Max(16.0, cDiam) : 20.0;
                isFlex = (hasCdt && cKind == 1) || layerUpper.Contains("FLEX") || layerUpper.Contains("FMC");
                bool isImc = (cMatTag == "IMC");
                bool isEmt = (cMatTag == "EMT") || layerUpper.Contains("STEEL");
                subType = isImc ? (isFlex ? "Ruột gà thép FMC" : "Ống thép IMC") :
                          isEmt ? (isFlex ? "Ruột gà thép FMC" : "Ống thép EMT") :
                          (isFlex ? "Ống ruột gà uPVC" : "Ống cứng uPVC");
                colorHex = isImc ? "#3B82F6" :
                           isEmt ? (isFlex ? "#2DD4BF" : "#22D3EE") :
                           (isFlex ? "#FACC15" : "#FF9100");
                elevMm = settings.DefaultConduitElevMm;
                if (hasCdt && TryParseElevationMm(cElevText, out elevMm)) hasEl = true;
            }
            else if (layerUpper.Contains("MEP_HVAC_DUONG_TIM") || layerUpper.Contains("MEP_HVAC_ONG_GIO") ||
                     layerUpper.Contains("MEP_HVAC_ONG_CAP") || layerUpper.Contains("MEP_HVAC_ONG_HOI") ||
                     layerUpper.Contains("MEP_HVAC_ONG_TUOI") || layerUpper.Contains("MEP_HVAC_ONG_THAI") ||
                     layerUpper.Contains("M-HVAC-SA") || layerUpper.Contains("M-HVAC-RA") ||
                     layerUpper.Contains("M-HVAC-FA") || layerUpper.Contains("M-HVAC-EA") ||
                     layerUpper.Contains("M-HVAC-SEA") ||
                     layerUpper.Contains("DUCT") || layerUpper.Contains("ONG_GIO"))
            {
                sys = Mep3DSystem.HvacDuct;
                shape = Mep3DShapeType.RectBox;
                widthMm = 400.0;
                heightMm = 250.0;
                elevMm = settings.DefaultDuctElevMm;
                string cSys = DetectHvacSystemCode(null, cv.Layer, null);
                colorHex = GetHvacSystemColorHex(cSys);
                if (cSys == "RA") subType = "Ống gió hồi (RAD)";
                else if (cSys == "FA") subType = "Ống gió tươi (FAD)";
                else if (cSys == "EA") subType = "Ống gió thải (EAD)";
                else if (cSys == "SEA") subType = "Ống gió hút khói (SEAD)";
                else subType = "Ống gió cấp (SAD)";
            }
            else if (layerUpper.Contains("MEP_HVAC_ONG_DONG") || layerUpper.Contains("MEP_HVAC_ONG_NUOC_NGUNG") ||
                     layerUpper.Contains("VRV") || layerUpper.Contains("GAS_PIPE") || layerUpper.Contains("CONDENSATE"))
            {
                sys = Mep3DSystem.HvacPipe;
                shape = Mep3DShapeType.RoundPipe;
                bool isDrain = layerUpper.Contains("NUOC_NGUNG") || layerUpper.Contains("CONDENSATE");
                diamMm = isDrain ? 32.0 : 22.0;
                subType = isDrain ? "Ống nước ngưng ĐHKK" : "Ống đồng Gas/Lỏng VRV";
                colorHex = isDrain ? "#60A5FA" : "#F59E0B";
                elevMm = isDrain ? (settings.DefaultHvacPipeElevMm - 100.0) : settings.DefaultHvacPipeElevMm;
            }
            else if (layerUpper.Contains("PCCC_DUONG_ONG") || layerUpper.Contains("MEP_PCCC") ||
                     (layerUpper.Contains("PCCC") && !layerUpper.Contains("TEXT")) || layerUpper.Contains("FIRE_PIPE"))
            {
                sys = Mep3DSystem.FireProtection;
                shape = Mep3DShapeType.RoundPipe;
                diamMm = 65.0;
                subType = "Ống chữa cháy PCCC";
                colorHex = "#FF3B30";
                elevMm = settings.DefaultFireElevMm;
            }
            else if (hasCtnXData && ctnXData != null)
            {
                sys = PlumbingService.IsPprSystem(ctnXData.SystemType)
                    ? Mep3DSystem.PlumbingSupply : Mep3DSystem.PlumbingDrain;
                shape = Mep3DShapeType.RoundPipe;
                PlumbingPipeMaterial ctnMat = PlumbingService.ParseMaterialFromString(ctnXData.Material, ctnXData.SystemType);
                diamMm = PlumbingService.GetPipeOuterDiameterMm(ctnMat, ctnXData.DiameterMm);
                subType = PlumbingService.GetPipeSystemNameVi(ctnXData.SystemType) + " " + ctnXData.Material;
                colorHex = ctnMat == PlumbingPipeMaterial.HDPE ? "#1E293B"
                    : (ctnMat == PlumbingPipeMaterial.GI ? "#94A3B8"
                    : (ctnMat == PlumbingPipeMaterial.Inox304 ? "#E2E8F0"
                    : PlumbingService.GetPipeSystemColorHex(ctnXData.SystemType)));
                elevMm = ctnXData.ElStartMm;
                hasEl = true;
            }
            else if (layerUpper.Contains("MEP_CTN_CW") || layerUpper.Contains("MEP_CTN_CAP_NUOC") || layerUpper.Contains("CAP_NUOC") || layerUpper.Contains("WATER_SUP"))
            {
                sys = Mep3DSystem.PlumbingSupply;
                shape = Mep3DShapeType.RoundPipe;
                diamMm = 32.0;
                subType = "Ống cấp nước lạnh (CW)";
                colorHex = "#2563EB";
                elevMm = settings.DefaultPlumbSupplyElevMm;
            }
            else if (layerUpper.Contains("MEP_CTN_HW"))
            {
                sys = Mep3DSystem.PlumbingSupply;
                shape = Mep3DShapeType.RoundPipe;
                diamMm = 32.0;
                subType = "Ống cấp nước nóng (HW)";
                colorHex = "#EF4444";
                elevMm = settings.DefaultPlumbSupplyElevMm;
            }
            else if (layerUpper.Contains("MEP_CTN_SP"))
            {
                sys = Mep3DSystem.PlumbingDrain;
                shape = Mep3DShapeType.RoundPipe;
                diamMm = 110.0;
                subType = "Ống thoát phân (SP)";
                colorHex = "#FF9100";
                elevMm = settings.DefaultPlumbDrainElevMm;
            }
            else if (layerUpper.Contains("MEP_CTN_RW"))
            {
                sys = Mep3DSystem.PlumbingDrain;
                shape = Mep3DShapeType.RoundPipe;
                diamMm = 90.0;
                subType = "Ống thoát mưa (RW)";
                colorHex = "#D946EF";
                elevMm = settings.DefaultPlumbDrainElevMm;
            }
            else if (layerUpper.Contains("MEP_CTN_VP"))
            {
                sys = Mep3DSystem.PlumbingDrain;
                shape = Mep3DShapeType.RoundPipe;
                diamMm = 60.0;
                subType = "Ống thông hơi (VP)";
                colorHex = "#00E5FF";
                elevMm = settings.DefaultPlumbDrainElevMm;
            }
            else if (layerUpper.Contains("MEP_CTN_WP") || layerUpper.Contains("MEP_CTN_THOAT_NUOC") || layerUpper.Contains("THOAT_NUOC") || layerUpper.Contains("DRAIN"))
            {
                sys = Mep3DSystem.PlumbingDrain;
                shape = Mep3DShapeType.RoundPipe;
                diamMm = 90.0;
                subType = "Ống thoát nước thải (WP)";
                colorHex = "#10B981";
                elevMm = settings.DefaultPlumbDrainElevMm;
            }
            else
            {
                return null;
            }

            // Áp dụng Override cao độ (nếu kỹ sư đã gán) hoặc Z thực của Curve nếu vẽ 3D sẵn
            if (ov != null && ov.HasElevation)
            {
                elevMm = ov.ElevationMm;
                hasEl = true;
            }
            else if (!hasEl)
            {
                double curveZ = GetCurveElevationZ(cv);
                if (Math.Abs(curveZ) > 50.0)
                {
                    elevMm = curveZ;
                    hasEl = true;
                }
            }

            // Trích xuất tập điểm tim mượt (hỗ trợ Bulge cung tròn của Polyline & Arc + nội suy độ dốc/trục đứng 3D thật từ NTT_CTN_PIPE)
            List<Mep3DPoint> pts;
            if (hasCtnXData && ctnXData != null && ctnXData.IsRiser && cv is Circle)
            {
                Circle rc = (Circle)cv;
                pts = new List<Mep3DPoint>
                {
                    new Mep3DPoint(rc.Center.X, rc.Center.Y, ctnXData.ElStartMm),
                    new Mep3DPoint(rc.Center.X, rc.Center.Y, ctnXData.ElEndMm)
                };
            }
            else
            {
                pts = SampleCurvePoints(cv, elevMm);
                if (hasCtnXData && ctnXData != null && pts != null && pts.Count >= 2 && Math.Abs(ctnXData.ElEndMm - ctnXData.ElStartMm) > 0.5)
                {
                    double totL = ComputePathLength(pts);
                    double cum = 0.0;
                    pts[0].Z = ctnXData.ElStartMm;
                    for (int k = 1; k < pts.Count; k++)
                    {
                        double dx = pts[k].X - pts[k - 1].X;
                        double dy = pts[k].Y - pts[k - 1].Y;
                        cum += Math.Sqrt(dx * dx + dy * dy);
                        double frac = totL > 1.0 ? (cum / totL) : 1.0;
                        pts[k].Z = ctnXData.ElStartMm + (ctnXData.ElEndMm - ctnXData.ElStartMm) * frac;
                    }
                }
            }
            if (pts == null || pts.Count < 2) return null;

            double lenMm = ComputePathLength(pts);
            if (lenMm < 15.0) return null;

            // Tra cứu nhãn kích thước WxH / DN / EL gần nhất cho Ống gió, PCCC, CTN
            if (sys == Mep3DSystem.HvacDuct || sys == Mep3DSystem.FireProtection ||
                sys == Mep3DSystem.PlumbingSupply || sys == Mep3DSystem.PlumbingDrain)
            {
                Mep3DPoint midPt = pts[pts.Count / 2];
                TextHint nearest = FindNearestTextHint(textHints, midPt.X, midPt.Y, 1800.0);
                if (nearest != null)
                {
                    if (sys == Mep3DSystem.HvacDuct && nearest.WidthMm > 50.0 && nearest.HeightMm > 50.0)
                    {
                        widthMm = nearest.WidthMm;
                        heightMm = nearest.HeightMm;
                    }
                    else if (shape == Mep3DShapeType.RoundPipe && nearest.DiameterMm > 10.0)
                    {
                        diamMm = nearest.DiameterMm;
                    }
                    if (!hasEl && nearest.HasElevation)
                    {
                        elevMm = nearest.ElevationMm;
                        hasEl = true;
                        for (int k = 0; k < pts.Count; k++) pts[k].Z = elevMm;
                    }
                }
            }

            // Chống đường ống gió biên 2 nét bị vẽ dày quá mức nếu người dùng có cả đường tim
            if (sys == Mep3DSystem.HvacDuct && !layerUpper.Contains("TIM") && lenMm < 120.0)
                return null;

            // Bỏ qua mũi tên chỉ chiều chảy 2D (LWPOLYLINE 3 đỉnh hình chữ V ngắn) & nét trên lớp TEXT/ANNO/ARROW khỏi mô hình 3D ống CTN!
            if (sys == Mep3DSystem.PlumbingSupply || sys == Mep3DSystem.PlumbingDrain)
            {
                if (layerUpper.Contains("TEXT") || layerUpper.Contains("ANNO") || layerUpper.Contains("ARROW") || layerUpper.Contains("GHI_CHU"))
                    return null;
                if (!hasCtnXData && cv is Polyline)
                {
                    Polyline plArrow = (Polyline)cv;
                    if (plArrow.NumberOfVertices == 3 && lenMm < 260.0)
                        return null;
                }
            }

            seq++;
            Mep3DItem item = new Mep3DItem
            {
                Id = "M3D_" + seq,
                EntityHandle = cv.Handle.ToString(),
                System = sys,
                Shape = shape,
                SubType = subType,
                LayerName = cv.Layer,
                ColorHex = colorHex,
                HvacSystemCode = (sys == Mep3DSystem.HvacDuct) ? DetectHvacSystemCode(null, cv.Layer, null) : null,
                WidthMm = shape == Mep3DShapeType.RoundPipe ? diamMm : widthMm,
                HeightMm = shape == Mep3DShapeType.RoundPipe ? diamMm : heightMm,
                DiameterMm = diamMm,
                ElevationMm = elevMm,
                ElevationText = FormatElevationText(elevMm),
                HasExplicitElevation = hasEl,
                IsLadder = isLadder,
                IsTrayPerforated = isTray,
                IsFlexible = isFlex,
                PathPoints = pts,
                LengthMm = lenMm
            };
            ComputeItemBounds(item);
            return item;
        }

        private static List<Mep3DPoint> ExtractCenterlineFromConduitBlock(Transaction tr, BlockReference bref, double elevMm)
        {
            try
            {
                BlockTableRecord btr = tr.GetObject(bref.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                if (btr == null) return null;

                Matrix3d xform = bref.BlockTransform;
                Polyline bestPl = null;
                Polyline originCenterPl = null;
                double bestOriginDist = double.MaxValue;
                List<Polyline> allPls = new List<Polyline>();

                foreach (ObjectId oid in btr)
                {
                    if (!oid.IsValid || oid.IsErased) continue;
                    Polyline pl = tr.GetObject(oid, OpenMode.ForRead, false) as Polyline;
                    if (pl == null || pl.NumberOfVertices < 2) continue;
                    allPls.Add(pl);

                    // Ưu tiên 1: Nét tim đích danh có gắn XData "|CENTER|" từ ConduitService
                    try
                    {
                        ResultBuffer rb = pl.GetXDataForApplication(RegAppConduit);
                        if (rb != null)
                        {
                            using (rb)
                            {
                                foreach (TypedValue tv in rb.AsArray())
                                {
                                    if (tv.Value != null && tv.Value.ToString().Contains("|CENTER|"))
                                    {
                                        bestPl = pl;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                    if (bestPl != null) break;

                    // Ưu tiên 2: Polyline trên layer tim (TAM/CENTER) xuất phát sát tâm local (0,0) nhất
                    string plLay = (pl.Layer ?? "").ToUpperInvariant();
                    if (plLay.Contains("TAM") || plLay.Contains("CENTER"))
                    {
                        double d0 = pl.GetPoint3dAt(0).DistanceTo(Point3d.Origin);
                        if (d0 < bestOriginDist)
                        {
                            bestOriginDist = d0;
                            originCenterPl = pl;
                        }
                    }
                }

                if (bestPl == null) bestPl = originCenterPl;
                if (bestPl == null && allPls.Count > 0)
                {
                    allPls.Sort(delegate (Polyline p1, Polyline p2) { return p1.Length.CompareTo(p2.Length); });
                    bestPl = allPls[allPls.Count / 2];
                }
                if (bestPl == null || bestPl.Length < 10.0) return null;

                List<Mep3DPoint> pts = new List<Mep3DPoint>();
                int n = bestPl.NumberOfVertices;
                for (int i = 0; i < n; i++)
                {
                    Point3d p = bestPl.GetPoint3dAt(i).TransformBy(xform);
                    pts.Add(new Mep3DPoint(p.X, p.Y, elevMm));

                    if (i < n - 1)
                    {
                        double bulge = bestPl.GetBulgeAt(i);
                        if (Math.Abs(bulge) > 1e-4)
                        {
                            CircularArc2d arc2d = bestPl.GetArcSegment2dAt(i);
                            if (arc2d != null)
                            {
                                Point2d[] samples = arc2d.GetSamplePoints(6);
                                for (int s = 1; s < samples.Length - 1; s++)
                                {
                                    Point3d sp = new Point3d(samples[s].X, samples[s].Y, 0.0).TransformBy(xform);
                                    pts.Add(new Mep3DPoint(sp.X, sp.Y, elevMm));
                                }
                            }
                        }
                    }
                }
                return pts;
            }
            catch { return null; }
        }

        private static List<Mep3DPoint> SampleCurvePoints(Curve cv, double elevMm)
        {
            List<Mep3DPoint> pts = new List<Mep3DPoint>();
            try
            {
                Polyline pl = cv as Polyline;
                if (pl != null)
                {
                    int n = pl.NumberOfVertices;
                    if (n < 2) return pts;
                    int segCount = pl.Closed ? n : n - 1;
                    for (int i = 0; i < n; i++)
                    {
                        Point3d p = pl.GetPoint3dAt(i);
                        pts.Add(new Mep3DPoint(p.X, p.Y, elevMm));
                        if (i < segCount)
                        {
                            double bulge = pl.GetBulgeAt(i);
                            if (Math.Abs(bulge) > 1e-4)
                            {
                                CircularArc2d arc2d = pl.GetArcSegment2dAt(i);
                                if (arc2d != null)
                                {
                                    Point2d[] samples = arc2d.GetSamplePoints(6);
                                    for (int s = 1; s < samples.Length - 1; s++)
                                    {
                                        pts.Add(new Mep3DPoint(samples[s].X, samples[s].Y, elevMm));
                                    }
                                }
                            }
                        }
                    }
                    if (pl.Closed && pts.Count > 0)
                    {
                        pts.Add(new Mep3DPoint(pts[0].X, pts[0].Y, elevMm));
                    }
                    return pts;
                }

                Line ln = cv as Line;
                if (ln != null)
                {
                    pts.Add(new Mep3DPoint(ln.StartPoint.X, ln.StartPoint.Y, elevMm));
                    pts.Add(new Mep3DPoint(ln.EndPoint.X, ln.EndPoint.Y, elevMm));
                    return pts;
                }

                Arc arc = cv as Arc;
                if (arc != null)
                {
                    double sp = arc.StartParam;
                    double ep = arc.EndParam;
                    int steps = 8;
                    for (int i = 0; i <= steps; i++)
                    {
                        double prm = sp + (ep - sp) * i / steps;
                        Point3d p = arc.GetPointAtParameter(prm);
                        pts.Add(new Mep3DPoint(p.X, p.Y, elevMm));
                    }
                    return pts;
                }
            }
            catch { }
            return pts;
        }

        private static ElectricalLod300Kind ClassifyConduitAccessoryLod300(string bUpper)
        {
            if (bUpper.Contains("CONDUITBODY"))
            {
                if (bUpper.Contains("_LB_") || bUpper.EndsWith("_LB")) return ElectricalLod300Kind.ConduitBodyLB;
                if (bUpper.Contains("_LL_") || bUpper.EndsWith("_LL")) return ElectricalLod300Kind.ConduitBodyLL;
                if (bUpper.Contains("_LR_") || bUpper.EndsWith("_LR")) return ElectricalLod300Kind.ConduitBodyLR;
                if (bUpper.Contains("_T_") || bUpper.EndsWith("_T")) return ElectricalLod300Kind.ConduitBodyT;
                return ElectricalLod300Kind.ConduitBodyC;
            }
            if (bUpper.Contains("BOXCHIANGA") || bUpper.Contains("BOXTRON") || bUpper.Contains("V240") ||
                bUpper.Contains("NAPBOX") || bUpper.StartsWith("NTT-BOX-") || bUpper.StartsWith("NTT-HOPCHIADIEN"))
            {
                if (bUpper.Contains("_1_") || bUpper.Contains("1NGA")) return ElectricalLod300Kind.RoundBox1;
                if (bUpper.Contains("_2L_") || bUpper.Contains("2NGAVUONG")) return ElectricalLod300Kind.RoundBox2L;
                if (bUpper.Contains("_2_") || bUpper.Contains("2NGATHANG")) return ElectricalLod300Kind.RoundBox2;
                if (bUpper.Contains("_3_") || bUpper.Contains("3NGA")) return ElectricalLod300Kind.RoundBox3;
                return ElectricalLod300Kind.RoundBox4;
            }
            if (bUpper.Contains("DAUNOIREN") || bUpper.Contains("DAUNOIRUOTGA") ||
                bUpper.Contains("DAUNOIHOP") || bUpper.Contains("DAURANG") || bUpper.Contains("CONNECTOR"))
                return ElectricalLod300Kind.BoxConnector;
            if (bUpper.Contains("MANGSONG") || bUpper.Contains("KHOPNOI") ||
                bUpper.Contains("NOICUNGRUOTGA") || bUpper.Contains("NOIFMC") || bUpper.Contains("NOIGIAM"))
                return ElectricalLod300Kind.Coupling;
            if (bUpper.Contains("KEPSKI") || bUpper.Contains("SKI"))
                return ElectricalLod300Kind.ClampSki;
            if (bUpper.Contains("KEPTIEPDIA") || bUpper.Contains("TIEPDIA"))
                return ElectricalLod300Kind.ClampGround;
            if (bUpper.Contains("KEPOMEGA") || bUpper.Contains("OMEGA"))
                return ElectricalLod300Kind.ClampOmega;
            if (bUpper.Contains("KEPC") || bUpper.Contains("KEP_"))
                return ElectricalLod300Kind.ClampC;
            if (bUpper.Contains("CODUC") || bUpper.Contains("CO90"))
                return ElectricalLod300Kind.Elbow90;
            if (bUpper.Contains("TEDUC") || bUpper.Contains("_TE_"))
                return ElectricalLod300Kind.TeeFitting;
            if (bUpper.Contains("BOXVUONG") || bUpper.Contains("HOPVUONG") || bUpper.Contains("HOPNOI") ||
                bUpper.Contains("BOXKEODAY") || bUpper.Contains("PULLBOX") || bUpper.Contains("DEAM"))
                return ElectricalLod300Kind.PullBox;
            return ElectricalLod300Kind.None;
        }

        private static string GetConduitAccessoryDisplayName(ElectricalLod300Kind k, bool isSteel)
        {
            string mat = isSteel ? "thép NQT" : "uPVC";
            switch (k)
            {
                case ElectricalLod300Kind.RoundBox1: return "Hộp chia 1 ngả " + mat;
                case ElectricalLod300Kind.RoundBox2: return "Hộp chia 2 ngả thẳng " + mat;
                case ElectricalLod300Kind.RoundBox2L: return "Hộp chia 2 ngả vuông " + mat;
                case ElectricalLod300Kind.RoundBox3: return "Hộp chia 3 ngả " + mat;
                case ElectricalLod300Kind.RoundBox4: return "Hộp chia 4 ngả " + mat;
                case ElectricalLod300Kind.ConduitBodyLB: return "Conduit Body LB (NQT)";
                case ElectricalLod300Kind.ConduitBodyLL: return "Conduit Body LL (NQT)";
                case ElectricalLod300Kind.ConduitBodyLR: return "Conduit Body LR (NQT)";
                case ElectricalLod300Kind.ConduitBodyT: return "Conduit Body T (NQT)";
                case ElectricalLod300Kind.ConduitBodyC: return "Conduit Body C (NQT)";
                case ElectricalLod300Kind.BoxConnector: return isSteel ? "Đầu nối hộp Locknut + Bushing xanh" : "Đầu răng nối TMC";
                case ElectricalLod300Kind.Coupling: return isSteel ? "Khớp nối ống thép" : "Măng sông nối ống uPVC";
                case ElectricalLod300Kind.ClampC: return "Kẹp chữ C đế vít " + mat;
                case ElectricalLod300Kind.ClampOmega: return "Kẹp Omega 2 tai " + mat;
                case ElectricalLod300Kind.ClampSki: return "Kẹp treo SKI ống thép";
                case ElectricalLod300Kind.ClampGround: return "Kẹp tiếp địa đồng PE";
                case ElectricalLod300Kind.Elbow90: return isSteel ? "Co đúc 90° có nắp NQT" : "Co 90° uPVC";
                case ElectricalLod300Kind.TeeFitting: return isSteel ? "Tê đúc có nắp NQT" : "Tê rẽ nhánh uPVC";
                case ElectricalLod300Kind.PullBox: return "Hộp kéo dây / Đế âm " + mat;
                default: return "Phụ kiện ống " + mat;
            }
        }

        private static Mep3DItem TryExtractElectricalEquipmentBlock(BlockReference bref, string bName, string bUpper, string layerUpper,
            Mep3DSceneSettings settings, Mep3DOverride ov, ref int seq)
        {
            // 0. HỆ SOLAR HYBRID 2D + 3D LOD 450 (NTT-3D-SOLAR-*)
            if (bUpper.StartsWith("NTT-3D-SOLAR-"))
            {
                SolarBlockSpec spec = null;
                List<SolarBlockSpec> cat = SolarBlockLibraryService.GetCatalog();
                for (int si = 0; si < cat.Count; si++)
                {
                    if (string.Equals(cat[si].Name, bName, StringComparison.OrdinalIgnoreCase))
                    {
                        spec = cat[si];
                        break;
                    }
                }
                double sw = (spec != null ? spec.W : 1134.0) * Math.Abs(bref.ScaleFactors.X);
                double sd = (spec != null ? spec.D : 2278.0) * Math.Abs(bref.ScaleFactors.Y);
                double sh = (spec != null ? spec.H : 35.0) * Math.Abs(bref.ScaleFactors.Z);
                double defaultZ = (bUpper.Contains("-INV-") || bUpper.Contains("-COMBINER-") || bUpper.Contains("-BESS-WALL-") || bUpper.Contains("-ISOLATOR-")) ? 1400.0 : bref.Position.Z;
                double elevMm = (ov != null && ov.HasElevation) ? ov.ElevationMm : defaultZ;
                string colHex = bUpper.Contains("-PV-") ? "#122C5C"
                    : (bUpper.Contains("-INV-") ? "#F59E0B"
                    : (bUpper.Contains("-BESS-") ? "#10B981" : "#94A3B8"));
                seq++;
                return new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.ElectricalEquipment,
                    Shape = Mep3DShapeType.RectBox,
                    SubType = spec != null ? ("Solar LOD 450 — " + spec.Label) : ("Solar LOD 450 — " + bName),
                    LayerName = bref.Layer,
                    BlockName = bName,
                    ColorHex = colHex,
                    Center = new Mep3DPoint { X = bref.Position.X, Y = bref.Position.Y, Z = elevMm },
                    WidthMm = sw,
                    DepthMm = sd,
                    HeightMm = sh,
                    ElevationMm = elevMm,
                    RotationRad = bref.Rotation
                };
            }

            double ceilMm = settings != null ? settings.CeilingHeightMm : 3600.0;
            double lightZ = Math.Min(3000.0, Math.Max(2400.0, ceilMm - 50.0));

            // 1. TỦ ĐIỆN (NTT-Tudien-MSB / ATS / MCC / CAP / SDB / DBT / DB / CP / LP / DBCH / Module)
            if (bUpper.Contains("TUDIEN") || bUpper.StartsWith("TU_DIEN") || bUpper.Contains("PANEL_BOARD"))
            {
                double pw = 600.0, pd = 250.0, ph = 800.0;
                double cx = bref.Position.X, cy = bref.Position.Y;
                bool gotBodyBounds = false;
                try
                {
                    Transaction trTop = bref.Database != null ? bref.Database.TransactionManager.TopTransaction : null;
                    if (trTop != null && !bref.BlockTableRecord.IsNull && bref.BlockTableRecord.IsValid)
                    {
                        BlockTableRecord btrDef = trTop.GetObject(bref.BlockTableRecord, OpenMode.ForRead, false) as BlockTableRecord;
                        if (btrDef != null)
                        {
                            double minX = double.MaxValue, maxX = double.MinValue;
                            double minY = double.MaxValue, maxY = double.MinValue;
                            foreach (ObjectId eid in btrDef)
                            {
                                if (eid.IsNull || eid.IsErased) continue;
                                Entity sub = trTop.GetObject(eid, OpenMode.ForRead, false) as Entity;
                                if (sub == null || !sub.Visible) continue;
                                // Bỏ qua toàn bộ chữ/nhãn (DB, MSB, ATTDEF, MTEXT...) để tâm 3D khớp 0.00mm với thân hộp tủ trên 2D CAD!
                                if (sub is DBText || sub is MText || sub is AttributeDefinition || sub is Dimension) continue;
                                try
                                {
                                    Extents3d se = sub.GeometricExtents;
                                    if (se.MinPoint.X < minX) minX = se.MinPoint.X;
                                    if (se.MaxPoint.X > maxX) maxX = se.MaxPoint.X;
                                    if (se.MinPoint.Y < minY) minY = se.MinPoint.Y;
                                    if (se.MaxPoint.Y > maxY) maxY = se.MaxPoint.Y;
                                    gotBodyBounds = true;
                                }
                                catch { }
                            }
                            if (gotBodyBounds && maxX > minX + 10.0 && maxY > minY + 10.0)
                            {
                                Point3d localC = new Point3d(0.5 * (minX + maxX), 0.5 * (minY + maxY), 0.0);
                                Point3d wcsC = localC.TransformBy(bref.BlockTransform);
                                cx = wcsC.X;
                                cy = wcsC.Y;
                                pw = Math.Max(200.0, (maxX - minX) * Math.Abs(bref.ScaleFactors.X));
                                pd = Math.Max(100.0, (maxY - minY) * Math.Abs(bref.ScaleFactors.Y));
                            }
                            else
                            {
                                gotBodyBounds = false;
                            }
                        }
                    }
                }
                catch { gotBodyBounds = false; }

                if (!gotBodyBounds)
                {
                    Extents3d ext;
                    if (TryGetExtents(bref, out ext))
                    {
                        pw = Math.Max(300.0, ext.MaxPoint.X - ext.MinPoint.X);
                        pd = Math.Max(120.0, ext.MaxPoint.Y - ext.MinPoint.Y);
                        cx = 0.5 * (ext.MinPoint.X + ext.MaxPoint.X);
                        cy = 0.5 * (ext.MinPoint.Y + ext.MaxPoint.Y);
                    }
                }
                Match m3 = Regex.Match(bUpper, @"(\d{3,4})X(\d{2,4})X(\d{3,4})");
                if (m3.Success)
                {
                    double.TryParse(m3.Groups[1].Value, out pw);
                    double.TryParse(m3.Groups[2].Value, out pd);
                    double.TryParse(m3.Groups[3].Value, out ph);
                }
                else if (bUpper.Contains("MSB") || bUpper.Contains("ATS") || bUpper.Contains("MCC") || bUpper.Contains("CAP"))
                {
                    ph = 2000.0;
                }
                else if (bUpper.Contains("SDB")) ph = 1800.0;
                else if (bUpper.Contains("DBT")) ph = 1200.0;

                bool isFloor = ph >= 1400.0;
                double elevMm = (ov != null && ov.HasElevation) ? ov.ElevationMm : (isFloor ? 0.0 : 1400.0);

                string pSubType = isFloor ? ("Tủ điện đứng sàn " + bName) : ("Tủ điện treo tường " + bName);
                string pColHex = "#CBD5E1";
                if (bUpper.Contains("-MBA-")) { pSubType = "Máy biến áp (MBA)"; pColHex = "#64748B"; }
                else if (bUpper.Contains("-RMU-")) { pSubType = "Tủ trung thế RMU 24kV"; pColHex = "#94A3B8"; }
                else if (bUpper.Contains("-PCCC-") || bUpper.Contains("TAHK")) { pSubType = bUpper.Contains("TAHK") ? ("Tủ điều khiển Tăng áp Hút khói (" + bName + ")") : "Tủ điều khiển bơm chữa cháy (PCCC)"; pColHex = "#DC2626"; }
                else if (bUpper.Contains("TD.PAU") || bUpper.Contains("-PAU-")) { pSubType = "Tủ điều khiển PAU (" + bName + ")"; pColHex = "#0284C7"; }
                else if (bUpper.Contains("-FACP-")) { pSubType = "Tủ trung tâm báo cháy (FACP)"; pColHex = "#DC2626"; }
                else if (bUpper.Contains("-EMDB-")) { pSubType = "Tủ điện ưu tiên / khẩn cấp (EMDB)"; pColHex = "#EA580C"; }
                else if (bUpper.Contains("-UPS-")) { pSubType = "Tủ UPS Online"; pColHex = "#334155"; }
                else if (bUpper.Contains("-BATT-")) { pSubType = "Tủ ắc quy lưu điện (BATT)"; pColHex = "#334155"; }
                else if (bUpper.Contains("-PV-")) { pSubType = "Tủ hòa lưới Solar PV"; pColHex = "#EAB308"; }
                else if (bUpper.Contains("-RACK42U-")) { pSubType = "Tủ Rack mạng / Server 42U"; pColHex = "#1E293B"; }
                else if (bUpper.Contains("-RACK12U-")) { pSubType = "Tủ Rack treo tường 12U"; pColHex = "#1E293B"; }
                else if (bUpper.Contains("-DDC-")) { pSubType = "Tủ điều khiển BMS / DDC / HVAC"; pColHex = "#22C55E"; }
                else if (bUpper.Contains("-MD-")) { pSubType = "Tủ công tơ điện lực (MD)"; pColHex = "#CBD5E1"; }
                else if (bUpper.Contains("-EV-")) { pSubType = "Trụ sạc xe điện EV Charger"; pColHex = "#0EA5E9"; }
                else if (bUpper.Contains("-IP65-")) { pSubType = "Tủ điện ngoài trời IP65 (mái che)"; pColHex = "#CBD5E1"; }

                seq++;
                Mep3DItem panel = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.ElectricalEquipment,
                    Shape = Mep3DShapeType.Lod300Assembly,
                    LodKind = isFloor ? ElectricalLod300Kind.PanelFloor : ElectricalLod300Kind.PanelWall,
                    SubType = pSubType,
                    LayerName = bref.Layer,
                    BlockName = bName,
                    ColorHex = pColHex,
                    WidthMm = pw,
                    DepthMm = pd,
                    HeightMm = ph,
                    ElevationMm = elevMm,
                    ElevationText = FormatElevationText(elevMm),
                    HasExplicitElevation = (ov != null && ov.HasElevation),
                    IsSteel = true,
                    Center = new Mep3DPoint(cx, cy, elevMm),
                    RotationRad = bref.Rotation
                };
                ComputeItemBounds(panel);
                return panel;
            }

            // 2. ĐÈN SỰ CỐ / EXIT
            if (bUpper.Contains("DENSUCO") || bUpper.Contains("EXIT") || bUpper.Contains("EMERGENCY"))
            {
                double elevMm = (ov != null && ov.HasElevation) ? ov.ElevationMm : Math.Min(2600.0, lightZ - 200.0);
                seq++;
                Mep3DItem em = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.ElectricalEquipment,
                    Shape = Mep3DShapeType.Lod300Assembly,
                    LodKind = ElectricalLod300Kind.EmergencyLight,
                    SubType = "Đèn sự cố / Exit (LOD300)",
                    LayerName = bref.Layer,
                    BlockName = bName,
                    ColorHex = "#16A34A",
                    WidthMm = 320.0,
                    DepthMm = 80.0,
                    HeightMm = 180.0,
                    ElevationMm = elevMm,
                    ElevationText = FormatElevationText(elevMm),
                    HasExplicitElevation = (ov != null && ov.HasElevation),
                    Center = new Mep3DPoint(bref.Position.X, bref.Position.Y, elevMm),
                    RotationRad = bref.Rotation
                };
                ComputeItemBounds(em);
                return em;
            }

            // 3. ĐÈN CHIẾU SÁNG (NTT-DEN-*) — Đọc ưu tiên XDATA NTT_LIGHT_DATA (FW/FD/FH/SHAPE/EL) để 3D khớp 1:1 với 2D!
            if (bUpper.StartsWith("NTT-DEN") || bUpper.Contains("LIGHT") || bUpper.Contains("DOWNLIGHT") || bUpper.Contains("LED_PANEL"))
            {
                double fw = 600.0, fd = 600.0, fh = 60.0;
                double cx = bref.Position.X, cy = bref.Position.Y;
                double xdEl = -1.0;
                string xdCode = "";
                bool hasLightXdSize = false;
                try
                {
                    ResultBuffer rbL = bref.GetXDataForApplication("NTT_LIGHT_DATA");
                    if (rbL != null)
                    {
                        foreach (TypedValue tv in rbL)
                        {
                            string s = tv.Value as string;
                            if (string.IsNullOrEmpty(s)) continue;
                            foreach (string part in s.Split('|'))
                            {
                                double pv;
                                if (part.StartsWith("FW=") && double.TryParse(part.Substring(3), NumberStyles.Any, CultureInfo.InvariantCulture, out pv) && pv > 40) { fw = pv; hasLightXdSize = true; }
                                else if (part.StartsWith("FD=") && double.TryParse(part.Substring(3), NumberStyles.Any, CultureInfo.InvariantCulture, out pv) && pv > 40) { fd = pv; hasLightXdSize = true; }
                                else if (part.StartsWith("FH=") && double.TryParse(part.Substring(3), NumberStyles.Any, CultureInfo.InvariantCulture, out pv) && pv > 15) { fh = pv; }
                                else if (part.StartsWith("CODE=")) xdCode = part.Substring(5);
                                else if (part.StartsWith("EL=")) { double elTmp; if (TryParseElevationMm(part.Substring(3), out elTmp)) xdEl = elTmp; }
                            }
                        }
                    }
                    if (xdEl < 0)
                    {
                        ResultBuffer rbEl = bref.GetXDataForApplication("NTT_MEP3D_EL");
                        if (rbEl != null)
                        {
                            foreach (TypedValue tv in rbEl)
                            {
                                if (tv.TypeCode == (int)DxfCode.ExtendedDataRegAppName) continue;
                                string s = tv.Value as string;
                                double elTmp;
                                if (!string.IsNullOrEmpty(s) && TryParseElevationMm(s.Replace("EL=", ""), out elTmp)) { xdEl = elTmp; break; }
                            }
                        }
                    }
                }
                catch { }

                if (!hasLightXdSize)
                {
                    Extents3d ext;
                    if (TryGetExtents(bref, out ext))
                    {
                        fw = Math.Max(160.0, Math.Min(1300.0, ext.MaxPoint.X - ext.MinPoint.X));
                        fd = Math.Max(120.0, Math.Min(700.0, ext.MaxPoint.Y - ext.MinPoint.Y));
                        cx = 0.5 * (ext.MinPoint.X + ext.MaxPoint.X);
                        cy = 0.5 * (ext.MinPoint.Y + ext.MaxPoint.Y);
                    }
                }
                double elevMm = (ov != null && ov.HasElevation) ? ov.ElevationMm : (xdEl >= 0 ? xdEl : lightZ);
                seq++;
                Mep3DItem lgt = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.ElectricalEquipment,
                    Shape = Mep3DShapeType.Lod300Assembly,
                    LodKind = bUpper.Contains("DENSUCO") ? ElectricalLod300Kind.EmergencyLight : ElectricalLod300Kind.LightFixture,
                    SubType = !string.IsNullOrEmpty(xdCode) ? ("Đèn " + xdCode + " (LOD300)") : "Đèn chiếu sáng LED (LOD300)",
                    LayerName = bref.Layer,
                    BlockName = bName,
                    ColorHex = bUpper.Contains("DENSUCO") ? "#EF4444" : "#FEF08A",
                    WidthMm = fw,
                    DepthMm = fd,
                    HeightMm = fh,
                    ElevationMm = elevMm,
                    ElevationText = FormatElevationText(elevMm),
                    HasExplicitElevation = (ov != null && ov.HasElevation) || (xdEl >= 0),
                    Center = new Mep3DPoint(cx, cy, elevMm),
                    RotationRad = bref.Rotation
                };
                ComputeItemBounds(lgt);
                return lgt;
            }

            // 4. CÔNG TẮC ÂM TƯỜNG (Đọc ưu tiên Spec 3D EL từ XDATA NTT_MEP3D_EL / NTT_LIGHT_DATA, mặc định +1200mm)
            if (bUpper.Contains("CONGTAC") || bUpper.Contains("SWITCH"))
            {
                double swXdEl = -1.0;
                try
                {
                    ResultBuffer rbEl = bref.GetXDataForApplication("NTT_MEP3D_EL");
                    if (rbEl != null)
                    {
                        foreach (TypedValue tv in rbEl)
                        {
                            if (tv.TypeCode == (int)DxfCode.ExtendedDataRegAppName) continue;
                            string s = tv.Value as string;
                            double elTmp;
                            if (!string.IsNullOrEmpty(s) && TryParseElevationMm(s.Replace("EL=", ""), out elTmp)) { swXdEl = elTmp; break; }
                        }
                    }
                    if (swXdEl < 0)
                    {
                        ResultBuffer rbL = bref.GetXDataForApplication("NTT_LIGHT_DATA");
                        if (rbL != null)
                        {
                            foreach (TypedValue tv in rbL)
                            {
                                if (tv.TypeCode == (int)DxfCode.ExtendedDataRegAppName) continue;
                                string payload = tv.Value as string;
                                if (string.IsNullOrEmpty(payload) || !payload.Contains("EL=")) continue;
                                foreach (string part in payload.Split('|'))
                                {
                                    if (part.StartsWith("EL="))
                                    {
                                        double elTmp;
                                        if (TryParseElevationMm(part.Substring(3), out elTmp)) { swXdEl = elTmp; break; }
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }
                double elevMm = (ov != null && ov.HasElevation) ? ov.ElevationMm : (swXdEl >= 0 ? swXdEl : 1200.0);
                string swSub = "Công tắc âm tường";
                if (bUpper.Contains("1HAT")) swSub = "Công tắc 1 hạt Panasonic Wide";
                else if (bUpper.Contains("2HAT")) swSub = "Công tắc 2 hạt Panasonic Wide";
                else if (bUpper.Contains("3HAT")) swSub = "Công tắc 3 hạt Panasonic Wide";
                else if (bUpper.Contains("2CHIEU")) swSub = "Công tắc đảo chiều (cầu thang)";
                else if (bUpper.Contains("20A")) swSub = "Công tắc 2 cực 20A (có đèn báo)";
                else if (bUpper.Contains("DIMMER")) swSub = "Công tắc Dimmer / Chiết áp";
                seq++;
                Mep3DItem sw = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.ElectricalEquipment,
                    Shape = Mep3DShapeType.Lod300Assembly,
                    LodKind = ElectricalLod300Kind.SwitchWall,
                    SubType = swSub,
                    LayerName = bref.Layer,
                    BlockName = bName,
                    ColorHex = "#F8FAFC",
                    WidthMm = 70.0,
                    DepthMm = 50.0,
                    HeightMm = 120.0,
                    ElevationMm = elevMm,
                    ElevationText = FormatElevationText(elevMm),
                    HasExplicitElevation = (ov != null && ov.HasElevation) || (swXdEl >= 0),
                    Center = new Mep3DPoint(bref.Position.X, bref.Position.Y, elevMm),
                    RotationRad = bref.Rotation
                };
                ComputeItemBounds(sw);
                return sw;
            }

            // 5. Ổ CẮM ĐIỆN (1P / IP55 / ÂM SÀN / 3 PHA 5 DÂY / 3 PHA 4 DÂY / FCU) & Ổ MẠNG RJ45 / TV / RJ11
            if (bUpper.Contains("OCAM") || bUpper.Contains("SOCKET") || bUpper.Contains("OMANG") || bUpper.Contains("ODIEN") || bUpper.Contains("RJ45") || bUpper.Contains("RJ11"))
            {
                bool isFloorSock = bUpper.Contains("AMSAN");
                bool isIp55 = bUpper.Contains("IP55") || bUpper.Contains("CHONGNUOC");
                bool is3P5 = bUpper.Contains("3P5");
                bool is3P4 = bUpper.Contains("3P4");
                bool isFcuSock = bUpper.Contains("FCU");

                double xdEl = -99999.0;
                try
                {
                    ResultBuffer rbEl = bref.GetXDataForApplication("NTT_MEP3D_EL");
                    if (rbEl != null)
                    {
                        foreach (TypedValue tv in rbEl)
                        {
                            if (tv.TypeCode == (int)DxfCode.ExtendedDataRegAppName) continue;
                            string s = tv.Value as string;
                            double elTmp;
                            if (!string.IsNullOrEmpty(s) && TryParseElevationMm(s.Replace("EL=", ""), out elTmp)) { xdEl = elTmp; break; }
                        }
                    }
                    if (xdEl < -90000.0)
                    {
                        ResultBuffer rbSk = bref.GetXDataForApplication("NTT_SOCKET_DATA");
                        if (rbSk != null)
                        {
                            foreach (TypedValue tv in rbSk)
                            {
                                if (tv.TypeCode == (int)DxfCode.ExtendedDataRegAppName) continue;
                                string payload = tv.Value as string;
                                if (string.IsNullOrEmpty(payload) || !payload.Contains("EL=")) continue;
                                foreach (string part in payload.Split('|'))
                                {
                                    if (part.StartsWith("EL="))
                                    {
                                        double elTmp;
                                        if (TryParseElevationMm(part.Substring(3), out elTmp)) { xdEl = elTmp; break; }
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }

                double defElev = isFloorSock ? 0.0 : (isFcuSock ? 2800.0 : ((is3P5 || is3P4) ? 1200.0 : (isIp55 ? 1100.0 : 300.0)));
                double elevMm = (ov != null && ov.HasElevation) ? ov.ElevationMm : (xdEl > -90000.0 ? xdEl : defElev);

                string skSub = "Ổ cắm điện âm tường";
                if (is3P5) skSub = "Ổ cắm công nghiệp 3 Pha 5 dây (3P+N+PE CEE Đỏ)";
                else if (is3P4) skSub = "Ổ cắm công nghiệp 3 Pha 4 dây (3P+PE CEE)";
                else if (isFcuSock) skSub = "Ổ cắm / Công tắc cấp nguồn FCU (20A)";
                else if (isFloorSock) skSub = "Ổ cắm âm sàn đôi + RJ45";
                else if (isIp55) skSub = "Ổ cắm chống nước IP55";
                else if (bUpper.Contains("RJ45-DOI")) skSub = "Ổ mạng đôi 2×RJ45 Cat6";
                else if (bUpper.Contains("RJ45") || bUpper.Contains("OMANG")) skSub = "Ổ mạng đơn RJ45 Cat6";
                else if (bUpper.Contains("-TV")) skSub = "Ổ cắm Tivi đồng trục (TV)";
                else if (bUpper.Contains("RJ11")) skSub = "Ổ điện thoại RJ11";
                else if (bUpper.Contains("USB")) skSub = "Ổ cắm đôi 3 cực + USB-A/C";
                else if (bUpper.Contains("DON3CUC")) skSub = "Ổ cắm đơn 3 cực có tiếp địa";
                else if (bUpper.Contains("DOI3CUC")) skSub = "Ổ cắm đôi 3 cực có tiếp địa";

                seq++;
                Mep3DItem sk = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.ElectricalEquipment,
                    Shape = Mep3DShapeType.Lod300Assembly,
                    LodKind = ElectricalLod300Kind.SocketWall,
                    SubType = skSub,
                    LayerName = bref.Layer,
                    BlockName = bName,
                    ColorHex = is3P5 ? "#DC2626" : (is3P4 ? "#EA580C" : (isFcuSock ? "#10B981" : (isFloorSock ? "#CBD5E1" : (isIp55 ? "#94A3B8" : "#F8FAFC")))),
                    WidthMm = (is3P5 || is3P4) ? 110.0 : (isFcuSock ? 90.0 : (isFloorSock ? 120.0 : (isIp55 ? 86.0 : 70.0))),
                    DepthMm = (is3P5 || is3P4) ? 120.0 : (isFloorSock ? 120.0 : 55.0),
                    HeightMm = (is3P5 || is3P4) ? 160.0 : (isFcuSock ? 90.0 : (isFloorSock ? 60.0 : (isIp55 ? 86.0 : 120.0))),
                    ElevationMm = elevMm,
                    ElevationText = FormatElevationText(elevMm),
                    HasExplicitElevation = (ov != null && ov.HasElevation) || (xdEl > -90000.0),
                    Center = new Mep3DPoint(bref.Position.X, bref.Position.Y, elevMm),
                    // Mặt nạ ổ cắm 3D trong BuildSocketParts hướng -Y cục bộ, còn Block 2D hướng chấu +Y -> cộng PI để 3D quay ĐÚNG chiều 2D!
                    RotationRad = isFloorSock ? bref.Rotation : (bref.Rotation + Math.PI)
                };
                ComputeItemBounds(sk);
                return sk;
            }

            // 6. CẢM BIẾN CHUYỂN ĐỘNG / ĐẦU BÁO KHÓI / ĐẦU BÁO NHIỆT (bám trần)
            if (bUpper.Contains("CAMBIEN") || bUpper.Contains("DAUBAOKHOI") || bUpper.Contains("DAUBAONHIET"))
            {
                bool isMotion = bUpper.Contains("CAMBIEN");
                bool isHeat = bUpper.Contains("NHIET");
                double elevMm = (ov != null && ov.HasElevation) ? ov.ElevationMm : lightZ;
                seq++;
                Mep3DItem det = new Mep3DItem
                {
                    Id = "M3D_" + seq,
                    EntityHandle = bref.Handle.ToString(),
                    System = Mep3DSystem.ElectricalEquipment,
                    Shape = Mep3DShapeType.Lod300Assembly,
                    LodKind = isMotion ? ElectricalLod300Kind.MotionSensor : (isHeat ? ElectricalLod300Kind.HeatDetector : ElectricalLod300Kind.SmokeDetector),
                    SubType = isMotion ? "Cảm biến chuyển động gắn trần" : (isHeat ? "Đầu báo nhiệt gắn trần" : "Đầu báo khói gắn trần"),
                    LayerName = bref.Layer,
                    BlockName = bName,
                    ColorHex = isMotion ? "#38BDF8" : "#F8FAFC",
                    DiameterMm = 110.0,
                    WidthMm = 110.0,
                    DepthMm = 110.0,
                    HeightMm = 55.0,
                    ElevationMm = elevMm,
                    ElevationText = FormatElevationText(elevMm),
                    HasExplicitElevation = (ov != null && ov.HasElevation),
                    Center = new Mep3DPoint(bref.Position.X, bref.Position.Y, elevMm),
                    RotationRad = bref.Rotation
                };
                ComputeItemBounds(det);
                return det;
            }

            return null;
        }

        private static void CollectArchSegments(Curve cv, List<Mep3DSegment> list)
        {
            if (cv == null || string.Equals(cv.Layer, Layer3DLod300, StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                Line ln = cv as Line;
                if (ln != null)
                {
                    if (ln.Length < 50.0) return;
                    list.Add(new Mep3DSegment
                    {
                        Start = new Mep3DPoint(ln.StartPoint.X, ln.StartPoint.Y, 0.0),
                        End = new Mep3DPoint(ln.EndPoint.X, ln.EndPoint.Y, 0.0),
                        LayerName = cv.Layer
                    });
                    return;
                }

                Polyline pl = cv as Polyline;
                if (pl != null && pl.NumberOfVertices >= 2)
                {
                    int n = pl.NumberOfVertices;
                    int segs = pl.Closed ? n : n - 1;
                    for (int i = 0; i < segs; i++)
                    {
                        Point3d p1 = pl.GetPoint3dAt(i);
                        Point3d p2 = pl.GetPoint3dAt((i + 1) % n);
                        if (p1.DistanceTo(p2) < 40.0) continue;
                        list.Add(new Mep3DSegment
                        {
                            Start = new Mep3DPoint(p1.X, p1.Y, 0.0),
                            End = new Mep3DPoint(p2.X, p2.Y, 0.0),
                            LayerName = cv.Layer
                        });
                    }
                }
            }
            catch { }
        }

        private static void ReadBlockTmcAttributes(Transaction tr, BlockReference bref, out double widthMm, out double heightMm, out string elevText, out string typeText)
        {
            widthMm = 0.0; heightMm = 0.0; elevText = ""; typeText = "";
            try
            {
                if (bref == null || bref.AttributeCollection == null) return;
                foreach (ObjectId attId in bref.AttributeCollection)
                {
                    if (attId.IsNull || attId.IsErased) continue;
                    AttributeReference att = tr.GetObject(attId, OpenMode.ForRead, false) as AttributeReference;
                    if (att == null || string.IsNullOrWhiteSpace(att.TextString)) continue;
                    string tag = (att.Tag ?? "").Trim().ToUpperInvariant();
                    string val = att.TextString.Trim();
                    if (tag == "ELEV" || tag == "EL" || tag == "CAODO" || tag == "ELEVATION") elevText = val;
                    else if (tag == "TYPE" || tag == "LOAI") typeText = val;
                    else if (tag == "WIDTH" || tag == "W")
                    {
                        double w; if (double.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out w) && w > 10) widthMm = w;
                    }
                    else if (tag == "HEIGHT" || tag == "H")
                    {
                        double h; if (double.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out h) && h > 10) heightMm = h;
                    }
                    else
                    {
                        Match m = Regex.Match(val, @"(\d{2,4})\s*[xX×]\s*(\d{2,4})");
                        if (m.Success)
                        {
                            double w, h;
                            if (widthMm <= 10.0 && double.TryParse(m.Groups[1].Value, out w)) widthMm = w;
                            if (heightMm <= 10.0 && double.TryParse(m.Groups[2].Value, out h)) heightMm = h;
                        }
                    }
                }
            }
            catch { }
        }

        private static void ReadDynamicBlockDimensions(BlockReference bref, out double lengthMm, out double widthMm)
        {
            lengthMm = 0.0;
            widthMm = 0.0;
            try
            {
                if (!bref.IsDynamicBlock) return;
                foreach (DynamicBlockReferenceProperty prop in bref.DynamicBlockReferencePropertyCollection)
                {
                    if (prop == null || prop.Value == null) continue;
                    double v;
                    if (!double.TryParse(prop.Value.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out v) || v <= 0.0)
                        continue;
                    string pn = (prop.PropertyName ?? "").ToUpperInvariant();
                    if (pn == "DISTANCE1" || pn == "DISTANCE" || pn == "LENGTH" || pn == "DAI" || pn == "L")
                    {
                        if (v > lengthMm) lengthMm = v;
                    }
                    else if (pn == "WIDTH" || pn == "RONG" || pn == "W" || pn == "DISTANCE2")
                    {
                        if (v > widthMm && v <= 1500.0) widthMm = v;
                    }
                }
            }
            catch { }
        }

        private static int ParseDiameterFromName(string upperName, int fallback)
        {
            Match m = Regex.Match(upperName, @"_D(\d{2,3})");
            if (m.Success)
            {
                int v;
                if (int.TryParse(m.Groups[1].Value, out v) && v >= 10 && v <= 500) return v;
            }
            return fallback;
        }

        private static double GetCurveElevationZ(Curve cv)
        {
            try
            {
                Polyline pl = cv as Polyline;
                if (pl != null) return pl.Elevation;
                return cv.StartPoint.Z;
            }
            catch { return 0.0; }
        }

        private static bool TryGetExtents(Entity ent, out Extents3d ext)
        {
            ext = new Extents3d();
            try
            {
                ext = ent.GeometricExtents;
                return true;
            }
            catch { return false; }
        }

        private static TextHint ParseTextHint(string rawText, Point3d pos, string layer)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return null;
            string s = Regex.Replace(rawText, @"\\[A-Za-z][^;]*;|[{}]", " ").Trim();
            TextHint hint = new TextHint { Position = pos, Layer = layer ?? "" };
            bool any = false;

            // WxH (ví dụ: 400x250, 500×300)
            Match mWh = Regex.Match(s, @"(\d{2,4})\s*[xX×*]\s*(\d{2,4})");
            if (mWh.Success)
            {
                double w, h;
                if (double.TryParse(mWh.Groups[1].Value, out w) && double.TryParse(mWh.Groups[2].Value, out h) && w >= 50 && h >= 50)
                {
                    hint.WidthMm = w;
                    hint.HeightMm = h;
                    any = true;
                }
            }

            // DN / Ø / D (ví dụ: DN65, Ø110, D32)
            Match mDn = Regex.Match(s, @"(?:DN|Ø|PHI|D)\s*(\d{2,3})\b", RegexOptions.IgnoreCase);
            if (mDn.Success)
            {
                double d;
                if (double.TryParse(mDn.Groups[1].Value, out d) && d >= 15 && d <= 400)
                {
                    hint.DiameterMm = d;
                    any = true;
                }
            }

            // EL / BOP (ví dụ: EL +3.20m, BOP +3.50)
            Match mEl = Regex.Match(s, @"(?:EL|BOP|COP)\s*[:=]?\s*([+-]?\d+(?:[.,]\d+)?\s*m?)", RegexOptions.IgnoreCase);
            if (mEl.Success)
            {
                double elMm;
                if (TryParseElevationMm(mEl.Groups[1].Value, out elMm))
                {
                    hint.ElevationMm = elMm;
                    hint.HasElevation = true;
                    any = true;
                }
            }

            // Chuyển cao độ Z1→Z2 (VD: ĐÁ Z XUỐNG (+3.20m→+2.20m, L=1.17m) hoặc LÊN Ø20 (+2.20m→+3.20m))
            Match mZ = Regex.Match(s, @"([+-]?\d+(?:[.,]\d+)?\s*m?)\s*(?:→|->|=>)\s*([+-]?\d+(?:[.,]\d+)?\s*m?)", RegexOptions.IgnoreCase);
            if (mZ.Success)
            {
                double z1, z2;
                if (TryParseElevationMm(mZ.Groups[1].Value, out z1) && TryParseElevationMm(mZ.Groups[2].Value, out z2))
                {
                    hint.Z1Mm = z1;
                    hint.Z2Mm = z2;
                    hint.HasZTransition = true;
                    any = true;
                }
            }

            return any ? hint : null;
        }

        private static TextHint FindNearestTextHint(List<TextHint> hints, double x, double y, double maxDist)
        {
            TextHint best = null;
            double bestD2 = maxDist * maxDist;
            for (int i = 0; i < hints.Count; i++)
            {
                TextHint h = hints[i];
                double dx = h.Position.X - x;
                double dy = h.Position.Y - y;
                double d2 = dx * dx + dy * dy;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    best = h;
                }
            }
            return best;
        }

        private static double ComputePathLength(List<Mep3DPoint> pts)
        {
            double total = 0.0;
            for (int i = 0; i < pts.Count - 1; i++)
            {
                double dx = pts[i + 1].X - pts[i].X;
                double dy = pts[i + 1].Y - pts[i].Y;
                double dz = pts[i + 1].Z - pts[i].Z;
                total += Math.Sqrt(dx * dx + dy * dy + dz * dz);
            }
            return total;
        }

        private static void ComputeItemBounds(Mep3DItem item)
        {
            double minX = double.MaxValue, maxX = double.MinValue;
            double minY = double.MaxValue, maxY = double.MinValue;
            double minZ = double.MaxValue, maxZ = double.MinValue;

            if (item.PathPoints != null && item.PathPoints.Count >= 2)
            {
                double halfW = item.Shape == Mep3DShapeType.RoundPipe
                    ? Math.Max(8.0, item.DiameterMm * 0.5)
                    : Math.Max(15.0, item.WidthMm * 0.5);
                double zLow = item.Shape == Mep3DShapeType.RoundPipe
                    ? item.ElevationMm - halfW
                    : item.ElevationMm;
                double zHigh = item.Shape == Mep3DShapeType.RoundPipe
                    ? item.ElevationMm + halfW
                    : item.ElevationMm + Math.Max(20.0, item.HeightMm);

                for (int i = 0; i < item.PathPoints.Count; i++)
                {
                    Mep3DPoint p = item.PathPoints[i];
                    if (p.X - halfW < minX) minX = p.X - halfW;
                    if (p.X + halfW > maxX) maxX = p.X + halfW;
                    if (p.Y - halfW < minY) minY = p.Y - halfW;
                    if (p.Y + halfW > maxY) maxY = p.Y + halfW;
                }
                minZ = zLow;
                maxZ = zHigh;
            }
            else if (item.Center != null)
            {
                double hx = (item.Shape == Mep3DShapeType.Cylinder)
                    ? Math.Max(6.0, item.DiameterMm * 0.5)
                    : Math.Max(20.0, item.WidthMm * 0.5);
                double depVal = item.DepthMm > 10.0 ? item.DepthMm : (item.DiameterMm > 10.0 ? item.DiameterMm : item.WidthMm);
                double hy = (item.Shape == Mep3DShapeType.Cylinder)
                    ? Math.Max(6.0, item.DiameterMm * 0.5)
                    : Math.Max(20.0, depVal * 0.5);
                double h = Math.Max(20.0, item.HeightMm);

                minX = item.Center.X - hx;
                maxX = item.Center.X + hx;
                minY = item.Center.Y - hy;
                maxY = item.Center.Y + hy;
                minZ = item.Center.Z;
                maxZ = item.Center.Z + h;
            }
            else
            {
                minX = maxX = minY = maxY = minZ = maxZ = 0.0;
            }

            item.MinX = minX; item.MaxX = maxX;
            item.MinY = minY; item.MaxY = maxY;
            item.MinZ = minZ; item.MaxZ = maxZ;
        }

        private static void FinalizeBoundsAndArchLines(Mep3DSceneData scene, List<Mep3DSegment> rawArchSegments)
        {
            double minX = double.MaxValue, maxX = double.MinValue;
            double minY = double.MaxValue, maxY = double.MinValue;
            double minZ = 0.0, maxZ = scene.Settings != null ? scene.Settings.CeilingHeightMm : 3600.0;

            bool hasMep = scene.Items.Count > 0;
            for (int i = 0; i < scene.Items.Count; i++)
            {
                Mep3DItem it = scene.Items[i];
                if (it.MinX < minX) minX = it.MinX;
                if (it.MaxX > maxX) maxX = it.MaxX;
                if (it.MinY < minY) minY = it.MinY;
                if (it.MaxY > maxY) maxY = it.MaxY;
                if (it.MinZ < minZ) minZ = it.MinZ;
                if (it.MaxZ > maxZ) maxZ = it.MaxZ;
            }

            if (hasMep)
            {
                // Lọc các nét nền 2D nằm quanh vùng MEP (+ margin 4m) để giữ 60 FPS cực mượt
                double pad = Math.Max(4000.0, 0.25 * Math.Max(maxX - minX, maxY - minY));
                double axMin = minX - pad, axMax = maxX + pad;
                double ayMin = minY - pad, ayMax = maxY + pad;

                for (int i = 0; i < rawArchSegments.Count && scene.ArchLines.Count < MaxArchSegments; i++)
                {
                    Mep3DSegment s = rawArchSegments[i];
                    if (s.Start.X < axMin && s.End.X < axMin) continue;
                    if (s.Start.X > axMax && s.End.X > axMax) continue;
                    if (s.Start.Y < ayMin && s.End.Y < ayMin) continue;
                    if (s.Start.Y > ayMax && s.End.Y > ayMax) continue;
                    scene.ArchLines.Add(s);
                }
            }
            else if (rawArchSegments.Count > 0)
            {
                for (int i = 0; i < rawArchSegments.Count && scene.ArchLines.Count < MaxArchSegments; i++)
                {
                    Mep3DSegment s = rawArchSegments[i];
                    scene.ArchLines.Add(s);
                    if (s.Start.X < minX) minX = s.Start.X;
                    if (s.Start.X > maxX) maxX = s.Start.X;
                    if (s.Start.Y < minY) minY = s.Start.Y;
                    if (s.Start.Y > maxY) maxY = s.Start.Y;
                    if (s.End.X < minX) minX = s.End.X;
                    if (s.End.X > maxX) maxX = s.End.X;
                    if (s.End.Y < minY) minY = s.End.Y;
                    if (s.End.Y > maxY) maxY = s.End.Y;
                }
            }

            if (minX > maxX)
            {
                minX = -5000; maxX = 5000; minY = -5000; maxY = 5000;
            }

            scene.MinX = minX; scene.MaxX = maxX;
            scene.MinY = minY; scene.MaxY = maxY;
            scene.MinZ = minZ; scene.MaxZ = maxZ;
            scene.OriginX = 0.5 * (minX + maxX);
            scene.OriginY = 0.5 * (minY + maxY);
        }

        #endregion
    }
}
