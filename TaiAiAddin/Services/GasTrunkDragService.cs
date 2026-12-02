using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using AcPolyline = Autodesk.AutoCAD.DatabaseServices.Polyline;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace TaiAiAddin.Services
{
    public static class GasTrunkDragService
    {
        private class BranchAttachment
        {
            public ObjectId PipeId;
            public ObjectId LabelId;
            public ObjectId RefnetId;
            public bool IsFromRefnet;
            public bool IsUpstreamRiser;
            public bool MovingAtStart;
            public Point3d MovingEndOrig;
            public Point3d FixedEndPt;
            public Point3d RefnetInletOrig;
            public Vector3d RefnetDir;
            public Vector3d RefnetBaseNorm;
            public Vector3d RefnetPerpDir;
            public double OrigRefnetSign;
            public double PipeKw;
            public string Layer;
            public short ColorIndex;
            public bool IsLegacyLine;
        }

        private class TrunkNetworkModel
        {
            public Vector3d TrunkDir;
            public Vector3d TrunkNormal;
            public string PipeLayer;
            public short PipeColor;
            public double TextHeight;
            public List<ObjectId> TrunkPipeIds = new List<ObjectId>();
            public List<ObjectId> TrunkRefnetIds = new List<ObjectId>();
            public List<ObjectId> TrunkLabelIds = new List<ObjectId>();
            public List<BranchAttachment> Branches = new List<BranchAttachment>();
        }

        private class FcuSnapshot
        {
            public Point3d PortPt;
            public Matrix3d BlockTransform;
            public double MinX, MinY, MaxX, MaxY;
            public bool HasBounds;
        }

        private class RefnetSnapshot
        {
            public Point3d Position;
            public double Rotation;
            public double ScaleY;
        }

        private class PipeEndSnapshot
        {
            public Point3d StartPt;
            public Point3d EndPt;
            public string Layer;
        }

        private static bool _autoFollowEnabled = false;
        private static bool _isInternalUpdating = false;
        private static bool _isMoveCmdActive = false;
        private static bool _isEraseCmdActive = false;
        private static Document _hookedDoc = null;
        private static Dictionary<ObjectId, Point3d> _preMoveStarts = new Dictionary<ObjectId, Point3d>();
        private static HashSet<ObjectId> _modifiedGasPipes = new HashSet<ObjectId>();
        private static Dictionary<ObjectId, FcuSnapshot> _preMoveFcus = new Dictionary<ObjectId, FcuSnapshot>();
        private static HashSet<ObjectId> _modifiedFcus = new HashSet<ObjectId>();
        private static Dictionary<ObjectId, RefnetSnapshot> _preMoveRefnets = new Dictionary<ObjectId, RefnetSnapshot>();
        private static HashSet<ObjectId> _modifiedRefnets = new HashSet<ObjectId>();
        private static Dictionary<ObjectId, PipeEndSnapshot> _preErasePipes = new Dictionary<ObjectId, PipeEndSnapshot>();
        private static HashSet<ObjectId> _erasedFcus = new HashSet<ObjectId>();
        private static HashSet<ObjectId> _erasedPipes = new HashSet<ObjectId>();

        public const string AutoFollowAppDomainSlot = "TAIAI_AUTOFOLLOW_ENABLED_V3";

        public static bool IsAutoFollowEnabled
        {
            get { return _autoFollowEnabled; }
        }

        public static void SetAutoFollowEnabled(bool enabled)
        {
            _autoFollowEnabled = enabled;
            try
            {
                AppDomain.CurrentDomain.SetData(AutoFollowAppDomainSlot, enabled ? "1" : "0");
            }
            catch { }

            try
            {
                Application.DocumentManager.DocumentActivated -= OnDocumentActivated;
                if (enabled) Application.DocumentManager.DocumentActivated += OnDocumentActivated;
            }
            catch { }

            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (enabled)
            {
                HookDocument(doc);
            }
            else
            {
                UnhookDocument();
            }
        }

        private static void OnDocumentActivated(object sender, DocumentCollectionEventArgs e)
        {
            if (!_autoFollowEnabled || e == null || e.Document == null) return;
            HookDocument(e.Document);
        }

        /// <summary>
        /// Gỡ sạch toàn bộ event hook của bản assembly cũ khi Hot-Reload V3 nạp bản mới (chống Zombie Hooks).
        /// </summary>
        public static void ForceUnhookAll()
        {
            _autoFollowEnabled = false;
            try { Application.DocumentManager.DocumentActivated -= OnDocumentActivated; } catch { }
            UnhookDocument();
        }

        private static void HookDocument(Document doc)
        {
            if (doc == null) return;
            if (_hookedDoc == doc) return;
            UnhookDocument();
            _hookedDoc = doc;
            try
            {
                _hookedDoc.CommandWillStart += OnCommandWillStart;
                _hookedDoc.CommandEnded += OnCommandEnded;
                _hookedDoc.CommandCancelled += OnCommandCancelled;
                _hookedDoc.Database.ObjectModified += OnObjectModified;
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
                if (_hookedDoc.Database != null)
                {
                    _hookedDoc.Database.ObjectModified -= OnObjectModified;
                    _hookedDoc.Database.ObjectErased -= OnObjectErased;
                }
            }
            catch { }
            _hookedDoc = null;
            ClearTrackingBuffers();
        }

        private static void ClearTrackingBuffers()
        {
            _isMoveCmdActive = false;
            _isEraseCmdActive = false;
            _preMoveStarts.Clear();
            _modifiedGasPipes.Clear();
            _preMoveFcus.Clear();
            _modifiedFcus.Clear();
            _preMoveRefnets.Clear();
            _modifiedRefnets.Clear();
            _preErasePipes.Clear();
            _erasedFcus.Clear();
            _erasedPipes.Clear();
        }

        private static bool IsCandidateFcuBlock(Transaction tr, BlockReference bref)
        {
            if (bref == null || bref.IsErased) return false;
            string name = GetBlockEffectiveNameLocal(tr, bref);
            if (string.IsNullOrEmpty(name)) return false;
            string upper = name.ToUpperInvariant();
            if (upper.IndexOf("BOCHIAGA", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (upper.IndexOf("BO_CHIA", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (upper.IndexOf("KHRQ", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (upper.IndexOf("REFNET", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (upper.IndexOf("TRUCONGDONG", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return true;
        }

        private static string GetBlockEffectiveNameLocal(Transaction tr, BlockReference bref)
        {
            try
            {
                if (bref.IsDynamicBlock && !bref.DynamicBlockTableRecord.IsNull)
                {
                    BlockTableRecord dyn = tr.GetObject(bref.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (dyn != null && !string.IsNullOrEmpty(dyn.Name)) return dyn.Name;
                }
            }
            catch { }
            return bref.Name ?? "";
        }

        private static bool IsRefnetBlockLocal(Transaction tr, BlockReference bref)
        {
            if (bref == null || bref.IsErased) return false;
            if (string.Equals(bref.Layer, HvacService.LayerHvacRefnet, StringComparison.OrdinalIgnoreCase)) return true;
            string name = GetBlockEffectiveNameLocal(tr, bref);
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("BOCHIAGA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("BO_CHIA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("KHRQ", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void OnCommandWillStart(object sender, CommandEventArgs e)
        {
            if (!_autoFollowEnabled || _isInternalUpdating || e == null) return;
            string cmd = (e.GlobalCommandName ?? "").ToUpperInvariant();
            bool isMove = (cmd == "MOVE" || cmd == "STRETCH" || cmd == "ROTATE" || cmd == "MIRROR" ||
                           cmd == "GRIP_MOVE" || cmd == "GRIP_STRETCH" || cmd == "GRIP_ROTATE" || cmd == "GRIP_MIRROR");
            bool isErase = (cmd == "ERASE" || cmd == "DELETE");
            if (!isMove && !isErase) return;

            Document doc = sender as Document;
            if (doc == null) return;

            ClearTrackingBuffers();
            _isMoveCmdActive = isMove;
            _isEraseCmdActive = isErase;

            try
            {
                Database db = doc.Database;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    foreach (ObjectId id in ms)
                    {
                        string dxf = id.ObjectClass.DxfName;
                        if (dxf == "LWPOLYLINE" || dxf == "LINE")
                        {
                            Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                            if (ent == null || ent.IsErased || !HvacService.IsGasPipeLayer(ent.Layer)) continue;
                            Point3d pStart, pEnd;
                            if (!GetPipeEndpoints2D(ent, out pStart, out pEnd)) continue;
                            _preMoveStarts[id] = pStart;
                            if (isErase)
                            {
                                _preErasePipes[id] = new PipeEndSnapshot
                                {
                                    StartPt = pStart,
                                    EndPt = pEnd,
                                    Layer = ent.Layer
                                };
                            }
                        }
                        else if (dxf == "INSERT")
                        {
                            BlockReference bref = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                            if (bref == null || bref.IsErased) continue;
                            if (IsRefnetBlockLocal(tr, bref))
                            {
                                _preMoveRefnets[id] = new RefnetSnapshot
                                {
                                    Position = new Point3d(bref.Position.X, bref.Position.Y, 0.0),
                                    Rotation = bref.Rotation,
                                    ScaleY = bref.ScaleFactors.Y
                                };
                                continue;
                            }
                            if (!IsCandidateFcuBlock(tr, bref)) continue;
                            Point3d portPt;
                            Vector3d portDir;
                            HvacService.GetIndoorUnitGasPort(tr, bref, out portPt, out portDir);
                            FcuSnapshot snap = new FcuSnapshot
                            {
                                PortPt = new Point3d(portPt.X, portPt.Y, 0.0),
                                BlockTransform = bref.BlockTransform,
                                HasBounds = false
                            };
                            try
                            {
                                Extents3d ext = bref.GeometricExtents;
                                snap.MinX = ext.MinPoint.X;
                                snap.MinY = ext.MinPoint.Y;
                                snap.MaxX = ext.MaxPoint.X;
                                snap.MaxY = ext.MaxPoint.Y;
                                snap.HasBounds = true;
                            }
                            catch { }
                            _preMoveFcus[id] = snap;
                        }
                    }
                    tr.Commit();
                }
            }
            catch { }
        }

        private static void OnObjectModified(object sender, ObjectEventArgs e)
        {
            if (!_autoFollowEnabled || !_isMoveCmdActive || _isInternalUpdating || e == null || e.DBObject == null) return;
            Entity ent = e.DBObject as Entity;
            if (ent == null || ent.IsErased) return;
            if ((ent is AcPolyline || ent is Line) && HvacService.IsGasPipeLayer(ent.Layer))
            {
                _modifiedGasPipes.Add(ent.ObjectId);
            }
            else if (ent is BlockReference)
            {
                if (_preMoveFcus.ContainsKey(ent.ObjectId)) _modifiedFcus.Add(ent.ObjectId);
                else if (_preMoveRefnets.ContainsKey(ent.ObjectId)) _modifiedRefnets.Add(ent.ObjectId);
            }
        }

        private static void OnObjectErased(object sender, ObjectErasedEventArgs e)
        {
            if (!_autoFollowEnabled || !_isEraseCmdActive || _isInternalUpdating || e == null || !e.Erased || e.DBObject == null) return;
            ObjectId id = e.DBObject.ObjectId;
            if (_preMoveFcus.ContainsKey(id))
            {
                _erasedFcus.Add(id);
            }
            else if (_preErasePipes.ContainsKey(id))
            {
                _erasedPipes.Add(id);
            }
        }

        private static void OnCommandCancelled(object sender, CommandEventArgs e)
        {
            ClearTrackingBuffers();
        }

        private static void OnCommandEnded(object sender, CommandEventArgs e)
        {
            if (!_autoFollowEnabled || (!_isMoveCmdActive && !_isEraseCmdActive) || _isInternalUpdating) return;
            bool wasErase = _isEraseCmdActive;
            bool wasMove = _isMoveCmdActive;

            Document doc = sender as Document;
            if (doc == null)
            {
                ClearTrackingBuffers();
                return;
            }

            List<ObjectId> movedPipeIds = new List<ObjectId>(_modifiedGasPipes);
            Dictionary<ObjectId, Point3d> savedStarts = new Dictionary<ObjectId, Point3d>(_preMoveStarts);
            HashSet<ObjectId> movedFcuSet = new HashSet<ObjectId>(_modifiedFcus);
            Dictionary<ObjectId, FcuSnapshot> savedFcus = new Dictionary<ObjectId, FcuSnapshot>(_preMoveFcus);
            HashSet<ObjectId> movedRefnetSet = new HashSet<ObjectId>(_modifiedRefnets);
            Dictionary<ObjectId, RefnetSnapshot> savedRefnets = new Dictionary<ObjectId, RefnetSnapshot>(_preMoveRefnets);
            List<ObjectId> erasedFcuIds = new List<ObjectId>(_erasedFcus);
            List<ObjectId> erasedPipeIds = new List<ObjectId>(_erasedPipes);
            Dictionary<ObjectId, PipeEndSnapshot> savedErasePipes = new Dictionary<ObjectId, PipeEndSnapshot>(_preErasePipes);

            ClearTrackingBuffers();

            if (wasErase)
            {
                // Quét trực tiếp id.IsErased trên toàn bộ snapshot trước lệnh (không phụ thuộc OnObjectErased)
                HashSet<ObjectId> erasedFcuSet = new HashSet<ObjectId>(erasedFcuIds);
                HashSet<ObjectId> erasedPipeSet = new HashSet<ObjectId>(erasedPipeIds);
                foreach (ObjectId id in savedFcus.Keys)
                {
                    if (id.IsErased) erasedFcuSet.Add(id);
                }
                foreach (ObjectId id in savedErasePipes.Keys)
                {
                    if (id.IsErased) erasedPipeSet.Add(id);
                }

                erasedFcuIds = new List<ObjectId>(erasedFcuSet);
                erasedPipeIds = new List<ObjectId>(erasedPipeSet);
                if (erasedFcuIds.Count == 0 && erasedPipeIds.Count == 0) return;
                try
                {
                    _isInternalUpdating = true;
                    ApplyPostEraseCleanupAndRecalc(doc, erasedFcuIds, erasedPipeIds, savedFcus, savedErasePipes);
                }
                catch (Exception ex)
                {
                    try
                    {
                        if (doc.Editor != null)
                            doc.Editor.WriteMessage(string.Format("\n[ĐHKK - AutoRecalc LỖI] {0}\n", ex.Message));
                    }
                    catch { }
                }
                finally
                {
                    _isInternalUpdating = false;
                }
                return;
            }

            if (!wasMove) return;

            // Quét đối chiếu trực tiếp BlockTransform của FCU & vị trí bộ chia NTT-BOCHIAGA (không bỏ sót khi kéo Grip)
            try
            {
                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    foreach (KeyValuePair<ObjectId, FcuSnapshot> kv in savedFcus)
                    {
                        if (movedFcuSet.Contains(kv.Key)) continue;
                        BlockReference br = tr.GetObject(kv.Key, OpenMode.ForRead) as BlockReference;
                        if (br == null || br.IsErased) continue;
                        if (!br.BlockTransform.IsEqualTo(kv.Value.BlockTransform, new Tolerance(1e-3, 1.0)))
                        {
                            movedFcuSet.Add(kv.Key);
                        }
                    }
                    foreach (KeyValuePair<ObjectId, RefnetSnapshot> kv in savedRefnets)
                    {
                        if (movedRefnetSet.Contains(kv.Key)) continue;
                        BlockReference br = tr.GetObject(kv.Key, OpenMode.ForRead) as BlockReference;
                        if (br == null || br.IsErased) continue;
                        Point3d curPos = new Point3d(br.Position.X, br.Position.Y, 0.0);
                        if (curPos.DistanceTo(kv.Value.Position) > 2.0)
                        {
                            movedRefnetSet.Add(kv.Key);
                        }
                    }
                    tr.Commit();
                }
            }
            catch { }

            List<ObjectId> movedFcuIds = new List<ObjectId>(movedFcuSet);
            List<ObjectId> movedRefnetIds = new List<ObjectId>(movedRefnetSet);
            if (movedPipeIds.Count == 0 && movedFcuIds.Count == 0 && movedRefnetIds.Count == 0) return;

            try
            {
                _isInternalUpdating = true;
                if (movedPipeIds.Count > 0)
                {
                    ApplyPostMoveFollow(doc, movedPipeIds, savedStarts);
                }
                else if (movedRefnetIds.Count > 0)
                {
                    ApplyPostMoveRefnetFollow(doc, movedRefnetIds, savedRefnets);
                }
                if (movedFcuIds.Count > 0)
                {
                    ApplyPostMoveFcuFollow(doc, movedFcuIds, savedFcus);
                }
            }
            catch (Exception ex)
            {
                try
                {
                    if (doc.Editor != null)
                        doc.Editor.WriteMessage(string.Format("\n[ĐHKK - AutoFollow LỖI] {0}\n", ex.Message));
                }
                catch { }
            }
            finally
            {
                _isInternalUpdating = false;
            }
        }

        private static void ApplyPostMoveFollow(Document doc, List<ObjectId> movedIds, Dictionary<ObjectId, Point3d> savedStarts)
        {
            Database db = doc.Database;
            using (DocumentLock docLock = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    ObjectId seedId = ObjectId.Null;
                    Vector3d delta = new Vector3d(0, 0, 0);

                    for (int i = 0; i < movedIds.Count; i++)
                    {
                        ObjectId id = movedIds[i];
                        if (!savedStarts.ContainsKey(id)) continue;
                        Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null || ent.IsErased) continue;
                        Point3d curStart = (ent is AcPolyline) ? ((AcPolyline)ent).StartPoint : ((Line)ent).StartPoint;
                        Vector3d d = new Point3d(curStart.X, curStart.Y, 0.0) - savedStarts[id];
                        if (d.Length > 2.0)
                        {
                            seedId = id;
                            delta = d;
                            break;
                        }
                    }

                    if (seedId.IsNull || delta.Length <= 2.0)
                    {
                        tr.Commit();
                        return;
                    }

                    // Tạm lùi các ống đã bị MOVE về vị trí trước khi MOVE để gom đúng mạng liên thông gốc, rồi dịch toàn cụm 1 lần
                    HashSet<ObjectId> alreadyMovedSet = new HashSet<ObjectId>(movedIds);
                    Matrix3d backMat = Matrix3d.Displacement(-delta);
                    foreach (ObjectId id in alreadyMovedSet)
                    {
                        if (!savedStarts.ContainsKey(id)) continue;
                        Entity ent = tr.GetObject(id, OpenMode.ForWrite, false) as Entity;
                        if (ent != null && !ent.IsErased)
                        {
                            ent.TransformBy(backMat);
                        }
                    }

                    TrunkNetworkModel net = CollectConnectedTrunkNetwork(db, tr, seedId, 200.0, savedStarts[seedId]);
                    if (net != null && (net.TrunkPipeIds.Count > 0 || net.Branches.Count > 0))
                    {
                        ApplyTrunkDisplacement(db, tr, net, delta);
                        doc.Editor.WriteMessage(string.Format(
                            "\n[ĐHKK - AutoFollow] ✓ Đã tự động kéo theo {0} bộ chia & co dãn {1} nhánh ống gas!",
                            net.TrunkRefnetIds.Count, net.Branches.Count));
                    }
                    else
                    {
                        // Nếu không phải tuyến chính thì trả lại vị trí sau MOVE
                        Matrix3d fwdMat = Matrix3d.Displacement(delta);
                        foreach (ObjectId id in alreadyMovedSet)
                        {
                            Entity ent = tr.GetObject(id, OpenMode.ForWrite, false) as Entity;
                            if (ent != null && !ent.IsErased) ent.TransformBy(fwdMat);
                        }
                    }

                    tr.Commit();
                }
            }
            doc.Editor.Regen();
        }

        private static bool GetPipeEndpoints2D(Entity ent, out Point3d pStart, out Point3d pEnd)
        {
            pStart = Point3d.Origin;
            pEnd = Point3d.Origin;
            if (ent is AcPolyline)
            {
                AcPolyline pl = (AcPolyline)ent;
                if (pl.NumberOfVertices < 2) return false;
                Point3d a = pl.StartPoint;
                Point3d b = pl.EndPoint;
                pStart = new Point3d(a.X, a.Y, 0.0);
                pEnd = new Point3d(b.X, b.Y, 0.0);
                return true;
            }
            if (ent is Line)
            {
                Line ln = (Line)ent;
                pStart = new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0.0);
                pEnd = new Point3d(ln.EndPoint.X, ln.EndPoint.Y, 0.0);
                return true;
            }
            return false;
        }

        private static Point3d GetAdjacentVertexToEndpoint(Entity ent, bool atEnd)
        {
            if (ent is AcPolyline)
            {
                AcPolyline pl = (AcPolyline)ent;
                int n = pl.NumberOfVertices;
                if (n < 2) return Point3d.Origin;
                Point3d p = atEnd ? pl.GetPoint3dAt(n - 2) : pl.GetPoint3dAt(1);
                return new Point3d(p.X, p.Y, 0.0);
            }
            if (ent is Line)
            {
                Line ln = (Line)ent;
                Point3d p = atEnd ? ln.StartPoint : ln.EndPoint;
                return new Point3d(p.X, p.Y, 0.0);
            }
            return Point3d.Origin;
        }

        private static void StretchPipeEndpoint(Entity ent, bool moveEndPoint, Point3d newPt)
        {
            if (ent is AcPolyline)
            {
                AcPolyline pl = (AcPolyline)ent;
                if (pl.NumberOfVertices < 2) return;
                int idx = moveEndPoint ? (pl.NumberOfVertices - 1) : 0;
                pl.SetPointAt(idx, new Point2d(newPt.X, newPt.Y));
            }
            else if (ent is Line)
            {
                Line ln = (Line)ent;
                if (moveEndPoint) ln.EndPoint = new Point3d(newPt.X, newPt.Y, ln.EndPoint.Z);
                else ln.StartPoint = new Point3d(newPt.X, newPt.Y, ln.StartPoint.Z);
            }
        }

        private static void RefreshPipeLabelAfterEdit(Entity pipeEnt, MText mt)
        {
            if (pipeEnt == null || pipeEnt.IsErased || mt == null || mt.IsErased) return;
            Point3d segA, segB;
            if (GetLongestStraightSegmentLocal(pipeEnt, out segA, out segB))
            {
                Point3d loc;
                double rot;
                ComputeReadablePoseLocal(segA, segB, mt.TextHeight > 0 ? mt.TextHeight : 200.0, out loc, out rot);
                mt.Location = loc;
                mt.Rotation = rot;
            }
        }

        private static AcPolyline ReplaceBranchWithFilletedPolyline(
            BlockTableRecord btr,
            Transaction tr,
            Entity oldEnt,
            List<Point3d> pts,
            double filletR)
        {
            AcPolyline newPl = new AcPolyline();
            PopulateFilletedPolyline(newPl, pts, filletR);
            if (newPl.NumberOfVertices < 2)
            {
                newPl.Dispose();
                return null;
            }

            newPl.Layer = oldEnt.Layer;
            newPl.Color = oldEnt.Color;
            btr.AppendEntity(newPl);
            tr.AddNewlyCreatedDBObject(newPl, true);

            try
            {
                ResultBuffer oldRb = oldEnt.GetXDataForApplication("NTT_HVAC_PIPE");
                if (oldRb != null)
                {
                    newPl.XData = oldRb;
                    oldRb.Dispose();
                }
            }
            catch { }

            oldEnt.Erase();
            return newPl;
        }

        /// <summary>
        /// Rule cứng toàn hệ thống: nếu đầu mút đoạn trục nối vào bộ chia kế bên -> tối thiểu 1000mm;
        /// nếu nối vào góc cua 90° / Trục đứng -> tối thiểu 500mm.
        /// </summary>
        private static double GetRequiredTrunkGapMm(List<BlockReference> allRefnets, ObjectId selfRefId, Point3d otherEndPt)
        {
            const double blockLen = 452.671;
            Point3d p2d = new Point3d(otherEndPt.X, otherEndPt.Y, 0.0);
            if (allRefnets != null)
            {
                for (int i = 0; i < allRefnets.Count; i++)
                {
                    BlockReference rb = allRefnets[i];
                    if (rb == null || rb.IsErased || rb.ObjectId == selfRefId) continue;
                    Vector3d rDir = new Vector3d(Math.Cos(rb.Rotation), Math.Sin(rb.Rotation), 0.0).GetNormal();
                    Point3d rIns = new Point3d(rb.Position.X, rb.Position.Y, 0.0);
                    Point3d rProj = rIns + rDir * blockLen;
                    if (p2d.DistanceTo(rIns) <= 80.0 || p2d.DistanceTo(rProj) <= 80.0)
                    {
                        return HvacService.MinRefnetToRefnetGapMm;
                    }
                }
            }
            return HvacService.MinRefnetToElbowGapMm;
        }

        /// <summary>
        /// Tự động trượt bộ chia NTT-BOCHIAGA dọc trục chính, co dãn 2 đoạn trục hai bên và vẽ lại nhánh ống gas
        /// khi kỹ sư kéo / xoay / lật 1 hoặc nhiều Block dàn lạnh (FCU) bằng lệnh gốc AutoCAD.
        /// </summary>
        private static void ApplyPostMoveFcuFollow(
            Document doc,
            List<ObjectId> movedFcuIds,
            Dictionary<ObjectId, FcuSnapshot> savedFcus)
        {
            Database db = doc.Database;
            int updatedBranches = 0;
            int slidRefnets = 0;

            using (DocumentLock docLock = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    List<Entity> allPipes = new List<Entity>();
                    List<BlockReference> allRefnets = new List<BlockReference>();
                    List<MText> allLabels = new List<MText>();

                    foreach (ObjectId id in ms)
                    {
                        string dxf = id.ObjectClass.DxfName;
                        if (dxf == "LWPOLYLINE" || dxf == "LINE")
                        {
                            Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                            if (ent != null && !ent.IsErased && HvacService.IsGasPipeLayer(ent.Layer))
                            {
                                allPipes.Add(ent);
                            }
                        }
                        else if (dxf == "INSERT")
                        {
                            BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                            if (br != null && !br.IsErased &&
                                (string.Equals(br.Layer, HvacService.LayerHvacRefnet, StringComparison.OrdinalIgnoreCase) ||
                                 GetBlockEffectiveNameLocal(tr, br).IndexOf("BOCHIAGA", StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                allRefnets.Add(br);
                            }
                        }
                        else if (dxf == "MTEXT")
                        {
                            MText mt = tr.GetObject(id, OpenMode.ForRead) as MText;
                            if (mt != null && !mt.IsErased && mt.Text != null && mt.Text.IndexOf("Ø", StringComparison.Ordinal) >= 0)
                            {
                                allLabels.Add(mt);
                            }
                        }
                    }

                    HashSet<ObjectId> usedLabels = new HashSet<ObjectId>();
                    const double blockLen = 452.671;
                    const double minTrunkClear = 150.0;

                    for (int f = 0; f < movedFcuIds.Count; f++)
                    {
                        ObjectId fcuId = movedFcuIds[f];
                        if (!savedFcus.ContainsKey(fcuId)) continue;
                        BlockReference fcuBr = tr.GetObject(fcuId, OpenMode.ForRead) as BlockReference;
                        if (fcuBr == null || fcuBr.IsErased) continue;

                        FcuSnapshot snap = savedFcus[fcuId];
                        Point3d oldPort = snap.PortPt;
                        Point3d newPortFromNode;
                        Vector3d newPortDir;
                        HvacService.GetIndoorUnitGasPort(tr, fcuBr, out newPortFromNode, out newPortDir);
                        newPortFromNode = new Point3d(newPortFromNode.X, newPortFromNode.Y, 0.0);

                        Matrix3d deltaMat = fcuBr.BlockTransform * snap.BlockTransform.Inverse();

                        // 1. Tìm nhánh ống gas nối vào oldPort (<= 300mm) hoặc chạm khung bao FCU cũ (lề 220mm)
                        Entity branchEnt = null;
                        bool oldPortAtEnd = true;
                        double bestDist = 300.0;
                        Point3d anchorPt = Point3d.Origin;
                        Point3d matchedOldEndPt = oldPort;
                        bool matchedByNode = false;

                        for (int i = 0; i < allPipes.Count; i++)
                        {
                            Entity pe = allPipes[i];
                            if (pe == null || pe.IsErased) continue;
                            Point3d ps, pePt;
                            if (!GetPipeEndpoints2D(pe, out ps, out pePt)) continue;

                            double dStart = ps.DistanceTo(oldPort);
                            double dEnd = pePt.DistanceTo(oldPort);
                            if (dStart < bestDist)
                            {
                                bestDist = dStart;
                                branchEnt = pe;
                                oldPortAtEnd = false;
                                anchorPt = pePt;
                                matchedOldEndPt = ps;
                                matchedByNode = (dStart <= 120.0);
                            }
                            if (dEnd < bestDist)
                            {
                                bestDist = dEnd;
                                branchEnt = pe;
                                oldPortAtEnd = true;
                                anchorPt = ps;
                                matchedOldEndPt = pePt;
                                matchedByNode = (dEnd <= 120.0);
                            }
                        }

                        // Fallback: nếu đầu ống cắm ở cạnh khác trên thân FCU (như vẽ tay bằng VG), tìm theo khung bao Extents3d
                        if (branchEnt == null && snap.HasBounds)
                        {
                            double margin = 220.0;
                            double bestBoxDist = double.MaxValue;
                            Point3d boxCenter = new Point3d((snap.MinX + snap.MaxX) * 0.5, (snap.MinY + snap.MaxY) * 0.5, 0.0);
                            for (int i = 0; i < allPipes.Count; i++)
                            {
                                Entity pe = allPipes[i];
                                if (pe == null || pe.IsErased) continue;
                                Point3d ps, pePt;
                                if (!GetPipeEndpoints2D(pe, out ps, out pePt)) continue;

                                bool sIn = (ps.X >= snap.MinX - margin && ps.X <= snap.MaxX + margin &&
                                            ps.Y >= snap.MinY - margin && ps.Y <= snap.MaxY + margin);
                                bool eIn = (pePt.X >= snap.MinX - margin && pePt.X <= snap.MaxX + margin &&
                                            pePt.Y >= snap.MinY - margin && pePt.Y <= snap.MaxY + margin);

                                if (sIn)
                                {
                                    double dc = ps.DistanceTo(boxCenter);
                                    if (dc < bestBoxDist)
                                    {
                                        bestBoxDist = dc;
                                        branchEnt = pe;
                                        oldPortAtEnd = false;
                                        anchorPt = pePt;
                                        matchedOldEndPt = ps;
                                        matchedByNode = false;
                                    }
                                }
                                if (eIn)
                                {
                                    double dc = pePt.DistanceTo(boxCenter);
                                    if (dc < bestBoxDist)
                                    {
                                        bestBoxDist = dc;
                                        branchEnt = pe;
                                        oldPortAtEnd = true;
                                        anchorPt = ps;
                                        matchedOldEndPt = pePt;
                                        matchedByNode = false;
                                    }
                                }
                            }
                        }

                        if (branchEnt == null) continue;

                        // Tính điểm cổng đích mới chính xác 100% theo NODE_COPPER hoặc phép biến đổi BlockTransform
                        Point3d newPort;
                        if (matchedByNode)
                        {
                            newPort = newPortFromNode;
                        }
                        else
                        {
                            Point3d transformed = matchedOldEndPt.TransformBy(deltaMat);
                            newPort = new Point3d(transformed.X, transformed.Y, 0.0);
                        }
                        if (newPort.DistanceTo(matchedOldEndPt) < 2.0) continue;

                        // Tìm nhãn MText của nhánh trước khi thay thế
                        MText branchLabel = FindClosestLabel(branchEnt, allLabels, usedLabels);
                        if (branchLabel != null) usedLabels.Add(branchLabel.ObjectId);

                        // 2. Xác định đầu anchorPt nối vào cổng nhánh hay cổng thẳng của bộ chia NTT-BOCHIAGA
                        BlockReference matchedRefnet = null;
                        bool isFromBranchPort = false;
                        double bestRefDist = 130.0;

                        for (int r = 0; r < allRefnets.Count; r++)
                        {
                            BlockReference rb = allRefnets[r];
                            if (rb == null || rb.IsErased) continue;
                            Vector3d rDir = new Vector3d(Math.Cos(rb.Rotation), Math.Sin(rb.Rotation), 0.0).GetNormal();
                            Vector3d rBaseNorm = new Vector3d(-rDir.Y, rDir.X, 0.0);
                            double rSign = (rb.ScaleFactors.Y >= 0.0) ? 1.0 : -1.0;
                            Point3d rIns = new Point3d(rb.Position.X, rb.Position.Y, 0.0);
                            Point3d rProj = rIns + rDir * blockLen;
                            Point3d rBranchOut = rProj + rBaseNorm * (rSign * 122.834);

                            double dBr = anchorPt.DistanceTo(rBranchOut);
                            if (dBr < bestRefDist)
                            {
                                bestRefDist = dBr;
                                matchedRefnet = rb;
                                isFromBranchPort = true;
                            }
                            double dStraight = anchorPt.DistanceTo(rProj);
                            if (dStraight < bestRefDist)
                            {
                                bestRefDist = dStraight;
                                matchedRefnet = rb;
                                isFromBranchPort = false;
                            }
                        }

                        if (matchedRefnet != null && isFromBranchPort)
                        {
                            // TRƯỜNG HỢP A: Trượt bộ chia NTT-BOCHIAGA dọc trục chính + co dãn 2 đoạn trục hai bên
                            matchedRefnet.UpgradeOpen();
                            Vector3d uMain = new Vector3d(Math.Cos(matchedRefnet.Rotation), Math.Sin(matchedRefnet.Rotation), 0.0).GetNormal();
                            Vector3d baseNorm = new Vector3d(-uMain.Y, uMain.X, 0.0);
                            Point3d oldPIns = new Point3d(matchedRefnet.Position.X, matchedRefnet.Position.Y, 0.0);
                            Point3d oldProjPt = oldPIns + uMain * blockLen;

                            // Tìm 2 đoạn trục chính nối vào đầu vào (oldPIns) và đầu ra thẳng (oldProjPt)
                            Entity inPipe = null;
                            bool inAtEnd = true;
                            double bestInD = 45.0;
                            Entity outPipe = null;
                            bool outAtEnd = false;
                            double bestOutD = 45.0;

                            for (int i = 0; i < allPipes.Count; i++)
                            {
                                Entity pe = allPipes[i];
                                if (pe == null || pe.IsErased || pe.ObjectId == branchEnt.ObjectId) continue;
                                Point3d ps, pePt;
                                if (!GetPipeEndpoints2D(pe, out ps, out pePt)) continue;

                                double dInS = ps.DistanceTo(oldPIns);
                                double dInE = pePt.DistanceTo(oldPIns);
                                if (dInS < bestInD) { bestInD = dInS; inPipe = pe; inAtEnd = false; }
                                if (dInE < bestInD) { bestInD = dInE; inPipe = pe; inAtEnd = true; }

                                double dOutS = ps.DistanceTo(oldProjPt);
                                double dOutE = pePt.DistanceTo(oldProjPt);
                                if (dOutS < bestOutD) { bestOutD = dOutS; outPipe = pe; outAtEnd = false; }
                                if (dOutE < bestOutD) { bestOutD = dOutE; outPipe = pe; outAtEnd = true; }
                            }

                            Vector3d relNew = newPort - oldProjPt;
                            double newPortS = relNew.DotProduct(uMain);
                            double newPerp = relNew.DotProduct(baseNorm);
                            // Chuẩn kỹ thuật VRV: lùi bộ chia 500mm (300mm đoạn thẳng + cung bo R=200mm)
                            const double stdBranchLead = 500.0;
                            double desiredShift = newPortS - stdBranchLead;

                            // Kẹp biên cứng theo Rule toàn hệ thống: >= 1000mm giữa 2 bộ chia, >= 500mm tới góc cua / Trục đứng
                            double minShift = -1e9;
                            double maxShift = 1e9;
                            if (inPipe != null)
                            {
                                Point3d inPrev = GetAdjacentVertexToEndpoint(inPipe, inAtEnd);
                                double distIn = (oldPIns - inPrev).DotProduct(uMain);
                                double reqInGap = GetRequiredTrunkGapMm(allRefnets, matchedRefnet.ObjectId, inPrev);
                                minShift = (distIn > reqInGap) ? -(distIn - reqInGap) : 0.0;
                            }
                            if (outPipe != null)
                            {
                                Point3d outNext = GetAdjacentVertexToEndpoint(outPipe, outAtEnd);
                                double distOut = (outNext - oldProjPt).DotProduct(uMain);
                                double reqOutGap = GetRequiredTrunkGapMm(allRefnets, matchedRefnet.ObjectId, outNext);
                                maxShift = (distOut > reqOutGap) ? (distOut - reqOutGap) : 0.0;
                            }

                            double actualShift = desiredShift;
                            if (actualShift < minShift) actualShift = minShift;
                            if (actualShift > maxShift) actualShift = maxShift;

                            Point3d newPIns = oldPIns + uMain * actualShift;
                            Point3d newProjPt = oldProjPt + uMain * actualShift;

                            if (Math.Abs(actualShift) > 1.0)
                            {
                                matchedRefnet.Position = new Point3d(newPIns.X, newPIns.Y, matchedRefnet.Position.Z);
                                slidRefnets++;

                                if (inPipe != null)
                                {
                                    MText inLbl = FindClosestLabel(inPipe, allLabels, usedLabels);
                                    inPipe.UpgradeOpen();
                                    StretchPipeEndpoint(inPipe, inAtEnd, newPIns);
                                    if (inLbl != null)
                                    {
                                        usedLabels.Add(inLbl.ObjectId);
                                        inLbl.UpgradeOpen();
                                        RefreshPipeLabelAfterEdit(inPipe, inLbl);
                                    }
                                }
                                if (outPipe != null)
                                {
                                    MText outLbl = FindClosestLabel(outPipe, allLabels, usedLabels);
                                    outPipe.UpgradeOpen();
                                    StretchPipeEndpoint(outPipe, outAtEnd, newProjPt);
                                    if (outLbl != null)
                                    {
                                        usedLabels.Add(outLbl.ObjectId);
                                        outLbl.UpgradeOpen();
                                        RefreshPipeLabelAfterEdit(outPipe, outLbl);
                                    }
                                }
                            }

                            // Tự lật cổng nhánh NTT-BOCHIAGA nếu dàn lạnh kéo sang phía bên kia trục chính
                            double curSign = (matchedRefnet.ScaleFactors.Y >= 0.0) ? 1.0 : -1.0;
                            double optSign = (Math.Abs(newPerp) >= 20.0) ? (newPerp >= 0.0 ? 1.0 : -1.0) : curSign;
                            matchedRefnet.ScaleFactors = new Scale3d(1.0, optSign, 1.0);
                            Vector3d perpDir = baseNorm * optSign;

                            // Dựng lại nhánh LWPOLYLINE liền mạch từ cổng nhánh bộ chia mới tới newPort (chuẩn 300mm thẳng + bo R=200mm)
                            Point3d newBranchOut = newProjPt + perpDir * 122.834;
                            double remS = (newPort - newProjPt).DotProduct(uMain);
                            double remPerp = (newPort - newProjPt).DotProduct(perpDir);
                            double leadOut = stdBranchLead;
                            double useFilletR = (remPerp > 350.0) ? 200.0 : 100.0;

                            List<Point3d> pts = new List<Point3d>();
                            pts.Add(newBranchOut);
                            if (Math.Abs(remS - leadOut) <= 20.0 && remPerp > 350.0)
                            {
                                // Nhánh thẳng góc 90°: 300mm thẳng + bo cua R=200mm trực tiếp vào cổng NODE_COPPER mới
                                pts.Add(newBranchOut + uMain * remS);
                                pts.Add(newPort);
                            }
                            else
                            {
                                // Bộ chia đã chạm biên kẹp hoặc dàn lạnh rất sát trục: bẻ góc vuông bo cua mềm tới newPort
                                double cornerS = Math.Max(leadOut, remS);
                                if (remS < leadOut - 20.0) cornerS = Math.Max(250.0, Math.Min(leadOut, Math.Abs(remS) > 250.0 ? leadOut : 250.0));
                                double midPerp = Math.Max(122.834 + useFilletR + 120.0, remPerp - 250.0);
                                if (midPerp > remPerp - 100.0 && remPerp > 220.0) midPerp = remPerp * 0.55;
                                pts.Add(newBranchOut + uMain * cornerS);
                                pts.Add(newProjPt + uMain * cornerS + perpDir * midPerp);
                                pts.Add(newProjPt + uMain * remS + perpDir * midPerp);
                                pts.Add(newPort);
                            }

                            branchEnt.UpgradeOpen();
                            AcPolyline newBrPl = ReplaceBranchWithFilletedPolyline(ms, tr, branchEnt, pts, useFilletR);
                            if (newBrPl != null)
                            {
                                allPipes.Add(newBrPl);
                                updatedBranches++;
                                if (branchLabel != null)
                                {
                                    branchLabel.UpgradeOpen();
                                    RefreshPipeLabelAfterEdit(newBrPl, branchLabel);
                                }
                            }
                        }
                        else
                        {
                            // TRƯỜNG HỢP B: Dàn lạnh cuối tuyến (tailPath từ đầu thẳng bộ chia cuối hoặc nhánh độc lập)
                            Vector3d uMain;
                            if (matchedRefnet != null)
                            {
                                uMain = new Vector3d(Math.Cos(matchedRefnet.Rotation), Math.Sin(matchedRefnet.Rotation), 0.0).GetNormal();
                            }
                            else
                            {
                                Point3d adj = GetAdjacentVertexToEndpoint(branchEnt, !oldPortAtEnd);
                                Vector3d v0 = adj - anchorPt;
                                uMain = (v0.Length > 1.0) ? v0.GetNormal() : new Vector3d(1.0, 0.0, 0.0);
                            }

                            Vector3d perpBase = new Vector3d(-uMain.Y, uMain.X, 0.0);
                            Vector3d rel = newPort - anchorPt;
                            double sDist = rel.DotProduct(uMain);
                            double pDist = rel.DotProduct(perpBase);
                            double pSign = (pDist >= 0.0) ? 1.0 : -1.0;
                            Vector3d perpDir = perpBase * pSign;
                            double absPerp = Math.Abs(pDist);

                            // Cấm quay ngược đè lên bộ chia cuối (luôn tiến thuận chiều tối thiểu 180mm)
                            double turnS = Math.Max(180.0, sDist);
                            List<Point3d> tailPts = new List<Point3d>();
                            tailPts.Add(anchorPt);
                            tailPts.Add(anchorPt + uMain * turnS);

                            if (Math.Abs(turnS - sDist) > 15.0)
                            {
                                double midPerp = Math.Max(220.0, absPerp - 250.0);
                                if (midPerp > absPerp - 100.0 && absPerp > 220.0) midPerp = absPerp * 0.55;
                                tailPts.Add(anchorPt + uMain * turnS + perpDir * midPerp);
                                tailPts.Add(anchorPt + uMain * sDist + perpDir * midPerp);
                            }
                            tailPts.Add(newPort);

                            branchEnt.UpgradeOpen();
                            AcPolyline newTailPl = ReplaceBranchWithFilletedPolyline(ms, tr, branchEnt, tailPts, 100.0);
                            if (newTailPl != null)
                            {
                                allPipes.Add(newTailPl);
                                updatedBranches++;
                                if (branchLabel != null)
                                {
                                    branchLabel.UpgradeOpen();
                                    RefreshPipeLabelAfterEdit(newTailPl, branchLabel);
                                }
                            }
                        }
                    }

                    tr.Commit();
                }
            }

            if (updatedBranches > 0)
            {
                doc.Editor.Regen();
                doc.Editor.WriteMessage(string.Format(
                    "\n[ĐHKK - AutoFollow FCU] ✓ Đã trượt {0} bộ chia gas & cập nhật {1} nhánh ống theo dàn lạnh!\n",
                    slidRefnets, updatedBranches));
            }
        }

        /// <summary>
        /// Kéo bộ chia gas NTT-BOCHIAGA dọc theo trục chính: khóa bám tim trục, nối liền 2 đoạn trục hai bên,
        /// co dãn đoạn nhánh hướng ngang theo bộ chia và giữ nguyên 100% tim đoạn đứng cắm vào dàn lạnh.
        /// </summary>
        private static void ApplyPostMoveRefnetFollow(
            Document doc,
            List<ObjectId> movedRefnetIds,
            Dictionary<ObjectId, RefnetSnapshot> savedRefnets)
        {
            Database db = doc.Database;
            int updatedRefnets = 0;

            using (DocumentLock docLock = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    List<Entity> allPipes = new List<Entity>();
                    List<BlockReference> allRefnets = new List<BlockReference>();
                    List<MText> allLabels = new List<MText>();

                    foreach (ObjectId id in ms)
                    {
                        string dxf = id.ObjectClass.DxfName;
                        if (dxf == "LWPOLYLINE" || dxf == "LINE")
                        {
                            Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                            if (ent != null && !ent.IsErased && HvacService.IsGasPipeLayer(ent.Layer))
                                allPipes.Add(ent);
                        }
                        else if (dxf == "INSERT")
                        {
                            BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                            if (br != null && !br.IsErased && IsRefnetBlockLocal(tr, br))
                                allRefnets.Add(br);
                        }
                        else if (dxf == "MTEXT")
                        {
                            MText mt = tr.GetObject(id, OpenMode.ForRead) as MText;
                            if (mt != null && !mt.IsErased && mt.Text != null && mt.Text.IndexOf("Ø", StringComparison.Ordinal) >= 0)
                                allLabels.Add(mt);
                        }
                    }

                    HashSet<ObjectId> usedLabels = new HashSet<ObjectId>();
                    const double blockLen = 452.671;

                    for (int r = 0; r < movedRefnetIds.Count; r++)
                    {
                        ObjectId refId = movedRefnetIds[r];
                        if (!savedRefnets.ContainsKey(refId)) continue;
                        BlockReference bref = tr.GetObject(refId, OpenMode.ForWrite, false) as BlockReference;
                        if (bref == null || bref.IsErased) continue;

                        RefnetSnapshot snap = savedRefnets[refId];
                        Vector3d uMain = new Vector3d(Math.Cos(snap.Rotation), Math.Sin(snap.Rotation), 0.0).GetNormal();
                        Vector3d baseNorm = new Vector3d(-uMain.Y, uMain.X, 0.0);
                        double sign = (snap.ScaleY >= 0.0) ? 1.0 : -1.0;
                        Vector3d perpDir = baseNorm * sign;

                        Point3d oldPIns = snap.Position;
                        Point3d oldProjPt = oldPIns + uMain * blockLen;
                        Point3d oldBranchOut = oldProjPt + perpDir * 122.834;
                        Point3d curPIns = new Point3d(bref.Position.X, bref.Position.Y, 0.0);

                        // Tìm 2 đoạn trục chính (inPipe, outPipe) và nhánh rẽ (branchEnt) tại vị trí cũ của bộ chia
                        Entity inPipe = null;
                        bool inAtEnd = true;
                        double bestInD = 45.0;

                        Entity outPipe = null;
                        bool outAtEnd = false;
                        double bestOutD = 45.0;

                        Entity branchEnt = null;
                        Point3d fixedPortPt = Point3d.Origin;
                        double bestBrD = 130.0;

                        for (int i = 0; i < allPipes.Count; i++)
                        {
                            Entity pe = allPipes[i];
                            if (pe == null || pe.IsErased) continue;
                            Point3d ps, pePt;
                            if (!GetPipeEndpoints2D(pe, out ps, out pePt)) continue;

                            double dBrS = ps.DistanceTo(oldBranchOut);
                            double dBrE = pePt.DistanceTo(oldBranchOut);
                            if (dBrS < bestBrD) { bestBrD = dBrS; branchEnt = pe; fixedPortPt = pePt; }
                            if (dBrE < bestBrD) { bestBrD = dBrE; branchEnt = pe; fixedPortPt = ps; }
                        }

                        for (int i = 0; i < allPipes.Count; i++)
                        {
                            Entity pe = allPipes[i];
                            if (pe == null || pe.IsErased) continue;
                            if (branchEnt != null && pe.ObjectId == branchEnt.ObjectId) continue;
                            Point3d ps, pePt;
                            if (!GetPipeEndpoints2D(pe, out ps, out pePt)) continue;

                            double dInS = ps.DistanceTo(oldPIns);
                            double dInE = pePt.DistanceTo(oldPIns);
                            if (dInS < bestInD) { bestInD = dInS; inPipe = pe; inAtEnd = false; }
                            if (dInE < bestInD) { bestInD = dInE; inPipe = pe; inAtEnd = true; }

                            double dOutS = ps.DistanceTo(oldProjPt);
                            double dOutE = pePt.DistanceTo(oldProjPt);
                            if (dOutS < bestOutD) { bestOutD = dOutS; outPipe = pe; outAtEnd = false; }
                            if (dOutE < bestOutD) { bestOutD = dOutE; outPipe = pe; outAtEnd = true; }
                        }

                        // Chiếu dịch chuyển lên tim trục chính uMain và kẹp biên cứng: >= 1000mm giữa 2 bộ chia, >= 500mm tới góc cua / Trục đứng
                        double desiredShift = (curPIns - oldPIns).DotProduct(uMain);
                        double minShift = -1e9;
                        double maxShift = 1e9;
                        if (inPipe != null)
                        {
                            Point3d inPrev = GetAdjacentVertexToEndpoint(inPipe, inAtEnd);
                            double distIn = (oldPIns - inPrev).DotProduct(uMain);
                            double reqInGap = GetRequiredTrunkGapMm(allRefnets, bref.ObjectId, inPrev);
                            minShift = (distIn > reqInGap) ? -(distIn - reqInGap) : 0.0;
                        }
                        if (outPipe != null)
                        {
                            Point3d outNext = GetAdjacentVertexToEndpoint(outPipe, outAtEnd);
                            double distOut = (outNext - oldProjPt).DotProduct(uMain);
                            double reqOutGap = GetRequiredTrunkGapMm(allRefnets, bref.ObjectId, outNext);
                            maxShift = (distOut > reqOutGap) ? (distOut - reqOutGap) : 0.0;
                        }

                        double actualShift = desiredShift;
                        if (actualShift < minShift) actualShift = minShift;
                        if (actualShift > maxShift) actualShift = maxShift;

                        // Khóa bộ chia bám đúng tim trục chính
                        Point3d newPIns = oldPIns + uMain * actualShift;
                        Point3d newProjPt = oldProjPt + uMain * actualShift;
                        bref.Position = new Point3d(newPIns.X, newPIns.Y, bref.Position.Z);
                        updatedRefnets++;

                        // Tự nối liền & co dãn 2 đoạn trục chính hai bên
                        if (inPipe != null)
                        {
                            MText inLbl = FindClosestLabel(inPipe, allLabels, usedLabels);
                            inPipe.UpgradeOpen();
                            StretchPipeEndpoint(inPipe, inAtEnd, newPIns);
                            if (inLbl != null)
                            {
                                usedLabels.Add(inLbl.ObjectId);
                                inLbl.UpgradeOpen();
                                RefreshPipeLabelAfterEdit(inPipe, inLbl);
                            }
                        }
                        if (outPipe != null)
                        {
                            MText outLbl = FindClosestLabel(outPipe, allLabels, usedLabels);
                            outPipe.UpgradeOpen();
                            StretchPipeEndpoint(outPipe, outAtEnd, newProjPt);
                            if (outLbl != null)
                            {
                                usedLabels.Add(outLbl.ObjectId);
                                outLbl.UpgradeOpen();
                                RefreshPipeLabelAfterEdit(outPipe, outLbl);
                            }
                        }

                        // Nhánh rẽ: hướng ngang chạy theo bộ chia mới, hướng đứng GIỮ NGUYÊN 100% tim cắm vào dàn lạnh
                        if (branchEnt != null)
                        {
                            MText brLbl = FindClosestLabel(branchEnt, allLabels, usedLabels);
                            if (brLbl != null) usedLabels.Add(brLbl.ObjectId);

                            Point3d newBranchOut = newProjPt + perpDir * 122.834;
                            double remS = (fixedPortPt - newProjPt).DotProduct(uMain);
                            double remPerp = (fixedPortPt - newProjPt).DotProduct(perpDir);
                            double useFilletR = (remS >= 280.0 && remPerp > 350.0) ? 200.0 : Math.Max(60.0, Math.Min(100.0, Math.Abs(remS) * 0.45));

                            List<Point3d> pts = new List<Point3d>();
                            pts.Add(newBranchOut);
                            if (remS >= 180.0 && remPerp > 200.0)
                            {
                                // Đoạn ngang kéo dài/rút ngắn tới đúng tim đứng của dàn lạnh, đoạn đứng giữ nguyên vị trí
                                pts.Add(newBranchOut + uMain * remS);
                                pts.Add(fixedPortPt);
                            }
                            else
                            {
                                // Nếu kéo bộ chia vượt quá tim đứng dàn lạnh: ra khỏi cổng nhánh 250mm rồi bẻ về đúng tim đứng
                                double outLead = 250.0;
                                double midPerp = Math.Max(122.834 + 180.0, remPerp - 250.0);
                                if (midPerp > remPerp - 100.0 && remPerp > 220.0) midPerp = remPerp * 0.55;
                                pts.Add(newBranchOut + uMain * outLead);
                                pts.Add(newProjPt + uMain * outLead + perpDir * midPerp);
                                pts.Add(newProjPt + uMain * remS + perpDir * midPerp);
                                pts.Add(fixedPortPt);
                                useFilletR = 100.0;
                            }

                            branchEnt.UpgradeOpen();
                            AcPolyline newBrPl = ReplaceBranchWithFilletedPolyline(ms, tr, branchEnt, pts, useFilletR);
                            if (newBrPl != null)
                            {
                                allPipes.Add(newBrPl);
                                if (brLbl != null)
                                {
                                    brLbl.UpgradeOpen();
                                    RefreshPipeLabelAfterEdit(newBrPl, brLbl);
                                }
                            }
                        }
                    }

                    tr.Commit();
                }
            }

            if (updatedRefnets > 0)
            {
                doc.Editor.Regen();
                doc.Editor.WriteMessage(string.Format(
                    "\n[ĐHKK - AutoFollow Refnet] ✓ Đã trượt {0} bộ chia bám trục chính (nhánh ngang chạy theo, nhánh đứng giữ nguyên)!\n",
                    updatedRefnets));
            }
        }

        private static List<Point2d> ExtractPolylinePoints2D(Entity ent)
        {
            List<Point2d> pts = new List<Point2d>();
            if (ent is AcPolyline)
            {
                AcPolyline pl = (AcPolyline)ent;
                for (int i = 0; i < pl.NumberOfVertices; i++)
                    pts.Add(pl.GetPoint2dAt(i));
            }
            else if (ent is Line)
            {
                Line ln = (Line)ent;
                pts.Add(new Point2d(ln.StartPoint.X, ln.StartPoint.Y));
                pts.Add(new Point2d(ln.EndPoint.X, ln.EndPoint.Y));
            }
            return pts;
        }

        private static AcPolyline MergeTwoTrunkPipesAcrossGap(
            BlockTableRecord ms,
            Transaction tr,
            Entity inPipe,
            bool inAtEnd,
            Entity outPipe,
            bool outAtEnd)
        {
            List<Point2d> inPts = ExtractPolylinePoints2D(inPipe);
            List<Point2d> outPts = ExtractPolylinePoints2D(outPipe);
            if (inPts.Count < 2 || outPts.Count < 2) return null;

            // Sắp xếp inPts đi từ đầu xa -> đầu nối rIns; outPts đi từ đầu nối rProj -> đầu xa
            if (!inAtEnd) inPts.Reverse();
            if (outAtEnd) outPts.Reverse();

            // Nếu đoạn cuối của inPts và đoạn đầu của outPts thẳng hàng nhau, bỏ 2 điểm giữa để tạo 1 đoạn thẳng sạch đẹp
            List<Point3d> merged3d = new List<Point3d>();
            for (int i = 0; i < inPts.Count - 1; i++)
                merged3d.Add(new Point3d(inPts[i].X, inPts[i].Y, 0.0));

            Point2d pA = inPts[inPts.Count - 2];
            Point2d pB = inPts[inPts.Count - 1];
            Point2d pC = outPts[0];
            Point2d pD = outPts[1];
            Vector2d v1 = (pB - pA);
            Vector2d v2 = (pD - pC);
            bool collinear = (v1.Length > 1.0 && v2.Length > 1.0 && Math.Abs(v1.GetNormal().DotProduct(v2.GetNormal())) > 0.99);
            if (!collinear)
            {
                merged3d.Add(new Point3d(pB.X, pB.Y, 0.0));
                merged3d.Add(new Point3d(pC.X, pC.Y, 0.0));
            }

            for (int i = 1; i < outPts.Count; i++)
                merged3d.Add(new Point3d(outPts[i].X, outPts[i].Y, 0.0));

            AcPolyline mergedPl = new AcPolyline();
            PopulateFilletedPolyline(mergedPl, merged3d, 100.0);
            if (mergedPl.NumberOfVertices < 2)
            {
                mergedPl.Dispose();
                return null;
            }

            mergedPl.Layer = inPipe.Layer;
            mergedPl.Color = inPipe.Color;
            ms.AppendEntity(mergedPl);
            tr.AddNewlyCreatedDBObject(mergedPl, true);

            try
            {
                ResultBuffer rb = inPipe.GetXDataForApplication("NTT_HVAC_PIPE");
                if (rb != null)
                {
                    mergedPl.XData = rb;
                    rb.Dispose();
                }
            }
            catch { }

            return mergedPl;
        }

        /// <summary>
        /// Khi xóa (ERASE) dàn lạnh hoặc ống gas: tự xóa nhánh thừa + nhãn, dọn bộ chia NTT-BOCHIAGA dư,
        /// nối liền 2 đoạn trục chính và tự tính toán cập nhật lại cỡ ống Ø.../Ø... toàn tuyến chính về tới Trục đứng.
        /// </summary>
        private static void ApplyPostEraseCleanupAndRecalc(
            Document doc,
            List<ObjectId> erasedFcuIds,
            List<ObjectId> erasedPipeIds,
            Dictionary<ObjectId, FcuSnapshot> savedFcus,
            Dictionary<ObjectId, PipeEndSnapshot> savedErasePipes)
        {
            Database db = doc.Database;
            int removedRefnets = 0;
            int totalUpdatedPipes = 0;
            double lastTotalKw = 0.0;

            using (DocumentLock docLock = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    List<Entity> allPipes = new List<Entity>();
                    List<BlockReference> allRefnets = new List<BlockReference>();
                    List<MText> allLabels = new List<MText>();
                    List<Point3d> riserHints = new List<Point3d>();

                    foreach (ObjectId id in ms)
                    {
                        string dxf = id.ObjectClass.DxfName;
                        if (dxf == "LWPOLYLINE" || dxf == "LINE")
                        {
                            Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                            if (ent != null && !ent.IsErased && HvacService.IsGasPipeLayer(ent.Layer))
                                allPipes.Add(ent);
                        }
                        else if (dxf == "INSERT")
                        {
                            BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                            if (br == null || br.IsErased) continue;
                            if (IsRefnetBlockLocal(tr, br))
                            {
                                allRefnets.Add(br);
                            }
                            else
                            {
                                string nm = GetBlockEffectiveNameLocal(tr, br).ToUpperInvariant();
                                if (nm.IndexOf("TRUCONGDONG", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    nm.IndexOf("ODU", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    nm.IndexOf("RXY", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    riserHints.Add(new Point3d(br.Position.X, br.Position.Y, 0.0));
                                }
                            }
                        }
                        else if (dxf == "CIRCLE")
                        {
                            Circle c = tr.GetObject(id, OpenMode.ForRead) as Circle;
                            if (c != null && !c.IsErased && c.Radius >= 15.0 && c.Radius <= 650.0)
                                riserHints.Add(new Point3d(c.Center.X, c.Center.Y, 0.0));
                        }
                        else if (dxf == "MTEXT")
                        {
                            MText mt = tr.GetObject(id, OpenMode.ForRead) as MText;
                            if (mt != null && !mt.IsErased && mt.Text != null && mt.Text.IndexOf("Ø", StringComparison.Ordinal) >= 0)
                                allLabels.Add(mt);
                        }
                    }

                    HashSet<string> affectedLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    List<Point3d> affectedAnchors = new List<Point3d>();
                    HashSet<ObjectId> usedLabels = new HashSet<ObjectId>();

                    // 1. Với mỗi FCU bị xóa: xóa luôn nhánh ống gas + nhãn đang cắm vào FCU đó
                    for (int f = 0; f < erasedFcuIds.Count; f++)
                    {
                        ObjectId fcuId = erasedFcuIds[f];
                        if (!savedFcus.ContainsKey(fcuId)) continue;
                        FcuSnapshot snap = savedFcus[fcuId];

                        Entity branchEnt = null;
                        Point3d anchorPt = Point3d.Origin;
                        double bestD = 300.0;

                        for (int i = 0; i < allPipes.Count; i++)
                        {
                            Entity pe = allPipes[i];
                            if (pe == null || pe.IsErased) continue;
                            Point3d ps, pePt;
                            if (!GetPipeEndpoints2D(pe, out ps, out pePt)) continue;
                            double dS = ps.DistanceTo(snap.PortPt);
                            double dE = pePt.DistanceTo(snap.PortPt);
                            if (dS < bestD) { bestD = dS; branchEnt = pe; anchorPt = pePt; }
                            if (dE < bestD) { bestD = dE; branchEnt = pe; anchorPt = ps; }
                        }

                        if (branchEnt == null && snap.HasBounds)
                        {
                            double margin = 220.0;
                            for (int i = 0; i < allPipes.Count; i++)
                            {
                                Entity pe = allPipes[i];
                                if (pe == null || pe.IsErased) continue;
                                Point3d ps, pePt;
                                if (!GetPipeEndpoints2D(pe, out ps, out pePt)) continue;
                                bool sIn = (ps.X >= snap.MinX - margin && ps.X <= snap.MaxX + margin && ps.Y >= snap.MinY - margin && ps.Y <= snap.MaxY + margin);
                                bool eIn = (pePt.X >= snap.MinX - margin && pePt.X <= snap.MaxX + margin && pePt.Y >= snap.MinY - margin && pePt.Y <= snap.MaxY + margin);
                                if (sIn) { branchEnt = pe; anchorPt = pePt; break; }
                                if (eIn) { branchEnt = pe; anchorPt = ps; break; }
                            }
                        }

                        if (branchEnt != null && !branchEnt.IsErased)
                        {
                            affectedLayers.Add(branchEnt.Layer);
                            affectedAnchors.Add(anchorPt);

                            MText lbl = FindClosestLabel(branchEnt, allLabels, usedLabels);
                            if (lbl != null && !lbl.IsErased)
                            {
                                usedLabels.Add(lbl.ObjectId);
                                lbl.UpgradeOpen();
                                lbl.Erase();
                            }
                            branchEnt.UpgradeOpen();
                            branchEnt.Erase();
                        }
                    }

                    // 2. Với mỗi ống gas bị xóa trực tiếp: xóa kèm nhãn MText mồ côi của ống đó
                    for (int p = 0; p < erasedPipeIds.Count; p++)
                    {
                        ObjectId pid = erasedPipeIds[p];
                        if (!savedErasePipes.ContainsKey(pid)) continue;
                        PipeEndSnapshot psnap = savedErasePipes[pid];
                        affectedLayers.Add(psnap.Layer);
                        affectedAnchors.Add(psnap.StartPt);
                        affectedAnchors.Add(psnap.EndPt);

                        Point3d mid = new Point3d((psnap.StartPt.X + psnap.EndPt.X) * 0.5, (psnap.StartPt.Y + psnap.EndPt.Y) * 0.5, 0.0);
                        MText orphanLbl = null;
                        double bestLd = 450.0;
                        for (int l = 0; l < allLabels.Count; l++)
                        {
                            MText mt = allLabels[l];
                            if (mt == null || mt.IsErased || usedLabels.Contains(mt.ObjectId)) continue;
                            double d = new Point3d(mt.Location.X, mt.Location.Y, 0.0).DistanceTo(mid);
                            if (d < bestLd) { bestLd = d; orphanLbl = mt; }
                        }
                        if (orphanLbl != null)
                        {
                            usedLabels.Add(orphanLbl.ObjectId);
                            orphanLbl.UpgradeOpen();
                            orphanLbl.Erase();
                        }
                    }

                    // 3. Dọn mọi bộ chia NTT-BOCHIAGA dư (thiếu cổng nhánh hoặc thiếu cổng thẳng) thuộc cụm vừa bị xóa và nối liền 2 đoạn trục
                    const double blockLen = 452.671;
                    for (int r = 0; r < allRefnets.Count; r++)
                    {
                        BlockReference rb = allRefnets[r];
                        if (rb == null || rb.IsErased) continue;

                        Vector3d uMain = new Vector3d(Math.Cos(rb.Rotation), Math.Sin(rb.Rotation), 0.0).GetNormal();
                        Vector3d baseNorm = new Vector3d(-uMain.Y, uMain.X, 0.0);
                        double sign = (rb.ScaleFactors.Y >= 0.0) ? 1.0 : -1.0;
                        Point3d rIns = new Point3d(rb.Position.X, rb.Position.Y, 0.0);
                        Point3d rProj = rIns + uMain * blockLen;
                        Point3d rBranchOut = rProj + baseNorm * (sign * 122.834);

                        // Phân biệt chính xác 3 cổng bộ chia bằng khoảng cách gần nhất (ngưỡng 110mm < 122.834mm nên không bao giờ nhầm)
                        Entity branchPipe = null;
                        bool branchAtEnd = false;
                        double bestBrD = 110.0;
                        Entity inPipe = null;
                        bool inAtEnd = true;
                        double bestInD = 110.0;
                        Entity outPipe = null;
                        bool outAtEnd = false;
                        double bestOutD = 110.0;

                        for (int i = 0; i < allPipes.Count; i++)
                        {
                            Entity pe = allPipes[i];
                            if (pe == null || pe.IsErased) continue;
                            Point3d ps, pePt;
                            if (!GetPipeEndpoints2D(pe, out ps, out pePt)) continue;

                            double dInS = ps.DistanceTo(rIns);
                            double dInE = pePt.DistanceTo(rIns);
                            double dInMin = Math.Min(dInS, dInE);

                            double dOutS = ps.DistanceTo(rProj);
                            double dOutE = pePt.DistanceTo(rProj);
                            double dOutMin = Math.Min(dOutS, dOutE);

                            double dBrS = ps.DistanceTo(rBranchOut);
                            double dBrE = pePt.DistanceTo(rBranchOut);
                            double dBrMin = Math.Min(dBrS, dBrE);

                            if (dBrMin <= bestBrD && dBrMin < dOutMin && dBrMin < dInMin)
                            {
                                bestBrD = dBrMin;
                                branchPipe = pe;
                                branchAtEnd = (dBrE < dBrS);
                            }
                            else if (dInMin <= bestInD && dInMin < dOutMin && dInMin < dBrMin)
                            {
                                bestInD = dInMin;
                                inPipe = pe;
                                inAtEnd = (dInE < dInS);
                            }
                            else if (dOutMin <= bestOutD && dOutMin < dBrMin && dOutMin < dInMin)
                            {
                                bestOutD = dOutMin;
                                outPipe = pe;
                                outAtEnd = (dOutE < dOutS);
                            }
                        }

                        // Chỉ dọn bộ chia thuộc cụm layer vừa bị xóa (hoặc gần điểm vừa xóa)
                        bool belongsToAffected = false;
                        if (inPipe != null && affectedLayers.Contains(inPipe.Layer)) belongsToAffected = true;
                        else if (outPipe != null && affectedLayers.Contains(outPipe.Layer)) belongsToAffected = true;
                        else if (branchPipe != null && affectedLayers.Contains(branchPipe.Layer)) belongsToAffected = true;
                        if (!belongsToAffected)
                        {
                            for (int a = 0; a < affectedAnchors.Count; a++)
                            {
                                if (affectedAnchors[a].DistanceTo(rBranchOut) <= 350.0 ||
                                    affectedAnchors[a].DistanceTo(rProj) <= 350.0 ||
                                    affectedAnchors[a].DistanceTo(rIns) <= 350.0)
                                {
                                    belongsToAffected = true;
                                    break;
                                }
                            }
                        }
                        if (!belongsToAffected) continue;

                        // Nếu bị mất cổng nhánh (branchPipe == null) hoặc mất cổng thẳng cuối tuyến (outPipe == null) -> bộ chia dư thừa!
                        bool refnetRedundant = (branchPipe == null || outPipe == null);
                        if (refnetRedundant)
                        {
                            Entity remainDownPipe = (outPipe != null) ? outPipe : branchPipe;
                            bool remainDownAtEnd = (outPipe != null) ? outAtEnd : branchAtEnd;

                            if (inPipe != null && remainDownPipe != null && inPipe.ObjectId != remainDownPipe.ObjectId)
                            {
                                MText inLbl = FindClosestLabel(inPipe, allLabels, usedLabels);
                                MText downLbl = FindClosestLabel(remainDownPipe, allLabels, usedLabels);

                                AcPolyline mergedPl = MergeTwoTrunkPipesAcrossGap(ms, tr, inPipe, inAtEnd, remainDownPipe, remainDownAtEnd);
                                if (mergedPl != null)
                                {
                                    allPipes.Add(mergedPl);
                                    affectedLayers.Add(mergedPl.Layer);

                                    // Giữ 1 nhãn duy nhất và xóa nhãn thừa thứ 2
                                    if (inLbl != null && !inLbl.IsErased)
                                    {
                                        usedLabels.Add(inLbl.ObjectId);
                                        inLbl.UpgradeOpen();
                                        RefreshPipeLabelAfterEdit(mergedPl, inLbl);
                                    }
                                    if (downLbl != null && !downLbl.IsErased && (inLbl == null || downLbl.ObjectId != inLbl.ObjectId))
                                    {
                                        usedLabels.Add(downLbl.ObjectId);
                                        downLbl.UpgradeOpen();
                                        downLbl.Erase();
                                    }

                                    inPipe.UpgradeOpen();
                                    inPipe.Erase();
                                    remainDownPipe.UpgradeOpen();
                                    remainDownPipe.Erase();
                                }
                            }

                            rb.UpgradeOpen();
                            rb.Erase();
                            removedRefnets++;
                        }
                    }

                    // 4. Tự động tìm đoạn ống đầu nguồn của từng cụm Layer bị ảnh hưởng và tính lại toàn bộ cỡ ống Ø.../Ø...
                    double defaultTextH = 200.0;
                    for (int l = 0; l < allLabels.Count; l++)
                    {
                        if (allLabels[l] != null && !allLabels[l].IsErased && allLabels[l].TextHeight > 10.0)
                        {
                            defaultTextH = allLabels[l].TextHeight;
                            break;
                        }
                    }

                    foreach (string layerName in affectedLayers)
                    {
                        ObjectId rootId = FindRootPipeForLayer(allPipes, allRefnets, riserHints, layerName);
                        if (rootId.IsNull) continue;

                        double kw;
                        int upd;
                        if (HvacService.RecalculateRefrigerantNetworkFromRoot(db, tr, rootId, 7.1, defaultTextH, out kw, out upd))
                        {
                            lastTotalKw = kw;
                            totalUpdatedPipes += upd;
                        }
                    }

                    tr.Commit();
                }
            }

            if (removedRefnets > 0 || totalUpdatedPipes > 0)
            {
                doc.Editor.Regen();
                doc.Editor.WriteMessage(string.Format(
                    "\n[ĐHKK - AutoRecalc] ✓ Đã dọn {0} bộ chia dư, nối liền trục & tính lại cỡ ống cho {1} đoạn (Tổng: {2:0.#} kW)!\n",
                    removedRefnets, totalUpdatedPipes, lastTotalKw));
            }
        }

        private static ObjectId FindRootPipeForLayer(
            List<Entity> allPipes,
            List<BlockReference> allRefnets,
            List<Point3d> riserHints,
            string layerName)
        {
            const double blockLen = 452.671;
            List<Point3d> refInlets = new List<Point3d>();
            List<Point3d> refOutlets = new List<Point3d>();

            for (int r = 0; r < allRefnets.Count; r++)
            {
                BlockReference rb = allRefnets[r];
                if (rb == null || rb.IsErased) continue;
                Vector3d uMain = new Vector3d(Math.Cos(rb.Rotation), Math.Sin(rb.Rotation), 0.0).GetNormal();
                Vector3d baseNorm = new Vector3d(-uMain.Y, uMain.X, 0.0);
                double sign = (rb.ScaleFactors.Y >= 0.0) ? 1.0 : -1.0;
                Point3d rIns = new Point3d(rb.Position.X, rb.Position.Y, 0.0);
                Point3d rProj = rIns + uMain * blockLen;
                Point3d rBranchOut = rProj + baseNorm * (sign * 122.834);
                refInlets.Add(rIns);
                refOutlets.Add(rProj);
                refOutlets.Add(rBranchOut);
            }

            ObjectId bestId = ObjectId.Null;
            double bestScore = double.MinValue;

            for (int i = 0; i < allPipes.Count; i++)
            {
                Entity pe = allPipes[i];
                if (pe == null || pe.IsErased) continue;
                if (!string.Equals(pe.Layer, layerName, StringComparison.OrdinalIgnoreCase)) continue;
                Point3d ps, pePt;
                if (!GetPipeEndpoints2D(pe, out ps, out pePt)) continue;

                double score = 0.0;
                bool touchesOutlet = false;
                bool touchesInlet = false;

                for (int k = 0; k < refOutlets.Count; k++)
                {
                    if (ps.DistanceTo(refOutlets[k]) <= 120.0 || pePt.DistanceTo(refOutlets[k]) <= 120.0)
                    {
                        touchesOutlet = true;
                        break;
                    }
                }
                for (int k = 0; k < refInlets.Count; k++)
                {
                    if (ps.DistanceTo(refInlets[k]) <= 60.0 || pePt.DistanceTo(refInlets[k]) <= 60.0)
                    {
                        touchesInlet = true;
                        break;
                    }
                }

                // Đoạn đầu nguồn: KHÔNG xuất phát từ đầu ra bộ chia, và nối vào đầu vào bộ chia đầu tiên
                if (!touchesOutlet) score += 200.0;
                if (touchesInlet) score += 100.0;

                // Cộng điểm lớn nếu đầu mút chạm gần Trục đứng / Circle đầu trục
                for (int h = 0; h < riserHints.Count; h++)
                {
                    double dMin = Math.Min(ps.DistanceTo(riserHints[h]), pePt.DistanceTo(riserHints[h]));
                    if (dMin <= 450.0)
                    {
                        score += 500.0 - dMin * 0.5;
                        break;
                    }
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestId = pe.ObjectId;
                }
            }

            return bestId;
        }

        // --- LỆNH CHÍNH: KÉO / DỜI TUYẾN CHÍNH ỐNG GAS VỚI LIVE DRAWJIG 60 FPS ---
        public static bool DragMainGasTrunkInteractive(Document doc, double defaultTextHeight)
        {
            if (doc == null) return false;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            double textH = defaultTextHeight > 0 ? defaultTextHeight : 200.0;

            using (DocumentLock docLock = doc.LockDocument())
            {
                PromptEntityOptions peo = new PromptEntityOptions("\n[ĐHKK - DTG] Chọn 1 đoạn Ống Trục Chính cần kéo dời (toàn bộ bộ chia & nhánh con sẽ tự chạy theo): ");
                peo.SetRejectMessage("\nVui lòng chọn đoạn ống gas (LWPOLYLINE hoặc LINE)!");
                peo.AddAllowedClass(typeof(AcPolyline), false);
                peo.AddAllowedClass(typeof(Line), false);
                PromptEntityResult per = ed.GetEntity(peo);
                if (per.Status != PromptStatus.OK) return false;

                TrunkNetworkModel net = null;
                Point3d defaultBaseWcs = per.PickedPoint.TransformBy(ed.CurrentUserCoordinateSystem);

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    Entity seed = tr.GetObject(per.ObjectId, OpenMode.ForRead) as Entity;
                    if (seed == null || seed.IsErased || !HvacService.IsGasPipeLayer(seed.Layer))
                    {
                        ed.WriteMessage("\n[ĐHKK - DTG] Đối tượng được chọn không thuộc layer ống đồng gas (MEP_HVAC_ONG_DONG_GAS*)!");
                        tr.Commit();
                        return false;
                    }

                    net = CollectConnectedTrunkNetwork(db, tr, per.ObjectId, textH, defaultBaseWcs);
                    tr.Commit();
                }

                if (net == null || (net.TrunkPipeIds.Count == 0 && net.Branches.Count == 0))
                {
                    ed.WriteMessage("\n[ĐHKK - DTG] Không gom được mạng ống gas liên thông từ đoạn đã chọn!");
                    return false;
                }

                ed.WriteMessage(string.Format(
                    "\n[ĐHKK - DTG] Đã nhận diện tuyến chính: {0} đoạn trục | {1} bộ chia NTT-BOCHIAGA | {2} nhánh tự co dãn.",
                    net.TrunkPipeIds.Count, net.TrunkRefnetIds.Count, net.Branches.Count));

                PromptPointOptions ppoBase = new PromptPointOptions("\n[ĐHKK - DTG] Chọn điểm gốc di chuyển (Enter để dùng ngay điểm vừa chọn): ");
                ppoBase.AllowNone = true;
                PromptPointResult pprBase = ed.GetPoint(ppoBase);
                if (pprBase.Status == PromptStatus.Cancel) return false;

                Point3d basePtWcs = (pprBase.Status == PromptStatus.OK)
                    ? pprBase.Value.TransformBy(ed.CurrentUserCoordinateSystem)
                    : defaultBaseWcs;

                // Thu thập bản sao hình học nhẹ để vẽ Live Jig 60 FPS (kèm ObjectId để tự lật bộ chia trực quan)
                List<KeyValuePair<ObjectId, Entity>> previewClones = new List<KeyValuePair<ObjectId, Entity>>();
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    for (int i = 0; i < net.TrunkPipeIds.Count; i++)
                    {
                        Entity ent = tr.GetObject(net.TrunkPipeIds[i], OpenMode.ForRead) as Entity;
                        if (ent != null && !ent.IsErased)
                            previewClones.Add(new KeyValuePair<ObjectId, Entity>(net.TrunkPipeIds[i], (Entity)ent.Clone()));
                    }
                    for (int i = 0; i < net.TrunkRefnetIds.Count; i++)
                    {
                        Entity ent = tr.GetObject(net.TrunkRefnetIds[i], OpenMode.ForRead) as Entity;
                        if (ent != null && !ent.IsErased)
                            previewClones.Add(new KeyValuePair<ObjectId, Entity>(net.TrunkRefnetIds[i], (Entity)ent.Clone()));
                    }
                    tr.Commit();
                }

                GasTrunkDragJig jig = new GasTrunkDragJig(basePtWcs, net, previewClones);
                PromptResult jigRes = ed.Drag(jig);

                for (int i = 0; i < previewClones.Count; i++)
                {
                    try { previewClones[i].Value.Dispose(); } catch { }
                }

                if (jigRes.Status != PromptStatus.OK)
                {
                    ed.WriteMessage("\n[ĐHKK - DTG] Đã hủy kéo tuyến chính.");
                    return false;
                }

                Vector3d delta = jig.CurrentPointWcs - basePtWcs;
                if (delta.Length < 1.0) return false;

                try
                {
                    _isInternalUpdating = true;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        ApplyTrunkDisplacement(db, tr, net, delta);
                        tr.Commit();
                    }
                }
                catch (Exception ex)
                {
                    ed.WriteMessage(string.Format("\n[ĐHKK - DTG] Lỗi khi cập nhật tuyến ống: {0}", ex.Message));
                    return false;
                }
                finally
                {
                    _isInternalUpdating = false;
                }

                ed.Regen();
                ed.WriteMessage(string.Format(
                    "\n[ĐHKK - DTG] ✓ Đã dời tuyến chính (ΔX={0:0.#}, ΔY={1:0.#} mm), kéo theo {2} bộ chia & co dãn {3} nhánh mượt mà!",
                    delta.X, delta.Y, net.TrunkRefnetIds.Count, net.Branches.Count));
                return true;
            }
        }

        // --- GOM MẠNG LIÊN THÔNG DỌC TRỤC CHÍNH ---
        private static bool GetClosestStraightSegmentToPoint(Entity ent, Point3d pickedPt, out Point3d bestA, out Point3d bestB)
        {
            bestA = Point3d.Origin;
            bestB = Point3d.Origin;
            if (ent is AcPolyline)
            {
                AcPolyline pl = (AcPolyline)ent;
                Point3d p2 = new Point3d(pickedPt.X, pickedPt.Y, 0.0);
                double bestDist = double.MaxValue;
                int segs = pl.Closed ? pl.NumberOfVertices : pl.NumberOfVertices - 1;
                for (int i = 0; i < segs; i++)
                {
                    try
                    {
                        if (pl.GetSegmentType(i) == SegmentType.Line)
                        {
                            LineSegment3d ls = pl.GetLineSegmentAt(i);
                            if (ls.Length < 10.0) continue;
                            Point3d a = new Point3d(ls.StartPoint.X, ls.StartPoint.Y, 0.0);
                            Point3d b = new Point3d(ls.EndPoint.X, ls.EndPoint.Y, 0.0);
                            Vector3d u = (b - a).GetNormal();
                            double t = Math.Max(0.0, Math.Min(ls.Length, (p2 - a).DotProduct(u)));
                            Point3d proj = a + u * t;
                            double d = p2.DistanceTo(proj);
                            if (d < bestDist)
                            {
                                bestDist = d;
                                bestA = a;
                                bestB = b;
                            }
                        }
                    }
                    catch { }
                }
                if (bestDist < double.MaxValue) return true;
            }
            return GetLongestStraightSegmentLocal(ent, out bestA, out bestB);
        }

        private static TrunkNetworkModel CollectConnectedTrunkNetwork(Database db, Transaction tr, ObjectId seedPipeId, double defaultTextH, Point3d pickedWcs)
        {
            Entity seedEnt = tr.GetObject(seedPipeId, OpenMode.ForRead) as Entity;
            if (seedEnt == null || seedEnt.IsErased) return null;

            Point3d segA, segB;
            if (!GetClosestStraightSegmentToPoint(seedEnt, pickedWcs, out segA, out segB)) return null;

            Vector3d trunkDir = (segB - segA).GetNormal();
            // Chuẩn hóa phương trục (+X hoặc +Y) để so sánh đồng nhất
            if (Math.Abs(trunkDir.X) >= Math.Abs(trunkDir.Y))
                trunkDir = (trunkDir.X >= 0) ? trunkDir : -trunkDir;
            else
                trunkDir = (trunkDir.Y >= 0) ? trunkDir : -trunkDir;

            TrunkNetworkModel net = new TrunkNetworkModel();
            net.TrunkDir = trunkDir;
            net.TrunkNormal = new Vector3d(-trunkDir.Y, trunkDir.X, 0.0);
            net.PipeLayer = seedEnt.Layer;
            net.PipeColor = (seedEnt.Color != null && seedEnt.Color.ColorIndex > 0) ? seedEnt.Color.ColorIndex : (short)1;
            net.TextHeight = defaultTextH > 0 ? defaultTextH : 200.0;

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

            List<Entity> allPipes = new List<Entity>();
            List<BlockReference> allRefnets = new List<BlockReference>();
            List<MText> allLabels = new List<MText>();

            foreach (ObjectId id in ms)
            {
                string dxf = id.ObjectClass.DxfName;
                if (dxf == "LWPOLYLINE" || dxf == "LINE")
                {
                    Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent != null && !ent.IsErased && string.Equals(ent.Layer, net.PipeLayer, StringComparison.OrdinalIgnoreCase))
                    {
                        allPipes.Add(ent);
                    }
                }
                else if (dxf == "INSERT")
                {
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br != null && !br.IsErased &&
                        (string.Equals(br.Layer, HvacService.LayerHvacRefnet, StringComparison.OrdinalIgnoreCase) ||
                         br.Name.IndexOf("BOCHIAGA", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        allRefnets.Add(br);
                    }
                }
                else if (dxf == "MTEXT")
                {
                    MText mt = tr.GetObject(id, OpenMode.ForRead) as MText;
                    if (mt != null && !mt.IsErased &&
                        string.Equals(mt.Layer, net.PipeLayer, StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(mt.Contents) && mt.Contents.Contains("Ø"))
                    {
                        allLabels.Add(mt);
                        if (mt.TextHeight > 10.0) net.TextHeight = mt.TextHeight;
                    }
                }
            }

            double tol = 45.0;
            HashSet<ObjectId> visitedPipes = new HashSet<ObjectId>();
            HashSet<ObjectId> visitedRefnets = new HashSet<ObjectId>();
            Queue<Point3d> frontier = new Queue<Point3d>();

            // Nếu đoạn mồi là đoạn thẳng nằm trên trục chính -> đưa vào TrunkPipeIds; nếu là L-shape cuối/đầu -> đưa điểm nối vào frontier
            if (IsStraightCollinearWithDir(seedEnt, trunkDir))
            {
                visitedPipes.Add(seedEnt.ObjectId);
                net.TrunkPipeIds.Add(seedEnt.ObjectId);
                frontier.Enqueue(GetEntityStart(seedEnt));
                frontier.Enqueue(GetEntityEnd(seedEnt));
            }
            else
            {
                // Đoạn mồi có gấp khúc (VD: ống dẫn từ Trục đứng bo R=100 vào trục chính) -> dò 2 đầu mút để bám vào bộ chia/trục chính
                frontier.Enqueue(GetEntityStart(seedEnt));
                frontier.Enqueue(GetEntityEnd(seedEnt));
            }

            while (frontier.Count > 0)
            {
                Point3d pt = frontier.Dequeue();

                // 1. Dò các bộ chia NTT-BOCHIAGA nằm thẳng hàng trên trục chính
                for (int i = 0; i < allRefnets.Count; i++)
                {
                    BlockReference br = allRefnets[i];
                    if (visitedRefnets.Contains(br.ObjectId)) continue;

                    double rot = br.Rotation;
                    Vector3d bDir = new Vector3d(Math.Cos(rot), Math.Sin(rot), 0.0);
                    if (Math.Abs(bDir.DotProduct(trunkDir)) < 0.90) continue;

                    Point3d inletPt = new Point3d(br.Position.X, br.Position.Y, 0.0);
                    Point3d straightOutPt = inletPt + bDir * 452.671;

                    if (pt.DistanceTo(inletPt) <= tol || pt.DistanceTo(straightOutPt) <= tol)
                    {
                        visitedRefnets.Add(br.ObjectId);
                        net.TrunkRefnetIds.Add(br.ObjectId);
                        frontier.Enqueue(inletPt);
                        frontier.Enqueue(straightOutPt);
                    }
                }

                // 2. Dò các đoạn ống thẳng cùng phương trục chính
                for (int i = 0; i < allPipes.Count; i++)
                {
                    Entity pipe = allPipes[i];
                    if (visitedPipes.Contains(pipe.ObjectId)) continue;
                    if (!IsStraightCollinearWithDir(pipe, trunkDir)) continue;

                    Point3d pS = GetEntityStart(pipe);
                    Point3d pE = GetEntityEnd(pipe);
                    if (pt.DistanceTo(pS) <= tol || pt.DistanceTo(pE) <= tol)
                    {
                        visitedPipes.Add(pipe.ObjectId);
                        net.TrunkPipeIds.Add(pipe.ObjectId);
                        frontier.Enqueue(pS);
                        frontier.Enqueue(pE);
                    }
                }
            }

            // Gom nhãn MText cho các đoạn trục chính
            HashSet<ObjectId> usedLabels = new HashSet<ObjectId>();
            for (int i = 0; i < net.TrunkPipeIds.Count; i++)
            {
                Entity tp = tr.GetObject(net.TrunkPipeIds[i], OpenMode.ForRead) as Entity;
                MText mt = FindClosestLabel(tp, allLabels, usedLabels);
                if (mt != null)
                {
                    usedLabels.Add(mt.ObjectId);
                    net.TrunkLabelIds.Add(mt.ObjectId);
                }
            }

            // 3. Gom tất cả nhánh con rẽ từ cổng nhánh của từng bộ chia NTT-BOCHIAGA trên trục chính
            for (int r = 0; r < net.TrunkRefnetIds.Count; r++)
            {
                BlockReference br = tr.GetObject(net.TrunkRefnetIds[r], OpenMode.ForRead) as BlockReference;
                if (br == null || br.IsErased) continue;

                double rot = br.Rotation;
                Vector3d bDir = new Vector3d(Math.Cos(rot), Math.Sin(rot), 0.0);
                Vector3d bNorm = new Vector3d(-bDir.Y, bDir.X, 0.0);
                double sign = br.ScaleFactors.Y >= 0 ? 1.0 : -1.0;
                Vector3d perpDir = bNorm * sign;

                Point3d inletPt = new Point3d(br.Position.X, br.Position.Y, 0.0);
                Point3d branchOutPt = inletPt + bDir * 452.671 + perpDir * 122.834;

                for (int i = 0; i < allPipes.Count; i++)
                {
                    Entity pipe = allPipes[i];
                    if (visitedPipes.Contains(pipe.ObjectId)) continue;

                    Point3d pS = GetEntityStart(pipe);
                    Point3d pE = GetEntityEnd(pipe);
                    bool hitStart = pS.DistanceTo(branchOutPt) <= tol;
                    bool hitEnd = pE.DistanceTo(branchOutPt) <= tol;
                    if (hitStart || hitEnd)
                    {
                        visitedPipes.Add(pipe.ObjectId);
                        MText mt = FindClosestLabel(pipe, allLabels, usedLabels);
                        if (mt != null) usedLabels.Add(mt.ObjectId);

                        net.Branches.Add(new BranchAttachment
                        {
                            PipeId = pipe.ObjectId,
                            LabelId = mt != null ? mt.ObjectId : ObjectId.Null,
                            RefnetId = br.ObjectId,
                            IsFromRefnet = true,
                            IsUpstreamRiser = false,
                            MovingAtStart = hitStart,
                            MovingEndOrig = hitStart ? pS : pE,
                            FixedEndPt = hitStart ? pE : pS,
                            RefnetInletOrig = inletPt,
                            RefnetDir = bDir,
                            RefnetBaseNorm = bNorm,
                            RefnetPerpDir = perpDir,
                            OrigRefnetSign = sign,
                            PipeKw = ReadPipeKwOrDefault(pipe, 7.1),
                            Layer = pipe.Layer,
                            ColorIndex = (pipe.Color != null && pipe.Color.ColorIndex > 0) ? pipe.Color.ColorIndex : net.PipeColor,
                            IsLegacyLine = (pipe is Line)
                        });
                        break;
                    }
                }
            }

            // 4. Gom các đoạn nối ở 2 đầu mút của trục chính (đoạn dẫn từ Trục đứng vào đầu nguồn & đoạn đuôi tới dàn lạnh cuối)
            List<Point3d> trunkEndpoints = new List<Point3d>();
            for (int i = 0; i < net.TrunkPipeIds.Count; i++)
            {
                Entity tp = tr.GetObject(net.TrunkPipeIds[i], OpenMode.ForRead) as Entity;
                if (tp == null) continue;
                trunkEndpoints.Add(GetEntityStart(tp));
                trunkEndpoints.Add(GetEntityEnd(tp));
            }
            for (int i = 0; i < net.TrunkRefnetIds.Count; i++)
            {
                BlockReference br = tr.GetObject(net.TrunkRefnetIds[i], OpenMode.ForRead) as BlockReference;
                if (br == null) continue;
                double rot = br.Rotation;
                Vector3d bDir = new Vector3d(Math.Cos(rot), Math.Sin(rot), 0.0);
                Point3d inletPt = new Point3d(br.Position.X, br.Position.Y, 0.0);
                trunkEndpoints.Add(inletPt);
                trunkEndpoints.Add(inletPt + bDir * 452.671);
            }

            for (int i = 0; i < allPipes.Count; i++)
            {
                Entity pipe = allPipes[i];
                if (visitedPipes.Contains(pipe.ObjectId)) continue;

                Point3d pS = GetEntityStart(pipe);
                Point3d pE = GetEntityEnd(pipe);
                bool hitStart = false;
                bool hitEnd = false;
                for (int e = 0; e < trunkEndpoints.Count; e++)
                {
                    if (pS.DistanceTo(trunkEndpoints[e]) <= tol) hitStart = true;
                    if (pE.DistanceTo(trunkEndpoints[e]) <= tol) hitEnd = true;
                }

                if (hitStart ^ hitEnd)
                {
                    visitedPipes.Add(pipe.ObjectId);
                    MText mt = FindClosestLabel(pipe, allLabels, usedLabels);
                    if (mt != null) usedLabels.Add(mt.ObjectId);

                    net.Branches.Add(new BranchAttachment
                    {
                        PipeId = pipe.ObjectId,
                        LabelId = mt != null ? mt.ObjectId : ObjectId.Null,
                        IsFromRefnet = false,
                        IsUpstreamRiser = hitEnd, // End chạm vào đầu trục chính -> Start là Trục đứng
                        MovingAtStart = hitStart,
                        MovingEndOrig = hitStart ? pS : pE,
                        FixedEndPt = hitStart ? pE : pS,
                        RefnetDir = trunkDir,
                        RefnetPerpDir = net.TrunkNormal,
                        PipeKw = ReadPipeKwOrDefault(pipe, 7.1),
                        Layer = pipe.Layer,
                        ColorIndex = (pipe.Color != null && pipe.Color.ColorIndex > 0) ? pipe.Color.ColorIndex : net.PipeColor,
                        IsLegacyLine = (pipe is Line)
                    });
                }
            }

            return net;
        }

        private static double GetOptimalRefnetSign(BranchAttachment br, Vector3d delta)
        {
            if (br == null || !br.IsFromRefnet) return 1.0;
            Point3d newInlet = br.RefnetInletOrig + delta;
            double sideDot = (br.FixedEndPt - newInlet).DotProduct(br.RefnetBaseNorm);
            if (Math.Abs(sideDot) < 10.0) return br.OrigRefnetSign;
            return (sideDot >= 0.0) ? 1.0 : -1.0;
        }

        // --- TÍNH ĐƯỜNG DẪN MỚI CHO TỪNG NHÁNH (TỰ CO DÃN, TỰ LẬT BỘ CHIA & BẺ GÓC KHI CẦN) ---
        private static void ComputeRebuiltBranchWaypoints(
            TrunkNetworkModel net, BranchAttachment br, Vector3d delta,
            out List<Point3d> orderedPts, out double filletR)
        {
            Point3d newMovingPt = br.MovingEndOrig + delta;
            Point3d fixedPt = br.FixedEndPt;
            List<Point3d> ptsFromMoving = new List<Point3d>();
            filletR = 200.0;

            if (br.IsFromRefnet)
            {
                Vector3d uMain = br.RefnetDir;
                double optSign = GetOptimalRefnetSign(br, delta);
                Vector3d perpDir = br.RefnetBaseNorm * optSign;
                Point3d newInlet = br.RefnetInletOrig + delta;
                newMovingPt = newInlet + uMain * 452.671 + perpDir * 122.834;

                double along = (fixedPt - newMovingPt).DotProduct(uMain);
                double perp = (fixedPt - newMovingPt).DotProduct(perpDir);

                if (along >= 220.0 && perp >= 220.0)
                {
                    // Co dãn chuẩn 1 khuỷu vuông góc (lùi 500mm / bo R=200mm)
                    Point3d pCorner = newMovingPt + uMain * along;
                    ptsFromMoving.Add(newMovingPt);
                    ptsFromMoving.Add(pCorner);
                    ptsFromMoving.Add(fixedPt);
                    filletR = Math.Min(200.0, Math.Min(along, perp) * 0.45);
                }
                else if (perp >= 140.0)
                {
                    // Kéo trượt lệch phương hoặc sát ngang -> tự bẻ góc vuông chữ Z (bo R=100mm)
                    double stub = (along >= 160.0) ? Math.Min(along, 300.0) : 240.0;
                    double midPerp = Math.Max(120.0, perp * 0.5);
                    Point3d p1 = newMovingPt + uMain * stub;
                    Point3d p2 = p1 + perpDir * midPerp;
                    Point3d p3 = fixedPt - perpDir * (perp - midPerp);

                    ptsFromMoving.Add(newMovingPt);
                    ptsFromMoving.Add(p1);
                    ptsFromMoving.Add(p2);
                    ptsFromMoving.Add(p3);
                    ptsFromMoving.Add(fixedPt);
                    filletR = 100.0;
                }
                else
                {
                    // Tuyến chính kéo vượt qua hoặc quá sát phía đối diện dàn lạnh -> tự bẻ góc né vòng sang bên (bo R=100mm)
                    double stub = 260.0;
                    double clearPerp = 220.0;
                    Point3d p1 = newMovingPt + uMain * stub;
                    Point3d p2 = p1 + perpDir * clearPerp;
                    double targetAlong = (Math.Abs(along) < 350.0) ? (along >= 0 ? 450.0 : -450.0) : along;
                    Point3d p3 = newMovingPt + uMain * targetAlong + perpDir * clearPerp;
                    Point3d p4 = newMovingPt + uMain * targetAlong + perpDir * perp;

                    ptsFromMoving.Add(newMovingPt);
                    ptsFromMoving.Add(p1);
                    ptsFromMoving.Add(p2);
                    ptsFromMoving.Add(p3);
                    ptsFromMoving.Add(p4);
                    ptsFromMoving.Add(fixedPt);
                    filletR = 100.0;
                }
            }
            else
            {
                // Đoạn nối từ Trục đứng vào đầu trục chính hoặc đoạn đuôi tới dàn lạnh cuối
                Vector3d uMain = net.TrunkDir;
                Vector3d uNorm = net.TrunkNormal;
                double dAlong = (fixedPt - newMovingPt).DotProduct(uMain);
                double dPerp = (fixedPt - newMovingPt).DotProduct(uNorm);

                ptsFromMoving.Add(newMovingPt);
                if (Math.Abs(dAlong) > 10.0 && Math.Abs(dPerp) > 10.0)
                {
                    Point3d pCorner = newMovingPt + uMain * dAlong;
                    ptsFromMoving.Add(pCorner);
                }
                ptsFromMoving.Add(fixedPt);
                filletR = (Math.Min(Math.Abs(dAlong), Math.Abs(dPerp)) >= 450.0) ? 200.0 : 100.0;
            }

            if (!br.MovingAtStart)
            {
                ptsFromMoving.Reverse();
            }
            orderedPts = ptsFromMoving;
        }

        private static void PopulateFilletedPolyline(AcPolyline pl, List<Point3d> rawPts, double cornerRadius)
        {
            List<Point3d> pts = new List<Point3d>();
            for (int i = 0; i < rawPts.Count; i++)
            {
                Point3d p = new Point3d(rawPts[i].X, rawPts[i].Y, 0.0);
                if (pts.Count == 0 || pts[pts.Count - 1].DistanceTo(p) >= 2.0)
                    pts.Add(p);
            }
            if (pts.Count < 2) return;

            if (pts.Count >= 3)
            {
                List<Point3d> cleaned = new List<Point3d>();
                cleaned.Add(pts[0]);
                for (int i = 1; i < pts.Count - 1; i++)
                {
                    Vector3d v1 = (pts[i] - cleaned[cleaned.Count - 1]).GetNormal();
                    Vector3d v2 = (pts[i + 1] - pts[i]).GetNormal();
                    if (v1.GetAngleTo(v2) > 0.02)
                        cleaned.Add(pts[i]);
                }
                cleaned.Add(pts[pts.Count - 1]);
                pts = cleaned;
            }

            List<Point2d> verts = new List<Point2d>();
            List<double> bulges = new List<double>();
            verts.Add(new Point2d(pts[0].X, pts[0].Y));
            bulges.Add(0.0);

            for (int v = 1; v < pts.Count - 1; v++)
            {
                Point3d pPrev = pts[v - 1];
                Point3d pCurr = pts[v];
                Point3d pNext = pts[v + 1];

                double lenIn = pPrev.DistanceTo(pCurr);
                double lenOut = pCurr.DistanceTo(pNext);
                if (lenIn < 2.0 || lenOut < 2.0) continue;

                Vector3d vIn = (pCurr - pPrev).GetNormal();
                Vector3d vOut = (pNext - pCurr).GetNormal();
                double turnAngle = vIn.GetAngleTo(vOut);

                if (turnAngle > 0.05 && turnAngle < Math.PI - 0.05)
                {
                    double halfTan = Math.Tan(turnAngle / 2.0);
                    double maxR = Math.Min(lenIn, lenOut) * 0.45 / Math.Max(0.01, halfTan);
                    double rCorner = Math.Min(cornerRadius > 0 ? cornerRadius : 100.0, maxR);
                    if (rCorner >= 15.0)
                    {
                        double dTan = rCorner * halfTan;
                        Point3d pT1 = pCurr - vIn * dTan;
                        Point3d pT2 = pCurr + vOut * dTan;
                        Point2d pT1_2d = new Point2d(pT1.X, pT1.Y);
                        Point2d pT2_2d = new Point2d(pT2.X, pT2.Y);

                        double crossZ = vIn.X * vOut.Y - vIn.Y * vOut.X;
                        double sign = crossZ >= 0 ? 1.0 : -1.0;
                        double bulge = sign * Math.Tan(turnAngle / 4.0);

                        if (verts[verts.Count - 1].GetDistanceTo(pT1_2d) >= 1.0)
                        {
                            verts.Add(pT1_2d);
                            bulges.Add(bulge);
                        }
                        else
                        {
                            bulges[bulges.Count - 1] = bulge;
                        }
                        verts.Add(pT2_2d);
                        bulges.Add(0.0);
                        continue;
                    }
                }
                Point2d pCurr2d = new Point2d(pCurr.X, pCurr.Y);
                if (verts[verts.Count - 1].GetDistanceTo(pCurr2d) >= 1.0)
                {
                    verts.Add(pCurr2d);
                    bulges.Add(0.0);
                }
            }

            Point2d pEnd2d = new Point2d(pts[pts.Count - 1].X, pts[pts.Count - 1].Y);
            if (verts[verts.Count - 1].GetDistanceTo(pEnd2d) >= 1.0)
            {
                verts.Add(pEnd2d);
                bulges.Add(0.0);
            }
            if (verts.Count < 2) return;

            for (int i = 0; i < verts.Count; i++)
            {
                pl.AddVertexAt(i, verts[i], bulges[i], 0.0, 0.0);
            }
        }

        // --- ÁP DỤNG DỊCH CHUYỂN TRONG 1 TRANSACTION DUY NHẤT (1 MỐC UNDO) ---
        private static void ApplyTrunkDisplacement(Database db, Transaction tr, TrunkNetworkModel net, Vector3d delta)
        {
            Matrix3d disp = Matrix3d.Displacement(delta);
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

            for (int i = 0; i < net.TrunkPipeIds.Count; i++)
            {
                Entity ent = tr.GetObject(net.TrunkPipeIds[i], OpenMode.ForWrite, false) as Entity;
                if (ent != null && !ent.IsErased) ent.TransformBy(disp);
            }
            for (int i = 0; i < net.TrunkRefnetIds.Count; i++)
            {
                ObjectId refId = net.TrunkRefnetIds[i];
                BlockReference bref = tr.GetObject(refId, OpenMode.ForWrite, false) as BlockReference;
                if (bref != null && !bref.IsErased)
                {
                    bref.TransformBy(disp);
                    // Tự động lật cổng nhánh NTT-BOCHIAGA về phía thuận lợi nhất (hướng về dàn lạnh)
                    for (int b = 0; b < net.Branches.Count; b++)
                    {
                        if (net.Branches[b].IsFromRefnet && net.Branches[b].RefnetId == refId)
                        {
                            double optSign = GetOptimalRefnetSign(net.Branches[b], delta);
                            bref.ScaleFactors = new Scale3d(1.0, optSign, 1.0);
                            break;
                        }
                    }
                }
            }
            for (int i = 0; i < net.TrunkLabelIds.Count; i++)
            {
                Entity ent = tr.GetObject(net.TrunkLabelIds[i], OpenMode.ForWrite, false) as Entity;
                if (ent != null && !ent.IsErased) ent.TransformBy(disp);
            }

            for (int i = 0; i < net.Branches.Count; i++)
            {
                BranchAttachment br = net.Branches[i];
                List<Point3d> pts;
                double rFillet;
                ComputeRebuiltBranchWaypoints(net, br, delta, out pts, out rFillet);

                Entity oldEnt = tr.GetObject(br.PipeId, OpenMode.ForWrite, false) as Entity;
                if (oldEnt == null || oldEnt.IsErased) continue;

                // Tạo LWPOLYLINE mới sạch (tránh hoàn toàn lỗi eDegenerateGeometry khi RemoveVertexAt trên Polyline cũ)
                AcPolyline newPl = new AcPolyline();
                PopulateFilletedPolyline(newPl, pts, rFillet);
                if (newPl.NumberOfVertices < 2)
                {
                    newPl.Dispose();
                    continue;
                }

                newPl.Layer = br.Layer;
                newPl.Color = Color.FromColorIndex(ColorMethod.ByAci, br.ColorIndex);
                btr.AppendEntity(newPl);
                tr.AddNewlyCreatedDBObject(newPl, true);

                // Bảo toàn XData NTT_HVAC_PIPE (kW) trên nhánh mới
                try
                {
                    ResultBuffer oldRb = oldEnt.GetXDataForApplication("NTT_HVAC_PIPE");
                    if (oldRb != null)
                    {
                        newPl.XData = oldRb;
                        oldRb.Dispose();
                    }
                }
                catch { }

                oldEnt.Erase();
                AcPolyline targetPl = newPl;

                // Cập nhật lại vị trí & góc xoay cho đúng 1 nhãn MText trên đoạn thẳng dài nhất mới của nhánh
                if (targetPl != null && !br.LabelId.IsNull)
                {
                    MText mt = tr.GetObject(br.LabelId, OpenMode.ForWrite, false) as MText;
                    Point3d segA, segB;
                    if (mt != null && !mt.IsErased && GetLongestStraightSegmentLocal(targetPl, out segA, out segB))
                    {
                        Point3d loc;
                        double rot;
                        ComputeReadablePoseLocal(segA, segB, mt.TextHeight > 0 ? mt.TextHeight : net.TextHeight, out loc, out rot);
                        mt.Location = loc;
                        mt.Rotation = rot;
                    }
                }
            }
        }

        // --- LIVE DRAWJIG 60 FPS ---
        private class GasTrunkDragJig : DrawJig
        {
            private readonly Point3d _basePt;
            private readonly TrunkNetworkModel _net;
            private readonly List<KeyValuePair<ObjectId, Entity>> _previewClones;
            public Point3d CurrentPointWcs { get; private set; }

            public GasTrunkDragJig(Point3d basePt, TrunkNetworkModel net, List<KeyValuePair<ObjectId, Entity>> previewClones)
            {
                _basePt = basePt;
                _net = net;
                _previewClones = previewClones;
                CurrentPointWcs = basePt;
            }

            protected override SamplerStatus Sampler(JigPrompts prompts)
            {
                JigPromptPointOptions jppo = new JigPromptPointOptions("\n[ĐHKK - DTG] Kéo tuyến chính tới vị trí mới (F8 bật/tắt thẳng góc, ESC hủy): ");
                jppo.UseBasePoint = true;
                jppo.BasePoint = _basePt;
                jppo.UserInputControls = UserInputControls.Accept3dCoordinates | UserInputControls.NullResponseAccepted;

                PromptPointResult ppr = prompts.AcquirePoint(jppo);
                if (ppr.Status != PromptStatus.OK) return SamplerStatus.Cancel;
                if (ppr.Value.DistanceTo(CurrentPointWcs) < 1.0) return SamplerStatus.NoChange;

                CurrentPointWcs = ppr.Value;
                return SamplerStatus.OK;
            }

            protected override bool WorldDraw(WorldDraw draw)
            {
                Vector3d delta = CurrentPointWcs - _basePt;
                Matrix3d disp = Matrix3d.Displacement(delta);

                try
                {
                    // Vẽ preview trục chính & các bộ chia NTT-BOCHIAGA (tự lật trực tiếp khi kéo qua dàn lạnh)
                    draw.SubEntityTraits.Color = 4; // Cyan nổi bật khi xem trước
                    for (int i = 0; i < _previewClones.Count; i++)
                    {
                        ObjectId origId = _previewClones[i].Key;
                        using (Entity clone = (Entity)_previewClones[i].Value.Clone())
                        {
                            clone.TransformBy(disp);
                            BlockReference cloneBr = clone as BlockReference;
                            if (cloneBr != null)
                            {
                                for (int b = 0; b < _net.Branches.Count; b++)
                                {
                                    if (_net.Branches[b].IsFromRefnet && _net.Branches[b].RefnetId == origId)
                                    {
                                        double optSign = GetOptimalRefnetSign(_net.Branches[b], delta);
                                        cloneBr.ScaleFactors = new Scale3d(1.0, optSign, 1.0);
                                        break;
                                    }
                                }
                            }
                            draw.Geometry.Draw(clone);
                        }
                    }

                    // Vẽ preview từng nhánh con co dãn & bẻ góc trực tiếp
                    draw.SubEntityTraits.Color = _net.PipeColor;
                    for (int i = 0; i < _net.Branches.Count; i++)
                    {
                        List<Point3d> pts;
                        double rFillet;
                        ComputeRebuiltBranchWaypoints(_net, _net.Branches[i], delta, out pts, out rFillet);
                        using (AcPolyline tempPl = new AcPolyline())
                        {
                            PopulateFilletedPolyline(tempPl, pts, rFillet);
                            if (tempPl.NumberOfVertices >= 2)
                            {
                                draw.Geometry.Draw(tempPl);
                            }
                        }
                    }
                }
                catch { }
                return true;
            }
        }

        // --- CÁC HÀM HỖ TRỢ HÌNH HỌC CỤC BỘ ---
        private static Point3d GetEntityStart(Entity ent)
        {
            if (ent is AcPolyline)
            {
                Point3d p = ((AcPolyline)ent).StartPoint;
                return new Point3d(p.X, p.Y, 0.0);
            }
            if (ent is Line)
            {
                Point3d p = ((Line)ent).StartPoint;
                return new Point3d(p.X, p.Y, 0.0);
            }
            return Point3d.Origin;
        }

        private static Point3d GetEntityEnd(Entity ent)
        {
            if (ent is AcPolyline)
            {
                Point3d p = ((AcPolyline)ent).EndPoint;
                return new Point3d(p.X, p.Y, 0.0);
            }
            if (ent is Line)
            {
                Point3d p = ((Line)ent).EndPoint;
                return new Point3d(p.X, p.Y, 0.0);
            }
            return Point3d.Origin;
        }

        private static bool IsStraightCollinearWithDir(Entity ent, Vector3d dir)
        {
            if (ent is Line)
            {
                Line l = (Line)ent;
                if (l.Length < 2.0) return false;
                Vector3d u = (l.EndPoint - l.StartPoint).GetNormal();
                return Math.Abs(u.DotProduct(dir)) > 0.94;
            }
            if (ent is AcPolyline)
            {
                AcPolyline pl = (AcPolyline)ent;
                if (pl.NumberOfVertices < 2) return false;
                Point3d pS = GetEntityStart(pl);
                Point3d pE = GetEntityEnd(pl);
                double directLen = pS.DistanceTo(pE);
                if (directLen < 2.0) return false;
                // Kiểm tra đường gấp khúc hay đường thẳng: tổng chiều dài gần bằng khoảng cách thẳng đầu-cuối
                if (Math.Abs(pl.Length - directLen) > 15.0) return false;
                Vector3d u = (pE - pS).GetNormal();
                return Math.Abs(u.DotProduct(dir)) > 0.94;
            }
            return false;
        }

        private static bool GetLongestStraightSegmentLocal(Entity ent, out Point3d bestA, out Point3d bestB)
        {
            bestA = Point3d.Origin;
            bestB = Point3d.Origin;
            if (ent is Line)
            {
                Line l = (Line)ent;
                bestA = new Point3d(l.StartPoint.X, l.StartPoint.Y, 0.0);
                bestB = new Point3d(l.EndPoint.X, l.EndPoint.Y, 0.0);
                return bestA.DistanceTo(bestB) > 1.0;
            }
            if (ent is AcPolyline)
            {
                AcPolyline pl = (AcPolyline)ent;
                double bestLen = -1.0;
                int segs = pl.Closed ? pl.NumberOfVertices : pl.NumberOfVertices - 1;
                for (int i = 0; i < segs; i++)
                {
                    try
                    {
                        if (pl.GetSegmentType(i) == SegmentType.Line)
                        {
                            LineSegment3d ls = pl.GetLineSegmentAt(i);
                            if (ls.Length > bestLen)
                            {
                                bestLen = ls.Length;
                                bestA = new Point3d(ls.StartPoint.X, ls.StartPoint.Y, 0.0);
                                bestB = new Point3d(ls.EndPoint.X, ls.EndPoint.Y, 0.0);
                            }
                        }
                    }
                    catch { }
                }
                if (bestLen > 1.0) return true;
                if (pl.NumberOfVertices >= 2)
                {
                    bestA = GetEntityStart(pl);
                    bestB = GetEntityEnd(pl);
                    return bestA.DistanceTo(bestB) > 1.0;
                }
            }
            return false;
        }

        private static MText FindClosestLabel(Entity pipe, List<MText> allLabels, HashSet<ObjectId> usedLabels)
        {
            if (pipe == null) return null;
            Point3d pA, pB;
            if (!GetLongestStraightSegmentLocal(pipe, out pA, out pB)) return null;

            Vector3d v = pB - pA;
            double len = v.Length;
            if (len < 1.0) return null;
            Vector3d u = v / len;

            MText best = null;
            double bestDist = 550.0;
            for (int i = 0; i < allLabels.Count; i++)
            {
                MText mt = allLabels[i];
                if (usedLabels.Contains(mt.ObjectId)) continue;
                Point3d loc = new Point3d(mt.Location.X, mt.Location.Y, 0.0);
                double t = (loc - pA).DotProduct(u);
                if (t >= -40.0 && t <= len + 40.0)
                {
                    Point3d proj = pA + u * t;
                    double d = loc.DistanceTo(proj);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        best = mt;
                    }
                }
            }
            return best;
        }

        private static void ComputeReadablePoseLocal(Point3d pStart, Point3d pEnd, double textHeight, out Point3d location, out double rotation)
        {
            double dist = pStart.DistanceTo(pEnd);
            if (dist < 1.0)
            {
                location = pStart;
                rotation = 0.0;
                return;
            }
            double h = textHeight > 0 ? textHeight : 200.0;
            double offset = (dist < 3.0 * h) ? (h * 1.15 + 40.0) : (h * 0.6 + 15.0);

            Vector3d dir = (pEnd - pStart).GetNormal();
            double angle = Math.Atan2(dir.Y, dir.X);
            if (angle > Math.PI / 2.0 + 1e-4) angle -= Math.PI;
            else if (angle <= -Math.PI / 2.0 + 1e-4) angle += Math.PI;

            Vector3d uRead = new Vector3d(Math.Cos(angle), Math.Sin(angle), 0.0);
            Vector3d nRead = new Vector3d(-uRead.Y, uRead.X, 0.0);
            location = pStart + (pEnd - pStart) * 0.5 + nRead * offset;
            rotation = angle;
        }

        private static double ReadPipeKwOrDefault(Entity ent, double fallbackKw)
        {
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication("NTT_HVAC_PIPE");
                if (rb != null)
                {
                    TypedValue[] vals = rb.AsArray();
                    for (int i = 0; i < vals.Length; i++)
                    {
                        if (vals[i].TypeCode == (int)DxfCode.ExtendedDataReal)
                        {
                            double v = Convert.ToDouble(vals[i].Value);
                            if (v > 0) return v;
                        }
                    }
                }
            }
            catch { }
            return fallbackKw;
        }
    }
}
