using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Reactor tự động xóa toàn bộ phụ kiện riêng của đường ống điện (Kẹp V280/Omega, Măng sông E242,
    /// Đầu nối E258/Ruột gà, Co/Lơi 45°, Box V240 2L giữa tuyến, Nhãn chữ PVC/FLEX, Lên/Xuống/Đá Z)
    /// khi kỹ sư bấm phím DELETE hoặc lệnh ERASE chuẩn của AutoCAD.
    /// Cơ chế 2 tầng: Tầng 1 theo ROUTE_ID (chính xác 100%, không xóa nhầm ống song song sát nhau)
    /// + Tầng 2 fallback hình học chặt cho ống cũ chưa có ROUTE_ID.
    /// Bảo vệ tuyệt đối: KHÔNG xóa Hộp Vuông, TMC, Hộp V240 3/4 ngả dùng chung.
    /// </summary>
    public static class ConduitAutoEraseService
    {
        public const string AutoEraseAppDomainSlot = "TAIAI_CONDUIT_AUTOERASE_V1";

        private static bool _enabled = false;
        private static int _internalDepth = 0;
        private static bool _isEraseCmdActive = false;
        private static Document _hookedDoc = null;
        private static readonly List<ErasedPipeSnapshot> _pendingErasedPipes = new List<ErasedPipeSnapshot>();

        private class ErasedPipeSnapshot
        {
            public ObjectId PipeId;
            public string RouteId;
            public string RunId;
            public int DiameterMm;
            public List<Point3d> CenterlinePts;
            public ObjectId BtrIdToPurge;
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
            _pendingErasedPipes.Clear();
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
                _pendingErasedPipes.Clear();
            }
        }

        private static void OnCommandCancelled(object sender, CommandEventArgs e)
        {
            _isEraseCmdActive = false;
            _pendingErasedPipes.Clear();
        }

        private static void OnObjectErased(object sender, ObjectErasedEventArgs e)
        {
            if (!_enabled || !_isEraseCmdActive || _internalDepth > 0 || e == null || !e.Erased || e.DBObject == null)
                return;

            try
            {
                Entity ent = e.DBObject as Entity;
                if (ent == null) return;

                BlockReference br = ent as BlockReference;
                if (br != null)
                {
                    Database db = br.Database;
                    if (db == null) return;

                    string bn = "";
                    ObjectId btrId = br.BlockTableRecord;
                    using (Transaction tr = db.TransactionManager.StartOpenCloseTransaction())
                    {
                        bn = ConduitService.GetEffectiveBlockNameInternal(br, tr).ToUpperInvariant();
                        bool isSingleRunBlock = bn.StartsWith("NTT_ONGCUNGLIEN_") || bn.StartsWith("NTT_RUOTGALIEN_");
                        bool isLegacyPipe = Regex.IsMatch(bn, @"^NTT_(ONGCUNG|RUOTGA_THANG|EMT_ONGTHANG|IMC_ONGTHANG|FMC_THANG)_D(\d+)$");
                        if (!isSingleRunBlock && !isLegacyPipe)
                        {
                            tr.Commit();
                            return;
                        }

                        string routeId;
                        ConduitService.TryReadConduitRouteId(br, out routeId);
                        string runId;
                        bool isC, cS, cE;
                        ConduitService.TryReadConduitRunMetaInternal(br, out runId, out isC, out cS, out cE);

                        int diam = 20;
                        ConduitKind xk; string xe; double xl;
                        if (!ConduitService.TryReadConduitXDataInternal(br, out xk, out diam, out xe, out xl))
                        {
                            Match md = Regex.Match(bn, @"_D(\d+)");
                            if (md.Success) int.TryParse(md.Groups[1].Value, out diam);
                            diam = ConduitParams.NormalizeDiameter(diam);
                        }

                        List<Point3d> pts = ConduitService.ExtractCenterlineSamplePointsFromPipe(br, tr);
                        _pendingErasedPipes.Add(new ErasedPipeSnapshot
                        {
                            PipeId = br.ObjectId,
                            RouteId = routeId,
                            RunId = runId,
                            DiameterMm = diam,
                            CenterlinePts = pts,
                            BtrIdToPurge = isSingleRunBlock ? btrId : ObjectId.Null
                        });
                        tr.Commit();
                    }
                    return;
                }

                // Tương thích ngược nếu bản vẽ có tuyến ống dạng LWPOLYLINE rời
                Polyline pl = ent as Polyline;
                if (pl != null && string.Equals(pl.Layer, ConduitService.LayerConduitCenter, StringComparison.OrdinalIgnoreCase))
                {
                    string runId;
                    bool isCenter, cS, cE;
                    if (ConduitService.TryReadConduitRunMetaInternal(pl, out runId, out isCenter, out cS, out cE) && isCenter)
                    {
                        string routeId;
                        ConduitService.TryReadConduitRouteId(pl, out routeId);
                        int diam = 20;
                        ConduitKind xk; string xe; double xl;
                        ConduitService.TryReadConduitXDataInternal(pl, out xk, out diam, out xe, out xl);

                        List<Point3d> pts = new List<Point3d>();
                        for (int i = 0; i < pl.NumberOfVertices; i++)
                        {
                            Point3d vp = pl.GetPoint3dAt(i);
                            pts.Add(new Point3d(vp.X, vp.Y, 0.0));
                        }
                        _pendingErasedPipes.Add(new ErasedPipeSnapshot
                        {
                            PipeId = pl.ObjectId,
                            RouteId = routeId,
                            RunId = runId,
                            DiameterMm = diam,
                            CenterlinePts = pts,
                            BtrIdToPurge = ObjectId.Null
                        });
                    }
                }
            }
            catch { }
        }

        private static bool IsProtectedSharedBlock(string upperBn)
        {
            if (string.IsNullOrEmpty(upperBn)) return true;
            if (upperBn.StartsWith("NTT_BOXVUONG_") || upperBn.StartsWith("NTT_THEP_BOXVUONG_")) return true;
            if (upperBn.StartsWith("NTT_BOXCHIANGA_") || upperBn.StartsWith("NTT_THEP_BOXTRON_")) return true;
            if (upperBn.StartsWith("NTT_TE_ONG_") || upperBn.StartsWith("NTT_THEP_CODUC_") || upperBn.StartsWith("NTT_THEP_TEDUC_")) return true;
            if (upperBn.StartsWith("NTT_TRAY_") || upperBn.StartsWith("NTT_TRUNKING_") || upperBn.StartsWith("NTT_LADDER_")) return true;
            if (upperBn.Contains("CABLE TRAY") || upperBn.Contains("CABLE_TRAY") || upperBn.Contains("LADDER") || upperBn.Contains("TRUNKING")) return true;
            return false;
        }

        private static bool IsOwnedConduitAccessoryBlock(string upperBn, bool hasSameRouteId)
        {
            if (string.IsNullOrEmpty(upperBn) || IsProtectedSharedBlock(upperBn)) return false;

            if (upperBn.StartsWith("NTT_KEPONG_") || upperBn.StartsWith("NTT_THEP_KEP")) return true;
            if (upperBn.StartsWith("NTT_MANGSONG_") || upperBn.StartsWith("NTT_EMT_KHOPNOI_") || upperBn.StartsWith("NTT_IMC_KHOPNOIREN_")) return true;
            if (upperBn.StartsWith("NTT_DAUNOIREN_") || upperBn.StartsWith("NTT_DAUNOIRUOTGA_") ||
                upperBn.StartsWith("NTT_EMT_DAUNOIHOP_") || upperBn.StartsWith("NTT_IMC_DAUNOIHOP_") || upperBn.StartsWith("NTT_FMC_DAUNOIHOP_")) return true;
            if (upperBn.StartsWith("NTT_CO90_ONG_") || upperBn.StartsWith("NTT_CO45_ONG_") || upperBn.StartsWith("NTT_UONONG_") ||
                upperBn.StartsWith("NTT_THEP_CO90_") || upperBn.StartsWith("NTT_THEP_CO45_")) return true;
            if (upperBn.StartsWith("NTT_RUOTGA_CONG") || upperBn.StartsWith("NTT_FMC_CONG")) return true;
            if (upperBn.StartsWith("NTT_ONGLENXUONG_") || upperBn.StartsWith("NTT_DAZ_")) return true;

            // Khi khớp đúng ROUTE_ID -> xóa kèm Nối giảm / Khớp nối chuyển tiếp và các đoạn thẳng nối tiếp thuộc đúng tuyến đó
            if (hasSameRouteId && (upperBn.StartsWith("NTT_NOIGIAM_") || upperBn.StartsWith("NTT_THEP_NOIGIAM_") ||
                                   upperBn.StartsWith("NTT_NOICUNGRUOTGA_") || upperBn.StartsWith("NTT_EMT_NOIFMC_") || upperBn.StartsWith("NTT_IMC_NOIFMC_") ||
                                   upperBn.StartsWith("NTT_ONGCUNG_D") || upperBn.StartsWith("NTT_RUOTGA_THANG_D") ||
                                   upperBn.StartsWith("NTT_EMT_ONGTHANG_D") || upperBn.StartsWith("NTT_IMC_ONGTHANG_D") || upperBn.StartsWith("NTT_FMC_THANG_D")))
                return true;

            return false;
        }

        private static bool IsPointNearPolylineSegment(
            List<Point3d> polyPts,
            Point3d pt,
            double maxPerpDist,
            double endPad,
            double? requiredAxisAngleRad,
            out bool isNearEndpoint)
        {
            isNearEndpoint = false;
            if (polyPts == null || polyPts.Count < 2) return false;
            Point3d p2 = new Point3d(pt.X, pt.Y, 0.0);

            Point3d firstPt = polyPts[0];
            Point3d lastPt = polyPts[polyPts.Count - 1];
            if (p2.DistanceTo(firstPt) <= 45.0 || p2.DistanceTo(lastPt) <= 45.0)
                isNearEndpoint = true;

            for (int i = 0; i < polyPts.Count - 1; i++)
            {
                Point3d a = polyPts[i];
                Point3d b = polyPts[i + 1];
                Vector3d v = b - a;
                double len = v.Length;
                if (len < 1.0) continue;
                Vector3d dir = v.GetNormal();
                Vector3d norm = new Vector3d(-dir.Y, dir.X, 0.0);

                Vector3d rel = p2 - a;
                double t = rel.DotProduct(dir);
                double dPerp = Math.Abs(rel.DotProduct(norm));
                if (t < -endPad || t > len + endPad) continue;
                if (dPerp > maxPerpDist) continue;

                if (requiredAxisAngleRad.HasValue)
                {
                    Vector3d accDir = new Vector3d(Math.Cos(requiredAxisAngleRad.Value), Math.Sin(requiredAxisAngleRad.Value), 0.0);
                    if (Math.Abs(accDir.DotProduct(dir)) < 0.80) continue;
                }
                return true;
            }
            return false;
        }

        private static List<List<Point3d>> CollectSurvivingPipePolylines(BlockTableRecord ms, Transaction tr)
        {
            List<List<Point3d>> list = new List<List<Point3d>>();
            foreach (ObjectId oid in ms)
            {
                if (!oid.IsValid || oid.IsErased) continue;
                Entity ent = tr.GetObject(oid, OpenMode.ForRead) as Entity;
                if (ent == null) continue;
                BlockReference br = ent as BlockReference;
                if (br != null)
                {
                    string bn = ConduitService.GetEffectiveBlockNameInternal(br, tr).ToUpperInvariant();
                    if (bn.StartsWith("NTT_ONGCUNGLIEN_") || bn.StartsWith("NTT_RUOTGALIEN_"))
                    {
                        List<Point3d> pts = ConduitService.ExtractCenterlineSamplePointsFromPipe(br, tr);
                        if (pts != null && pts.Count >= 2) list.Add(pts);
                    }
                    else if (Regex.IsMatch(bn, @"^NTT_(ONGCUNG|RUOTGA_THANG|EMT_ONGTHANG|IMC_ONGTHANG|FMC_THANG)_D(\d+)$"))
                    {
                        double baseLen = (bn.Contains("RUOTGA") || bn.Contains("FMC")) ? 500.0 : 1000.0;
                        double lenMm = Math.Abs(br.ScaleFactors.X) * baseLen;
                        Vector3d dir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0);
                        Point3d s = new Point3d(br.Position.X, br.Position.Y, 0.0);
                        list.Add(new List<Point3d> { s, s + dir * lenMm });
                    }
                }
            }
            return list;
        }

        private static bool IsPointOnAnySurvivingPipe(
            List<List<Point3d>> survivingPolys,
            Point3d pt,
            double maxPerpDist,
            double endPad,
            double? requiredAxisAngleRad)
        {
            if (survivingPolys == null || survivingPolys.Count == 0) return false;
            bool dummy;
            for (int i = 0; i < survivingPolys.Count; i++)
            {
                if (IsPointNearPolylineSegment(survivingPolys[i], pt, maxPerpDist, endPad, requiredAxisAngleRad, out dummy))
                    return true;
            }
            return false;
        }

        private static void OnCommandEnded(object sender, CommandEventArgs e)
        {
            if (!_enabled || !_isEraseCmdActive || _internalDepth > 0)
            {
                _isEraseCmdActive = false;
                _pendingErasedPipes.Clear();
                return;
            }

            _isEraseCmdActive = false;
            if (_pendingErasedPipes.Count == 0) return;

            Document doc = sender as Document;
            if (doc == null || doc.Database == null)
            {
                _pendingErasedPipes.Clear();
                return;
            }

            List<ErasedPipeSnapshot> snapshots = new List<ErasedPipeSnapshot>(_pendingErasedPipes);
            _pendingErasedPipes.Clear();

            HashSet<string> erasedRouteIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> erasedRunIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<ErasedPipeSnapshot> legacyFallbackPipes = new List<ErasedPipeSnapshot>();

            for (int i = 0; i < snapshots.Count; i++)
            {
                ErasedPipeSnapshot s = snapshots[i];
                if (!string.IsNullOrEmpty(s.RouteId)) erasedRouteIds.Add(s.RouteId);
                else legacyFallbackPipes.Add(s);

                if (!string.IsNullOrEmpty(s.RunId)) erasedRunIds.Add(s.RunId);
            }

            int deletedAccessories = 0;
            using (BeginInternalScope())
            using (DocumentLock docLock = doc.LockDocument())
            {
                try
                {
                    Database db = doc.Database;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                        List<ObjectId> toErase = new List<ObjectId>();
                        List<List<Point3d>> survivingPipePolys = CollectSurvivingPipePolylines(ms, tr);

                        foreach (ObjectId oid in ms)
                        {
                            if (!oid.IsValid || oid.IsErased) continue;
                            Entity ent = tr.GetObject(oid, OpenMode.ForRead) as Entity;
                            if (ent == null) continue;

                            string entRouteId;
                            bool hasRoute = ConduitService.TryReadConduitRouteId(ent, out entRouteId) && erasedRouteIds.Contains(entRouteId);

                            string entRunId;
                            bool isC, cS, cE;
                            bool hasRun = ConduitService.TryReadConduitRunMetaInternal(ent, out entRunId, out isC, out cS, out cE)
                                          && erasedRunIds.Contains(entRunId);

                            // A. Block phụ kiện (PVC & Ống thép EMT/IMC/FMC)
                            BlockReference br = ent as BlockReference;
                            if (br != null)
                            {
                                string bn = ConduitService.GetEffectiveBlockNameInternal(br, tr).ToUpperInvariant();
                                if (IsProtectedSharedBlock(bn)) continue;

                                Point3d pos = new Point3d(br.Position.X, br.Position.Y, 0.0);

                                // Tầng 1: Khớp ROUTE_ID (bảo vệ nếu phụ kiện nằm trực tiếp trên 1 ống còn sống khác)
                                if (hasRoute && IsOwnedConduitAccessoryBlock(bn, true))
                                {
                                    bool onSurviving = IsPointOnAnySurvivingPipe(survivingPipePolys, pos, 14.0, 6.0, br.Rotation);
                                    if (!onSurviving)
                                    {
                                        toErase.Add(oid);
                                        continue;
                                    }
                                }

                                // Tầng 2: Quét hình học chặt trên MỌI ống vừa xóa (dọn sạch cả ống thép EMT/IMC/FMC & ống đã cắt rẽ nhánh trước đó!)
                                bool isClampOrCoup = bn.StartsWith("NTT_KEPONG_") || bn.StartsWith("NTT_THEP_KEP") ||
                                                     bn.StartsWith("NTT_MANGSONG_") || bn.StartsWith("NTT_EMT_KHOPNOI_") || bn.StartsWith("NTT_IMC_KHOPNOIREN_");
                                bool isConn = bn.StartsWith("NTT_DAUNOIREN_") || bn.StartsWith("NTT_DAUNOIRUOTGA_") ||
                                              bn.StartsWith("NTT_EMT_DAUNOIHOP_") || bn.StartsWith("NTT_IMC_DAUNOIHOP_") || bn.StartsWith("NTT_FMC_DAUNOIHOP_") ||
                                              bn.StartsWith("NTT_NOIGIAM_") || bn.StartsWith("NTT_THEP_NOIGIAM_") ||
                                              bn.StartsWith("NTT_NOICUNGRUOTGA_") || bn.StartsWith("NTT_EMT_NOIFMC_") || bn.StartsWith("NTT_IMC_NOIFMC_");

                                if (isClampOrCoup || isConn)
                                {
                                    if (IsPointOnAnySurvivingPipe(survivingPipePolys, pos, isClampOrCoup ? 15.0 : 18.0, isClampOrCoup ? 8.0 : 35.0, br.Rotation))
                                        continue;

                                    for (int pi = 0; pi < snapshots.Count; pi++)
                                    {
                                        ErasedPipeSnapshot lp = snapshots[pi];
                                        if (lp.CenterlinePts == null || lp.CenterlinePts.Count < 2) continue;
                                        bool nearEnd;
                                        if (isClampOrCoup)
                                        {
                                            if (IsPointNearPolylineSegment(lp.CenterlinePts, pos, 16.0, 12.0, br.Rotation, out nearEnd))
                                            {
                                                toErase.Add(oid);
                                                break;
                                            }
                                        }
                                        else if (isConn)
                                        {
                                            if (IsPointNearPolylineSegment(lp.CenterlinePts, pos, 18.0, 52.0, br.Rotation, out nearEnd) && nearEnd)
                                            {
                                                toErase.Add(oid);
                                                break;
                                            }
                                        }
                                    }
                                }
                                continue;
                            }

                            // B. Nhãn chữ PVC Ø / FLEX Ø / EMT Ø / IMC Ø / FMC Ø
                            MText mt = ent as MText;
                            if (mt != null && string.Equals(mt.Layer, ConduitService.LayerConduitText, StringComparison.OrdinalIgnoreCase))
                            {
                                Point3d pos = new Point3d(mt.Location.X, mt.Location.Y, 0.0);
                                bool onSurvivingLbl = IsPointOnAnySurvivingPipe(survivingPipePolys, pos, 75.0, 15.0, mt.Rotation);

                                if (hasRoute && !onSurvivingLbl)
                                {
                                    toErase.Add(oid);
                                    continue;
                                }

                                if (!onSurvivingLbl)
                                {
                                    for (int pi = 0; pi < snapshots.Count; pi++)
                                    {
                                        ErasedPipeSnapshot lp = snapshots[pi];
                                        if (lp.CenterlinePts == null || lp.CenterlinePts.Count < 2) continue;
                                        double maxDist = lp.DiameterMm * 0.5 + 95.0;
                                        bool nearEnd;
                                        if (IsPointNearPolylineSegment(lp.CenterlinePts, pos, maxDist, 25.0, mt.Rotation, out nearEnd))
                                        {
                                            toErase.Add(oid);
                                            break;
                                        }
                                    }
                                }
                                continue;
                            }

                            // C. Tương thích ngược: Polyline / Line cùng RUN_ID
                            if (hasRun && (ent is Polyline || ent is Line))
                            {
                                toErase.Add(oid);
                            }
                        }

                        for (int i = 0; i < toErase.Count; i++)
                        {
                            DBObject delObj = tr.GetObject(toErase[i], OpenMode.ForWrite);
                            if (delObj != null && !delObj.IsErased)
                            {
                                delObj.Erase(true);
                                deletedAccessories++;
                            }
                        }

                        // Dọn sạch BlockTableRecord tạm (NTT_OngCungLien_* / NTT_RuotGaLien_*) không còn tham chiếu
                        for (int i = 0; i < snapshots.Count; i++)
                        {
                            ObjectId btrId = snapshots[i].BtrIdToPurge;
                            if (btrId.IsNull || !btrId.IsValid || btrId.IsErased) continue;
                            try
                            {
                                BlockTableRecord btrDel = tr.GetObject(btrId, OpenMode.ForRead) as BlockTableRecord;
                                if (btrDel != null && btrDel.GetBlockReferenceIds(true, false).Count == 0)
                                {
                                    btrDel.UpgradeOpen();
                                    btrDel.Erase(true);
                                }
                            }
                            catch { }
                        }

                        tr.Commit();
                    }

                    // Tự động hạ cấp Hộp chia ngả V240 (4 -> 3 -> 2/2L -> 1 ngả) theo các tuyến ống còn sống quanh hộp
                    List<List<Point3d>> erasedPipePolys = new List<List<Point3d>>();
                    for (int i = 0; i < snapshots.Count; i++)
                    {
                        if (snapshots[i].CenterlinePts != null && snapshots[i].CenterlinePts.Count >= 2)
                            erasedPipePolys.Add(snapshots[i].CenterlinePts);
                    }
                    int downgradedV240 = ConduitService.DowngradeV240BoxesAfterPipeErase(db, erasedPipePolys, erasedRouteIds);

                    if ((deletedAccessories > 0 || downgradedV240 > 0) && doc.Editor != null)
                    {
                        if (deletedAccessories > 0 && downgradedV240 > 0)
                        {
                            doc.Editor.WriteMessage(string.Format(
                                "\n[ỐNG ĐIỆN - AUTO ERASE] ✓ Đã xóa kèm {0} phụ kiện/nhãn & tự hạ cấp {1} Hộp V240 khớp các nhánh còn lại.\n",
                                deletedAccessories, downgradedV240));
                        }
                        else if (deletedAccessories > 0)
                        {
                            doc.Editor.WriteMessage(string.Format(
                                "\n[ỐNG ĐIỆN - AUTO ERASE] ✓ Đã tự động xóa kèm {0} phụ kiện/nhãn thuộc tuyến ống vừa xóa.\n",
                                deletedAccessories));
                        }
                        else
                        {
                            doc.Editor.WriteMessage(string.Format(
                                "\n[HỘP V240] ✓ Đã tự động hạ cấp {0} Hộp chia ngả V240 khớp các nhánh ống còn lại.\n",
                                downgradedV240));
                        }
                    }
                }
                catch { }
            }
        }
    }
}
