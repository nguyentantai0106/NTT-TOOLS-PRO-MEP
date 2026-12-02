using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Gi = Autodesk.AutoCAD.GraphicsInterface;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Phân hệ thiết kế & vẽ Ống Điện Cứng uPVC & Ống Ruột Gà (D16-D40) chuẩn SINO-VANLOCK (BS 4607).
    /// Sử dụng 100% 95 Block thư viện trong Thư Viện\Điện\Ống điện\NTT_*.dwg, GPU Overlay 120 FPS (Zoom/Pan tự do),
    /// tự chèn Đầu nối ren E258 / Đầu nối ruột gà ngay mép thành Thang/Khay/Trunking (TMC) cùng cao độ.
    /// </summary>
    public static class ConduitService
    {
        public const string LayerConduitRigid = "MEP_ELEC_CONDUIT";
        public const string LayerConduitFit = "MEP_ELEC_CONDUIT_FIT";
        public const string LayerConduitFlex = "MEP_ELEC_FLEX";
        public const string LayerConduitCenter = "MEP_ELEC_CONDUIT_CENTER";
        public const string LayerConduitText = "MEP_ELEC_CONDUIT_TEXT";

        private const string ConduitXDataAppName = "NTT_CONDUIT_DATA";
        private const string ActiveConduitParamsSlot = "NTT_CONDUIT_ACTIVE_PARAMS_DATA_V1";

        #region Tra cứu thư viện & XData cao độ

        public static string GetConduitLibraryPath()
        {
            string devPath = @"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\Thư Viện\Điện\Ống điện";
            if (Directory.Exists(devPath)) return devPath;

            try
            {
                string asmLoc = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(asmLoc))
                {
                    string dir = Path.GetDirectoryName(asmLoc);
                    string p1 = Path.Combine(dir, @"Thư Viện\Điện\Ống điện");
                    if (Directory.Exists(p1)) return p1;
                }
            }
            catch { }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string bundlePath = Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thư Viện\Điện\Ống điện");
            if (Directory.Exists(bundlePath)) return bundlePath;

            return devPath;
        }

        public static void PublishActiveParams(ConduitParams p)
        {
            if (p == null) return;
            try
            {
                string packed = string.Format(CultureInfo.InvariantCulture,
                    "CDT|{0}|{1}|{2}|{3}|{4}|{5:F3}|{6:F3}|{7}|{8}|{9}|{10:F2}",
                    (int)p.Kind,
                    ConduitParams.NormalizeDiameter(p.DiameterMm),
                    (int)p.JunctionMode,
                    (int)p.ClampKind,
                    (p.ElevationText ?? "+3.20m").Replace("|", "/").Trim(),
                    p.ClampSpacingM > 0.2 ? p.ClampSpacingM : 1.2,
                    p.StickLengthM > 0.5 ? p.StickLengthM : 2.92,
                    p.InsertCouplings ? 1 : 0,
                    p.InsertClamps ? 1 : 0,
                    p.AddAnnotations ? 1 : 0,
                    p.TextHeightMm > 0.5 ? p.TextHeightMm : 200.0);
                AppDomain.CurrentDomain.SetData(ActiveConduitParamsSlot, packed);
            }
            catch { }
        }

        public static ConduitParams PeekActiveParams()
        {
            try
            {
                string packed = AppDomain.CurrentDomain.GetData(ActiveConduitParamsSlot) as string;
                if (string.IsNullOrEmpty(packed)) return null;
                return UnpackParams(packed);
            }
            catch { return null; }
        }

        public static ConduitParams ConsumeActiveParams()
        {
            ConduitParams p = PeekActiveParams();
            try { AppDomain.CurrentDomain.SetData(ActiveConduitParamsSlot, null); } catch { }
            return p;
        }

        private static ConduitParams UnpackParams(string raw)
        {
            if (string.IsNullOrEmpty(raw) || !raw.StartsWith("CDT|")) return null;
            string[] parts = raw.Split('|');
            if (parts.Length < 11) return null;
            ConduitParams p = new ConduitParams();
            int kVal, dVal, jmVal, ckVal;
            double spVal, stVal, thVal;
            if (int.TryParse(parts[1], out kVal)) p.Kind = (ConduitKind)kVal;
            if (int.TryParse(parts[2], out dVal)) p.DiameterMm = ConduitParams.NormalizeDiameter(dVal);
            if (int.TryParse(parts[3], out jmVal)) p.JunctionMode = (ConduitJunctionMode)jmVal;
            if (int.TryParse(parts[4], out ckVal)) p.ClampKind = (ConduitClampKind)ckVal;
            p.ElevationText = parts[5];
            if (double.TryParse(parts[6], NumberStyles.Any, CultureInfo.InvariantCulture, out spVal) && spVal > 0.2) p.ClampSpacingM = spVal;
            if (double.TryParse(parts[7], NumberStyles.Any, CultureInfo.InvariantCulture, out stVal) && stVal > 0.5) p.StickLengthM = stVal;
            p.InsertCouplings = parts[8] == "1";
            p.InsertClamps = parts[9] == "1";
            p.AddAnnotations = parts[10] == "1";
            if (parts.Length >= 12 && double.TryParse(parts[11], NumberStyles.Any, CultureInfo.InvariantCulture, out thVal) && thVal > 0.5)
                p.TextHeightMm = thVal;
            return p;
        }

        /// <summary>
        /// Cập nhật cỡ chữ ghi chú Ống Điện & Ruột Gà (layer MEP_ELEC_CONDUIT_TEXT) cho các đối tượng đã vẽ trên bản vẽ.
        /// </summary>
        public static int UpdateConduitTextScaleOnDrawing(Document doc, double textHeightMm, bool interactivePick = false)
        {
            if (doc == null || textHeightMm <= 0.1) return 0;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            int updated = 0;

            using (DocumentLock docLock = doc.LockDocument())
            {
                List<ObjectId> targetIds = new List<ObjectId>();
                bool useSelection = false;

                if (interactivePick)
                {
                    PromptSelectionOptions pso = new PromptSelectionOptions();
                    pso.MessageForAdding = "\n[ỐNG ĐIỆN CỠ CHỮ] Quét chọn các nhãn Ống Điện cần đổi cỡ chữ (hoặc ENTER áp dụng TOÀN BẢN VẼ): ";
                    TypedValue[] filterVals = new TypedValue[] { new TypedValue((int)DxfCode.Start, "MTEXT,TEXT") };
                    PromptSelectionResult psr = ed.GetSelection(pso, new SelectionFilter(filterVals));
                    if (psr.Status == PromptStatus.Cancel) return 0;
                    if (psr.Status == PromptStatus.OK && psr.Value != null && psr.Value.Count > 0)
                    {
                        useSelection = true;
                        foreach (SelectedObject so in psr.Value)
                            if (so != null) targetIds.Add(so.ObjectId);
                    }
                }
                else
                {
                    PromptSelectionResult imp = ed.SelectImplied();
                    if (imp.Status == PromptStatus.OK && imp.Value != null && imp.Value.Count > 0)
                    {
                        useSelection = true;
                        foreach (SelectedObject so in imp.Value)
                            if (so != null) targetIds.Add(so.ObjectId);
                    }
                }

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    if (!useSelection)
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                        foreach (ObjectId id in ms) targetIds.Add(id);
                    }

                    for (int i = 0; i < targetIds.Count; i++)
                    {
                        ObjectId id = targetIds[i];
                        if (!id.IsValid || id.IsErased) continue;
                        Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null || !string.Equals(ent.Layer, LayerConduitText, StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (ent is MText)
                        {
                            ent.UpgradeOpen();
                            MText mt = (MText)ent;
                            // Đổi điểm neo về BottomCenter nếu nhãn cũ đang là MiddleCenter để đáy chữ khóa cứng, phóng to luôn nở ra xa mép ống
                            if (mt.Attachment != AttachmentPoint.BottomCenter)
                            {
                                Vector3d upDir = new Vector3d(-Math.Sin(mt.Rotation), Math.Cos(mt.Rotation), 0.0);
                                double oldH = mt.TextHeight;
                                if (mt.Attachment == AttachmentPoint.MiddleCenter || mt.Attachment == AttachmentPoint.MiddleLeft || mt.Attachment == AttachmentPoint.MiddleRight)
                                    mt.Location = mt.Location - upDir * (oldH * 0.5);
                                else if (mt.Attachment == AttachmentPoint.TopCenter || mt.Attachment == AttachmentPoint.TopLeft || mt.Attachment == AttachmentPoint.TopRight)
                                    mt.Location = mt.Location - upDir * oldH;
                                mt.Attachment = AttachmentPoint.BottomCenter;
                            }
                            mt.TextHeight = textHeightMm;
                            updated++;
                        }
                        else if (ent is DBText)
                        {
                            ent.UpgradeOpen();
                            DBText dt = (DBText)ent;
                            dt.Height = textHeightMm;
                            updated++;
                        }
                    }
                    tr.Commit();
                }
            }

            if (updated > 0)
            {
                try { ed.Regen(); } catch { }
                ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN CỠ CHỮ] Đã cập nhật cỡ chữ {0:0.#}mm cho {1} nhãn Ống Điện trên bản vẽ!\n", textHeightMm, updated));
            }
            return updated;
        }

        private static void EnsureLayer(Database db, Transaction tr, string layerName, short colorIndex)
        {
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (!lt.Has(layerName))
            {
                lt.UpgradeOpen();
                LayerTableRecord ltr = new LayerTableRecord();
                ltr.Name = layerName;
                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
        }

        private static void EnsureAllConduitLayers(Database db, Transaction tr)
        {
            EnsureLayer(db, tr, LayerConduitRigid, 2);
            EnsureLayer(db, tr, LayerConduitFit, 3);
            EnsureLayer(db, tr, LayerConduitFlex, 4);
            EnsureLayer(db, tr, LayerConduitCenter, 8);
            EnsureLayer(db, tr, LayerConduitText, 7);
        }

        private static void EnsureRegApp(Database db, Transaction tr, string appName)
        {
            RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!rat.Has(appName))
            {
                rat.UpgradeOpen();
                RegAppTableRecord ratr = new RegAppTableRecord();
                ratr.Name = appName;
                rat.Add(ratr);
                tr.AddNewlyCreatedDBObject(ratr, true);
            }
        }

        private static void StampConduitXData(Database db, Transaction tr, Entity ent, ConduitParams p, double lengthMm)
        {
            if (db == null || tr == null || ent == null || p == null) return;
            try
            {
                EnsureRegApp(db, tr, ConduitXDataAppName);
                string payload = string.Format(CultureInfo.InvariantCulture,
                    "CDT|{0}|{1}|{2}|{3}|{4}|{5:F1}",
                    (int)p.Kind,
                    ConduitParams.NormalizeDiameter(p.DiameterMm),
                    (int)p.JunctionMode,
                    (int)p.ClampKind,
                    (p.ElevationText ?? "+3.00m").Replace("|", "/").Trim(),
                    lengthMm);
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, ConduitXDataAppName),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    ent.XData = rb;
                }
            }
            catch { }
        }

        private static bool TryReadConduitXData(Entity ent, out ConduitKind kind, out int diamMm, out string elevText, out double lenMm)
        {
            kind = ConduitKind.Rigid;
            diamMm = 20;
            elevText = "";
            lenMm = 0.0;
            if (ent == null) return false;
            try
            {
                using (ResultBuffer rb = ent.GetXDataForApplication(ConduitXDataAppName))
                {
                    if (rb == null) return false;
                    foreach (TypedValue tv in rb)
                    {
                        if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string s = tv.Value.ToString();
                            if (!s.StartsWith("CDT|")) continue;
                            string[] parts = s.Split('|');
                            if (parts.Length < 6) continue;
                            int kv, dv;
                            if (int.TryParse(parts[1], out kv)) kind = (ConduitKind)kv;
                            if (int.TryParse(parts[2], out dv)) diamMm = ConduitParams.NormalizeDiameter(dv);
                            elevText = parts[5];
                            if (parts.Length >= 7)
                                double.TryParse(parts[6], NumberStyles.Any, CultureInfo.InvariantCulture, out lenMm);
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool TryParseElevationMm(string elevText, out double mm)
        {
            mm = 0.0;
            if (string.IsNullOrWhiteSpace(elevText)) return false;
            string s = elevText.Trim().ToUpperInvariant().Replace(",", ".");
            Match m = Regex.Match(s, @"([+-]?\d+(?:\.\d+)?)");
            if (!m.Success) return false;
            double val;
            if (!double.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out val)) return false;

            if (s.Contains("MM"))
            {
                mm = val;
            }
            else if (s.Contains("M") || Math.Abs(val) < 100.0)
            {
                mm = val * 1000.0;
            }
            else
            {
                mm = val;
            }
            return true;
        }

        public static bool AreSameElevation(string elevA, string elevB)
        {
            double mmA, mmB;
            bool okA = TryParseElevationMm(elevA, out mmA);
            bool okB = TryParseElevationMm(elevB, out mmB);
            if (!okA && !okB) return true;
            if (!okA || !okB) return false;
            return Math.Abs(mmA - mmB) <= 1.0;
        }

        /// <summary>
        /// Nạp 100% Block từ file .dwg trong Thư Viện\Điện\Ống điện\ bằng Side Database an toàn (gọi ngoài Transaction ghi).
        /// </summary>
        public static ObjectId EnsureConduitBlockImported(Database targetDb, string blockName, bool forceReload = false)
        {
            if (targetDb == null || string.IsNullOrEmpty(blockName)) return ObjectId.Null;

            if (!forceReload)
            {
                using (Transaction tr = targetDb.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(targetDb.BlockTableId, OpenMode.ForRead);
                    if (bt.Has(blockName))
                    {
                        ObjectId id = bt[blockName];
                        tr.Commit();
                        return id;
                    }
                    tr.Commit();
                }
            }

            string libDir = GetConduitLibraryPath();
            string filePath = Path.Combine(libDir, blockName + ".dwg");
            if (!File.Exists(filePath)) return ObjectId.Null;

            try
            {
                using (Database sourceDb = new Database(false, true))
                {
                    sourceDb.ReadDwgFile(filePath, FileOpenMode.OpenForReadAndAllShare, true, "");
                    ObjectId existingSrcId = ObjectId.Null;
                    using (Transaction trSrc = sourceDb.TransactionManager.StartTransaction())
                    {
                        BlockTable btSrc = (BlockTable)trSrc.GetObject(sourceDb.BlockTableId, OpenMode.ForRead);
                        if (btSrc.Has(blockName)) existingSrcId = btSrc[blockName];
                        trSrc.Commit();
                    }

                    if (!existingSrcId.IsNull)
                    {
                        ObjectIdCollection ids = new ObjectIdCollection { existingSrcId };
                        IdMapping map = new IdMapping();
                        sourceDb.WblockCloneObjects(ids, targetDb.BlockTableId, map, DuplicateRecordCloning.Replace, false);
                        using (Transaction trDest = targetDb.TransactionManager.StartTransaction())
                        {
                            BlockTable btDest = (BlockTable)trDest.GetObject(targetDb.BlockTableId, OpenMode.ForRead);
                            if (btDest.Has(blockName))
                            {
                                ObjectId res = btDest[blockName];
                                trDest.Commit();
                                return res;
                            }
                            trDest.Commit();
                        }
                    }

                    return targetDb.Insert(blockName, sourceDb, true);
                }
            }
            catch
            {
                return ObjectId.Null;
            }
        }

        private static string GetEffectiveBlockName(BlockReference bref, Transaction tr)
        {
            if (bref == null) return "";
            try
            {
                if (bref.IsDynamicBlock && !bref.DynamicBlockTableRecord.IsNull)
                {
                    BlockTableRecord dynBtr = tr.GetObject(bref.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (dynBtr != null && !string.IsNullOrEmpty(dynBtr.Name)) return dynBtr.Name;
                }
            }
            catch { }
            return bref.Name ?? "";
        }

        private static BlockReference InsertBlockWithAtts(
            BlockTableRecord ms,
            Transaction tr,
            ObjectId btrId,
            Point3d pos,
            double rotation,
            Scale3d scale,
            string layerName,
            ConduitParams p,
            double lengthMm)
        {
            if (btrId.IsNull) return null;
            BlockReference br = new BlockReference(pos, btrId);
            br.Layer = layerName;
            br.Rotation = rotation;
            br.ScaleFactors = scale;
            ms.AppendEntity(br);
            tr.AddNewlyCreatedDBObject(br, true);

            BlockTableRecord btrDef = tr.GetObject(btrId, OpenMode.ForRead) as BlockTableRecord;
            if (btrDef != null && btrDef.HasAttributeDefinitions)
            {
                foreach (ObjectId attId in btrDef)
                {
                    AttributeDefinition attDef = tr.GetObject(attId, OpenMode.ForRead) as AttributeDefinition;
                    if (attDef == null || attDef.Constant) continue;
                    AttributeReference attRef = new AttributeReference();
                    attRef.SetAttributeFromBlock(attDef, br.BlockTransform);
                    br.AttributeCollection.AppendAttribute(attRef);
                    tr.AddNewlyCreatedDBObject(attRef, true);
                }
            }

            StampConduitXData(ms.Database, tr, br, p, lengthMm);
            return br;
        }

        #endregion

        #region GPU Overlay 120 FPS (Zero-Allocation PointMonitor)

        private static void DrawConduitOverlay(Gi.ViewportDraw vd, Point3d startWcs, Point3d curWcs, ConduitParams p)
        {
            if (vd == null || p == null) return;
            Point3d cur2d = new Point3d(curWcs.X, curWcs.Y, startWcs.Z);
            Vector3d dir2d = new Vector3d(cur2d.X - startWcs.X, cur2d.Y - startWcs.Y, 0.0);
            double dist = dir2d.Length;
            if (dist < 4.0) return;

            Vector3d dir = dir2d.GetNormal();
            Vector3d normal = new Vector3d(-dir.Y, dir.X, 0.0);
            double r = Math.Max(8.0, p.DiameterMm / 2.0);

            Gi.ViewportGeometry geom = vd.Geometry;
            vd.SubEntityTraits.Color = (short)(p.Kind == ConduitKind.Flex ? 4 : 2);
            geom.WorldLine(startWcs + normal * r, cur2d + normal * r);
            geom.WorldLine(startWcs - normal * r, cur2d - normal * r);
            geom.WorldLine(startWcs + normal * r, startWcs - normal * r);
            geom.WorldLine(cur2d + normal * r, cur2d - normal * r);

            if (p.Kind == ConduitKind.Flex)
            {
                double step = Math.Max(12.0, dist / 35.0);
                double cur = step;
                while (cur < dist - 8.0)
                {
                    Point3d cPt = startWcs + dir * cur;
                    geom.WorldLine(cPt + normal * r, cPt - normal * r);
                    cur += step;
                }
            }

            vd.SubEntityTraits.Color = 8;
            geom.WorldLine(startWcs, cur2d);
        }

        #endregion

        #region Nhận diện mép Thang / Khay / Trunking (TMC) để chèn Đầu Răng E258 / Ruột Gà

        private class DetectedTmcEdgeHit
        {
            public Point3d CenterlinePt { get; set; }
            public Point3d OuterEdgePt { get; set; }
            public Vector3d MainNormal { get; set; }
            public Vector3d OutwardDir { get; set; }
            public string ElevationText { get; set; }
            public double MainWidth { get; set; }
        }

        private class CachedTmcSegment
        {
            public Point3d StartPt;
            public Vector3d Dir;
            public Vector3d Normal;
            public double LengthMm;
            public double WidthMm;
            public string ElevationText;
        }

        private static bool TryReadTmcElevationFromXData(Entity ent, out string elevText, out double widthMm)
        {
            elevText = "";
            widthMm = 0.0;
            if (ent == null) return false;
            try
            {
                using (ResultBuffer rb = ent.GetXDataForApplication("NTT_TMC_DATA"))
                {
                    if (rb == null) return false;
                    foreach (TypedValue tv in rb)
                    {
                        if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string s = tv.Value.ToString();
                            if (!s.StartsWith("TMC|")) continue;
                            string[] parts = s.Split('|');
                            if (parts.Length >= 3)
                                double.TryParse(parts[2], NumberStyles.Any, CultureInfo.InvariantCulture, out widthMm);
                            if (parts.Length >= 9)
                                elevText = parts[8];
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static List<CachedTmcSegment> ScanAllTmcSegments(Database db)
        {
            List<CachedTmcSegment> list = new List<CachedTmcSegment>();
            if (db == null) return list;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                // Thu thập các đường tim TMC để đo chuẩn xác chiều dài cả các đoạn Ladder cũ
                List<Line> centerLines = new List<Line>();
                foreach (ObjectId cid in ms)
                {
                    if (!cid.IsValid || cid.IsErased) continue;
                    Line cln = tr.GetObject(cid, OpenMode.ForRead) as Line;
                    if (cln != null && string.Equals(cln.Layer, "MEP_ELEC_TMC_CENTERLINE", StringComparison.OrdinalIgnoreCase))
                        centerLines.Add(cln);
                }

                foreach (ObjectId id in ms)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null) continue;

                    string bn = GetEffectiveBlockName(br, tr).ToUpperInvariant();
                    if (bn.Contains("TEE") || bn.Contains("ELBOW") || bn.Contains("GIADO") || bn.Contains("CROSS") || bn.Contains("REDUCER"))
                        continue;

                    double segW = 0.0, segL = 0.0;
                    Match m = Regex.Match(bn, @"^NTT_(TRAY|TRUNKING|LADDER)_(\d+)X(\d+)$");
                    if (m.Success)
                    {
                        double.TryParse(m.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out segW);
                        double.TryParse(m.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out segL);
                        segW *= Math.Abs(br.ScaleFactors.Y);
                        segL *= Math.Abs(br.ScaleFactors.X);
                    }
                    else if (bn.Contains("CABLE_TRAY") || bn.Contains("CABLE TRAY") || bn.Contains("LADDER") || bn.Contains("TRUNKING"))
                    {
                        bool isLad = bn.Contains("LADDER");
                        segW = Math.Abs(br.ScaleFactors.Y) * 300.0;
                        segL = Math.Abs(br.ScaleFactors.X) * (isLad ? 300.0 : 500.0);
                        Point3d p0 = new Point3d(br.Position.X, br.Position.Y, 0.0);
                        Vector3d d0 = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                        for (int ci = 0; ci < centerLines.Count; ci++)
                        {
                            Line cln = centerLines[ci];
                            Point3d lp1 = new Point3d(cln.StartPoint.X, cln.StartPoint.Y, 0.0);
                            Point3d lp2 = new Point3d(cln.EndPoint.X, cln.EndPoint.Y, 0.0);
                            double lLen = lp1.DistanceTo(lp2);
                            if (lLen <= segL + 5.0) continue;
                            if (lp1.DistanceTo(p0) < 15.0 && (lp2 - lp1).GetNormal().DotProduct(d0) > 0.99)
                            {
                                segL = lLen;
                                break;
                            }
                            if (lp2.DistanceTo(p0) < 15.0 && (lp1 - lp2).GetNormal().DotProduct(d0) > 0.99)
                            {
                                segL = lLen;
                                break;
                            }
                        }
                    }
                    else
                    {
                        continue;
                    }

                    string tmcElev;
                    double xdW;
                    TryReadTmcElevationFromXData(br, out tmcElev, out xdW);
                    if (xdW > 40.0 && segW <= 1.0) segW = xdW;
                    if (segW < 40.0 || segL < 20.0) continue;

                    Point3d startPt = new Point3d(br.Position.X, br.Position.Y, 0.0);
                    Vector3d dir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                    Vector3d normal = new Vector3d(-dir.Y, dir.X, 0.0);

                    list.Add(new CachedTmcSegment
                    {
                        StartPt = startPt,
                        Dir = dir,
                        Normal = normal,
                        LengthMm = segL,
                        WidthMm = segW,
                        ElevationText = tmcElev
                    });
                }
                tr.Commit();
            }
            return list;
        }

        private static DetectedTmcEdgeHit FindBestTmcEdgeHit(List<CachedTmcSegment> segs, Point3d wcsPt)
        {
            if (segs == null || segs.Count == 0) return null;
            Point3d pt2d = new Point3d(wcsPt.X, wcsPt.Y, 0.0);
            DetectedTmcEdgeHit best = null;
            double bestScore = double.MaxValue;

            for (int i = 0; i < segs.Count; i++)
            {
                CachedTmcSegment s = segs[i];
                Vector3d rel = pt2d - s.StartPt;
                double tAlong = rel.DotProduct(s.Dir);
                double dPerp = rel.DotProduct(s.Normal);
                double absPerp = Math.Abs(dPerp);
                double halfW = s.WidthMm / 2.0;

                if (tAlong < -25.0 || tAlong > s.LengthMm + 25.0) continue;
                // Cho phép bấm ở BẤT KỲ vị trí nào trên thân/mép máng (từ tâm ra ngoài mép + 100mm) -> tự hút chính xác về đường mép ngoài!
                if (absPerp > halfW + 100.0) continue;

                double edgeDist = Math.Abs(absPerp - halfW);
                if (edgeDist < bestScore)
                {
                    bestScore = edgeDist;
                    double sideSign = dPerp >= 0.0 ? 1.0 : -1.0;
                    Vector3d outward = s.Normal * sideSign;
                    double clampedT = Math.Max(15.0, Math.Min(s.LengthMm - 15.0, tAlong));
                    Point3d clPt = s.StartPt + s.Dir * clampedT;
                    Point3d edgePt = clPt + outward * halfW;

                    best = new DetectedTmcEdgeHit
                    {
                        CenterlinePt = clPt,
                        OuterEdgePt = edgePt,
                        MainNormal = s.Normal,
                        OutwardDir = outward,
                        ElevationText = s.ElevationText,
                        MainWidth = s.WidthMm
                    };
                }
            }
            return best;
        }

        private static DetectedTmcEdgeHit TryDetectTmcEdgeAtPoint(Database db, Point3d wcsPt)
        {
            return FindBestTmcEdgeHit(ScanAllTmcSegments(db), wcsPt);
        }

        /// <summary>
        /// Vẽ dấu hút nam châm trực quan ngay trên mép thành Thang/Khay/Trunking khi rê chuột lại gần (0 allocation GPU Overlay).
        /// </summary>
        private static void DrawTmcEdgeSnapMarker(Gi.ViewportDraw vd, DetectedTmcEdgeHit hit, ConduitParams p)
        {
            if (vd == null || hit == null || p == null) return;
            bool sameElev = string.IsNullOrEmpty(hit.ElevationText) || AreSameElevation(hit.ElevationText, p.ElevationText);
            Gi.ViewportGeometry geom = vd.Geometry;
            vd.SubEntityTraits.Color = (short)(sameElev ? 3 : 1); // Xanh lá = khớp cao độ sẵn sàng chèn đầu răng; Đỏ = khác cao độ

            Point3d ep = hit.OuterEdgePt;
            Vector3d outD = hit.OutwardDir;
            Vector3d tang = new Vector3d(-outD.Y, outD.X, 0.0);
            double sz = Math.Max(18.0, p.DiameterMm * 0.9);

            // Hình thoi bắt dính mép máng + mũi tên đầu răng
            Point3d p1 = ep + tang * sz;
            Point3d p2 = ep + outD * sz;
            Point3d p3 = ep - tang * sz;
            Point3d p4 = ep - outD * sz;
            geom.WorldLine(p1, p2);
            geom.WorldLine(p2, p3);
            geom.WorldLine(p3, p4);
            geom.WorldLine(p4, p1);
            geom.WorldLine(ep - tang * (sz * 1.6), ep + tang * (sz * 1.6));
        }

        /// <summary>
        /// Chèn Đầu nối ren E258 (cho ống cứng) hoặc Đầu nối ruột gà ngay mép thành Thang/Khay/Trunking
        /// (vai lục giác ngoài áp sát mép ngoài TMC, đai ốc khóa áp mặt trong thành TMC, cổ ren thò vào trong TMC)
        /// và trả về tọa độ miệng socket để nối thân ống khít 0.00mm.
        /// </summary>
        private static Point3d InsertTmcEdgeConnector(
            Document doc,
            DetectedTmcEdgeHit tmcHit,
            ConduitParams p,
            List<ObjectId> outCreatedIds)
        {
            int d = ConduitParams.NormalizeDiameter(p.DiameterMm);
            string connBlockName = (p.Kind == ConduitKind.Flex)
                ? ("NTT_DauNoiRuotGa_D" + d)
                : ("NTT_DauNoiRen_D" + d);
            string connLayer = (p.Kind == ConduitKind.Flex) ? LayerConduitFlex : LayerConduitFit;

            // Trong block NTT_DauNoiRen_D* & NTT_DauNoiRuotGa_D*:
            // x = -lSock .. 0 (cổ nong ống), x = 0 .. 4.5 (vai lục giác ngoài), x = 4.5 .. lThd (ren + đai ốc khóa trong)
            double lSock = 1.0 * d + 6.0;
            double lFlange = 4.5;

            // Đặt Origin tại OuterEdgePt + OutwardDir * lFlange, xoay +X hướng VÀO TRONG TMC (-OutwardDir)
            Point3d insertPt = tmcHit.OuterEdgePt + tmcHit.OutwardDir * lFlange;
            Vector3d inwardDir = -tmcHit.OutwardDir;
            double rot = Math.Atan2(inwardDir.Y, inwardDir.X);
            Point3d socketMouthPt = tmcHit.OuterEdgePt + tmcHit.OutwardDir * (lFlange + lSock);

            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId btrId = EnsureConduitBlockImported(doc.Database, connBlockName);
                if (btrId.IsNull) return tmcHit.OuterEdgePt;

                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    EnsureAllConduitLayers(doc.Database, tr);
                    BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    BlockReference br = InsertBlockWithAtts(ms, tr, btrId, insertPt, rot, new Scale3d(1, 1, 1), connLayer, p, 0.0);
                    if (br != null && outCreatedIds != null) outCreatedIds.Add(br.ObjectId);
                    tr.Commit();
                }
            }

            return socketMouthPt;
        }

        #endregion

        #region Nhận diện ống điện có sẵn (Rẽ nhánh Tê/Box V240, Nối Cứng-Ruột Gà, Nối Giảm)

        private class DetectedConduitHit
        {
            public ObjectId BlockId { get; set; }
            public ConduitKind Kind { get; set; }
            public int DiameterMm { get; set; }
            public string ElevationText { get; set; }
            public Point3d StartPt { get; set; }
            public Point3d EndPt { get; set; }
            public Vector3d Dir { get; set; }
            public Vector3d Normal { get; set; }
            public double LengthMm { get; set; }
            public double ProjAlong { get; set; }
            public Point3d CenterPt { get; set; }
            public bool IsAtEndpoint { get; set; }
            public bool IsAtEnd { get; set; } // true = EndPt, false = StartPt
        }

        private static DetectedConduitHit TryDetectConduitAtPoint(Database db, Point3d wcsPt, HashSet<ObjectId> excludeIds)
        {
            if (db == null) return null;
            Point3d pt2d = new Point3d(wcsPt.X, wcsPt.Y, 0.0);
            DetectedConduitHit best = null;
            double bestDist = double.MaxValue;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId id in ms)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    if (excludeIds != null && excludeIds.Contains(id)) continue;

                    BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null) continue;

                    string bn = GetEffectiveBlockName(br, tr).ToUpperInvariant();
                    Match m = Regex.Match(bn, @"^NTT_(ONGCUNG|RUOTGA_THANG)_D(\d+)$");
                    if (!m.Success) continue;

                    ConduitKind kind = (m.Groups[1].Value == "RUOTGA_THANG") ? ConduitKind.Flex : ConduitKind.Rigid;
                    int diam = 20;
                    int.TryParse(m.Groups[2].Value, out diam);
                    diam = ConduitParams.NormalizeDiameter(diam);

                    double baseLen = (kind == ConduitKind.Flex) ? 500.0 : 1000.0;
                    double segLen = Math.Abs(br.ScaleFactors.X) * baseLen;

                    ConduitKind xdKind;
                    int xdDiam;
                    string xdElev;
                    double xdLen;
                    if (TryReadConduitXData(br, out xdKind, out xdDiam, out xdElev, out xdLen))
                    {
                        if (xdLen > 10.0) segLen = xdLen;
                    }
                    else
                    {
                        xdElev = "";
                    }

                    if (segLen < 15.0) continue;

                    Point3d pStart = new Point3d(br.Position.X, br.Position.Y, 0.0);
                    Vector3d dir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                    Vector3d normal = new Vector3d(-dir.Y, dir.X, 0.0);
                    Point3d pEnd = pStart + dir * segLen;

                    Vector3d rel = pt2d - pStart;
                    double tAlong = rel.DotProduct(dir);
                    double dPerp = Math.Abs(rel.DotProduct(normal));

                    if (tAlong < -35.0 || tAlong > segLen + 35.0) continue;
                    double tol = Math.Max(35.0, diam * 1.4);
                    if (dPerp > tol) continue;

                    if (dPerp < bestDist)
                    {
                        bestDist = dPerp;
                        bool nearStart = Math.Abs(tAlong) <= 35.0;
                        bool nearEnd = Math.Abs(tAlong - segLen) <= 35.0;
                        double clampedT = Math.Max(0.0, Math.Min(segLen, tAlong));

                        best = new DetectedConduitHit
                        {
                            BlockId = id,
                            Kind = kind,
                            DiameterMm = diam,
                            ElevationText = xdElev,
                            StartPt = pStart,
                            EndPt = pEnd,
                            Dir = dir,
                            Normal = normal,
                            LengthMm = segLen,
                            ProjAlong = clampedT,
                            CenterPt = pStart + dir * clampedT,
                            IsAtEndpoint = nearStart || nearEnd,
                            IsAtEnd = nearEnd && !nearStart
                        };
                    }
                }
                tr.Commit();
            }
            return best;
        }

        private static string GetReducerBlockName(int d1, int d2)
        {
            int big = Math.Max(d1, d2);
            int small = Math.Min(d1, d2);
            if (big == 20 && small == 16) return "NTT_NoiGiam_D20x16";
            if (big == 25 && small == 20) return "NTT_NoiGiam_D25x20";
            if (big == 32 && small == 25) return "NTT_NoiGiam_D32x25";
            if (big == 40 && small == 32) return "NTT_NoiGiam_D40x32";
            return null;
        }

        /// <summary>
        /// Cắt thân ống cứng chính và luôn chèn Hộp chia ngả 3 ngả kiểu V (V240: NTT_BoxChiaNga_3_D*) tại mọi điểm rẽ/đâm nhánh.
        /// Trả về điểm miệng nhánh để bắt đầu ống nhánh khít 0.00mm.
        /// </summary>
        private static bool SplitRigidConduitAndInsertBranchJunction(
            Document doc,
            DetectedConduitHit hit,
            Vector3d branchDir,
            ConduitParams branchParams,
            out Point3d branchMouthPt)
        {
            branchMouthPt = hit.CenterPt;
            if (doc == null || hit == null || branchParams == null) return false;

            int dMain = hit.DiameterMm;
            string juncBlockName = "NTT_BoxChiaNga_3_D" + dMain;

            // Khoảng cắt khớp 0.00mm theo kích thước thực tế Hộp V240 trong build_conduit_blocks.lsp: rb + s
            double halfCut = Math.Max(32.5, 1.32 * dMain) + 0.85 * dMain;

            // Xoay Hộp V240 3 ngả sao cho nhánh +Y trùng branchDir (2 ngả thẳng 0° & 180° nằm dọc thân ống chính)
            double rotJunc = Math.Atan2(branchDir.Y, branchDir.X) - Math.PI / 2.0;
            branchMouthPt = hit.CenterPt + branchDir * halfCut;

            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId juncBtrId = EnsureConduitBlockImported(doc.Database, juncBlockName);
                ObjectId pipeBtrId = EnsureConduitBlockImported(doc.Database, "NTT_OngCung_D" + dMain);
                if (juncBtrId.IsNull || pipeBtrId.IsNull) return false;

                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    EnsureAllConduitLayers(doc.Database, tr);
                    BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    // Xóa đoạn ống cũ
                    if (hit.BlockId.IsValid && !hit.BlockId.IsErased)
                    {
                        DBObject oldEnt = tr.GetObject(hit.BlockId, OpenMode.ForWrite);
                        if (oldEnt != null && !oldEnt.IsErased) oldEnt.Erase(true);
                    }

                    ConduitParams mainP = branchParams.Clone();
                    mainP.Kind = ConduitKind.Rigid;
                    mainP.DiameterMm = dMain;
                    mainP.ElevationText = string.IsNullOrEmpty(hit.ElevationText) ? branchParams.ElevationText : hit.ElevationText;

                    double mainRot = Math.Atan2(hit.Dir.Y, hit.Dir.X);
                    double leftLen = hit.ProjAlong - halfCut;
                    if (leftLen >= 10.0)
                    {
                        InsertBlockWithAtts(ms, tr, pipeBtrId, hit.StartPt, mainRot,
                            new Scale3d(leftLen / 1000.0, 1.0, 1.0), LayerConduitRigid, mainP, leftLen);
                    }

                    double rightStartAlong = hit.ProjAlong + halfCut;
                    double rightLen = hit.LengthMm - rightStartAlong;
                    if (rightLen >= 10.0)
                    {
                        Point3d rStart = hit.StartPt + hit.Dir * rightStartAlong;
                        InsertBlockWithAtts(ms, tr, pipeBtrId, rStart, mainRot,
                            new Scale3d(rightLen / 1000.0, 1.0, 1.0), LayerConduitRigid, mainP, rightLen);
                    }

                    InsertBlockWithAtts(ms, tr, juncBtrId, hit.CenterPt, rotJunc,
                        new Scale3d(1.0, 1.0, 1.0), LayerConduitFit, mainP, 0.0);

                    tr.Commit();
                }
            }
            return true;
        }

        #endregion

        #region Động cơ vẽ tuyến ống theo danh sách điểm (Ống Cứng & Ống Ruột Gà)

        /// <summary>
        /// Tạo hoặc tái sử dụng Block cung uốn liền cây ống (dùng lò xo uốn cho D16/D20/D25, R = 6×D, không đầu nong).
        /// Gốc (0,0) đặt tại đỉnh giao 2 đường tim, hướng vào +X, rẽ trái (+Y) góc turnDeg.
        /// </summary>
        private static ObjectId EnsureSmoothBendBlockInTransaction(
            Database db,
            Transaction tr,
            int d,
            double bendRadiusMm,
            double turnRad)
        {
            int rInt = (int)Math.Round(bendRadiusMm);
            int degInt = (int)Math.Round(turnRad * 180.0 / Math.PI);
            string blkName = string.Format("NTT_UonOng_D{0}_R{1}_A{2}", d, rInt, degInt);

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (bt.Has(blkName)) return bt[blkName];

            bt.UpgradeOpen();
            BlockTableRecord btr = new BlockTableRecord();
            btr.Name = blkName;
            btr.Origin = Point3d.Origin;
            ObjectId btrId = bt.Add(btr);
            tr.AddNewlyCreatedDBObject(btr, true);

            double r = d / 2.0;
            double ri = Math.Max(1.0, r - 1.8);
            double setback = bendRadiusMm * Math.Tan(turnRad / 2.0);
            Point3d arcCenter = new Point3d(-setback, bendRadiusMm, 0.0);
            double aStart = -Math.PI / 2.0;
            double aEnd = aStart + turnRad;

            Arc[] arcs = new Arc[]
            {
                new Arc(arcCenter, Math.Max(1.0, bendRadiusMm + r), aStart, aEnd),
                new Arc(arcCenter, Math.Max(1.0, bendRadiusMm - r), aStart, aEnd),
                new Arc(arcCenter, Math.Max(1.0, bendRadiusMm + ri), aStart, aEnd),
                new Arc(arcCenter, Math.Max(1.0, bendRadiusMm - ri), aStart, aEnd),
                new Arc(arcCenter, Math.Max(1.0, bendRadiusMm), aStart, aEnd)
            };
            string[] layers = new string[]
            {
                LayerConduitRigid,
                LayerConduitRigid,
                LayerConduitCenter,
                LayerConduitCenter,
                LayerConduitCenter
            };

            for (int i = 0; i < arcs.Length; i++)
            {
                arcs[i].Layer = layers[i];
                arcs[i].Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                btr.AppendEntity(arcs[i]);
                tr.AddNewlyCreatedDBObject(arcs[i], true);
            }

            return btrId;
        }

        private static double GetCornerSetback(ConduitParams p, bool is45Deg)
        {
            int d = ConduitParams.NormalizeDiameter(p.DiameterMm);
            if (p.Kind == ConduitKind.Flex)
            {
                return 3.0 * d; // NTT_RuotGa_Cong90_D*: radB = 3.0 * d
            }
            if (p.JunctionMode == ConduitJunctionMode.JunctionBoxV240)
            {
                return Math.Max(32.5, 1.32 * d) + 0.85 * d; // V240 2L box: rb + s
            }
            if (is45Deg)
            {
                double radB = 3.2 * d;
                double tDist = radB * Math.Tan(Math.PI / 8.0);
                return tDist + 0.85 * d; // NTT_Co45_Ong_D*
            }
            return 3.2 * d + 0.85 * d; // NTT_Co90_Ong_D*: radB + s
        }

        public static ConduitRouteResult DrawConduitAlongPoints(
            Document doc,
            List<Point3d> pts,
            ConduitParams p,
            List<ObjectId> outCreatedIds = null)
        {
            ConduitRouteResult res = new ConduitRouteResult();
            if (doc == null || pts == null || pts.Count < 2 || p == null) return res;

            int d = ConduitParams.NormalizeDiameter(p.DiameterMm);
            p.DiameterMm = d;
            Database db = doc.Database;

            string pipeBlkName = (p.Kind == ConduitKind.Flex) ? ("NTT_RuotGa_Thang_D" + d) : ("NTT_OngCung_D" + d);
            string elbow90BlkName = (p.Kind == ConduitKind.Flex)
                ? ("NTT_RuotGa_Cong90_D" + d)
                : (p.JunctionMode == ConduitJunctionMode.JunctionBoxV240 ? ("NTT_BoxChiaNga_2L_D" + d) : ("NTT_Co90_Ong_D" + d));
            string elbow45BlkName = (p.Kind == ConduitKind.Flex) ? ("NTT_RuotGa_Cong90_D" + d) : ("NTT_Co45_Ong_D" + d);
            string coupBlkName = "NTT_MangSong_D" + d;
            string clampBlkName = (p.ClampKind == ConduitClampKind.Omega) ? ("NTT_KepOng_Omega_D" + d) : ("NTT_KepOng_C_D" + d);

            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId pipeBtrId = EnsureConduitBlockImported(db, pipeBlkName);
                ObjectId elbow90BtrId = EnsureConduitBlockImported(db, elbow90BlkName);
                ObjectId elbow45BtrId = EnsureConduitBlockImported(db, elbow45BlkName);
                ObjectId coupBtrId = (p.Kind == ConduitKind.Rigid && p.InsertCouplings) ? EnsureConduitBlockImported(db, coupBlkName) : ObjectId.Null;
                ObjectId clampBtrId = p.InsertClamps
                    ? EnsureConduitBlockImported(db, clampBlkName, p.ClampKind == ConduitClampKind.ClipC_V280)
                    : ObjectId.Null;

                if (pipeBtrId.IsNull) return res;

                int segCount = pts.Count - 1;
                double[] trimStart = new double[segCount];
                double[] trimEnd = new double[segCount];

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureAllConduitLayers(db, tr);
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    // 1. Chèn uốn cong liền ống (D16/D20/D25, R=6×D) hoặc Co rời 90°/45° (D32/D40) hoặc Box 2L V240 tại các đỉnh góc
                    for (int i = 1; i < pts.Count - 1; i++)
                    {
                        Vector3d vIn = pts[i] - pts[i - 1];
                        Vector3d vOut = pts[i + 1] - pts[i];
                        double lenIn = vIn.Length;
                        double lenOut = vOut.Length;
                        if (lenIn < 10.0 || lenOut < 10.0) continue;

                        Vector3d dIn = vIn.GetNormal();
                        Vector3d dOut = vOut.GetNormal();
                        double dot = Math.Max(-1.0, Math.Min(1.0, dIn.DotProduct(dOut)));
                        double turnRad = Math.Acos(dot);
                        double turnDeg = turnRad * 180.0 / Math.PI;
                        double crossZ = dIn.X * dOut.Y - dIn.Y * dOut.X;

                        if (turnDeg < 15.0) continue;

                        double rotCorner = Math.Atan2(dIn.Y, dIn.X);
                        Scale3d sclCorner = (crossZ >= 0.0) ? new Scale3d(1.0, 1.0, 1.0) : new Scale3d(1.0, -1.0, 1.0);

                        // D16 / D20 / D25 chế độ Co/Uốn -> Uốn cong liền cây ống bằng lò xo (R = 6×D, màu vàng liền mạch, không đầu nong)
                        bool useSmoothSpringBend = (p.Kind == ConduitKind.Rigid &&
                            p.JunctionMode == ConduitJunctionMode.ElbowAndTee &&
                            d <= 25);

                        if (useSmoothSpringBend)
                        {
                            double tanHalf = Math.Tan(turnRad / 2.0);
                            if (tanHalf < 0.01) continue;
                            double bendR = 6.0 * d; // Chuẩn IEC 61386: D16->96, D20->120, D25->150mm
                            double maxSetback = Math.Min(lenIn, lenOut) * 0.45;
                            double setback = bendR * tanHalf;
                            if (setback > maxSetback)
                            {
                                setback = maxSetback;
                                bendR = Math.Max(d * 1.5, setback / tanHalf);
                            }

                            trimEnd[i - 1] = Math.Max(trimEnd[i - 1], setback);
                            trimStart[i] = Math.Max(trimStart[i], setback);

                            double arcLenMm = bendR * turnRad;
                            res.TotalLengthM += arcLenMm / 1000.0;

                            ObjectId bendBtrId = EnsureSmoothBendBlockInTransaction(db, tr, d, bendR, turnRad);
                            BlockReference bBend = InsertBlockWithAtts(ms, tr, bendBtrId, pts[i], rotCorner, sclCorner, LayerConduitRigid, p, arcLenMm);
                            if (bBend != null && outCreatedIds != null) outCreatedIds.Add(bBend.ObjectId);
                            continue;
                        }

                        bool is45 = (turnDeg >= 25.0 && turnDeg <= 65.0 && p.Kind == ConduitKind.Rigid && p.JunctionMode == ConduitJunctionMode.ElbowAndTee);
                        double fitSetback = GetCornerSetback(p, is45);
                        if (fitSetback > lenIn * 0.48 || fitSetback > lenOut * 0.48)
                            fitSetback = Math.Min(lenIn, lenOut) * 0.45;

                        trimEnd[i - 1] = Math.Max(trimEnd[i - 1], fitSetback);
                        trimStart[i] = Math.Max(trimStart[i], fitSetback);

                        if (p.Kind == ConduitKind.Rigid && p.JunctionMode == ConduitJunctionMode.JunctionBoxV240)
                        {
                            Vector3d backDir = -dIn;
                            double rotBox = Math.Atan2(backDir.Y, backDir.X);
                            Scale3d sclBox = (crossZ >= 0.0) ? new Scale3d(1.0, -1.0, 1.0) : new Scale3d(1.0, 1.0, 1.0);
                            BlockReference bBox = InsertBlockWithAtts(ms, tr, elbow90BtrId, pts[i], rotBox, sclBox, LayerConduitFit, p, 0.0);
                            if (bBox != null && outCreatedIds != null) outCreatedIds.Add(bBox.ObjectId);
                            res.BoxCount++;
                        }
                        else if (is45)
                        {
                            BlockReference b45 = InsertBlockWithAtts(ms, tr, elbow45BtrId, pts[i], rotCorner, sclCorner, LayerConduitFit, p, 0.0);
                            if (b45 != null && outCreatedIds != null) outCreatedIds.Add(b45.ObjectId);
                            res.Elbow45Count++;
                        }
                        else
                        {
                            string fitLay = (p.Kind == ConduitKind.Flex) ? LayerConduitFlex : LayerConduitFit;
                            BlockReference b90 = InsertBlockWithAtts(ms, tr, elbow90BtrId, pts[i], rotCorner, sclCorner, fitLay, p, 0.0);
                            if (b90 != null && outCreatedIds != null) outCreatedIds.Add(b90.ObjectId);
                            res.Elbow90Count++;
                        }
                    }

                    // 2. Chèn từng đoạn thân ống (Ống Cứng hoặc Ruột Gà), rải Măng sông E242, Kẹp V280/Omega & Nhãn
                    for (int i = 0; i < segCount; i++)
                    {
                        Vector3d vSeg = pts[i + 1] - pts[i];
                        double fullLen = vSeg.Length;
                        if (fullLen < 5.0) continue;

                        Vector3d dir = vSeg.GetNormal();
                        Vector3d normal = new Vector3d(-dir.Y, dir.X, 0.0);
                        double rot = Math.Atan2(dir.Y, dir.X);

                        Point3d sPt = pts[i] + dir * trimStart[i];
                        Point3d ePt = pts[i + 1] - dir * trimEnd[i];
                        double netLen = fullLen - trimStart[i] - trimEnd[i];
                        if (netLen < 8.0) continue;

                        res.TotalLengthM += netLen / 1000.0;

                        if (p.Kind == ConduitKind.Flex)
                        {
                            // Rải liền mạch NTT_RuotGa_Thang_D* (mỗi đốt chuẩn 500mm, đốt cuối cắt tỷ lệ gọn)
                            double curPos = 0.0;
                            while (curPos < netLen - 1.0)
                            {
                                double pieceLen = Math.Min(500.0, netLen - curPos);
                                Point3d piecePt = sPt + dir * curPos;
                                BlockReference brFlex = InsertBlockWithAtts(ms, tr, pipeBtrId, piecePt, rot,
                                    new Scale3d(pieceLen / 500.0, 1.0, 1.0), LayerConduitFlex, p, pieceLen);
                                if (brFlex != null && outCreatedIds != null) outCreatedIds.Add(brFlex.ObjectId);
                                curPos += pieceLen;
                            }
                        }
                        else
                        {
                            // Ống cứng uPVC: chèn 1 block NTT_OngCung_D* tỷ lệ chiều dài chính xác (ScaleY = 1 giữ đúng đường kính Ø)
                            BlockReference brPipe = InsertBlockWithAtts(ms, tr, pipeBtrId, sPt, rot,
                                new Scale3d(netLen / 1000.0, 1.0, 1.0), LayerConduitRigid, p, netLen);
                            if (brPipe != null && outCreatedIds != null) outCreatedIds.Add(brPipe.ObjectId);

                            // Rải Măng sông nối trơn E242 mỗi cây (mặc định 2.92m)
                            if (p.InsertCouplings && !coupBtrId.IsNull)
                            {
                                double stickMm = Math.Max(500.0, p.StickLengthM * 1000.0);
                                double cPos = stickMm;
                                while (cPos < netLen - 80.0)
                                {
                                    Point3d cp = sPt + dir * cPos;
                                    BlockReference brC = InsertBlockWithAtts(ms, tr, coupBtrId, cp, rot,
                                        new Scale3d(1.0, 1.0, 1.0), LayerConduitFit, p, 0.0);
                                    if (brC != null && outCreatedIds != null) outCreatedIds.Add(brC.ObjectId);
                                    res.CouplingCount++;
                                    cPos += stickMm;
                                }
                            }
                        }

                        // Rải Kẹp giữ ống V280 / Omega cho CẢ Ống Cứng VÀ Ống Ruột Gà khi bật tùy chọn rải kẹp
                        if (p.InsertClamps && !clampBtrId.IsNull && netLen >= 300.0)
                        {
                            double stepMm = Math.Max(250.0, p.ClampSpacingM * 1000.0);
                            double kPos = Math.Min(300.0, netLen / 2.0);
                            while (kPos <= netLen - 120.0)
                            {
                                Point3d kp = sPt + dir * kPos;
                                BlockReference brK = InsertBlockWithAtts(ms, tr, clampBtrId, kp, rot,
                                    new Scale3d(1.0, 1.0, 1.0), LayerConduitFit, p, 0.0);
                                if (brK != null && outCreatedIds != null) outCreatedIds.Add(brK.ObjectId);
                                res.ClampCount++;
                                kPos += stepMm;
                            }
                        }

                        // Đánh nhãn đơn giản đúng chuẩn bản vẽ: "PVC Ø{d}" / "FLEX Ø{d}"
                        // - Ruột gà: cứ 2.0m đặt 1 nhãn (đoạn 1.0m..2.0m đặt 1 nhãn giữa đoạn)
                        // - Ống cứng: giữa mỗi cây 2.92m hoặc đoạn dài >= 1.5m giữa 2 V240 / khúc cua
                        if (p.AddAnnotations)
                        {
                            List<double> labelPositions = new List<double>();
                            if (p.Kind == ConduitKind.Flex)
                            {
                                const double flexStep = 2000.0;
                                if (netLen >= flexStep)
                                {
                                    double segCursor = 0.0;
                                    while (segCursor + flexStep <= netLen)
                                    {
                                        labelPositions.Add(segCursor + flexStep / 2.0);
                                        segCursor += flexStep;
                                    }
                                    double rem = netLen - segCursor;
                                    if (rem >= 1000.0)
                                    {
                                        labelPositions.Add(segCursor + rem / 2.0);
                                    }
                                }
                                else if (netLen >= 1000.0)
                                {
                                    labelPositions.Add(netLen / 2.0);
                                }
                            }
                            else
                            {
                                double stickMm = Math.Max(1500.0, p.StickLengthM * 1000.0);
                                if (netLen >= 1500.0 && netLen <= stickMm + 1.0)
                                {
                                    labelPositions.Add(netLen / 2.0);
                                }
                                else if (netLen > stickMm + 1.0)
                                {
                                    double segCursor = 0.0;
                                    while (segCursor + stickMm <= netLen)
                                    {
                                        labelPositions.Add(segCursor + stickMm / 2.0);
                                        segCursor += stickMm;
                                    }
                                    double rem = netLen - segCursor;
                                    if (rem >= 1500.0)
                                    {
                                        labelPositions.Add(segCursor + rem / 2.0);
                                    }
                                }
                            }

                            if (labelPositions.Count > 0)
                            {
                                double txtRot = rot;
                                if (txtRot > Math.PI / 2.0) txtRot -= Math.PI;
                                else if (txtRot < -Math.PI / 2.0) txtRot += Math.PI;
                                string labelText = string.Format("{0} Ø{1}", p.Kind == ConduitKind.Flex ? "FLEX" : "PVC", d);

                                double txtH = p.TextHeightMm > 0.5 ? p.TextHeightMm : 200.0;
                                // Điểm neo BottomCenter + dịch đúng theo hướng từ đáy lên đỉnh chữ => đáy chữ LUÔN cách mép ống đúng 50mm ở mọi tỷ lệ!
                                Vector3d textUpDir = new Vector3d(-Math.Sin(txtRot), Math.Cos(txtRot), 0.0);
                                double bottomOffsetFromCenter = d / 2.0 + 50.0;
                                for (int li = 0; li < labelPositions.Count; li++)
                                {
                                    Point3d lblPt = sPt + dir * labelPositions[li] + textUpDir * bottomOffsetFromCenter;
                                    MText mt = new MText();
                                    mt.Location = lblPt;
                                    mt.TextHeight = txtH;
                                    mt.Layer = LayerConduitText;
                                    mt.Color = Color.FromColorIndex(ColorMethod.ByAci, 7);
                                    mt.Attachment = AttachmentPoint.BottomCenter;
                                    mt.Rotation = txtRot;
                                    mt.Contents = labelText;
                                    ms.AppendEntity(mt);
                                    tr.AddNewlyCreatedDBObject(mt, true);
                                    StampConduitXData(db, tr, mt, p, netLen);
                                    if (outCreatedIds != null) outCreatedIds.Add(mt.ObjectId);
                                }
                            }
                        }
                    }

                    tr.Commit();
                }
            }
            return res;
        }

        #endregion

        #region Lệnh vẽ Live tương tác (OD / RG - mượt 120 FPS, đổi cỡ bằng bàn phím, tự nối TMC & rẽ nhánh)

        private static bool ApplyKeywordToParams(string kw, ConduitParams p, Editor ed)
        {
            if (string.IsNullOrEmpty(kw) || p == null) return false;
            string u = kw.Trim().ToUpperInvariant();
            if (u == "D16") { p.DiameterMm = 16; ed.WriteMessage("\n[ỐNG ĐIỆN] Đổi cỡ -> Ø16mm"); return true; }
            if (u == "D20") { p.DiameterMm = 20; ed.WriteMessage("\n[ỐNG ĐIỆN] Đổi cỡ -> Ø20mm"); return true; }
            if (u == "D25") { p.DiameterMm = 25; ed.WriteMessage("\n[ỐNG ĐIỆN] Đổi cỡ -> Ø25mm"); return true; }
            if (u == "D32") { p.DiameterMm = 32; ed.WriteMessage("\n[ỐNG ĐIỆN] Đổi cỡ -> Ø32mm"); return true; }
            if (u == "D40") { p.DiameterMm = 40; ed.WriteMessage("\n[ỐNG ĐIỆN] Đổi cỡ -> Ø40mm"); return true; }
            if (u == "CO") { p.JunctionMode = ConduitJunctionMode.ElbowAndTee; ed.WriteMessage("\n[ỐNG ĐIỆN] Chế độ góc/nhánh -> Co 90° & Tê E246"); return true; }
            if (u == "BOX") { p.JunctionMode = ConduitJunctionMode.JunctionBoxV240; ed.WriteMessage("\n[ỐNG ĐIỆN] Chế độ góc/nhánh -> Hộp chia ngả V240"); return true; }
            return false;
        }

        public static ConduitRouteResult DrawConduitLive(Document doc, ConduitParams p)
        {
            if (doc == null || p == null) return null;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            p.DiameterMm = ConduitParams.NormalizeDiameter(p.DiameterMm);

            // Cache danh sách TMC 1 lần duy nhất để PointMonitor hút nam châm mép máng mượt 120 FPS (0 lag)
            List<CachedTmcSegment> cachedTmcSegs = ScanAllTmcSegments(db);

            Point3d wcsStart = Point3d.Origin;
            while (true)
            {
                string kindLbl = (p.Kind == ConduitKind.Flex) ? "RUỘT GÀ" : "ỐNG CỨNG uPVC";
                string modeLbl = (p.JunctionMode == ConduitJunctionMode.JunctionBoxV240) ? "Box V240" : "Co/Tê E246";
                PromptPointOptions ppo1 = new PromptPointOptions(string.Format(
                    "\n[{0} Ø{1} | {2} | EL {3}] Click điểm đầu (rê chuột sát mép Thang/Khay/Máng để tự hút đầu răng, ENTER chọn Polyline) [D16/D20/D25/D32/D40/Co/Box]: ",
                    kindLbl, p.DiameterMm, modeLbl, p.ElevationText ?? "+3.20m"));
                ppo1.Keywords.Add("D16");
                ppo1.Keywords.Add("D20");
                ppo1.Keywords.Add("D25");
                ppo1.Keywords.Add("D32");
                ppo1.Keywords.Add("D40");
                ppo1.Keywords.Add("Co");
                ppo1.Keywords.Add("Box");
                ppo1.AllowNone = true;

                PointMonitorEventHandler startMonitor = delegate(object sender, PointMonitorEventArgs e)
                {
                    try
                    {
                        Point3d curWcs = ((e.Context.History & PointHistoryBits.ObjectSnapped) != 0)
                            ? e.Context.ObjectSnappedPoint
                            : e.Context.ComputedPoint;
                        DetectedTmcEdgeHit hoverHit = FindBestTmcEdgeHit(cachedTmcSegs, curWcs);
                        if (hoverHit != null)
                        {
                            DrawTmcEdgeSnapMarker(e.Context.DrawContext, hoverHit, p);
                        }
                    }
                    catch { }
                };

                PromptPointResult ppr1;
                ed.PointMonitor += startMonitor;
                try
                {
                    ppr1 = ed.GetPoint(ppo1);
                }
                finally
                {
                    ed.PointMonitor -= startMonitor;
                }

                if (ppr1.Status == PromptStatus.Keyword)
                {
                    ApplyKeywordToParams(ppr1.StringResult, p, ed);
                    continue;
                }
                if (ppr1.Status == PromptStatus.None)
                {
                    return RouteConduitFromSelectedPolyline(doc, p);
                }
                if (ppr1.Status != PromptStatus.OK) return null;

                wcsStart = ppr1.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                break;
            }

            List<ObjectId> routeEntities = new List<ObjectId>();
            int extraConnectors = 0, extraTees = 0, extraBoxes = 0, extraJoiners = 0, extraReducers = 0;

            // Kiểm tra điểm đầu: mép Thang/Khay/Trunking (TMC) hay ống điện có sẵn
            DetectedTmcEdgeHit pendingStartTmcHit = FindBestTmcEdgeHit(cachedTmcSegs, wcsStart);
            DetectedConduitHit startConduitHit = null;

            if (pendingStartTmcHit != null)
            {
                if (!string.IsNullOrEmpty(pendingStartTmcHit.ElevationText) && !AreSameElevation(pendingStartTmcHit.ElevationText, p.ElevationText))
                {
                    ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Khác cao độ TMC (TMC: EL {0} ≠ Ống: EL {1}) -> Không chèn đầu răng nối TMC! (Đổi ô Cao độ khớp {0} để nối)\n",
                        pendingStartTmcHit.ElevationText, p.ElevationText));
                    pendingStartTmcHit = null;
                }
                else
                {
                    // Hút tạm về điểm trên mép máng; khi bấm điểm thứ 2 sẽ chốt đúng phía thành đi ra & chèn Đầu Răng khít 0mm!
                    wcsStart = pendingStartTmcHit.OuterEdgePt;
                    ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Đã bắt dính mép TMC (W{0:F0} | EL {1}) -> kéo chuột hướng ống đi ra để tự chèn {2} Ø{3}!\n",
                        pendingStartTmcHit.MainWidth, p.ElevationText,
                        p.Kind == ConduitKind.Flex ? "Đầu nối ruột gà" : "Đầu nối ren E258", p.DiameterMm));
                }
            }
            else
            {
                startConduitHit = TryDetectConduitAtPoint(db, wcsStart, null);
                if (startConduitHit != null)
                {
                    if (!string.IsNullOrEmpty(startConduitHit.ElevationText) && !AreSameElevation(startConduitHit.ElevationText, p.ElevationText))
                    {
                        ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Khác cao độ ống chính (EL {0} ≠ EL {1}) -> Tuyệt đối không đấu nối!\n",
                            startConduitHit.ElevationText, p.ElevationText));
                        startConduitHit = null;
                    }
                    else
                    {
                        wcsStart = startConduitHit.CenterPt;
                        ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Đã bắt ống hiện hữu Ø{0} (EL {1}) -> kéo chuột chọn hướng đi!\n",
                            startConduitHit.DiameterMm, p.ElevationText));
                    }
                }
            }

            List<Point3d> pathPts = new List<Point3d> { wcsStart };
            ConduitRouteResult lastRes = new ConduitRouteResult();

            while (true)
            {
                Point3d lastWcs = pathPts[pathPts.Count - 1];
                Matrix3d ucsToWcs = ed.CurrentUserCoordinateSystem;
                Matrix3d wcsToUcs = ucsToWcs.Inverse();

                PromptPointOptions ppoNext = new PromptPointOptions(
                    "\n[ỐNG ĐIỆN LIVE] Click điểm tiếp theo (Zoom/Pan tự do, ENTER hoàn tất) [D16/D20/D25/D32/D40/Co/Box]: ");
                ppoNext.UseBasePoint = true;
                ppoNext.BasePoint = lastWcs.TransformBy(wcsToUcs);
                ppoNext.UseDashedLine = false;
                ppoNext.AllowNone = true;
                ppoNext.Keywords.Add("D16");
                ppoNext.Keywords.Add("D20");
                ppoNext.Keywords.Add("D25");
                ppoNext.Keywords.Add("D32");
                ppoNext.Keywords.Add("D40");
                ppoNext.Keywords.Add("Co");
                ppoNext.Keywords.Add("Box");

                PointMonitorEventHandler monitor = delegate(object sender, PointMonitorEventArgs e)
                {
                    try
                    {
                        Point3d ptWcs = ((e.Context.History & PointHistoryBits.ObjectSnapped) != 0)
                            ? e.Context.ObjectSnappedPoint
                            : e.Context.ComputedPoint;
                        DrawConduitOverlay(e.Context.DrawContext, lastWcs, ptWcs, p);
                        DetectedTmcEdgeHit hoverEndTmc = FindBestTmcEdgeHit(cachedTmcSegs, ptWcs);
                        if (hoverEndTmc != null)
                        {
                            DrawTmcEdgeSnapMarker(e.Context.DrawContext, hoverEndTmc, p);
                        }
                    }
                    catch { }
                };

                PromptPointResult prNext;
                ed.PointMonitor += monitor;
                try
                {
                    prNext = ed.GetPoint(ppoNext);
                }
                finally
                {
                    ed.PointMonitor -= monitor;
                }

                if (prNext.Status == PromptStatus.Keyword)
                {
                    ApplyKeywordToParams(prNext.StringResult, p, ed);
                    continue;
                }
                if (prNext.Status != PromptStatus.OK) break;

                Point3d nextWcs = prNext.Value.TransformBy(ucsToWcs);
                if (nextWcs.DistanceTo(lastWcs) < 5.0) continue;

                // Chốt hướng thành TMC đi ra và chèn Đầu nối ren E258 / Đầu nối ruột gà ngay mép thành TMC!
                if (pendingStartTmcHit != null && pathPts.Count == 1)
                {
                    double exitSign = (nextWcs - pendingStartTmcHit.CenterlinePt).DotProduct(pendingStartTmcHit.MainNormal) >= 0.0 ? 1.0 : -1.0;
                    pendingStartTmcHit.OutwardDir = pendingStartTmcHit.MainNormal * exitSign;
                    pendingStartTmcHit.OuterEdgePt = pendingStartTmcHit.CenterlinePt + pendingStartTmcHit.OutwardDir * (pendingStartTmcHit.MainWidth / 2.0);
                    Point3d mouthPt = InsertTmcEdgeConnector(doc, pendingStartTmcHit, p, routeEntities);
                    extraConnectors++;
                    pathPts[0] = mouthPt;
                    lastWcs = mouthPt;
                    pendingStartTmcHit = null;
                }

                // Xử lý rẽ nhánh / chuyển tiếp tại điểm đầu (nếu bắt ống hiện hữu)
                if (startConduitHit != null && pathPts.Count == 1)
                {
                    Vector3d segDir = (nextWcs - lastWcs).GetNormal();
                    double alignDot = Math.Abs(segDir.DotProduct(startConduitHit.Dir));

                    if (startConduitHit.IsAtEndpoint && alignDot > 0.85)
                    {
                        // Nối thẳng tại đầu ống: kiểm tra Cứng <-> Ruột gà hoặc Đổi cỡ (Nối giảm)
                        if (startConduitHit.Kind != p.Kind && startConduitHit.DiameterMm == p.DiameterMm)
                        {
                            // Chèn khớp nối cứng <-> ruột gà
                            double halfL = (2.2 * p.DiameterMm + 10.0) / 2.0;
                            Point3d joinCenter = lastWcs + segDir * halfL;
                            double joinRot = (startConduitHit.Kind == ConduitKind.Rigid)
                                ? Math.Atan2(segDir.Y, segDir.X)
                                : Math.Atan2(-segDir.Y, -segDir.X);
                            using (DocumentLock dl = doc.LockDocument())
                            {
                                ObjectId jId = EnsureConduitBlockImported(db, "NTT_NoiCungRuotGa_D" + p.DiameterMm);
                                if (!jId.IsNull)
                                {
                                    using (Transaction tr = db.TransactionManager.StartTransaction())
                                    {
                                        EnsureAllConduitLayers(db, tr);
                                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                                        InsertBlockWithAtts(ms, tr, jId, joinCenter, joinRot, new Scale3d(1, 1, 1), LayerConduitFlex, p, 0.0);
                                        tr.Commit();
                                    }
                                    extraJoiners++;
                                    pathPts[0] = lastWcs + segDir * (2.0 * halfL);
                                }
                            }
                        }
                        else if (startConduitHit.Kind == ConduitKind.Rigid && p.Kind == ConduitKind.Rigid && startConduitHit.DiameterMm != p.DiameterMm)
                        {
                            string redName = GetReducerBlockName(startConduitHit.DiameterMm, p.DiameterMm);
                            if (!string.IsNullOrEmpty(redName))
                            {
                                int bigD = Math.Max(startConduitHit.DiameterMm, p.DiameterMm);
                                double halfL = (2.1 * bigD + 12.0) / 2.0;
                                Point3d redCenter = lastWcs + segDir * halfL;
                                double redRot = (startConduitHit.DiameterMm > p.DiameterMm)
                                    ? Math.Atan2(segDir.Y, segDir.X)
                                    : Math.Atan2(-segDir.Y, -segDir.X);
                                using (DocumentLock dl = doc.LockDocument())
                                {
                                    ObjectId rId = EnsureConduitBlockImported(db, redName);
                                    if (!rId.IsNull)
                                    {
                                        using (Transaction tr = db.TransactionManager.StartTransaction())
                                        {
                                            EnsureAllConduitLayers(db, tr);
                                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                                            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                                            InsertBlockWithAtts(ms, tr, rId, redCenter, redRot, new Scale3d(1, 1, 1), LayerConduitFit, p, 0.0);
                                            tr.Commit();
                                        }
                                        extraReducers++;
                                        pathPts[0] = lastWcs + segDir * (2.0 * halfL);
                                    }
                                }
                            }
                        }
                    }
                    else if (startConduitHit.Kind == ConduitKind.Rigid && alignDot < 0.7)
                    {
                        // Rẽ nhánh vuông góc từ giữa thân ống cứng -> luôn tự cắt ống & chèn Hộp chia ngả 3 ngả V240
                        double sideSign = segDir.DotProduct(startConduitHit.Normal) >= 0.0 ? 1.0 : -1.0;
                        Vector3d branchDir = startConduitHit.Normal * sideSign;
                        Point3d mouthPt;
                        if (SplitRigidConduitAndInsertBranchJunction(doc, startConduitHit, branchDir, p, out mouthPt))
                        {
                            extraBoxes++;
                            pathPts[0] = mouthPt;
                        }
                    }
                    startConduitHit = null;
                }

                // Kiểm tra điểm vừa bấm có ĐÂM VÀO mép TMC (Thang/Khay/Trunking) hoặc thân ống khác cùng cao độ không
                bool endedOnJunction = false;
                DetectedTmcEdgeHit endTmcHit = FindBestTmcEdgeHit(cachedTmcSegs, nextWcs);
                if (endTmcHit != null)
                {
                    if (!string.IsNullOrEmpty(endTmcHit.ElevationText) && !AreSameElevation(endTmcHit.ElevationText, p.ElevationText))
                    {
                        ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Khác cao độ TMC (EL {0} ≠ EL {1}) -> Vẽ vượt qua độc lập!\n",
                            endTmcHit.ElevationText, p.ElevationText));
                    }
                    else
                    {
                        double approachSign = (lastWcs - endTmcHit.CenterlinePt).DotProduct(endTmcHit.MainNormal) >= 0.0 ? 1.0 : -1.0;
                        endTmcHit.OutwardDir = endTmcHit.MainNormal * approachSign;
                        endTmcHit.OuterEdgePt = endTmcHit.CenterlinePt + endTmcHit.OutwardDir * (endTmcHit.MainWidth / 2.0);
                        Point3d mouthPt = InsertTmcEdgeConnector(doc, endTmcHit, p, routeEntities);
                        extraConnectors++;
                        nextWcs = mouthPt;
                        endedOnJunction = true;
                        ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Đã tự chèn {0} Ø{1} tại điểm đâm vào mép TMC!\n",
                            p.Kind == ConduitKind.Flex ? "Đầu nối ruột gà" : "Đầu nối ren E258", p.DiameterMm));
                    }
                }
                else
                {
                    HashSet<ObjectId> excludeSet = new HashSet<ObjectId>(routeEntities);
                    DetectedConduitHit endCondHit = TryDetectConduitAtPoint(db, nextWcs, excludeSet);
                    if (endCondHit != null && endCondHit.Kind == ConduitKind.Rigid && !endCondHit.IsAtEndpoint)
                    {
                        if (!string.IsNullOrEmpty(endCondHit.ElevationText) && !AreSameElevation(endCondHit.ElevationText, p.ElevationText))
                        {
                            ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Khác cao độ ống chính (EL {0} ≠ EL {1}) -> Không đấu nối Tê/Box!\n",
                                endCondHit.ElevationText, p.ElevationText));
                        }
                        else
                        {
                            Vector3d incomingDir = (endCondHit.CenterPt - lastWcs).GetNormal();
                            if (Math.Abs(incomingDir.DotProduct(endCondHit.Dir)) < 0.7)
                            {
                                double sideSign = (-incomingDir).DotProduct(endCondHit.Normal) >= 0.0 ? 1.0 : -1.0;
                                Vector3d bDir = endCondHit.Normal * sideSign;
                                Point3d mouthPt;
                                if (SplitRigidConduitAndInsertBranchJunction(doc, endCondHit, bDir, p, out mouthPt))
                                {
                                    extraBoxes++;
                                    nextWcs = mouthPt;
                                    endedOnJunction = true;
                                }
                            }
                        }
                    }
                }

                pathPts.Add(nextWcs);

                // Xóa các đối tượng tuyến tạm vừa vẽ (giữ lại connector ở điểm đầu/cuối? Không: chỉ xóa đoạn tuyến tạm!)
                // Để giữ connector đã chèn sạch sẽ, chỉ xóa routeSegmentIds!
                // (Ở đây ta xóa toàn bộ routeEntities trừ connector mới chèn bằng cách tách danh sách)
                // Tối ưu: chỉ redraw phần tuyến, giữ nguyên connector đã chèn trước đó!
                using (DocumentLock docLock = doc.LockDocument())
                using (Transaction trDel = db.TransactionManager.StartTransaction())
                {
                    for (int k = 0; k < routeEntities.Count; k++)
                    {
                        ObjectId oid = routeEntities[k];
                        if (!oid.IsValid || oid.IsErased) continue;
                        BlockReference brChk = trDel.GetObject(oid, OpenMode.ForRead) as BlockReference;
                        if (brChk != null)
                        {
                            string bn = GetEffectiveBlockName(brChk, trDel).ToUpperInvariant();
                            if (bn.Contains("DAUNOIREN") || bn.Contains("DAUNOIRUOTGA")) continue;
                        }
                        DBObject obj = trDel.GetObject(oid, OpenMode.ForWrite);
                        if (obj != null && !obj.IsErased) obj.Erase(true);
                    }
                    trDel.Commit();
                }

                List<ObjectId> keptConns = new List<ObjectId>();
                using (DocumentLock docLock = doc.LockDocument())
                using (Transaction trKeep = db.TransactionManager.StartTransaction())
                {
                    for (int k = 0; k < routeEntities.Count; k++)
                    {
                        ObjectId oid = routeEntities[k];
                        if (oid.IsValid && !oid.IsErased) keptConns.Add(oid);
                    }
                    trKeep.Commit();
                }
                routeEntities = keptConns;

                lastRes = DrawConduitAlongPoints(doc, pathPts, p, routeEntities);
                if (endedOnJunction) break;
            }

            if (lastRes != null)
            {
                lastRes.ConnectorCount += extraConnectors;
                lastRes.TeeCount += extraTees;
                lastRes.BoxCount += extraBoxes;
                lastRes.JoinerCount += extraJoiners;
                lastRes.ReducerCount += extraReducers;

                ed.WriteMessage(string.Format(
                    "\n[ỐNG ĐIỆN] Hoàn tất tuyến {0} Ø{1} (EL {2}): Dài {3:F2}m | {4} Co90 | {5} Co45 | {6} Tê | {7} Box V240 | {8} Đầu răng | {9} Măng sông | {10} Kẹp.\n",
                    p.Kind == ConduitKind.Flex ? "Ruột gà" : "Ống cứng uPVC",
                    p.DiameterMm, p.ElevationText,
                    lastRes.TotalLengthM, lastRes.Elbow90Count, lastRes.Elbow45Count,
                    lastRes.TeeCount, lastRes.BoxCount, lastRes.ConnectorCount,
                    lastRes.CouplingCount, lastRes.ClampCount));
            }
            return lastRes;
        }

        private static ConduitRouteResult RouteConduitFromSelectedPolyline(Document doc, ConduitParams p)
        {
            Editor ed = doc.Editor;
            PromptEntityOptions peo = new PromptEntityOptions("\n[ỐNG ĐIỆN] Chọn đường Polyline hoặc Line tim ống: ");
            peo.SetRejectMessage("\nChỉ được chọn đối tượng Polyline hoặc Line!");
            peo.AddAllowedClass(typeof(Polyline), false);
            peo.AddAllowedClass(typeof(Line), false);
            PromptEntityResult per = ed.GetEntity(peo);
            if (per.Status != PromptStatus.OK) return null;

            List<Point3d> pts = new List<Point3d>();
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                Entity ent = tr.GetObject(per.ObjectId, OpenMode.ForRead) as Entity;
                if (ent is Line)
                {
                    Line ln = (Line)ent;
                    pts.Add(new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0.0));
                    pts.Add(new Point3d(ln.EndPoint.X, ln.EndPoint.Y, 0.0));
                }
                else if (ent is Polyline)
                {
                    Polyline pl = (Polyline)ent;
                    for (int i = 0; i < pl.NumberOfVertices; i++)
                    {
                        Point3d v = pl.GetPoint3dAt(i);
                        pts.Add(new Point3d(v.X, v.Y, 0.0));
                    }
                }
                tr.Commit();
            }

            if (pts.Count < 2) return null;
            return DrawConduitAlongPoints(doc, pts, p);
        }

        #endregion

        #region Chèn nhanh phụ kiện rời (DNR, BV, RGS, CRG)

        public static void InsertStandaloneFitting(Document doc, ConduitParams p, string fittingMode)
        {
            if (doc == null || p == null) return;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            int d = ConduitParams.NormalizeDiameter(p.DiameterMm);
            string boxType = "3"; // mặc định Box 3 ngả T (hoặc "VUONG" cho Hộp Box vuông/chữ nhật/đế âm)
            string sqSize = "100x100";
            bool isFlexConn = (p.Kind == ConduitKind.Flex);

            while (true)
            {
                string blkName;
                string layerName = LayerConduitFit;
                string promptLabel;

                if (fittingMode == "CONN")
                {
                    blkName = isFlexConn ? ("NTT_DauNoiRuotGa_D" + d) : ("NTT_DauNoiRen_D" + d);
                    layerName = isFlexConn ? LayerConduitFlex : LayerConduitFit;
                    promptLabel = string.Format("Đầu nối {0} Ø{1} [D16/D20/D25/D32/D40/Cung/RuotGa]", isFlexConn ? "Ruột gà" : "Ren E258", d);
                }
                else if (fittingMode == "BOX")
                {
                    if (boxType == "NAP")
                    {
                        blkName = "NTT_NapBox_V240LS";
                        promptLabel = "Nắp V240LS [1/2/2L/3/4/Nap/Vuong]";
                    }
                    else if (boxType == "VUONG")
                    {
                        blkName = "NTT_BoxVuong_" + sqSize;
                        promptLabel = string.Format("Box Vuông {0} [80/100/110/150/200/250/300/100x150/150x200/200x300/70x110/86x86/V240]", sqSize);
                    }
                    else
                    {
                        blkName = "NTT_BoxChiaNga_" + boxType + "_D" + d;
                        promptLabel = string.Format("Hộp V240 ({0}) Ø{1} [1/2/2L/3/4/Nap/Vuong/D16/D20/D25/D32/D40]", boxType, d);
                    }
                }
                else if (fittingMode == "FLEXS")
                {
                    blkName = "NTT_RuotGa_CongS_D" + d;
                    layerName = LayerConduitFlex;
                    promptLabel = string.Format("Ruột gà cong S Ø{0} [D16/D20/D25/D32/D40]", d);
                }
                else
                {
                    blkName = "NTT_NoiCungRuotGa_D" + d;
                    layerName = LayerConduitFlex;
                    promptLabel = string.Format("Khớp nối Cứng-Ruột gà Ø{0} [D16/D20/D25/D32/D40]", d);
                }

                PromptPointOptions ppo = new PromptPointOptions("\n[PHỤ KIỆN ỐNG] Click điểm đặt " + promptLabel + " (ESC thoát): ");
                if (fittingMode == "BOX" && boxType == "VUONG")
                {
                    ppo.Keywords.Add("80");
                    ppo.Keywords.Add("100");
                    ppo.Keywords.Add("110");
                    ppo.Keywords.Add("150");
                    ppo.Keywords.Add("200");
                    ppo.Keywords.Add("250");
                    ppo.Keywords.Add("300");
                    ppo.Keywords.Add("100x150");
                    ppo.Keywords.Add("150x200");
                    ppo.Keywords.Add("200x300");
                    ppo.Keywords.Add("70x110");
                    ppo.Keywords.Add("86x86");
                    ppo.Keywords.Add("V240");
                }
                else
                {
                    ppo.Keywords.Add("D16");
                    ppo.Keywords.Add("D20");
                    ppo.Keywords.Add("D25");
                    ppo.Keywords.Add("D32");
                    ppo.Keywords.Add("D40");
                    if (fittingMode == "CONN") { ppo.Keywords.Add("Cung"); ppo.Keywords.Add("RuotGa"); }
                    if (fittingMode == "BOX") { ppo.Keywords.Add("1"); ppo.Keywords.Add("2"); ppo.Keywords.Add("2L"); ppo.Keywords.Add("3"); ppo.Keywords.Add("4"); ppo.Keywords.Add("Nap"); ppo.Keywords.Add("Vuong"); }
                }

                PromptPointResult ppr = ed.GetPoint(ppo);
                if (ppr.Status == PromptStatus.Keyword)
                {
                    string kw = ppr.StringResult.ToUpperInvariant();
                    if (kw == "D16") d = 16;
                    else if (kw == "D20") d = 20;
                    else if (kw == "D25") d = 25;
                    else if (kw == "D32") d = 32;
                    else if (kw == "D40") d = 40;
                    else if (kw == "CUNG") isFlexConn = false;
                    else if (kw == "RUOTGA") isFlexConn = true;
                    else if (kw == "1" || kw == "2" || kw == "2L" || kw == "3" || kw == "4" || kw == "NAP" || kw == "VUONG") boxType = kw;
                    else if (kw == "V240") boxType = "3";
                    else if (kw == "80" || kw == "100" || kw == "110" || kw == "150" || kw == "200" || kw == "250" || kw == "300") sqSize = kw + "x" + kw;
                    else if (kw == "100X150" || kw == "150X200" || kw == "200X300" || kw == "70X110" || kw == "86X86") sqSize = kw.ToLowerInvariant();
                    p.DiameterMm = d;
                    continue;
                }
                if (ppr.Status != PromptStatus.OK) break;

                Point3d posWcs = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                double rot = 0.0;

                if (boxType != "NAP")
                {
                    PromptPointOptions ppoDir = new PromptPointOptions("\n[PHỤ KIỆN ỐNG] Click hướng xoay (ENTER giữ góc 0°): ");
                    ppoDir.UseBasePoint = true;
                    ppoDir.BasePoint = ppr.Value;
                    ppoDir.AllowNone = true;
                    PromptPointResult prDir = ed.GetPoint(ppoDir);
                    if (prDir.Status == PromptStatus.OK)
                    {
                        Point3d dirWcs = prDir.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                        Vector3d v = dirWcs - posWcs;
                        if (v.Length > 1.0) rot = Math.Atan2(v.Y, v.X);
                    }
                }

                using (DocumentLock docLock = doc.LockDocument())
                {
                    ObjectId btrId = EnsureConduitBlockImported(db, blkName);
                    if (btrId.IsNull)
                    {
                        ed.WriteMessage("\n[LỖI] Không tìm thấy file thư viện: " + blkName + ".dwg\n");
                        continue;
                    }
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        EnsureAllConduitLayers(db, tr);
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                        InsertBlockWithAtts(ms, tr, btrId, posWcs, rot, new Scale3d(1, 1, 1), layerName, p, 0.0);
                        tr.Commit();
                    }
                }
                ed.WriteMessage(string.Format("\n[PHỤ KIỆN ỐNG] Đã chèn {0} thành công!", blkName));
            }
        }

        #endregion

        #region Xuất Bảng Bóc Tách Khối Lượng Ống Điện & Phụ Kiện (BQOD)

        private class ConduitBoqRow
        {
            public string Name;
            public string Unit;
            public double Qty;
            public string Note;
        }

        public static void DrawConduitBOQTableInCad(Document doc, ConduitParams defaultParams)
        {
            if (doc == null) return;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            double stickM = (defaultParams != null && defaultParams.StickLengthM > 0.5) ? defaultParams.StickLengthM : 2.92;

            PromptSelectionOptions pso = new PromptSelectionOptions();
            pso.MessageForAdding = "\n[BOQ ỐNG ĐIỆN] Quét chọn vùng thống kê (hoặc nhấn ENTER để quét TOÀN BẢN VẼ): ";
            TypedValue[] filterVals = new TypedValue[] { new TypedValue((int)DxfCode.Start, "INSERT") };
            PromptSelectionResult psr = ed.GetSelection(pso, new SelectionFilter(filterVals));
            if (psr.Status == PromptStatus.Cancel) return;

            Dictionary<string, ConduitBoqRow> stats = new Dictionary<string, ConduitBoqRow>(StringComparer.OrdinalIgnoreCase);

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                List<ObjectId> scanIds = new List<ObjectId>();
                if (psr.Status == PromptStatus.OK && psr.Value != null && psr.Value.Count > 0)
                {
                    foreach (SelectedObject so in psr.Value)
                        if (so != null) scanIds.Add(so.ObjectId);
                }
                else
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    foreach (ObjectId id in ms) scanIds.Add(id);
                }

                foreach (ObjectId id in scanIds)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null) continue;

                    string bn = GetEffectiveBlockName(br, tr).ToUpperInvariant();
                    if (!bn.StartsWith("NTT_")) continue;

                    string key = null, label = null, unit = "Cái", note = "SINO-VANLOCK (BS 4607)";
                    double addQty = 1.0;

                    Match m;
                    if ((m = Regex.Match(bn, @"^NTT_ONGCUNG_D(\d+)$")).Success)
                    {
                        string dStr = m.Groups[1].Value;
                        double lenM = Math.Abs(br.ScaleFactors.X) * 1.0;
                        key = "01_ONGCUNG_D" + dStr;
                        label = "Ống điện cứng uPVC Ø" + dStr;
                        unit = "m";
                        addQty = lenM;
                        note = string.Format("Quy đổi cây {0:0.##}m", stickM);
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_UONONG_D(\d+)_R(\d+)_A(\d+)$")).Success)
                    {
                        // Cung uốn liền cây ống (D16/D20/D25) -> cộng thẳng chiều dài cung uốn vào tổng mét Ống cứng uPVC!
                        string dStr = m.Groups[1].Value;
                        double rMm = 0.0, aDeg = 90.0;
                        double.TryParse(m.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out rMm);
                        double.TryParse(m.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out aDeg);
                        double arcLenM = (rMm * (aDeg * Math.PI / 180.0)) / 1000.0;
                        key = "01_ONGCUNG_D" + dStr;
                        label = "Ống điện cứng uPVC Ø" + dStr;
                        unit = "m";
                        addQty = arcLenM;
                        note = string.Format("Quy đổi cây {0:0.##}m", stickM);
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_RUOTGA_THANG_D(\d+)$")).Success)
                    {
                        string dStr = m.Groups[1].Value;
                        double lenM = Math.Abs(br.ScaleFactors.X) * 0.5;
                        key = "02_RUOTGA_D" + dStr;
                        label = "Ống ruột gà luồn dây Ø" + dStr;
                        unit = "m";
                        addQty = lenM;
                        note = "Ống mềm chống cháy";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_MANGSONG_D(\d+)$")).Success)
                    {
                        key = "03_E242_D" + m.Groups[1].Value;
                        label = "Khớp nối trơn Măng sông Ø" + m.Groups[1].Value + " (E242)";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_DAUNOIREN_D(\d+)$")).Success)
                    {
                        key = "04_E258_D" + m.Groups[1].Value;
                        label = "Đầu + Khớp nối ren hộp/TMC Ø" + m.Groups[1].Value + " (E258+281)";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_KEPONG_C_D(\d+)$")).Success)
                    {
                        key = "05_V280_D" + m.Groups[1].Value;
                        label = "Kẹp đỡ ống kiểu V chữ C Ø" + m.Groups[1].Value + " (V280)";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_KEPONG_OMEGA_D(\d+)$")).Success)
                    {
                        key = "06_OMEGA_D" + m.Groups[1].Value;
                        label = "Kẹp ống Omega 2 tai Ø" + m.Groups[1].Value;
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_CO90_ONG_D(\d+)$")).Success)
                    {
                        key = "07_CO90_D" + m.Groups[1].Value;
                        label = "Co cong 90° ống cứng Ø" + m.Groups[1].Value;
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_CO45_ONG_D(\d+)$")).Success)
                    {
                        key = "08_CO45_D" + m.Groups[1].Value;
                        label = "Co lơi 45° ống cứng Ø" + m.Groups[1].Value;
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_TE_ONG_D(\d+)$")).Success)
                    {
                        key = "09_E246_D" + m.Groups[1].Value;
                        label = "Cút chữ T kiểm tra Ø" + m.Groups[1].Value + " (E246)";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_NOIGIAM_D(\d+)X(\d+)$")).Success)
                    {
                        key = "10_LSB_" + m.Groups[1].Value + "X" + m.Groups[2].Value;
                        label = string.Format("Cút thu nối giảm Ø{0}/Ø{1} (LSB)", m.Groups[1].Value, m.Groups[2].Value);
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_BOXCHIANGA_([1234L]+)_D(\d+)$")).Success)
                    {
                        key = "11_V240_" + m.Groups[1].Value + "_D" + m.Groups[2].Value;
                        label = string.Format("Hộp chia ngả V240 ({0} ngả) Ø{1}", m.Groups[1].Value, m.Groups[2].Value);
                    }
                    else if (bn == "NTT_NAPBOX_V240LS")
                    {
                        key = "12_V240LS";
                        label = "Nắp đậy hộp chia ngả (V240LS)";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_BOXVUONG_(\d+)X(\d+)$")).Success)
                    {
                        string wStr = m.Groups[1].Value;
                        string hStr = m.Groups[2].Value;
                        bool isFlush = (wStr == "70" && hStr == "110") || (wStr == "86" && hStr == "86");
                        key = "12B_BOXVUONG_" + wStr + "X" + hStr;
                        label = isFlush
                            ? string.Format("Đế âm tường {0}x{1}mm", wStr, hStr)
                            : string.Format("Hộp nối dây / Box vuông {0}x{1}mm", wStr, hStr);
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_RUOTGA_CONG(90|S)_D(\d+)$")).Success)
                    {
                        key = "13_RGCONG_" + m.Groups[1].Value + "_D" + m.Groups[2].Value;
                        label = string.Format("Đoạn ruột gà cong {0} Ø{1}", m.Groups[1].Value, m.Groups[2].Value);
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_NOICUNGRUOTGA_D(\d+)$")).Success)
                    {
                        key = "14_CRG_D" + m.Groups[1].Value;
                        label = "Khớp nối ống cứng ↔ ruột gà Ø" + m.Groups[1].Value;
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_DAUNOIRUOTGA_D(\d+)$")).Success)
                    {
                        key = "15_DNRG_D" + m.Groups[1].Value;
                        label = "Đầu nối ruột gà vào hộp/TMC Ø" + m.Groups[1].Value;
                    }

                    if (key == null) continue;
                    ConduitBoqRow row;
                    if (!stats.TryGetValue(key, out row))
                    {
                        row = new ConduitBoqRow { Name = label, Unit = unit, Qty = 0.0, Note = note };
                        stats[key] = row;
                    }
                    row.Qty += addQty;
                }
                tr.Commit();
            }

            if (stats.Count == 0)
            {
                ed.WriteMessage("\n[BOQ ỐNG ĐIỆN] Không tìm thấy Block ống điện/ruột gà NTT_* nào để thống kê!\n");
                return;
            }

            PromptPointResult ppr = ed.GetPoint("\n[BOQ ỐNG ĐIỆN] Click điểm chèn Bảng Tổng Hợp Khối Lượng Ống Điện: ");
            if (ppr.Status != PromptStatus.OK) return;
            Point3d wcsPt = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);

            List<KeyValuePair<string, ConduitBoqRow>> sorted = stats.OrderBy(kv => kv.Key).ToList();

            using (DocumentLock docLock = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                EnsureAllConduitLayers(db, tr);
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                Table tbl = new Table();
                tbl.TableStyle = db.Tablestyle;
                tbl.Position = wcsPt;
                tbl.Layer = LayerConduitText;

                int totalRows = sorted.Count + 2;
                tbl.SetSize(totalRows, 5);
                tbl.SetRowHeight(14.0);
                tbl.Columns[0].Width = 35.0;
                tbl.Columns[1].Width = 240.0;
                tbl.Columns[2].Width = 45.0;
                tbl.Columns[3].Width = 65.0;
                tbl.Columns[4].Width = 170.0;

                tbl.Cells[0, 0].TextHeight = 5.0;
                tbl.Cells[0, 0].TextString = "BẢNG TỔNG HỢP KHỐI LƯỢNG ỐNG ĐIỆN & PHỤ KIỆN (BS 4607 / SINO-VANLOCK)";

                string[] headers = new string[] { "STT", "Danh Mục Ống / Phụ Kiện", "ĐVT", "Số Lượng", "Quy Cách / Ghi Chú" };
                for (int c = 0; c < 5; c++)
                {
                    tbl.Cells[1, c].TextHeight = 3.5;
                    tbl.Cells[1, c].TextString = headers[c];
                }

                for (int i = 0; i < sorted.Count; i++)
                {
                    ConduitBoqRow item = sorted[i].Value;
                    int rIdx = i + 2;
                    tbl.Cells[rIdx, 0].TextString = (i + 1).ToString();
                    tbl.Cells[rIdx, 1].TextString = item.Name;
                    tbl.Cells[rIdx, 2].TextString = item.Unit;
                    if (item.Unit == "m")
                    {
                        tbl.Cells[rIdx, 3].TextString = string.Format("{0:F2}", item.Qty);
                        int sticks = (int)Math.Ceiling(item.Qty / stickM);
                        tbl.Cells[rIdx, 4].TextString = item.Name.Contains("cứng")
                            ? string.Format("≈ {0} cây ({1:0.##}m/cây)", sticks, stickM)
                            : item.Note;
                    }
                    else
                    {
                        tbl.Cells[rIdx, 3].TextString = string.Format("{0:F0}", item.Qty);
                        tbl.Cells[rIdx, 4].TextString = item.Note;
                    }
                }

                ms.AppendEntity(tbl);
                tr.AddNewlyCreatedDBObject(tbl, true);
                tr.Commit();
            }

            ed.WriteMessage(string.Format("\n[BOQ ỐNG ĐIỆN] Đã xuất bảng thống kê gồm {0} hạng mục thành công!\n", sorted.Count));
        }

        #endregion
    }
}
