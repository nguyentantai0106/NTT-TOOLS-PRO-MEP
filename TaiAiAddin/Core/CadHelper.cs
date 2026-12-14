using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Tập hợp static helper dùng chung cho toàn bộ phân hệ MEP (Điện, TMC, Ống điện, HVAC, CTN, PCCC, BIM 3D).
    /// Chuẩn hóa 1 nguồn duy nhất cho EnsureLayer, EnsureRegApp, GetEffectiveBlockName, TryParseElevationMm và EnsureBlockFromDwg.
    /// </summary>
    public static class CadHelper
    {
        public static void EnsureLayer(Database db, Transaction tr, string layerName, short colorIndex)
        {
            if (db == null || tr == null || string.IsNullOrEmpty(layerName)) return;
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            EnsureLayer(tr, lt, layerName, colorIndex);
        }

        public static void EnsureLayer(Transaction tr, LayerTable lt, string layerName, short colorIndex)
        {
            if (tr == null || lt == null || string.IsNullOrEmpty(layerName)) return;
            if (!lt.Has(layerName))
            {
                if (!lt.IsWriteEnabled) lt.UpgradeOpen();
                LayerTableRecord ltr = new LayerTableRecord();
                ltr.Name = layerName;
                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
        }

        public static void EnsureRegApp(Database db, Transaction tr, string regAppName)
        {
            if (db == null || tr == null || string.IsNullOrEmpty(regAppName)) return;
            RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!rat.Has(regAppName))
            {
                rat.UpgradeOpen();
                RegAppTableRecord rec = new RegAppTableRecord();
                rec.Name = regAppName;
                rat.Add(rec);
                tr.AddNewlyCreatedDBObject(rec, true);
            }
        }

        public static string GetEffectiveBlockName(BlockReference bref, Transaction tr)
        {
            if (bref == null) return "";
            try
            {
                ObjectId btrId = bref.IsDynamicBlock ? bref.DynamicBlockTableRecord : bref.BlockTableRecord;
                if (!btrId.IsNull && btrId.IsValid && tr != null)
                {
                    BlockTableRecord btr = tr.GetObject(btrId, OpenMode.ForRead) as BlockTableRecord;
                    if (btr != null && !string.IsNullOrEmpty(btr.Name)) return btr.Name;
                }
                return bref.Name ?? "";
            }
            catch
            {
                return bref.Name ?? "";
            }
        }

        public static string GetEffectiveBlockName(Transaction tr, BlockReference bref)
        {
            return GetEffectiveBlockName(bref, tr);
        }

        public static bool TryParseElevationMm(string text, out double mmVal)
        {
            mmVal = 0.0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim().Replace(",", ".");
            Match m = Regex.Match(s, @"[+-]?\d+(?:\.\d+)?");
            if (!m.Success) return false;
            double v;
            if (!double.TryParse(m.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out v)) return false;

            string lower = s.ToLowerInvariant();
            if (lower.Contains("mm"))
            {
                mmVal = v;
                return true;
            }
            if (lower.Contains("m") || Math.Abs(v) < 100.0)
            {
                mmVal = v * 1000.0;
                return true;
            }
            mmVal = v;
            return true;
        }

        /// <summary>
        /// Nạp an toàn 1 Block DWG từ ổ cứng vào targetDb (tránh eSelfReference & eWrongDatabase bằng CloseInput(true) + WblockCloneObjects).
        /// </summary>
        public static ObjectId EnsureBlockFromDwg(
            Database targetDb,
            string blockName,
            string dwgFullPath,
            bool forceReload = false)
        {
            if (targetDb == null || string.IsNullOrEmpty(blockName)) return ObjectId.Null;

            if (!forceReload)
            {
                using (Transaction tr = targetDb.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(targetDb.BlockTableId, OpenMode.ForRead);
                    if (bt.Has(blockName))
                    {
                        ObjectId existingId = bt[blockName];
                        if (existingId.IsValid && !existingId.IsErased)
                        {
                            tr.Commit();
                            return existingId;
                        }
                    }
                    tr.Commit();
                }
            }

            if (string.IsNullOrEmpty(dwgFullPath) || !File.Exists(dwgFullPath)) return ObjectId.Null;

            try
            {
                using (Database sourceDb = new Database(false, true))
                {
                    sourceDb.ReadDwgFile(dwgFullPath, FileOpenMode.OpenForReadAndAllShare, true, "");
                    sourceDb.CloseInput(true);

                    ObjectId existingSrcId = ObjectId.Null;
                    using (Transaction trSrc = sourceDb.TransactionManager.StartTransaction())
                    {
                        BlockTable btSrc = (BlockTable)trSrc.GetObject(sourceDb.BlockTableId, OpenMode.ForRead);
                        if (btSrc.Has(blockName)) existingSrcId = btSrc[blockName];
                        trSrc.Commit();
                    }

                    if (!existingSrcId.IsNull)
                    {
                        ObjectIdCollection ids = new ObjectIdCollection();
                        ids.Add(existingSrcId);
                        IdMapping map = new IdMapping();
                        sourceDb.WblockCloneObjects(
                            ids,
                            targetDb.BlockTableId,
                            map,
                            forceReload ? DuplicateRecordCloning.Replace : DuplicateRecordCloning.Ignore,
                            false);

                        using (Transaction trDest = targetDb.TransactionManager.StartTransaction())
                        {
                            BlockTable btDest = (BlockTable)trDest.GetObject(targetDb.BlockTableId, OpenMode.ForRead);
                            if (btDest.Has(blockName))
                            {
                                ObjectId clonedId = btDest[blockName];
                                trDest.Commit();
                                return clonedId;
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
    }
}
