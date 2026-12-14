using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace TaiAiAddin.Services
{
    public static class CableRoutingService
    {
        public const string RegAppCableData = "NTT_CABLE_DATA";
        public const string LayerElecCable = "MEP_ELEC_CABLE";
        public const string LayerElecCableText = "MEP_ELEC_CABLE_TEXT";

        private struct Seg2D
        {
            public Point2d A;
            public Point2d B;
            public Seg2D(Point2d a, Point2d b) { A = a; B = b; }
        }

        private class GraphEdge
        {
            public int To;
            public double Weight;
        }

        public static bool DrawCableAutoInteractive(
            Document doc,
            string circuitName = "L1",
            string cableSpec = "Cu/PVC 3x2.5mm²",
            bool addLabel = true,
            double textHeightMm = 200.0)
        {
            if (doc == null) return false;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            if (string.IsNullOrWhiteSpace(circuitName)) circuitName = "L1";
            if (string.IsNullOrWhiteSpace(cableSpec)) cableSpec = "Cu/PVC 3x2.5mm²";
            if (textHeightMm < 20.0) textHeightMm = 200.0;

            try
            {
                // BƯỚC 1: CHỌN TỦ ĐIỆN (Block tủ điện hoặc 1 điểm tâm tủ)
                Point2d panelPt;
                string panelName = "DB";
                ObjectId panelEntId = ObjectId.Null;

                PromptEntityOptions peoPanel = new PromptEntityOptions("\n[NTTCAP 1/3] Chọn Block Tủ điện (hoặc nhấn ENTER để pick trực tiếp tâm tủ): ");
                peoPanel.AllowNone = true;
                PromptEntityResult perPanel = ed.GetEntity(peoPanel);
                if (perPanel.Status == PromptStatus.Cancel) return false;

                if (perPanel.Status == PromptStatus.OK)
                {
                    panelEntId = perPanel.ObjectId;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        Entity ent = tr.GetObject(panelEntId, OpenMode.ForRead) as Entity;
                        panelPt = GetEntityCenter2d(tr, ent, perPanel.PickedPoint.TransformBy(ed.CurrentUserCoordinateSystem));
                        BlockReference br = ent as BlockReference;
                        if (br != null) panelName = ExtractPanelTag(tr, br);
                        tr.Commit();
                    }
                }
                else
                {
                    PromptPointOptions ppoPanel = new PromptPointOptions("\n[NTTCAP 1/3] Click chọn điểm tâm Tủ điện: ");
                    PromptPointResult pprPanel = ed.GetPoint(ppoPanel);
                    if (pprPanel.Status != PromptStatus.OK) return false;
                    Point3d w = pprPanel.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                    panelPt = new Point2d(w.X, w.Y);
                }

                // BƯỚC 2: QUÉT CHỌN MẠNG THANG MÁNG CÁP / ỐNG ĐIỆN (Enter để bỏ qua nếu đi thẳng về tủ)
                List<Seg2D> traySegs = new List<Seg2D>();
                HashSet<ObjectId> trayEntitySet = new HashSet<ObjectId>();
                PromptSelectionOptions psoTray = new PromptSelectionOptions();
                psoTray.MessageForAdding = "\n[NTTCAP 2/3] Quét chọn mạng Thang máng cáp / Ống điện (hoặc nhấn ENTER nếu không đi qua máng): ";
                TypedValue[] trayFilter = new TypedValue[]
                {
                    new TypedValue((int)DxfCode.Operator, "<OR"),
                    new TypedValue((int)DxfCode.Start, "INSERT"),
                    new TypedValue((int)DxfCode.Start, "LINE"),
                    new TypedValue((int)DxfCode.Start, "LWPOLYLINE"),
                    new TypedValue((int)DxfCode.Operator, "OR>")
                };
                PromptSelectionResult psrTray = ed.GetSelection(psoTray, new SelectionFilter(trayFilter));
                if (psrTray.Status == PromptStatus.Cancel) return false;

                if (psrTray.Status == PromptStatus.OK && psrTray.Value != null)
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        foreach (SelectedObject so in psrTray.Value)
                        {
                            if (so == null || so.ObjectId == panelEntId) continue;
                            Entity ent = tr.GetObject(so.ObjectId, OpenMode.ForRead) as Entity;
                            if (ent == null) continue;
                            trayEntitySet.Add(so.ObjectId);
                            ExtractCarrierSegments(tr, ent, traySegs);
                        }
                        tr.Commit();
                    }
                }

                // BƯỚC 3: QUÉT CHỌN TẤT CẢ THIẾT BỊ ĐIỆN CẦN CẤP NGUỒN
                List<Point2d> devicePts = new List<Point2d>();
                PromptSelectionOptions psoDev = new PromptSelectionOptions();
                psoDev.MessageForAdding = "\n[NTTCAP 3/3] Quét chọn tất cả Thiết bị điện cần cấp nguồn (Đèn, Ổ cắm, Công tắc, Quạt, FCU...): ";
                TypedValue[] devFilter = new TypedValue[]
                {
                    new TypedValue((int)DxfCode.Operator, "<OR"),
                    new TypedValue((int)DxfCode.Start, "INSERT"),
                    new TypedValue((int)DxfCode.Start, "CIRCLE"),
                    new TypedValue((int)DxfCode.Start, "POINT"),
                    new TypedValue((int)DxfCode.Operator, "OR>")
                };
                PromptSelectionResult psrDev = ed.GetSelection(psoDev, new SelectionFilter(devFilter));
                if (psrDev.Status != PromptStatus.OK || psrDev.Value == null || psrDev.Value.Count == 0)
                {
                    ed.WriteMessage("\n[NTTCAP] Chưa chọn thiết bị điện nào — hủy lệnh.\n");
                    return false;
                }

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    foreach (SelectedObject so in psrDev.Value)
                    {
                        if (so == null || so.ObjectId == panelEntId || trayEntitySet.Contains(so.ObjectId)) continue;
                        Entity ent = tr.GetObject(so.ObjectId, OpenMode.ForRead) as Entity;
                        if (ent == null) continue;
                        if (IsTrayOrConduitBlock(tr, ent)) continue;

                        Point2d c = GetEntityCenter2d(tr, ent, Point3d.Origin);
                        bool dup = false;
                        for (int k = 0; k < devicePts.Count; k++)
                        {
                            if (devicePts[k].GetDistanceTo(c) < 25.0) { dup = true; break; }
                        }
                        if (!dup) devicePts.Add(c);
                    }
                    tr.Commit();
                }

                if (devicePts.Count == 0)
                {
                    ed.WriteMessage("\n[NTTCAP] Không tìm thấy thiết bị điện hợp lệ trong vùng chọn.\n");
                    return false;
                }

                // BƯỚC 4: TÍNH TOÁN ĐƯỜNG ĐI (NỐI CHUỖI VUÔNG GÓC 90° + DIJKSTRA TRÊN MẠNG MÁNG/ỐNG -> VỀ TỦ)
                List<Point2d> fullPath = new List<Point2d>();
                double devLenMm = 0.0;
                double trayLenMm = 0.0;

                if (traySegs.Count > 0)
                {
                    // 4A. Tìm thiết bị gần mạng Máng/Ống nhất làm điểm thoát vào máng (exitDev)
                    int exitIdx = 0;
                    Point2d bestEntryPt = traySegs[0].A;
                    int bestEntrySeg = 0;
                    double bestEntryDist = double.MaxValue;

                    for (int i = 0; i < devicePts.Count; i++)
                    {
                        Point2d proj;
                        int segIdx;
                        double d = FindClosestPointOnSegments(devicePts[i], traySegs, out proj, out segIdx);
                        if (d < bestEntryDist)
                        {
                            bestEntryDist = d;
                            bestEntryPt = proj;
                            bestEntrySeg = segIdx;
                            exitIdx = i;
                        }
                    }

                    // 4B. Sắp xếp chuỗi Nearest-Neighbor ngược từ exitDev ra tất cả thiết bị, rồi đảo ngược (xa nhất -> exitDev)
                    List<Point2d> orderedDevs = OrderDevicesDaisyChain(devicePts, exitIdx);

                    // 4C. Nối chuỗi vuông góc 90° qua tất cả thiết bị -> rẽ vuông góc vào bestEntryPt
                    List<Point2d> devChain = new List<Point2d> { orderedDevs[0] };
                    for (int i = 1; i < orderedDevs.Count; i++)
                    {
                        AppendManhattanOrtho(devChain, orderedDevs[i]);
                    }
                    AppendManhattanOrtho(devChain, bestEntryPt);
                    devLenMm = ComputePathLength(devChain);

                    // 4D. Tìm điểm chiếu gần nhất của Tủ điện lên mạng Máng/Ống
                    Point2d panelProj;
                    int panelSeg;
                    FindClosestPointOnSegments(panelPt, traySegs, out panelProj, out panelSeg);

                    // 4E. Chạy Dijkstra tìm đường ngắn nhất dọc theo đồ thị mạng Máng/Ống từ bestEntryPt -> panelProj
                    List<Point2d> trayPath = FindShortestPathOnNetwork(traySegs, bestEntryPt, bestEntrySeg, panelProj, panelSeg);

                    // 4F. Gộp thành 1 đường Polyline duy nhất: thiết bị -> máng (Dijkstra) -> rẽ 90° vào Tủ điện
                    fullPath.AddRange(devChain);
                    if (trayPath != null && trayPath.Count >= 2)
                    {
                        trayLenMm = ComputePathLength(trayPath);
                        for (int i = 1; i < trayPath.Count; i++)
                        {
                            fullPath.Add(trayPath[i]);
                        }
                    }
                    else
                    {
                        // Nếu 2 nhánh máng hoàn toàn rời nhau, nối cầu vuông góc
                        AppendManhattanOrtho(fullPath, panelProj);
                        trayLenMm = bestEntryPt.GetDistanceTo(panelProj);
                    }

                    int beforePanelCount = fullPath.Count;
                    AppendManhattanOrtho(fullPath, panelPt);
                    for (int i = Math.Max(0, beforePanelCount - 1); i < fullPath.Count - 1; i++)
                    {
                        trayLenMm += fullPath[i].GetDistanceTo(fullPath[i + 1]);
                    }
                }
                else
                {
                    // Không chọn máng: nối chuỗi vuông góc 90° từ thiết bị xa nhất qua hết thiết bị về thẳng Tủ điện
                    int exitIdx = 0;
                    double minD = double.MaxValue;
                    for (int i = 0; i < devicePts.Count; i++)
                    {
                        double d = devicePts[i].GetDistanceTo(panelPt);
                        if (d < minD) { minD = d; exitIdx = i; }
                    }
                    List<Point2d> orderedDevs = OrderDevicesDaisyChain(devicePts, exitIdx);
                    fullPath.Add(orderedDevs[0]);
                    for (int i = 1; i < orderedDevs.Count; i++)
                    {
                        AppendManhattanOrtho(fullPath, orderedDevs[i]);
                    }
                    AppendManhattanOrtho(fullPath, panelPt);
                    devLenMm = ComputePathLength(fullPath);
                }

                List<Point2d> cleanPath = CleanPolylinePoints(fullPath);
                if (cleanPath.Count < 2) return false;

                double totalM = ComputePathLength(cleanPath) / 1000.0;
                double trayM = trayLenMm / 1000.0;
                double devM = devLenMm / 1000.0;

                // BƯỚC 5: VẼ 1 ĐƯỜNG POLYLINE DUY NHẤT + CHẤM THIẾT BỊ + NHÃN MẠCH + GẮN XDATA NTT_CABLE_DATA
                using (DocumentLock docLock = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerElecCable, 2);     // Vàng nổi bật
                    EnsureLayer(db, tr, LayerElecCableText, 4); // Cyan nhãn lộ

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    Polyline pl = new Polyline(cleanPath.Count);
                    for (int i = 0; i < cleanPath.Count; i++)
                    {
                        pl.AddVertexAt(i, cleanPath[i], 0.0, 15.0, 15.0);
                    }
                    pl.Layer = LayerElecCable;
                    pl.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                    ms.AppendEntity(pl);
                    tr.AddNewlyCreatedDBObject(pl, true);

                    StampCableXData(db, tr, pl, circuitName, cableSpec, panelName, devicePts.Count, totalM, trayM, devM);

                    // Chấm tròn nhỏ tại mỗi vị trí thiết bị để dễ kiểm tra điểm đấu nối
                    for (int i = 0; i < devicePts.Count; i++)
                    {
                        Circle dot = new Circle(new Point3d(devicePts[i].X, devicePts[i].Y, 0.0), Vector3d.ZAxis, 35.0);
                        dot.Layer = LayerElecCable;
                        dot.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                        ms.AppendEntity(dot);
                        tr.AddNewlyCreatedDBObject(dot, true);
                    }

                    // Ghi nhãn lộ + quy cách cáp + tổng chiều dài gần đoạn về tủ điện
                    if (addLabel)
                    {
                        Point2d pA = cleanPath[cleanPath.Count - 2];
                        Point2d pB = cleanPath[cleanPath.Count - 1];
                        Point2d mid = new Point2d((pA.X + pB.X) * 0.5, (pA.Y + pB.Y) * 0.5);
                        Vector2d segV = pB - pA;
                        double ang = segV.Length > 1.0 ? Math.Atan2(segV.Y, segV.X) : 0.0;
                        if (ang > Math.PI * 0.5) ang -= Math.PI;
                        else if (ang < -Math.PI * 0.5) ang += Math.PI;

                        MText mt = new MText();
                        mt.SetDatabaseDefaults(db);
                        mt.Layer = LayerElecCableText;
                        mt.Location = new Point3d(mid.X, mid.Y + textHeightMm * 0.9, 0.0);
                        mt.TextHeight = textHeightMm;
                        mt.Rotation = ang;
                        mt.Attachment = AttachmentPoint.MiddleCenter;
                        mt.Contents = string.Format(CultureInfo.InvariantCulture,
                            "{0} ({1}) • {2} TB • L={3:F1}m", circuitName, cableSpec, devicePts.Count, totalM);
                        ms.AppendEntity(mt);
                        tr.AddNewlyCreatedDBObject(mt, true);
                        StampCableXData(db, tr, mt, circuitName, cableSpec, panelName, devicePts.Count, totalM, trayM, devM);
                    }

                    tr.Commit();
                }

                ed.UpdateScreen();
                ed.WriteMessage(string.Format(
                    "\n[NTTCAP] Đã vẽ 1 đường PL cáp điện mạch [{0}] ({1}) nối {2} thiết bị → Máng/Ống ({3:F1}m) → Tủ {4} | Tổng L = {5:F2}m (+XDATA NTT_CABLE_DATA)!\n",
                    circuitName, cableSpec, devicePts.Count, trayM, panelName, totalM));
                return true;
            }
            catch (Exception ex)
            {
                ed.WriteMessage(string.Format("\n[NTTCAP LỖI] {0}\n", ex.Message));
                return false;
            }
        }

        private static void EnsureLayer(Database db, Transaction tr, string name, short aci)
        {
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (!lt.Has(name))
            {
                lt.UpgradeOpen();
                LayerTableRecord ltr = new LayerTableRecord
                {
                    Name = name,
                    Color = Color.FromColorIndex(ColorMethod.ByAci, aci)
                };
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
        }

        private static void StampCableXData(
            Database db, Transaction tr, Entity ent,
            string circuit, string spec, string panel, int devCount,
            double totalM, double trayM, double devM)
        {
            try
            {
                RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
                if (!rat.Has(RegAppCableData))
                {
                    rat.UpgradeOpen();
                    RegAppTableRecord ratr = new RegAppTableRecord { Name = RegAppCableData };
                    rat.Add(ratr);
                    tr.AddNewlyCreatedDBObject(ratr, true);
                }
                string payload = string.Format(CultureInfo.InvariantCulture,
                    "CABLE|{0}|{1}|{2}|{3}|{4:0.###}|{5:0.###}|{6:0.###}",
                    circuit.Replace("|", "/"), spec.Replace("|", "/"), panel.Replace("|", "/"),
                    devCount, totalM, trayM, devM);
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppCableData),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    ent.XData = rb;
                }
            }
            catch { }
        }

        private static string ExtractPanelTag(Transaction tr, BlockReference br)
        {
            try
            {
                foreach (ObjectId attId in br.AttributeCollection)
                {
                    AttributeReference ar = tr.GetObject(attId, OpenMode.ForRead) as AttributeReference;
                    if (ar != null && !string.IsNullOrWhiteSpace(ar.TextString))
                        return ar.TextString.Trim();
                }
            }
            catch { }
            return string.IsNullOrEmpty(br.Name) ? "DB" : br.Name;
        }

        private static Point2d GetEntityCenter2d(Transaction tr, Entity ent, Point3d fallback)
        {
            if (ent == null) return new Point2d(fallback.X, fallback.Y);
            BlockReference br = ent as BlockReference;
            if (br != null)
            {
                try
                {
                    Extents3d ext = br.GeometricExtents;
                    return new Point2d((ext.MinPoint.X + ext.MaxPoint.X) * 0.5, (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5);
                }
                catch { return new Point2d(br.Position.X, br.Position.Y); }
            }
            Circle c = ent as Circle;
            if (c != null) return new Point2d(c.Center.X, c.Center.Y);
            DBPoint pt = ent as DBPoint;
            if (pt != null) return new Point2d(pt.Position.X, pt.Position.Y);
            try
            {
                Extents3d ext = ent.GeometricExtents;
                return new Point2d((ext.MinPoint.X + ext.MaxPoint.X) * 0.5, (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5);
            }
            catch { return new Point2d(fallback.X, fallback.Y); }
        }

        private static bool IsTrayOrConduitBlock(Transaction tr, Entity ent)
        {
            BlockReference br = ent as BlockReference;
            if (br == null) return false;
            string layerUp = (br.Layer ?? "").ToUpperInvariant();
            if (layerUp.Contains("TMC") || layerUp.Contains("CONDUIT") || layerUp.Contains("ONG_DIEN")) return true;
            string bName = (br.Name ?? "").ToUpperInvariant();
            return bName.Contains("TRAY") || bName.Contains("TRUNKING") || bName.Contains("LADDER") ||
                   bName.Contains("GIADO") || bName.Contains("CONDUIT") || bName.Contains("ONGDIEN");
        }

        private static void ExtractCarrierSegments(Transaction tr, Entity ent, List<Seg2D> outSegs)
        {
            Line l = ent as Line;
            if (l != null)
            {
                Point2d a = new Point2d(l.StartPoint.X, l.StartPoint.Y);
                Point2d b = new Point2d(l.EndPoint.X, l.EndPoint.Y);
                if (a.GetDistanceTo(b) > 10.0) outSegs.Add(new Seg2D(a, b));
                return;
            }

            Polyline pl = ent as Polyline;
            if (pl != null && pl.NumberOfVertices >= 2)
            {
                for (int i = 0; i < pl.NumberOfVertices - 1; i++)
                {
                    Point2d a = pl.GetPoint2dAt(i);
                    Point2d b = pl.GetPoint2dAt(i + 1);
                    if (a.GetDistanceTo(b) > 10.0) outSegs.Add(new Seg2D(a, b));
                }
                return;
            }

            BlockReference br = ent as BlockReference;
            if (br != null)
            {
                string up = (br.Name ?? "").ToUpperInvariant();
                if (up.Contains("GIADO")) return;
                try
                {
                    Extents3d ext = br.GeometricExtents;
                    Vector2d dir = new Vector2d(Math.Cos(br.Rotation), Math.Sin(br.Rotation));
                    Point2d pos = new Point2d(br.Position.X, br.Position.Y);
                    Point2d[] corners = new Point2d[]
                    {
                        new Point2d(ext.MinPoint.X, ext.MinPoint.Y),
                        new Point2d(ext.MaxPoint.X, ext.MinPoint.Y),
                        new Point2d(ext.MaxPoint.X, ext.MaxPoint.Y),
                        new Point2d(ext.MinPoint.X, ext.MaxPoint.Y)
                    };
                    double minP = double.MaxValue, maxP = double.MinValue;
                    double minN = double.MaxValue, maxN = double.MinValue;
                    Vector2d perp = new Vector2d(-dir.Y, dir.X);
                    for (int k = 0; k < 4; k++)
                    {
                        Vector2d v = corners[k] - pos;
                        double p = v.DotProduct(dir);
                        double n = v.DotProduct(perp);
                        if (p < minP) minP = p;
                        if (p > maxP) maxP = p;
                        if (n < minN) minN = n;
                        if (n > maxN) maxN = n;
                    }
                    double midN = (minN + maxN) * 0.5;
                    if (maxP - minP > 20.0)
                    {
                        Point2d pA = pos + dir * minP + perp * midN;
                        Point2d pB = pos + dir * maxP + perp * midN;
                        outSegs.Add(new Seg2D(pA, pB));
                    }
                }
                catch { }
            }
        }

        private static List<Point2d> OrderDevicesDaisyChain(List<Point2d> devices, int exitIdx)
        {
            HashSet<int> used = new HashSet<int> { exitIdx };
            List<Point2d> rev = new List<Point2d> { devices[exitIdx] };

            while (used.Count < devices.Count)
            {
                Point2d last = rev[rev.Count - 1];
                int bestI = -1;
                double bestD = double.MaxValue;
                for (int i = 0; i < devices.Count; i++)
                {
                    if (used.Contains(i)) continue;
                    // Khoảng cách Manhattan để tối ưu đường vuông góc 90°
                    double d = Math.Abs(devices[i].X - last.X) + Math.Abs(devices[i].Y - last.Y);
                    if (d < bestD) { bestD = d; bestI = i; }
                }
                if (bestI < 0) break;
                used.Add(bestI);
                rev.Add(devices[bestI]);
            }

            rev.Reverse();
            return rev;
        }

        private static void AppendManhattanOrtho(List<Point2d> path, Point2d to)
        {
            if (path.Count == 0) { path.Add(to); return; }
            Point2d from = path[path.Count - 1];
            if (from.GetDistanceTo(to) < 5.0) return;

            double dx = Math.Abs(to.X - from.X);
            double dy = Math.Abs(to.Y - from.Y);
            if (dx > 5.0 && dy > 5.0)
            {
                // Ưu tiên giữ hướng đi hiện tại nếu có
                bool goHorizFirst = true;
                if (path.Count >= 2)
                {
                    Point2d prev = path[path.Count - 2];
                    if (Math.Abs(from.Y - prev.Y) > Math.Abs(from.X - prev.X))
                        goHorizFirst = false;
                }
                path.Add(goHorizFirst ? new Point2d(to.X, from.Y) : new Point2d(from.X, to.Y));
            }
            path.Add(to);
        }

        private static double FindClosestPointOnSegments(Point2d p, List<Seg2D> segs, out Point2d bestProj, out int bestIdx)
        {
            bestProj = segs[0].A;
            bestIdx = 0;
            double bestD = double.MaxValue;
            for (int i = 0; i < segs.Count; i++)
            {
                Point2d pr = ProjectOnSegment(p, segs[i].A, segs[i].B);
                double d = p.GetDistanceTo(pr);
                if (d < bestD) { bestD = d; bestProj = pr; bestIdx = i; }
            }
            return bestD;
        }

        private static Point2d ProjectOnSegment(Point2d p, Point2d a, Point2d b)
        {
            Vector2d v = b - a;
            double d2 = v.LengthSqrd;
            if (d2 < 1e-6) return a;
            double t = (p - a).DotProduct(v) / d2;
            if (t < 0.0) t = 0.0;
            if (t > 1.0) t = 1.0;
            return new Point2d(a.X + t * v.X, a.Y + t * v.Y);
        }

        private static List<Point2d> FindShortestPathOnNetwork(
            List<Seg2D> rawSegs,
            Point2d startPt, int startSegIdx,
            Point2d endPt, int endSegIdx)
        {
            // Gom tất cả điểm chia trên mỗi đoạn (đầu mút, giao điểm, nút gần nhau trong bán kính 350mm qua Co/Tê)
            List<List<double>> splitParams = new List<List<double>>();
            for (int i = 0; i < rawSegs.Count; i++)
                splitParams.Add(new List<double> { 0.0, 1.0 });

            // Thêm tham số t của startPt & endPt lên đoạn tương ứng
            AddSplitParam(splitParams[startSegIdx], rawSegs[startSegIdx], startPt);
            AddSplitParam(splitParams[endSegIdx], rawSegs[endSegIdx], endPt);

            // Tìm giao điểm giữa các cặp đoạn thẳng trong mạng
            for (int i = 0; i < rawSegs.Count; i++)
            {
                for (int j = i + 1; j < rawSegs.Count; j++)
                {
                    Point2d inter;
                    if (TryIntersectSegments(rawSegs[i].A, rawSegs[i].B, rawSegs[j].A, rawSegs[j].B, 350.0, out inter))
                    {
                        AddSplitParam(splitParams[i], rawSegs[i], inter);
                        AddSplitParam(splitParams[j], rawSegs[j], inter);
                    }
                }
            }

            List<Point2d> nodes = new List<Point2d>();
            List<List<GraphEdge>> adj = new List<List<GraphEdge>>();
            double mergeTol = 350.0;

            Func<Point2d, int> getOrAddNode = (pt) =>
            {
                for (int k = 0; k < nodes.Count; k++)
                {
                    if (nodes[k].GetDistanceTo(pt) <= mergeTol) return k;
                }
                int id = nodes.Count;
                nodes.Add(pt);
                adj.Add(new List<GraphEdge>());
                return id;
            };

            Action<int, int, double> addUndirectedEdge = (u, v, w) =>
            {
                if (u == v) return;
                adj[u].Add(new GraphEdge { To = v, Weight = w });
                adj[v].Add(new GraphEdge { To = u, Weight = w });
            };

            for (int i = 0; i < rawSegs.Count; i++)
            {
                List<double> ts = splitParams[i];
                ts.Sort();
                Seg2D s = rawSegs[i];
                for (int k = 0; k < ts.Count - 1; k++)
                {
                    if (ts[k + 1] - ts[k] < 1e-4) continue;
                    Point2d p0 = new Point2d(s.A.X + ts[k] * (s.B.X - s.A.X), s.A.Y + ts[k] * (s.B.Y - s.A.Y));
                    Point2d p1 = new Point2d(s.A.X + ts[k + 1] * (s.B.X - s.A.X), s.A.Y + ts[k + 1] * (s.B.Y - s.A.Y));
                    int u = getOrAddNode(p0);
                    int v = getOrAddNode(p1);
                    addUndirectedEdge(u, v, p0.GetDistanceTo(p1));
                }
            }

            int startId = getOrAddNode(startPt);
            int endId = getOrAddNode(endPt);

            // Chạy Dijkstra
            int n = nodes.Count;
            double[] dist = new double[n];
            int[] prev = new int[n];
            bool[] vis = new bool[n];
            for (int i = 0; i < n; i++) { dist[i] = double.MaxValue; prev[i] = -1; }
            dist[startId] = 0.0;

            for (int iter = 0; iter < n; iter++)
            {
                int u = -1;
                for (int i = 0; i < n; i++)
                {
                    if (!vis[i] && (u == -1 || dist[i] < dist[u])) u = i;
                }
                if (u == -1 || dist[u] >= double.MaxValue * 0.5) break;
                if (u == endId) break;
                vis[u] = true;

                List<GraphEdge> edges = adj[u];
                for (int e = 0; e < edges.Count; e++)
                {
                    int v = edges[e].To;
                    double nd = dist[u] + edges[e].Weight;
                    if (nd < dist[v]) { dist[v] = nd; prev[v] = u; }
                }
            }

            if (prev[endId] == -1 && startId != endId) return null;

            List<Point2d> path = new List<Point2d>();
            for (int cur = endId; cur != -1; cur = prev[cur])
                path.Add(nodes[cur]);
            path.Reverse();
            return path;
        }

        private static void AddSplitParam(List<double> list, Seg2D seg, Point2d pt)
        {
            Vector2d v = seg.B - seg.A;
            double d2 = v.LengthSqrd;
            if (d2 < 1e-6) return;
            double t = (pt - seg.A).DotProduct(v) / d2;
            if (t >= -0.02 && t <= 1.02)
            {
                list.Add(Math.Max(0.0, Math.Min(1.0, t)));
            }
        }

        private static bool TryIntersectSegments(Point2d a1, Point2d a2, Point2d b1, Point2d b2, double tol, out Point2d inter)
        {
            inter = Point2d.Origin;
            double dAx = a2.X - a1.X, dAy = a2.Y - a1.Y;
            double dBx = b2.X - b1.X, dBy = b2.Y - b1.Y;
            double denom = dAx * dBy - dAy * dBx;
            if (Math.Abs(denom) < 1e-6) return false;

            double t = ((b1.X - a1.X) * dBy - (b1.Y - a1.Y) * dBx) / denom;
            double u = ((b1.X - a1.X) * dAy - (b1.Y - a1.Y) * dAx) / denom;
            double lenA = Math.Max(1.0, Math.Sqrt(dAx * dAx + dAy * dAy));
            double lenB = Math.Max(1.0, Math.Sqrt(dBx * dBx + dBy * dBy));
            double extA = tol / lenA;
            double extB = tol / lenB;

            if (t >= -extA && t <= 1.0 + extA && u >= -extB && u <= 1.0 + extB)
            {
                inter = new Point2d(a1.X + t * dAx, a1.Y + t * dAy);
                return true;
            }
            return false;
        }

        private static double ComputePathLength(List<Point2d> pts)
        {
            double len = 0.0;
            for (int i = 0; i < pts.Count - 1; i++)
                len += pts[i].GetDistanceTo(pts[i + 1]);
            return len;
        }

        private static List<Point2d> CleanPolylinePoints(List<Point2d> raw)
        {
            List<Point2d> dedup = new List<Point2d>();
            for (int i = 0; i < raw.Count; i++)
            {
                if (dedup.Count == 0 || dedup[dedup.Count - 1].GetDistanceTo(raw[i]) > 5.0)
                    dedup.Add(raw[i]);
            }
            if (dedup.Count <= 2) return dedup;

            List<Point2d> res = new List<Point2d> { dedup[0] };
            for (int i = 1; i < dedup.Count - 1; i++)
            {
                Point2d prev = res[res.Count - 1];
                Point2d cur = dedup[i];
                Point2d next = dedup[i + 1];
                Vector2d v1 = (cur - prev).GetNormal();
                Vector2d v2 = (next - cur).GetNormal();
                // Bỏ điểm thẳng hàng thừa
                if (v1.DotProduct(v2) < 0.9995)
                    res.Add(cur);
            }
            res.Add(dedup[dedup.Count - 1]);
            return res;
        }
    }
}
