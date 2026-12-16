using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Reactor tự động xóa đường tim rời (MEP_ELEC_TMC_TAM), giá đỡ (NTT_GIADO*) và nhãn chữ (MEP_ELEC_TMC_TEXT)
    /// thuộc riêng đoạn thân Thang Máng Cáp khi kỹ sư bấm DELETE hoặc lệnh ERASE chuẩn của AutoCAD.
    /// Bảo vệ tuyệt đối: KHÔNG bao giờ xóa Co 90°/45°, Tê, Chữ Thập, Trục đứng hay các đoạn máng khác.
    /// </summary>
    public static class TmcAutoEraseService
    {
        public const string AutoEraseAppDomainSlot = "TAIAI_TMC_AUTOERASE_V1";

        private static bool _enabled = false;
        private static int _internalDepth = 0;
        private static bool _isEraseCmdActive = false;
        private static Document _hookedDoc = null;
        private static readonly List<ErasedTmcSegmentSnapshot> _pendingSegments = new List<ErasedTmcSegmentSnapshot>();
        private static readonly List<ErasedTmcJunctionSnapshot> _pendingJunctions = new List<ErasedTmcJunctionSnapshot>();

        private class ErasedTmcJunctionSnapshot
        {
            public Point3d CenterPt;
            public double SearchRadiusMm;
        }

        private class ErasedTmcSegmentSnapshot
        {
            public Point3d StartPt;
            public Point3d EndPt;
            public Vector3d Dir;
            public double LengthMm;
            public double WidthMm;
        }

        private class InternalScopeToken : IDisposable
        {
            private bool _disposed = false;
            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                if (_internalDepth > 0) _internalDepth--;
            }
        }

        public static bool IsEnabled
        {
            get { return _enabled; }
        }

        public static IDisposable BeginInternalScope()
        {
            _internalDepth++;
            return new InternalScopeToken();
        }

        public static void SetEnabled(bool enabled)
        {
            _enabled = enabled;
            try
            {
                AppDomain.CurrentDomain.SetData(AutoEraseAppDomainSlot, enabled ? "1" : "0");
            }
            catch { }

            try
            {
                Application.DocumentManager.DocumentActivated -= OnDocumentActivated;
                if (enabled)
                {
                    Application.DocumentManager.DocumentActivated += OnDocumentActivated;
                    HookDocument(Application.DocumentManager.MdiActiveDocument);
                }
                else
                {
                    UnhookDocument();
                }
            }
            catch { }
        }

        public static void ForceUnhookAll()
        {
            _enabled = false;
            _isEraseCmdActive = false;
            _pendingSegments.Clear();
            _pendingJunctions.Clear();
            try { Application.DocumentManager.DocumentActivated -= OnDocumentActivated; } catch { }
            UnhookDocument();
        }

        private static void OnDocumentActivated(object sender, DocumentCollectionEventArgs e)
        {
            if (!_enabled || e == null || e.Document == null) return;
            HookDocument(e.Document);
        }

        private static void HookDocument(Document doc)
        {
            if (doc == null) return;
            if (object.ReferenceEquals(_hookedDoc, doc)) return;
            UnhookDocument();

            try
            {
                _hookedDoc = doc;
                _hookedDoc.CommandWillStart += OnCommandWillStart;
                _hookedDoc.CommandEnded += OnCommandEnded;
                _hookedDoc.CommandCancelled += OnCommandCancelled;
                _hookedDoc.CommandFailed += OnCommandCancelled;
                _hookedDoc.Database.ObjectErased += OnObjectErased;
            }
            catch { }
        }

        private static void UnhookDocument()
        {
            if (_hookedDoc == null) return;
            try
            {
                _hookedDoc.CommandWillStart -= OnCommandWillStart;
                _hookedDoc.CommandEnded -= OnCommandEnded;
                _hookedDoc.CommandCancelled -= OnCommandCancelled;
                _hookedDoc.CommandFailed -= OnCommandCancelled;
                if (_hookedDoc.Database != null)
                {
                    _hookedDoc.Database.ObjectErased -= OnObjectErased;
                }
            }
            catch { }
            _hookedDoc = null;
        }

        private static void OnCommandWillStart(object sender, CommandEventArgs e)
        {
            if (!_enabled || _internalDepth > 0 || e == null) return;
            string cmd = (e.GlobalCommandName ?? "").ToUpperInvariant();
            if (cmd == "ERASE" || cmd == "DELETE")
            {
                _isEraseCmdActive = true;
                _pendingSegments.Clear();
                _pendingJunctions.Clear();
            }
        }

        private static void OnCommandCancelled(object sender, CommandEventArgs e)
        {
            _isEraseCmdActive = false;
            _pendingSegments.Clear();
            _pendingJunctions.Clear();
        }

        private static string GetEffectiveBlockNameSafe(BlockReference br, Transaction tr)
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

        private static void OnObjectErased(object sender, ObjectErasedEventArgs e)
        {
            if (!_enabled || !_isEraseCmdActive || _internalDepth > 0 || e == null || !e.Erased || e.DBObject == null)
                return;

            try
            {
                BlockReference br = e.DBObject as BlockReference;
                if (br == null) return;
                Database db = br.Database;
                if (db == null) return;

                string bnUpper = "";
                using (Transaction tr = db.TransactionManager.StartOpenCloseTransaction())
                {
                    bnUpper = GetEffectiveBlockNameSafe(br, tr).ToUpperInvariant();
                    tr.Commit();
                }

                if (string.IsNullOrEmpty(bnUpper)) return;
                // Nếu xóa phụ kiện Tê hoặc Chữ Thập phẳng -> ghi nhận để tự động hàn liền 2 máng thẳng hàng 2 bên!
                if ((bnUpper.Contains("TEE") || bnUpper.Contains("CROSS")) &&
                    !bnUpper.Contains("WALL") && !bnUpper.Contains("VTEE") && !bnUpper.Contains("RISER"))
                {
                    Point3d jCenter = new Point3d(br.Position.X, br.Position.Y, 0.0);
                    double searchR = 450.0;
                    try
                    {
                        Extents3d ext = br.GeometricExtents;
                        jCenter = new Point3d(
                            (ext.MinPoint.X + ext.MaxPoint.X) * 0.5,
                            (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5,
                            0.0);
                        double span = Math.Max(ext.MaxPoint.X - ext.MinPoint.X, ext.MaxPoint.Y - ext.MinPoint.Y);
                        searchR = Math.Max(350.0, span * 0.85);
                    }
                    catch { }
                    _pendingJunctions.Add(new ErasedTmcJunctionSnapshot
                    {
                        CenterPt = jCenter,
                        SearchRadiusMm = searchR
                    });
                    return;
                }

                // Loại trừ phụ kiện khác (Co, Côn thu, Giá đỡ, Trục đứng)
                if (bnUpper.Contains("ELBOW") || bnUpper.Contains("TEE") || bnUpper.Contains("CROSS") ||
                    bnUpper.Contains("REDUCER") || bnUpper.Contains("GIADO") || bnUpper.Contains("WALL"))
                    return;

                double segW = 0.0;
                double segL = 0.0;
                Match m = Regex.Match(bnUpper, @"^NTT_(TRAY|TRUNKING|LADDER)_(\d+)X(\d+)$");
                if (m.Success)
                {
                    double.TryParse(m.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out segW);
                    double.TryParse(m.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out segL);
                    segL *= Math.Abs(br.ScaleFactors.X);
                    segW *= Math.Abs(br.ScaleFactors.Y);
                }
                else if (bnUpper == "NTT_CABLE_TRAY" || bnUpper == "NTT_LADDER" ||
                         bnUpper.Contains("CABLE TRAY") || bnUpper.Contains("CABLE_TRAY") || bnUpper.Contains("TRUNKING"))
                {
                    double baseL = bnUpper.Contains("LADDER") ? 300.0 : 500.0;
                    segL = baseL * Math.Abs(br.ScaleFactors.X);
                    segW = 300.0 * Math.Abs(br.ScaleFactors.Y);
                    CableTrayParams xd;
                    if (CableTrayService.TryReadTmcXData(br, out xd) && xd != null && xd.WidthMm > 10.0)
                    {
                        segW = xd.WidthMm;
                    }
                }
                else
                {
                    return;
                }

                if (segL < 10.0) return;
                if (segW < 50.0) segW = 300.0;

                Point3d p0 = new Point3d(br.Position.X, br.Position.Y, 0.0);
                Vector3d dir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                Point3d p1 = p0 + dir * segL;

                _pendingSegments.Add(new ErasedTmcSegmentSnapshot
                {
                    StartPt = p0,
                    EndPt = p1,
                    Dir = dir,
                    LengthMm = segL,
                    WidthMm = segW
                });
            }
            catch { }
        }

        private static void OnCommandEnded(object sender, CommandEventArgs e)
        {
            if (!_isEraseCmdActive) return;
            _isEraseCmdActive = false;

            if (!_enabled || _internalDepth > 0 || (_pendingSegments.Count == 0 && _pendingJunctions.Count == 0) || _hookedDoc == null)
            {
                _pendingSegments.Clear();
                _pendingJunctions.Clear();
                return;
            }

            List<ErasedTmcSegmentSnapshot> snapshots = new List<ErasedTmcSegmentSnapshot>(_pendingSegments);
            List<ErasedTmcJunctionSnapshot> juncSnapshots = new List<ErasedTmcJunctionSnapshot>(_pendingJunctions);
            _pendingSegments.Clear();
            _pendingJunctions.Clear();

            Document doc = _hookedDoc;
            Database db = doc.Database;
            if (db == null) return;

            if (snapshots.Count > 0)
            {
            using (BeginInternalScope())
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                try
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    List<ObjectId> toErase = new List<ObjectId>();

                    foreach (ObjectId oid in ms)
                    {
                        if (!oid.IsValid || oid.IsErased) continue;
                        Entity ent = tr.GetObject(oid, OpenMode.ForRead, false) as Entity;
                        if (ent == null || ent.IsErased) continue;

                        // 1. Đường tim rời trên layer MEP_ELEC_TMC_TAM
                        Line ln = ent as Line;
                        if (ln != null && string.Equals(ln.Layer, CableTrayService.LayerElecTmcCenterline, StringComparison.OrdinalIgnoreCase))
                        {
                            Point3d lp1 = new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0.0);
                            Point3d lp2 = new Point3d(ln.EndPoint.X, ln.EndPoint.Y, 0.0);
                            Vector3d lv = lp2 - lp1;
                            if (lv.Length < 5.0) continue;
                            Vector3d lDir = lv.GetNormal();

                            for (int s = 0; s < snapshots.Count; s++)
                            {
                                ErasedTmcSegmentSnapshot seg = snapshots[s];
                                if (Math.Abs(lDir.DotProduct(seg.Dir)) < 0.98) continue;
                                Vector3d norm = new Vector3d(-seg.Dir.Y, seg.Dir.X, 0.0);

                                Vector3d r1 = lp1 - seg.StartPt;
                                Vector3d r2 = lp2 - seg.StartPt;
                                double t1 = r1.DotProduct(seg.Dir);
                                double t2 = r2.DotProduct(seg.Dir);
                                double d1 = Math.Abs(r1.DotProduct(norm));
                                double d2 = Math.Abs(r2.DotProduct(norm));

                                if (d1 <= 20.0 && d2 <= 20.0 &&
                                    t1 >= -30.0 && t1 <= seg.LengthMm + 30.0 &&
                                    t2 >= -30.0 && t2 <= seg.LengthMm + 30.0)
                                {
                                    toErase.Add(oid);
                                    break;
                                }
                            }
                            continue;
                        }

                        // 2. Giá đỡ NTT_GIADO* thuộc đúng đoạn máng bị xóa
                        BlockReference br = ent as BlockReference;
                        if (br != null)
                        {
                            string bnU = GetEffectiveBlockNameSafe(br, tr).ToUpperInvariant();
                            if (bnU.Contains("GIADO"))
                            {
                                Point3d bp = new Point3d(br.Position.X, br.Position.Y, 0.0);
                                Vector3d bDir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                                for (int s = 0; s < snapshots.Count; s++)
                                {
                                    ErasedTmcSegmentSnapshot seg = snapshots[s];
                                    if (Math.Abs(bDir.DotProduct(seg.Dir)) > 0.25) continue; // Giá đỡ luôn vuông góc thân máng
                                    Vector3d norm = new Vector3d(-seg.Dir.Y, seg.Dir.X, 0.0);
                                    Vector3d rel = bp - seg.StartPt;
                                    double t = rel.DotProduct(seg.Dir);
                                    double d = Math.Abs(rel.DotProduct(norm));
                                    if (d <= 25.0 && t >= -25.0 && t <= seg.LengthMm + 25.0)
                                    {
                                        toErase.Add(oid);
                                        break;
                                    }
                                }
                            }
                            continue;
                        }

                        // 3. Nhãn chữ MText trên layer MEP_ELEC_TMC_TEXT thuộc riêng đoạn máng bị xóa
                        MText mt = ent as MText;
                        if (mt != null && string.Equals(mt.Layer, CableTrayService.LayerElecTmcText, StringComparison.OrdinalIgnoreCase))
                        {
                            Point3d mp = new Point3d(mt.Location.X, mt.Location.Y, 0.0);
                            Vector3d mDir = new Vector3d(Math.Cos(mt.Rotation), Math.Sin(mt.Rotation), 0.0).GetNormal();
                            for (int s = 0; s < snapshots.Count; s++)
                            {
                                ErasedTmcSegmentSnapshot seg = snapshots[s];
                                if (Math.Abs(mDir.DotProduct(seg.Dir)) < 0.90) continue;
                                Vector3d norm = new Vector3d(-seg.Dir.Y, seg.Dir.X, 0.0);
                                Vector3d rel = mp - seg.StartPt;
                                double t = rel.DotProduct(seg.Dir);
                                double d = Math.Abs(rel.DotProduct(norm));
                                double maxPerp = seg.WidthMm * 0.5 + Math.Max(140.0, mt.TextHeight * 0.85);
                                if (d <= maxPerp && t >= -60.0 && t <= seg.LengthMm + 60.0)
                                {
                                    toErase.Add(oid);
                                    break;
                                }
                            }
                        }
                    }

                    for (int i = 0; i < toErase.Count; i++)
                    {
                        try
                        {
                            DBObject obj = tr.GetObject(toErase[i], OpenMode.ForWrite, false);
                            if (obj != null && !obj.IsErased) obj.Erase(true);
                        }
                        catch { }
                    }

                    tr.Commit();
                }
                catch { }
            }
            }

            // Tự động hàn liền 2 đoạn máng thẳng hàng 2 phía sau khi xóa Tê / Chữ Thập
            if (juncSnapshots.Count > 0)
            {
                using (BeginInternalScope())
                {
                    for (int j = 0; j < juncSnapshots.Count; j++)
                    {
                        try
                        {
                            CableTrayService.TryAutoHealCollinearTraysAroundPoint(doc, juncSnapshots[j].CenterPt, juncSnapshots[j].SearchRadiusMm);
                        }
                        catch { }
                    }
                }
            }
        }
    }
}
