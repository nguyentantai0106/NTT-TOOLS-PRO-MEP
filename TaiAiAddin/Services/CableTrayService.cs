using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Gi = Autodesk.AutoCAD.GraphicsInterface;
using TaiAiAddin.Models;
using TaiAiAddin.Views;

namespace TaiAiAddin.Services
{
        public class CableTrayService
    {
        /// <summary>
        /// Thông số cấu hình đang kích hoạt từ giao diện Palette (dùng cho lệnh NTTTMC / NTTTMCTRAY / NTTTMCTRUNKING / NTTTMCLADDER)
        /// </summary>
        public static CableTrayParams ActiveParams = null;

        private const string ActiveParamsSlot = "NTT_TMC_ACTIVE_PARAMS_DATA_V1";
        private const string PersistentSettingsSlot = "NTT_TMC_PERSISTENT_SETTINGS_V2";
        public const string RegAppTmcData = "NTT_TMC_DATA";

        public static Func<CableTrayParams> PaletteSettingsReader = null;
        public static Action<CableTrayParams> PaletteSettingsWriter = null;

        public static void SaveCurrentTmcSettings(CableTrayParams p, bool pushToPalette = true)
        {
            if (p == null) return;
            AppDomain.CurrentDomain.SetData(PersistentSettingsSlot, new object[]
            {
                (int)p.Type,
                p.WidthMm,
                p.HeightMm,
                p.ThicknessMm,
                p.SupportSpacingM,
                p.InsertSupports,
                p.AddAnnotations,
                p.ElevationText ?? "+3.20m",
                p.StandardLengthM > 0.0 ? p.StandardLengthM : 2.5,
                p.TextHeightMm > 0.5 ? p.TextHeightMm : 200.0,
                (int)p.Material,
                string.IsNullOrEmpty(p.StdColorHex) ? "#CBD5E1" : p.StdColorHex,
                (int)p.ElbowStyle,
                (int)p.JunctionStyle,
                (int)p.RiserStyle,
                p.HasExplicitFittingStyle
            });
            if (pushToPalette && PaletteSettingsWriter != null)
            {
                try { PaletteSettingsWriter(p); } catch { }
            }
        }

        public static CableTrayParams GetCurrentTmcSettings()
        {
            CableTrayParams fromPalette = null;
            if (PaletteSettingsReader != null)
            {
                try { fromPalette = PaletteSettingsReader(); } catch { }
            }
            object[] shared = AppDomain.CurrentDomain.GetData(PersistentSettingsSlot) as object[];
            if (fromPalette != null)
            {
                // Giữ lại kiểu phụ kiện (ElbowStyle/JunctionStyle/RiserStyle) từ PersistentSettingsSlot nếu Palette chưa gán
                if (shared != null && shared.Length >= 16)
                {
                    try
                    {
                        fromPalette.ElbowStyle = (TmcElbowStyle)(int)shared[12];
                        fromPalette.JunctionStyle = (TmcJunctionStyle)(int)shared[13];
                        fromPalette.RiserStyle = (TmcRiserStyle)(int)shared[14];
                        fromPalette.HasExplicitFittingStyle = Convert.ToBoolean(shared[15]);
                    }
                    catch { }
                }
                return fromPalette;
            }
            if (shared != null && shared.Length >= 12)
            {
                try
                {
                    return new CableTrayParams
                    {
                        Type = (CableTrayType)(int)shared[0],
                        WidthMm = Convert.ToDouble(shared[1]),
                        HeightMm = Convert.ToDouble(shared[2]),
                        ThicknessMm = Convert.ToDouble(shared[3]),
                        SupportSpacingM = Convert.ToDouble(shared[4]),
                        InsertSupports = Convert.ToBoolean(shared[5]),
                        AddAnnotations = Convert.ToBoolean(shared[6]),
                        ElevationText = shared[7] as string ?? "+3.20m",
                        StandardLengthM = Convert.ToDouble(shared[8]),
                        TextHeightMm = Convert.ToDouble(shared[9]),
                        Material = (CableTrayMaterial)(int)shared[10],
                        StdColorHex = (shared[11] is string && !string.IsNullOrEmpty((string)shared[11])) ? (string)shared[11] : "#CBD5E1",
                        ElbowStyle = shared.Length >= 13 ? (TmcElbowStyle)(int)shared[12] : TmcElbowStyle.MiterBoth,
                        JunctionStyle = shared.Length >= 14 ? (TmcJunctionStyle)(int)shared[13] : TmcJunctionStyle.Bevel45,
                        RiserStyle = shared.Length >= 15 ? (TmcRiserStyle)(int)shared[14] : TmcRiserStyle.Miter45,
                        HasExplicitFittingStyle = shared.Length >= 16 && Convert.ToBoolean(shared[15])
                    };
                }
                catch { }
            }
            return ActiveParams != null ? CloneTrayParams(ActiveParams, 3200.0) : new CableTrayParams();
        }

        public static void PublishActiveParams(CableTrayParams p)
        {
            ActiveParams = p;
            if (p != null) SaveCurrentTmcSettings(p, false);
            if (p == null)
            {
                AppDomain.CurrentDomain.SetData(ActiveParamsSlot, null);
                return;
            }
            AppDomain.CurrentDomain.SetData(ActiveParamsSlot, new object[]
            {
                (int)p.Type,
                p.WidthMm,
                p.HeightMm,
                p.ThicknessMm,
                p.SupportSpacingM,
                p.InsertSupports,
                p.AddAnnotations,
                p.ElevationText ?? "",
                p.StandardLengthM > 0.0 ? p.StandardLengthM : 2.5,
                p.TextHeightMm > 0.5 ? p.TextHeightMm : 200.0,
                (int)p.Material,
                string.IsNullOrEmpty(p.StdColorHex) ? "#CBD5E1" : p.StdColorHex
            });
        }

        public static CableTrayParams ConsumeActiveParams()
        {
            CableTrayParams local = ActiveParams;
            ActiveParams = null;
            object[] shared = AppDomain.CurrentDomain.GetData(ActiveParamsSlot) as object[];
            AppDomain.CurrentDomain.SetData(ActiveParamsSlot, null);
            if (local != null) return local;
            if (shared != null && shared.Length >= 9)
            {
                try
                {
                    return new CableTrayParams
                    {
                        Type = (CableTrayType)(int)shared[0],
                        WidthMm = Convert.ToDouble(shared[1]),
                        HeightMm = Convert.ToDouble(shared[2]),
                        ThicknessMm = Convert.ToDouble(shared[3]),
                        SupportSpacingM = Convert.ToDouble(shared[4]),
                        InsertSupports = Convert.ToBoolean(shared[5]),
                        AddAnnotations = Convert.ToBoolean(shared[6]),
                        ElevationText = shared[7] as string ?? "",
                        StandardLengthM = Convert.ToDouble(shared[8]),
                        TextHeightMm = shared.Length >= 10 ? Convert.ToDouble(shared[9]) : 200.0,
                        Material = shared.Length >= 11 ? (CableTrayMaterial)(int)shared[10] : CableTrayMaterial.PowderCoatedStd,
                        StdColorHex = (shared.Length >= 12 && shared[11] is string && !string.IsNullOrEmpty((string)shared[11])) ? (string)shared[11] : "#CBD5E1"
                    };
                }
                catch { }
            }
            return null;
        }

        /// <summary>
        /// Cập nhật cỡ chữ ghi chú TMC (layer MEP_ELEC_TMC_TEXT) cho các đối tượng đã vẽ trên bản vẽ.
        /// </summary>
        public static int UpdateTmcTextScaleOnDrawing(Document doc, double textHeightMm, bool interactivePick = false)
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
                    pso.MessageForAdding = "\n[TMC CỠ CHỮ] Quét chọn các nhãn TMC cần đổi cỡ chữ (hoặc ENTER áp dụng TOÀN BẢN VẼ): ";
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
                        if (ent == null || !string.Equals(ent.Layer, LayerElecTmcText, StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (ent is MText)
                        {
                            ent.UpgradeOpen();
                            MText mt = (MText)ent;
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
                ed.WriteMessage(string.Format("\n[TMC CỠ CHỮ] Đã cập nhật cỡ chữ {0:0.#}mm cho {1} nhãn TMC trên bản vẽ!\n", textHeightMm, updated));
            }
            return updated;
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

        public static void StampTmcXData(Database db, Transaction tr, Entity ent, CableTrayParams p)
        {
            if (db == null || tr == null || ent == null || p == null) return;
            try
            {
                EnsureRegApp(db, tr, RegAppTmcData);
                string matCode = p.MaterialCode;
                string colHex = string.IsNullOrEmpty(p.StdColorHex) ? "#CBD5E1" : p.StdColorHex.Replace("|", "");
                string extraTokens = "";
                if (!string.IsNullOrEmpty(p.SourceElevationText))
                    extraTokens += "|ELOLD=" + p.SourceElevationText.Trim().Replace("|", "/");
                if (!string.IsNullOrEmpty(p.TargetElevationText))
                    extraTokens += "|ELNEW=" + p.TargetElevationText.Trim().Replace("|", "/");
                if (!string.IsNullOrEmpty(p.ElevationTransitionMode))
                    extraTokens += "|ELMODE=" + p.ElevationTransitionMode.Trim().Replace("|", "");
                if (p.HasExplicitFittingStyle || p.ElbowStyle != TmcElbowStyle.MiterBoth || p.RiserStyle != TmcRiserStyle.Miter45 || p.JunctionStyle != TmcJunctionStyle.Bevel45)
                {
                    extraTokens += "|FSTYLE=" + p.ElbowStyle.ToString();
                    extraTokens += "|RSTYLE=" + p.RiserStyle.ToString();
                    extraTokens += "|TSTYLE=" + p.JunctionStyle.ToString();
                }

                string payload = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "TMC|{0}|{1:0.###}|{2:0.###}|{3:0.###}|{4:0.###}|{5}|{6}|{7}|{8:0.###}|MAT={9}|COL={10}{11}",
                    (int)p.Type,
                    p.WidthMm,
                    p.HeightMm,
                    p.ThicknessMm,
                    p.SupportSpacingM,
                    p.InsertSupports ? "1" : "0",
                    p.AddAnnotations ? "1" : "0",
                    (p.ElevationText ?? "").Replace("|", "/"),
                    p.StandardLengthM > 0.0 ? p.StandardLengthM : 2.5,
                    matCode,
                    colHex,
                    extraTokens);
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppTmcData),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    ent.XData = rb;
                }
            }
            catch { }
        }

        public static bool TryReadTmcXData(Entity ent, out CableTrayParams parsed)
        {
            parsed = null;
            if (ent == null) return false;
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppTmcData);
                if (rb == null) return false;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string s = tv.Value.ToString();
                            if (s.StartsWith("TMC|"))
                            {
                                string[] parts = s.Split('|');
                                if (parts.Length >= 10)
                                {
                                    CableTrayParams p = new CableTrayParams();
                                    int tInt; double dVal;
                                    if (int.TryParse(parts[1], out tInt)) p.Type = (CableTrayType)tInt;
                                    if (double.TryParse(parts[2], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out dVal) && dVal > 0) p.WidthMm = dVal;
                                    if (double.TryParse(parts[3], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out dVal) && dVal > 0) p.HeightMm = dVal;
                                    if (double.TryParse(parts[4], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out dVal) && dVal > 0) p.ThicknessMm = dVal;
                                    if (double.TryParse(parts[5], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out dVal) && dVal > 0) p.SupportSpacingM = dVal;
                                    p.InsertSupports = (parts[6] == "1");
                                    p.AddAnnotations = (parts[7] == "1");
                                    p.ElevationText = parts[8];
                                    if (double.TryParse(parts[9], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out dVal) && dVal > 0) p.StandardLengthM = dVal;
                                    for (int pi = 10; pi < parts.Length; pi++)
                                    {
                                        string tok = parts[pi] ?? "";
                                        if (tok.StartsWith("MAT=", StringComparison.OrdinalIgnoreCase))
                                        {
                                            string mc = tok.Substring(4).Trim().ToUpperInvariant();
                                            if (mc == "ZINC" || mc == "KEM") p.Material = CableTrayMaterial.GalvanizedZinc;
                                            else if (mc == "HDG" || mc == "NHUNGNONG") p.Material = CableTrayMaterial.HotDipGalvanized;
                                            else p.Material = CableTrayMaterial.PowderCoatedStd;
                                        }
                                        else if (tok.StartsWith("COL=", StringComparison.OrdinalIgnoreCase))
                                        {
                                            string ch = tok.Substring(4).Trim();
                                            if (!string.IsNullOrEmpty(ch)) p.StdColorHex = ch;
                                        }
                                        else if (tok.StartsWith("ELOLD=", StringComparison.OrdinalIgnoreCase))
                                        {
                                            p.SourceElevationText = tok.Substring(6).Trim();
                                        }
                                        else if (tok.StartsWith("ELNEW=", StringComparison.OrdinalIgnoreCase))
                                        {
                                            p.TargetElevationText = tok.Substring(6).Trim();
                                        }
                                        else if (tok.StartsWith("ELMODE=", StringComparison.OrdinalIgnoreCase))
                                        {
                                            p.ElevationTransitionMode = tok.Substring(7).Trim().ToUpperInvariant();
                                        }
                                        else if (tok.StartsWith("FSTYLE=", StringComparison.OrdinalIgnoreCase))
                                        {
                                            string fs = tok.Substring(7).Trim();
                                            TmcElbowStyle parsedFs;
                                            if (Enum.TryParse<TmcElbowStyle>(fs, true, out parsedFs))
                                            {
                                                p.ElbowStyle = parsedFs;
                                                p.HasExplicitFittingStyle = true;
                                            }
                                        }
                                        else if (tok.StartsWith("RSTYLE=", StringComparison.OrdinalIgnoreCase))
                                        {
                                            string rs = tok.Substring(7).Trim();
                                            TmcRiserStyle parsedRs;
                                            if (Enum.TryParse<TmcRiserStyle>(rs, true, out parsedRs))
                                            {
                                                p.RiserStyle = parsedRs;
                                                p.HasExplicitFittingStyle = true;
                                            }
                                        }
                                        else if (tok.StartsWith("TSTYLE=", StringComparison.OrdinalIgnoreCase))
                                        {
                                            string ts = tok.Substring(7).Trim();
                                            TmcJunctionStyle parsedTs;
                                            if (Enum.TryParse<TmcJunctionStyle>(ts, true, out parsedTs))
                                            {
                                                p.JunctionStyle = parsedTs;
                                                p.HasExplicitFittingStyle = true;
                                            }
                                        }
                                    }
                                    parsed = p;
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


        public static void StampTmcRiserXData(Database db, Transaction tr, Entity ent, CableTrayParams p, bool isUp, double z1Mm, double z2Mm)
        {
            if (db == null || tr == null || ent == null || p == null) return;
            try
            {
                EnsureRegApp(db, tr, RegAppTmcData);
                string elevText = FormatElevMeters(z1Mm);
                string payload = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "TMC|{0}|{1:0.###}|{2:0.###}|{3:0.###}|{4:0.###}|{5}|{6}|{7}|{8:0.###}|RISER|{9}|{10:0.###}|{11:0.###}|MAT={12}|COL={13}",
                    (int)p.Type,
                    p.WidthMm,
                    p.HeightMm,
                    p.ThicknessMm,
                    p.SupportSpacingM,
                    p.InsertSupports ? "1" : "0",
                    p.AddAnnotations ? "1" : "0",
                    elevText.Replace("|", "/"),
                    p.StandardLengthM > 0.0 ? p.StandardLengthM : 2.5,
                    isUp ? "UP" : "DOWN",
                    z1Mm,
                    z2Mm,
                    p.MaterialCode,
                    string.IsNullOrEmpty(p.StdColorHex) ? "#CBD5E1" : p.StdColorHex.Replace("|", ""));
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppTmcData),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    ent.XData = rb;
                }
            }
            catch { }
        }

        public static bool TryReadTmcRiserXData(Entity ent, out bool isUp, out double z1Mm, out double z2Mm)
        {
            isUp = true;
            z1Mm = 3200.0;
            z2Mm = 6200.0;
            if (ent == null) return false;
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppTmcData);
                if (rb == null) return false;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string s = tv.Value.ToString();
                            if (s.StartsWith("TMC|"))
                            {
                                string[] parts = s.Split('|');
                                if (parts.Length >= 14 && string.Equals(parts[10], "RISER", StringComparison.OrdinalIgnoreCase))
                                {
                                    isUp = !string.Equals(parts[11], "DOWN", StringComparison.OrdinalIgnoreCase);
                                    double v1, v2;
                                    if (double.TryParse(parts[12], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out v1))
                                        z1Mm = v1;
                                    if (double.TryParse(parts[13], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out v2))
                                        z2Mm = v2;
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


        private static string FormatElevMeters(double mmVal)
        {
            double r = Math.Round(mmVal);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}{1:0}mm", r >= 0.0 ? "+" : "", r);
        }

        public static void StampTmcVerticalTeeXData(Database db, Transaction tr, Entity ent, CableTrayParams p, double z1Mm, double z2Mm)
        {
            if (db == null || tr == null || ent == null || p == null) return;
            try
            {
                EnsureRegApp(db, tr, RegAppTmcData);
                string elevText = FormatElevMeters(z1Mm);
                string payload = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "TMC|{0}|{1:0.###}|{2:0.###}|{3:0.###}|{4:0.###}|{5}|{6}|{7}|{8:0.###}|VTEE|DOWN|{9:0.###}|{10:0.###}|MAT={11}|COL={12}",
                    (int)p.Type,
                    p.WidthMm,
                    p.HeightMm,
                    p.ThicknessMm,
                    p.SupportSpacingM,
                    p.InsertSupports ? "1" : "0",
                    p.AddAnnotations ? "1" : "0",
                    elevText.Replace("|", "/"),
                    p.StandardLengthM > 0.0 ? p.StandardLengthM : 2.5,
                    z1Mm,
                    z2Mm,
                    p.MaterialCode,
                    string.IsNullOrEmpty(p.StdColorHex) ? "#CBD5E1" : p.StdColorHex.Replace("|", ""));
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppTmcData),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    ent.XData = rb;
                }
            }
            catch { }
        }

        public static bool TryReadTmcVerticalTeeXData(Entity ent, out double z1Mm, out double z2Mm)
        {
            z1Mm = 3200.0;
            z2Mm = 300.0;
            if (ent == null) return false;
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppTmcData);
                if (rb == null) return false;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string s = tv.Value.ToString();
                            if (s.StartsWith("TMC|"))
                            {
                                string[] parts = s.Split('|');
                                if (parts.Length >= 14 && string.Equals(parts[10], "VTEE", StringComparison.OrdinalIgnoreCase))
                                {
                                    double v1, v2;
                                    if (double.TryParse(parts[12], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out v1))
                                        z1Mm = v1;
                                    if (double.TryParse(parts[13], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out v2))
                                        z2Mm = v2;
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

        public static void StampTmcZOffsetXData(Database db, Transaction tr, Entity ent, CableTrayParams p, CableTrayZOffsetKind kind, double z1Mm, double z2Mm, double horizLenMm, double portOffsetMm = 150.0)
        {
            if (db == null || tr == null || ent == null || p == null) return;
            try
            {
                EnsureRegApp(db, tr, RegAppTmcData);
                string elevText = FormatElevMeters(z1Mm);
                string payload = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "TMC|{0}|{1:0.###}|{2:0.###}|{3:0.###}|{4:0.###}|{5}|{6}|{7}|{8:0.###}|ZOFFSET|{9}|{10:0.###}|{11:0.###}|{12:0.###}|{13:0.###}|MAT={14}|COL={15}",
                    (int)p.Type,
                    p.WidthMm,
                    p.HeightMm,
                    p.ThicknessMm,
                    p.SupportSpacingM,
                    p.InsertSupports ? "1" : "0",
                    p.AddAnnotations ? "1" : "0",
                    elevText.Replace("|", "/"),
                    p.StandardLengthM > 0.0 ? p.StandardLengthM : 2.5,
                    kind == CableTrayZOffsetKind.Z90 ? "Z90" : "Z45",
                    z1Mm,
                    z2Mm,
                    horizLenMm,
                    portOffsetMm,
                    p.MaterialCode,
                    string.IsNullOrEmpty(p.StdColorHex) ? "#CBD5E1" : p.StdColorHex.Replace("|", ""));
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppTmcData),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    ent.XData = rb;
                }
            }
            catch { }
        }

        public static void StampTmcZOffsetPartnerXData(Database db, Transaction tr, Entity ent, CableTrayParams p, double elevMm)
        {
            if (db == null || tr == null || ent == null || p == null) return;
            try
            {
                EnsureRegApp(db, tr, RegAppTmcData);
                string elevText = FormatElevMeters(elevMm);
                string payload = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "TMC|{0}|{1:0.###}|{2:0.###}|{3:0.###}|{4:0.###}|{5}|{6}|{7}|{8:0.###}|ZOFFSET_PARTNER|MAT={9}|COL={10}",
                    (int)p.Type,
                    p.WidthMm,
                    p.HeightMm,
                    p.ThicknessMm,
                    p.SupportSpacingM,
                    p.InsertSupports ? "1" : "0",
                    p.AddAnnotations ? "1" : "0",
                    elevText.Replace("|", "/"),
                    p.StandardLengthM > 0.0 ? p.StandardLengthM : 2.5,
                    p.MaterialCode,
                    string.IsNullOrEmpty(p.StdColorHex) ? "#CBD5E1" : p.StdColorHex.Replace("|", ""));
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppTmcData),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    ent.XData = rb;
                }
            }
            catch { }
        }

        public static bool IsTmcZOffsetPartnerXData(Entity ent)
        {
            if (ent == null) return false;
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppTmcData);
                if (rb == null) return false;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string s = tv.Value.ToString();
                            if (s.StartsWith("TMC|") && s.Contains("|ZOFFSET_PARTNER|"))
                                return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool TryReadTmcZOffsetXData(Entity ent, out CableTrayZOffsetKind kind, out double z1Mm, out double z2Mm, out double horizLenMm, out double portOffsetMm)
        {
            kind = CableTrayZOffsetKind.Z45;
            z1Mm = 3200.0;
            z2Mm = 2700.0;
            horizLenMm = 700.0;
            portOffsetMm = 150.0;
            if (ent == null) return false;
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppTmcData);
                if (rb == null) return false;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string s = tv.Value.ToString();
                            if (s.StartsWith("TMC|"))
                            {
                                string[] parts = s.Split('|');
                                if (parts.Length >= 15 && string.Equals(parts[10], "ZOFFSET", StringComparison.OrdinalIgnoreCase))
                                {
                                    kind = string.Equals(parts[11], "Z90", StringComparison.OrdinalIgnoreCase)
                                        ? CableTrayZOffsetKind.Z90
                                        : CableTrayZOffsetKind.Z45;
                                    double v1, v2, vL, vP;
                                    if (double.TryParse(parts[12], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out v1))
                                        z1Mm = v1;
                                    if (double.TryParse(parts[13], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out v2))
                                        z2Mm = v2;
                                    if (double.TryParse(parts[14], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out vL))
                                        horizLenMm = vL;
                                    if (parts.Length >= 16 && double.TryParse(parts[15], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out vP))
                                        portOffsetMm = vP;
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

        public static bool TryReadTmcZOffsetXData(Entity ent, out CableTrayZOffsetKind kind, out double z1Mm, out double z2Mm, out double horizLenMm)
        {
            double ignoredPort;
            return TryReadTmcZOffsetXData(ent, out kind, out z1Mm, out z2Mm, out horizLenMm, out ignoredPort);
        }

        public static bool TryParseElevationMm(string elevText, out double mmVal)
        {
            mmVal = 0.0;
            if (string.IsNullOrWhiteSpace(elevText)) return false;
            string s = elevText.Trim();
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(s, @"[+-]?\d+(?:[.,]\d+)?");
            if (!m.Success) return false;
            double val;
            if (!double.TryParse(m.Value.Replace(",", "."), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out val))
                return false;

            string upper = s.ToUpperInvariant();
            if (upper.Contains("MM"))
            {
                mmVal = val;
            }
            else if (upper.Contains("M"))
            {
                mmVal = val * 1000.0;
            }
            else
            {
                mmVal = (Math.Abs(val) >= 50.0) ? val : (val * 1000.0);
            }
            return true;
        }

        public static bool AreSameElevation(string elevA, string elevB)
        {
            string a = (elevA ?? "").Trim();
            string b = (elevB ?? "").Trim();
            if (string.IsNullOrEmpty(a) && string.IsNullOrEmpty(b)) return true;
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;

            double mmA, mmB;
            if (TryParseElevationMm(a, out mmA) && TryParseElevationMm(b, out mmB))
            {
                return Math.Abs(mmA - mmB) <= 1.0;
            }
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// LIVE PREVIEW 60 FPS DÙNG TRANSIENT MANAGER + POINT MONITOR
        /// Cho phép lăn chuột Zoom, giữ chuột giữa Pan, OSNAP, Ortho (F8) và nhập khoảng cách trực tiếp 100% mượt mà.
        /// </summary>
        private static void DrawCableTrayPointMonitorOverlay(Gi.ViewportDraw wd, Point3d startWcs, Point3d curWcs, CableTrayParams p)
        {
            if (wd == null || p == null) return;
            Point3d cur2d = new Point3d(curWcs.X, curWcs.Y, startWcs.Z);
            Vector3d dir2d = new Vector3d(cur2d.X - startWcs.X, cur2d.Y - startWcs.Y, 0.0);
            double dist = dir2d.Length;
            if (dist < 5.0) return;

            Vector3d dir = dir2d.GetNormal();
            Vector3d normal = new Vector3d(-dir.Y, dir.X, 0.0);
            double halfW = Math.Max(50.0, p.WidthMm / 2.0);

            Point3d leftStart = startWcs + normal * halfW;
            Point3d leftEnd = cur2d + normal * halfW;
            Point3d rightStart = startWcs - normal * halfW;
            Point3d rightEnd = cur2d - normal * halfW;

            Gi.ViewportGeometry geom = wd.Geometry;

            // 1. 2 cạnh biên cam MEP + 2 đầu mút (0 allocation, vẽ thẳng GPU overlay)
            wd.SubEntityTraits.Color = 30;
            geom.WorldLine(leftStart, leftEnd);
            geom.WorldLine(rightStart, rightEnd);
            geom.WorldLine(leftStart, rightStart);
            geom.WorldLine(leftEnd, rightEnd);

            // Nan thang (Ladder) - tối đa 40 nét preview nhẹ mượt
            if (p.Type == CableTrayType.Ladder)
            {
                double step = 300.0;
                double effectiveStep = Math.Max(step, dist / 40.0);
                double cur = effectiveStep;
                while (cur < dist - 40.0)
                {
                    Point3d pA = startWcs + dir * cur + normal * halfW;
                    Point3d pB = startWcs + dir * cur - normal * halfW;
                    geom.WorldLine(pA, pB);
                    cur += effectiveStep;
                }
            }

            // 2. Đường tim xám & gờ trong (Tray)
            wd.SubEntityTraits.Color = 8;
            geom.WorldLine(startWcs, cur2d);
            if (p.Type == CableTrayType.Tray)
            {
                double flange = Math.Min(20.0, halfW * 0.25);
                geom.WorldLine(startWcs + normal * (halfW - flange), cur2d + normal * (halfW - flange));
                geom.WorldLine(startWcs - normal * (halfW - flange), cur2d - normal * (halfW - flange));
            }

            // 3. Mũi tên chỉ hướng Cyan ở đầu con trỏ
            double arrowSize = Math.Min(halfW * 0.7, 120.0);
            if (dist > arrowSize * 1.5)
            {
                wd.SubEntityTraits.Color = 4;
                Point3d arrowBack = cur2d - dir * arrowSize;
                geom.WorldLine(cur2d, arrowBack + normal * (arrowSize * 0.6));
                geom.WorldLine(cur2d, arrowBack - normal * (arrowSize * 0.6));
            }
        }

        /// <summary>
        /// JIG VẼ TRỰC QUAN THỜI GIAN THỰC (REAL-TIME DYNAMIC DRAW JIG) CHO THANG MÁNG CÁP
        /// Hiển thị 2 cạnh biên máng cáp (cách tim W/2), đường tim, nan thang/gờ khay, giá treo và mũi tên hướng đi khi rê chuột
        /// </summary>
        public class CableTrayDrawJig : DrawJig
        {
            private Point3d _startWcs;
            private Point3d _curWcs;
            private CableTrayParams _params;
            private Matrix3d _ucsToWcs;
            private Matrix3d _wcsToUcs;

            public Point3d CurrentWcsPoint
            {
                get { return _curWcs; }
            }

            public CableTrayDrawJig(Point3d startWcs, CableTrayParams p, Matrix3d ucsToWcs)
            {
                _startWcs = startWcs;
                _curWcs = startWcs;
                _params = p;
                _ucsToWcs = ucsToWcs;
                _wcsToUcs = ucsToWcs.Inverse();
            }

            protected override SamplerStatus Sampler(JigPrompts prompts)
            {
                JigPromptPointOptions opts = new JigPromptPointOptions("\n[TMC LIVE JIG] Click chọn điểm tiếp theo trên tuyến (hoặc ENTER/ESC để hoàn thành): ");
                opts.UserInputControls = UserInputControls.Accept3dCoordinates |
                                         UserInputControls.NullResponseAccepted |
                                         UserInputControls.AnyBlankTerminatesInput;
                opts.BasePoint = _startWcs.TransformBy(_wcsToUcs);
                opts.UseBasePoint = true;
                opts.Cursor = CursorType.RubberBand;

                PromptPointResult res = prompts.AcquirePoint(opts);
                if (res.Status == PromptStatus.OK)
                {
                    Point3d newWcs = res.Value.TransformBy(_ucsToWcs);
                    if (newWcs.DistanceTo(_curWcs) < 0.5)
                    {
                        return SamplerStatus.NoChange;
                    }
                    _curWcs = newWcs;
                    return SamplerStatus.OK;
                }

                return SamplerStatus.Cancel;
            }

            protected override bool WorldDraw(Gi.WorldDraw draw)
            {
                Vector3d dir3d = _curWcs - _startWcs;
                Vector3d dir2d = new Vector3d(dir3d.X, dir3d.Y, 0);
                double dist = dir2d.Length;
                if (dist < 5.0) return true;

                Vector3d dir = dir2d.GetNormal();
                Vector3d normal = new Vector3d(-dir.Y, dir.X, 0);
                double halfW = Math.Max(50.0, _params.WidthMm / 2.0);

                Point3d leftStart = _startWcs + normal * halfW;
                Point3d leftEnd = _curWcs + normal * halfW;
                Point3d rightStart = _startWcs - normal * halfW;
                Point3d rightEnd = _curWcs - normal * halfW;

                // Độ dày nét vẽ rõ nét chuẩn MEP
                draw.SubEntityTraits.LineWeight = LineWeight.LineWeight030;

                // 1. Vẽ 2 cạnh biên máng cáp màu cam MEP đặc trưng (ACI 30)
                draw.SubEntityTraits.Color = 30;
                draw.Geometry.WorldLine(leftStart, leftEnd);
                draw.Geometry.WorldLine(rightStart, rightEnd);

                // 2. Vẽ 2 nắp chặn/mặt cắt đầu mút
                draw.Geometry.WorldLine(leftStart, rightStart);
                draw.Geometry.WorldLine(leftEnd, rightEnd);

                // 3. Đường tim định tâm (Centerline) màu 8 (xám)
                draw.SubEntityTraits.Color = 8;
                draw.Geometry.WorldLine(_startWcs, _curWcs);

                // 4. Mũi tên chỉ hướng di chuyển tại đầu con trỏ chuột (Cyan)
                double arrowSize = Math.Min(halfW * 0.7, 120.0);
                if (dist > arrowSize * 1.5)
                {
                    Point3d arrowTip = _curWcs;
                    Point3d arrowLeft = arrowTip - dir * arrowSize + normal * (arrowSize * 0.4);
                    Point3d arrowRight = arrowTip - dir * arrowSize - normal * (arrowSize * 0.4);
                    draw.SubEntityTraits.Color = 4; // Cyan
                    draw.Geometry.WorldLine(arrowTip, arrowLeft);
                    draw.Geometry.WorldLine(arrowTip, arrowRight);
                }

                // 5. Bổ sung chi tiết theo chủng loại:
                if (_params.Type == CableTrayType.Ladder)
                {
                    // Thang Cáp (Ladder): Vẽ các nan/bậc thang cách nhau 250mm
                    draw.SubEntityTraits.Color = 30;
                    double rungStep = 250.0;
                    double curStep = rungStep;
                    while (curStep < dist - 50.0)
                    {
                        Point3d ptA = _startWcs + dir * curStep + normal * halfW;
                        Point3d ptB = _startWcs + dir * curStep - normal * halfW;
                        draw.Geometry.WorldLine(ptA, ptB);
                        curStep += rungStep;
                    }
                }
                else if (_params.Type == CableTrayType.Tray)
                {
                    // Khay Cáp (Perforated Tray): Vẽ 2 đường viền gờ trong
                    draw.SubEntityTraits.Color = 8;
                    double flangeW = Math.Min(30.0, halfW / 4.0);
                    draw.Geometry.WorldLine(_startWcs + normal * (halfW - flangeW), _curWcs + normal * (halfW - flangeW));
                    draw.Geometry.WorldLine(_startWcs - normal * (halfW - flangeW), _curWcs - normal * (halfW - flangeW));
                }

                // 6. Hiển thị mô phỏng vị trí Giá Đỡ Unistrut (nhô ra 100mm mỗi đầu)
                if (_params.InsertSupports && dist >= 300.0)
                {
                    draw.SubEntityTraits.Color = 8;
                    double supStep = Math.Max(1.0, _params.SupportSpacingM) * 1000.0;
                    double supPos = Math.Min(300.0, dist / 2.0);
                    double supHalfLen = halfW + 100.0;
                    while (supPos <= dist)
                    {
                        Point3d supCenter = _startWcs + dir * supPos;
                        Point3d supA = supCenter + normal * supHalfLen;
                        Point3d supB = supCenter - normal * supHalfLen;
                        draw.Geometry.WorldLine(supA, supB);

                        // Ti treo 2 đầu (Rods) màu đỏ
                        draw.SubEntityTraits.Color = 1;
                        Point3d rodA = supCenter + normal * (halfW + 50.0);
                        Point3d rodB = supCenter - normal * (halfW + 50.0);
                        draw.Geometry.WorldLine(rodA - dir * 20.0, rodA + dir * 20.0);
                        draw.Geometry.WorldLine(rodB - dir * 20.0, rodB + dir * 20.0);
                        draw.SubEntityTraits.Color = 8;

                        supPos += supStep;
                    }
                }

                // 7. Hiển thị nhãn kích thước & chiều dài động thời gian thực (Real-time Length Preview)
                if (dist > 350.0)
                {
                    draw.SubEntityTraits.Color = 7;
                    string typePrefix = _params.Type == CableTrayType.Ladder ? "THANG" : (_params.Type == CableTrayType.Tray ? "KHAY" : "MÁNG");
                    string textInfo = string.Format("{0} W{1:F0}xH{2:F0} (L={3:F2}m)", typePrefix, _params.WidthMm, _params.HeightMm, dist / 1000.0);
                    Point3d textPt = _startWcs + dir * (dist / 2.0) + normal * (halfW + 40.0);
                    Vector3d textDir = dir;
                    if (textDir.X < 0) textDir = -textDir; // Hướng chữ thuận chiều đọc
                    double textHeight = Math.Max(40.0, Math.Min(90.0, _params.WidthMm / 4.0));
                    try
                    {
                        draw.Geometry.Text(textPt, new Vector3d(0, 0, 1), textDir, textHeight, 1.0, 0.0, textInfo);
                    }
                    catch { }
                }

                return true;
            }
        }

        public const string LayerElecTmc = "MEP_ELEC_TMC";
        public const string LayerElecTmcSupport = "MEP_ELEC_TMC_GIA_DO";
        public const string LayerElecTmcText = "MEP_ELEC_TMC_TEXT";
        public const string LayerElecTmcCenterline = "MEP_ELEC_TMC_TAM";

        public static string GetPrimaryLibraryPath()
        {
            string projectRoot = @"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS";
            string[] candidates = new string[]
            {
                Path.Combine(projectRoot, @"Thư Viện\Điện\Thang máng"),
                Path.Combine(projectRoot, @"thư viện\Điện\Thang máng"),
                Path.Combine(projectRoot, @"Thư Viện\Điện"),
                Path.Combine(projectRoot, @"thư viện\Điện")
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (Directory.Exists(candidates[i])) return candidates[i];
            }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string[] appDataCandidates = new string[]
            {
                Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thư Viện\Điện\Thang máng"),
                Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thư Viện\Điện"),
                Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thu Viện\Điện\Thang máng"),
                Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thu Viện\Điện")
            };
            for (int i = 0; i < appDataCandidates.Length; i++)
            {
                if (Directory.Exists(appDataCandidates[i])) return appDataCandidates[i];
            }

            try
            {
                string asmLoc = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(asmLoc))
                {
                    string asmDir = Path.GetDirectoryName(asmLoc);
                    string p1 = Path.Combine(asmDir, @"Thư Viện\Điện\Thang máng");
                    if (Directory.Exists(p1)) return p1;
                }
            }
            catch { }

            return Directory.Exists(candidates[0]) ? candidates[0] : appDataCandidates[0];
        }

        public static void OpenLibraryFolder()
        {
            try
            {
                string path = GetPrimaryLibraryPath();
                if (!Directory.Exists(path)) Directory.CreateDirectory(path);
                Process.Start("explorer.exe", path);
            }
            catch (Exception ex)
            {
                Editor ed = Application.DocumentManager.MdiActiveDocument != null ? Application.DocumentManager.MdiActiveDocument.Editor : null;
                if (ed != null) ed.WriteMessage(string.Format("\n[NTT Error] Không thể mở thư mục Thư Viện: {0}", ex.Message));
            }
        }

        public static void EnsureLayer(Database db, Transaction tr, string layerName, short colorIndex)
        {
            CadHelper.EnsureLayer(db, tr, layerName, colorIndex);
        }

        public static ObjectId EnsureBlockImported(Database targetDb, string blockName, string dwgFileName, bool forceReload = false)
        {
            if (targetDb == null || string.IsNullOrEmpty(blockName)) return ObjectId.Null;

            bool isTemplateBlock = blockName.StartsWith("_TPL_", StringComparison.OrdinalIgnoreCase);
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
                            bool needDynamicReload = false;
                            if (isTemplateBlock)
                            {
                                BlockTableRecord exBtr = tr.GetObject(existingId, OpenMode.ForRead, false) as BlockTableRecord;
                                if (exBtr != null && !exBtr.IsDynamicBlock)
                                {
                                    needDynamicReload = true;
                                }
                            }
                            if (!needDynamicReload)
                            {
                                tr.Commit();
                                return existingId;
                            }
                            forceReload = true;
                        }
                    }
                    tr.Commit();
                }
            }

            string libraryDir = GetPrimaryLibraryPath();
            string filePath = Path.Combine(libraryDir, dwgFileName);
            if (!File.Exists(filePath))
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string[] fallbacks = new string[]
                {
                    Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thư Viện\Điện\Thang máng", dwgFileName),
                    Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thư Viện\Điện", dwgFileName),
                    Path.Combine(@"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\Thư Viện\Điện\Thang máng", dwgFileName)
                };
                for (int fi = 0; fi < fallbacks.Length; fi++)
                {
                    if (File.Exists(fallbacks[fi])) { filePath = fallbacks[fi]; break; }
                }
            }

            if (File.Exists(filePath))
            {
                ObjectId loadedId = CadHelper.EnsureBlockFromDwg(targetDb, blockName, filePath, forceReload);
                if (!loadedId.IsNull)
                {
                    // Tuyệt đối KHÔNG xóa ACAD_ENHANCEDBLOCK của các Block template (_TPL_*) để giữ nguyên Dynamic Properties (Width1/Height) khi bung kích thước!
                    if (!isTemplateBlock)
                    {
                        StripDynamicBlockData(targetDb, loadedId);
                    }
                    return loadedId;
                }
            }

            // Fallback: Tạo Block chuẩn nếu không tìm thấy file dwg
            using (Transaction tr = targetDb.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(targetDb.BlockTableId, OpenMode.ForRead);
                if (bt.Has(blockName)) return bt[blockName];

                bt.UpgradeOpen();
                BlockTableRecord btr = new BlockTableRecord();
                btr.Name = blockName;

                if (blockName.Contains("GIADO"))
                {
                    // Fallback Giá đỡ Unistrut chuẩn 300mm x 50mm
                    Polyline pl = new Polyline();
                    pl.AddVertexAt(0, new Point2d(-150, 25), 0, 0, 0);
                    pl.AddVertexAt(1, new Point2d(150, 25), 0, 0, 0);
                    pl.AddVertexAt(2, new Point2d(150, -25), 0, 0, 0);
                    pl.AddVertexAt(3, new Point2d(-150, -25), 0, 0, 0);
                    pl.Closed = true;
                    pl.Color = Color.FromColorIndex(ColorMethod.ByAci, 8);
                    btr.AppendEntity(pl);

                    Circle c1 = new Circle(new Point3d(-125, 0, 0), Vector3d.ZAxis, 6.0);
                    c1.Color = Color.FromColorIndex(ColorMethod.ByAci, 7);
                    Circle c2 = new Circle(new Point3d(125, 0, 0), Vector3d.ZAxis, 6.0);
                    c2.Color = Color.FromColorIndex(ColorMethod.ByAci, 7);
                    btr.AppendEntity(c1);
                    btr.AppendEntity(c2);
                }
                else if (blockName.Contains("Elbow_45"))
                {
                    // Fallback Co 45 độ (Base 300mm x 300mm)
                    Polyline pl = new Polyline();
                    pl.AddVertexAt(0, new Point2d(212.1, 150), 0, 0, 0);
                    pl.AddVertexAt(1, new Point2d(212.1, -150), 0, 0, 0);
                    pl.AddVertexAt(2, new Point2d(-62.1, -150), 0, 0, 0);
                    pl.AddVertexAt(3, new Point2d(-256.0, 43.9), 0, 0, 0);
                    pl.AddVertexAt(4, new Point2d(-43.9, 256.0), 0, 0, 0);
                    pl.AddVertexAt(5, new Point2d(62.1, 150), 0, 0, 0);
                    pl.Closed = true;
                    pl.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                    btr.AppendEntity(pl);
                }
                else if (blockName.Contains("Elbow"))
                {
                    // Fallback Co vuông 90 độ (Base 200mm, port offset 250mm)
                    Polyline pl = new Polyline();
                    pl.AddVertexAt(0, new Point2d(-100, 250), 0, 0, 0);
                    pl.AddVertexAt(1, new Point2d(100, 250), 0, 0, 0);
                    pl.AddVertexAt(2, new Point2d(100, 150), 0, 0, 0);
                    pl.AddVertexAt(3, new Point2d(150, 100), 0, 0, 0);
                    pl.AddVertexAt(4, new Point2d(250, 100), 0, 0, 0);
                    pl.AddVertexAt(5, new Point2d(250, -100), 0, 0, 0);
                    pl.AddVertexAt(6, new Point2d(-100, -100), 0, 0, 0);
                    pl.Closed = true;
                    pl.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                    btr.AppendEntity(pl);
                }
                else if (blockName.Contains("Ladder"))
                {
                    // Fallback Thang cáp (Base 300mm x 300mm)
                    Line railL = new Line(new Point3d(0, 150, 0), new Point3d(300, 150, 0));
                    Line railR = new Line(new Point3d(0, -150, 0), new Point3d(300, -150, 0));
                    Line rung = new Line(new Point3d(150, 130, 0), new Point3d(150, -130, 0));
                    railL.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                    railR.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                    rung.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                    btr.AppendEntity(railL);
                    btr.AppendEntity(railR);
                    btr.AppendEntity(rung);
                }
                else if (blockName.IndexOf("Tee", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    // Fallback Tê chuẩn 300x300 (giống hình học gốc NTT Tee cable tray.dwg)
                    Polyline pl = new Polyline();
                    pl.AddVertexAt(0, new Point2d(300, -150), 0, 0, 0);
                    pl.AddVertexAt(1, new Point2d(300, 150), 0, 0, 0);
                    pl.AddVertexAt(2, new Point2d(200, 150), 0, 0, 0);
                    pl.AddVertexAt(3, new Point2d(150, 200), 0, 0, 0);
                    pl.AddVertexAt(4, new Point2d(150, 300), 0, 0, 0);
                    pl.AddVertexAt(5, new Point2d(-150, 300), 0, 0, 0);
                    pl.AddVertexAt(6, new Point2d(-150, -300), 0, 0, 0);
                    pl.AddVertexAt(7, new Point2d(150, -300), 0, 0, 0);
                    pl.AddVertexAt(8, new Point2d(150, -200), 0, 0, 0);
                    pl.AddVertexAt(9, new Point2d(200, -150), 0, 0, 0);
                    pl.Closed = true;
                    pl.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                    btr.AppendEntity(pl);
                }
                else
                {
                    // Fallback Thân máng cáp chuẩn dài 500mm x rộng 300mm
                    Polyline pl = new Polyline();
                    pl.AddVertexAt(0, new Point2d(0, 150), 0, 0, 0);
                    pl.AddVertexAt(1, new Point2d(500, 150), 0, 0, 0);
                    pl.AddVertexAt(2, new Point2d(500, -150), 0, 0, 0);
                    pl.AddVertexAt(3, new Point2d(0, -150), 0, 0, 0);
                    pl.Closed = true;
                    pl.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                    btr.AppendEntity(pl);
                }

                ObjectId btrId = bt.Add(btr);
                tr.AddNewlyCreatedDBObject(btr, true);
                tr.Commit();
                return btrId;
            }
        }

        /// <summary>
        /// Tạo hoặc lấy Block Khay Cáp Đột Lỗ Thông Khí (Perforated Cable Tray)
        /// Base kích thước: Dài 1000mm, Rộng 300mm (từ Y=-150 đến Y=+150), các lỗ đột 60x12mm cách nhau 180mm
        /// </summary>
        public static ObjectId EnsurePerforatedTrayBlock(Database targetDb)
        {
            if (targetDb == null) return ObjectId.Null;
            string blockName = "NTT_Cable_Tray_Perforated";

            using (Transaction tr = targetDb.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(targetDb.BlockTableId, OpenMode.ForRead);
                if (bt.Has(blockName)) return bt[blockName];

                bt.UpgradeOpen();
                BlockTableRecord btr = new BlockTableRecord();
                btr.Name = blockName;

                // 1. Hai đường viền ngoài
                Line lTop = new Line(new Point3d(0, 150, 0), new Point3d(1000, 150, 0));
                lTop.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                Line lBot = new Line(new Point3d(0, -150, 0), new Point3d(1000, -150, 0));
                lBot.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                btr.AppendEntity(lTop);
                btr.AppendEntity(lBot);

                // 2. Hai gờ nẹp bích thành khay 15mm
                Line fTop = new Line(new Point3d(0, 135, 0), new Point3d(1000, 135, 0));
                fTop.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                Line fBot = new Line(new Point3d(0, -135, 0), new Point3d(1000, -135, 0));
                fBot.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                btr.AppendEntity(fTop);
                btr.AppendEntity(fBot);

                // 3. Các hàng lỗ đột thông khí (Slots 60x12mm) chia đều mỗi 180mm dọc khay
                for (double x = 120.0; x <= 900.0; x += 180.0)
                {
                    double[] rowYs = new double[] { 65.0, -65.0 };
                    for (int r = 0; r < rowYs.Length; r++)
                    {
                        double y = rowYs[r];
                        Polyline slotPl = new Polyline();
                        slotPl.AddVertexAt(0, new Point2d(x - 30.0, y - 6.0), 0, 0, 0);
                        slotPl.AddVertexAt(1, new Point2d(x + 30.0, y - 6.0), 0, 0, 0);
                        slotPl.AddVertexAt(2, new Point2d(x + 30.0, y + 6.0), 0, 0, 0);
                        slotPl.AddVertexAt(3, new Point2d(x - 30.0, y + 6.0), 0, 0, 0);
                        slotPl.Closed = true;
                        slotPl.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                        btr.AppendEntity(slotPl);
                    }
                }

                ObjectId btrId = bt.Add(btr);
                tr.AddNewlyCreatedDBObject(btr, true);
                tr.Commit();
                return btrId;
            }
        }

        /// <summary>
        /// Gán và đồng bộ các thuộc tính AttributeReference (Tag: CABLETRAY, LADDER, WXH)
        /// theo đúng kích thước WxH đã chọn/nhập từ bảng thông số
        /// </summary>
        public static void AttachAttributesToBlockReference(BlockReference bref, ObjectId blockDefId, Transaction tr, CableTrayParams p, double lengthMm)
        {
            if (bref == null || bref.IsErased || blockDefId.IsNull || !blockDefId.IsValid || blockDefId.IsErased || tr == null || p == null) return;

            BlockTableRecord btrDef = tr.GetObject(blockDefId, OpenMode.ForRead) as BlockTableRecord;
            if (btrDef == null || btrDef.IsErased) return;

            string attrValue = string.Format("W{0:F0}xH{1:F0}", p.WidthMm, p.HeightMm);
            string elevVal = !string.IsNullOrEmpty(p.ElevationText) ? p.ElevationText.Trim() : "";

            foreach (ObjectId id in btrDef)
            {
                if (!id.IsValid || id.IsErased) continue;
                AttributeDefinition attDef = tr.GetObject(id, OpenMode.ForRead) as AttributeDefinition;
                if (attDef != null && !attDef.Constant)
                {
                    AttributeReference attRef = new AttributeReference();
                    attRef.SetAttributeFromBlock(attDef, bref.BlockTransform);

                    string tag = (attDef.Tag ?? "").ToUpperInvariant();
                    if (tag == "CABLETRAY" || tag == "LADDER" || tag == "WXH" || tag == "SIZE" || tag == "DIMENSION")
                    {
                        attRef.TextString = attrValue;
                    }
                    else if (tag == "ELEV" || tag == "EL" || tag == "CAODO" || tag == "ELEVATION" || tag == "BOP" || tag == "COP")
                    {
                        attRef.TextString = elevVal;
                    }
                    else if (tag == "LENGTH" || tag == "L" || tag == "CHIEUDAI")
                    {
                        attRef.TextString = string.Format("{0:F0}", lengthMm);
                    }
                    else
                    {
                        attRef.TextString = attrValue;
                    }

                    bref.AttributeCollection.AppendAttribute(attRef);
                    tr.AddNewlyCreatedDBObject(attRef, true);
                }
            }
            StampTmcXData(bref.Database, tr, bref, p);
        }

        /// <summary>
        /// Gán thuộc tính Dynamic Block nếu có; nếu không có thuộc tính động thì co dãn ScaleFactors chính xác
        /// </summary>
        public static void ApplyDynamicBlockProperties(BlockReference bref, double lengthMm, double widthMm, double baseLength, double baseWidth)
        {
            if (bref == null) return;
            bool hasLengthProp = false;
            bool hasWidthProp = false;

            if (bref.IsDynamicBlock)
            {
                foreach (DynamicBlockReferenceProperty prop in bref.DynamicBlockReferencePropertyCollection)
                {
                    string pName = prop.PropertyName;
                    if (pName.Equals("Distance1", StringComparison.OrdinalIgnoreCase) ||
                        pName.Equals("Length", StringComparison.OrdinalIgnoreCase) ||
                        pName.Equals("Distance", StringComparison.OrdinalIgnoreCase) ||
                        pName.Equals("ChieuDai", StringComparison.OrdinalIgnoreCase) ||
                        pName.Equals("D1", StringComparison.OrdinalIgnoreCase) ||
                        pName.Equals("LengthMm", StringComparison.OrdinalIgnoreCase))
                    {
                        try { prop.Value = lengthMm; hasLengthProp = true; } catch { }
                    }

                    if (pName.Equals("Width", StringComparison.OrdinalIgnoreCase) ||
                        pName.Equals("ChieuRong", StringComparison.OrdinalIgnoreCase) ||
                        pName.Equals("W", StringComparison.OrdinalIgnoreCase) ||
                        pName.Equals("Distance2", StringComparison.OrdinalIgnoreCase) ||
                        pName.Equals("WidthMm", StringComparison.OrdinalIgnoreCase))
                    {
                        try { prop.Value = widthMm; hasWidthProp = true; } catch { }
                    }
                }
            }

            double scaleX = hasLengthProp ? 1.0 : (lengthMm / Math.Max(1.0, baseLength));
            double scaleY = hasWidthProp ? 1.0 : (widthMm / Math.Max(1.0, baseWidth));
            bref.ScaleFactors = new Scale3d(scaleX, scaleY, 1.0);
        }

        /// <summary>
        /// Tạo hoặc tái sử dụng Block thân Khay Cáp đục lỗ (NTT_Tray_{W}x{L}), Máng Cáp kín (NTT_Trunking_{W}x{L}),
        /// hoặc Thang Điện tự nhân bước thang (NTT_Ladder_{W}x{L}) trực tiếp trong Transaction:
        /// giữ nguyên thành nẹp 20mm, lỗ oval mẫu 30x15mm (Khay Cáp) hoặc bậc thang 30mm bước 300mm (Thang Điện) ở Scale 1:1.
        /// </summary>
        private static ObjectId EnsureSizedSegmentBlockInTransaction(
            Database db,
            Transaction tr,
            ObjectId baseTemplateBtrId,
            CableTrayType type,
            double lengthMm,
            double widthMm)
        {
            if (db == null || tr == null) return baseTemplateBtrId;

            double segL = Math.Max(10.0, lengthMm);
            double segW = Math.Max(50.0, widthMm);
            int wInt = (int)Math.Round(segW);
            int lInt = (int)Math.Round(segL);

            bool isPerforated = (type == CableTrayType.Tray);
            bool isLadder = (type == CableTrayType.Ladder);
            string prefix = isLadder ? "NTT_Ladder" : (isPerforated ? "NTT_Tray" : "NTT_Trunking");
            string sizedName = string.Format("{0}_{1}x{2}", prefix, wInt, lInt);

            EnsureLayer(db, tr, LayerElecTmcCenterline, 8);
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (bt.Has(sizedName))
            {
                ObjectId existingSegId = bt[sizedName];
                if (existingSegId.IsValid && !existingSegId.IsErased)
                {
                    try
                    {
                        BlockTableRecord exBtr = tr.GetObject(existingSegId, OpenMode.ForRead) as BlockTableRecord;
                        if (exBtr != null && !exBtr.IsErased)
                        {
                            bool hasCl = false;
                            foreach (ObjectId eid in exBtr)
                            {
                                Entity ee = tr.GetObject(eid, OpenMode.ForRead, false) as Entity;
                                if (ee is Line && string.Equals(ee.Layer, LayerElecTmcCenterline, StringComparison.OrdinalIgnoreCase))
                                {
                                    hasCl = true;
                                    break;
                                }
                            }
                            if (!hasCl)
                            {
                                exBtr.UpgradeOpen();
                                Line clAdd = new Line(new Point3d(0.0, 0.0, 0.0), new Point3d(segL, 0.0, 0.0));
                                clAdd.Layer = LayerElecTmcCenterline;
                                clAdd.Color = Color.FromColorIndex(ColorMethod.ByAci, 8);
                                exBtr.AppendEntity(clAdd);
                                tr.AddNewlyCreatedDBObject(clAdd, true);
                            }
                        }
                    }
                    catch { }
                    return existingSegId;
                }
            }

            // Trích xuất đúng 1 đối tượng Polyline lỗ oval mẫu (30x15mm) và các AttributeDefinition từ NTT Cable tray.dwg
            Polyline templateHole = null;
            double holeCx = 0.0, holeCy = 0.0, holeLenX = 30.0, holeWidY = 15.0;
            List<AttributeDefinition> templateAttrs = new List<AttributeDefinition>();

            if (!baseTemplateBtrId.IsNull && baseTemplateBtrId.IsValid && !baseTemplateBtrId.IsErased)
            {
                BlockTableRecord baseBtr = tr.GetObject(baseTemplateBtrId, OpenMode.ForRead) as BlockTableRecord;
                if (baseBtr != null && !baseBtr.IsErased)
                {
                    foreach (ObjectId entId in baseBtr)
                    {
                        if (!entId.IsValid || entId.IsErased) continue;
                        Entity ent = tr.GetObject(entId, OpenMode.ForRead) as Entity;
                        if (ent == null) continue;

                        if (ent is AttributeDefinition)
                        {
                            templateAttrs.Add((AttributeDefinition)ent);
                        }
                        else if (isPerforated && templateHole == null && ent is Polyline)
                        {
                            try
                            {
                                Extents3d ext = ent.GeometricExtents;
                                double dx = ext.MaxPoint.X - ext.MinPoint.X;
                                double dy = ext.MaxPoint.Y - ext.MinPoint.Y;
                                if (dx >= 5.0 && dx <= 100.0 && dy >= 3.0 && dy <= 60.0)
                                {
                                    templateHole = (Polyline)ent;
                                    holeCx = (ext.MinPoint.X + ext.MaxPoint.X) / 2.0;
                                    holeCy = (ext.MinPoint.Y + ext.MaxPoint.Y) / 2.0;
                                    holeLenX = dx;
                                    holeWidY = dy;
                                }
                            }
                            catch { }
                        }
                    }
                }
            }

            bt.UpgradeOpen();
            BlockTableRecord newBtr = new BlockTableRecord();
            newBtr.Name = sizedName;
            newBtr.Origin = Point3d.Origin;
            ObjectId newBtrId = bt.Add(newBtr);
            tr.AddNewlyCreatedDBObject(newBtr, true);

            double halfW = segW / 2.0;
            // Thang Điện (Ladder): độ dày 2 thành thang đồng bộ tuyệt đối theo tỷ lệ Co 90° (20mm * W / 300mm)
            double flangeW = isLadder ? (20.0 * (segW / 300.0)) : Math.Min(20.0, segW * 0.2);
            double innerHalfW = Math.Max(5.0, halfW - flangeW);
            Color byBlock = Color.FromColorIndex(ColorMethod.ByBlock, 0);

            // 1. Khung bao thân khay/máng/thang & 2 nẹp thành chuẩn 20mm (Thang Điện để mở 2 đầu theo đúng NTT Ladder.dwg)
            List<Line> frameLines = new List<Line>
            {
                new Line(new Point3d(0.0,  halfW, 0.0), new Point3d(segL,  halfW, 0.0)),
                new Line(new Point3d(0.0,  innerHalfW, 0.0), new Point3d(segL,  innerHalfW, 0.0)),
                new Line(new Point3d(0.0, -innerHalfW, 0.0), new Point3d(segL, -innerHalfW, 0.0)),
                new Line(new Point3d(0.0, -halfW, 0.0), new Point3d(segL, -halfW, 0.0))
            };
            if (!isLadder)
            {
                frameLines.Add(new Line(new Point3d(0.0, -halfW, 0.0), new Point3d(0.0, halfW, 0.0)));
                frameLines.Add(new Line(new Point3d(segL, -halfW, 0.0), new Point3d(segL, halfW, 0.0)));
            }
            for (int i = 0; i < frameLines.Count; i++)
            {
                frameLines[i].Layer = "0";
                frameLines[i].Color = byBlock;
                newBtr.AppendEntity(frameLines[i]);
                tr.AddNewlyCreatedDBObject(frameLines[i], true);
            }

            // 1B. Đường tim định tâm nhúng trực tiếp vào trong Block thân máng (layer MEP_ELEC_TMC_TAM)
            // -> Xóa / Di chuyển / Copy máng luôn kéo theo đường tim 100%, không bao giờ bị sót nét lẻ!
            Line clInside = new Line(new Point3d(0.0, 0.0, 0.0), new Point3d(segL, 0.0, 0.0));
            clInside.Layer = LayerElecTmcCenterline;
            clInside.Color = Color.FromColorIndex(ColorMethod.ByAci, 8);
            newBtr.AppendEntity(clInside);
            tr.AddNewlyCreatedDBObject(clInside, true);

            // 2A. Tự nhân bậc thang (bản rộng 30mm, bước 300mm) cho Thang Điện (Ladder)
            if (isLadder)
            {
                const double rungPitchX = 300.0;
                const double rungWidthX = 30.0;
                const double minEndMargin = 60.0;

                int nRungs = 0;
                double startX = segL / 2.0;
                double usableL = segL - 2.0 * minEndMargin - rungWidthX;
                if (usableL >= 0.0)
                {
                    nRungs = (int)Math.Floor(usableL / rungPitchX) + 1;
                    double spanX = (nRungs - 1) * rungPitchX;
                    startX = (segL - spanX) / 2.0;
                }
                else if (segL >= rungWidthX + 40.0)
                {
                    nRungs = 1;
                    startX = segL / 2.0;
                }

                double halfRung = rungWidthX / 2.0;
                for (int r = 0; r < nRungs; r++)
                {
                    double cx = startX + r * rungPitchX;
                    Line rungLeft = new Line(new Point3d(cx - halfRung, -innerHalfW, 0.0), new Point3d(cx - halfRung, innerHalfW, 0.0));
                    Line rungRight = new Line(new Point3d(cx + halfRung, -innerHalfW, 0.0), new Point3d(cx + halfRung, innerHalfW, 0.0));
                    rungLeft.Layer = "0";
                    rungLeft.Color = byBlock;
                    rungRight.Layer = "0";
                    rungRight.Color = byBlock;
                    newBtr.AppendEntity(rungLeft);
                    tr.AddNewlyCreatedDBObject(rungLeft, true);
                    newBtr.AppendEntity(rungRight);
                    tr.AddNewlyCreatedDBObject(rungRight, true);
                }
            }
            // 2B. Tự nhân lỗ oval mẫu (30x15mm) cho Khay Cáp (Tray): bước dọc 300mm, bước ngang 50mm đối xứng tim
            else if (isPerforated && templateHole != null)
            {
                const double pitchX = 300.0;
                const double pitchY = 50.0;
                const double minEndMargin = 60.0;

                int nCols = 0;
                double startX = segL / 2.0;
                double usableL = segL - 2.0 * minEndMargin - holeLenX;
                if (usableL >= 0.0)
                {
                    nCols = (int)Math.Floor(usableL / pitchX) + 1;
                    double spanX = (nCols - 1) * pitchX;
                    startX = (segL - spanX) / 2.0;
                }
                else if (segL >= holeLenX + 40.0)
                {
                    nCols = 1;
                    startX = segL / 2.0;
                }

                // Công thức số hàng lỗ theo W: W100=1, W150=2, W200=3, W300=5, W400=7, W500=9...
                int nRows = Math.Max(1, (int)Math.Floor((segW - 60.0) / pitchY) + 1);
                double maxInnerSpan = Math.Max(0.0, 2.0 * innerHalfW - holeWidY - 6.0);
                while (nRows > 1 && (nRows - 1) * pitchY > maxInnerSpan + 1e-3)
                {
                    nRows--;
                }
                double spanY = (nRows - 1) * pitchY;
                double startY = -spanY / 2.0;

                for (int c = 0; c < nCols; c++)
                {
                    double cx = startX + c * pitchX;
                    for (int r = 0; r < nRows; r++)
                    {
                        double cy = startY + r * pitchY;
                        Entity holeClone = templateHole.Clone() as Entity;
                        if (holeClone == null) continue;
                        holeClone.TransformBy(Matrix3d.Displacement(new Vector3d(cx - holeCx, cy - holeCy, 0.0)));
                        holeClone.Layer = "0";
                        holeClone.Color = byBlock;
                        newBtr.AppendEntity(holeClone);
                        tr.AddNewlyCreatedDBObject(holeClone, true);
                    }
                }
            }

            // 3. Kế thừa AttributeDefinition (nếu có trong block mẫu)
            for (int a = 0; a < templateAttrs.Count; a++)
            {
                AttributeDefinition attrClone = templateAttrs[a].Clone() as AttributeDefinition;
                if (attrClone == null) continue;
                newBtr.AppendEntity(attrClone);
                tr.AddNewlyCreatedDBObject(attrClone, true);
            }

            return newBtrId;
        }

        private static void StripDynamicBlockData(Database db, ObjectId btrId)
        {
            if (db == null || btrId.IsNull || !btrId.IsValid || btrId.IsErased) return;
            try
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    StripDynamicBlockDataInTransaction(tr, btrId);
                    tr.Commit();
                }
            }
            catch { }
        }

        private static void StripDynamicBlockDataInTransaction(Transaction tr, ObjectId btrId)
        {
            if (tr == null || btrId.IsNull || !btrId.IsValid || btrId.IsErased) return;
            try
            {
                BlockTableRecord btr = tr.GetObject(btrId, OpenMode.ForRead, false) as BlockTableRecord;
                if (btr == null || btr.IsErased || btr.ExtensionDictionary.IsNull) return;
                DBDictionary extDict = tr.GetObject(btr.ExtensionDictionary, OpenMode.ForWrite, false) as DBDictionary;
                if (extDict != null && extDict.Contains("ACAD_ENHANCEDBLOCK"))
                {
                    extDict.Remove("ACAD_ENHANCEDBLOCK");
                }
            }
            catch { }
        }

        private static ObjectId EnsureSizedSupportBlockInTransaction(
            Database db,
            Transaction tr,
            ObjectId baseSupportBtrId,
            double supportLengthMm)
        {
            if (db == null || tr == null || baseSupportBtrId.IsNull) return baseSupportBtrId;

            double targetLen = Math.Max(200.0, Math.Round(supportLengthMm));
            int lenInt = (int)Math.Round(targetLen);
            string sizedName = "NTT_GIADO_" + lenInt;

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            BlockTableRecord existingToRebuild = null;
            if (bt.Has(sizedName))
            {
                ObjectId exId = bt[sizedName];
                if (exId.IsValid && !exId.IsErased)
                {
                    bool barValid = false;
                    try
                    {
                        BlockTableRecord exBtr = tr.GetObject(exId, OpenMode.ForRead) as BlockTableRecord;
                        if (exBtr != null && !exBtr.IsErased)
                        {
                            double pMinX = double.MaxValue, pMaxX = double.MinValue;
                            foreach (ObjectId eid in exBtr)
                            {
                                Entity e = tr.GetObject(eid, OpenMode.ForRead, false) as Entity;
                                if (e is Polyline || e is Line)
                                {
                                    try
                                    {
                                        Extents3d ex = e.GeometricExtents;
                                        if (ex.MinPoint.X < pMinX) pMinX = ex.MinPoint.X;
                                        if (ex.MaxPoint.X > pMaxX) pMaxX = ex.MaxPoint.X;
                                    }
                                    catch { }
                                }
                            }
                            if (pMaxX > pMinX && Math.Abs((pMaxX - pMinX) - targetLen) <= 2.0)
                                barValid = true;
                            else
                                existingToRebuild = exBtr;
                        }
                    }
                    catch { }
                    if (barValid) return exId;
                }
            }

            BlockTableRecord baseBtr = tr.GetObject(baseSupportBtrId, OpenMode.ForRead) as BlockTableRecord;
            if (baseBtr == null || baseBtr.IsErased) return baseSupportBtrId;

            double baseMinX = double.MaxValue, baseMaxX = double.MinValue;
            try
            {
                foreach (ObjectId eid in baseBtr)
                {
                    if (!eid.IsValid || eid.IsErased) continue;
                    Entity e = tr.GetObject(eid, OpenMode.ForRead) as Entity;
                    if (e == null || e is AttributeDefinition) continue;
                    try
                    {
                        Extents3d ex = e.GeometricExtents;
                        if (ex.MinPoint.X < baseMinX) baseMinX = ex.MinPoint.X;
                        if (ex.MaxPoint.X > baseMaxX) baseMaxX = ex.MaxPoint.X;
                    }
                    catch { }
                }
            }
            catch { }

            double baseLen = (baseMaxX > baseMinX + 50.0) ? (baseMaxX - baseMinX) : 300.0;
            double baseMidX = (baseMaxX > baseMinX + 50.0) ? ((baseMinX + baseMaxX) * 0.5) : 0.0;
            double sx = targetLen / baseLen;
            double rodOffset = Math.Max(60.0, targetLen * 0.5 - 50.0); // Tâm ty ren nằm giữa khoảng chừa 100mm mỗi bên

            BlockTableRecord targetBtr;
            ObjectId targetBtrId;
            if (existingToRebuild != null)
            {
                existingToRebuild.UpgradeOpen();
                List<ObjectId> staleIds = new List<ObjectId>();
                foreach (ObjectId oldEid in existingToRebuild) staleIds.Add(oldEid);
                for (int si = 0; si < staleIds.Count; si++)
                {
                    try
                    {
                        DBObject oldObj = tr.GetObject(staleIds[si], OpenMode.ForWrite, false);
                        if (oldObj != null && !oldObj.IsErased) oldObj.Erase(true);
                    }
                    catch { }
                }
                existingToRebuild.Origin = Point3d.Origin;
                targetBtr = existingToRebuild;
                targetBtrId = existingToRebuild.ObjectId;
            }
            else
            {
                bt.UpgradeOpen();
                BlockTableRecord newBtr = new BlockTableRecord();
                newBtr.Name = sizedName;
                newBtr.Origin = Point3d.Origin;
                targetBtrId = bt.Add(newBtr);
                tr.AddNewlyCreatedDBObject(newBtr, true);
                targetBtr = newBtr;
            }

            foreach (ObjectId eid in baseBtr)
            {
                if (!eid.IsValid || eid.IsErased) continue;
                Entity srcEnt = tr.GetObject(eid, OpenMode.ForRead) as Entity;
                if (srcEnt == null) continue;

                Entity clone = srcEnt.Clone() as Entity;
                if (clone == null) continue;

                try
                {
                    Polyline pl = clone as Polyline;
                    if (pl != null)
                    {
                        for (int vi = 0; vi < pl.NumberOfVertices; vi++)
                        {
                            Point2d vp = pl.GetPoint2dAt(vi);
                            pl.SetPointAt(vi, new Point2d((vp.X - baseMidX) * sx, vp.Y));
                        }
                    }
                    else if (clone is Line)
                    {
                        Line ln = (Line)clone;
                        ln.StartPoint = new Point3d((ln.StartPoint.X - baseMidX) * sx, ln.StartPoint.Y, ln.StartPoint.Z);
                        ln.EndPoint = new Point3d((ln.EndPoint.X - baseMidX) * sx, ln.EndPoint.Y, ln.EndPoint.Z);
                    }
                    else if (clone is Circle)
                    {
                        // Giữ nguyên lỗ ty treo tròn 100% (không kéo méo thành oval), tịnh tiến tâm về đúng giữa 100mm mỗi bên
                        Circle c = (Circle)clone;
                        double sgn = (c.Center.X >= baseMidX) ? 1.0 : -1.0;
                        c.Center = new Point3d(sgn * rodOffset, c.Center.Y, c.Center.Z);
                    }
                    else if (clone is Arc)
                    {
                        Arc a = (Arc)clone;
                        double sgn = (a.Center.X >= baseMidX) ? 1.0 : -1.0;
                        a.Center = new Point3d(sgn * rodOffset, a.Center.Y, a.Center.Z);
                    }
                }
                catch { }

                targetBtr.AppendEntity(clone);
                tr.AddNewlyCreatedDBObject(clone, true);
            }

            return targetBtrId;
        }

        public static void EnsureTmcRouteFittingStyleChosen(CableTrayParams p, Editor ed, bool forcePrompt = false)
        {
            if (p == null) return;
            if (!forcePrompt && p.HasExplicitFittingStyle) return;
            try
            {
                TaiAiAddin.Views.CableTrayFittingStyleDialog dlg = new TaiAiAddin.Views.CableTrayFittingStyleDialog(
                    p.Type, p.WidthMm, p.HeightMm, p.ElbowStyle, p.RiserStyle, p.JunctionStyle);
                Autodesk.AutoCAD.ApplicationServices.Application.ShowModalWindow(dlg);
                if (dlg.Result != null && dlg.Result.Confirmed)
                {
                    p.ElbowStyle = dlg.Result.ElbowStyle;
                    p.RiserStyle = dlg.Result.RiserStyle;
                    p.JunctionStyle = dlg.Result.JunctionStyle;
                    p.HasExplicitFittingStyle = dlg.Result.RememberForRoute;
                    if (ed != null)
                    {
                        ed.WriteMessage(string.Format(
                            "\n[XDATA PHỤ KIỆN TMC] Đã chốt cho toàn tuyến: Co={0} | Tê/Chữ Thập={1} | Trục đứng={2}\n",
                            p.ElbowStyle, p.JunctionStyle, p.RiserStyle));
                    }
                }
                else
                {
                    // Nhấn ESC -> giữ mặc định cho toàn tuyến, tránh bật lặp lại
                    p.HasExplicitFittingStyle = true;
                }
            }
            catch
            {
                p.HasExplicitFittingStyle = true;
            }
        }

        private static ObjectId EnsureSizedCurvedElbowBlockInTransaction(
            Database db,
            Transaction tr,
            ObjectId baseTrayTemplateId,
            CableTrayType type,
            bool is45,
            double widthMm,
            double bendRadiusMm,
            out double outFitDist,
            TmcElbowStyle elbowStyle = TmcElbowStyle.MiterBoth)
        {
            double segW = Math.Max(50.0, widthMm);
            double halfW = segW / 2.0;
            const double collar = 100.0;
            bool isCurved = (elbowStyle == TmcElbowStyle.Curved);
            double rIn = bendRadiusMm > 50.0 ? bendRadiusMm : 150.0;
            double rMid = rIn + halfW;
            double rOut = rIn + segW;
            double chamferIn = (elbowStyle == TmcElbowStyle.Square) ? 0.0 : (is45 ? 40.0 : 50.0);
            double tLen = isCurved
                ? (is45 ? (rMid * Math.Tan(Math.PI / 8.0)) : rMid)
                : (is45 ? (halfW * Math.Tan(Math.PI / 8.0) + chamferIn) : (halfW + chamferIn));
            outFitDist = tLen + collar;

            if (db == null || tr == null) return ObjectId.Null;

            bool isPerforated = (type == CableTrayType.Tray);
            bool isLadder = (type == CableTrayType.Ladder);
            string sysTag = isLadder ? "Ladder" : (isPerforated ? "Tray" : "Trunking");
            string kindTag = is45 ? "NTT_Elbow45" : "NTT_Elbow90";
            int wInt = (int)Math.Round(segW);
            string styleSuffix = isCurved
                ? ("R" + (int)Math.Round(rIn))
                : (elbowStyle == TmcElbowStyle.Square ? "Square" : (elbowStyle == TmcElbowStyle.MiterInner ? "Inner" : "Miter"));
            string sizedName = string.Format("{0}_{1}_{2}_{3}", kindTag, sysTag, wInt, styleSuffix);

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (bt.Has(sizedName))
            {
                ObjectId exId = bt[sizedName];
                if (exId.IsValid && !exId.IsErased) return exId;
            }

            // Trích xuất lỗ oval 30x15mm & AttributeDefinition mẫu từ NTT Cable tray.dwg
            Polyline templateHole = null;
            double holeCx = 0.0, holeCy = 0.0, holeLenX = 30.0, holeWidY = 15.0;
            List<AttributeDefinition> templateAttrs = new List<AttributeDefinition>();

            if (!baseTrayTemplateId.IsNull && baseTrayTemplateId.IsValid && !baseTrayTemplateId.IsErased)
            {
                BlockTableRecord baseBtr = tr.GetObject(baseTrayTemplateId, OpenMode.ForRead) as BlockTableRecord;
                if (baseBtr != null && !baseBtr.IsErased)
                {
                    foreach (ObjectId entId in baseBtr)
                    {
                        if (!entId.IsValid || entId.IsErased) continue;
                        Entity ent = tr.GetObject(entId, OpenMode.ForRead) as Entity;
                        if (ent == null) continue;

                        if (ent is AttributeDefinition)
                        {
                            templateAttrs.Add((AttributeDefinition)ent);
                        }
                        else if (isPerforated && templateHole == null && ent is Polyline)
                        {
                            try
                            {
                                Extents3d ext = ent.GeometricExtents;
                                double dx = ext.MaxPoint.X - ext.MinPoint.X;
                                double dy = ext.MaxPoint.Y - ext.MinPoint.Y;
                                if (dx >= 5.0 && dx <= 100.0 && dy >= 3.0 && dy <= 60.0)
                                {
                                    templateHole = (Polyline)ent;
                                    holeCx = (ext.MinPoint.X + ext.MaxPoint.X) / 2.0;
                                    holeCy = (ext.MinPoint.Y + ext.MaxPoint.Y) / 2.0;
                                    holeLenX = dx;
                                    holeWidY = dy;
                                }
                            }
                            catch { }
                        }
                    }
                }
            }

            bt.UpgradeOpen();
            BlockTableRecord newBtr = new BlockTableRecord();
            newBtr.Name = sizedName;
            newBtr.Origin = Point3d.Origin;
            ObjectId newBtrId = bt.Add(newBtr);
            tr.AddNewlyCreatedDBObject(newBtr, true);

            double flangeW = isLadder ? (20.0 * (segW / 300.0)) : Math.Min(20.0, segW * 0.2);
            double innerHalfW = Math.Max(5.0, halfW - flangeW);
            Color byBlock = Color.FromColorIndex(ColorMethod.ByBlock, 0);

            double u2x = is45 ? -Math.Sqrt(0.5) : 0.0;
            double u2y = is45 ? Math.Sqrt(0.5) : 1.0;
            double n2x = -u2y;
            double n2y = u2x;

            if (isCurved)
            {
                double rInF = rIn + flangeW;
                double rOutF = Math.Max(rInF + 5.0, rOut - flangeW);
                Point3d arcCenter = new Point3d(tLen, rMid, 0.0);
                double startAng = is45 ? (1.25 * Math.PI) : Math.PI;
                double endAng = 1.5 * Math.PI;

                double[] arcRadii = new double[] { rOut, rIn, rOutF, rInF };
                for (int ai = 0; ai < arcRadii.Length; ai++)
                {
                    Arc arc = new Arc(arcCenter, arcRadii[ai], startAng, endAng);
                    arc.Layer = "0";
                    arc.Color = byBlock;
                    newBtr.AppendEntity(arc);
                    tr.AddNewlyCreatedDBObject(arc, true);
                }

                List<Line> cLines = new List<Line>
                {
                    new Line(new Point3d(tLen,  halfW, 0.0), new Point3d(outFitDist,  halfW, 0.0)),
                    new Line(new Point3d(tLen,  innerHalfW, 0.0), new Point3d(outFitDist,  innerHalfW, 0.0)),
                    new Line(new Point3d(tLen, -innerHalfW, 0.0), new Point3d(outFitDist, -innerHalfW, 0.0)),
                    new Line(new Point3d(tLen, -halfW, 0.0), new Point3d(outFitDist, -halfW, 0.0))
                };
                double[] p2Offs = new double[] { halfW, innerHalfW, -innerHalfW, -halfW };
                for (int oi = 0; oi < p2Offs.Length; oi++)
                {
                    double off = p2Offs[oi];
                    cLines.Add(new Line(
                        new Point3d(u2x * tLen + n2x * off, u2y * tLen + n2y * off, 0.0),
                        new Point3d(u2x * outFitDist + n2x * off, u2y * outFitDist + n2y * off, 0.0)));
                }
                if (!isLadder)
                {
                    cLines.Add(new Line(new Point3d(outFitDist, -halfW, 0.0), new Point3d(outFitDist, halfW, 0.0)));
                    cLines.Add(new Line(
                        new Point3d(u2x * outFitDist - n2x * halfW, u2y * outFitDist - n2y * halfW, 0.0),
                        new Point3d(u2x * outFitDist + n2x * halfW, u2y * outFitDist + n2y * halfW, 0.0)));
                }
                for (int i = 0; i < cLines.Count; i++)
                {
                    cLines[i].Layer = "0";
                    cLines[i].Color = byBlock;
                    newBtr.AppendEntity(cLines[i]);
                    tr.AddNewlyCreatedDBObject(cLines[i], true);
                }

                double[] arcAngles = is45
                    ? new double[] { 247.5 * Math.PI / 180.0 }
                    : new double[] { 202.5 * Math.PI / 180.0, 225.0 * Math.PI / 180.0, 247.5 * Math.PI / 180.0 };
                double cMidC = tLen + collar * 0.5;
                if (isLadder)
                {
                    const double halfRung = 15.0;
                    for (int ai = 0; ai < arcAngles.Length; ai++)
                    {
                        double a = arcAngles[ai], ca = Math.Cos(a), sa = Math.Sin(a);
                        double tx = -sa * halfRung, ty = ca * halfRung;
                        for (int sgn = -1; sgn <= 1; sgn += 2)
                        {
                            Line rl = new Line(
                                new Point3d(arcCenter.X + rInF * ca + sgn * tx, arcCenter.Y + rInF * sa + sgn * ty, 0.0),
                                new Point3d(arcCenter.X + rOutF * ca + sgn * tx, arcCenter.Y + rOutF * sa + sgn * ty, 0.0));
                            rl.Layer = "0"; rl.Color = byBlock;
                            newBtr.AppendEntity(rl); tr.AddNewlyCreatedDBObject(rl, true);
                        }
                    }
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                    {
                        Line rc1 = new Line(new Point3d(cMidC + sgn * halfRung, -innerHalfW, 0.0), new Point3d(cMidC + sgn * halfRung, innerHalfW, 0.0));
                        rc1.Layer = "0"; rc1.Color = byBlock;
                        newBtr.AppendEntity(rc1); tr.AddNewlyCreatedDBObject(rc1, true);
                        double sp = cMidC + sgn * halfRung;
                        Line rc2 = new Line(new Point3d(u2x * sp - n2x * innerHalfW, u2y * sp - n2y * innerHalfW, 0.0), new Point3d(u2x * sp + n2x * innerHalfW, u2y * sp + n2y * innerHalfW, 0.0));
                        rc2.Layer = "0"; rc2.Color = byBlock;
                        newBtr.AppendEntity(rc2); tr.AddNewlyCreatedDBObject(rc2, true);
                    }
                }
                else if (isPerforated && templateHole != null)
                {
                    const double pitchY = 50.0;
                    int nRows = Math.Max(1, (int)Math.Floor((segW - 60.0) / pitchY) + 1);
                    double maxInnerSpan = Math.Max(0.0, 2.0 * innerHalfW - holeWidY - 6.0);
                    while (nRows > 1 && (nRows - 1) * pitchY > maxInnerSpan + 1e-3) nRows--;
                    double spanY = (nRows - 1) * pitchY;
                    double p2Ang = Math.Atan2(u2y, u2x);
                    for (int ai = 0; ai < arcAngles.Length; ai++)
                    {
                        double a = arcAngles[ai], ca = Math.Cos(a), sa = Math.Sin(a);
                        double tRot = a + Math.PI / 2.0;
                        for (int r = 0; r < nRows; r++)
                        {
                            double rr = rMid - spanY / 2.0 + r * pitchY;
                            Entity hc = templateHole.Clone() as Entity;
                            if (hc == null) continue;
                            hc.TransformBy(Matrix3d.Displacement(new Vector3d(-holeCx, -holeCy, 0.0)));
                            hc.TransformBy(Matrix3d.Rotation(tRot, Vector3d.ZAxis, Point3d.Origin));
                            hc.TransformBy(Matrix3d.Displacement(new Vector3d(arcCenter.X + rr * ca, arcCenter.Y + rr * sa, 0.0)));
                            hc.Layer = "0"; hc.Color = byBlock;
                            newBtr.AppendEntity(hc); tr.AddNewlyCreatedDBObject(hc, true);
                        }
                    }
                    for (int r = 0; r < nRows; r++)
                    {
                        double off = -spanY / 2.0 + r * pitchY;
                        Entity h1 = templateHole.Clone() as Entity;
                        if (h1 != null)
                        {
                            h1.TransformBy(Matrix3d.Displacement(new Vector3d(cMidC - holeCx, off - holeCy, 0.0)));
                            h1.Layer = "0"; h1.Color = byBlock;
                            newBtr.AppendEntity(h1); tr.AddNewlyCreatedDBObject(h1, true);
                        }
                        Entity h2 = templateHole.Clone() as Entity;
                        if (h2 != null)
                        {
                            h2.TransformBy(Matrix3d.Displacement(new Vector3d(-holeCx, -holeCy, 0.0)));
                            h2.TransformBy(Matrix3d.Rotation(p2Ang, Vector3d.ZAxis, Point3d.Origin));
                            h2.TransformBy(Matrix3d.Displacement(new Vector3d(u2x * cMidC + n2x * off, u2y * cMidC + n2y * off, 0.0)));
                            h2.Layer = "0"; h2.Color = byBlock;
                            newBtr.AppendEntity(h2); tr.AddNewlyCreatedDBObject(h2, true);
                        }
                    }
                }
                for (int a = 0; a < templateAttrs.Count; a++)
                {
                    AttributeDefinition ac = templateAttrs[a].Clone() as AttributeDefinition;
                    if (ac == null) continue;
                    newBtr.AppendEntity(ac); tr.AddNewlyCreatedDBObject(ac, true);
                }
                return newBtrId;
            }

            // 1. Đa giác góc thẳng theo kiểu đã chọn (MiterBoth / MiterInner / Square) + 2 cổ thẳng 100mm
            Point2d[] pts;
            int port2EdgeIdx;
            if (!is45)
            {
                if (elbowStyle == TmcElbowStyle.Square)
                {
                    pts = new Point2d[]
                    {
                        new Point2d(outFitDist, -halfW),
                        new Point2d(outFitDist,  halfW),
                        new Point2d(halfW, halfW),
                        new Point2d(halfW, outFitDist),
                        new Point2d(-halfW, outFitDist),
                        new Point2d(-halfW, -halfW)
                    };
                    port2EdgeIdx = 3;
                }
                else if (elbowStyle == TmcElbowStyle.MiterInner)
                {
                    pts = new Point2d[]
                    {
                        new Point2d(outFitDist, -halfW),
                        new Point2d(outFitDist,  halfW),
                        new Point2d(halfW + chamferIn, halfW),
                        new Point2d(halfW, halfW + chamferIn),
                        new Point2d(halfW, outFitDist),
                        new Point2d(-halfW, outFitDist),
                        new Point2d(-halfW, -halfW)
                    };
                    port2EdgeIdx = 4;
                }
                else
                {
                    pts = new Point2d[]
                    {
                        new Point2d(outFitDist, -halfW),
                        new Point2d(outFitDist,  halfW),
                        new Point2d(halfW + chamferIn, halfW),
                        new Point2d(halfW, halfW + chamferIn),
                        new Point2d(halfW, outFitDist),
                        new Point2d(-halfW, outFitDist),
                        new Point2d(-halfW, 0.0),
                        new Point2d(0.0, -halfW)
                    };
                    port2EdgeIdx = 4;
                }
            }
            else
            {
                double outerCornerX = -halfW * Math.Tan(Math.PI / 8.0);
                if (elbowStyle == TmcElbowStyle.Square)
                {
                    pts = new Point2d[]
                    {
                        new Point2d(outFitDist, -halfW),
                        new Point2d(outFitDist,  halfW),
                        new Point2d(tLen, halfW),
                        new Point2d(u2x * outFitDist - n2x * halfW, u2y * outFitDist - n2y * halfW),
                        new Point2d(u2x * outFitDist + n2x * halfW, u2y * outFitDist + n2y * halfW),
                        new Point2d(outerCornerX, -halfW)
                    };
                    port2EdgeIdx = 3;
                }
                else if (elbowStyle == TmcElbowStyle.MiterInner)
                {
                    pts = new Point2d[]
                    {
                        new Point2d(outFitDist, -halfW),
                        new Point2d(outFitDist,  halfW),
                        new Point2d(tLen, halfW),
                        new Point2d(u2x * tLen - n2x * halfW, u2y * tLen - n2y * halfW),
                        new Point2d(u2x * outFitDist - n2x * halfW, u2y * outFitDist - n2y * halfW),
                        new Point2d(u2x * outFitDist + n2x * halfW, u2y * outFitDist + n2y * halfW),
                        new Point2d(outerCornerX, -halfW)
                    };
                    port2EdgeIdx = 4;
                }
                else
                {
                    pts = new Point2d[]
                    {
                        new Point2d(outFitDist, -halfW),
                        new Point2d(outFitDist,  halfW),
                        new Point2d(tLen, halfW),
                        new Point2d(u2x * tLen - n2x * halfW, u2y * tLen - n2y * halfW),
                        new Point2d(u2x * outFitDist - n2x * halfW, u2y * outFitDist - n2y * halfW),
                        new Point2d(u2x * outFitDist + n2x * halfW, u2y * outFitDist + n2y * halfW),
                        new Point2d(n2x * halfW, n2y * halfW),
                        new Point2d(0.0, -halfW)
                    };
                    port2EdgeIdx = 4;
                }
            }

            // Vẽ các cạnh biên ngoài (Thang Điện bỏ mở 2 miệng nối cạnh 0 và port2EdgeIdx)
            for (int i = 0; i < pts.Length; i++)
            {
                if (isLadder && (i == 0 || i == port2EdgeIdx)) continue;
                Point2d a = pts[i];
                Point2d b = pts[(i + 1) % pts.Length];
                Line ln = new Line(new Point3d(a.X, a.Y, 0.0), new Point3d(b.X, b.Y, 0.0));
                ln.Layer = "0";
                ln.Color = byBlock;
                newBtr.AppendEntity(ln);
                tr.AddNewlyCreatedDBObject(ln, true);
            }

            // 2. Nẹp thành trong dọc 2 bên tường (offset vào trong flangeW)
            List<int> side1Edges = new List<int>();
            for (int e = 1; e < port2EdgeIdx; e++) side1Edges.Add(e);
            List<int> side2Edges = new List<int>();
            for (int e = port2EdgeIdx + 1; e < pts.Length; e++) side2Edges.Add(e);
            int[][] sideGroups = new int[][] { side1Edges.ToArray(), side2Edges.ToArray() };
            for (int sg = 0; sg < sideGroups.Length; sg++)
            {
                int[] edges = sideGroups[sg];
                Point2d[] sA = new Point2d[edges.Length];
                Point2d[] sB = new Point2d[edges.Length];
                for (int k = 0; k < edges.Length; k++)
                {
                    Point2d p0 = pts[edges[k]];
                    Point2d p1 = pts[(edges[k] + 1) % pts.Length];
                    double tx = p1.X - p0.X;
                    double ty = p1.Y - p0.Y;
                    double len = Math.Sqrt(tx * tx + ty * ty);
                    if (len < 1e-6) len = 1.0;
                    double nx = -ty / len;
                    double ny = tx / len;
                    sA[k] = new Point2d(p0.X + nx * flangeW, p0.Y + ny * flangeW);
                    sB[k] = new Point2d(p1.X + nx * flangeW, p1.Y + ny * flangeW);
                }

                List<Point2d> chain = new List<Point2d> { sA[0] };
                for (int k = 0; k < edges.Length - 1; k++)
                {
                    double dax = sB[k].X - sA[k].X;
                    double day = sB[k].Y - sA[k].Y;
                    double dbx = sB[k + 1].X - sA[k + 1].X;
                    double dby = sB[k + 1].Y - sA[k + 1].Y;
                    double det = dax * dby - day * dbx;
                    if (Math.Abs(det) > 1e-6)
                    {
                        double t = ((sA[k + 1].X - sA[k].X) * dby - (sA[k + 1].Y - sA[k].Y) * dbx) / det;
                        chain.Add(new Point2d(sA[k].X + t * dax, sA[k].Y + t * day));
                    }
                    else
                    {
                        chain.Add(sB[k]);
                    }
                }
                chain.Add(sB[edges.Length - 1]);

                for (int k = 0; k < chain.Count - 1; k++)
                {
                    Line fln = new Line(new Point3d(chain[k].X, chain[k].Y, 0.0), new Point3d(chain[k + 1].X, chain[k + 1].Y, 0.0));
                    fln.Layer = "0";
                    fln.Color = byBlock;
                    newBtr.AppendEntity(fln);
                    tr.AddNewlyCreatedDBObject(fln, true);
                }
            }

            // 3. Nan thang (Ladder) hoặc Lỗ đột bầu dục (Tray)
            double cMid = outFitDist - collar * 0.5;
            if (isLadder)
            {
                const double halfRung = 15.0;
                for (int sgn = -1; sgn <= 1; sgn += 2)
                {
                    Line rCol1 = new Line(new Point3d(cMid + sgn * halfRung, -innerHalfW, 0.0), new Point3d(cMid + sgn * halfRung, innerHalfW, 0.0));
                    rCol1.Layer = "0";
                    rCol1.Color = byBlock;
                    newBtr.AppendEntity(rCol1);
                    tr.AddNewlyCreatedDBObject(rCol1, true);

                    double sPos = cMid + sgn * halfRung;
                    Line rCol2 = new Line(
                        new Point3d(u2x * sPos - n2x * innerHalfW, u2y * sPos - n2y * innerHalfW, 0.0),
                        new Point3d(u2x * sPos + n2x * innerHalfW, u2y * sPos + n2y * innerHalfW, 0.0));
                    rCol2.Layer = "0";
                    rCol2.Color = byBlock;
                    newBtr.AppendEntity(rCol2);
                    tr.AddNewlyCreatedDBObject(rCol2, true);

                    if (!is45)
                    {
                        // Nan chéo 45° nối từ vát ngoài đến vát trong
                        double dMidIn = halfW + chamferIn * 0.5 - flangeW * Math.Sqrt(0.5);
                        double dMidOut = -(halfW * 0.5) + flangeW * Math.Sqrt(0.5);
                        double nx = -Math.Sqrt(0.5) * (sgn * halfRung);
                        double ny = Math.Sqrt(0.5) * (sgn * halfRung);
                        Line rDiag = new Line(
                            new Point3d(dMidOut + nx, dMidOut + ny, 0.0),
                            new Point3d(dMidIn + nx, dMidIn + ny, 0.0));
                        rDiag.Layer = "0";
                        rDiag.Color = byBlock;
                        newBtr.AppendEntity(rDiag);
                        tr.AddNewlyCreatedDBObject(rDiag, true);
                    }
                }
            }
            else if (isPerforated && templateHole != null)
            {
                const double pitchY = 50.0;
                int nRows = Math.Max(1, (int)Math.Floor((segW - 60.0) / pitchY) + 1);
                double maxInnerSpan = Math.Max(0.0, 2.0 * innerHalfW - holeWidY - 6.0);
                while (nRows > 1 && (nRows - 1) * pitchY > maxInnerSpan + 1e-3) nRows--;
                double spanY = (nRows - 1) * pitchY;
                double p2Ang = Math.Atan2(u2y, u2x);

                for (int r = 0; r < nRows; r++)
                {
                    double off = -spanY / 2.0 + r * pitchY;

                    Entity h1 = templateHole.Clone() as Entity;
                    if (h1 != null)
                    {
                        h1.TransformBy(Matrix3d.Displacement(new Vector3d(cMid - holeCx, off - holeCy, 0.0)));
                        h1.Layer = "0";
                        h1.Color = byBlock;
                        newBtr.AppendEntity(h1);
                        tr.AddNewlyCreatedDBObject(h1, true);
                    }

                    Entity h2 = templateHole.Clone() as Entity;
                    if (h2 != null)
                    {
                        h2.TransformBy(Matrix3d.Displacement(new Vector3d(-holeCx, -holeCy, 0.0)));
                        h2.TransformBy(Matrix3d.Rotation(p2Ang, Vector3d.ZAxis, Point3d.Origin));
                        h2.TransformBy(Matrix3d.Displacement(new Vector3d(u2x * cMid + n2x * off, u2y * cMid + n2y * off, 0.0)));
                        h2.Layer = "0";
                        h2.Color = byBlock;
                        newBtr.AppendEntity(h2);
                        tr.AddNewlyCreatedDBObject(h2, true);
                    }

                    if (!is45)
                    {
                        Entity hDiag = templateHole.Clone() as Entity;
                        if (hDiag != null)
                        {
                            double dx = 20.0 + off * 0.65;
                            double dy = 20.0 - off * 0.65;
                            hDiag.TransformBy(Matrix3d.Displacement(new Vector3d(-holeCx, -holeCy, 0.0)));
                            hDiag.TransformBy(Matrix3d.Rotation(Math.PI / 4.0, Vector3d.ZAxis, Point3d.Origin));
                            hDiag.TransformBy(Matrix3d.Displacement(new Vector3d(dx, dy, 0.0)));
                            hDiag.Layer = "0";
                            hDiag.Color = byBlock;
                            newBtr.AppendEntity(hDiag);
                            tr.AddNewlyCreatedDBObject(hDiag, true);
                        }
                    }
                }
            }

            // 4. Kế thừa AttributeDefinition
            for (int a = 0; a < templateAttrs.Count; a++)
            {
                AttributeDefinition attrClone = templateAttrs[a].Clone() as AttributeDefinition;
                if (attrClone == null) continue;
                newBtr.AppendEntity(attrClone);
                tr.AddNewlyCreatedDBObject(attrClone, true);
            }

            return newBtrId;
        }

        /// <summary>
        /// Chèn một đoạn Thang/Máng Cáp dưới dạng BlockReference (Dynamic Block Reference)
        /// Kèm rải Block giá treo NTT-GIADO vuông góc nhô ra 100mm mỗi đầu và nét tim định tâm
        /// </summary>
        public static void DrawSingleSegmentBlock(BlockTableRecord btr, Transaction tr,
            Point3d startPt, Point3d endPt, CableTrayParams p,
            ObjectId segmentBlockId, double baseLength, double baseWidth,
            ObjectId supportBlockId, ref int supportCount,
            List<ObjectId> outCreatedIds = null)
        {
            double dist = startPt.DistanceTo(endPt);
            if (dist < 5.0) return;

            Vector3d dir = (endPt - startPt).GetNormal();
            Vector3d normal = new Vector3d(-dir.Y, dir.X, 0);
            double rot = Math.Atan2(dir.Y, dir.X);
            double halfW = Math.Max(50.0, p.WidthMm / 2.0);

            // 1. CHÈN BLOCK THÂN MÁNG/THANG/KHAY (BLOCK REFERENCE CHÍNH - Scale 1:1 tự nhân lỗ/bậc thang chuẩn)
            if (!segmentBlockId.IsNull)
            {
                ObjectId actualSegBlockId = EnsureSizedSegmentBlockInTransaction(btr.Database, tr, segmentBlockId, p.Type, dist, p.WidthMm);

                BlockReference bref = new BlockReference(startPt, actualSegBlockId);
                bref.Layer = LayerElecTmc;
                bref.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                bref.Rotation = rot;
                bref.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);

                btr.AppendEntity(bref);
                tr.AddNewlyCreatedDBObject(bref, true);

                if (outCreatedIds != null) outCreatedIds.Add(bref.ObjectId);

                AttachAttributesToBlockReference(bref, actualSegBlockId, tr, p, dist);
                StampTmcXData(btr.Database, tr, bref, p);
            }

            // 2. Đường tim định tâm đã được nhúng trực tiếp vào trong Block thân máng (LayerElecTmcCenterline)
            //    để khi Xóa / Move / Copy đoạn máng thì đường tim tự động mất/đi theo 100%!

            // 3. RẢI GIÁ ĐỠ TREO TRẦN UNISTRUT (NTT-GIADO.dwg) DẠNG BLOCK TĨNH SCALE (1,1,1) VUÔNG GÓC VÀ NHÔ RA MỖI BÊN 100MM
            if (p.InsertSupports && !supportBlockId.IsNull && dist >= 250.0)
            {
                // Chiều dài giá đỡ = W + 100mm + 100mm = W + 200mm.
                double supportLength = p.WidthMm + 200.0;
                ObjectId sizedSupportId = EnsureSizedSupportBlockInTransaction(btr.Database, tr, supportBlockId, supportLength);
                double rotSup = rot + Math.PI / 2.0; // Vuông góc 90 độ với tim máng

                double supportStepMm = Math.Max(1.0, p.SupportSpacingM) * 1000.0;
                double supPos = Math.Min(300.0, dist / 2.0);

                while (supPos <= dist)
                {
                    Point3d supPt = startPt + dir * supPos;
                    BlockReference brefSup = new BlockReference(supPt, sizedSupportId);
                    brefSup.Layer = LayerElecTmcSupport;
                    brefSup.Color = Color.FromColorIndex(ColorMethod.ByAci, 8);
                    brefSup.Rotation = rotSup;
                    brefSup.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);

                    btr.AppendEntity(brefSup);
                    tr.AddNewlyCreatedDBObject(brefSup, true);
                    if (outCreatedIds != null) outCreatedIds.Add(brefSup.ObjectId);

                    AttachAttributesToBlockReference(brefSup, sizedSupportId, tr, p, supportLength);
                    supportCount++;

                    supPos += supportStepMm;
                }
            }

            // 4. GHI CHÚ MTEXT KÍCH THƯỚC WxH & CAO ĐỘ LẮP ĐẶT (Neo BottomCenter — đáy chữ luôn cách mép máng đúng 50mm ở mọi cỡ chữ)
            if (p.AddAnnotations && dist > 400.0)
            {
                double txtH = p.TextHeightMm > 0.5 ? p.TextHeightMm : 200.0;
                double angle = rot;
                if (angle > Math.PI / 2.0) angle -= Math.PI;
                else if (angle < -Math.PI / 2.0) angle += Math.PI;
                Vector3d textUpDir = new Vector3d(-Math.Sin(angle), Math.Cos(angle), 0.0);
                Point3d midPt = startPt + dir * (dist / 2.0) + textUpDir * (halfW + 50.0);

                MText mtext = new MText();
                mtext.Location = midPt;
                mtext.TextHeight = txtH;
                mtext.Layer = LayerElecTmcText;
                mtext.Color = Color.FromColorIndex(ColorMethod.ByAci, 7);
                mtext.Attachment = AttachmentPoint.BottomCenter;
                mtext.Rotation = angle;

                string typePrefix = p.Type == CableTrayType.Ladder ? "THANG CÁP" : (p.Type == CableTrayType.Tray ? "KHAY CÁP" : "MÁNG CÁP");
                string matPart = !string.IsNullOrEmpty(p.MaterialShortLabel) ? (" - " + p.MaterialShortLabel) : "";
                string elevPart = !string.IsNullOrEmpty(p.ElevationText) ? (" - EL " + p.ElevationText.Trim()) : "";
                mtext.Contents = string.Format("{0} {1:F0}x{2:F0}{3}{4} (L={5:F2}m)", typePrefix, p.WidthMm, p.HeightMm, matPart, elevPart, dist / 1000.0);
                btr.AppendEntity(mtext);
                tr.AddNewlyCreatedDBObject(mtext, true);
                StampTmcXData(btr.Database, tr, mtext, p);
                if (outCreatedIds != null) outCreatedIds.Add(mtext.ObjectId);
            }
        }



        /// <summary>
        /// ĐỘNG CƠ ĐỊNH TUYẾN THANG MÁNG CÁP THEO DANH SÁCH TỌA ĐỘ TIM (CENTERLINE PATH)
        /// Tự động chèn Co 90°, Co 45° chuẩn kích thước (W=300 ra đúng phụ kiện 300mm),
        /// chèn Block Thân Máng Động và rải Giá Đỡ Unistrut 1.5m
        /// </summary>
        public static CableTrayRouteResult RouteCableTrayAlongPoints(Document doc, List<Point3d> pts, CableTrayParams p)
        {
            return RouteCableTrayAlongPointsInternal(doc, pts, p, null, null, true);
        }

        /// <summary>
        /// Vẽ tuyến Thang Máng Cáp 3D từ chuỗi điểm (X, Y, Z mm) gửi trực tiếp từ BIM 3D MEP STUDIO:
        /// - Tự tách thành các đoạn phẳng theo từng cao độ Z -> gọi RouteCableTrayAlongPoints (100% Block DWG thư viện + Co 90°/45° + Tê tự động).
        /// - Tại mỗi bước nhảy cao độ Z1 != Z2 -> tự động chèn Block Co lên/xuống Riser + XData RISER|Z1|Z2.
        /// </summary>
        public static bool RouteCableTray3DFromStudio(Document doc, List<Point3d> pts3d, CableTrayParams baseParams, out int totalCreated, out string message, double vRotDeg = 0.0, double rollDeg = 0.0)
        {
            totalCreated = 0;
            message = "";
            if (doc == null || pts3d == null || pts3d.Count < 2 || baseParams == null)
            {
                message = "Thiếu điểm vẽ hoặc chưa mở bản vẽ AutoCAD.";
                return false;
            }
            // Quy chuẩn kỹ thuật TMC: Chiều cao H luôn luôn <= Bề rộng W
            if (baseParams.HeightMm > baseParams.WidthMm) baseParams.HeightMm = baseParams.WidthMm;
            List<ObjectId> allHorizIds = new List<ObjectId>();
            double normRollInit = ((rollDeg % 360.0) + 360.0) % 360.0;
            bool isWallRolled = (Math.Abs(normRollInit - 90.0) < 1.0 || Math.Abs(normRollInit - 270.0) < 1.0);
            if (isWallRolled)
            {
                // Tự động tắt ty treo trần khi vẽ máng ngang lật đứng áp tường (90° / 270°)
                baseParams.InsertSupports = false;
            }

            try
            {
                int startIdx = 1;
                double curZ = pts3d[0].Z;
                List<Point3d> runPts = new List<Point3d>();
                Point3d p0 = new Point3d(pts3d[0].X, pts3d[0].Y, 0.0);
                double radInit = vRotDeg * Math.PI / 180.0;
                Vector3d lastDir = new Vector3d(Math.Cos(radInit), Math.Sin(radInit), 0.0);

                // Kiểm tra đoạn đầu tiên có phải là kéo đứng (|ΔZ| >= 50mm, ΔXY < 80mm) hay không
                Point3d p1_2d = new Point3d(pts3d[1].X, pts3d[1].Y, 0.0);
                bool firstSegIsVertical = Math.Abs(pts3d[1].Z - curZ) >= 50.0 && p0.DistanceTo(p1_2d) < 80.0;

                // Nếu đang vẽ máng ngang lật đứng áp tường (90°/270°) xuất phát từ thân Trục đứng -> tự sinh Tê Đứng / Co Vuông áp tường!
                bool handledByWallFit = false;
                if (isWallRolled && !firstSegIsVertical)
                {
                    Point3d shCenter; Vector3d shFwd; double shW, shH, shZLow, shZHigh; CableTrayParams shParams;
                    if (TryDetectVerticalShaftAtPoint(doc.Database, p0, curZ, out shCenter, out shFwd, out shW, out shH, out shZLow, out shZHigh, out shParams))
                    {
                        Vector3d rawDir = new Vector3d(pts3d[1].X - shCenter.X, pts3d[1].Y - shCenter.Y, 0.0);
                        if (rawDir.Length > 10.0)
                        {
                            Vector3d shRight = new Vector3d(-shFwd.Y, shFwd.X, 0.0).GetNormal();
                            double dSide = rawDir.DotProduct(shRight);
                            Vector3d brDir = (Math.Abs(dSide) > 1e-3 ? (dSide >= 0.0 ? shRight : -shRight) : rawDir.GetNormal());
                            bool isMidShaft = (curZ > shZLow + 150.0 && curZ < shZHigh - 150.0);
                            bool elbowUp = (curZ < (shZLow + shZHigh) * 0.5);
                            double chamfer = isMidShaft
                                ? (baseParams.RiserStyle == TmcRiserStyle.Square90 ? 0.0 : (baseParams.RiserStyle == TmcRiserStyle.Curved ? 150.0 : 100.0))
                                : 0.0;
                            double branchOut = shW * 0.5 + chamfer + 100.0;
                            CableTrayParams wfP = CloneTrayParams(baseParams, curZ);
                            ObjectId wfId = InsertWallFittingAtShaft(doc, shCenter, shFwd, brDir, shW, baseParams.WidthMm, Math.Max(baseParams.HeightMm, shH), curZ, isMidShaft, elbowUp, wfP);
                            if (!wfId.IsNull)
                            {
                                totalCreated++;
                                p0 = shCenter + brDir * branchOut;
                                lastDir = brDir;
                                handledByWallFit = true;
                                // Căn thẳng hàng Điểm 2 (và các điểm tiếp theo cùng trục) lên đúng tim shCenter + brDir * t để tuyến thẳng tắp 0.00°!
                                double perpShiftX = shCenter.X - pts3d[0].X;
                                double perpShiftY = shCenter.Y - pts3d[0].Y;
                                Vector3d perpShift = new Vector3d(perpShiftX, perpShiftY, 0.0);
                                Vector3d latShift = perpShift - brDir * perpShift.DotProduct(brDir);
                                for (int k = 1; k < pts3d.Count; k++)
                                {
                                    pts3d[k] = new Point3d(pts3d[k].X + latShift.X, pts3d[k].Y + latShift.Y, pts3d[k].Z);
                                }
                            }
                        }
                    }
                }

                // Nếu đang vẽ máng ngang phẳng (0°/180°) xuất phát từ thân Trục đứng -> tự sinh Kiểu 4: Tê Đứng Mổ Ngang Ra Trần (NTT_RiserHorizTee)!
                if (!handledByWallFit && !isWallRolled && !firstSegIsVertical)
                {
                    Point3d shCenter; Vector3d shFwd; double shW, shH, shZLow, shZHigh; CableTrayParams shParams;
                    if (TryDetectVerticalShaftAtPoint(doc.Database, p0, curZ, out shCenter, out shFwd, out shW, out shH, out shZLow, out shZHigh, out shParams))
                    {
                        if (curZ > shZLow + 120.0 && curZ < shZHigh - 120.0)
                        {
                            Vector3d rawDir = new Vector3d(pts3d[1].X - shCenter.X, pts3d[1].Y - shCenter.Y, 0.0);
                            if (rawDir.Length > 20.0)
                            {
                                double dFwd = rawDir.DotProduct(shFwd);
                                Vector3d brDir = (Math.Abs(dFwd) > 10.0) ? (dFwd >= 0.0 ? shFwd : -shFwd) : rawDir.GetNormal();
                                double fitH = Math.Max(40.0, Math.Max(baseParams.HeightMm, shH));
                                double branchOut = fitH * 0.5 + 100.0;
                                CableTrayParams rhP = CloneTrayParams(baseParams, curZ);
                                ObjectId rhId = InsertRiserHorizOrCrossAtShaft(doc, shCenter, shFwd, brDir, shW, baseParams.WidthMm, fitH, curZ, false, rhP);
                                if (!rhId.IsNull)
                                {
                                    totalCreated++;
                                    p0 = shCenter + brDir * branchOut;
                                    lastDir = brDir;
                                    handledByWallFit = true;
                                    Vector3d perpShift = new Vector3d(shCenter.X - pts3d[0].X, shCenter.Y - pts3d[0].Y, 0.0);
                                    Vector3d latShift = perpShift - brDir * perpShift.DotProduct(brDir);
                                    for (int k = 1; k < pts3d.Count; k++)
                                        pts3d[k] = new Point3d(pts3d[k].X + latShift.X, pts3d[k].Y + latShift.Y, pts3d[k].Z);
                                }
                            }
                        }
                    }
                }

                // Tự động phát hiện nếu điểm xuất phát nằm trên thân 1 TMC có sẵn CÙNG CAO ĐỘ (±180mm):
                // - Tránh tuyệt đối việc vẽ máng ngang ở EL thấp (+0.85m) bị bắt nhầm máng trên trần (+3.20m) cùng tọa độ XY!
                CableTrayParams initP = CloneTrayParams(baseParams, curZ);
                DetectedMainTrayHit startTeeHit = handledByWallFit ? null : TryDetectMainTrayAtPoint(doc.Database, p0, initP, null, curZ, 180.0);
                if (startTeeHit != null)
                {
                    double mainZMm;
                    if (startTeeHit.MainParams != null && !string.IsNullOrEmpty(startTeeHit.MainParams.ElevationText) &&
                        TryParseElevationMm(startTeeHit.MainParams.ElevationText, out mainZMm))
                    {
                        if (Math.Abs(mainZMm - curZ) <= 180.0)
                        {
                            curZ = mainZMm;
                            initP.ElevationText = FormatElevMeters(curZ);
                        }
                        else
                        {
                            startTeeHit = null;
                        }
                    }
                }
                if (startTeeHit != null)
                {

                    if (firstSegIsVertical)
                    {
                        double distToStart = startTeeHit.ProjectedAlong;
                        double distToEnd = startTeeHit.MainLength - startTeeHit.ProjectedAlong;
                        double endTol = Math.Max(260.0, startTeeHit.MainWidth * 0.65 + 150.0);

                        if (distToStart <= endTol || distToEnd <= endTol)
                        {
                            // Điểm bắt đầu nằm ở ĐẦU MÚT máng ngang -> chèn CO ĐỨNG LÊN/XUỐNG (NTT_RISER_UP/DOWN) khít 0.00mm, KHÔNG mổ đáy!
                            bool nearEnd = (distToEnd <= distToStart);
                            Point3d portPt = nearEnd ? startTeeHit.MainEnd : startTeeHit.MainStart;
                            Vector3d outDir = nearEnd ? startTeeHit.MainDir : -startTeeHit.MainDir;
                            bool isUpEnd = (pts3d[1].Z > curZ);
                            CableTrayParams rEndP = CloneTrayParams(startTeeHit.MainParams ?? initP, curZ);
                            rEndP.AddAnnotations = false;
                            double actualPortX;
                            ObjectId rId = InsertTmcRiserAtPoint(doc, portPt, outDir, rEndP, isUpEnd, curZ, pts3d[1].Z, out actualPortX);
                            if (!rId.IsNull) totalCreated++;
                            double rH = Math.Max(40.0, rEndP.HeightMm);
                            curZ = pts3d[1].Z;
                            p0 = portPt + outDir * (actualPortX - rH * 0.5);
                            lastDir = outDir;
                            startIdx = 2;
                        }
                        else
                        {
                            // Điểm bắt đầu nằm GIỮA thân máng ngang -> chèn Tê Mổ Đáy / Mổ Đỉnh!
                            CableTrayParams vTeeP = CloneTrayParams(startTeeHit.MainParams ?? initP, curZ);
                            vTeeP.AddAnnotations = false;
                            // Kiểu 5B — Mổ Đáy Lệch Mép (Eccentric Bottom Drop): nếu nhánh nhỏ hơn máng chính và click lệch về sát 1 mép -> căn phẳng 0.00mm với mép!
                            Point3d vTeeCenter = startTeeHit.TeeCenter;
                            if (baseParams.WidthMm < startTeeHit.MainWidth - 15.0)
                            {
                                double dPerpClick = (p0 - startTeeHit.TeeCenter).DotProduct(startTeeHit.MainNormal);
                                if (Math.Abs(dPerpClick) > startTeeHit.MainWidth * 0.15)
                                {
                                    double eccOff = (dPerpClick >= 0.0 ? 1.0 : -1.0) * (startTeeHit.MainWidth - baseParams.WidthMm) * 0.5;
                                    vTeeCenter = startTeeHit.TeeCenter + startTeeHit.MainNormal * eccOff;
                                    vTeeP.WidthMm = baseParams.WidthMm;
                                }
                            }
                            ObjectId vTeeId = InsertTmcVerticalTeeAtPoint(doc, vTeeCenter, startTeeHit.MainDir, vTeeP, curZ, pts3d[1].Z, startTeeHit);
                            if (!vTeeId.IsNull) totalCreated++;
                            curZ = pts3d[1].Z;
                            p0 = vTeeCenter;
                            lastDir = startTeeHit.MainDir;
                            startIdx = 2; // Đã xử lý bước nhảy đứng pts3d[0] -> pts3d[1]
                        }
                    }
                    else
                    {
                        Vector3d firstVec = new Vector3d(pts3d[1].X - p0.X, pts3d[1].Y - p0.Y, 0.0);
                        Vector3d mainLeft = new Vector3d(-startTeeHit.MainDir.Y, startTeeHit.MainDir.X, 0.0);
                        double sideDot = firstVec.DotProduct(mainLeft);
                        Vector3d branchDir = (sideDot >= 0.0 ? mainLeft : -mainLeft).GetNormal();

                        Point3d branchMouthPt;
                        double actualTeeBranchW;
                        if (InsertBranchTeeAndSplitMainRun(doc, startTeeHit, branchDir, initP, out branchMouthPt, out actualTeeBranchW))
                        {
                            totalCreated++;
                            p0 = branchMouthPt;
                            lastDir = branchDir;
                        }
                    }
                }

                runPts.Add(p0);

                for (int i = startIdx; i < pts3d.Count; i++)
                {
                    Point3d pt = pts3d[i];
                    Point3d pt2d = new Point3d(pt.X, pt.Y, 0.0);

                    if (Math.Abs(pt.Z - curZ) >= 50.0)
                    {
                        bool isUp = (pt.Z > curZ);
                        if (isWallRolled)
                        {
                            // Máng đang lật áp tường (90°/270°): Dùng Co Vuông áp tường (NTT_WallElbow90) + Trục đứng áp tường (NTT_WallShaft) thay vì Co Riser nằm phẳng!
                            Point3d shaftPt = runPts[runPts.Count - 1];
                            double elbowArm = baseParams.WidthMm * 0.5 + 100.0;
                            if (runPts.Count >= 2)
                            {
                                Point3d pPrev = runPts[runPts.Count - 2];
                                Vector3d v = shaftPt - pPrev;
                                if (v.Length > 1e-3) lastDir = v.GetNormal();
                                if (v.Length > elbowArm + 25.0)
                                    runPts[runPts.Count - 1] = shaftPt - lastDir * elbowArm;

                                CableTrayParams runP = CloneTrayParams(baseParams, curZ);
                                // Máng áp tường (90°/270°): hình chiếu mặt bằng 2D CAD nhìn thấy bên hông rộng H (không có lỗ đột)
                                runP.WidthMm = baseParams.HeightMm;
                                if (runP.Type == CableTrayType.Tray) runP.Type = CableTrayType.Trunking;
                                List<ObjectId> segIds = new List<ObjectId>();
                                CableTrayRouteResult res = RouteCableTrayAlongPointsInternal(doc, runPts, runP, null, segIds, false);
                                if (res != null) totalCreated += res.SegmentCount + res.ElbowCount;
                                if (segIds.Count > 0) allHorizIds.AddRange(segIds);
                            }

                            // Hướng mặt hở (pháp tuyến tường) khớp 1:1 với rollDeg 90°/270° của buildSweptProfileGeo
                            Vector3d openDir = (Math.Abs(normRollInit - 90.0) < 1.0)
                                ? new Vector3d(-lastDir.Y, lastDir.X, 0.0).GetNormal()
                                : new Vector3d(lastDir.Y, -lastDir.X, 0.0).GetNormal();

                            // 1. Co vuông áp tường đầu vào (tại curZ)
                            CableTrayParams elb1P = CloneTrayParams(baseParams, curZ);
                            ObjectId elb1Id = InsertWallFittingAtShaft(doc, shaftPt, openDir, -lastDir, baseParams.WidthMm, baseParams.WidthMm, baseParams.HeightMm, curZ, false, isUp, elb1P);
                            if (!elb1Id.IsNull) totalCreated++;

                            // 2. Đoạn trục đứng áp tường thuần (từ curZ -> pt.Z, tự cắt khít 0.00mm giữa 2 Co vuông áp tường)
                            ObjectId shId = InsertWallShaftAtPoint(doc, shaftPt, openDir, curZ, pt.Z, baseParams);
                            if (!shId.IsNull) totalCreated++;

                            // 3. Nếu tiếp tục đi ngang ở cao độ mới pt.Z -> chèn Co vuông áp tường đầu ra!
                            Point3d wallNextOrigin = shaftPt;
                            if (i + 1 < pts3d.Count && Math.Abs(pts3d[i + 1].Z - pt.Z) < 50.0)
                            {
                                Vector3d nextV = new Vector3d(pts3d[i + 1].X - shaftPt.X, pts3d[i + 1].Y - shaftPt.Y, 0.0);
                                Vector3d nextDir = nextV.Length > 20.0 ? nextV.GetNormal() : lastDir;
                                CableTrayParams elb2P = CloneTrayParams(baseParams, pt.Z);
                                ObjectId elb2Id = InsertWallFittingAtShaft(doc, shaftPt, openDir, nextDir, baseParams.WidthMm, baseParams.WidthMm, baseParams.HeightMm, pt.Z, false, !isUp, elb2P);
                                if (!elb2Id.IsNull) totalCreated++;
                                wallNextOrigin = shaftPt + nextDir * elbowArm;
                                lastDir = nextDir;
                            }

                            curZ = pt.Z;
                            runPts.Clear();
                            runPts.Add(wallNextOrigin);
                            continue;
                        }

                        // Đổi cao độ Z (máng nằm phẳng 0°/180°) -> hoàn tất đoạn ngang hiện tại trước khi chèn Co lên/xuống Riser
                        if (runPts.Count >= 2)
                        {
                            Point3d pPrev = runPts[runPts.Count - 2];
                            Point3d pEnd = runPts[runPts.Count - 1];
                            Vector3d v = pEnd - pPrev;
                            if (v.Length > 1e-3) lastDir = v.GetNormal();

                            CableTrayParams runP = CloneTrayParams(baseParams, curZ);
                            List<ObjectId> segIds = new List<ObjectId>();
                            CableTrayRouteResult res = RouteCableTrayAlongPointsInternal(doc, runPts, runP, null, segIds, false);
                            if (res != null) totalCreated += res.SegmentCount + res.ElbowCount;
                            if (segIds.Count > 0) allHorizIds.AddRange(segIds);
                        }

                        Point3d riserOrigin = runPts[runPts.Count - 1];
                        CableTrayParams riserP = CloneTrayParams(baseParams, curZ);
                        ObjectId riserId = InsertTmcRiserAtPoint(doc, riserOrigin, lastDir, riserP, isUp, curZ, pt.Z);
                        if (!riserId.IsNull) totalCreated++;

                        double riserLen = 200.0 + Math.Max(40.0, baseParams.HeightMm);
                        Point3d nextOrigin = new Point3d(riserOrigin.X + lastDir.X * riserLen, riserOrigin.Y + lastDir.Y * riserLen, 0.0);

                        curZ = pt.Z;
                        runPts.Clear();
                        runPts.Add(nextOrigin);
                        if (pt2d.DistanceTo(nextOrigin) > 80.0 && pt2d.DistanceTo(riserOrigin) > 80.0)
                        {
                            runPts.Add(pt2d);
                        }
                    }
                    else
                    {
                        if (runPts[runPts.Count - 1].DistanceTo(pt2d) > 20.0)
                        {
                            Vector3d v = pt2d - runPts[runPts.Count - 1];
                            if (v.Length > 1e-3) lastDir = v.GetNormal();
                            runPts.Add(pt2d);
                        }
                    }
                }

                // Hoàn tất đoạn ngang cuối cùng
                if (runPts.Count >= 2)
                {
                    CableTrayParams runP = CloneTrayParams(baseParams, curZ);
                    // Máng áp tường (90°/270°): hình chiếu mặt bằng 2D CAD nhìn thấy bên hông rộng H (không có lỗ đột)
                    if (isWallRolled)
                    {
                        runP.WidthMm = baseParams.HeightMm;
                        if (runP.Type == CableTrayType.Tray) runP.Type = CableTrayType.Trunking;
                    }
                    List<ObjectId> segIds = new List<ObjectId>();
                    CableTrayRouteResult res = RouteCableTrayAlongPointsInternal(doc, runPts, runP, null, segIds, false);
                    if (res != null) totalCreated += res.SegmentCount + res.ElbowCount;
                    if (segIds.Count > 0) allHorizIds.AddRange(segIds);
                }

                // Gắn góc lật 90° (NTT_MEP3D_ROLL) + giữ nguyên kích thước thực W×H trong XData (để 3D & BOQ luôn đúng W×H thật!)
                double normRoll = ((rollDeg % 360.0) + 360.0) % 360.0;
                if (normRoll > 0.1 && allHorizIds.Count > 0)
                {
                    using (Transaction trRoll = doc.Database.TransactionManager.StartTransaction())
                    {
                        for (int ri = 0; ri < allHorizIds.Count; ri++)
                        {
                            ObjectId oid = allHorizIds[ri];
                            if (oid.IsNull || !oid.IsValid || oid.IsErased) continue;
                            Entity ent = trRoll.GetObject(oid, OpenMode.ForWrite, false) as Entity;
                            if (ent != null)
                            {
                                Mep3DExtractorService.SetRollDeg(doc.Database, trRoll, ent, normRoll);
                                if (isWallRolled)
                                {
                                    CableTrayParams curXd;
                                    double segZ = curZ;
                                    if (TryReadTmcXData(ent, out curXd) && curXd != null && !string.IsNullOrEmpty(curXd.ElevationText))
                                        TryParseElevationMm(curXd.ElevationText, out segZ);
                                    CableTrayParams realP = CloneTrayParams(baseParams, segZ);
                                    StampTmcXData(doc.Database, trRoll, ent, realP);
                                }
                            }
                        }
                        trRoll.Commit();
                    }
                }

                message = string.Format("Đã vẽ {0} đối tượng Block TMC ({1} {2:0}x{3:0}) xuống AutoCAD.",
                    totalCreated, baseParams.Type, baseParams.WidthMm, baseParams.HeightMm);
                return totalCreated > 0;
            }
            catch (System.Exception ex)
            {
                message = "Lỗi dựng TMC 3D: " + ex.Message;
                return false;
            }
        }

        private static CableTrayParams CloneTrayParams(CableTrayParams src, double elevMm)
        {
            return new CableTrayParams
            {
                Type = src.Type,
                WidthMm = src.WidthMm,
                HeightMm = src.HeightMm,
                ThicknessMm = src.ThicknessMm,
                SupportSpacingM = src.SupportSpacingM,
                BendRadiusMm = src.BendRadiusMm,
                InsertSupports = src.InsertSupports,
                AddAnnotations = src.AddAnnotations,
                RungSpacingMm = src.RungSpacingMm,
                ElevationText = FormatElevMeters(elevMm),
                StandardLengthM = src.StandardLengthM,
                TextHeightMm = src.TextHeightMm,
                Material = src.Material,
                StdColorHex = src.StdColorHex,
                ElbowStyle = src.ElbowStyle,
                JunctionStyle = src.JunctionStyle,
                RiserStyle = src.RiserStyle,
                HasExplicitFittingStyle = src.HasExplicitFittingStyle
            };
        }

        /// <summary>
        /// Gộp các điểm liên tiếp nằm trên cùng một đường thẳng (cùng chiều, lệch góc &lt; 2.5°) thành 1 đoạn liền mạch duy nhất,
        /// loại bỏ hoàn toàn vạch cắt nối khi người dùng click nhiều điểm trung gian dọc theo đường thẳng.
        /// </summary>
        private static List<Point3d> MergeCollinearPoints(List<Point3d> rawPts)
        {
            if (rawPts == null || rawPts.Count <= 2) return rawPts;
            List<Point3d> merged = new List<Point3d>();
            for (int i = 0; i < rawPts.Count; i++)
            {
                Point3d cur = rawPts[i];
                if (merged.Count > 0 && merged[merged.Count - 1].DistanceTo(cur) < 1e-3)
                    continue;

                while (merged.Count >= 2)
                {
                    Point3d a = merged[merged.Count - 2];
                    Point3d b = merged[merged.Count - 1];
                    Vector3d v1 = new Vector3d(b.X - a.X, b.Y - a.Y, 0.0);
                    Vector3d v2 = new Vector3d(cur.X - b.X, cur.Y - b.Y, 0.0);
                    if (v1.Length < 1e-3 || v2.Length < 1e-3) break;
                    double dot = v1.GetNormal().DotProduct(v2.GetNormal());
                    // Cùng hướng thẳng hàng (cos(2.5°) ≈ 0.9990) -> loại điểm giữa b để nối liền a -> cur
                    if (dot > 0.9990)
                    {
                        merged.RemoveAt(merged.Count - 1);
                    }
                    else
                    {
                        break;
                    }
                }
                merged.Add(cur);
            }
            return merged;
        }

        /// <summary>
        /// ĐỘNG CƠ ĐỊNH TUYẾN NỘI BỘ:
        /// Hỗ trợ xóa các đối tượng tạm từ bước pick trước và xuất danh sách các ObjectId vừa tạo để hiển thị ngay lập tức.
        /// </summary>
        private static string GetElbowStyleShortVi(TmcElbowStyle st)
        {
            if (st == TmcElbowStyle.MiterInner) return "Vát trong";
            if (st == TmcElbowStyle.Square) return "Vuông 90°";
            if (st == TmcElbowStyle.Curved) return "Bo tròn";
            return "Vát 2 bên";
        }

        private static string MakeCornerStyleKey(Point3d pt)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F0}_{1:F0}", pt.X, pt.Y);
        }

        public static CableTrayRouteResult RouteCableTrayAlongPointsInternal(
            Document doc,
            List<Point3d> pts,
            CableTrayParams p,
            List<ObjectId> oldEntitiesToErase = null,
            List<ObjectId> outCreatedIds = null,
            bool writeMessage = true,
            Dictionary<string, TmcElbowStyle> cornerStyleMap = null)
        {
            if (doc == null || pts == null || pts.Count < 2 || p == null) return null;
            pts = MergeCollinearPoints(pts);
            if (pts == null || pts.Count < 2) return null;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            using (DocumentLock docLock = doc.LockDocument())
            {
                bool isLadder = (p.Type == CableTrayType.Ladder);
                bool isTray = (p.Type == CableTrayType.Tray);

                // 1. TÌM BLOCK THÂN MÁNG
                string segmentBlockName;
                ObjectId segmentBlockId;
                double segBaseLength;
                double segBaseWidth = 300.0;

                if (isLadder)
                {
                    // Thang cáp sử dụng block: NTT Ladder.dwg
                    segmentBlockName = "NTT_Ladder";
                    segmentBlockId = EnsureBlockImported(db, segmentBlockName, "NTT Ladder.dwg", true);
                    segBaseLength = 300.0;
                }
                else
                {
                    // Cả Khay Cáp (Tray) và Máng Cáp (Trunking) đều sử dụng block: NTT Cable tray.dwg
                    segmentBlockName = "NTT_Cable_Tray";
                    segmentBlockId = EnsureBlockImported(db, segmentBlockName, "NTT Cable tray.dwg", true);
                    segBaseLength = 500.0;
                }

                // 2. TÌM TEMPLATE TẠO BLOCK TĨNH CO 90° & CO 45° BO TRÒN MƯỢT (Scale 1:1 dương, 0 mũi tên Dynamic)
                ObjectId trayHoleTemplateId = !isLadder
                    ? (isTray ? segmentBlockId : EnsureBlockImported(db, "NTT_Cable_Tray", "NTT Cable tray.dwg"))
                    : segmentBlockId;
                ObjectId supportBlockId = p.InsertSupports ? EnsureBlockImported(db, "NTT_GIADO", "NTT-GIADO.dwg") : ObjectId.Null;

                double elbowRadiusMm = p.BendRadiusMm > 50.0 ? p.BendRadiusMm : 150.0;
                if (pts != null && pts.Count >= 3 && !p.HasExplicitFittingStyle)
                {
                    EnsureTmcRouteFittingStyleChosen(p, ed, false);
                }
                double fitDist90 = 0.0;
                double fitDist45 = 0.0;
                ObjectId elbow90BlockId = ObjectId.Null;
                ObjectId elbow45BlockId = ObjectId.Null;

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    elbow90BlockId = EnsureSizedCurvedElbowBlockInTransaction(
                        db, tr, trayHoleTemplateId, p.Type, false, p.WidthMm, elbowRadiusMm, out fitDist90, p.ElbowStyle);
                    elbow45BlockId = EnsureSizedCurvedElbowBlockInTransaction(
                        db, tr, trayHoleTemplateId, p.Type, true, p.WidthMm, elbowRadiusMm, out fitDist45, p.ElbowStyle);
                    // Xóa các thực thể tạm thời từ lần pick trước (nếu có)
                    if (oldEntitiesToErase != null && oldEntitiesToErase.Count > 0)
                    {
                        using (TmcAutoEraseService.BeginInternalScope())
                        {
                            for (int k = 0; k < oldEntitiesToErase.Count; k++)
                            {
                                ObjectId id = oldEntitiesToErase[k];
                                if (id.IsValid && !id.IsErased)
                                {
                                    try
                                    {
                                        DBObject obj = tr.GetObject(id, OpenMode.ForWrite, false);
                                        if (obj != null && !obj.IsErased) obj.Erase(true);
                                    }
                                    catch { }
                                }
                            }
                        }
                    }

                    EnsureLayer(db, tr, LayerElecTmc, 30);
                    EnsureLayer(db, tr, LayerElecTmcSupport, 8);
                    EnsureLayer(db, tr, LayerElecTmcCenterline, 8);
                    EnsureLayer(db, tr, LayerElecTmcText, 7);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    double halfW = Math.Max(50.0, p.WidthMm / 2.0);
                    int numPts = pts.Count;
                    double[] cutBefore = new double[numPts];
                    double[] cutAfter = new double[numPts];

                    int elbow90Count = 0;
                    int elbow45Count = 0;
                    int supportCount = 0;
                    double totalLengthMm = 0;

                    // BƯỚC 1: TÍNH TOÁN KHOẢNG LÙI TẠI CÁC GÓC RẼ (hỗ trợ kiểu Co riêng từng góc qua cornerStyleMap)
                    TmcElbowStyle[] cornerStyles = new TmcElbowStyle[numPts];
                    ObjectId[] cornerBlockIds = new ObjectId[numPts];
                    for (int i = 1; i < numPts - 1; i++)
                    {
                        Point3d pPrev = pts[i - 1];
                        Point3d pCur = pts[i];
                        Point3d pNext = pts[i + 1];

                        Vector3d v1 = (pCur - pPrev).GetNormal();
                        Vector3d v2 = (pNext - pCur).GetNormal();

                        double cosA = v1.DotProduct(v2);
                        double crossZ = v1.X * v2.Y - v1.Y * v2.X;
                        double defAngleRad = Math.Atan2(crossZ, cosA);
                        double defAngleDeg = Math.Abs(defAngleRad * (180.0 / Math.PI));

                        TmcElbowStyle stCorner = p.ElbowStyle;
                        if (cornerStyleMap != null)
                        {
                            string ck = MakeCornerStyleKey(pCur);
                            if (cornerStyleMap.ContainsKey(ck))
                                stCorner = cornerStyleMap[ck];
                            else
                                cornerStyleMap[ck] = stCorner;
                        }
                        cornerStyles[i] = stCorner;

                        if (defAngleDeg >= 65.0 && defAngleDeg <= 115.0)
                        {
                            double cornerFit90;
                            cornerBlockIds[i] = EnsureSizedCurvedElbowBlockInTransaction(
                                db, tr, trayHoleTemplateId, p.Type, false, p.WidthMm, elbowRadiusMm, out cornerFit90, stCorner);
                            cutBefore[i] = cornerFit90;
                            cutAfter[i] = cornerFit90;
                        }
                        else if (defAngleDeg >= 25.0 && defAngleDeg <= 65.0)
                        {
                            double cornerFit45;
                            cornerBlockIds[i] = EnsureSizedCurvedElbowBlockInTransaction(
                                db, tr, trayHoleTemplateId, p.Type, true, p.WidthMm, elbowRadiusMm, out cornerFit45, stCorner);
                            cutBefore[i] = cornerFit45;
                            cutAfter[i] = cornerFit45;
                        }
                        else if (defAngleDeg > 5.0)
                        {
                            double miterFit = halfW * Math.Tan((defAngleDeg * Math.PI / 180.0) / 2.0);
                            cutBefore[i] = Math.Min(miterFit, pCur.DistanceTo(pPrev) / 3.0);
                            cutAfter[i] = Math.Min(miterFit, pCur.DistanceTo(pNext) / 3.0);
                        }
                    }

                    // BƯỚC 2: CHÈN PHỤ KIỆN BLOCK CO 90° VÀ CO 45°
                    for (int i = 1; i < numPts - 1; i++)
                    {
                        Point3d pPrev = pts[i - 1];
                        Point3d pCur = pts[i];
                        Point3d pNext = pts[i + 1];

                        Vector3d v1 = (pCur - pPrev).GetNormal();
                        Vector3d v2 = (pNext - pCur).GetNormal();

                        double cosA = v1.DotProduct(v2);
                        double crossZ = v1.X * v2.Y - v1.Y * v2.X;
                        double defAngleRad = Math.Atan2(crossZ, cosA);
                        double defAngleDeg = Math.Abs(defAngleRad * (180.0 / Math.PI));

                        Vector3d uIn = -v1;
                        Vector3d uOut = v2;
                        double rotStatic = (crossZ < 0) ? Math.Atan2(uIn.Y, uIn.X) : Math.Atan2(uOut.Y, uOut.X);
                        ObjectId cornerBlk = !cornerBlockIds[i].IsNull ? cornerBlockIds[i] : ((defAngleDeg >= 65.0 && defAngleDeg <= 115.0) ? elbow90BlockId : elbow45BlockId);

                        if (defAngleDeg >= 65.0 && defAngleDeg <= 115.0 && !cornerBlk.IsNull)
                        {
                            elbow90Count++;

                            BlockReference brefElbow = new BlockReference(pCur, cornerBlk);
                            brefElbow.Layer = LayerElecTmc;
                            brefElbow.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                            brefElbow.Rotation = rotStatic;
                            brefElbow.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);

                            btr.AppendEntity(brefElbow);
                            tr.AddNewlyCreatedDBObject(brefElbow, true);
                            if (outCreatedIds != null) outCreatedIds.Add(brefElbow.ObjectId);

                            AttachAttributesToBlockReference(brefElbow, cornerBlk, tr, p, p.WidthMm);
                            StampTmcXData(db, tr, brefElbow, p);
                        }
                        else if (defAngleDeg >= 25.0 && defAngleDeg <= 65.0 && !cornerBlk.IsNull)
                        {
                            elbow45Count++;

                            BlockReference brefElbow45 = new BlockReference(pCur, cornerBlk);
                            brefElbow45.Layer = LayerElecTmc;
                            brefElbow45.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                            brefElbow45.Rotation = rotStatic;
                            brefElbow45.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);

                            btr.AppendEntity(brefElbow45);
                            tr.AddNewlyCreatedDBObject(brefElbow45, true);
                            if (outCreatedIds != null) outCreatedIds.Add(brefElbow45.ObjectId);

                            AttachAttributesToBlockReference(brefElbow45, cornerBlk, tr, p, p.WidthMm);
                            StampTmcXData(db, tr, brefElbow45, p);
                        }
                    }

                    // BƯỚC 3: CHÈN CÁC ĐOẠN THẲNG DƯỚI DẠNG BLOCK REFERENCE
                    for (int i = 0; i < numPts - 1; i++)
                    {
                        Point3d pA = pts[i];
                        Point3d pB = pts[i + 1];
                        double fullSegDist = pA.DistanceTo(pB);
                        if (fullSegDist < 5.0) continue;

                        Vector3d dir = (pB - pA).GetNormal();

                        double startCut = cutAfter[i];
                        double endCut = cutBefore[i + 1];

                        if (startCut + endCut > fullSegDist)
                        {
                            double ratio = fullSegDist / (startCut + endCut + 1.0);
                            startCut *= ratio;
                            endCut *= ratio;
                        }

                        Point3d segStart = pA + dir * startCut;
                        Point3d segEnd = pB - dir * endCut;
                        double segDist = segStart.DistanceTo(segEnd);
                        if (segDist < 5.0) continue;

                        totalLengthMm += segDist;

                        // Chèn đoạn thẳng Block Reference
                        DrawSingleSegmentBlock(btr, tr, segStart, segEnd, p,
                            segmentBlockId, segBaseLength, segBaseWidth,
                            supportBlockId, ref supportCount, outCreatedIds);
                    }

                    tr.Commit();

                    string typeStr = isLadder ? "Thang Cáp (Ladder)" : (isTray ? "Khay Cáp (Perforated Tray)" : "Máng Cáp (Trunking)");
                    double totalM = totalLengthMm / 1000.0;
                    double perimeterM = (2.0 * p.HeightMm + p.WidthMm) / 1000.0;
                    double weightKg = totalM * perimeterM * p.ThicknessMm * 7.85 * 1.15;

                    double stdLenM = (p.StandardLengthM > 0.0) ? p.StandardLengthM : 2.5;
                    int stickCount = totalM > 0.0 ? (int)Math.Ceiling(totalM / stdLenM) : 0;

                    CableTrayRouteResult res = new CableTrayRouteResult();
                    res.TypeName = typeStr;
                    res.DimensionLabel = string.Format("{0:F0}x{1:F0} mm", p.WidthMm, p.HeightMm);
                    res.WidthMm = p.WidthMm;
                    res.HeightMm = p.HeightMm;
                    res.ThicknessMm = p.ThicknessMm;
                    res.TotalLengthM = totalM;
                    res.SupportCount = supportCount;
                    res.ElbowCount = elbow90Count + elbow45Count;
                    res.Elbow90Count = elbow90Count;
                    res.Elbow45Count = elbow45Count;
                    res.TeeCount = 0;
                    res.SegmentCount = numPts - 1;
                    res.SheetMetalWeightKg = weightKg;
                    res.StandardLengthM = stdLenM;
                    res.StandardStickCount = stickCount;
                    res.ElevationText = p.ElevationText ?? "";

                    if (writeMessage)
                    {
                        string elevLog = !string.IsNullOrEmpty(p.ElevationText) ? (" | EL " + p.ElevationText.Trim()) : "";
                        ed.WriteMessage(string.Format("\n[TMC] Tuyến {0} ({1:F0}x{2:F0}mm{3}): Dài {4:F2}m ({5} cây {6:0.##}m), {7} Co 90°, {8} Co 45°, {9} Giá đỡ!",
                            typeStr, p.WidthMm, p.HeightMm, elevLog, totalM, stickCount, stdLenM, elbow90Count, elbow45Count, supportCount));
                    }

                    return res;
                }
            }
        }



        /// <summary>
        /// Trích xuất danh sách điểm tọa độ từ thực thể Polyline hoặc Line
        /// </summary>
        public static List<Point3d> ExtractPointsFromEntity(Transaction tr, Entity ent)
        {
            List<Point3d> rawPts = new List<Point3d>();
            Polyline lwpl = ent as Polyline;
            if (lwpl != null)
            {
                for (int i = 0; i < lwpl.NumberOfVertices; i++)
                {
                    Point2d p2 = lwpl.GetPoint2dAt(i);
                    rawPts.Add(new Point3d(p2.X, p2.Y, 0));
                }
            }
            else
            {
                Line l = ent as Line;
                if (l != null)
                {
                    rawPts.Add(l.StartPoint);
                    rawPts.Add(l.EndPoint);
                }
            }

            List<Point3d> cleanPts = new List<Point3d>();
            for (int i = 0; i < rawPts.Count; i++)
            {
                if (cleanPts.Count == 0 || cleanPts[cleanPts.Count - 1].DistanceTo(rawPts[i]) >= 5.0)
                {
                    cleanPts.Add(rawPts[i]);
                }
            }
            return cleanPts;
        }

        /// <summary>
        /// Định tuyến Thang Máng Cáp tự động theo đối tượng Polyline trên bản vẽ
        /// </summary>
        public static CableTrayRouteResult RouteCableTrayAlongPolyline(Document doc, ObjectId plId, CableTrayParams p)
        {
            if (doc == null || plId.IsNull || p == null) return null;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            List<Point3d> pts;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                Entity ent = tr.GetObject(plId, OpenMode.ForRead) as Entity;
                if (ent == null) return null;
                pts = ExtractPointsFromEntity(tr, ent);
                tr.Commit();
            }

            if (pts == null || pts.Count < 2)
            {
                ed.WriteMessage("\n[TMC] Tuyến định tâm phải có ít nhất 2 điểm tọa độ!");
                return null;
            }

            return RouteCableTrayAlongPoints(doc, pts, p);
        }

        /// <summary>
        /// VẼ THỦ CÔNG LIÊN TỤC THEO ĐƯỜNG ĐỊNH TÂM VỚI REAL-TIME JIG:
        /// - Khi di chuyển chuột: Hiển thị ngay khung hình máng cáp trực quan (2 cạnh biên W, tim, nan thang/gờ khay) qua DrawJig.
        /// - Khi click mỗi điểm: Ngay lập tức chèn và hiển thị Block Thang Máng Cáp / Co trên bản vẽ mà không cần chờ kết thúc lệnh!
        /// - Nhấn ENTER hoặc ESC để kết thúc tuyến và tự động hoàn thiện báo cáo.
        /// </summary>
        private class DetectedMainTrayHit
        {
            public ObjectId MainBlockId;
            public Point3d MainStart;
            public Point3d MainEnd;
            public Vector3d MainDir;
            public Vector3d MainNormal;
            public double MainLength;
            public double MainWidth;
            public double ProjectedAlong;
            public Point3d TeeCenter;
            public bool IsLadder;
            public CableTrayParams MainParams;
        }

        private static string GetEffectiveBlockName(BlockReference bref, Transaction tr)
        {
            if (bref == null || bref.IsErased || bref.IsDisposed) return "";
            string bName = "";
            try { bName = bref.Name ?? ""; } catch { bName = ""; }
            try
            {
                if (bref.IsDynamicBlock && !bref.DynamicBlockTableRecord.IsNull && bref.DynamicBlockTableRecord.IsValid && !bref.DynamicBlockTableRecord.IsErased)
                {
                    BlockTableRecord effBtr = tr.GetObject(bref.DynamicBlockTableRecord, OpenMode.ForRead, false) as BlockTableRecord;
                    if (effBtr != null && !effBtr.IsErased && !string.IsNullOrEmpty(effBtr.Name))
                        bName = effBtr.Name;
                }
            }
            catch { }
            return bName;
        }

        private static bool IsStraightCableTrayBlockName(string upperName)
        {
            if (string.IsNullOrEmpty(upperName)) return false;
            if (upperName.Contains("ELBOW") || upperName.Contains("TEE") || upperName.Contains("CROSS") ||
                upperName.Contains("REDUCER") || upperName.Contains("GIADO") || upperName.Contains("CONLECH") ||
                upperName.Contains("CUT") || upperName.Contains("-Z-"))
                return false;
            if (upperName.Contains("TEE") || upperName.Contains("ELBOW") || upperName.Contains("GIADO") || upperName.Contains("CROSS") || upperName.Contains("REDUCER"))
                return false;
            return upperName.Contains("CABLE_TRAY") || upperName.Contains("CABLE TRAY") ||
                   upperName.StartsWith("NTT_TRAY_") || upperName.StartsWith("NTT_TRUNKING_") ||
                   upperName.Contains("LADDER") || upperName.Contains("TRUNKING") || upperName.Contains("PERFORATED");
        }

        private static bool TryParseSizedSegmentBlockName(string upperName, out CableTrayType segType, out double widthMm, out double lengthMm)
        {
            segType = CableTrayType.Tray;
            widthMm = 0.0;
            lengthMm = 0.0;
            if (string.IsNullOrEmpty(upperName)) return false;
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(
                upperName, @"^NTT_(TRAY|TRUNKING|LADDER)_(\d+)X(\d+)$");
            if (!m.Success) return false;
            string tag = m.Groups[1].Value;
            segType = tag == "LADDER" ? CableTrayType.Ladder
                : (tag == "TRUNKING" ? CableTrayType.Trunking : CableTrayType.Tray);
            double.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out widthMm);
            double.TryParse(m.Groups[3].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out lengthMm);
            return widthMm > 1.0 && lengthMm > 1.0;
        }

        private static bool TryExtractMainTraySegment(BlockReference bref, Transaction tr, CableTrayParams fallbackParams, out DetectedMainTrayHit info)
        {
            info = null;
            if (bref == null || bref.IsErased || bref.IsDisposed) return false;
            if (bref.BlockTableRecord.IsNull || !bref.BlockTableRecord.IsValid || bref.BlockTableRecord.IsErased) return false;
            string upperName = GetEffectiveBlockName(bref, tr).ToUpperInvariant();
            if (!IsStraightCableTrayBlockName(upperName)) return false;

            bool isLadder = upperName.Contains("LADDER");
            double baseLen = isLadder ? 300.0 : (upperName.Contains("PERFORATED") ? 1000.0 : 500.0);
            double baseWidth = 300.0;

            double len = 0.0;
            double wid = 0.0;
            CableTrayType parsedSegType;
            double parsedW, parsedL;
            bool isSizedStaticSeg = TryParseSizedSegmentBlockName(upperName, out parsedSegType, out parsedW, out parsedL);
            if (isSizedStaticSeg)
            {
                wid = parsedW;
                len = parsedL;
            }
            else if (bref.IsDynamicBlock)
            {
                foreach (DynamicBlockReferenceProperty prop in bref.DynamicBlockReferencePropertyCollection)
                {
                    if (prop.Value == null) continue;
                    string pn = (prop.PropertyName ?? "").Trim();
                    double val;
                    if (!double.TryParse(prop.Value.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out val))
                        continue;
                    if (val <= 1.0) continue;

                    if (pn.Equals("Distance1", StringComparison.OrdinalIgnoreCase) ||
                        pn.Equals("Length", StringComparison.OrdinalIgnoreCase) ||
                        pn.Equals("Distance", StringComparison.OrdinalIgnoreCase) ||
                        pn.Equals("ChieuDai", StringComparison.OrdinalIgnoreCase) ||
                        pn.Equals("D1", StringComparison.OrdinalIgnoreCase) ||
                        pn.Equals("LengthMm", StringComparison.OrdinalIgnoreCase))
                    {
                        len = val;
                    }
                    else if (pn.Equals("Width", StringComparison.OrdinalIgnoreCase) ||
                             pn.Equals("Width1", StringComparison.OrdinalIgnoreCase) ||
                             pn.Equals("Distance2", StringComparison.OrdinalIgnoreCase) ||
                             pn.Equals("ChieuRong", StringComparison.OrdinalIgnoreCase) ||
                             pn.Equals("WidthMm", StringComparison.OrdinalIgnoreCase))
                    {
                        wid = val;
                    }
                }
            }

            if (len <= 1.0) len = Math.Abs(bref.ScaleFactors.X) * baseLen;
            else len *= Math.Abs(bref.ScaleFactors.X);

            if (wid <= 1.0) wid = Math.Abs(bref.ScaleFactors.Y) * baseWidth;
            else wid *= Math.Abs(bref.ScaleFactors.Y);

            // Dự phòng đo chiều dài thực tế từ GeometricExtents dọc theo hướng Block (xử lý triệt để NTT_Ladder có sx=1.0)
            if (!isSizedStaticSeg)
            {
                try
                {
                    Extents3d ext = bref.GeometricExtents;
                    Point3d p0 = new Point3d(bref.Position.X, bref.Position.Y, 0.0);
                    Vector3d d0 = new Vector3d(Math.Cos(bref.Rotation), Math.Sin(bref.Rotation), 0.0).GetNormal();
                    Point3d[] corners = new Point3d[]
                    {
                        new Point3d(ext.MinPoint.X, ext.MinPoint.Y, 0.0),
                        new Point3d(ext.MaxPoint.X, ext.MinPoint.Y, 0.0),
                        new Point3d(ext.MaxPoint.X, ext.MaxPoint.Y, 0.0),
                        new Point3d(ext.MinPoint.X, ext.MaxPoint.Y, 0.0)
                    };
                    double maxProj = 0.0;
                    for (int ci = 0; ci < 4; ci++)
                    {
                        double proj = (corners[ci] - p0).DotProduct(d0);
                        if (proj > maxProj) maxProj = proj;
                    }
                    bool isAxisAligned = Math.Abs(d0.X) < 0.01 || Math.Abs(d0.Y) < 0.01;
                    double extLen = isAxisAligned ? maxProj : Math.Max(0.0, maxProj - wid * 0.5);
                    if (extLen > len + 20.0)
                    {
                        len = extLen;
                    }
                }
                catch { }

                // Dự phòng 2 (tuyệt đối chính xác cho NTT_Ladder): đọc chiều dài từ đường tim MEP_ELEC_TMC_CENTERLINE trùng điểm đầu & hướng
                if (bref.OwnerId.IsValid)
                {
                    try
                    {
                        BlockTableRecord ownerBtr = tr.GetObject(bref.OwnerId, OpenMode.ForRead) as BlockTableRecord;
                        if (ownerBtr != null)
                        {
                            Point3d p0 = new Point3d(bref.Position.X, bref.Position.Y, 0.0);
                            Vector3d d0 = new Vector3d(Math.Cos(bref.Rotation), Math.Sin(bref.Rotation), 0.0).GetNormal();
                            foreach (ObjectId cid in ownerBtr)
                            {
                                if (!cid.IsValid || cid.IsErased) continue;
                                Line cln = tr.GetObject(cid, OpenMode.ForRead) as Line;
                                if (cln == null || !string.Equals(cln.Layer, LayerElecTmcCenterline, StringComparison.OrdinalIgnoreCase)) continue;
                                Point3d lp1 = new Point3d(cln.StartPoint.X, cln.StartPoint.Y, 0.0);
                                Point3d lp2 = new Point3d(cln.EndPoint.X, cln.EndPoint.Y, 0.0);
                                double lLen = lp1.DistanceTo(lp2);
                                if (lLen < 20.0) continue;
                                if (lp1.DistanceTo(p0) < 15.0)
                                {
                                    Vector3d lDir = (lp2 - lp1).GetNormal();
                                    if (lDir.DotProduct(d0) > 0.99 && lLen > len + 5.0)
                                    {
                                        len = lLen;
                                        break;
                                    }
                                }
                                else if (lp2.DistanceTo(p0) < 15.0)
                                {
                                    Vector3d lDir = (lp1 - lp2).GetNormal();
                                    if (lDir.DotProduct(d0) > 0.99 && lLen > len + 5.0)
                                    {
                                        len = lLen;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }

            CableTrayParams xdataParams;
            if (TryReadTmcXData(bref, out xdataParams) && xdataParams != null)
            {
                if (wid <= 1.0 && xdataParams.WidthMm > 1.0) wid = xdataParams.WidthMm;
            }
            else
            {
                xdataParams = new CableTrayParams
                {
                    Type = isLadder ? CableTrayType.Ladder : (fallbackParams != null ? fallbackParams.Type : CableTrayType.Trunking),
                    WidthMm = wid > 1.0 ? wid : 300.0,
                    HeightMm = fallbackParams != null ? fallbackParams.HeightMm : 100.0,
                    ThicknessMm = fallbackParams != null ? fallbackParams.ThicknessMm : 1.5,
                    SupportSpacingM = fallbackParams != null ? fallbackParams.SupportSpacingM : 1.5,
                    InsertSupports = fallbackParams == null || fallbackParams.InsertSupports,
                    AddAnnotations = fallbackParams == null || fallbackParams.AddAnnotations,
                    ElevationText = fallbackParams != null ? fallbackParams.ElevationText : "+3.20m",
                    StandardLengthM = fallbackParams != null ? fallbackParams.StandardLengthM : 2.5
                };
            }

            if (len < 20.0 || wid < 20.0) return false;

            xdataParams.WidthMm = wid;
            if (isLadder) xdataParams.Type = CableTrayType.Ladder;
            else if (isSizedStaticSeg) xdataParams.Type = parsedSegType;

            Point3d startPt = new Point3d(bref.Position.X, bref.Position.Y, 0.0);
            Vector3d dir = new Vector3d(Math.Cos(bref.Rotation), Math.Sin(bref.Rotation), 0.0).GetNormal();
            Vector3d normal = new Vector3d(-dir.Y, dir.X, 0.0);

            info = new DetectedMainTrayHit
            {
                MainBlockId = bref.ObjectId,
                MainStart = startPt,
                MainEnd = startPt + dir * len,
                MainDir = dir,
                MainNormal = normal,
                MainLength = len,
                MainWidth = wid,
                IsLadder = isLadder,
                MainParams = xdataParams
            };
            return true;
        }

        private static DetectedMainTrayHit TryDetectMainTrayAtPoint(
            Database db,
            Point3d wcsPt,
            CableTrayParams branchParams,
            HashSet<ObjectId> excludeIds = null,
            double? filterElevMm = null,
            double elevTolMm = 200.0)
        {
            if (db == null) return null;
            Point3d pt2d = new Point3d(wcsPt.X, wcsPt.Y, 0.0);
            DetectedMainTrayHit best = null;
            double bestScore = double.MaxValue;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId id in btr)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    if (excludeIds != null && excludeIds.Contains(id)) continue;
                    try
                    {
                        BlockReference bref = tr.GetObject(id, OpenMode.ForRead, false) as BlockReference;
                        if (bref == null || bref.IsErased) continue;
                        if (bref.BlockTableRecord.IsNull || !bref.BlockTableRecord.IsValid || bref.BlockTableRecord.IsErased) continue;

                        DetectedMainTrayHit seg;
                        if (!TryExtractMainTraySegment(bref, tr, branchParams, out seg)) continue;

                        // Khi gọi từ BIM 3D Studio: lọc chặt theo cao độ Z để không bắt nhầm máng ở tầng/cao độ khác!
                        if (filterElevMm.HasValue)
                        {
                            double segZMm;
                            if (seg.MainParams != null && !string.IsNullOrEmpty(seg.MainParams.ElevationText) &&
                                TryParseElevationMm(seg.MainParams.ElevationText, out segZMm))
                            {
                                if (Math.Abs(segZMm - filterElevMm.Value) > elevTolMm) continue;
                            }
                            else
                            {
                                continue;
                            }
                        }

                        Vector3d rel = pt2d - seg.MainStart;
                        double tAlong = rel.DotProduct(seg.MainDir);
                        double dPerp = rel.DotProduct(seg.MainNormal);
                        double absPerp = Math.Abs(dPerp);
                        double halfW = seg.MainWidth / 2.0;

                        if (tAlong < -50.0 || tAlong > seg.MainLength + 50.0) continue;
                        double edgeSnapTol = Math.Max(120.0, seg.MainWidth * 0.45);
                        if (absPerp > halfW + edgeSnapTol) continue;

                        // Ưu tiên điểm nằm sát mép đường chính nhất (|dPerp| ≈ halfW)
                        double edgeDist = Math.Abs(absPerp - halfW);
                        if (edgeDist < bestScore)
                        {
                            bestScore = edgeDist;
                            double clampedAlong = Math.Max(0.0, Math.Min(seg.MainLength, tAlong));
                            seg.ProjectedAlong = clampedAlong;
                            seg.TeeCenter = seg.MainStart + seg.MainDir * clampedAlong;
                            best = seg;
                        }
                    }
                    catch { }
                }
                tr.Commit();
            }
            return best;
        }

        private static string GetSizedTeeBlockName(CableTrayType type, double mainWidthMm, double branchWidthMm)
        {
            int wMain = (int)Math.Round(Math.Max(50.0, mainWidthMm));
            int wBranch = (int)Math.Round(Math.Max(50.0, branchWidthMm));
            string sysTag = type == CableTrayType.Ladder ? "Ladder"
                : (type == CableTrayType.Trunking ? "Trunking" : "Tray");
            return string.Format("NTT_Tee_{0}_{1}x{2}", sysTag, wMain, wBranch);
        }

        private static Point2d StretchTeePoint2d(Point2d pt, double dMain, double dBranch, double railAdjMain = 0.0, double railAdjBranch = 0.0)
        {
            double nx = pt.X;
            double ny = pt.Y;
            if (nx < -50.0)
            {
                nx -= dMain;
                if (railAdjMain != 0.0 && Math.Abs(pt.X + 130.0) < 2.0) nx -= railAdjMain;
            }
            else if (nx > 50.0)
            {
                nx += dMain;
                if (railAdjMain != 0.0)
                {
                    if (Math.Abs(pt.X - 130.0) < 2.0) nx += railAdjMain;
                    else if (Math.Abs(pt.X - 191.716) < 2.0) nx += railAdjMain * 0.41421356;
                }
            }
            if (ny < -50.0)
            {
                ny -= dBranch;
                if (railAdjBranch != 0.0)
                {
                    if (Math.Abs(pt.Y + 130.0) < 2.0) ny -= railAdjBranch;
                    else if (Math.Abs(pt.Y + 191.716) < 2.0) ny -= railAdjBranch * 0.41421356;
                }
            }
            else if (ny > 50.0)
            {
                ny += dBranch;
                if (railAdjBranch != 0.0)
                {
                    if (Math.Abs(pt.Y - 130.0) < 2.0) ny += railAdjBranch;
                    else if (Math.Abs(pt.Y - 191.716) < 2.0) ny += railAdjBranch * 0.41421356;
                }
            }
            return new Point2d(nx, ny);
        }

        private static Point3d StretchTeePoint3d(Point3d pt, double dMain, double dBranch, double railAdjMain = 0.0, double railAdjBranch = 0.0)
        {
            Point2d p2 = StretchTeePoint2d(new Point2d(pt.X, pt.Y), dMain, dBranch, railAdjMain, railAdjBranch);
            return new Point3d(p2.X, p2.Y, pt.Z);
        }

        /// <summary>
        /// Clone Block Tê gốc từ thư viện DWG (NTT Tee cable tray.dwg / NTT Tee ladder.dwg, chuẩn 300x300)
        /// sang Block định danh theo từng hệ & kích thước (NTT_Tee_Tray_300x150, NTT_Tee_Trunking_300x150, NTT_Tee_Ladder_300x150)
        /// và tự co dãn hình học trực tiếp trên các biên (giữ nguyên độ dày nẹp 10mm/20mm, bậc thang 20mm, vát 45° 50mm và cổ nối 100mm).
        /// </summary>
        private static ObjectId EnsureSizedTeeBlockDefinition(Database targetDb, CableTrayType type, double mainWidthMm, double branchWidthMm)
        {
            if (targetDb == null) return ObjectId.Null;

            double wMain = Math.Max(50.0, mainWidthMm);
            double wBranch = Math.Max(50.0, branchWidthMm);
            string sizedName = GetSizedTeeBlockName(type, wMain, wBranch);

            ObjectId reuseExistingId = ObjectId.Null;
            using (Transaction trCheck = targetDb.TransactionManager.StartTransaction())
            {
                BlockTable btCheck = (BlockTable)trCheck.GetObject(targetDb.BlockTableId, OpenMode.ForRead);
                if (btCheck.Has(sizedName))
                {
                    ObjectId existingId = btCheck[sizedName];
                    if (existingId.IsValid && !existingId.IsErased)
                    {
                        BlockTableRecord existingBtr = trCheck.GetObject(existingId, OpenMode.ForRead, false) as BlockTableRecord;
                        int entCount = 0;
                        if (existingBtr != null && !existingBtr.IsErased)
                        {
                            foreach (ObjectId eid in existingBtr)
                            {
                                if (eid.IsValid && !eid.IsErased) entCount++;
                                if (entCount > 2) break;
                            }
                        }
                        // Chỉ tái sử dụng nguyên trạng nếu định nghĩa Block Tê đã có đầy đủ hình học thật (> 2 đối tượng);
                        // nếu bản vẽ đang mở từng cache Block fallback 1 nét cũ -> cập nhật hình học TẠI CHỖ (KHÔNG xóa BlockTableRecord để tránh eWasErased!).
                        if (entCount > 2)
                        {
                            trCheck.Commit();
                            return existingId;
                        }
                        if (existingBtr != null && !existingBtr.IsErased)
                        {
                            reuseExistingId = existingId;
                        }
                    }
                }
                trCheck.Commit();
            }

            string teeFile = (type == CableTrayType.Ladder) ? "NTT Tee ladder.dwg" : "NTT Tee cable tray.dwg";
            string importBlockName = !reuseExistingId.IsNull
                ? ("__TMP_TEE_" + Guid.NewGuid().ToString("N"))
                : sizedName;

            ObjectId importedBtrId = EnsureBlockImported(targetDb, importBlockName, teeFile, true);
            if (importedBtrId.IsNull) return ObjectId.Null;

            ObjectId newBtrId = importedBtrId;
            if (!reuseExistingId.IsNull && reuseExistingId != importedBtrId)
            {
                using (Transaction trCopy = targetDb.TransactionManager.StartTransaction())
                {
                    BlockTableRecord destBtr = trCopy.GetObject(reuseExistingId, OpenMode.ForWrite, false) as BlockTableRecord;
                    BlockTableRecord srcBtr = trCopy.GetObject(importedBtrId, OpenMode.ForRead, false) as BlockTableRecord;
                    if (destBtr != null && !destBtr.IsErased && srcBtr != null && !srcBtr.IsErased)
                    {
                        List<ObjectId> oldChildIds = new List<ObjectId>();
                        foreach (ObjectId oldEid in destBtr)
                        {
                            if (oldEid.IsValid && !oldEid.IsErased) oldChildIds.Add(oldEid);
                        }
                        for (int k = 0; k < oldChildIds.Count; k++)
                        {
                            try
                            {
                                DBObject oldChild = trCopy.GetObject(oldChildIds[k], OpenMode.ForWrite, false);
                                if (oldChild != null && !oldChild.IsErased) oldChild.Erase(true);
                            }
                            catch { }
                        }

                        foreach (ObjectId srcEid in srcBtr)
                        {
                            if (!srcEid.IsValid || srcEid.IsErased) continue;
                            Entity srcEnt = trCopy.GetObject(srcEid, OpenMode.ForRead, false) as Entity;
                            if (srcEnt == null || srcEnt.IsErased) continue;
                            Entity cloneEnt = srcEnt.Clone() as Entity;
                            if (cloneEnt == null) continue;
                            destBtr.AppendEntity(cloneEnt);
                            trCopy.AddNewlyCreatedDBObject(cloneEnt, true);
                        }

                        try
                        {
                            srcBtr.UpgradeOpen();
                            srcBtr.Erase(true);
                        }
                        catch { }

                        newBtrId = reuseExistingId;
                    }
                    trCopy.Commit();
                }
            }

            double dMain = (wMain - 300.0) / 2.0;
            double dBranch = (wBranch - 300.0) / 2.0;
            double railAdjMain = (type == CableTrayType.Ladder) ? (20.0 - 20.0 * (wMain / 300.0)) : 0.0;
            double railAdjBranch = (type == CableTrayType.Ladder) ? (20.0 - 20.0 * (wBranch / 300.0)) : 0.0;

            using (Transaction tr = targetDb.TransactionManager.StartTransaction())
            {
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(newBtrId, OpenMode.ForWrite);

                // Gỡ bỏ dữ liệu Dynamic Block cũ (nếu còn trong file mẫu như NTT Tee ladder.dwg) để hình học co dãn luôn cố định chuẩn xác
                try
                {
                    if (!btr.ExtensionDictionary.IsNull)
                    {
                        DBDictionary extDict = tr.GetObject(btr.ExtensionDictionary, OpenMode.ForWrite) as DBDictionary;
                        if (extDict != null && extDict.Contains("ACAD_ENHANCEDBLOCK"))
                        {
                            extDict.Remove("ACAD_ENHANCEDBLOCK");
                        }
                    }
                }
                catch { }

                if (Math.Abs(dMain) > 1e-6 || Math.Abs(dBranch) > 1e-6 || Math.Abs(railAdjMain) > 1e-6 || Math.Abs(railAdjBranch) > 1e-6)
                {
                    foreach (ObjectId entId in btr)
                    {
                        if (!entId.IsValid || entId.IsErased) continue;
                        Entity ent = tr.GetObject(entId, OpenMode.ForWrite) as Entity;
                        if (ent == null) continue;

                        if (ent is Polyline)
                        {
                            Polyline pl = (Polyline)ent;
                            int nVerts = pl.NumberOfVertices;
                            for (int i = 0; i < nVerts; i++)
                            {
                                Point2d oldPt = pl.GetPoint2dAt(i);
                                pl.SetPointAt(i, StretchTeePoint2d(oldPt, dMain, dBranch, railAdjMain, railAdjBranch));
                            }
                        }
                        else if (ent is Line)
                        {
                            Line ln = (Line)ent;
                            ln.StartPoint = StretchTeePoint3d(ln.StartPoint, dMain, dBranch, railAdjMain, railAdjBranch);
                            ln.EndPoint = StretchTeePoint3d(ln.EndPoint, dMain, dBranch, railAdjMain, railAdjBranch);
                        }
                        else if (ent is DBPoint)
                        {
                            DBPoint ptEnt = (DBPoint)ent;
                            ptEnt.Position = StretchTeePoint3d(ptEnt.Position, dMain, dBranch, railAdjMain, railAdjBranch);
                        }
                        else if (ent is Arc)
                        {
                            Arc arc = (Arc)ent;
                            arc.Center = StretchTeePoint3d(arc.Center, dMain, dBranch, railAdjMain, railAdjBranch);
                        }
                        else if (ent is Circle)
                        {
                            Circle cir = (Circle)ent;
                            cir.Center = StretchTeePoint3d(cir.Center, dMain, dBranch, railAdjMain, railAdjBranch);
                        }
                    }
                }

                tr.Commit();
            }

            return newBtrId;
        }

        private static void ApplyTeeDynamicWidths(BlockReference brefTee, double mainWidthMm, double branchWidthMm)
        {
            if (brefTee == null || !brefTee.IsDynamicBlock) return;
            foreach (DynamicBlockReferenceProperty prop in brefTee.DynamicBlockReferencePropertyCollection)
            {
                if (prop.ReadOnly) continue;
                string pn = (prop.PropertyName ?? "").Trim();
                if (pn.Equals("Width1", StringComparison.OrdinalIgnoreCase) ||
                    pn.Equals("Width", StringComparison.OrdinalIgnoreCase))
                {
                    try { prop.Value = mainWidthMm; } catch { }
                }
                else if (pn.Equals("Width2", StringComparison.OrdinalIgnoreCase) ||
                         pn.Equals("Distance2", StringComparison.OrdinalIgnoreCase))
                {
                    try { prop.Value = branchWidthMm; } catch { }
                }
            }
        }

        /// <summary>
        /// Tự động cắt tách đoạn thân máng chính thành 2 đoạn khớp khít 2 đầu Block Tê và chèn Block Tê
        /// đã tự co dãn hình học theo đúng độ rộng 3 nhánh (W1 = W2 = đường chính, W3 = bóp theo đường nhánh).
        /// </summary>
        private static bool InsertBranchTeeAndSplitMainRun(
            Document doc,
            DetectedMainTrayHit hit,
            Vector3d branchDir,
            CableTrayParams branchParams,
            out Point3d branchMouthPt,
            out double actualTeeBranchW)
        {
            branchMouthPt = hit.TeeCenter;
            actualTeeBranchW = Math.Max(50.0, branchParams != null ? branchParams.WidthMm : hit.MainWidth);
            if (doc == null || hit == null || branchParams == null) return false;

            Database db = doc.Database;
            double teeMainW = Math.Max(50.0, hit.MainWidth);
            double teeBranchW = Math.Max(50.0, branchParams.WidthMm);
            actualTeeBranchW = teeBranchW;

            // Hình học chuẩn Block Tê sau khi co dãn từ mẫu 300x300 (cổ nối 100mm + vát 45° 50mm):
            // Nửa khoảng cắt thân chính = W_nhánh/2 + 150; miệng nhánh = W_chính/2 + 150 (khít 0mm mọi cỡ W!).
            double halfTrunkCut = teeBranchW / 2.0 + 150.0;
            double branchMouthOffset = teeMainW / 2.0 + 150.0;
            branchMouthPt = hit.TeeCenter + branchDir * branchMouthOffset;

            bool useLadderTee = hit.IsLadder || (branchParams.Type == CableTrayType.Ladder);
            CableTrayType teeSysType = useLadderTee
                ? CableTrayType.Ladder
                : (hit.MainParams != null ? hit.MainParams.Type : branchParams.Type);

            string mainSegFile = hit.IsLadder ? "NTT Ladder.dwg" : "NTT Cable tray.dwg";
            string mainSegName = hit.IsLadder ? "NTT_Ladder" : "NTT_Cable_Tray";
            double mainBaseLen = hit.IsLadder ? 300.0 : 500.0;
            double mainBaseW = 300.0;

            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId teeBlockId = EnsureSizedTeeBlockDefinition(db, teeSysType, teeMainW, teeBranchW);
                if (teeBlockId.IsNull) return false;

                ObjectId mainSegBlockId = EnsureBlockImported(db, mainSegName, mainSegFile);
                ObjectId supportBlockId = (hit.MainParams != null && hit.MainParams.InsertSupports)
                    ? EnsureBlockImported(db, "NTT_GIADO", "NTT-GIADO.dwg")
                    : ObjectId.Null;

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerElecTmc, 30);
                    EnsureLayer(db, tr, LayerElecTmcSupport, 8);
                    EnsureLayer(db, tr, LayerElecTmcCenterline, 8);
                    EnsureLayer(db, tr, LayerElecTmcText, 7);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    // 1. Tìm & xóa đối tượng phụ trợ đi kèm đoạn máng chính bị cắt (tim, nhãn MText, giá đỡ rơi vào vùng Tê)
                    Point3d mainMid = hit.MainStart + hit.MainDir * (hit.MainLength / 2.0);
                    List<ObjectId> toErase = new List<ObjectId>();
                    if (hit.MainBlockId.IsValid && !hit.MainBlockId.IsErased) toErase.Add(hit.MainBlockId);

                    foreach (ObjectId id in btr)
                    {
                        if (!id.IsValid || id.IsErased || id == hit.MainBlockId) continue;
                        Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null) continue;

                        if (ent is Line && string.Equals(ent.Layer, LayerElecTmcCenterline, StringComparison.OrdinalIgnoreCase))
                        {
                            Line ln = (Line)ent;
                            Point3d p1 = new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0.0);
                            Point3d p2 = new Point3d(ln.EndPoint.X, ln.EndPoint.Y, 0.0);
                            bool matchFwd = p1.DistanceTo(hit.MainStart) < 15.0 && p2.DistanceTo(hit.MainEnd) < 15.0;
                            bool matchRev = p2.DistanceTo(hit.MainStart) < 15.0 && p1.DistanceTo(hit.MainEnd) < 15.0;
                            if (matchFwd || matchRev) toErase.Add(id);
                        }
                        else if (ent is MText && string.Equals(ent.Layer, LayerElecTmcText, StringComparison.OrdinalIgnoreCase))
                        {
                            MText mt = (MText)ent;
                            Point3d mtPt = new Point3d(mt.Location.X, mt.Location.Y, 0.0);
                            if (mtPt.DistanceTo(mainMid) < (hit.MainWidth + 160.0)) toErase.Add(id);
                        }
                        else if (ent is BlockReference && string.Equals(ent.Layer, LayerElecTmcSupport, StringComparison.OrdinalIgnoreCase))
                        {
                            BlockReference supBr = (BlockReference)ent;
                            Point3d supPt = new Point3d(supBr.Position.X, supBr.Position.Y, 0.0);
                            Vector3d relSup = supPt - hit.MainStart;
                            double sAlong = relSup.DotProduct(hit.MainDir);
                            double sPerp = Math.Abs(relSup.DotProduct(hit.MainNormal));
                            if (sPerp < hit.MainWidth * 0.6 && sAlong >= -20.0 && sAlong <= hit.MainLength + 20.0)
                            {
                                toErase.Add(id);
                            }
                        }
                    }

                    for (int k = 0; k < toErase.Count; k++)
                    {
                        ObjectId eraseId = toErase[k];
                        if (!eraseId.IsValid || eraseId.IsErased) continue;
                        try
                        {
                            DBObject obj = tr.GetObject(eraseId, OpenMode.ForWrite, false);
                            if (obj != null && !obj.IsErased) obj.Erase(true);
                        }
                        catch { }
                    }

                    // 2. Vẽ lại 2 nửa đoạn thân máng chính trước và sau vị trí Block Tê
                    int dummySupCount = 0;
                    CableTrayParams splitMainParams = hit.MainParams ?? new CableTrayParams
                    {
                        Type = hit.IsLadder ? CableTrayType.Ladder : branchParams.Type,
                        WidthMm = teeMainW,
                        HeightMm = branchParams.HeightMm,
                        ThicknessMm = branchParams.ThicknessMm,
                        SupportSpacingM = branchParams.SupportSpacingM,
                        InsertSupports = branchParams.InsertSupports,
                        AddAnnotations = branchParams.AddAnnotations,
                        ElevationText = branchParams.ElevationText,
                        StandardLengthM = branchParams.StandardLengthM
                    };
                    splitMainParams.WidthMm = teeMainW;

                    double leftEndAlong = hit.ProjectedAlong - halfTrunkCut;
                    if (leftEndAlong >= 15.0)
                    {
                        Point3d leftEndPt = hit.MainStart + hit.MainDir * leftEndAlong;
                        DrawSingleSegmentBlock(btr, tr, hit.MainStart, leftEndPt, splitMainParams,
                            mainSegBlockId, mainBaseLen, mainBaseW, supportBlockId, ref dummySupCount, null);
                    }

                    double rightStartAlong = hit.ProjectedAlong + halfTrunkCut;
                    if (hit.MainLength - rightStartAlong >= 15.0)
                    {
                        Point3d rightStartPt = hit.MainStart + hit.MainDir * rightStartAlong;
                        DrawSingleSegmentBlock(btr, tr, rightStartPt, hit.MainEnd, splitMainParams,
                            mainSegBlockId, mainBaseLen, mainBaseW, supportBlockId, ref dummySupCount, null);
                    }

                    // 3. Chèn Block Tê đã tự co dãn chính xác theo W_chính & W_nhánh (Scale 1:1, không méo nẹp)
                    double rotTee = Math.Atan2(branchDir.Y, branchDir.X);
                    BlockReference brefTee = new BlockReference(hit.TeeCenter, teeBlockId);
                    brefTee.Layer = LayerElecTmc;
                    brefTee.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                    brefTee.Rotation = rotTee;
                    brefTee.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);

                    btr.AppendEntity(brefTee);
                    tr.AddNewlyCreatedDBObject(brefTee, true);

                    AttachAttributesToBlockReference(brefTee, teeBlockId, tr, branchParams, teeMainW);
                    StampTmcXData(db, tr, brefTee, splitMainParams);

                    tr.Commit();
                }
            }

            // Nếu chiều cao H nhánh khác H máng chính (VD 100 -> 50mm): tự động gắn Block Nối giảm chiều cao H (NTT_ReducerH, phẳng đáy BOP, 50-120-50mm) bít kín 100% đầu nhánh Tê!
            double mainHMm = (hit.MainParams != null && hit.MainParams.HeightMm > 10.0) ? hit.MainParams.HeightMm : branchParams.HeightMm;
            if (Math.Abs(mainHMm - branchParams.HeightMm) >= 5.0)
            {
                if (hit.MainParams != null && !string.IsNullOrEmpty(hit.MainParams.ElevationText))
                {
                    branchParams.ElevationText = hit.MainParams.ElevationText;
                }
                ObjectId hRedId = InsertTmcHeightReducerAtPoint(doc, branchMouthPt, branchDir, branchParams,
                    actualTeeBranchW, mainHMm, actualTeeBranchW, branchParams.HeightMm);
                if (!hRedId.IsNull)
                {
                    branchMouthPt = branchMouthPt + branchDir * 220.0;
                }
            }

            return true;
        }

        // =========================================================================
        // ĐỘNG CƠ CHỮ THẬP (CROSS) 4 MIỆNG ĐỘC LẬP (W_L x W_R x W_T x W_B)
        // - Clone trực tiếp từ NTT Cross ladder.dwg / NTT Cross cable tray.dwg (Scale 1:1)
        // - Cơ chế 1: Tự nâng cấp Block Tê hiện có -> Chữ Thập khi rẽ/đâm từ phía đối diện (tự hút tâm Tê & gọt khít thân kề)
        // - Cơ chế 2: Tự cắt & chèn Chữ Thập khi vẽ tuyến đi xuyên cắt ngang tuyến chính (cùng cao độ EL)
        // =========================================================================

        private class DetectedExistingTeeHit
        {
            public ObjectId TeeBlockId;
            public Point3d Center;
            public Vector3d BranchDir;   // Hướng nhánh Tê cũ (+X cục bộ của Block Tê)
            public Vector3d MainDir;     // Hướng trục chính (+Y cục bộ của Block Tê)
            public double MainWidth;
            public double BranchWidth;
            public CableTrayType SysType;
            public bool IsLadder;
            public CableTrayParams TeeParams;
            public Color EntityColor;
            public string EntityLayer;
        }

        private class DetectedExistingElbowHit
        {
            public ObjectId ElbowBlockId;
            public Point3d Center;
            public Vector3d Leg1Dir;     // Nhánh 1 (+X cục bộ của Block Co 90°)
            public Vector3d Leg2Dir;     // Nhánh 2 (+Y cục bộ của Block Co 90°)
            public double WidthMm;
            public double FitDist;       // Khoảng từ tâm góc đến miệng nối mỗi nhánh
            public CableTrayType SysType;
            public bool IsLadder;
            public CableTrayParams ElbowParams;
            public Color EntityColor;
            public string EntityLayer;
        }

        private static DetectedExistingElbowHit TryDetectExistingElbowAtPoint(
            Database db,
            Point3d wcsPt,
            CableTrayParams branchParams,
            HashSet<ObjectId> excludeIds = null)
        {
            if (db == null) return null;
            Point3d pt2d = new Point3d(wcsPt.X, wcsPt.Y, 0.0);
            DetectedExistingElbowHit best = null;
            double bestDist = double.MaxValue;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId id in btr)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    if (excludeIds != null && excludeIds.Contains(id)) continue;
                    try
                    {
                        BlockReference bref = tr.GetObject(id, OpenMode.ForRead, false) as BlockReference;
                        if (bref == null || bref.IsErased) continue;

                        string upperName = GetEffectiveBlockName(bref, tr).ToUpperInvariant();
                        if (!upperName.StartsWith("NTT_ELBOW90_")) continue;
                        if (upperName.Contains("UP") || upperName.Contains("DOWN") || upperName.Contains("RISER")) continue;

                        CableTrayType sysType = upperName.Contains("LADDER")
                            ? CableTrayType.Ladder
                            : (upperName.Contains("TRUNKING") ? CableTrayType.Trunking : CableTrayType.Tray);

                        double wMm = 0.0;
                        System.Text.RegularExpressions.Match mw = System.Text.RegularExpressions.Regex.Match(upperName, @"_(\d{2,4})_");
                        if (mw.Success) double.TryParse(mw.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out wMm);

                        CableTrayParams xdataParams;
                        if (!TryReadTmcXData(bref, out xdataParams) || xdataParams == null)
                        {
                            xdataParams = new CableTrayParams
                            {
                                Type = sysType,
                                WidthMm = wMm > 1.0 ? wMm : (branchParams != null ? branchParams.WidthMm : 300.0),
                                HeightMm = branchParams != null ? branchParams.HeightMm : 100.0,
                                ThicknessMm = branchParams != null ? branchParams.ThicknessMm : 1.5,
                                SupportSpacingM = branchParams != null ? branchParams.SupportSpacingM : 1.5,
                                InsertSupports = branchParams == null || branchParams.InsertSupports,
                                AddAnnotations = branchParams == null || branchParams.AddAnnotations,
                                ElevationText = branchParams != null ? branchParams.ElevationText : "+3200mm",
                                StandardLengthM = branchParams != null ? branchParams.StandardLengthM : 2.5,
                                TextHeightMm = branchParams != null ? branchParams.TextHeightMm : 200.0,
                                Material = branchParams != null ? branchParams.Material : CableTrayMaterial.PowderCoatedStd,
                                StdColorHex = branchParams != null ? branchParams.StdColorHex : "#CBD5E1"
                            };
                        }
                        if (wMm <= 1.0) wMm = xdataParams.WidthMm > 1.0 ? xdataParams.WidthMm : 300.0;

                        double halfW = wMm * 0.5;
                        double fitDist = halfW + 150.0;
                        if (upperName.EndsWith("_SQUARE")) fitDist = halfW + 100.0;
                        else
                        {
                            System.Text.RegularExpressions.Match mr = System.Text.RegularExpressions.Regex.Match(upperName, @"_R(\d+)$");
                            if (mr.Success)
                            {
                                double rIn;
                                if (double.TryParse(mr.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out rIn))
                                    fitDist = rIn + halfW + 100.0;
                            }
                        }

                        Point3d center = new Point3d(bref.Position.X, bref.Position.Y, 0.0);
                        double rot = bref.Rotation;
                        Vector3d leg1 = new Vector3d(Math.Cos(rot), Math.Sin(rot), 0.0).GetNormal();
                        double sySign = (bref.ScaleFactors.Y < 0.0) ? -1.0 : 1.0;
                        Vector3d leg2 = new Vector3d(-Math.Sin(rot) * sySign, Math.Cos(rot) * sySign, 0.0).GetNormal();

                        Vector3d rel = pt2d - center;
                        double d1 = rel.DotProduct(leg1);
                        double d2 = rel.DotProduct(leg2);
                        double maxR = fitDist + halfW + 90.0;
                        double dist = pt2d.DistanceTo(center);

                        if (dist <= maxR && Math.Abs(d1) <= fitDist + 80.0 && Math.Abs(d2) <= fitDist + 80.0)
                        {
                            if (dist < bestDist)
                            {
                                bestDist = dist;
                                best = new DetectedExistingElbowHit
                                {
                                    ElbowBlockId = id,
                                    Center = center,
                                    Leg1Dir = leg1,
                                    Leg2Dir = leg2,
                                    WidthMm = wMm,
                                    FitDist = fitDist,
                                    SysType = sysType,
                                    IsLadder = (sysType == CableTrayType.Ladder),
                                    ElbowParams = xdataParams,
                                    EntityColor = bref.Color,
                                    EntityLayer = bref.Layer
                                };
                            }
                        }
                    }
                    catch { }
                }
                tr.Commit();
            }
            return best;
        }

        private static bool UpgradeElbowToTee(
            Document doc,
            DetectedExistingElbowHit elbowHit,
            Vector3d newBranchDir,
            CableTrayParams newBranchParams,
            out Point3d newBranchMouthPt,
            out Vector3d snappedNewDir,
            out string teeSizeSummary)
        {
            newBranchMouthPt = elbowHit != null ? elbowHit.Center : Point3d.Origin;
            snappedNewDir = newBranchDir;
            teeSizeSummary = "";
            if (doc == null || elbowHit == null || newBranchParams == null || newBranchDir.Length < 1e-4) return false;

            Vector3d uNew = newBranchDir.GetNormal();
            double dotOpp1 = uNew.DotProduct(-elbowHit.Leg1Dir);
            double dotOpp2 = uNew.DotProduct(-elbowHit.Leg2Dir);
            if (Math.Max(dotOpp1, dotOpp2) < 0.65) return false;

            Vector3d keepStraightDir = (dotOpp1 >= dotOpp2) ? elbowHit.Leg1Dir : elbowHit.Leg2Dir;
            Vector3d keepBranchDir = (dotOpp1 >= dotOpp2) ? elbowHit.Leg2Dir : elbowHit.Leg1Dir;
            Vector3d newRunDir = (-keepStraightDir).GetNormal();
            snappedNewDir = newRunDir;

            Database db = doc.Database;
            Point3d oldStraightMouth = elbowHit.Center + keepStraightDir * elbowHit.FitDist;
            Point3d oldBranchMouth = elbowHit.Center + keepBranchDir * elbowHit.FitDist;

            DetectedMainTrayHit segStraight = null, segBranch = null;
            Point3d farStraight = oldStraightMouth, farBranch = oldBranchMouth;
            using (Transaction trScan = db.TransactionManager.StartTransaction())
            {
                BlockTable btScan = (BlockTable)trScan.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord msScan = (BlockTableRecord)trScan.GetObject(btScan[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                segStraight = FindAdjacentStraightSegmentAtMouth(msScan, trScan, oldStraightMouth, keepStraightDir, elbowHit.ElbowParams, elbowHit.ElbowBlockId, out farStraight);
                segBranch = FindAdjacentStraightSegmentAtMouth(msScan, trScan, oldBranchMouth, keepBranchDir, elbowHit.ElbowParams, elbowHit.ElbowBlockId, out farBranch);
                trScan.Commit();
            }

            double wMain = (segStraight != null && segStraight.MainWidth > 1.0) ? segStraight.MainWidth : elbowHit.WidthMm;
            double wBranch = (segBranch != null && segBranch.MainWidth > 1.0) ? segBranch.MainWidth : elbowHit.WidthMm;
            double wNew = Math.Max(50.0, newBranchParams.WidthMm);

            double newHalfMain = wBranch * 0.5 + 150.0;
            double newBranchSpan = wMain * 0.5 + 150.0;
            Point3d newStraightMouth = elbowHit.Center + keepStraightDir * newHalfMain;
            Point3d newBranchMouth = elbowHit.Center + keepBranchDir * newBranchSpan;
            newBranchMouthPt = elbowHit.Center + newRunDir * newHalfMain;

            CableTrayType teeSysType = (elbowHit.IsLadder || newBranchParams.Type == CableTrayType.Ladder)
                ? CableTrayType.Ladder
                : (elbowHit.ElbowParams != null ? elbowHit.ElbowParams.Type : elbowHit.SysType);
            double teeRot = Math.Atan2(keepBranchDir.Y, keepBranchDir.X);
            teeSizeSummary = string.Format("W{0:0}/W{1:0}mm", wMain, wBranch);

            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId teeBlockId = EnsureSizedTeeBlockDefinition(db, teeSysType, wMain, wBranch);
                if (teeBlockId.IsNull) return false;

                bool needSegLadder = (segStraight != null && segStraight.IsLadder) || (segBranch != null && segBranch.IsLadder);
                bool needSegTray = (segStraight != null && !segStraight.IsLadder) || (segBranch != null && !segBranch.IsLadder);
                ObjectId ladderTplId = needSegLadder ? EnsureBlockImported(db, "NTT_Ladder", "NTT Ladder.dwg") : ObjectId.Null;
                ObjectId trayTplId = needSegTray ? EnsureBlockImported(db, "NTT_Cable_Tray", "NTT Cable tray.dwg") : ObjectId.Null;
                ObjectId supportBlockId = EnsureBlockImported(db, "NTT_GIADO", "NTT-GIADO.dwg");

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerElecTmc, 30);
                    EnsureLayer(db, tr, LayerElecTmcSupport, 8);
                    EnsureLayer(db, tr, LayerElecTmcCenterline, 8);
                    EnsureLayer(db, tr, LayerElecTmcText, 7);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    int dummySup = 0;
                    if (segStraight != null && Math.Abs(newHalfMain - elbowHit.FitDist) > 1.0)
                    {
                        EraseMainTraySegmentAndAuxiliaries(btr, tr, segStraight);
                        double remain = (farStraight - elbowHit.Center).DotProduct(keepStraightDir) - newHalfMain;
                        if (remain >= 15.0)
                        {
                            CableTrayParams sp = segStraight.MainParams ?? elbowHit.ElbowParams;
                            ObjectId segTpl = segStraight.IsLadder ? ladderTplId : trayTplId;
                            ObjectId supId = (sp != null && sp.InsertSupports) ? supportBlockId : ObjectId.Null;
                            DrawSingleSegmentBlock(btr, tr, farStraight, newStraightMouth, sp, segTpl, segStraight.IsLadder ? 300.0 : 500.0, 300.0, supId, ref dummySup, null);
                        }
                    }

                    if (segBranch != null && Math.Abs(newBranchSpan - elbowHit.FitDist) > 1.0)
                    {
                        EraseMainTraySegmentAndAuxiliaries(btr, tr, segBranch);
                        double remain = (farBranch - elbowHit.Center).DotProduct(keepBranchDir) - newBranchSpan;
                        if (remain >= 15.0)
                        {
                            CableTrayParams bp = segBranch.MainParams ?? elbowHit.ElbowParams;
                            ObjectId segTpl = segBranch.IsLadder ? ladderTplId : trayTplId;
                            ObjectId supId = (bp != null && bp.InsertSupports) ? supportBlockId : ObjectId.Null;
                            DrawSingleSegmentBlock(btr, tr, newBranchMouth, farBranch, bp, segTpl, segBranch.IsLadder ? 300.0 : 500.0, 300.0, supId, ref dummySup, null);
                        }
                    }

                    if (elbowHit.ElbowBlockId.IsValid && !elbowHit.ElbowBlockId.IsErased)
                    {
                        try
                        {
                            DBObject oldObj = tr.GetObject(elbowHit.ElbowBlockId, OpenMode.ForWrite, false);
                            if (oldObj != null && !oldObj.IsErased) oldObj.Erase(true);
                        }
                        catch { }
                    }

                    BlockReference brefTee = new BlockReference(elbowHit.Center, teeBlockId);
                    brefTee.Layer = !string.IsNullOrEmpty(elbowHit.EntityLayer) ? elbowHit.EntityLayer : LayerElecTmc;
                    brefTee.Color = elbowHit.EntityColor != null ? elbowHit.EntityColor : Color.FromColorIndex(ColorMethod.ByAci, 30);
                    brefTee.Rotation = teeRot;
                    brefTee.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    btr.AppendEntity(brefTee);
                    tr.AddNewlyCreatedDBObject(brefTee, true);

                    CableTrayParams stampP = elbowHit.ElbowParams ?? newBranchParams;
                    AttachAttributesToBlockReference(brefTee, teeBlockId, tr, stampP, wMain);
                    StampTmcXData(db, tr, brefTee, stampP);
                    tr.Commit();
                }
            }

            double mainHMm = (elbowHit.ElbowParams != null && elbowHit.ElbowParams.HeightMm > 10.0) ? elbowHit.ElbowParams.HeightMm : newBranchParams.HeightMm;
            if (Math.Abs(wMain - wNew) >= 5.0 || Math.Abs(mainHMm - newBranchParams.HeightMm) >= 5.0)
            {
                CableTrayParams redP = elbowHit.ElbowParams ?? newBranchParams;
                ObjectId redId = InsertTmcReducerAtPoint(doc, newBranchMouthPt, newRunDir, redP, wMain, wNew, mainHMm, newBranchParams.HeightMm);
                if (!redId.IsNull)
                {
                    newBranchMouthPt = newBranchMouthPt + newRunDir * 300.0;
                }
            }
            return true;
        }

        private static bool TryParseSizedTeeBlockName(string upperName, out CableTrayType teeType, out double wMain, out double wBranch)
        {
            teeType = CableTrayType.Tray;
            wMain = 0.0;
            wBranch = 0.0;
            if (string.IsNullOrEmpty(upperName)) return false;
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(
                upperName, @"^NTT_TEE_(TRAY|TRUNKING|LADDER)_(\d+)X(\d+)$");
            if (!m.Success) return false;
            string tag = m.Groups[1].Value;
            teeType = tag == "LADDER" ? CableTrayType.Ladder
                : (tag == "TRUNKING" ? CableTrayType.Trunking : CableTrayType.Tray);
            double.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out wMain);
            double.TryParse(m.Groups[3].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out wBranch);
            return wMain > 1.0 && wBranch > 1.0;
        }

        private static bool IsHorizontalTeeBlockName(string upperName)
        {
            if (string.IsNullOrEmpty(upperName)) return false;
            if (!upperName.Contains("TEE")) return false;
            if (upperName.Contains("VERTICAL") || upperName.Contains("VTEE") || upperName.Contains("MODAY") || upperName.Contains("CROSS"))
                return false;
            return true;
        }

        private static DetectedExistingTeeHit TryDetectExistingTeeAtPoint(
            Database db,
            Point3d wcsPt,
            CableTrayParams branchParams,
            HashSet<ObjectId> excludeIds = null)
        {
            if (db == null) return null;
            Point3d pt2d = new Point3d(wcsPt.X, wcsPt.Y, 0.0);
            DetectedExistingTeeHit best = null;
            double bestScore = double.MaxValue;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId id in btr)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    if (excludeIds != null && excludeIds.Contains(id)) continue;
                    try
                    {
                        BlockReference bref = tr.GetObject(id, OpenMode.ForRead, false) as BlockReference;
                        if (bref == null || bref.IsErased) continue;

                        string upperName = GetEffectiveBlockName(bref, tr).ToUpperInvariant();
                        if (!IsHorizontalTeeBlockName(upperName)) continue;

                        CableTrayType teeType = upperName.Contains("LADDER")
                            ? CableTrayType.Ladder
                            : (upperName.Contains("TRUNKING") ? CableTrayType.Trunking : CableTrayType.Tray);
                        double wMain = 0.0;
                        double wBranch = 0.0;
                        CableTrayType parsedType;
                        if (TryParseSizedTeeBlockName(upperName, out parsedType, out wMain, out wBranch))
                        {
                            teeType = parsedType;
                        }
                        else
                        {
                            if (bref.IsDynamicBlock)
                            {
                                foreach (DynamicBlockReferenceProperty prop in bref.DynamicBlockReferencePropertyCollection)
                                {
                                    if (prop.Value == null) continue;
                                    string pn = (prop.PropertyName ?? "").Trim();
                                    double val;
                                    if (!double.TryParse(prop.Value.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out val) || val <= 1.0)
                                        continue;
                                    if (pn.Equals("Width1", StringComparison.OrdinalIgnoreCase) || pn.Equals("Width", StringComparison.OrdinalIgnoreCase))
                                        wMain = val;
                                    else if (pn.Equals("Width2", StringComparison.OrdinalIgnoreCase) || pn.Equals("Distance2", StringComparison.OrdinalIgnoreCase))
                                        wBranch = val;
                                }
                            }
                        }

                        CableTrayParams xdataParams;
                        if (!TryReadTmcXData(bref, out xdataParams) || xdataParams == null)
                        {
                            xdataParams = new CableTrayParams
                            {
                                Type = teeType,
                                WidthMm = wMain > 1.0 ? wMain : (branchParams != null ? branchParams.WidthMm : 300.0),
                                HeightMm = branchParams != null ? branchParams.HeightMm : 100.0,
                                ThicknessMm = branchParams != null ? branchParams.ThicknessMm : 1.5,
                                SupportSpacingM = branchParams != null ? branchParams.SupportSpacingM : 1.5,
                                InsertSupports = branchParams == null || branchParams.InsertSupports,
                                AddAnnotations = branchParams == null || branchParams.AddAnnotations,
                                ElevationText = branchParams != null ? branchParams.ElevationText : "+3.20m",
                                StandardLengthM = branchParams != null ? branchParams.StandardLengthM : 2.5,
                                TextHeightMm = branchParams != null ? branchParams.TextHeightMm : 200.0,
                                Material = branchParams != null ? branchParams.Material : CableTrayMaterial.PowderCoatedStd,
                                StdColorHex = branchParams != null ? branchParams.StdColorHex : "#CBD5E1"
                            };
                        }

                        if (wMain <= 1.0) wMain = xdataParams.WidthMm > 1.0 ? xdataParams.WidthMm : 300.0;
                        if (wBranch <= 1.0) wBranch = wMain;

                        Point3d center = new Point3d(bref.Position.X, bref.Position.Y, 0.0);
                        Vector3d branchDir = new Vector3d(Math.Cos(bref.Rotation), Math.Sin(bref.Rotation), 0.0).GetNormal();
                        Vector3d mainDir = new Vector3d(-branchDir.Y, branchDir.X, 0.0).GetNormal();

                        Vector3d rel = pt2d - center;
                        double dAlongMain = rel.DotProduct(mainDir);
                        double dAlongBranch = rel.DotProduct(branchDir);
                        double halfTrunkSpan = wBranch / 2.0 + 150.0;
                        double halfMainW = wMain / 2.0;

                        // Tự hút tâm Tê khi bấm trong phạm vi thân Tê (A3)
                        if (Math.Abs(dAlongMain) > halfTrunkSpan + 80.0) continue;
                        double edgeTol = Math.Max(140.0, wMain * 0.45);
                        if (dAlongBranch < -(halfMainW + edgeTol) || dAlongBranch > (halfMainW + 80.0)) continue;

                        Point3d oppEdgePt = center - branchDir * halfMainW;
                        double score = pt2d.DistanceTo(oppEdgePt);
                        if (score < bestScore)
                        {
                            bestScore = score;
                            best = new DetectedExistingTeeHit
                            {
                                TeeBlockId = bref.ObjectId,
                                Center = center,
                                BranchDir = branchDir,
                                MainDir = mainDir,
                                MainWidth = wMain,
                                BranchWidth = wBranch,
                                SysType = teeType,
                                IsLadder = (teeType == CableTrayType.Ladder),
                                TeeParams = xdataParams,
                                EntityColor = bref.Color,
                                EntityLayer = bref.Layer
                            };
                        }
                    }
                    catch { }
                }
                tr.Commit();
            }
            return best;
        }

        private static string GetSizedCrossBlockName(CableTrayType type, double wL, double wR, double wT, double wB)
        {
            int iL = (int)Math.Round(Math.Max(50.0, wL));
            int iR = (int)Math.Round(Math.Max(50.0, wR));
            int iT = (int)Math.Round(Math.Max(50.0, wT));
            int iB = (int)Math.Round(Math.Max(50.0, wB));
            string sysTag = type == CableTrayType.Ladder ? "Ladder"
                : (type == CableTrayType.Trunking ? "Trunking" : "Tray");
            return string.Format("NTT_Cross_{0}_{1}x{2}x{3}x{4}", sysTag, iL, iR, iT, iB);
        }

        private static Point2d StretchCrossPoint2d(Point2d pt, bool isLadder, double wL, double wR, double wT, double wB)
        {
            double hL = wL / 2.0;
            double hR = wR / 2.0;
            double hT = wT / 2.0;
            double hB = wB / 2.0;
            double xAbs = Math.Max(hT, hB) + 150.0;
            double yAbs = Math.Max(hL, hR) + 150.0;

            double ax = Math.Abs(pt.X);
            double ay = Math.Abs(pt.Y);
            double sx = (pt.X > 1e-6) ? 1.0 : ((pt.X < -1e-6) ? -1.0 : 0.0);
            double sy = (pt.Y > 1e-6) ? 1.0 : ((pt.Y < -1e-6) ? -1.0 : 0.0);

            if (sx == 0.0 && sy == 0.0) return pt;

            // Điểm nằm đúng trên trục đối xứng (VD: DBPoint đầu miệng nối tại ±300,0 hoặc 0,±300)
            if (sx == 0.0)
            {
                double nyAxis = (Math.Abs(ay - 300.0) < 1.5) ? yAbs : ay;
                return new Point2d(0.0, sy * nyAxis);
            }
            if (sy == 0.0)
            {
                double nxAxis = (Math.Abs(ax - 300.0) < 1.5) ? xAbs : ax;
                return new Point2d(sx * nxAxis, 0.0);
            }

            double hh = (sx > 0.0) ? hR : hL;
            double hv = (sy > 0.0) ? hT : hB;
            double nx = ax;
            double ny = ay;

            if (isLadder)
            {
                double fh = 20.0 * (((sx > 0.0) ? wR : wL) / 300.0);
                double fv = 20.0 * (((sy > 0.0) ? wT : wB) / 300.0);
                double favg = 0.5 * (fh + fv);
                double sqrt2 = 1.41421356237;

                if (Math.Abs(ax - 300.0) < 1.5) nx = xAbs;
                else if (Math.Abs(ax - 248.0) < 1.5) nx = xAbs - 52.0;
                else if (Math.Abs(ax - 228.0) < 1.5) nx = xAbs - 72.0;
                else if (Math.Abs(ax - 200.0) < 1.5) nx = hv + 50.0;
                else if (Math.Abs(ax - 191.716) < 2.0) nx = hv + 50.0 + fh - sqrt2 * favg;
                else if (Math.Abs(ax - 150.0) < 1.5) nx = hv;
                else if (Math.Abs(ax - 130.0) < 1.5) nx = hv - fv;
                else if (ax < 25.0) nx = ax;
                else nx = ax + (hv - 150.0);

                if (Math.Abs(ay - 300.0) < 1.5) ny = yAbs;
                else if (Math.Abs(ay - 248.0) < 1.5) ny = yAbs - 52.0;
                else if (Math.Abs(ay - 228.0) < 1.5) ny = yAbs - 72.0;
                else if (Math.Abs(ay - 200.0) < 1.5) ny = hh + 50.0;
                else if (Math.Abs(ay - 191.716) < 2.0) ny = hh + 50.0 + fv - sqrt2 * favg;
                else if (Math.Abs(ay - 150.0) < 1.5) ny = hh;
                else if (Math.Abs(ay - 130.0) < 1.5) ny = hh - fh;
                else if (ay < 25.0) ny = ay;
                else ny = ay + (hh - 150.0);
            }
            else
            {
                const double d45 = 4.1421356237; // 10 * (sqrt(2) - 1) cho nẹp 10mm Khay/Máng
                if (Math.Abs(ax - 300.0) < 1.5) nx = xAbs;
                else if (Math.Abs(ax - 295.0) < 1.5) nx = xAbs - 5.0;
                else if (Math.Abs(ax - 200.0) < 1.5) nx = hv + 50.0;
                else if (Math.Abs(ax - 195.858) < 2.0) nx = hv + 50.0 - d45;
                else if (Math.Abs(ax - 150.0) < 1.5) nx = hv;
                else if (Math.Abs(ax - 145.0) < 1.5) nx = hv - 5.0;
                else if (Math.Abs(ax - 140.0) < 1.5) nx = hv - 10.0;
                else nx = ax + (hv - 150.0);

                if (Math.Abs(ay - 300.0) < 1.5) ny = yAbs;
                else if (Math.Abs(ay - 295.0) < 1.5) ny = yAbs - 5.0;
                else if (Math.Abs(ay - 200.0) < 1.5) ny = hh + 50.0;
                else if (Math.Abs(ay - 195.858) < 2.0) ny = hh + 50.0 - d45;
                else if (Math.Abs(ay - 150.0) < 1.5) ny = hh;
                else if (Math.Abs(ay - 145.0) < 1.5) ny = hh - 5.0;
                else if (Math.Abs(ay - 140.0) < 1.5) ny = hh - 10.0;
                else ny = ay + (hh - 150.0);
            }

            return new Point2d(sx * nx, sy * ny);
        }

        private static Point3d StretchCrossPoint3d(Point3d pt, bool isLadder, double wL, double wR, double wT, double wB)
        {
            Point2d p2 = StretchCrossPoint2d(new Point2d(pt.X, pt.Y), isLadder, wL, wR, wT, wB);
            return new Point3d(p2.X, p2.Y, pt.Z);
        }

        /// <summary>
        /// Clone Block Chữ Thập gốc từ thư viện DWG (NTT Cross cable tray.dwg / NTT Cross ladder.dwg)
        /// sang định danh 4 miệng độc lập (NTT_Cross_{Tray|Trunking|Ladder}_{wL}x{wR}x{wT}x{wB}, Scale 1:1)
        /// và tự co dãn hình học chuẩn xác giữ nguyên góc vát 45° 50mm, cổ nối >= 100mm và độ dày nẹp/thành thang.
        /// </summary>
        private static ObjectId EnsureSizedCrossBlockDefinition(Database targetDb, CableTrayType type, double wL, double wR, double wT, double wB)
        {
            if (targetDb == null) return ObjectId.Null;

            double cwL = Math.Max(50.0, wL);
            double cwR = Math.Max(50.0, wR);
            double cwT = Math.Max(50.0, wT);
            double cwB = Math.Max(50.0, wB);
            string sizedName = GetSizedCrossBlockName(type, cwL, cwR, cwT, cwB);

            ObjectId reuseExistingId = ObjectId.Null;
            using (Transaction trCheck = targetDb.TransactionManager.StartTransaction())
            {
                BlockTable btCheck = (BlockTable)trCheck.GetObject(targetDb.BlockTableId, OpenMode.ForRead);
                if (btCheck.Has(sizedName))
                {
                    ObjectId existingId = btCheck[sizedName];
                    if (existingId.IsValid && !existingId.IsErased)
                    {
                        BlockTableRecord existingBtr = trCheck.GetObject(existingId, OpenMode.ForRead, false) as BlockTableRecord;
                        int entCount = 0;
                        if (existingBtr != null && !existingBtr.IsErased)
                        {
                            foreach (ObjectId eid in existingBtr)
                            {
                                if (eid.IsValid && !eid.IsErased) entCount++;
                                if (entCount > 2) break;
                            }
                        }
                        if (entCount > 2)
                        {
                            trCheck.Commit();
                            return existingId;
                        }
                        if (existingBtr != null && !existingBtr.IsErased)
                        {
                            reuseExistingId = existingId;
                        }
                    }
                }
                trCheck.Commit();
            }

            bool isLadder = (type == CableTrayType.Ladder);
            string crossFile = isLadder ? "NTT Cross ladder.dwg" : "NTT Cross cable tray.dwg";
            string importBlockName = !reuseExistingId.IsNull
                ? ("__TMP_CROSS_" + Guid.NewGuid().ToString("N"))
                : sizedName;

            ObjectId importedBtrId = EnsureBlockImported(targetDb, importBlockName, crossFile, true);
            if (importedBtrId.IsNull) return ObjectId.Null;

            ObjectId newBtrId = importedBtrId;
            if (!reuseExistingId.IsNull && reuseExistingId != importedBtrId)
            {
                using (Transaction trCopy = targetDb.TransactionManager.StartTransaction())
                {
                    BlockTableRecord destBtr = trCopy.GetObject(reuseExistingId, OpenMode.ForWrite, false) as BlockTableRecord;
                    BlockTableRecord srcBtr = trCopy.GetObject(importedBtrId, OpenMode.ForRead, false) as BlockTableRecord;
                    if (destBtr != null && !destBtr.IsErased && srcBtr != null && !srcBtr.IsErased)
                    {
                        List<ObjectId> oldChildIds = new List<ObjectId>();
                        foreach (ObjectId oldEid in destBtr)
                            if (oldEid.IsValid && !oldEid.IsErased) oldChildIds.Add(oldEid);
                        for (int k = 0; k < oldChildIds.Count; k++)
                        {
                            try
                            {
                                DBObject oldChild = trCopy.GetObject(oldChildIds[k], OpenMode.ForWrite, false);
                                if (oldChild != null && !oldChild.IsErased) oldChild.Erase(true);
                            }
                            catch { }
                        }
                        foreach (ObjectId srcEid in srcBtr)
                        {
                            if (!srcEid.IsValid || srcEid.IsErased) continue;
                            Entity srcEnt = trCopy.GetObject(srcEid, OpenMode.ForRead, false) as Entity;
                            if (srcEnt == null || srcEnt.IsErased) continue;
                            Entity cloneEnt = srcEnt.Clone() as Entity;
                            if (cloneEnt == null) continue;
                            destBtr.AppendEntity(cloneEnt);
                            trCopy.AddNewlyCreatedDBObject(cloneEnt, true);
                        }
                        try
                        {
                            srcBtr.UpgradeOpen();
                            srcBtr.Erase(true);
                        }
                        catch { }
                        newBtrId = reuseExistingId;
                    }
                    trCopy.Commit();
                }
            }

            using (Transaction tr = targetDb.TransactionManager.StartTransaction())
            {
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(newBtrId, OpenMode.ForWrite);

                // Gỡ bỏ dữ liệu Dynamic Block cũ (nếu có) để hình học 4 miệng cố định chuẩn xác Scale 1:1
                try
                {
                    if (!btr.ExtensionDictionary.IsNull)
                    {
                        DBDictionary extDict = tr.GetObject(btr.ExtensionDictionary, OpenMode.ForWrite) as DBDictionary;
                        if (extDict != null && extDict.Contains("ACAD_ENHANCEDBLOCK"))
                        {
                            extDict.Remove("ACAD_ENHANCEDBLOCK");
                        }
                    }
                }
                catch { }

                foreach (ObjectId entId in btr)
                {
                    if (!entId.IsValid || entId.IsErased) continue;
                    Entity ent = tr.GetObject(entId, OpenMode.ForWrite) as Entity;
                    if (ent == null) continue;

                    if (ent is Polyline)
                    {
                        Polyline pl = (Polyline)ent;
                        int nVerts = pl.NumberOfVertices;
                        for (int i = 0; i < nVerts; i++)
                        {
                            Point2d oldPt = pl.GetPoint2dAt(i);
                            pl.SetPointAt(i, StretchCrossPoint2d(oldPt, isLadder, cwL, cwR, cwT, cwB));
                        }
                    }
                    else if (ent is Line)
                    {
                        Line ln = (Line)ent;
                        ln.StartPoint = StretchCrossPoint3d(ln.StartPoint, isLadder, cwL, cwR, cwT, cwB);
                        ln.EndPoint = StretchCrossPoint3d(ln.EndPoint, isLadder, cwL, cwR, cwT, cwB);
                    }
                    else if (ent is DBPoint)
                    {
                        DBPoint ptEnt = (DBPoint)ent;
                        ptEnt.Position = StretchCrossPoint3d(ptEnt.Position, isLadder, cwL, cwR, cwT, cwB);
                    }
                    else if (ent is Arc)
                    {
                        Arc arc = (Arc)ent;
                        arc.Center = StretchCrossPoint3d(arc.Center, isLadder, cwL, cwR, cwT, cwB);
                    }
                    else if (ent is Circle)
                    {
                        Circle cir = (Circle)ent;
                        cir.Center = StretchCrossPoint3d(cir.Center, isLadder, cwL, cwR, cwT, cwB);
                    }
                }

                tr.Commit();
            }

            return newBtrId;
        }

        private static void EraseMainTraySegmentAndAuxiliaries(BlockTableRecord btr, Transaction tr, DetectedMainTrayHit seg)
        {
            if (btr == null || tr == null || seg == null) return;
            List<ObjectId> toErase = new List<ObjectId>();
            if (seg.MainBlockId.IsValid && !seg.MainBlockId.IsErased) toErase.Add(seg.MainBlockId);

            foreach (ObjectId id in btr)
            {
                if (!id.IsValid || id.IsErased || id == seg.MainBlockId) continue;
                Entity ent = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                if (ent == null || ent.IsErased) continue;

                if (ent is Line && string.Equals(ent.Layer, LayerElecTmcCenterline, StringComparison.OrdinalIgnoreCase))
                {
                    Line ln = (Line)ent;
                    Point3d p1 = new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0.0);
                    Point3d p2 = new Point3d(ln.EndPoint.X, ln.EndPoint.Y, 0.0);
                    bool matchFwd = p1.DistanceTo(seg.MainStart) < 15.0 && p2.DistanceTo(seg.MainEnd) < 15.0;
                    bool matchRev = p2.DistanceTo(seg.MainStart) < 15.0 && p1.DistanceTo(seg.MainEnd) < 15.0;
                    if (matchFwd || matchRev) toErase.Add(id);
                }
                else if (ent is MText && string.Equals(ent.Layer, LayerElecTmcText, StringComparison.OrdinalIgnoreCase))
                {
                    MText mt = (MText)ent;
                    Point3d mtPt = new Point3d(mt.Location.X, mt.Location.Y, 0.0);
                    Vector3d relMt = mtPt - seg.MainStart;
                    double mtAlong = relMt.DotProduct(seg.MainDir);
                    double mtPerp = Math.Abs(relMt.DotProduct(seg.MainNormal));
                    double mtCos = Math.Abs(Math.Cos(mt.Rotation) * seg.MainDir.X + Math.Sin(mt.Rotation) * seg.MainDir.Y);
                    if (mtCos > 0.90 && mtPerp <= (seg.MainWidth * 0.5 + 450.0) && mtAlong >= -50.0 && mtAlong <= seg.MainLength + 50.0)
                    {
                        toErase.Add(id);
                    }
                }
                else if (ent is BlockReference && string.Equals(ent.Layer, LayerElecTmcSupport, StringComparison.OrdinalIgnoreCase))
                {
                    BlockReference supBr = (BlockReference)ent;
                    Point3d supPt = new Point3d(supBr.Position.X, supBr.Position.Y, 0.0);
                    Vector3d relSup = supPt - seg.MainStart;
                    double sAlong = relSup.DotProduct(seg.MainDir);
                    double sPerp = Math.Abs(relSup.DotProduct(seg.MainNormal));
                    if (sPerp < seg.MainWidth * 0.6 && sAlong >= -20.0 && sAlong <= seg.MainLength + 20.0)
                    {
                        toErase.Add(id);
                    }
                }
            }

            for (int k = 0; k < toErase.Count; k++)
            {
                ObjectId eid = toErase[k];
                if (!eid.IsValid || eid.IsErased) continue;
                try
                {
                    DBObject obj = tr.GetObject(eid, OpenMode.ForWrite, false);
                    if (obj != null && !obj.IsErased) obj.Erase(true);
                }
                catch { }
            }
        }

        private static DetectedMainTrayHit FindAdjacentStraightSegmentAtMouth(
            BlockTableRecord btr,
            Transaction tr,
            Point3d mouthPt,
            Vector3d outwardDir,
            CableTrayParams fallbackParams,
            ObjectId excludeId,
            out Point3d farEndpoint)
        {
            farEndpoint = mouthPt;
            DetectedMainTrayHit best = null;
            double bestDist = 45.0;

            foreach (ObjectId id in btr)
            {
                if (!id.IsValid || id.IsErased || id == excludeId) continue;
                BlockReference bref = tr.GetObject(id, OpenMode.ForRead, false) as BlockReference;
                if (bref == null || bref.IsErased) continue;

                DetectedMainTrayHit seg;
                if (!TryExtractMainTraySegment(bref, tr, fallbackParams, out seg)) continue;

                double colinear = Math.Abs(seg.MainDir.DotProduct(outwardDir));
                if (colinear < 0.92) continue;

                double dStart = seg.MainStart.DistanceTo(mouthPt);
                double dEnd = seg.MainEnd.DistanceTo(mouthPt);
                if (dStart < bestDist && (seg.MainEnd - mouthPt).DotProduct(outwardDir) > 10.0)
                {
                    bestDist = dStart;
                    best = seg;
                    farEndpoint = seg.MainEnd;
                }
                else if (dEnd < bestDist && (seg.MainStart - mouthPt).DotProduct(outwardDir) > 10.0)
                {
                    bestDist = dEnd;
                    best = seg;
                    farEndpoint = seg.MainStart;
                }
            }
            return best;
        }

        /// <summary>
        /// Nâng cấp Block Tê hiện có thành Block Chữ Thập 4 miệng độc lập (W_L x W_R x W_T x W_B),
        /// tự đo bề rộng thực tế của 3 nhánh xung quanh và tự gọt/nối lại các đoạn thân thẳng kề nếu kích thước miệng thay đổi.
        /// </summary>
        private static bool UpgradeTeeToCross(
            Document doc,
            DetectedExistingTeeHit teeHit,
            CableTrayParams newBranchParams,
            out Point3d newBranchMouthPt,
            out string crossSizeSummary)
        {
            newBranchMouthPt = teeHit != null ? teeHit.Center : Point3d.Origin;
            crossSizeSummary = "";
            if (doc == null || teeHit == null || newBranchParams == null) return false;

            Database db = doc.Database;
            // Hệ trục cục bộ Chữ Thập:
            // +Y = BranchDir (nhánh Tê cũ - Top), -Y = -BranchDir (nhánh mới - Bottom),
            // +X = -MainDir (phải - Right), -X = +MainDir (trái - Left) => thuận quy tắc bàn tay phải 100%
            Vector3d crossX = (-teeHit.MainDir).GetNormal();
            Vector3d crossY = teeHit.BranchDir.GetNormal();
            double rotCross = Math.Atan2(crossX.Y, crossX.X);

            double oldHalfSpanX = teeHit.BranchWidth / 2.0 + 150.0;
            double oldTopY = teeHit.MainWidth / 2.0 + 150.0;

            Point3d oldLeftMouth = teeHit.Center - crossX * oldHalfSpanX;
            Point3d oldRightMouth = teeHit.Center + crossX * oldHalfSpanX;
            Point3d oldTopMouth = teeHit.Center + crossY * oldTopY;

            // Quét 3 nhánh thẳng đang nối với Tê cũ để đọc kích thước thực tế từng miệng W_L, W_R, W_T
            DetectedMainTrayHit leftSeg = null, rightSeg = null, topSeg = null;
            Point3d leftFar = oldLeftMouth, rightFar = oldRightMouth, topFar = oldTopMouth;

            using (Transaction trScan = db.TransactionManager.StartTransaction())
            {
                BlockTable btScan = (BlockTable)trScan.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord msScan = (BlockTableRecord)trScan.GetObject(btScan[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                leftSeg = FindAdjacentStraightSegmentAtMouth(msScan, trScan, oldLeftMouth, -crossX, teeHit.TeeParams, teeHit.TeeBlockId, out leftFar);
                rightSeg = FindAdjacentStraightSegmentAtMouth(msScan, trScan, oldRightMouth, crossX, teeHit.TeeParams, teeHit.TeeBlockId, out rightFar);
                topSeg = FindAdjacentStraightSegmentAtMouth(msScan, trScan, oldTopMouth, crossY, teeHit.TeeParams, teeHit.TeeBlockId, out topFar);
                trScan.Commit();
            }

            double wL = (leftSeg != null && leftSeg.MainWidth > 1.0) ? leftSeg.MainWidth : teeHit.MainWidth;
            double wR = (rightSeg != null && rightSeg.MainWidth > 1.0) ? rightSeg.MainWidth : teeHit.MainWidth;
            double wT = (topSeg != null && topSeg.MainWidth > 1.0) ? topSeg.MainWidth : teeHit.BranchWidth;
            double wB = Math.Max(50.0, newBranchParams.WidthMm);

            double newHalfSpanX = Math.Max(wT, wB) / 2.0 + 150.0;
            double newHalfSpanY = Math.Max(wL, wR) / 2.0 + 150.0;

            Point3d newLeftMouth = teeHit.Center - crossX * newHalfSpanX;
            Point3d newRightMouth = teeHit.Center + crossX * newHalfSpanX;
            Point3d newTopMouth = teeHit.Center + crossY * newHalfSpanY;
            newBranchMouthPt = teeHit.Center - crossY * newHalfSpanY;

            bool useLadderCross = teeHit.IsLadder || (newBranchParams.Type == CableTrayType.Ladder);
            CableTrayType crossSysType = useLadderCross
                ? CableTrayType.Ladder
                : (teeHit.TeeParams != null ? teeHit.TeeParams.Type : teeHit.SysType);

            crossSizeSummary = string.Format("L{0:0}×R{1:0}×T{2:0}×B{3:0}mm", wL, wR, wT, wB);

            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId crossBlockId = EnsureSizedCrossBlockDefinition(db, crossSysType, wL, wR, wT, wB);
                if (crossBlockId.IsNull) return false;

                bool needSegLadder = (leftSeg != null && leftSeg.IsLadder) || (rightSeg != null && rightSeg.IsLadder) || (topSeg != null && topSeg.IsLadder);
                bool needSegTray = (leftSeg != null && !leftSeg.IsLadder) || (rightSeg != null && !rightSeg.IsLadder) || (topSeg != null && !topSeg.IsLadder);
                ObjectId ladderTplId = needSegLadder ? EnsureBlockImported(db, "NTT_Ladder", "NTT Ladder.dwg") : ObjectId.Null;
                ObjectId trayTplId = needSegTray ? EnsureBlockImported(db, "NTT_Cable_Tray", "NTT Cable tray.dwg") : ObjectId.Null;
                ObjectId supportBlockId = EnsureBlockImported(db, "NTT_GIADO", "NTT-GIADO.dwg");

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerElecTmc, 30);
                    EnsureLayer(db, tr, LayerElecTmcSupport, 8);
                    EnsureLayer(db, tr, LayerElecTmcCenterline, 8);
                    EnsureLayer(db, tr, LayerElecTmcText, 7);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    // 1. Gọt hoặc nối khít lại 3 đoạn thân thẳng kề nếu kích thước miệng Chữ Thập thay đổi so với Tê cũ
                    int dummySup = 0;
                    if (leftSeg != null && Math.Abs(newHalfSpanX - oldHalfSpanX) > 1.0)
                    {
                        EraseMainTraySegmentAndAuxiliaries(btr, tr, leftSeg);
                        double remain = (leftFar - teeHit.Center).DotProduct(-crossX) - newHalfSpanX;
                        if (remain >= 15.0)
                        {
                            CableTrayParams lp = leftSeg.MainParams ?? teeHit.TeeParams;
                            if (newBranchParams.TextHeightMm > 0.5) lp.TextHeightMm = newBranchParams.TextHeightMm;
                            ObjectId segTpl = leftSeg.IsLadder ? ladderTplId : trayTplId;
                            ObjectId supId = (lp != null && lp.InsertSupports) ? supportBlockId : ObjectId.Null;
                            DrawSingleSegmentBlock(btr, tr, leftFar, newLeftMouth, lp, segTpl, leftSeg.IsLadder ? 300.0 : 500.0, 300.0, supId, ref dummySup, null);
                        }
                    }

                    if (rightSeg != null && Math.Abs(newHalfSpanX - oldHalfSpanX) > 1.0)
                    {
                        EraseMainTraySegmentAndAuxiliaries(btr, tr, rightSeg);
                        double remain = (rightFar - teeHit.Center).DotProduct(crossX) - newHalfSpanX;
                        if (remain >= 15.0)
                        {
                            CableTrayParams rp = rightSeg.MainParams ?? teeHit.TeeParams;
                            if (newBranchParams.TextHeightMm > 0.5) rp.TextHeightMm = newBranchParams.TextHeightMm;
                            ObjectId segTpl = rightSeg.IsLadder ? ladderTplId : trayTplId;
                            ObjectId supId = (rp != null && rp.InsertSupports) ? supportBlockId : ObjectId.Null;
                            DrawSingleSegmentBlock(btr, tr, newRightMouth, rightFar, rp, segTpl, rightSeg.IsLadder ? 300.0 : 500.0, 300.0, supId, ref dummySup, null);
                        }
                    }

                    if (topSeg != null && Math.Abs(newHalfSpanY - oldTopY) > 1.0)
                    {
                        EraseMainTraySegmentAndAuxiliaries(btr, tr, topSeg);
                        double remain = (topFar - teeHit.Center).DotProduct(crossY) - newHalfSpanY;
                        if (remain >= 15.0)
                        {
                            CableTrayParams tp = topSeg.MainParams ?? teeHit.TeeParams;
                            if (newBranchParams.TextHeightMm > 0.5) tp.TextHeightMm = newBranchParams.TextHeightMm;
                            ObjectId segTpl = topSeg.IsLadder ? ladderTplId : trayTplId;
                            ObjectId supId = (tp != null && tp.InsertSupports) ? supportBlockId : ObjectId.Null;
                            DrawSingleSegmentBlock(btr, tr, newTopMouth, topFar, tp, segTpl, topSeg.IsLadder ? 300.0 : 500.0, 300.0, supId, ref dummySup, null);
                        }
                    }

                    // 2. Xóa Block Tê cũ & chèn Block Chữ Thập 4 miệng độc lập ngay đúng tâm Tê
                    if (teeHit.TeeBlockId.IsValid && !teeHit.TeeBlockId.IsErased)
                    {
                        try
                        {
                            DBObject oldTeeObj = tr.GetObject(teeHit.TeeBlockId, OpenMode.ForWrite, false);
                            if (oldTeeObj != null && !oldTeeObj.IsErased) oldTeeObj.Erase(true);
                        }
                        catch { }
                    }

                    BlockReference brefCross = new BlockReference(teeHit.Center, crossBlockId);
                    brefCross.Layer = !string.IsNullOrEmpty(teeHit.EntityLayer) ? teeHit.EntityLayer : LayerElecTmc;
                    brefCross.Color = teeHit.EntityColor != null ? teeHit.EntityColor : Color.FromColorIndex(ColorMethod.ByAci, 30);
                    brefCross.Rotation = rotCross;
                    brefCross.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);

                    btr.AppendEntity(brefCross);
                    tr.AddNewlyCreatedDBObject(brefCross, true);

                    CableTrayParams stampP = teeHit.TeeParams ?? newBranchParams;
                    AttachAttributesToBlockReference(brefCross, crossBlockId, tr, stampP, Math.Max(wL, wR));
                    StampTmcXData(db, tr, brefCross, stampP);

                    tr.Commit();
                }
            }

            // Tự động gắn Nối giảm chiều cao H nếu nhánh mới khác chiều cao H với trục chính
            double mainHMm = (teeHit.TeeParams != null && teeHit.TeeParams.HeightMm > 10.0) ? teeHit.TeeParams.HeightMm : newBranchParams.HeightMm;
            if (Math.Abs(mainHMm - newBranchParams.HeightMm) >= 5.0)
            {
                if (teeHit.TeeParams != null && !string.IsNullOrEmpty(teeHit.TeeParams.ElevationText))
                {
                    newBranchParams.ElevationText = teeHit.TeeParams.ElevationText;
                }
                ObjectId hRedId = InsertTmcHeightReducerAtPoint(doc, newBranchMouthPt, -crossY, newBranchParams,
                    wB, mainHMm, wB, newBranchParams.HeightMm);
                if (!hRedId.IsNull)
                {
                    newBranchMouthPt = newBranchMouthPt + (-crossY) * 220.0;
                }
            }

            return true;
        }

        private class CrossingMainTrayHit
        {
            public DetectedMainTrayHit MainHit;
            public Point3d CrossCenter;
            public double DistAlongSegment;
            public double ProjectedAlongMain;
        }

        private static List<CrossingMainTrayHit> FindCrossingMainTraysAlongSegment(
            Database db,
            Point3d segA,
            Point3d segB,
            CableTrayParams drawParams,
            HashSet<ObjectId> excludeIds)
        {
            List<CrossingMainTrayHit> hits = new List<CrossingMainTrayHit>();
            if (db == null || drawParams == null) return hits;

            Point3d a2 = new Point3d(segA.X, segA.Y, 0.0);
            Point3d b2 = new Point3d(segB.X, segB.Y, 0.0);
            Vector3d vSeg = b2 - a2;
            double lenSeg = vSeg.Length;
            if (lenSeg < 350.0) return hits;
            Vector3d dSeg = vSeg.GetNormal();
            string curElev = drawParams.ElevationText ?? "";

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId id in btr)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    if (excludeIds != null && excludeIds.Contains(id)) continue;
                    try
                    {
                        BlockReference bref = tr.GetObject(id, OpenMode.ForRead, false) as BlockReference;
                        if (bref == null || bref.IsErased) continue;

                        DetectedMainTrayHit mainSeg;
                        if (!TryExtractMainTraySegment(bref, tr, drawParams, out mainSeg)) continue;

                        string mainElev = (mainSeg.MainParams != null) ? (mainSeg.MainParams.ElevationText ?? "") : "";
                        if (!AreSameElevation(mainElev, curElev)) continue;

                        // Kiểm tra giao gần vuông góc (70°..110°)
                        double dot = Math.Abs(dSeg.DotProduct(mainSeg.MainDir));
                        if (dot > 0.35) continue;

                        // Giải giao điểm 2 đoạn thẳng 2D: a2 + t*dSeg = mainStart + u*mainDir
                        double denom = dSeg.X * mainSeg.MainDir.Y - dSeg.Y * mainSeg.MainDir.X;
                        if (Math.Abs(denom) < 1e-6) continue;

                        double rx = mainSeg.MainStart.X - a2.X;
                        double ry = mainSeg.MainStart.Y - a2.Y;
                        double t = (rx * mainSeg.MainDir.Y - ry * mainSeg.MainDir.X) / denom;
                        double u = (rx * dSeg.Y - ry * dSeg.X) / denom;

                        double minMouthY = mainSeg.MainWidth / 2.0 + 155.0;
                        double minMainMargin = 15.0;
                        if (t > minMouthY && t < lenSeg - minMouthY &&
                            u > minMainMargin && u < mainSeg.MainLength - minMainMargin)
                        {
                            Point3d interPt = a2 + dSeg * t;
                            hits.Add(new CrossingMainTrayHit
                            {
                                MainHit = mainSeg,
                                CrossCenter = interPt,
                                DistAlongSegment = t,
                                ProjectedAlongMain = u
                            });
                        }
                    }
                    catch { }
                }
                tr.Commit();
            }

            hits.Sort(delegate(CrossingMainTrayHit h1, CrossingMainTrayHit h2)
            {
                return h1.DistAlongSegment.CompareTo(h2.DistAlongSegment);
            });
            return hits;
        }

        private static bool InsertCrossingCrossAndSplitMainRun(
            Document doc,
            CrossingMainTrayHit crossHit,
            CableTrayParams drawParams,
            Vector3d drawDir,
            out Point3d entryMouthPt,
            out Point3d exitMouthPt)
        {
            entryMouthPt = crossHit != null ? crossHit.CrossCenter : Point3d.Origin;
            exitMouthPt = entryMouthPt;
            if (doc == null || crossHit == null || crossHit.MainHit == null || drawParams == null) return false;

            Database db = doc.Database;
            DetectedMainTrayHit hit = crossHit.MainHit;
            double wMain = Math.Max(50.0, hit.MainWidth);
            double wDraw = Math.Max(50.0, drawParams.WidthMm);

            double halfTrunkCut = wDraw / 2.0 + 150.0;
            double halfCrossBranch = wMain / 2.0 + 150.0;

            // Hướng trục vuông góc với tuyến chính theo chiều tuyến đang vẽ
            double signPerp = (drawDir.DotProduct(hit.MainNormal) >= 0.0) ? 1.0 : -1.0;
            Vector3d perpDir = hit.MainNormal * signPerp;

            entryMouthPt = crossHit.CrossCenter - perpDir * halfCrossBranch;
            exitMouthPt = crossHit.CrossCenter + perpDir * halfCrossBranch;

            bool useLadderCross = hit.IsLadder || (drawParams.Type == CableTrayType.Ladder);
            CableTrayType crossSysType = useLadderCross
                ? CableTrayType.Ladder
                : (hit.MainParams != null ? hit.MainParams.Type : drawParams.Type);

            string mainSegFile = hit.IsLadder ? "NTT Ladder.dwg" : "NTT Cable tray.dwg";
            string mainSegName = hit.IsLadder ? "NTT_Ladder" : "NTT_Cable_Tray";
            double mainBaseLen = hit.IsLadder ? 300.0 : 500.0;

            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId crossBlockId = EnsureSizedCrossBlockDefinition(db, crossSysType, wMain, wMain, wDraw, wDraw);
                if (crossBlockId.IsNull) return false;

                ObjectId mainSegBlockId = EnsureBlockImported(db, mainSegName, mainSegFile);
                ObjectId supportBlockId = (hit.MainParams != null && hit.MainParams.InsertSupports)
                    ? EnsureBlockImported(db, "NTT_GIADO", "NTT-GIADO.dwg")
                    : ObjectId.Null;

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerElecTmc, 30);
                    EnsureLayer(db, tr, LayerElecTmcSupport, 8);
                    EnsureLayer(db, tr, LayerElecTmcCenterline, 8);
                    EnsureLayer(db, tr, LayerElecTmcText, 7);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    // 1. Xóa đoạn tuyến chính bị cắt ngang + phụ trợ
                    EraseMainTraySegmentAndAuxiliaries(btr, tr, hit);

                    // 2. Vẽ lại 2 nửa đoạn tuyến chính khít 2 miệng trái/phải Chữ Thập
                    int dummySupCount = 0;
                    double activeTextH = (drawParams.TextHeightMm > 0.5)
                        ? drawParams.TextHeightMm
                        : ((hit.MainParams != null && hit.MainParams.TextHeightMm > 0.5) ? hit.MainParams.TextHeightMm : 200.0);
                    CableTrayParams srcMain = hit.MainParams;
                    CableTrayParams splitMainParams = new CableTrayParams
                    {
                        Type = (srcMain != null) ? srcMain.Type : (hit.IsLadder ? CableTrayType.Ladder : drawParams.Type),
                        WidthMm = wMain,
                        HeightMm = (srcMain != null && srcMain.HeightMm > 0.0) ? srcMain.HeightMm : drawParams.HeightMm,
                        ThicknessMm = (srcMain != null && srcMain.ThicknessMm > 0.0) ? srcMain.ThicknessMm : drawParams.ThicknessMm,
                        SupportSpacingM = (srcMain != null && srcMain.SupportSpacingM > 0.0) ? srcMain.SupportSpacingM : drawParams.SupportSpacingM,
                        InsertSupports = (srcMain != null) ? srcMain.InsertSupports : drawParams.InsertSupports,
                        AddAnnotations = (srcMain != null) ? srcMain.AddAnnotations : drawParams.AddAnnotations,
                        ElevationText = (srcMain != null && !string.IsNullOrEmpty(srcMain.ElevationText)) ? srcMain.ElevationText : drawParams.ElevationText,
                        StandardLengthM = (srcMain != null && srcMain.StandardLengthM > 0.0) ? srcMain.StandardLengthM : drawParams.StandardLengthM,
                        TextHeightMm = activeTextH,
                        Material = (srcMain != null) ? srcMain.Material : drawParams.Material,
                        StdColorHex = (srcMain != null && !string.IsNullOrEmpty(srcMain.StdColorHex)) ? srcMain.StdColorHex : drawParams.StdColorHex
                    };

                    double leftEndAlong = crossHit.ProjectedAlongMain - halfTrunkCut;
                    if (leftEndAlong >= 15.0)
                    {
                        Point3d leftEndPt = hit.MainStart + hit.MainDir * leftEndAlong;
                        DrawSingleSegmentBlock(btr, tr, hit.MainStart, leftEndPt, splitMainParams,
                            mainSegBlockId, mainBaseLen, 300.0, supportBlockId, ref dummySupCount, null);
                    }

                    double rightStartAlong = crossHit.ProjectedAlongMain + halfTrunkCut;
                    if (hit.MainLength - rightStartAlong >= 15.0)
                    {
                        Point3d rightStartPt = hit.MainStart + hit.MainDir * rightStartAlong;
                        DrawSingleSegmentBlock(btr, tr, rightStartPt, hit.MainEnd, splitMainParams,
                            mainSegBlockId, mainBaseLen, 300.0, supportBlockId, ref dummySupCount, null);
                    }

                    // 3. Chèn Block Chữ Thập tại giao điểm, xoay thẳng trục tuyến chính
                    double rotCross = Math.Atan2(hit.MainDir.Y, hit.MainDir.X);
                    BlockReference brefCross = new BlockReference(crossHit.CrossCenter, crossBlockId);
                    brefCross.Layer = LayerElecTmc;
                    brefCross.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                    brefCross.Rotation = rotCross;
                    brefCross.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);

                    btr.AppendEntity(brefCross);
                    tr.AddNewlyCreatedDBObject(brefCross, true);

                    AttachAttributesToBlockReference(brefCross, crossBlockId, tr, splitMainParams, wMain);
                    StampTmcXData(db, tr, brefCross, splitMainParams);

                    tr.Commit();
                }
            }

            // Gắn nối giảm H ở 2 miệng vào/ra nếu chiều cao H tuyến đang vẽ khác tuyến chính
            double mainHMm = (hit.MainParams != null && hit.MainParams.HeightMm > 10.0) ? hit.MainParams.HeightMm : drawParams.HeightMm;
            if (Math.Abs(mainHMm - drawParams.HeightMm) >= 5.0)
            {
                ObjectId hInId = InsertTmcHeightReducerAtPoint(doc, entryMouthPt, -perpDir, drawParams, wDraw, mainHMm, wDraw, drawParams.HeightMm);
                if (!hInId.IsNull) entryMouthPt = entryMouthPt - perpDir * 220.0;
                ObjectId hOutId = InsertTmcHeightReducerAtPoint(doc, exitMouthPt, perpDir, drawParams, wDraw, mainHMm, wDraw, drawParams.HeightMm);
                if (!hOutId.IsNull) exitMouthPt = exitMouthPt + perpDir * 220.0;
            }

            return true;
        }

        private enum TmcElevMismatchAction
        {
            SkipPassOver = 0,
            UseOldElev = 1,
            TransitionZ45 = 2,
            TransitionZ90 = 3
        }

        private static CableTrayParams CloneTrayParamsWithElevation(CableTrayParams src, string elevText, string srcElev, string tgtElev, string modeTag)
        {
            CableTrayParams s = src ?? new CableTrayParams();
            return new CableTrayParams
            {
                Type = s.Type,
                WidthMm = s.WidthMm,
                HeightMm = s.HeightMm,
                ThicknessMm = s.ThicknessMm,
                SupportSpacingM = s.SupportSpacingM,
                BendRadiusMm = s.BendRadiusMm,
                InsertSupports = s.InsertSupports,
                AddAnnotations = s.AddAnnotations,
                RungSpacingMm = s.RungSpacingMm,
                ElevationText = elevText,
                StandardLengthM = s.StandardLengthM,
                TextHeightMm = s.TextHeightMm,
                Material = s.Material,
                StdColorHex = s.StdColorHex,
                SourceElevationText = srcElev,
                TargetElevationText = tgtElev,
                ElevationTransitionMode = modeTag,
                ElbowStyle = s.ElbowStyle,
                RiserStyle = s.RiserStyle,
                JunctionStyle = s.JunctionStyle,
                HasExplicitFittingStyle = s.HasExplicitFittingStyle
            };
        }

        /// <summary>
        /// Hút cao độ thực tế (EL) của một Block TMC hiện hữu theo thứ tự ưu tiên:
        /// XData NTT_TMC_DATA -> XData ZOffset/Riser/VerticalTee -> Attribute ELEV/EL -> MText nhãn TMC gần nhất.
        /// Nếu Block hiện hữu chưa có XData NTT_TMC_DATA, tự động đóng dấu XData mới lên Block đó để các lần sau hút tức thì & đồng bộ BIM 3D.
        /// </summary>
        public static bool TrySampleAndEnsureTrayElevation(
            Document doc,
            ObjectId entId,
            CableTrayParams fallbackParams,
            out string sampledElevText,
            out double sampledZMm,
            out bool stampedNewXData)
        {
            sampledElevText = "";
            sampledZMm = 3200.0;
            stampedNewXData = false;
            if (doc == null || entId.IsNull || !entId.IsValid || entId.IsErased) return false;

            Database db = doc.Database;
            bool foundElev = false;
            bool hadTmcXData = false;

            using (DocumentLock docLock = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                Entity ent = tr.GetObject(entId, OpenMode.ForRead, false) as Entity;
                if (ent == null || ent.IsErased)
                {
                    tr.Commit();
                    return false;
                }

                CableTrayParams xdParams;
                if (TryReadTmcXData(ent, out xdParams) && xdParams != null)
                {
                    hadTmcXData = true;
                    double zParsed;
                    if (!string.IsNullOrEmpty(xdParams.ElevationText) && TryParseElevationMm(xdParams.ElevationText, out zParsed))
                    {
                        sampledZMm = zParsed;
                        sampledElevText = FormatElevMeters(zParsed);
                        foundElev = true;
                    }
                }

                if (!foundElev)
                {
                    CableTrayZOffsetKind zk; double z1, z2, zLen;
                    bool rUp;
                    if (TryReadTmcZOffsetXData(ent, out zk, out z1, out z2, out zLen))
                    {
                        sampledZMm = z1;
                        sampledElevText = FormatElevMeters(z1);
                        foundElev = true;
                    }
                    else if (TryReadTmcRiserXData(ent, out rUp, out z1, out z2))
                    {
                        sampledZMm = z1;
                        sampledElevText = FormatElevMeters(z1);
                        foundElev = true;
                    }
                    else if (TryReadTmcVerticalTeeXData(ent, out z1, out z2))
                    {
                        sampledZMm = z1;
                        sampledElevText = FormatElevMeters(z1);
                        foundElev = true;
                    }
                }

                BlockReference bref = ent as BlockReference;
                if (!foundElev && bref != null)
                {
                    foreach (ObjectId attId in bref.AttributeCollection)
                    {
                        if (!attId.IsValid || attId.IsErased) continue;
                        AttributeReference att = tr.GetObject(attId, OpenMode.ForRead, false) as AttributeReference;
                        if (att == null) continue;
                        string tag = (att.Tag ?? "").Trim().ToUpperInvariant();
                        if (tag == "ELEV" || tag == "EL" || tag == "CAODO" || tag == "ELEVATION" || tag == "BOP" || tag == "COP")
                        {
                            double zAtt;
                            if (!string.IsNullOrEmpty(att.TextString) && TryParseElevationMm(att.TextString, out zAtt))
                            {
                                sampledZMm = zAtt;
                                sampledElevText = FormatElevMeters(zAtt);
                                foundElev = true;
                                break;
                            }
                        }
                    }
                }

                if (!foundElev && bref != null && bref.OwnerId.IsValid)
                {
                    BlockTableRecord ownerBtr = tr.GetObject(bref.OwnerId, OpenMode.ForRead, false) as BlockTableRecord;
                    if (ownerBtr != null)
                    {
                        Point3d bPos = new Point3d(bref.Position.X, bref.Position.Y, 0.0);
                        double bestDist = 2000.0;
                        foreach (ObjectId oid in ownerBtr)
                        {
                            if (!oid.IsValid || oid.IsErased) continue;
                            MText mt = tr.GetObject(oid, OpenMode.ForRead, false) as MText;
                            if (mt == null || !string.Equals(mt.Layer, LayerElecTmcText, StringComparison.OrdinalIgnoreCase)) continue;
                            Point3d mPos = new Point3d(mt.Location.X, mt.Location.Y, 0.0);
                            double d = bPos.DistanceTo(mPos);
                            if (d >= bestDist) continue;
                            string txt = mt.Text ?? mt.Contents ?? "";
                            System.Text.RegularExpressions.Match mEl = System.Text.RegularExpressions.Regex.Match(
                                txt, @"(?:EL|BOP|COP)\s*([+-]?\d+(?:[.,]\d+)?\s*(?:mm|m)?)",
                                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            double zTxt;
                            if (mEl.Success && TryParseElevationMm(mEl.Groups[1].Value, out zTxt))
                            {
                                bestDist = d;
                                sampledZMm = zTxt;
                                sampledElevText = FormatElevMeters(zTxt);
                                foundElev = true;
                            }
                        }
                    }
                }

                if (!foundElev)
                {
                    double zFb;
                    if (fallbackParams != null && !string.IsNullOrEmpty(fallbackParams.ElevationText) &&
                        TryParseElevationMm(fallbackParams.ElevationText, out zFb))
                    {
                        sampledZMm = zFb;
                        sampledElevText = FormatElevMeters(zFb);
                    }
                    else
                    {
                        sampledZMm = 3200.0;
                        sampledElevText = "+3.20m";
                    }
                }

                // Nếu Block hiện hữu chưa từng có XData NTT_TMC_DATA -> tự đóng dấu XData ngay để các lần sau hút & dựng 3D tức thì
                if (!hadTmcXData && bref != null)
                {
                    try
                    {
                        string bn = GetEffectiveBlockName(bref, tr).ToUpperInvariant();
                        CableTrayType detectedType = bn.Contains("LADDER") ? CableTrayType.Ladder
                            : (bn.Contains("TRUNKING") ? CableTrayType.Trunking
                            : (bn.Contains("TRAY") ? CableTrayType.Tray
                            : (fallbackParams != null ? fallbackParams.Type : CableTrayType.Tray)));
                        double detectedW = fallbackParams != null ? fallbackParams.WidthMm : 300.0;
                        CableTrayType pType; double pW, pL;
                        if (TryParseSizedSegmentBlockName(bn, out pType, out pW, out pL))
                        {
                            detectedType = pType;
                            detectedW = pW;
                        }
                        else
                        {
                            double tW, tB;
                            if (TryParseSizedTeeBlockName(bn, out pType, out tW, out tB))
                            {
                                detectedType = pType;
                                detectedW = tW;
                            }
                        }
                        CableTrayParams stampP = CloneTrayParamsWithElevation(fallbackParams, sampledElevText, sampledElevText, null, "OLD");
                        stampP.Type = detectedType;
                        stampP.WidthMm = detectedW;
                        bref.UpgradeOpen();
                        StampTmcXData(db, tr, bref, stampP);
                        stampedNewXData = true;
                    }
                    catch { }
                }

                tr.Commit();
            }

            return true;
        }

        /// <summary>
        /// Cho phép kỹ sư chọn trực tiếp 1 Block TMC hiện hữu trên bản vẽ để hút cao độ EL vào ô Palette
        /// (tự động gắn XData nếu Block cũ chưa có).
        /// </summary>
        public static bool PickElevationFromExistingTray(Document doc, CableTrayParams fallbackParams, out string sampledElevText, out bool stampedNewXData)
        {
            sampledElevText = "";
            stampedNewXData = false;
            if (doc == null) return false;
            Editor ed = doc.Editor;

            PromptEntityOptions peo = new PromptEntityOptions("\n[TMC HÚT CAO ĐỘ] Chọn 1 Block Thang Máng Cáp / Tê / Chữ Thập hiện hữu trên CAD để hút cao độ EL: ");
            peo.SetRejectMessage("\nVui lòng chọn đúng Block Thang Máng Cáp!");
            peo.AddAllowedClass(typeof(BlockReference), false);
            peo.AllowNone = true;
            PromptEntityResult per = ed.GetEntity(peo);
            if (per.Status != PromptStatus.OK) return false;

            double zMm;
            if (!TrySampleAndEnsureTrayElevation(doc, per.ObjectId, fallbackParams, out sampledElevText, out zMm, out stampedNewXData))
                return false;

            ed.WriteMessage(string.Format("\n[TMC HÚT CAO ĐỘ] Đã hút cao độ EL {0}{1}!\n",
                sampledElevText,
                stampedNewXData ? " (và tự đóng dấu XData NTT_TMC_DATA cho máng hiện hữu)" : ""));
            return true;
        }

        private static TmcElevMismatchAction ShowElevationMismatchXDataDialog(
            string targetLabel,
            CableTrayParams existingParams,
            double existingWidthMm,
            double existingZMm,
            CableTrayParams newBranchParams,
            double newBranchZMm,
            out double chosenZOldMm,
            out double chosenZNewMm,
            out bool addZTextAnnotation)
        {
            chosenZOldMm = existingZMm;
            chosenZNewMm = newBranchZMm;
            addZTextAnnotation = false;

            CableTrayParams exP = existingParams ?? newBranchParams ?? new CableTrayParams();
            CableTrayParams brP = newBranchParams ?? new CableTrayParams();

            CableTrayXDataInfo seg1 = new CableTrayXDataInfo
            {
                Type = exP.Type,
                WidthMm = existingWidthMm > 10.0 ? existingWidthMm : exP.WidthMm,
                HeightMm = exP.HeightMm > 10.0 ? exP.HeightMm : 100.0,
                Z1Mm = existingZMm,
                Z2Mm = existingZMm,
                HasXData = true,
                RawParams = exP
            };
            CableTrayXDataInfo seg2 = new CableTrayXDataInfo
            {
                Type = brP.Type,
                WidthMm = brP.WidthMm > 10.0 ? brP.WidthMm : 300.0,
                HeightMm = brP.HeightMm > 10.0 ? brP.HeightMm : 100.0,
                Z1Mm = newBranchZMm,
                Z2Mm = newBranchZMm,
                HasXData = true,
                RawParams = brP
            };

            CableTrayZOffsetDialog dlg = new CableTrayZOffsetDialog(seg1, seg2, 0.0, 0.0, true, targetLabel);
            Application.ShowModalWindow(dlg);
            if (dlg.Result == null || !dlg.Result.Confirmed)
            {
                return TmcElevMismatchAction.SkipPassOver;
            }

            chosenZOldMm = dlg.Result.Z1Mm;
            chosenZNewMm = dlg.Result.Z2Mm;
            addZTextAnnotation = dlg.Result.AddTextAnnotation;
            if (!dlg.Result.UseOldElevation)
            {
                brP.RiserStyle = dlg.Result.RiserStyle;
                brP.HasExplicitFittingStyle = true;
            }

            if (dlg.Result.UseOldElevation) return TmcElevMismatchAction.UseOldElev;
            return dlg.Result.Kind == CableTrayZOffsetKind.Z90
                ? TmcElevMismatchAction.TransitionZ90
                : TmcElevMismatchAction.TransitionZ45;
        }

        public static bool DrawCableTrayManualWithJig(Document doc, CableTrayParams p)
        {
            return DrawCableTrayManualWithJigEx(doc, p) != null;
        }

        public static CableTrayRouteResult DrawCableTrayManualWithJigEx(Document doc, CableTrayParams p)
        {
            if (doc == null || p == null) return null;
            Editor ed = doc.Editor;
            string typeLabel = p.Type == CableTrayType.Ladder ? "THANG ĐIỆN" : (p.Type == CableTrayType.Tray ? "KHAY CÁP" : "TRUNKING");
            string elevInfo = !string.IsNullOrEmpty(p.ElevationText) ? (" | EL " + p.ElevationText.Trim()) : "";

            PromptPointOptions ppo1 = new PromptPointOptions(string.Format(
                "\n[TMC {0} W{1:F0}xH{2:F0}{3}] Click điểm đầu (hoặc bấm vào MÉP máng chính để rẽ nhánh Tê, ENTER chọn Polyline, ESC thoát): ",
                typeLabel, p.WidthMm, p.HeightMm, elevInfo));
            ppo1.AllowNone = true;
            PromptPointResult ppr1 = ed.GetPoint(ppo1);

            // Người dùng nhấn ENTER -> Chọn đường Polyline/Line có sẵn
            if (ppr1.Status == PromptStatus.None)
            {
                PromptEntityOptions peo = new PromptEntityOptions("\n[TMC] Chọn đường Polyline định tâm trên bản vẽ: ");
                peo.SetRejectMessage("\nChỉ được chọn đối tượng Polyline hoặc Line!");
                peo.AddAllowedClass(typeof(Polyline), exactMatch: false);
                peo.AddAllowedClass(typeof(Line), exactMatch: false);
                peo.AllowNone = true;

                PromptEntityResult per = ed.GetEntity(peo);
                if (per.Status == PromptStatus.OK)
                {
                    return RouteCableTrayAlongPolyline(doc, per.ObjectId, p);
                }
                return null;
            }

            if (ppr1.Status != PromptStatus.OK)
            {
                return null;
            }

            Point3d ucsStart = ppr1.Value;
            Point3d wcsStart = ucsStart.TransformBy(ed.CurrentUserCoordinateSystem);

            // Kiểm tra người dùng có bấm vào thân Block Tê hiện có (nâng cấp thành Chữ Thập)
            // hoặc mép đoạn TMC chính (sinh Block Tê) hay không — Hỗ trợ hút cao độ cũ hoặc tự chèn phụ kiện chuyển cao độ Z45°/Z90°!
            string originalElevText = p.ElevationText;
            double originalWidthMm = p.WidthMm;
            TmcElevMismatchAction startElevAction = TmcElevMismatchAction.SkipPassOver;
            double startZOldMm = 3200.0;
            double startZNewMm = 3200.0;
            string startElevOldText = "";
            string startElevNewText = p.ElevationText ?? "+3.20m";
            bool startAddZText = false;

            DetectedExistingTeeHit pendingCrossFromTee = TryDetectExistingTeeAtPoint(doc.Database, wcsStart, p, null);
            DetectedExistingElbowHit pendingTeeFromElbow = (pendingCrossFromTee == null) ? TryDetectExistingElbowAtPoint(doc.Database, wcsStart, p, null) : null;
            DetectedMainTrayHit pendingTeeHit = null;
            if (pendingCrossFromTee != null)
            {
                string teeElev;
                double teeZMm;
                bool stampedNew;
                if (TrySampleAndEnsureTrayElevation(doc, pendingCrossFromTee.TeeBlockId, pendingCrossFromTee.TeeParams ?? p, out teeElev, out teeZMm, out stampedNew))
                {
                    if (pendingCrossFromTee.TeeParams != null) pendingCrossFromTee.TeeParams.ElevationText = teeElev;
                }
                else
                {
                    teeElev = (pendingCrossFromTee.TeeParams != null) ? (pendingCrossFromTee.TeeParams.ElevationText ?? "") : "";
                    TryParseElevationMm(teeElev, out teeZMm);
                }

                string curElev = p.ElevationText ?? "+3.20m";
                double curZMm = 3200.0;
                TryParseElevationMm(curElev, out curZMm);

                if (!AreSameElevation(teeElev, curElev))
                {
                    double chosenZ1, chosenZ2;
                    bool addZTxt;
                    TmcElevMismatchAction act = ShowElevationMismatchXDataDialog(
                        "Tê hiện hữu (Cũ)", pendingCrossFromTee.TeeParams, pendingCrossFromTee.MainWidth, teeZMm,
                        p, curZMm, out chosenZ1, out chosenZ2, out addZTxt);
                    string chosenOldTxt = FormatElevMeters(chosenZ1);
                    string chosenNewTxt = FormatElevMeters(chosenZ2);
                    if (act == TmcElevMismatchAction.UseOldElev)
                    {
                        p.ElevationText = chosenOldTxt;
                        p.SourceElevationText = chosenOldTxt;
                        p.TargetElevationText = originalElevText;
                        p.ElevationTransitionMode = "OLD";
                        ed.WriteMessage(string.Format(
                            "\n[TMC HÚT CAO ĐỘ] Đã hút EL {0} từ Tê hiện có → kéo hướng đối diện để nâng cấp Chữ Thập 4 miệng phẳng 0mm!\n",
                            chosenOldTxt));
                    }
                    else if (act == TmcElevMismatchAction.TransitionZ45 || act == TmcElevMismatchAction.TransitionZ90)
                    {
                        startElevAction = act;
                        startZOldMm = chosenZ1;
                        startZNewMm = chosenZ2;
                        startElevOldText = chosenOldTxt;
                        startElevNewText = chosenNewTxt;
                        startAddZText = addZTxt;
                        ed.WriteMessage(string.Format(
                            "\n[TMC CHUYỂN CAO ĐỘ] Đã chọn {0} ({1} → {2}) → kéo chuột hướng đối diện Tê để tự nâng cấp Chữ Thập & gắn {0}!\n",
                            act == TmcElevMismatchAction.TransitionZ90 ? "Z90°" : "Z45°", chosenOldTxt, chosenNewTxt));
                    }
                    else
                    {
                        ed.WriteMessage(string.Format(
                            "\n[TMC CAO ĐỘ] Đi vượt qua độc lập ở EL {0} (không đấu nối Tê EL {1}).\n",
                            curElev, teeElev));
                        pendingCrossFromTee = null;
                    }
                }
                else
                {
                    ed.WriteMessage(string.Format(
                        "\n[TMC CHỮ THẬP] Đã bắt thân Tê hiện có (Trục W{0:F0} / Nhánh cũ W{1:F0}, EL {2}) → kéo chuột sang phía đối diện để tự động nâng cấp thành Chữ Thập 4 miệng!\n",
                        pendingCrossFromTee.MainWidth, pendingCrossFromTee.BranchWidth, curElev));
                }
            }

            if (pendingCrossFromTee == null && pendingTeeFromElbow != null)
            {
                string elbElev;
                double elbZMm;
                bool stampedNew;
                if (TrySampleAndEnsureTrayElevation(doc, pendingTeeFromElbow.ElbowBlockId, pendingTeeFromElbow.ElbowParams ?? p, out elbElev, out elbZMm, out stampedNew))
                {
                    if (pendingTeeFromElbow.ElbowParams != null) pendingTeeFromElbow.ElbowParams.ElevationText = elbElev;
                }
                else
                {
                    elbElev = (pendingTeeFromElbow.ElbowParams != null) ? (pendingTeeFromElbow.ElbowParams.ElevationText ?? "") : "";
                    TryParseElevationMm(elbElev, out elbZMm);
                }
                string curElev = p.ElevationText ?? "+3200mm";
                double curZMm = 3200.0;
                TryParseElevationMm(curElev, out curZMm);
                if (!AreSameElevation(elbElev, curElev))
                {
                    double chosenZ1, chosenZ2;
                    bool addZTxt;
                    TmcElevMismatchAction act = ShowElevationMismatchXDataDialog(
                        "Co 90° hiện hữu (Cũ)", pendingTeeFromElbow.ElbowParams, pendingTeeFromElbow.WidthMm, elbZMm,
                        p, curZMm, out chosenZ1, out chosenZ2, out addZTxt);
                    string chosenOldTxt = FormatElevMeters(chosenZ1);
                    string chosenNewTxt = FormatElevMeters(chosenZ2);
                    if (act == TmcElevMismatchAction.UseOldElev)
                    {
                        p.ElevationText = chosenOldTxt;
                        p.SourceElevationText = chosenOldTxt;
                        p.TargetElevationText = originalElevText;
                        p.ElevationTransitionMode = "OLD";
                    }
                    else if (act == TmcElevMismatchAction.TransitionZ45 || act == TmcElevMismatchAction.TransitionZ90)
                    {
                        startElevAction = act;
                        startZOldMm = chosenZ1; startZNewMm = chosenZ2;
                        startElevOldText = chosenOldTxt; startElevNewText = chosenNewTxt;
                        startAddZText = addZTxt;
                    }
                    else
                    {
                        pendingTeeFromElbow = null;
                    }
                }
                else
                {
                    ed.WriteMessage(string.Format(
                        "\n[TMC NÂNG CẤP CO → TÊ] Đã bắt Co 90° hiện có (W{0:F0}, EL {1}) → kéo thẳng ra ngoài lưng Co để tự động nâng cấp thành Tê 3 ngả!\n",
                        pendingTeeFromElbow.WidthMm, curElev));
                }
            }

            if (pendingCrossFromTee == null && pendingTeeFromElbow == null)
            {
                pendingTeeHit = TryDetectMainTrayAtPoint(doc.Database, wcsStart, p, null);
                if (pendingTeeHit != null)
                {
                    string mainElev;
                    double mainZMm;
                    bool stampedNew;
                    if (TrySampleAndEnsureTrayElevation(doc, pendingTeeHit.MainBlockId, pendingTeeHit.MainParams ?? p, out mainElev, out mainZMm, out stampedNew))
                    {
                        if (pendingTeeHit.MainParams != null) pendingTeeHit.MainParams.ElevationText = mainElev;
                    }
                    else
                    {
                        mainElev = (pendingTeeHit.MainParams != null) ? (pendingTeeHit.MainParams.ElevationText ?? "") : "";
                        TryParseElevationMm(mainElev, out mainZMm);
                    }

                    string curElev = p.ElevationText ?? "+3.20m";
                    double curZMm = 3200.0;
                    TryParseElevationMm(curElev, out curZMm);

                    if (!AreSameElevation(mainElev, curElev))
                    {
                        double chosenZ1, chosenZ2;
                        bool addZTxt;
                        TmcElevMismatchAction act = ShowElevationMismatchXDataDialog(
                            "Máng chính hiện hữu (Cũ)", pendingTeeHit.MainParams, pendingTeeHit.MainWidth, mainZMm,
                            p, curZMm, out chosenZ1, out chosenZ2, out addZTxt);
                        string chosenOldTxt = FormatElevMeters(chosenZ1);
                        string chosenNewTxt = FormatElevMeters(chosenZ2);
                        if (act == TmcElevMismatchAction.UseOldElev)
                        {
                            p.ElevationText = chosenOldTxt;
                            p.SourceElevationText = chosenOldTxt;
                            p.TargetElevationText = originalElevText;
                            p.ElevationTransitionMode = "OLD";
                            ed.WriteMessage(string.Format(
                                "\n[TMC HÚT CAO ĐỘ] Đã hút EL {0} từ máng chính → kéo hướng rẽ ra để sinh Tê phẳng 0mm!\n",
                                chosenOldTxt));
                        }
                        else if (act == TmcElevMismatchAction.TransitionZ45 || act == TmcElevMismatchAction.TransitionZ90)
                        {
                            startElevAction = act;
                            startZOldMm = chosenZ1;
                            startZNewMm = chosenZ2;
                            startElevOldText = chosenOldTxt;
                            startElevNewText = chosenNewTxt;
                            startAddZText = addZTxt;
                            ed.WriteMessage(string.Format(
                                "\n[TMC CHUYỂN CAO ĐỘ] Đã chọn {0} ({1} → {2}) → kéo chuột hướng rẽ ra để tự sinh Tê & gắn {0}!\n",
                                act == TmcElevMismatchAction.TransitionZ90 ? "Z90°" : "Z45°", chosenOldTxt, chosenNewTxt));
                        }
                        else
                        {
                            ed.WriteMessage(string.Format(
                                "\n[TMC CAO ĐỘ] Đi vượt qua độc lập ở EL {0} (không đấu nối máng chính EL {1}).\n",
                                curElev, mainElev));
                            pendingTeeHit = null;
                        }
                    }
                    else
                    {
                        double squeezeW = Math.Min(pendingTeeHit.MainWidth, p.WidthMm);
                        ed.WriteMessage(string.Format(
                            "\n[TMC RẼ NHÁNH] Đã bắt mép đường chính W{0:F0}mm (Cùng cao độ EL {1}) → kéo chuột hướng rẽ ra để tự động sinh Tê W{0:F0}/W{2:F0}mm!\n",
                            pendingTeeHit.MainWidth, curElev, squeezeW));
                    }
                }
            }

            List<Point3d> pathPts = new List<Point3d>();
            pathPts.Add(wcsStart);
            Dictionary<string, TmcElbowStyle> cornerStyleMap = new Dictionary<string, TmcElbowStyle>();

            List<ObjectId> routeEntities = new List<ObjectId>();
            CableTrayRouteResult lastRes = null;
            int insertedTees = 0;
            int insertedCrosses = 0;

            // Pick liên tục các điểm bằng GetPoint + PointMonitor + TransientManager:
            // - Mở khóa 100% Zoom lăn chuột, Pan chuột giữa, OSNAP, Ortho (F8) và nhập khoảng cách trực tiếp!
            // - Hỗ trợ đấu nối Tê từ MỌI HƯỚNG (cả đầu tuyến rẽ ra lẫn cuối/giữa tuyến đâm vào tuyến khác cùng cao độ)!
            try
            {
            while (true)
            {
                Point3d lastWcs = pathPts[pathPts.Count - 1];
                Matrix3d ucsToWcs = ed.CurrentUserCoordinateSystem;
                Matrix3d wcsToUcs = ucsToWcs.Inverse();

                PromptPointOptions ppoNext = new PromptPointOptions(string.Format(
                    "\n[TMC LIVE | {0} | Co: {1}] Click điểm tiếp theo, [C] Đổi Co, [W] Côn thu, [H] Trục đứng, [Z] Chữ Z, [TD] Tê mổ đáy, [PK] Bảng PK, [A] Khóa góc: ",
                    MepAngleSnapHelper.GetModeShortLabel(), GetElbowStyleShortVi(p.ElbowStyle)));
                ppoNext.UseBasePoint = true;
                ppoNext.BasePoint = lastWcs.TransformBy(wcsToUcs);
                ppoNext.UseDashedLine = false;
                ppoNext.AllowNone = true;
                ppoNext.Keywords.Add("C");
                ppoNext.Keywords.Add("W");
                ppoNext.Keywords.Add("H");
                ppoNext.Keywords.Add("Z");
                ppoNext.Keywords.Add("TD");
                ppoNext.Keywords.Add("PK");
                ppoNext.Keywords.Add("A");

                Vector3d? prevSegDirForSnap = null;
                if (pathPts.Count >= 2)
                {
                    Vector3d pd = new Vector3d(
                        pathPts[pathPts.Count - 1].X - pathPts[pathPts.Count - 2].X,
                        pathPts[pathPts.Count - 1].Y - pathPts[pathPts.Count - 2].Y,
                        0.0);
                    if (pd.Length > 1e-4) prevSegDirForSnap = pd.GetNormal();
                }

                bool lastMonitorWasOsnapped = false;
                PointMonitorEventHandler monitor = delegate(object sender, PointMonitorEventArgs e)
                {
                    try
                    {
                        bool isOsnapped = ((e.Context.History & PointHistoryBits.ObjectSnapped) != 0);
                        lastMonitorWasOsnapped = isOsnapped;
                        Point3d rawWcs = isOsnapped
                            ? e.Context.ObjectSnappedPoint
                            : e.Context.ComputedPoint;
                        bool isAngLocked, isInvalidAng;
                        double angDeg;
                        string invalidReason;
                        Point3d ptWcs = MepAngleSnapHelper.SnapPointWithPrevDir(
                            lastWcs, rawWcs, prevSegDirForSnap,
                            out isAngLocked, out angDeg, out isInvalidAng, out invalidReason, isOsnapped);
                        if (!isInvalidAng)
                        {
                            DrawCableTrayPointMonitorOverlay(e.Context.DrawContext, lastWcs, ptWcs, p);
                        }
                        MepAngleSnapHelper.DrawOverlay(
                            e.Context.DrawContext, lastWcs, ptWcs, p.WidthMm * 0.5,
                            isAngLocked, angDeg, isInvalidAng, invalidReason);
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

                if (prNext.Status == PromptStatus.Keyword &&
                    string.Equals(prNext.StringResult, "C", StringComparison.OrdinalIgnoreCase))
                {
                    if (p.ElbowStyle == TmcElbowStyle.MiterBoth) p.ElbowStyle = TmcElbowStyle.MiterInner;
                    else if (p.ElbowStyle == TmcElbowStyle.MiterInner) p.ElbowStyle = TmcElbowStyle.Square;
                    else if (p.ElbowStyle == TmcElbowStyle.Square) p.ElbowStyle = TmcElbowStyle.Curved;
                    else p.ElbowStyle = TmcElbowStyle.MiterBoth;
                    p.HasExplicitFittingStyle = true;
                    ed.WriteMessage(string.Format("\n[ĐỔI KIỂU CO TMC] Đã chuyển Co kế tiếp sang: {0} (giữ nguyên các Co đã vẽ phía trước).\n",
                        GetElbowStyleShortVi(p.ElbowStyle)));
                    continue;
                }

                if (prNext.Status == PromptStatus.Keyword &&
                    string.Equals(prNext.StringResult, "A", StringComparison.OrdinalIgnoreCase))
                {
                    MepAngleSnapHelper.CycleMode(ed);
                    continue;
                }

                if (prNext.Status == PromptStatus.Keyword &&
                    string.Equals(prNext.StringResult, "PK", StringComparison.OrdinalIgnoreCase))
                {
                    EnsureTmcRouteFittingStyleChosen(p, ed, true);
                    continue;
                }

                if (prNext.Status == PromptStatus.Keyword &&
                    string.Equals(prNext.StringResult, "W", StringComparison.OrdinalIgnoreCase))
                {
                    double defW2 = (p.WidthMm > 100.0) ? Math.Max(100.0, p.WidthMm - 100.0) : 200.0;
                    double defH2 = Math.Min(p.HeightMm, defW2);
                    string elevShow = string.IsNullOrEmpty(p.ElevationText) ? "+3200mm" : p.ElevationText;
                    string layerShow = "MEP_ELEC_TMC";
                    CableTrayReducerDialog redDlg = new CableTrayReducerDialog(
                        p.WidthMm, p.HeightMm, defW2, defH2, _lastReducerAlign,
                        GetTmcTypeShortVi(p.Type), elevShow, layerShow, false);
                    bool? dlgOk = Application.ShowModalWindow(redDlg);
                    if (dlgOk != true) continue;

                    double wNewMm = redDlg.SelectedWidth2Mm;
                    double hNewMm = redDlg.SelectedHeight2Mm;
                    TmcReducerAlign redAlign = redDlg.SelectedAlign;
                    _lastReducerAlign = redAlign;

                    if (Math.Abs(wNewMm - p.WidthMm) < 1.0 && Math.Abs(hNewMm - p.HeightMm) < 1.0)
                    {
                        ed.WriteMessage(string.Format("\n  [Cảnh báo] Kích thước mới ({0:0}×{1:0}mm) trùng kích thước hiện tại.", wNewMm, hNewMm));
                        continue;
                    }

                    if (pathPts.Count >= 2)
                    {
                        Point3d pPrev = pathPts[pathPts.Count - 2];
                        Point3d pEnd = pathPts[pathPts.Count - 1];
                        Vector3d segDir = new Vector3d(pEnd.X - pPrev.X, pEnd.Y - pPrev.Y, 0.0);
                        if (segDir.Length > 1e-4) segDir = segDir.GetNormal();
                        else segDir = Vector3d.XAxis;

                        double oldW = p.WidthMm;
                        double oldH = p.HeightMm;
                        if (hNewMm > wNewMm) hNewMm = wNewMm;
                        ObjectId redId = InsertTmcReducerAtPoint(doc, pEnd, segDir, p, oldW, wNewMm, oldH, hNewMm, redAlign);
                        if (!redId.IsNull)
                        {
                            double redLen = 300.0;
                            Vector3d leftNorm = new Vector3d(-segDir.Y, segDir.X, 0.0);
                            double latShift = (redAlign == TmcReducerAlign.Left)
                                ? ((oldW - wNewMm) * 0.5)
                                : ((redAlign == TmcReducerAlign.Right) ? (-(oldW - wNewMm) * 0.5) : 0.0);
                            Point3d nextOrigin = new Point3d(
                                pEnd.X + segDir.X * redLen + leftNorm.X * latShift,
                                pEnd.Y + segDir.Y * redLen + leftNorm.Y * latShift, 0.0);
                            p.WidthMm = wNewMm;
                            p.HeightMm = hNewMm;
                            pathPts.Clear();
                            pathPts.Add(nextOrigin);
                            routeEntities.Clear();
                            string alignVi = (redAlign == TmcReducerAlign.Left) ? " lệch trái" : (redAlign == TmcReducerAlign.Right ? " lệch phải" : "");
                            if (Math.Abs(oldH - hNewMm) > 1.0)
                            {
                                ed.WriteMessage(string.Format("\n[TMC CÔN THU | H ≤ W] Đã chèn Côn thu{4} {0:0}/{1:0}Wx{2:0}/{3:0}H. Kéo tiếp máng {1:0}Wx{3:0}H hoặc ENTER/ESC kết thúc.\n",
                                    oldW, wNewMm, oldH, hNewMm, alignVi));
                            }
                            else
                            {
                                ed.WriteMessage(string.Format("\n[TMC CÔN THU] Đã chèn Côn thu{4} {0:0}→{1:0}mm (H={2:0}mm). Kéo tiếp máng W{1:0}mm hoặc ENTER/ESC kết thúc (ESC quay về W{3:0}mm).\n",
                                    oldW, wNewMm, p.HeightMm, originalWidthMm, alignVi));
                            }
                        }
                    }
                    else
                    {
                        p.WidthMm = wNewMm;
                        p.HeightMm = Math.Min(hNewMm, wNewMm);
                        ed.WriteMessage(string.Format("\n[TMC KÍCH THƯỚC] Đã đổi tạm sang {0:0}W×{1:0}H (ESC quay về W{2:0}mm).\n",
                            p.WidthMm, p.HeightMm, originalWidthMm));
                    }
                    continue;
                }

                if (prNext.Status == PromptStatus.Keyword &&
                    string.Equals(prNext.StringResult, "TD", StringComparison.OrdinalIgnoreCase))
                {
                    EnsureTmcRouteFittingStyleChosen(p, ed, false);
                    if (pathPts.Count < 2)
                    {
                        ed.WriteMessage("\n  [TÊ MỔ ĐÁY] Hãy kéo ít nhất 1 đoạn TMC ngang trước khi gõ TD.\n");
                        continue;
                    }
                    double z1Mm = 3200.0;
                    double parsedZ1;
                    if (!string.IsNullOrEmpty(p.ElevationText) && TryParseElevationMm(p.ElevationText, out parsedZ1))
                        z1Mm = parsedZ1;
                    double defDrop = Math.Max(300.0, z1Mm - 2900.0);
                    PromptStringOptions tdOpt = new PromptStringOptions(string.Format(
                        "\n[TÊ MỔ ĐÁY] Nhập cao độ đích nhánh xuống H (VD: 0.3, +0.50m) <{0}>: ", FormatElevMeters(defDrop)));
                    tdOpt.AllowSpaces = false;
                    PromptResult tdRes = ed.GetString(tdOpt);
                    if (tdRes.Status == PromptStatus.Cancel) continue;
                    double hDropMm = defDrop;
                    string rawTd = (tdRes.Status == PromptStatus.OK && tdRes.StringResult != null) ? tdRes.StringResult.Trim() : "";
                    if (!string.IsNullOrEmpty(rawTd))
                    {
                        double parsedDrop;
                        if (TryParseElevationMm(rawTd, out parsedDrop)) hDropMm = parsedDrop;
                    }
                    if (hDropMm >= z1Mm - 50.0) hDropMm = defDrop;

                    Point3d pPrev = pathPts[pathPts.Count - 2];
                    Point3d pEnd = pathPts[pathPts.Count - 1];
                    Vector3d segDir = new Vector3d(pEnd.X - pPrev.X, pEnd.Y - pPrev.Y, 0.0);
                    if (segDir.Length > 1e-4) segDir = segDir.GetNormal();
                    else segDir = Vector3d.XAxis;

                    double hClampedTd = Math.Max(40.0, p.HeightMm);
                    double vteeLen = Math.Max(hClampedTd + 200.0, 3.0 * hClampedTd + 100.0);
                    Point3d teeCenter = new Point3d(pEnd.X + segDir.X * (vteeLen * 0.5), pEnd.Y + segDir.Y * (vteeLen * 0.5), 0.0);
                    ObjectId vteeId = InsertTmcVerticalTeeAtPoint(doc, teeCenter, segDir, p, z1Mm, hDropMm, null);
                    if (!vteeId.IsNull)
                    {
                        Point3d nextOrigin = new Point3d(pEnd.X + segDir.X * vteeLen, pEnd.Y + segDir.Y * vteeLen, 0.0);
                        pathPts.Clear();
                        pathPts.Add(nextOrigin);
                        routeEntities.Clear();
                        ed.WriteMessage(string.Format("\n[TÊ MỔ ĐÁY] Đã chèn Tê mổ đáy {0:0}x{1:0}mm (EL {2} -> {3}). Tiếp tục kéo tuyến ngang hoặc ENTER/ESC kết thúc.\n",
                            p.WidthMm, p.HeightMm, FormatElevMeters(z1Mm), FormatElevMeters(hDropMm)));
                    }
                    continue;
                }

                if (prNext.Status == PromptStatus.Keyword &&
                    string.Equals(prNext.StringResult, "H", StringComparison.OrdinalIgnoreCase))
                {
                    EnsureTmcRouteFittingStyleChosen(p, ed, false);
                    double z1Mm = 3200.0;
                    double parsedZ1;
                    if (!string.IsNullOrEmpty(p.ElevationText) && TryParseElevationMm(p.ElevationText, out parsedZ1))
                        z1Mm = parsedZ1;

                    PromptStringOptions hOpt = new PromptStringOptions(string.Format(
                        "\n[TMC CAO ĐỘ H] Nhập cao độ đích H (VD: 6.5, +6.50m, 0.3 hoặc 300mm | Hiện tại {0}): ", FormatElevMeters(z1Mm)));
                    hOpt.AllowSpaces = false;
                    PromptResult hRes = ed.GetString(hOpt);
                    if (hRes.Status != PromptStatus.OK || string.IsNullOrWhiteSpace(hRes.StringResult))
                        continue;

                    double hNewMm;
                    if (!TryParseElevationMm(hRes.StringResult.Trim(), out hNewMm))
                    {
                        ed.WriteMessage(string.Format("\n  [Cảnh báo] Không đọc được cao độ '{0}'.", hRes.StringResult));
                        continue;
                    }
                    if (Math.Abs(hNewMm - z1Mm) < 50.0)
                    {
                        ed.WriteMessage(string.Format("\n  [Cảnh báo] Cao độ H ({0}) trùng cao độ hiện tại ({1}).", FormatElevMeters(hNewMm), FormatElevMeters(z1Mm)));
                        continue;
                    }

                    bool isUp = (hNewMm > z1Mm);
                    if (pathPts.Count >= 2)
                    {
                        Point3d pPrev = pathPts[pathPts.Count - 2];
                        Point3d pEnd = pathPts[pathPts.Count - 1];
                        Vector3d segDir = new Vector3d(pEnd.X - pPrev.X, pEnd.Y - pPrev.Y, 0.0);
                        if (segDir.Length > 1e-4) segDir = segDir.GetNormal();
                        else segDir = Vector3d.XAxis;

                        double actualRiserLen;
                        ObjectId riserId = InsertTmcRiserAtPoint(doc, pEnd, segDir, p, isUp, z1Mm, hNewMm, out actualRiserLen);
                        if (!riserId.IsNull)
                        {
                            double riserLen = actualRiserLen > 50.0 ? actualRiserLen : (100.0 + Math.Max(40.0, p.HeightMm));
                            Point3d nextOrigin = new Point3d(pEnd.X + segDir.X * riserLen, pEnd.Y + segDir.Y * riserLen, 0.0);
                            p.ElevationText = FormatElevMeters(hNewMm);
                            pathPts.Clear();
                            pathPts.Add(nextOrigin);
                            routeEntities.Clear();
                            ed.WriteMessage(string.Format("\n[TMC TRỤC ĐỨNG] Tự động chèn Co {0} {1:0}x{2:0}mm (EL {3} -> {4}). Kéo tiếp ở cao độ mới hoặc ENTER/ESC kết thúc (ESC sẽ quay về cao độ mặc định {5}).\n",
                                isUp ? "LÊN" : "XUỐNG", p.WidthMm, p.HeightMm, FormatElevMeters(z1Mm), FormatElevMeters(hNewMm), originalElevText));
                        }
                    }
                    else
                    {
                        p.ElevationText = FormatElevMeters(hNewMm);
                        ed.WriteMessage(string.Format("\n[TMC CAO ĐỘ] Đã đổi cao độ tạm cho tuyến đang vẽ sang EL {0} (ESC quay về {1}).\n", p.ElevationText, originalElevText));
                    }
                    continue;
                }

                if (prNext.Status == PromptStatus.Keyword &&
                    string.Equals(prNext.StringResult, "Z", StringComparison.OrdinalIgnoreCase))
                {
                    EnsureTmcRouteFittingStyleChosen(p, ed, false);
                    double z1Mm = 3200.0;
                    double parsedZ1;
                    if (!string.IsNullOrEmpty(p.ElevationText) && TryParseElevationMm(p.ElevationText, out parsedZ1))
                        z1Mm = parsedZ1;

                    PromptStringOptions zOpt = new PromptStringOptions(string.Format(
                        "\n[TMC CHỮ Z] Nhập cao độ mới (VD: 2.7, +2.70m hoặc 2700 | Hiện tại {0}): ", FormatElevMeters(z1Mm)));
                    zOpt.AllowSpaces = false;
                    PromptResult zRes = ed.GetString(zOpt);
                    if (zRes.Status != PromptStatus.OK || string.IsNullOrWhiteSpace(zRes.StringResult))
                        continue;

                    double zNewMm;
                    if (!TryParseElevationMm(zRes.StringResult.Trim(), out zNewMm))
                    {
                        ed.WriteMessage(string.Format("\n  [Cảnh báo] Không đọc được cao độ '{0}'.", zRes.StringResult));
                        continue;
                    }
                    if (Math.Abs(zNewMm - z1Mm) < 10.0)
                    {
                        ed.WriteMessage(string.Format("\n  [Cảnh báo] Cao độ mới ({0}) trùng cao độ hiện tại ({1}).", FormatElevMeters(zNewMm), FormatElevMeters(z1Mm)));
                        continue;
                    }

                    PromptKeywordOptions pkoKind = new PromptKeywordOptions("\n[TMC CHỮ Z] Chọn kiểu phụ kiện chữ Z [Z45/Z90] <Z45>: ");
                    pkoKind.Keywords.Add("Z45");
                    pkoKind.Keywords.Add("Z90");
                    pkoKind.Keywords.Default = "Z45";
                    pkoKind.AllowNone = true;
                    PromptResult prKind = ed.GetKeywords(pkoKind);
                    if (prKind.Status == PromptStatus.Cancel) continue;

                    CableTrayZOffsetKind zKind = string.Equals(prKind.StringResult, "Z90", StringComparison.OrdinalIgnoreCase)
                        ? CableTrayZOffsetKind.Z90
                        : CableTrayZOffsetKind.Z45;

                    Vector3d segDir = Vector3d.XAxis;
                    if (pathPts.Count >= 2)
                    {
                        Point3d pPrev = pathPts[pathPts.Count - 2];
                        Point3d pEnd = pathPts[pathPts.Count - 1];
                        Vector3d d = new Vector3d(pEnd.X - pPrev.X, pEnd.Y - pPrev.Y, 0.0);
                        if (d.Length > 1e-4) segDir = d.GetNormal();
                    }

                    Point3d exitPt;
                    double usedLen;
                    ObjectId zId = InsertTmcZOffsetAtPoint(doc, lastWcs, segDir, p, z1Mm, zNewMm, zKind, out exitPt, out usedLen);
                    if (!zId.IsNull)
                    {
                        p.ElevationText = FormatElevMeters(zNewMm);
                        pathPts.Clear();
                        pathPts.Add(exitPt);
                        routeEntities.Clear();
                        ed.UpdateScreen();
                        ed.WriteMessage(string.Format("\n[TMC CHỮ Z] Đã chèn phụ kiện {0} ({1:0}x{2:0}mm | EL {3} → {4} | L={5:0}mm). Tiếp tục kéo tuyến ở cao độ mới!\n",
                            zKind == CableTrayZOffsetKind.Z45 ? "Z 45°" : "Z 90°",
                            p.WidthMm, p.HeightMm, FormatElevMeters(z1Mm), FormatElevMeters(zNewMm), usedLen));
                    }
                    continue;
                }

                if (prNext.Status != PromptStatus.OK)
                {
                    // ENTER hoặc ESC hoặc bấm chuyển nút hệ khác (\x03\x03) -> Hoàn tất & giữ nguyên toàn bộ đoạn đã vẽ
                    break;
                }

                Point3d rawNextWcs = prNext.Value.TransformBy(ucsToWcs);
                bool dummyLocked, clickInvalidAng;
                double dummyDeg;
                string clickInvalidReason;
                Point3d nextWcs = MepAngleSnapHelper.SnapPointWithPrevDir(
                    lastWcs, rawNextWcs, prevSegDirForSnap,
                    out dummyLocked, out dummyDeg, out clickInvalidAng, out clickInvalidReason, lastMonitorWasOsnapped);
                if (clickInvalidAng)
                {
                    // Chỉ cho phép ngoại lệ nếu điểm click nằm đúng trên thân máng/Tê hiện hữu để đấu nối
                    HashSet<ObjectId> chkExcl = new HashSet<ObjectId>(routeEntities);
                    bool hitExistingTray = (TryDetectMainTrayAtPoint(doc.Database, rawNextWcs, p, chkExcl) != null) ||
                                           (TryDetectExistingTeeAtPoint(doc.Database, rawNextWcs, p, chkExcl) != null) ||
                                           (TryDetectExistingElbowAtPoint(doc.Database, rawNextWcs, p, chkExcl) != null);
                    if (!hitExistingTray)
                    {
                        ed.WriteMessage(string.Format(
                            "\n  [CẢNH BÁO GÓC PHỤ KIỆN] {0} Vui lòng chọn hướng 0°, ±45° hoặc ±90° (hoặc gõ [A] để chuyển Tự do).\n",
                            !string.IsNullOrEmpty(clickInvalidReason) ? clickInvalidReason : "Góc <45° / không có phụ kiện!"));
                        continue;
                    }
                }
                if (nextWcs.DistanceTo(lastWcs) < 5.0)
                {
                    continue;
                }

                // A0. Nếu cú click đầu tiên nằm trên thân Block Tê hiện có và kéo sang phía đối diện -> Nâng cấp Tê thành Chữ Thập 4 miệng
                //     (+ tự chèn phụ kiện chuyển cao độ Z45°/Z90° ngay sau miệng Chữ Thập nếu người dùng chọn chuyển sang EL mới)
                if (pendingCrossFromTee != null && pathPts.Count == 1)
                {
                    Vector3d dragVec = new Vector3d(nextWcs.X - pendingCrossFromTee.Center.X, nextWcs.Y - pendingCrossFromTee.Center.Y, 0.0);
                    double dragLen = dragVec.Length;
                    if (dragLen > 10.0)
                    {
                        Vector3d oppDir = (-pendingCrossFromTee.BranchDir).GetNormal();
                        double projOpp = dragVec.DotProduct(oppDir);
                        double perpRatio = Math.Abs(projOpp) / dragLen;
                        if (projOpp > 10.0 && perpRatio >= 0.45)
                        {
                            bool needStartZ = (startElevAction == TmcElevMismatchAction.TransitionZ45 || startElevAction == TmcElevMismatchAction.TransitionZ90);
                            string modeTag = needStartZ ? (startElevAction == TmcElevMismatchAction.TransitionZ90 ? "Z90" : "Z45") : p.ElevationTransitionMode;
                            CableTrayParams connectP = needStartZ
                                ? CloneTrayParamsWithElevation(p, startElevOldText, startElevOldText, startElevNewText, modeTag)
                                : p;

                            Point3d crossMouthPt;
                            string crossSummary;
                            if (UpgradeTeeToCross(doc, pendingCrossFromTee, connectP, out crossMouthPt, out crossSummary))
                            {
                                insertedCrosses++;
                                Point3d branchOriginPt = crossMouthPt;

                                if (needStartZ)
                                {
                                    CableTrayZOffsetKind zKind = (startElevAction == TmcElevMismatchAction.TransitionZ90)
                                        ? CableTrayZOffsetKind.Z90
                                        : CableTrayZOffsetKind.Z45;
                                    CableTrayParams zParams = CloneTrayParamsWithElevation(p, startElevNewText, startElevOldText, startElevNewText, modeTag);
                                    zParams.AddAnnotations = startAddZText;
                                    Point3d zExitPt;
                                    double zUsedLen;
                                    ObjectId zId = InsertTmcZOffsetAtPoint(doc, crossMouthPt, oppDir, zParams, startZOldMm, startZNewMm, zKind, out zExitPt, out zUsedLen);
                                    if (!zId.IsNull)
                                    {
                                        branchOriginPt = zExitPt;
                                        p.ElevationText = startElevNewText;
                                        p.SourceElevationText = startElevOldText;
                                        p.TargetElevationText = startElevNewText;
                                        p.ElevationTransitionMode = modeTag;
                                        ed.WriteMessage(string.Format(
                                            "\n[TMC CHUYỂN CAO ĐỘ] Đã gắn khít {0} (EL {1} → {2}, L={3:0}mm) ngay sau miệng Chữ Thập!\n",
                                            zKind == CableTrayZOffsetKind.Z90 ? "Z90°" : "Z45°", startElevOldText, startElevNewText, zUsedLen));
                                    }
                                }

                                if (perpRatio >= 0.85)
                                {
                                    double minMouthDist = branchOriginPt.DistanceTo(pendingCrossFromTee.Center);
                                    double targetDist = Math.Max(minMouthDist + 120.0, projOpp);
                                    nextWcs = pendingCrossFromTee.Center + oppDir * targetDist;
                                }
                                pathPts[0] = branchOriginPt;
                                ed.WriteMessage(string.Format(
                                    "\n[TMC CHỮ THẬP] Đã tự động nâng cấp Tê → Chữ Thập 4 miệng ({0}) khít 0mm!\n",
                                    crossSummary));
                                ed.UpdateScreen();
                            }
                        }
                    }
                    pendingCrossFromTee = null;
                    startElevAction = TmcElevMismatchAction.SkipPassOver;
                }

                // A0b. Nếu cú click đầu tiên nằm trên lưng Block Co 90° hiện có và kéo thẳng ra ngoài -> Tự nâng cấp Co 90° thành Tê 3 ngả
                if (pendingTeeFromElbow != null && pathPts.Count == 1)
                {
                    Vector3d dragVec = new Vector3d(nextWcs.X - pendingTeeFromElbow.Center.X, nextWcs.Y - pendingTeeFromElbow.Center.Y, 0.0);
                    double dragLen = dragVec.Length;
                    if (dragLen > 10.0)
                    {
                        bool needStartZ = (startElevAction == TmcElevMismatchAction.TransitionZ45 || startElevAction == TmcElevMismatchAction.TransitionZ90);
                        string modeTag = needStartZ ? (startElevAction == TmcElevMismatchAction.TransitionZ90 ? "Z90" : "Z45") : p.ElevationTransitionMode;
                        CableTrayParams connectP = needStartZ
                            ? CloneTrayParamsWithElevation(p, startElevOldText, startElevOldText, startElevNewText, modeTag)
                            : p;

                        Point3d teeMouthPt;
                        Vector3d snappedDir;
                        string teeSummary;
                        if (UpgradeElbowToTee(doc, pendingTeeFromElbow, dragVec, connectP, out teeMouthPt, out snappedDir, out teeSummary))
                        {
                            insertedTees++;
                            Point3d branchOriginPt = teeMouthPt;
                            if (needStartZ)
                            {
                                CableTrayZOffsetKind zKind = (startElevAction == TmcElevMismatchAction.TransitionZ90)
                                    ? CableTrayZOffsetKind.Z90 : CableTrayZOffsetKind.Z45;
                                CableTrayParams zParams = CloneTrayParamsWithElevation(p, startElevNewText, startElevOldText, startElevNewText, modeTag);
                                zParams.AddAnnotations = startAddZText;
                                Point3d zExitPt;
                                double zUsedLen;
                                ObjectId zId = InsertTmcZOffsetAtPoint(doc, teeMouthPt, snappedDir, zParams, startZOldMm, startZNewMm, zKind, out zExitPt, out zUsedLen);
                                if (!zId.IsNull)
                                {
                                    branchOriginPt = zExitPt;
                                    p.ElevationText = startElevNewText;
                                    p.SourceElevationText = startElevOldText;
                                    p.TargetElevationText = startElevNewText;
                                    p.ElevationTransitionMode = modeTag;
                                }
                            }
                            double projOut = dragVec.DotProduct(snappedDir);
                            double minMouthDist = branchOriginPt.DistanceTo(pendingTeeFromElbow.Center);
                            double targetDist = Math.Max(minMouthDist + 120.0, projOut);
                            nextWcs = pendingTeeFromElbow.Center + snappedDir * targetDist;
                            pathPts[0] = branchOriginPt;
                            ed.WriteMessage(string.Format(
                                "\n[TMC NÂNG CẤP CO → TÊ] Đã tự động thay Co 90° bằng Tê 3 ngả ({0}) nối khít 0.00mm!\n",
                                teeSummary));
                            ed.UpdateScreen();
                        }
                    }
                    pendingTeeFromElbow = null;
                    startElevAction = TmcElevMismatchAction.SkipPassOver;
                }

                // A. Nếu cú click đầu tiên nằm trên mép máng chính và kéo hướng rẽ ra -> Cắt thân chính & chèn Block Tê
                //    (+ tự chèn phụ kiện chuyển cao độ Z45°/Z90° ngay sau miệng Tê nếu người dùng chọn chuyển sang EL mới)
                if (pendingTeeHit != null && pathPts.Count == 1)
                {
                    Vector3d dragVec = new Vector3d(nextWcs.X - pendingTeeHit.TeeCenter.X, nextWcs.Y - pendingTeeHit.TeeCenter.Y, 0.0);
                    double dragLen = dragVec.Length;
                    if (dragLen > 10.0)
                    {
                        double projNormal = dragVec.DotProduct(pendingTeeHit.MainNormal);
                        double perpRatio = Math.Abs(projNormal) / dragLen;
                        if (perpRatio >= 0.45)
                        {
                            double sideSign = (projNormal >= 0.0) ? 1.0 : -1.0;
                            Vector3d branchDir = pendingTeeHit.MainNormal * sideSign;

                            bool needStartZ = (startElevAction == TmcElevMismatchAction.TransitionZ45 || startElevAction == TmcElevMismatchAction.TransitionZ90);
                            string modeTag = needStartZ ? (startElevAction == TmcElevMismatchAction.TransitionZ90 ? "Z90" : "Z45") : p.ElevationTransitionMode;
                            CableTrayParams connectP = needStartZ
                                ? CloneTrayParamsWithElevation(p, startElevOldText, startElevOldText, startElevNewText, modeTag)
                                : p;

                            Point3d branchMouthPt;
                            double actualBranchW;
                            if (InsertBranchTeeAndSplitMainRun(doc, pendingTeeHit, branchDir, connectP, out branchMouthPt, out actualBranchW))
                            {
                                insertedTees++;
                                Point3d branchOriginPt = branchMouthPt;

                                if (needStartZ)
                                {
                                    CableTrayZOffsetKind zKind = (startElevAction == TmcElevMismatchAction.TransitionZ90)
                                        ? CableTrayZOffsetKind.Z90
                                        : CableTrayZOffsetKind.Z45;
                                    CableTrayParams zParams = CloneTrayParamsWithElevation(p, startElevNewText, startElevOldText, startElevNewText, modeTag);
                                    zParams.AddAnnotations = startAddZText;
                                    Point3d zExitPt;
                                    double zUsedLen;
                                    ObjectId zId = InsertTmcZOffsetAtPoint(doc, branchMouthPt, branchDir, zParams, startZOldMm, startZNewMm, zKind, out zExitPt, out zUsedLen);
                                    if (!zId.IsNull)
                                    {
                                        branchOriginPt = zExitPt;
                                        p.ElevationText = startElevNewText;
                                        p.SourceElevationText = startElevOldText;
                                        p.TargetElevationText = startElevNewText;
                                        p.ElevationTransitionMode = modeTag;
                                        ed.WriteMessage(string.Format(
                                            "\n[TMC CHUYỂN CAO ĐỘ] Đã gắn khít {0} (EL {1} → {2}, L={3:0}mm) ngay sau miệng Tê!\n",
                                            zKind == CableTrayZOffsetKind.Z90 ? "Z90°" : "Z45°", startElevOldText, startElevNewText, zUsedLen));
                                    }
                                }

                                if (perpRatio >= 0.88)
                                {
                                    double minMouthDist = branchOriginPt.DistanceTo(pendingTeeHit.TeeCenter);
                                    double targetDist = Math.Max(minMouthDist + 120.0, Math.Abs(projNormal));
                                    nextWcs = pendingTeeHit.TeeCenter + branchDir * targetDist;
                                }
                                pathPts[0] = branchOriginPt;
                                ed.WriteMessage(string.Format(
                                    "\n[TMC TÊ RẼ NHÁNH] Đã cắt thân chính W{0:F0}mm và chèn Block Tê (Chính W{0:F0} → Nhánh W{1:F0}mm)!\n",
                                    pendingTeeHit.MainWidth, actualBranchW));
                                ed.UpdateScreen();
                            }
                        }
                    }
                    pendingTeeHit = null;
                    startElevAction = TmcElevMismatchAction.SkipPassOver;
                }

                // B. Kiểm tra điểm đích nextWcs có đâm VÀO phía đối diện của Block Tê hiện có (nâng cấp Chữ Thập)
                //    hoặc đâm vào thân một tuyến TMC hiện có khác (sinh Tê) hay không (hỗ trợ cả hút EL cũ & chèn Z45°/Z90° ở cuối tuyến)
                bool landedIntoExistingTrunk = false;
                HashSet<ObjectId> excludeSelf = new HashSet<ObjectId>(routeEntities);

                DetectedExistingTeeHit endCrossFromTee = TryDetectExistingTeeAtPoint(doc.Database, nextWcs, p, excludeSelf);
                if (endCrossFromTee == null)
                {
                    DetectedExistingElbowHit endTeeFromElbow = TryDetectExistingElbowAtPoint(doc.Database, nextWcs, p, excludeSelf);
                    if (endTeeFromElbow != null)
                    {
                        Point3d prevPt = pathPts[pathPts.Count - 1];
                        Vector3d fromElbowToPrev = new Vector3d(prevPt.X - endTeeFromElbow.Center.X, prevPt.Y - endTeeFromElbow.Center.Y, 0.0);
                        if (fromElbowToPrev.Length > endTeeFromElbow.FitDist + 40.0)
                        {
                            Point3d landTeeMouthPt;
                            Vector3d snappedLandDir;
                            string teeSummary;
                            if (UpgradeElbowToTee(doc, endTeeFromElbow, fromElbowToPrev, p, out landTeeMouthPt, out snappedLandDir, out teeSummary))
                            {
                                insertedTees++;
                                nextWcs = landTeeMouthPt;
                                landedIntoExistingTrunk = true;
                                ed.WriteMessage(string.Format(
                                    "\n[TMC NÂNG CẤP CO → TÊ] Đã tự động thay Co 90° đích bằng Tê 3 ngả ({0}) nối khít 0.00mm!\n",
                                    teeSummary));
                                ed.UpdateScreen();
                            }
                        }
                    }
                }
                if (!landedIntoExistingTrunk && endCrossFromTee != null)
                {
                    Point3d prevPt = pathPts[pathPts.Count - 1];
                    Vector3d fromTeeToPrev = new Vector3d(prevPt.X - endCrossFromTee.Center.X, prevPt.Y - endCrossFromTee.Center.Y, 0.0);
                    double distToTee = fromTeeToPrev.Length;
                    Vector3d oppDir = (-endCrossFromTee.BranchDir).GetNormal();
                    double projOpp = fromTeeToPrev.DotProduct(oppDir);
                    double perpRatio = (distToTee > 10.0) ? (Math.Abs(projOpp) / distToTee) : 0.0;

                    if (projOpp > (endCrossFromTee.MainWidth / 2.0 + 160.0) && perpRatio >= 0.45)
                    {
                        string targetElev;
                        double targetZMm;
                        bool stampedEndNew;
                        if (TrySampleAndEnsureTrayElevation(doc, endCrossFromTee.TeeBlockId, endCrossFromTee.TeeParams ?? p, out targetElev, out targetZMm, out stampedEndNew))
                        {
                            if (endCrossFromTee.TeeParams != null) endCrossFromTee.TeeParams.ElevationText = targetElev;
                        }
                        else
                        {
                            targetElev = (endCrossFromTee.TeeParams != null) ? (endCrossFromTee.TeeParams.ElevationText ?? "") : "";
                            TryParseElevationMm(targetElev, out targetZMm);
                        }

                        string curElev = p.ElevationText ?? "+3.20m";
                        double curZMm = 3200.0;
                        TryParseElevationMm(curElev, out curZMm);

                        double chosenEndZ1 = targetZMm;
                        double chosenEndZ2 = curZMm;
                        bool endAddZTxt = false;
                        TmcElevMismatchAction endAct = AreSameElevation(targetElev, curElev)
                            ? TmcElevMismatchAction.UseOldElev
                            : ShowElevationMismatchXDataDialog(
                                "Tê đích hiện hữu (Cũ)", endCrossFromTee.TeeParams, endCrossFromTee.MainWidth, targetZMm,
                                p, curZMm, out chosenEndZ1, out chosenEndZ2, out endAddZTxt);
                        string chosenEndOldTxt = FormatElevMeters(chosenEndZ1);
                        string chosenEndNewTxt = FormatElevMeters(chosenEndZ2);

                        if (endAct == TmcElevMismatchAction.SkipPassOver)
                        {
                            ed.WriteMessage(string.Format(
                                "\n[TMC CAO ĐỘ] Đi vượt qua độc lập ở EL {0} (không đấu nối Tê đích EL {1}).\n",
                                curElev, targetElev));
                        }
                        else
                        {
                            bool needEndZ = (endAct == TmcElevMismatchAction.TransitionZ45 || endAct == TmcElevMismatchAction.TransitionZ90);
                            string endMode = needEndZ ? (endAct == TmcElevMismatchAction.TransitionZ90 ? "Z90" : "Z45") : "OLD";
                            CableTrayParams endConnP = CloneTrayParamsWithElevation(p, chosenEndOldTxt, chosenEndOldTxt, chosenEndNewTxt, endMode);

                            Point3d landCrossMouthPt;
                            string crossSummary;
                            if (UpgradeTeeToCross(doc, endCrossFromTee, endConnP, out landCrossMouthPt, out crossSummary))
                            {
                                insertedCrosses++;
                                Point3d finalLandPt = landCrossMouthPt;
                                if (needEndZ)
                                {
                                    CableTrayZOffsetKind zKind = (endAct == TmcElevMismatchAction.TransitionZ90)
                                        ? CableTrayZOffsetKind.Z90
                                        : CableTrayZOffsetKind.Z45;
                                    CableTrayParams zParams = CloneTrayParamsWithElevation(p, chosenEndNewTxt, chosenEndOldTxt, chosenEndNewTxt, endMode);
                                    zParams.AddAnnotations = endAddZTxt;
                                    Point3d zEntryPt;
                                    double zUsedLen;
                                    ObjectId zId = InsertTmcZOffsetAtPoint(doc, landCrossMouthPt, oppDir, zParams, chosenEndZ1, chosenEndZ2, zKind, out zEntryPt, out zUsedLen);
                                    if (!zId.IsNull)
                                    {
                                        finalLandPt = zEntryPt;
                                        p.SourceElevationText = chosenEndOldTxt;
                                        p.TargetElevationText = chosenEndNewTxt;
                                        p.ElevationTransitionMode = endMode;
                                        ed.WriteMessage(string.Format(
                                            "\n[TMC CHUYỂN CAO ĐỘ] Đã gắn khít {0} (EL {1} → {2}, L={3:0}mm) nối vào Chữ Thập đích!\n",
                                            zKind == CableTrayZOffsetKind.Z90 ? "Z90°" : "Z45°", chosenEndNewTxt, chosenEndOldTxt, zUsedLen));
                                    }
                                }
                                else if (!AreSameElevation(targetElev, curElev))
                                {
                                    p.ElevationText = chosenEndOldTxt;
                                    p.SourceElevationText = chosenEndOldTxt;
                                    p.TargetElevationText = chosenEndNewTxt;
                                    p.ElevationTransitionMode = "OLD";
                                }

                                nextWcs = finalLandPt;
                                landedIntoExistingTrunk = true;
                                ed.WriteMessage(string.Format(
                                    "\n[TMC NỐI CHỮ THẬP] Đã tự động nâng cấp Tê đích → Chữ Thập 4 miệng ({0})!\n",
                                    crossSummary));
                                ed.UpdateScreen();
                            }
                        }
                    }
                }

                if (!landedIntoExistingTrunk)
                {
                    DetectedMainTrayHit endTeeHit = TryDetectMainTrayAtPoint(doc.Database, nextWcs, p, excludeSelf);
                    if (endTeeHit != null)
                    {
                        Point3d prevPt = pathPts[pathPts.Count - 1];
                        Vector3d fromTargetToPrev = new Vector3d(prevPt.X - endTeeHit.TeeCenter.X, prevPt.Y - endTeeHit.TeeCenter.Y, 0.0);
                        double distToTarget = fromTargetToPrev.Length;
                        double projNormal = fromTargetToPrev.DotProduct(endTeeHit.MainNormal);
                        double perpRatio = (distToTarget > 10.0) ? (Math.Abs(projNormal) / distToTarget) : 0.0;

                        if (distToTarget > (endTeeHit.MainWidth / 2.0 + 160.0) && perpRatio >= 0.45)
                        {
                            string targetElev;
                            double targetZMm;
                            bool stampedEndNew;
                            if (TrySampleAndEnsureTrayElevation(doc, endTeeHit.MainBlockId, endTeeHit.MainParams ?? p, out targetElev, out targetZMm, out stampedEndNew))
                            {
                                if (endTeeHit.MainParams != null) endTeeHit.MainParams.ElevationText = targetElev;
                            }
                            else
                            {
                                targetElev = (endTeeHit.MainParams != null) ? (endTeeHit.MainParams.ElevationText ?? "") : "";
                                TryParseElevationMm(targetElev, out targetZMm);
                            }

                            string curElev = p.ElevationText ?? "+3.20m";
                            double curZMm = 3200.0;
                            TryParseElevationMm(curElev, out curZMm);

                            double chosenEndZ1 = targetZMm;
                            double chosenEndZ2 = curZMm;
                            bool endAddZTxt = false;
                            TmcElevMismatchAction endAct = AreSameElevation(targetElev, curElev)
                                ? TmcElevMismatchAction.UseOldElev
                                : ShowElevationMismatchXDataDialog(
                                    "Tuyến đích hiện hữu (Cũ)", endTeeHit.MainParams, endTeeHit.MainWidth, targetZMm,
                                    p, curZMm, out chosenEndZ1, out chosenEndZ2, out endAddZTxt);
                            string chosenEndOldTxt = FormatElevMeters(chosenEndZ1);
                            string chosenEndNewTxt = FormatElevMeters(chosenEndZ2);

                            if (endAct == TmcElevMismatchAction.SkipPassOver)
                            {
                                ed.WriteMessage(string.Format(
                                    "\n[TMC CAO ĐỘ] Đi vượt qua độc lập ở EL {0} (không đấu nối tuyến đích EL {1}).\n",
                                    curElev, targetElev));
                            }
                            else
                            {
                                // Xoay miệng Tê quay ngược về phía đốt máng đang lao vào để đón khít 100%
                                double sideSign = (projNormal >= 0.0) ? 1.0 : -1.0;
                                Vector3d teeBranchDir = endTeeHit.MainNormal * sideSign;
                                bool needEndZ = (endAct == TmcElevMismatchAction.TransitionZ45 || endAct == TmcElevMismatchAction.TransitionZ90);
                                string endMode = needEndZ ? (endAct == TmcElevMismatchAction.TransitionZ90 ? "Z90" : "Z45") : "OLD";
                                CableTrayParams endConnP = CloneTrayParamsWithElevation(p, chosenEndOldTxt, chosenEndOldTxt, chosenEndNewTxt, endMode);

                                Point3d landMouthPt;
                                double actualEndBranchW;
                                if (InsertBranchTeeAndSplitMainRun(doc, endTeeHit, teeBranchDir, endConnP, out landMouthPt, out actualEndBranchW))
                                {
                                    insertedTees++;
                                    Point3d finalLandPt = landMouthPt;
                                    if (needEndZ)
                                    {
                                        CableTrayZOffsetKind zKind = (endAct == TmcElevMismatchAction.TransitionZ90)
                                            ? CableTrayZOffsetKind.Z90
                                            : CableTrayZOffsetKind.Z45;
                                        CableTrayParams zParams = CloneTrayParamsWithElevation(p, chosenEndNewTxt, chosenEndOldTxt, chosenEndNewTxt, endMode);
                                        zParams.AddAnnotations = endAddZTxt;
                                        Point3d zEntryPt;
                                        double zUsedLen;
                                        ObjectId zId = InsertTmcZOffsetAtPoint(doc, landMouthPt, teeBranchDir, zParams, chosenEndZ1, chosenEndZ2, zKind, out zEntryPt, out zUsedLen);
                                        if (!zId.IsNull)
                                        {
                                            finalLandPt = zEntryPt;
                                            p.SourceElevationText = chosenEndOldTxt;
                                            p.TargetElevationText = chosenEndNewTxt;
                                            p.ElevationTransitionMode = endMode;
                                            ed.WriteMessage(string.Format(
                                                "\n[TMC CHUYỂN CAO ĐỘ] Đã gắn khít {0} (EL {1} → {2}, L={3:0}mm) nối vào Tê đích!\n",
                                                zKind == CableTrayZOffsetKind.Z90 ? "Z90°" : "Z45°", chosenEndNewTxt, chosenEndOldTxt, zUsedLen));
                                        }
                                    }
                                    else if (!AreSameElevation(targetElev, curElev))
                                    {
                                        p.ElevationText = chosenEndOldTxt;
                                        p.SourceElevationText = chosenEndOldTxt;
                                        p.TargetElevationText = chosenEndNewTxt;
                                        p.ElevationTransitionMode = "OLD";
                                    }

                                    nextWcs = finalLandPt;
                                    landedIntoExistingTrunk = true;
                                    ed.WriteMessage(string.Format(
                                        "\n[TMC NỐI TÊ] Đã tự động cắt tuyến đích W{0:F0}mm (EL {1}) và đấu nối Tê W{0:F0}→W{2:F0}mm!\n",
                                        endTeeHit.MainWidth, chosenEndOldTxt, actualEndBranchW));
                                    ed.UpdateScreen();
                                }
                            }
                        }
                    }
                }

                // C. Cơ chế 2: Kiểm tra đoạn thẳng đang vẽ có đi xuyên cắt ngang tuyến chính hiện có (cùng cao độ EL) -> Tự cắt & chèn Chữ Thập!
                if (nextWcs.DistanceTo(pathPts[pathPts.Count - 1]) >= 350.0)
                {
                    List<CrossingMainTrayHit> crossings = FindCrossingMainTraysAlongSegment(doc.Database, pathPts[pathPts.Count - 1], nextWcs, p, excludeSelf);
                    if (crossings != null && crossings.Count > 0)
                    {
                        Vector3d drawDir = new Vector3d(nextWcs.X - pathPts[pathPts.Count - 1].X, nextWcs.Y - pathPts[pathPts.Count - 1].Y, 0.0).GetNormal();
                        for (int ci = 0; ci < crossings.Count; ci++)
                        {
                            CrossingMainTrayHit cHit = crossings[ci];
                            Point3d entryMouthPt, exitMouthPt;
                            if (InsertCrossingCrossAndSplitMainRun(doc, cHit, p, drawDir, out entryMouthPt, out exitMouthPt))
                            {
                                insertedCrosses++;
                                // Chốt vĩnh viễn đoạn đến miệng vào Chữ Thập
                                if (entryMouthPt.DistanceTo(pathPts[pathPts.Count - 1]) >= 15.0)
                                {
                                    pathPts.Add(entryMouthPt);
                                    lastRes = RouteCableTrayAlongPointsInternal(doc, pathPts, p,
                                        oldEntitiesToErase: routeEntities,
                                        outCreatedIds: null,
                                        writeMessage: false,
                                        cornerStyleMap: cornerStyleMap);
                                }
                                // Khởi tạo chuỗi mới tiếp tục từ miệng ra Chữ Thập
                                pathPts.Clear();
                                cornerStyleMap.Clear();
                                pathPts.Add(exitMouthPt);
                                routeEntities.Clear();
                                ed.WriteMessage(string.Format(
                                    "\n[TMC CHỮ THẬP XUYÊN NGANG] Đã cắt tuyến chính W{0:F0}mm & chèn Chữ Thập {0:F0}×{0:F0}×{1:F0}×{1:F0}mm khít 0mm!\n",
                                    cHit.MainHit.MainWidth, p.WidthMm));
                                ed.UpdateScreen();
                            }
                        }
                    }
                }

                if (nextWcs.DistanceTo(pathPts[pathPts.Count - 1]) < 5.0)
                {
                    if (landedIntoExistingTrunk) break;
                    continue;
                }

                pathPts.Add(nextWcs);

                // HIỂN THỊ MÁNG CÁP NGAY LẬP TỨC: Cập nhật cơ sở dữ liệu và màn hình ngay tại điểm vừa pick!
                List<ObjectId> newCreatedIds = new List<ObjectId>();
                lastRes = RouteCableTrayAlongPointsInternal(doc, pathPts, p,
                    oldEntitiesToErase: routeEntities,
                    outCreatedIds: newCreatedIds,
                    writeMessage: false,
                    cornerStyleMap: cornerStyleMap);

                if (lastRes != null)
                {
                    lastRes.TeeCount = insertedTees;
                    lastRes.CrossCount = insertedCrosses;
                }
                routeEntities = newCreatedIds;
                ed.UpdateScreen();

                if (landedIntoExistingTrunk)
                {
                    // Đã đấu nối khít vào tuyến đích -> tự động hoàn tất nhánh gọn gàng
                    break;
                }
            }
            }
            finally
            {
                // Hoàn trả cao độ & bề rộng mặc định ban đầu ngay khi kết thúc hoặc bấm ESC
                p.ElevationText = originalElevText;
                p.WidthMm = originalWidthMm;
                p.SourceElevationText = null;
                p.TargetElevationText = null;
                p.ElevationTransitionMode = null;
            }

            if (pathPts.Count >= 2 && lastRes != null)
            {
                lastRes.TeeCount = insertedTees;
                lastRes.CrossCount = insertedCrosses;
                string typeStr = p.Type == CableTrayType.Ladder ? "Thang Cáp" : (p.Type == CableTrayType.Tray ? "Khay Cáp" : "Máng Cáp");
                ed.WriteMessage(string.Format("\n[TMC] Hoàn tất vẽ tuyến {0} ({1:F0}x{2:F0}mm{3}): Dài {4:F2}m ({5} cây {6:0.##}m), {7} Co 90°, {8} Co 45°, {9} Tê, {10} Chữ Thập, {11} Giá đỡ!\n",
                    typeStr, p.WidthMm, p.HeightMm, elevInfo, lastRes.TotalLengthM, lastRes.StandardStickCount, lastRes.StandardLengthM,
                    lastRes.Elbow90Count, lastRes.Elbow45Count, lastRes.TeeCount, lastRes.CrossCount, lastRes.SupportCount));
                return lastRes;
            }

            return lastRes;
        }

                /// <summary>
        /// XUẤT BẢNG BÓC TÁCH KHỐI LƯỢNG THANG MÁNG CÁP VÀO BẢN VẼ CAD (TCVN 9208:2012)
        /// </summary>
        public static void DrawCableTrayBOMTableInCad(Document doc, CableTrayRouteResult res, CableTrayParams p)
        {
            if (doc == null || res == null) return;
            Editor ed = doc.Editor;

            using (DocumentLock docLock = doc.LockDocument())
            {
                PromptPointOptions ppo = new PromptPointOptions("\n[TMC] Chọn điểm chèn Bảng Bóc Tách Khối Lượng Thang Máng Cáp trên CAD: ");
                PromptPointResult ppr = ed.GetPoint(ppo);
                if (ppr.Status != PromptStatus.OK) return;

                Point3d ucsPt = ppr.Value;
                Point3d wcsPt = ucsPt.TransformBy(ed.CurrentUserCoordinateSystem);

                Database db = doc.Database;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerElecTmc, 30);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    Table table = new Table();
                    table.TableStyle = db.Tablestyle;
                    table.Position = wcsPt;
                    table.Layer = LayerElecTmc;

                    double th = (p != null && p.TextHeightMm > 1.0) ? p.TextHeightMm : 200.0;
                    int rows = 10;
                    int cols = 5;
                    table.SetSize(rows, cols);
                    table.SetRowHeight(th * 2.1);
                    table.Rows[0].Height = th * 2.8;
                    table.Rows[1].Height = th * 2.3;
                    table.Columns[0].Width = th * 4.5;  // STT
                    table.Columns[1].Width = th * 30.0; // Hạng mục / Quy cách
                    table.Columns[2].Width = th * 5.5;  // ĐVT
                    table.Columns[3].Width = th * 8.0;  // Số lượng
                    table.Columns[4].Width = th * 22.0; // Ghi chú

                    // Header
                    table.Cells[0, 0].TextHeight = th * 1.35;
                    table.Cells[0, 0].Alignment = CellAlignment.MiddleCenter;
                    table.Cells[0, 0].TextString = "BẢNG TỔNG HỢP KHỐI LƯỢNG THANG MÁNG CÁP (TCVN 9208:2012)";

                    string[] headers = new string[] { "STT", "Danh Mục Thiết Bị / Phụ Kiện", "ĐVT", "Số Lượng", "Quy Cách Kỹ Thuật" };
                    for (int c = 0; c < cols; c++)
                    {
                        table.Cells[1, c].TextHeight = th * 1.05;
                        table.Cells[1, c].Alignment = CellAlignment.MiddleCenter;
                        table.Cells[1, c].TextString = headers[c];
                    }

                    double stdLenM = (res.StandardLengthM > 0.0) ? res.StandardLengthM : (p.StandardLengthM > 0.0 ? p.StandardLengthM : 2.5);
                    int stickCount = (res.StandardStickCount > 0) ? res.StandardStickCount : (res.TotalLengthM > 0.0 ? (int)Math.Ceiling(res.TotalLengthM / stdLenM) : 0);
                    string elevSpec = !string.IsNullOrEmpty(res.ElevationText) ? res.ElevationText : (p.ElevationText ?? "");
                    string elevNote = !string.IsNullOrEmpty(elevSpec) ? (" | EL " + elevSpec) : "";

                    int r = 2;
                    // Dòng 1: Thân máng (mét dài)
                    table.Cells[r, 0].TextString = "1";
                    table.Cells[r, 1].TextString = string.Format("Thân {0} W{1:F0}xH{2:F0}", res.TypeName, res.WidthMm, res.HeightMm);
                    table.Cells[r, 2].TextString = "m";
                    table.Cells[r, 3].TextString = string.Format("{0:F2}", res.TotalLengthM);
                    string matSpec = !string.IsNullOrEmpty(res.MaterialLabel) ? res.MaterialLabel : "Sơn tĩnh điện (STD)";
                    table.Cells[r, 4].TextString = string.Format("{0} d={1:F1}mm{2}", matSpec, res.ThicknessMm, elevNote);
                    r++;

                    // Dòng 2: Quy đổi số cây tiêu chuẩn theo spec điện
                    table.Cells[r, 0].TextString = "2";
                    table.Cells[r, 1].TextString = string.Format("Số cây tiêu chuẩn (L={0:0.##}m/cây)", stdLenM);
                    table.Cells[r, 2].TextString = "Cây";
                    table.Cells[r, 3].TextString = stickCount.ToString();
                    table.Cells[r, 4].TextString = "Quy đổi theo spec điện (làm tròn lên)";
                    r++;

                    // Dòng 3: Co 90°
                    table.Cells[r, 0].TextString = "3";
                    table.Cells[r, 1].TextString = string.Format("Co vuông 90° (Elbow 90) W{0:F0}xH{1:F0}", res.WidthMm, res.HeightMm);
                    table.Cells[r, 2].TextString = "Cái";
                    table.Cells[r, 3].TextString = res.Elbow90Count.ToString();
                    table.Cells[r, 4].TextString = "Phụ kiện cùng quy cách";
                    r++;

                    // Dòng 4: Co 45°
                    table.Cells[r, 0].TextString = "4";
                    table.Cells[r, 1].TextString = string.Format("Co lơi 45° (Elbow 45) W{0:F0}xH{1:F0}", res.WidthMm, res.HeightMm);
                    table.Cells[r, 2].TextString = "Cái";
                    table.Cells[r, 3].TextString = res.Elbow45Count.ToString();
                    table.Cells[r, 4].TextString = "Phụ kiện cùng quy cách";
                    r++;

                    // Dòng 5: Tê rẽ nhánh
                    table.Cells[r, 0].TextString = "5";
                    table.Cells[r, 1].TextString = string.Format("Tê rẽ nhánh (Tee) W{0:F0}xH{1:F0}", res.WidthMm, res.HeightMm);
                    table.Cells[r, 2].TextString = "Cái";
                    table.Cells[r, 3].TextString = res.TeeCount.ToString();
                    table.Cells[r, 4].TextString = "Block Tê tự co dãn theo cỡ 3 nhánh";
                    r++;

                    // Dòng 6: Chữ Thập (Cross) 4 nhánh
                    table.Cells[r, 0].TextString = "6";
                    table.Cells[r, 1].TextString = string.Format("Ngã tư Chữ Thập (Cross) W{0:F0}xH{1:F0}", res.WidthMm, res.HeightMm);
                    table.Cells[r, 2].TextString = "Cái";
                    table.Cells[r, 3].TextString = res.CrossCount.ToString();
                    table.Cells[r, 4].TextString = "Block Chữ Thập tự co dãn 4 miệng độc lập";
                    r++;

                    // Dòng 7: Giá đỡ Unistrut
                    table.Cells[r, 0].TextString = "7";
                    table.Cells[r, 1].TextString = string.Format("Bộ giá đỡ ti ren Unistrut NTT-GIADO (L={0:F0}mm)", res.WidthMm + 200.0);
                    table.Cells[r, 2].TextString = "Bộ";
                    table.Cells[r, 3].TextString = res.SupportCount.ToString();
                    table.Cells[r, 4].TextString = string.Format("Nhô 100mm mỗi đầu, bước {0:F1}m", p.SupportSpacingM);
                    r++;

                    // Dòng 8: Khối lượng tôn ước tính
                    table.Cells[r, 0].TextString = "8";
                    table.Cells[r, 1].TextString = "Khối lượng tôn tấm ước tính";
                    table.Cells[r, 2].TextString = "Kg";
                    table.Cells[r, 3].TextString = string.Format("{0:F1}", res.SheetMetalWeightKg);
                    table.Cells[r, 4].TextString = "Tỷ trọng thép 7.85 T/m³ + 15% hao hụt";
                    r++;

                    for (int ri = 2; ri < rows; ri++)
                    {
                        for (int ci = 0; ci < cols; ci++)
                        {
                            table.Cells[ri, ci].TextHeight = th;
                            table.Cells[ri, ci].Alignment = (ci == 1 || ci == 4) ? CellAlignment.MiddleLeft : CellAlignment.MiddleCenter;
                        }
                    }

                    table.GenerateLayout();
                    btr.AppendEntity(table);
                    tr.AddNewlyCreatedDBObject(table, true);
                    tr.Commit();

                    ed.WriteMessage("\n[TMC] Đã chèn thành công Bảng Bóc Tách Khối Lượng vào bản vẽ!");
                }
            }
        }

        /// <summary>
        /// Cập nhật kích thước (Scale, Dynamic Properties và Attribute WxH) cho các BlockReference được chọn
        /// </summary>
        public static int UpdateBlockReferenceDimensions(Document doc, CableTrayParams p, SelectionSet explicitSelection = null)
        {
            if (doc == null || p == null) return 0;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            int updatedCount = 0;

            using (DocumentLock docLock = doc.LockDocument())
            {
                SelectionSet sset = explicitSelection;
                if (sset == null || sset.Count == 0)
                {
                    PromptSelectionResult psr = ed.SelectImplied();
                    if (psr.Status == PromptStatus.OK && psr.Value != null && psr.Value.Count > 0)
                    {
                        sset = psr.Value;
                    }
                }

                if (sset == null || sset.Count == 0)
                {
                    PromptSelectionOptions pso = new PromptSelectionOptions();
                    pso.MessageForAdding = "\n[NTT TOOLS] Chọn các Block Thang Máng Cáp cần cập nhật kích thước: ";
                    pso.AllowDuplicates = false;
                    pso.RejectObjectsFromNonCurrentSpace = true;

                    TypedValue[] tvs = new TypedValue[] { new TypedValue((int)DxfCode.Start, "INSERT,MTEXT") };
                    SelectionFilter filter = new SelectionFilter(tvs);
                    PromptSelectionResult psrUser = ed.GetSelection(pso, filter);
                    if (psrUser.Status == PromptStatus.OK && psrUser.Value != null)
                    {
                        sset = psrUser.Value;
                    }
                }

                if (sset == null || sset.Count == 0)
                {
                    ed.WriteMessage("\n[NTT TOOLS] Không có Block hoặc Nhãn Thang Máng Cáp nào được chọn!");
                    return 0;
                }

                string attrValue = string.Format("W{0:F0}xH{1:F0}", p.WidthMm, p.HeightMm);
                string elevVal = !string.IsNullOrEmpty(p.ElevationText) ? p.ElevationText.Trim() : "";

                // Pre-tạo sẵn các định nghĩa Block Tê, Chữ Thập & template Khay Cáp theo cỡ mới ngoài Transaction ghi chính
                bool needTrayTee = false, needTrunkingTee = false, needLadderTee = false, needTrayTemplate = false;
                bool needTrayCross = false, needTrunkingCross = false, needLadderCross = false, needSupportTemplate = false;
                using (Transaction trScan = db.TransactionManager.StartTransaction())
                {
                    foreach (SelectedObject so in sset)
                    {
                        if (so == null || !so.ObjectId.IsValid || so.ObjectId.IsErased) continue;
                        BlockReference brScan = trScan.GetObject(so.ObjectId, OpenMode.ForRead, false) as BlockReference;
                        if (brScan == null || brScan.IsErased) continue;
                        string bn = GetEffectiveBlockName(brScan, trScan).ToUpperInvariant();
                        if (bn.Contains("GIADO")) needSupportTemplate = true;
                        else if (bn.Contains("CROSS"))
                        {
                            if (bn.Contains("LADDER")) needLadderCross = true;
                            else if (bn.Contains("TRUNKING")) needTrunkingCross = true;
                            else needTrayCross = true;
                        }
                        else if (bn.Contains("TEE"))
                        {
                            if (bn.Contains("LADDER")) needLadderTee = true;
                            else if (bn.Contains("TRUNKING")) needTrunkingTee = true;
                            else needTrayTee = true;
                        }
                        else if (bn.Contains("ELBOW") && !bn.Contains("UP") && !bn.Contains("DOWN"))
                        {
                            needTrayTemplate = true;
                        }
                        else
                        {
                            CableTrayType tmpType;
                            double tmpW, tmpL;
                            if (TryParseSizedSegmentBlockName(bn, out tmpType, out tmpW, out tmpL))
                            {
                                needTrayTemplate = true;
                            }
                        }
                    }
                    trScan.Commit();
                }
                ObjectId newTrayTeeId = needTrayTee ? EnsureSizedTeeBlockDefinition(db, CableTrayType.Tray, p.WidthMm, p.WidthMm) : ObjectId.Null;
                ObjectId newTrunkingTeeId = needTrunkingTee ? EnsureSizedTeeBlockDefinition(db, CableTrayType.Trunking, p.WidthMm, p.WidthMm) : ObjectId.Null;
                ObjectId newLadderTeeId = needLadderTee ? EnsureSizedTeeBlockDefinition(db, CableTrayType.Ladder, p.WidthMm, p.WidthMm) : ObjectId.Null;
                ObjectId newTrayCrossId = needTrayCross ? EnsureSizedCrossBlockDefinition(db, CableTrayType.Tray, p.WidthMm, p.WidthMm, p.WidthMm, p.WidthMm) : ObjectId.Null;
                ObjectId newTrunkingCrossId = needTrunkingCross ? EnsureSizedCrossBlockDefinition(db, CableTrayType.Trunking, p.WidthMm, p.WidthMm, p.WidthMm, p.WidthMm) : ObjectId.Null;
                ObjectId newLadderCrossId = needLadderCross ? EnsureSizedCrossBlockDefinition(db, CableTrayType.Ladder, p.WidthMm, p.WidthMm, p.WidthMm, p.WidthMm) : ObjectId.Null;
                ObjectId baseTrayTemplateId = needTrayTemplate ? EnsureBlockImported(db, "NTT_Cable_Tray", "NTT Cable tray.dwg", true) : ObjectId.Null;
                ObjectId baseSupportTemplateId = needSupportTemplate ? EnsureBlockImported(db, "NTT_GIADO", "NTT-GIADO.dwg") : ObjectId.Null;

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    foreach (SelectedObject so in sset)
                    {
                        if (so == null || !so.ObjectId.IsValid || so.ObjectId.IsErased) continue;
                        DBObject rawObj = tr.GetObject(so.ObjectId, OpenMode.ForWrite, false);
                        if (rawObj == null || rawObj.IsErased) continue;

                        // Cập nhật nhãn MText trên layer MEP_ELEC_TMC_TEXT nếu kỹ sư quét chọn kèm
                        MText mt = rawObj as MText;
                        if (mt != null && string.Equals(mt.Layer, LayerElecTmcText, StringComparison.OrdinalIgnoreCase))
                        {
                            string oldTxt = mt.Contents ?? "";
                            string lenPart = "";
                            System.Text.RegularExpressions.Match lm = System.Text.RegularExpressions.Regex.Match(oldTxt, @"\(L=[^)]+\)");
                            if (lm.Success) lenPart = " " + lm.Value;
                            string prefix = oldTxt.ToUpperInvariant().Contains("THANG") ? "THANG CÁP"
                                : (oldTxt.ToUpperInvariant().Contains("KHAY") ? "KHAY CÁP" : "MÁNG CÁP");
                            string elevPart = !string.IsNullOrEmpty(elevVal) ? (" - EL " + elevVal) : "";
                            mt.Contents = string.Format("{0} {1:F0}x{2:F0}{3}{4}", prefix, p.WidthMm, p.HeightMm, elevPart, lenPart);
                            StampTmcXData(db, tr, mt, p);
                            updatedCount++;
                            continue;
                        }

                        BlockReference bref = rawObj as BlockReference;
                        if (bref == null) continue;

                        string bName = GetEffectiveBlockName(bref, tr).ToUpperInvariant();

                        bool isSupport = bName.Contains("GIADO");
                        bool isCross = bName.Contains("CROSS");
                        bool isTee = !isCross && bName.Contains("TEE");
                        bool isElbowRiser = bName.Contains("ELBOW_UP") || bName.Contains("ELBOW UP") || bName.Contains("ELBOW_DOWN") || bName.Contains("ELBOW DOWN");
                        bool isElbow90 = !isElbowRiser && bName.Contains("ELBOW") && !bName.Contains("45");
                        bool isElbow45 = !isElbowRiser && bName.Contains("ELBOW") && bName.Contains("45");
                        bool isLadder = bName.Contains("LADDER");

                        if (isElbowRiser)
                        {
                            bool rUp = bName.Contains("UP");
                            double rz1 = 3200.0, rz2 = rUp ? 6200.0 : 300.0;
                            bool xdUp; double xdz1, xdz2;
                            if (TryReadTmcRiserXData(bref, out xdUp, out xdz1, out xdz2))
                            {
                                rUp = xdUp; rz1 = xdz1; rz2 = xdz2;
                            }
                            CableTrayType rType = isLadder ? CableTrayType.Ladder : (bName.Contains("TRUNKING") ? CableTrayType.Trunking : CableTrayType.Tray);
                            string tplDwg = isLadder
                                ? (rUp ? "NTT Elbow up ladder.dwg" : "NTT Elbow down ladder.dwg")
                                : (rUp ? "NTT Elbow up cable tray.dwg" : "NTT Elbow down cable tray.dwg");
                            string tplName = isLadder
                                ? (rUp ? "_TPL_NTT_Elbow_Up_Ladder" : "_TPL_NTT_Elbow_Down_Ladder")
                                : (rUp ? "_TPL_NTT_Elbow_Up_Tray" : "_TPL_NTT_Elbow_Down_Tray");
                            ObjectId tplId = EnsureBlockImported(db, tplName, tplDwg);
                            if (!tplId.IsNull && bref.OwnerId.IsValid)
                            {
                                double newPortX, newShaftX;
                                ObjectId sizedRiserId = EnsureSizedRiserBlockInTransaction(db, tr, tplId, rType, rUp, p.WidthMm, p.HeightMm, out newPortX, out newShaftX, p.RiserStyle);
                                BlockTableRecord ownerBtr = tr.GetObject(bref.OwnerId, OpenMode.ForWrite) as BlockTableRecord;
                                if (!sizedRiserId.IsNull && ownerBtr != null)
                                {
                                    BlockReference newRiserBr = new BlockReference(bref.Position, sizedRiserId);
                                    newRiserBr.Layer = bref.Layer;
                                    newRiserBr.Color = bref.Color;
                                    newRiserBr.Rotation = bref.Rotation;
                                    newRiserBr.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                                    ownerBtr.AppendEntity(newRiserBr);
                                    tr.AddNewlyCreatedDBObject(newRiserBr, true);
                                    AttachAttributesToBlockReference(newRiserBr, sizedRiserId, tr, p, Math.Abs(rz2 - rz1));
                                    StampTmcRiserXData(db, tr, newRiserBr, p, rUp, rz1, rz2);
                                    bref.Erase(true);
                                    updatedCount++;
                                    continue;
                                }
                            }
                        }
                        else if (isSupport)
                        {
                            double supLen = p.WidthMm + 200.0;
                            if (!baseSupportTemplateId.IsNull && bref.OwnerId.IsValid)
                            {
                                ObjectId sizedSupId = EnsureSizedSupportBlockInTransaction(db, tr, baseSupportTemplateId, supLen);
                                BlockTableRecord ownerBtr = tr.GetObject(bref.OwnerId, OpenMode.ForWrite) as BlockTableRecord;
                                if (!sizedSupId.IsNull && ownerBtr != null)
                                {
                                    BlockReference newSupBr = new BlockReference(bref.Position, sizedSupId);
                                    newSupBr.Layer = bref.Layer;
                                    newSupBr.Color = bref.Color;
                                    newSupBr.Rotation = bref.Rotation;
                                    newSupBr.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                                    ownerBtr.AppendEntity(newSupBr);
                                    tr.AddNewlyCreatedDBObject(newSupBr, true);
                                    AttachAttributesToBlockReference(newSupBr, sizedSupId, tr, p, supLen);
                                    bref.Erase(true);
                                    updatedCount++;
                                    continue;
                                }
                            }
                            bref.ScaleFactors = new Scale3d(supLen / 300.0, 1.0, 1.0);
                        }
                        else if (isCross)
                        {
                            ObjectId targetCrossBtrId = isLadder ? newLadderCrossId
                                : (bName.Contains("TRUNKING") ? newTrunkingCrossId : newTrayCrossId);
                            if (!targetCrossBtrId.IsNull && bref.OwnerId.IsValid)
                            {
                                BlockTableRecord ownerBtr = tr.GetObject(bref.OwnerId, OpenMode.ForWrite) as BlockTableRecord;
                                if (ownerBtr != null)
                                {
                                    BlockReference newCrossBr = new BlockReference(bref.Position, targetCrossBtrId);
                                    newCrossBr.Layer = bref.Layer;
                                    newCrossBr.Color = bref.Color;
                                    newCrossBr.Rotation = bref.Rotation;
                                    newCrossBr.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                                    ownerBtr.AppendEntity(newCrossBr);
                                    tr.AddNewlyCreatedDBObject(newCrossBr, true);
                                    AttachAttributesToBlockReference(newCrossBr, targetCrossBtrId, tr, p, p.WidthMm);
                                    StampTmcXData(db, tr, newCrossBr, p);
                                    bref.Erase(true);
                                    updatedCount++;
                                    continue;
                                }
                            }
                        }
                        else if (isTee)
                        {
                            ObjectId targetTeeBtrId = isLadder ? newLadderTeeId
                                : (bName.Contains("TRUNKING") ? newTrunkingTeeId : newTrayTeeId);
                            if (!targetTeeBtrId.IsNull && bref.OwnerId.IsValid)
                            {
                                BlockTableRecord ownerBtr = tr.GetObject(bref.OwnerId, OpenMode.ForWrite) as BlockTableRecord;
                                if (ownerBtr != null)
                                {
                                    BlockReference newTeeBr = new BlockReference(bref.Position, targetTeeBtrId);
                                    newTeeBr.Layer = bref.Layer;
                                    newTeeBr.Color = bref.Color;
                                    newTeeBr.Rotation = bref.Rotation;
                                    newTeeBr.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                                    ownerBtr.AppendEntity(newTeeBr);
                                    tr.AddNewlyCreatedDBObject(newTeeBr, true);
                                    AttachAttributesToBlockReference(newTeeBr, targetTeeBtrId, tr, p, p.WidthMm);
                                    StampTmcXData(db, tr, newTeeBr, p);
                                    bref.Erase(true);
                                    updatedCount++;
                                    continue;
                                }
                            }
                            ApplyTeeDynamicWidths(bref, p.WidthMm, p.WidthMm);
                        }
                        else if (isElbow90 || isElbow45)
                        {
                            if (bref.OwnerId.IsValid)
                            {
                                CableTrayType elType = isLadder
                                    ? CableTrayType.Ladder
                                    : (bName.Contains("TRUNKING") ? CableTrayType.Trunking : (bName.Contains("TRAY") ? CableTrayType.Tray : p.Type));
                                double elRad = p.BendRadiusMm > 50.0 ? p.BendRadiusMm : 150.0;
                                double dummyFitDist;
                                ObjectId newElBtrId = EnsureSizedCurvedElbowBlockInTransaction(
                                    db, tr, baseTrayTemplateId, elType, isElbow45, p.WidthMm, elRad, out dummyFitDist, p.ElbowStyle);
                                BlockTableRecord ownerBtr = tr.GetObject(bref.OwnerId, OpenMode.ForWrite) as BlockTableRecord;
                                if (!newElBtrId.IsNull && ownerBtr != null)
                                {
                                    double newRot = bref.Rotation;
                                    if (bref.ScaleFactors.Y < 0.0)
                                    {
                                        newRot = isElbow45 ? (bref.Rotation - 0.75 * Math.PI) : (bref.Rotation - 0.5 * Math.PI);
                                    }
                                    BlockReference newElBr = new BlockReference(bref.Position, newElBtrId);
                                    newElBr.Layer = bref.Layer;
                                    newElBr.Color = bref.Color;
                                    newElBr.Rotation = newRot;
                                    newElBr.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                                    ownerBtr.AppendEntity(newElBr);
                                    tr.AddNewlyCreatedDBObject(newElBr, true);
                                    AttachAttributesToBlockReference(newElBr, newElBtrId, tr, p, p.WidthMm);
                                    StampTmcXData(db, tr, newElBr, p);
                                    bref.Erase(true);
                                    updatedCount++;
                                    continue;
                                }
                            }
                        }
                        else
                        {
                            CableTrayType parsedSegType;
                            double oldSegW, oldSegL;
                            if (TryParseSizedSegmentBlockName(bName, out parsedSegType, out oldSegW, out oldSegL) &&
                                !baseTrayTemplateId.IsNull && bref.OwnerId.IsValid)
                            {
                                double actualLen = oldSegL * Math.Abs(bref.ScaleFactors.X);
                                ObjectId newSegBtrId = EnsureSizedSegmentBlockInTransaction(db, tr, baseTrayTemplateId, parsedSegType, actualLen, p.WidthMm);
                                BlockTableRecord ownerBtr = tr.GetObject(bref.OwnerId, OpenMode.ForWrite) as BlockTableRecord;
                                if (!newSegBtrId.IsNull && ownerBtr != null)
                                {
                                    BlockReference newSegBr = new BlockReference(bref.Position, newSegBtrId);
                                    newSegBr.Layer = bref.Layer;
                                    newSegBr.Color = bref.Color;
                                    newSegBr.Rotation = bref.Rotation;
                                    newSegBr.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                                    ownerBtr.AppendEntity(newSegBr);
                                    tr.AddNewlyCreatedDBObject(newSegBr, true);
                                    AttachAttributesToBlockReference(newSegBr, newSegBtrId, tr, p, actualLen);
                                    StampTmcXData(db, tr, newSegBr, p);
                                    bref.Erase(true);
                                    updatedCount++;
                                    continue;
                                }
                            }

                            bool updatedDynWidth = false;
                            if (bref.IsDynamicBlock)
                            {
                                foreach (DynamicBlockReferenceProperty prop in bref.DynamicBlockReferencePropertyCollection)
                                {
                                    if (prop.ReadOnly) continue;
                                    string pName = prop.PropertyName;
                                    if (pName.Equals("Width", StringComparison.OrdinalIgnoreCase) ||
                                        pName.Equals("ChieuRong", StringComparison.OrdinalIgnoreCase) ||
                                        pName.Equals("W", StringComparison.OrdinalIgnoreCase) ||
                                        pName.Equals("Distance2", StringComparison.OrdinalIgnoreCase) ||
                                        pName.Equals("WidthMm", StringComparison.OrdinalIgnoreCase))
                                    {
                                        try { prop.Value = p.WidthMm; updatedDynWidth = true; } catch { }
                                    }
                                }
                            }
                            if (!updatedDynWidth)
                            {
                                double scaleY = p.WidthMm / 300.0;
                                bref.ScaleFactors = new Scale3d(bref.ScaleFactors.X, scaleY, 1.0);
                            }
                        }

                        // Cập nhật thuộc tính Attributes (kích thước WxH & cao độ EL)
                        bool foundAttr = false;
                        foreach (ObjectId attId in bref.AttributeCollection)
                        {
                            if (!attId.IsValid || attId.IsErased) continue;
                            AttributeReference attRef = tr.GetObject(attId, OpenMode.ForWrite, false) as AttributeReference;
                            if (attRef != null)
                            {
                                string tag = (attRef.Tag ?? "").ToUpperInvariant();
                                if (tag == "CABLETRAY" || tag == "LADDER" || tag == "WXH" || tag == "SIZE" || tag == "DIMENSION")
                                {
                                    attRef.TextString = attrValue;
                                    foundAttr = true;
                                }
                                else if (tag == "ELEV" || tag == "EL" || tag == "CAODO" || tag == "ELEVATION" || tag == "BOP" || tag == "COP")
                                {
                                    attRef.TextString = elevVal;
                                    foundAttr = true;
                                }
                            }
                        }

                        // Nếu BlockReference chưa có AttributeReference, tự động bổ sung
                        if (!foundAttr)
                        {
                            AttachAttributesToBlockReference(bref, bref.BlockTableRecord, tr, p, 1000.0);
                        }
                        else
                        {
                            StampTmcXData(db, tr, bref, p);
                        }

                        updatedCount++;
                    }

                    tr.Commit();
                }

                string elevMsg = !string.IsNullOrEmpty(elevVal) ? (" | EL " + elevVal) : "";
                ed.WriteMessage(string.Format("\n[NTT TOOLS] Đã tự động điều chỉnh {0} đối tượng Thang Máng Cáp theo thông số {1}{2}!",
                    updatedCount, attrValue, elevMsg));
            }

            return updatedCount;
        }

        /// <summary>
        /// Tạo Block tĩnh chuẩn WxH (tỷ lệ 1:1, loại bỏ sạch các mũi tên xanh Dynamic Grips) từ Block DWG thư viện
        /// bằng cách set Dynamic Property Width1 = W, Height = H rồi Explode đóng băng hình học gốc.
        /// </summary>
        public static int ChangeSelectedTmcFittingStyle(Document doc)
        {
            if (doc == null) return 0;
            Editor ed = doc.Editor;
            Database db = doc.Database;

            PromptSelectionOptions pso = new PromptSelectionOptions();
            pso.MessageForAdding = "\n[NTTTMCPK] Chọn các phụ kiện / tuyến Thang Máng Cáp cần đổi kiểu phụ kiện (XDATA): ";
            PromptSelectionResult psr = ed.GetSelection(pso);
            if (psr.Status != PromptStatus.OK || psr.Value == null || psr.Value.Count == 0) return 0;

            CableTrayParams sampleP = new CableTrayParams { Type = CableTrayType.Tray, WidthMm = 300.0, HeightMm = 100.0 };
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (SelectedObject so in psr.Value)
                {
                    if (so == null || !so.ObjectId.IsValid || so.ObjectId.IsErased) continue;
                    Entity ent = tr.GetObject(so.ObjectId, OpenMode.ForRead, false) as Entity;
                    CableTrayParams rd;
                    if (ent != null && TryReadTmcXData(ent, out rd) && rd != null)
                    {
                        sampleP = rd;
                        break;
                    }
                }
                tr.Commit();
            }

            EnsureTmcRouteFittingStyleChosen(sampleP, ed, true);
            if (!sampleP.HasExplicitFittingStyle) return 0;
            int updated = UpdateBlockReferenceDimensions(doc, sampleP, psr.Value);
            ed.WriteMessage(string.Format("\n[NTTTMCPK] Đã cập nhật kiểu phụ kiện ({0} / {1}) cho {2} đối tượng!\n",
                sampleP.ElbowStyle, sampleP.RiserStyle, updated));
            return updated;
        }

        private static ObjectId EnsureSizedRiserBlockInTransaction(
            Database db,
            Transaction tr,
            ObjectId templateBtrId,
            CableTrayType type,
            bool isUp,
            double widthMm,
            double heightMm,
            out double portLocalX,
            out double shaftLocalX,
            TmcRiserStyle riserStyle = TmcRiserStyle.Miter45)
        {
            double wClamped = Math.Max(50.0, widthMm);
            double hClamped = Math.Max(40.0, heightMm);
            int wInt = (int)Math.Round(wClamped);
            int hInt = (int)Math.Round(hClamped);
            bool isLadder = (type == CableTrayType.Ladder);
            portLocalX = 200.0 + hClamped;
            shaftLocalX = hClamped * 0.5;

            if (db == null || tr == null || templateBtrId.IsNull || !templateBtrId.IsValid) return templateBtrId;

            string sysTag = isLadder ? "Ladder" : (type == CableTrayType.Tray ? "Tray" : "Trunking");
            string dirTag = isUp ? "Up" : "Down";
            string rSuffix = (riserStyle == TmcRiserStyle.Square90) ? "_Sq"
                : (riserStyle == TmcRiserStyle.Curved ? "_R150" : "");
            string sizedName = string.Format("NTT_Elbow_{0}_{1}_{2}x{3}{4}", dirTag, sysTag, wInt, hInt, rSuffix);

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            BlockTableRecord existingBtrToRebuild = null;
            double minTargetLen = hClamped + 100.0; // Tối thiểu 100mm cổ phẳng bắt vít theo chuẩn nhà sản xuất
            if (bt.Has(sizedName))
            {
                ObjectId existingId = bt[sizedName];
                if (existingId.IsValid && !existingId.IsErased)
                {
                    bool cacheValid = false;
                    try
                    {
                        BlockTableRecord exBtr = tr.GetObject(existingId, OpenMode.ForRead) as BlockTableRecord;
                        if (exBtr != null && !exBtr.IsErased)
                        {
                            double exMinX = double.MaxValue, exMaxX = double.MinValue;
                            double exMinY = double.MaxValue, exMaxY = double.MinValue;
                            foreach (ObjectId eid in exBtr)
                            {
                                Entity e = tr.GetObject(eid, OpenMode.ForRead, false) as Entity;
                                if (e == null || e is AttributeDefinition) continue;
                                try
                                {
                                    Extents3d ex = e.GeometricExtents;
                                    if (ex.MinPoint.X < exMinX) exMinX = ex.MinPoint.X;
                                    if (ex.MaxPoint.X > exMaxX) exMaxX = ex.MaxPoint.X;
                                    if (ex.MinPoint.Y < exMinY) exMinY = ex.MinPoint.Y;
                                    if (ex.MaxPoint.Y > exMaxY) exMaxY = ex.MaxPoint.Y;
                                }
                                catch { }
                            }
                            double cachedW = (exMaxY > exMinY) ? (exMaxY - exMinY) : 0.0;
                            double cachedL = (exMaxX > exMinX) ? (exMaxX - exMinX) : 0.0;
                            if (Math.Abs(cachedW - wClamped) <= 2.0 && cachedL >= minTargetLen - 2.0)
                            {
                                if (exMaxX > 50.0) portLocalX = exMaxX;
                                cacheValid = true;
                            }
                            else
                            {
                                existingBtrToRebuild = exBtr;
                            }
                        }
                    }
                    catch { }
                    if (cacheValid) return existingId;
                }
            }

            // Chèn tạm Dynamic Block thư viện ở tỷ lệ 1:1, gán Width1=W & Height=H rồi Explode đóng băng vào Block tĩnh
            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
            BlockReference tempBr = new BlockReference(Point3d.Origin, templateBtrId);
            tempBr.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
            ms.AppendEntity(tempBr);
            tr.AddNewlyCreatedDBObject(tempBr, true);

            if (tempBr.IsDynamicBlock)
            {
                foreach (DynamicBlockReferenceProperty prop in tempBr.DynamicBlockReferencePropertyCollection)
                {
                    if (prop.ReadOnly) continue;
                    string pn = (prop.PropertyName ?? "").Trim();
                    try
                    {
                        if (pn.Equals("Width1", StringComparison.OrdinalIgnoreCase) ||
                            pn.Equals("Width", StringComparison.OrdinalIgnoreCase) ||
                            pn.Equals("Distance1", StringComparison.OrdinalIgnoreCase) ||
                            pn.Equals("Distance", StringComparison.OrdinalIgnoreCase) ||
                            pn.Equals("W", StringComparison.OrdinalIgnoreCase) ||
                            pn.Equals("ChieuRong", StringComparison.OrdinalIgnoreCase))
                        {
                            prop.Value = wClamped;
                        }
                        else if (pn.Equals("Height", StringComparison.OrdinalIgnoreCase) ||
                                 pn.Equals("Height1", StringComparison.OrdinalIgnoreCase) ||
                                 pn.Equals("Distance2", StringComparison.OrdinalIgnoreCase) ||
                                 pn.Equals("H", StringComparison.OrdinalIgnoreCase) ||
                                 pn.Equals("ChieuCao", StringComparison.OrdinalIgnoreCase))
                        {
                            prop.Value = hClamped;
                        }
                    }
                    catch { }
                }
                try { tempBr.RecordGraphicsModified(true); } catch { }
            }

            DBObjectCollection exploded = new DBObjectCollection();
            try
            {
                tempBr.Explode(exploded);
            }
            catch { }

            tempBr.Erase(true);

            if (exploded.Count == 0) return templateBtrId;

            double minX = double.MaxValue;
            double maxXNew = double.MinValue;
            double minY = double.MaxValue;
            double maxYNew = double.MinValue;
            for (int i = 0; i < exploded.Count; i++)
            {
                Entity ent = exploded[i] as Entity;
                if (ent == null || ent is AttributeDefinition) continue;
                try
                {
                    Extents3d ex = ent.GeometricExtents;
                    if (ex.MinPoint.X < minX) minX = ex.MinPoint.X;
                    if (ex.MaxPoint.X > maxXNew) maxXNew = ex.MaxPoint.X;
                    if (ex.MinPoint.Y < minY) minY = ex.MinPoint.Y;
                    if (ex.MaxPoint.Y > maxYNew) maxYNew = ex.MaxPoint.Y;
                }
                catch { }
            }

            double shiftX = (minX < double.MaxValue && Math.Abs(minX) > 0.1) ? -minX : 0.0;
            double shiftY = (minY < double.MaxValue && maxYNew > double.MinValue) ? -((minY + maxYNew) * 0.5) : 0.0;
            double actualL = (maxXNew > minX) ? (maxXNew - minX) : 0.0;
            double actualW = (maxYNew > minY) ? (maxYNew - minY) : 0.0;

            double scaleX = (actualL > 10.0 && actualL < minTargetLen - 2.0) ? (minTargetLen / actualL) : 1.0;
            double scaleY = (actualW > 1.0 && Math.Abs(actualW - wClamped) > 2.0) ? (wClamped / actualW) : 1.0;
            if (actualL > 50.0)
                portLocalX = actualL * scaleX;
            else
                portLocalX = minTargetLen;

            BlockTableRecord targetBtr;
            ObjectId targetBtrId;
            if (existingBtrToRebuild != null)
            {
                existingBtrToRebuild.UpgradeOpen();
                List<ObjectId> staleIds = new List<ObjectId>();
                foreach (ObjectId oldEid in existingBtrToRebuild) staleIds.Add(oldEid);
                for (int si = 0; si < staleIds.Count; si++)
                {
                    try
                    {
                        DBObject oldObj = tr.GetObject(staleIds[si], OpenMode.ForWrite, false);
                        if (oldObj != null && !oldObj.IsErased) oldObj.Erase(true);
                    }
                    catch { }
                }
                existingBtrToRebuild.Origin = Point3d.Origin;
                targetBtr = existingBtrToRebuild;
                targetBtrId = existingBtrToRebuild.ObjectId;
            }
            else
            {
                bt.UpgradeOpen();
                BlockTableRecord newBtr = new BlockTableRecord();
                newBtr.Name = sizedName;
                newBtr.Origin = Point3d.Origin;
                targetBtrId = bt.Add(newBtr);
                tr.AddNewlyCreatedDBObject(newBtr, true);
                targetBtr = newBtr;
            }

            bool needNonUniform = Math.Abs(scaleX - 1.0) > 1e-4 || Math.Abs(scaleY - 1.0) > 1e-4;
            Matrix3d shiftMat = Matrix3d.Displacement(new Vector3d(shiftX, shiftY, 0.0));
            for (int i = 0; i < exploded.Count; i++)
            {
                Entity ent = exploded[i] as Entity;
                if (ent == null) continue;
                if (needNonUniform)
                {
                    TransformEntityLocalXY(ent, shiftX, shiftY, scaleX, scaleY);
                }
                else if (Math.Abs(shiftX) > 0.1 || Math.Abs(shiftY) > 0.1)
                {
                    try { ent.TransformBy(shiftMat); } catch { }
                }
                ent.Layer = "0";
                ent.Color = Color.FromColorIndex(ColorMethod.ByBlock, 0);
                targetBtr.AppendEntity(ent);
                tr.AddNewlyCreatedDBObject(ent, true);
            }

            return targetBtrId;
        }

        private static void TransformEntityLocalXY(Entity ent, double shiftX, double shiftY, double scaleX, double scaleY)
        {
            if (ent == null) return;
            try
            {
                Line ln = ent as Line;
                if (ln != null)
                {
                    ln.StartPoint = new Point3d((ln.StartPoint.X + shiftX) * scaleX, (ln.StartPoint.Y + shiftY) * scaleY, ln.StartPoint.Z);
                    ln.EndPoint = new Point3d((ln.EndPoint.X + shiftX) * scaleX, (ln.EndPoint.Y + shiftY) * scaleY, ln.EndPoint.Z);
                    return;
                }
                Polyline pl = ent as Polyline;
                if (pl != null)
                {
                    for (int vi = 0; vi < pl.NumberOfVertices; vi++)
                    {
                        Point2d vp = pl.GetPoint2dAt(vi);
                        pl.SetPointAt(vi, new Point2d((vp.X + shiftX) * scaleX, (vp.Y + shiftY) * scaleY));
                    }
                    return;
                }
                if (Math.Abs(shiftX) > 0.1 || Math.Abs(shiftY) > 0.1)
                {
                    ent.TransformBy(Matrix3d.Displacement(new Vector3d(shiftX, shiftY, 0.0)));
                }
                if (Math.Abs(scaleX - scaleY) < 1e-4 && Math.Abs(scaleX - 1.0) > 1e-4)
                {
                    ent.TransformBy(Matrix3d.Scaling(scaleX, Point3d.Origin));
                }
            }
            catch { }
        }

        /// <summary>
        /// Chèn trực tiếp Block TMC Trục Đứng tĩnh chuẩn WxH (tỷ lệ 1:1, không có mũi tên Dynamic Grips thừa)
        /// theo tọa độ miệng nối ngang (portPt) và hướng chạy tuyến (trayDir).
        /// Miệng nối ngang của Block (local X=portLocalX) khớp khít 0.00mm tại portPt, thân trục đứng vươn theo +trayDir.
        /// </summary>
        /// <summary>
        /// Tạo/lấy Block tĩnh 1:1 Côn thu (NTT_Reducer_{Type}_{W1}x{W2}) từ file DWG thư viện chuẩn
        /// (NTT Reducer cable tray.dwg / NTT Reducer ladder.dwg), co giãn mượt từ 500->300 sang đúng W1->W2 (L=300mm).
        /// </summary>
        private static TmcReducerAlign _lastReducerAlign = TmcReducerAlign.Symmetric;

        private static string GetTmcTypeShortVi(CableTrayType type)
        {
            if (type == CableTrayType.Ladder) return "Thang cáp (Ladder)";
            if (type == CableTrayType.Trunking) return "Máng cáp (Trunking)";
            return "Khay cáp (Tray)";
        }

        private static ObjectId EnsureSizedReducerBlockInTransaction(Database db, Transaction tr, ObjectId tplBlkId, CableTrayType type, double w1Mm, double w2Mm, double h1Mm = 0.0, double h2Mm = 0.0, TmcReducerAlign align = TmcReducerAlign.Symmetric)
        {
            string typeTag = (type == CableTrayType.Ladder) ? "Ladder" : (type == CableTrayType.Tray ? "Tray" : "Trunking");
            string redPrefix = (align == TmcReducerAlign.Left) ? "NTT_ReducerL"
                : (align == TmcReducerAlign.Right ? "NTT_ReducerR" : "NTT_Reducer");
            bool hasDiffH = (h1Mm > 1.0 && h2Mm > 1.0 && Math.Abs(h1Mm - h2Mm) > 1.0);
            string blkName = hasDiffH
                ? string.Format("{0}_{1}_{2:0}x{3:0}_H{4:0}x{5:0}", redPrefix, typeTag, w1Mm, w2Mm, h1Mm, h2Mm)
                : string.Format("{0}_{1}_{2:0}x{3:0}", redPrefix, typeTag, w1Mm, w2Mm);
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (bt.Has(blkName)) return bt[blkName];
            if (tplBlkId.IsNull || !tplBlkId.IsValid) return ObjectId.Null;

            double hw1 = Math.Max(25.0, w1Mm * 0.5);
            double hw2 = Math.Max(25.0, w2Mm * 0.5);
            double eccShift = (align == TmcReducerAlign.Left) ? (hw1 - hw2)
                : (align == TmcReducerAlign.Right ? -(hw1 - hw2) : 0.0);

            Func<double, double, double> mapYPos = delegate(double x, double yOrig)
            {
                double t = (x <= 100.0) ? 0.0 : ((x >= 200.0) ? 1.0 : ((x - 100.0) / 100.0));
                double tplHalf = 250.0 + (150.0 - 250.0) * t;
                double dstHalf = hw1 + (hw2 - hw1) * t;
                return yOrig * (dstHalf / Math.Max(1.0, tplHalf)) + eccShift * t;
            };

            bt.UpgradeOpen();
            BlockTableRecord newBtr = new BlockTableRecord();
            newBtr.Name = blkName;
            newBtr.Origin = Point3d.Origin;
            ObjectId newBtrId = bt.Add(newBtr);
            tr.AddNewlyCreatedDBObject(newBtr, true);

            BlockTableRecord tplBtr = tr.GetObject(tplBlkId, OpenMode.ForRead) as BlockTableRecord;
            if (tplBtr != null)
            {
                foreach (ObjectId eid in tplBtr)
                {
                    Entity ent = tr.GetObject(eid, OpenMode.ForRead) as Entity;
                    if (ent == null || ent is AttributeDefinition) continue;

                    Polyline pl = ent as Polyline;
                    if (pl != null)
                    {
                        Polyline cp = new Polyline(pl.NumberOfVertices);
                        for (int vi = 0; vi < pl.NumberOfVertices; vi++)
                        {
                            Point2d v = pl.GetPoint2dAt(vi);
                            cp.AddVertexAt(vi, new Point2d(v.X, mapYPos(v.X, v.Y)), pl.GetBulgeAt(vi), 0, 0);
                        }
                        cp.Closed = pl.Closed;
                        cp.Layer = "0";
                        cp.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByLayer, 256);
                        newBtr.AppendEntity(cp);
                        tr.AddNewlyCreatedDBObject(cp, true);
                        continue;
                    }
                    Line ln = ent as Line;
                    if (ln != null)
                    {
                        Line cl = new Line(
                            new Point3d(ln.StartPoint.X, mapYPos(ln.StartPoint.X, ln.StartPoint.Y), 0.0),
                            new Point3d(ln.EndPoint.X, mapYPos(ln.EndPoint.X, ln.EndPoint.Y), 0.0));
                        cl.Layer = "0";
                        cl.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByLayer, 256);
                        newBtr.AppendEntity(cl);
                        tr.AddNewlyCreatedDBObject(cl, true);
                    }
                }
            }
            return newBtrId;
        }

        private static ObjectId InsertTmcReducerAtPoint(Document doc, Point3d entryCenterWcs, Vector3d dir, CableTrayParams p, double w1Mm, double w2Mm, double h1Mm = 0.0, double h2Mm = 0.0, TmcReducerAlign align = TmcReducerAlign.Symmetric)
        {
            if (doc == null || p == null) return ObjectId.Null;
            Database db = doc.Database;
            bool isLadder = (p.Type == CableTrayType.Ladder);
            string dwgFile = isLadder ? "NTT Reducer ladder.dwg" : "NTT Reducer cable tray.dwg";
            string tplName = isLadder ? "_TPL_NTT_Reducer_Ladder" : "_TPL_NTT_Reducer_Tray";
            double rot = Math.Atan2(dir.Y, dir.X);
            double effH1 = (h1Mm > 1.0) ? h1Mm : p.HeightMm;
            double effH2 = (h2Mm > 1.0) ? h2Mm : effH1;

            using (DocumentLock dl = doc.LockDocument())
            {
                ObjectId tplBlkId = EnsureBlockImported(db, tplName, dwgFile);
                if (tplBlkId.IsNull || !tplBlkId.IsValid) return ObjectId.Null;

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerElecTmc, 30);
                    ObjectId btrId = EnsureSizedReducerBlockInTransaction(db, tr, tplBlkId, p.Type, w1Mm, w2Mm, effH1, effH2, align);
                    if (btrId.IsNull) return ObjectId.Null;

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    BlockReference br = new BlockReference(new Point3d(entryCenterWcs.X, entryCenterWcs.Y, 0.0), btrId);
                    br.Rotation = rot;
                    br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    br.Layer = LayerElecTmc;
                    br.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByLayer, 256);
                    ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);

                    CableTrayParams redP = new CableTrayParams
                    {
                        Type = p.Type,
                        WidthMm = Math.Max(w1Mm, w2Mm),
                        HeightMm = p.HeightMm,
                        ThicknessMm = p.ThicknessMm,
                        SupportSpacingM = p.SupportSpacingM,
                        InsertSupports = p.InsertSupports,
                        AddAnnotations = p.AddAnnotations,
                        StandardLengthM = p.StandardLengthM,
                        ElevationText = p.ElevationText,
                        Material = p.Material,
                        StdColorHex = p.StdColorHex,
                        ElbowStyle = p.ElbowStyle,
                        RiserStyle = p.RiserStyle,
                        JunctionStyle = p.JunctionStyle,
                        HasExplicitFittingStyle = p.HasExplicitFittingStyle
                    };
                    StampTmcXData(db, tr, br, redP);
                    tr.Commit();
                    return br.ObjectId;
                }
            }
        }

        /// <summary>
        /// Tạo & chèn Block Nối giảm chiều cao H (NTT_ReducerH_{Type}_{W1}x{H1}_{W2}x{H2}, L=220mm: cổ thẳng 50mm H1 -> vát 120mm -> cổ thẳng 50mm H2, phẳng đáy BOP).
        /// Kế thừa 100% cấu trúc Block thư viện DWG (Strict Block Enforcement) + thêm 2 nét gấp chuyển cao độ chuẩn bản vẽ.
        /// </summary>
        public static ObjectId InsertTmcHeightReducerAtPoint(
            Document doc, Point3d entryCenterWcs, Vector3d dir, CableTrayParams p,
            double w1Mm, double h1Mm, double w2Mm, double h2Mm)
        {
            if (doc == null || p == null) return ObjectId.Null;
            Database db = doc.Database;
            bool isLadder = (p.Type == CableTrayType.Ladder);
            string dwgFile = isLadder ? "NTT Reducer ladder.dwg" : "NTT Reducer cable tray.dwg";
            string tplName = isLadder ? "_TPL_NTT_Reducer_Ladder" : "_TPL_NTT_Reducer_Tray";
            double rot = Math.Atan2(dir.Y, dir.X);

            using (DocumentLock dl = doc.LockDocument())
            {
                ObjectId tplBlkId = EnsureBlockImported(db, tplName, dwgFile);
                if (tplBlkId.IsNull || !tplBlkId.IsValid) return ObjectId.Null;

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerElecTmc, 30);
                    string typeCode = isLadder ? "Ladder" : (p.Type == CableTrayType.Tray ? "Tray" : "Trunking");
                    string blkName = string.Format("NTT_ReducerH_{0}_{1:0}x{2:0}_{3:0}x{4:0}",
                        typeCode, w1Mm, h1Mm, w2Mm, h2Mm);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    ObjectId btrId;
                    if (bt.Has(blkName))
                    {
                        btrId = bt[blkName];
                    }
                    else
                    {
                        // Nạp nền từ Block thư viện chuẩn rồi đóng gói Block định danh NTT_ReducerH (L = 220mm)
                        ObjectId baseRedId = EnsureSizedReducerBlockInTransaction(db, tr, tplBlkId, p.Type, w1Mm, w2Mm);
                        bt.UpgradeOpen();
                        BlockTableRecord newBtr = new BlockTableRecord();
                        newBtr.Name = blkName;
                        btrId = bt.Add(newBtr);
                        tr.AddNewlyCreatedDBObject(newBtr, true);

                        double len = 320.0;
                        double col1 = 100.0;
                        double col2 = 100.0;
                        double hw1 = w1Mm * 0.5;
                        double hw2 = w2Mm * 0.5;

                        // Viền bao 2D khớp sát 0mm (cổ thẳng 50mm -> vát 120mm -> cổ thẳng 50mm)
                        Polyline topEdge = new Polyline(4);
                        topEdge.AddVertexAt(0, new Point2d(0.0, hw1), 0, 0, 0);
                        topEdge.AddVertexAt(1, new Point2d(col1, hw1), 0, 0, 0);
                        topEdge.AddVertexAt(2, new Point2d(len - col2, hw2), 0, 0, 0);
                        topEdge.AddVertexAt(3, new Point2d(len, hw2), 0, 0, 0);
                        newBtr.AppendEntity(topEdge); topEdge.Layer = "0"; tr.AddNewlyCreatedDBObject(topEdge, true);

                        Polyline botEdge = new Polyline(4);
                        botEdge.AddVertexAt(0, new Point2d(0.0, -hw1), 0, 0, 0);
                        botEdge.AddVertexAt(1, new Point2d(col1, -hw1), 0, 0, 0);
                        botEdge.AddVertexAt(2, new Point2d(len - col2, -hw2), 0, 0, 0);
                        botEdge.AddVertexAt(3, new Point2d(len, -hw2), 0, 0, 0);
                        newBtr.AppendEntity(botEdge); botEdge.Layer = "0"; tr.AddNewlyCreatedDBObject(botEdge, true);

                        // 4 nét ngang biểu thị đầu vào H1, 2 gờ gấp chuyển độ dốc (x=50, x=170) và đầu ra H2
                        Line l0 = new Line(new Point3d(0.0, -hw1, 0), new Point3d(0.0, hw1, 0));
                        Line l1 = new Line(new Point3d(col1, -hw1, 0), new Point3d(col1, hw1, 0));
                        Line l2 = new Line(new Point3d(len - col2, -hw2, 0), new Point3d(len - col2, hw2, 0));
                        Line l3 = new Line(new Point3d(len, -hw2, 0), new Point3d(len, hw2, 0));
                        newBtr.AppendEntity(l0); l0.Layer = "0"; tr.AddNewlyCreatedDBObject(l0, true);
                        newBtr.AppendEntity(l1); l1.Layer = "0"; l1.ColorIndex = 8; tr.AddNewlyCreatedDBObject(l1, true);
                        newBtr.AppendEntity(l2); l2.Layer = "0"; l2.ColorIndex = 8; tr.AddNewlyCreatedDBObject(l2, true);
                        newBtr.AppendEntity(l3); l3.Layer = "0"; tr.AddNewlyCreatedDBObject(l3, true);
                    }

                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    BlockReference br = new BlockReference(new Point3d(entryCenterWcs.X, entryCenterWcs.Y, 0.0), btrId);
                    br.Rotation = rot;
                    br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    br.Layer = LayerElecTmc;
                    br.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByLayer, 256);
                    ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);

                    CableTrayParams redP = CloneTrayParams(p, 0.0);
                    redP.WidthMm = w1Mm;
                    redP.HeightMm = h1Mm;
                    redP.ElevationText = p.ElevationText;
                    StampTmcXData(db, tr, br, redP);

                    tr.Commit();
                    return br.ObjectId;
                }
            }
        }

        public static ObjectId InsertTmcRiserAtPoint(
            Document doc,
            Point3d portPtWcs,
            Vector3d trayDirWcs,
            CableTrayParams p,
            bool isUp,
            double z1Mm,
            double z2Mm)
        {
            double dummyPortX;
            return InsertTmcRiserAtPoint(doc, portPtWcs, trayDirWcs, p, isUp, z1Mm, z2Mm, out dummyPortX);
        }

        public static ObjectId InsertTmcRiserAtPoint(
            Document doc,
            Point3d portPtWcs,
            Vector3d trayDirWcs,
            CableTrayParams p,
            bool isUp,
            double z1Mm,
            double z2Mm,
            out double actualPortLocalX)
        {
            actualPortLocalX = (p != null ? Math.Max(40.0, p.HeightMm) : 100.0) + 100.0;
            if (doc == null || p == null) return ObjectId.Null;
            Database db = doc.Database;
            Vector3d dir2d = new Vector3d(trayDirWcs.X, trayDirWcs.Y, 0.0);
            if (dir2d.Length < 1e-6) dir2d = Vector3d.XAxis;
            dir2d = dir2d.GetNormal();

            bool isLadder = (p.Type == CableTrayType.Ladder);
            string dwgFile = isLadder
                ? (isUp ? "NTT Elbow up ladder.dwg" : "NTT Elbow down ladder.dwg")
                : (isUp ? "NTT Elbow up cable tray.dwg" : "NTT Elbow down cable tray.dwg");
            string tplName = isLadder
                ? (isUp ? "_TPL_NTT_Elbow_Up_Ladder" : "_TPL_NTT_Elbow_Down_Ladder")
                : (isUp ? "_TPL_NTT_Elbow_Up_Tray" : "_TPL_NTT_Elbow_Down_Tray");

            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId tplBlkId = EnsureBlockImported(db, tplName, dwgFile);
                if (tplBlkId.IsNull || !tplBlkId.IsValid) return ObjectId.Null;

                double rot = Math.Atan2(-dir2d.Y, -dir2d.X);
                ObjectId createdId = ObjectId.Null;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerElecTmc, 30);
                    EnsureLayer(db, tr, LayerElecTmcText, 7);

                    double portLocalX, shaftLocalX;
                    ObjectId sizedBlkId = EnsureSizedRiserBlockInTransaction(
                        db, tr, tplBlkId, p.Type, isUp, p.WidthMm, p.HeightMm, out portLocalX, out shaftLocalX, p.RiserStyle);
                    actualPortLocalX = portLocalX;

                    Point3d insertPos = new Point3d(
                        portPtWcs.X + dir2d.X * portLocalX,
                        portPtWcs.Y + dir2d.Y * portLocalX,
                        0.0);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    BlockReference bref = new BlockReference(insertPos, sizedBlkId);
                    bref.Layer = LayerElecTmc;
                    bref.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    bref.Rotation = rot;
                    ms.AppendEntity(bref);
                    tr.AddNewlyCreatedDBObject(bref, true);
                    createdId = bref.ObjectId;

                    CableTrayParams pCopy = new CableTrayParams
                    {
                        Type = p.Type,
                        WidthMm = p.WidthMm,
                        HeightMm = p.HeightMm,
                        ThicknessMm = p.ThicknessMm,
                        SupportSpacingM = p.SupportSpacingM,
                        InsertSupports = p.InsertSupports,
                        AddAnnotations = p.AddAnnotations,
                        ElevationText = FormatElevMeters(z1Mm),
                        StandardLengthM = p.StandardLengthM,
                        TextHeightMm = p.TextHeightMm,
                        Material = p.Material,
                        StdColorHex = p.StdColorHex,
                        ElbowStyle = p.ElbowStyle,
                        RiserStyle = p.RiserStyle,
                        JunctionStyle = p.JunctionStyle,
                        HasExplicitFittingStyle = p.HasExplicitFittingStyle
                    };
                    AttachAttributesToBlockReference(bref, sizedBlkId, tr, pCopy, Math.Abs(z2Mm - z1Mm));
                    StampTmcRiserXData(db, tr, bref, pCopy, isUp, z1Mm, z2Mm);

                    if (p.AddAnnotations)
                    {
                        string typeLabel = isLadder ? "THANG CÁP" : (p.Type == CableTrayType.Tray ? "KHAY CÁP" : "MÁNG CÁP");
                        string dirLabel = isUp ? "LÊN" : "XUỐNG";
                        string note = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "TRỤC ĐỨNG {0} ({1}) {2:0}x{3:0}\n(EL {4} -> {5})",
                            typeLabel, dirLabel, p.WidthMm, p.HeightMm, FormatElevMeters(z1Mm), FormatElevMeters(z2Mm));

                        double textH = p.TextHeightMm > 20.0 ? p.TextHeightMm : 160.0;
                        Vector3d normal2d = new Vector3d(-dir2d.Y, dir2d.X, 0.0);
                        Point3d txtPos = insertPos + normal2d * (p.WidthMm * 0.65 + textH * 0.8);

                        MText mt = new MText();
                        mt.SetDatabaseDefaults();
                        mt.Layer = LayerElecTmcText;
                        mt.Location = txtPos;
                        mt.TextHeight = textH;
                        mt.Attachment = AttachmentPoint.MiddleLeft;
                        mt.Contents = note;
                        ms.AppendEntity(mt);
                        tr.AddNewlyCreatedDBObject(mt, true);
                        StampTmcXData(db, tr, mt, pCopy);
                    }

                    tr.Commit();
                }

                return createdId;
            }
        }

        /// <summary>
        /// Lệnh tương tác vẽ TMC Trục Đứng (NTTTMCRISER):
        /// Pick đầu/thân tuyến TMC ngang (tự đọc WxH, loại, hướng, Z1) hoặc pick điểm tự do -> chọn Lên/Xuống -> nhập cao độ đích Z2.
        /// </summary>
        public static ObjectId DrawTmcRiserInteractive(Document doc, CableTrayParams fallbackParams)
        {
            if (doc == null) return ObjectId.Null;
            Editor ed = doc.Editor;
            CableTrayParams activeP = fallbackParams ?? ConsumeActiveParams() ?? new CableTrayParams();

            PromptPointOptions ppo = new PromptPointOptions("\n[TMC TRỤC ĐỨNG] Chọn đầu tuyến TMC ngang (hoặc điểm đặt tự do trên mặt bằng): ");
            ppo.AllowNone = true;
            PromptPointResult ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) return ObjectId.Null;

            Matrix3d ucsToWcs = ed.CurrentUserCoordinateSystem;
            Point3d pickWcs = ppr.Value.TransformBy(ucsToWcs);

            Point3d portWcs = new Point3d(pickWcs.X, pickWcs.Y, 0.0);
            Vector3d trayDir = Vector3d.XAxis;

            DetectedMainTrayHit hit = TryDetectMainTrayAtPoint(doc.Database, pickWcs, activeP, null);
            if (hit != null)
            {
                if (hit.MainParams != null)
                {
                    activeP = hit.MainParams;
                }
                else
                {
                    activeP.WidthMm = hit.MainWidth;
                    activeP.Type = hit.IsLadder ? CableTrayType.Ladder : activeP.Type;
                }

                // Tự động gắn khít vào đầu gần nhất của đoạn máng ngang
                if (hit.ProjectedAlong >= hit.MainLength * 0.5)
                {
                    portWcs = hit.MainStart + hit.MainDir * hit.MainLength;
                    trayDir = hit.MainDir;
                }
                else
                {
                    portWcs = hit.MainStart;
                    trayDir = -hit.MainDir;
                }
                ed.WriteMessage(string.Format("\n  -> Đã bắt tuyến {0} {1:0}x{2:0}mm (EL {3}).",
                    activeP.Type == CableTrayType.Ladder ? "Thang cáp" : (activeP.Type == CableTrayType.Tray ? "Khay cáp" : "Máng cáp"),
                    activeP.WidthMm, activeP.HeightMm, string.IsNullOrEmpty(activeP.ElevationText) ? "+3.20m" : activeP.ElevationText));
            }
            else
            {
                PromptPointOptions dirOpt = new PromptPointOptions("\n[TMC TRỤC ĐỨNG] Chọn hướng trục đứng so với miệng nối ngang: ");
                dirOpt.UseBasePoint = true;
                dirOpt.BasePoint = ppr.Value;
                PromptPointResult dirRes = ed.GetPoint(dirOpt);
                if (dirRes.Status != PromptStatus.OK) return ObjectId.Null;
                Point3d dirPtWcs = dirRes.Value.TransformBy(ucsToWcs);
                Vector3d v = new Vector3d(dirPtWcs.X - portWcs.X, dirPtWcs.Y - portWcs.Y, 0.0);
                if (v.Length > 1e-4) trayDir = v.GetNormal();
            }

            // Đọc cao độ gốc Z1 & nhập trực tiếp cao độ đích H (tự động quyết định Co Lên nếu H > Z1, Co Xuống nếu H < Z1)
            double z1Mm = 3200.0;
            double parsedZ1;
            if (!string.IsNullOrEmpty(activeP.ElevationText) && TryParseElevationMm(activeP.ElevationText, out parsedZ1))
                z1Mm = parsedZ1;

            double defaultHMm = z1Mm + 3000.0;
            string defaultHText = FormatElevMeters(defaultHMm);

            PromptStringOptions hOpt = new PromptStringOptions(string.Format(
                "\n[TMC TRỤC ĐỨNG] Nhập cao độ đích H (H > {0} tự Co Lên, H < {0} tự Co Xuống) <{1}>: ",
                FormatElevMeters(z1Mm), defaultHText));
            hOpt.AllowSpaces = false;
            PromptResult hRes = ed.GetString(hOpt);
            if (hRes.Status == PromptStatus.Cancel) return ObjectId.Null;

            double hMm = defaultHMm;
            string rawH = (hRes.Status == PromptStatus.OK && hRes.StringResult != null) ? hRes.StringResult.Trim() : "";
            if (!string.IsNullOrEmpty(rawH))
            {
                double parsedH;
                if (TryParseElevationMm(rawH, out parsedH))
                {
                    hMm = parsedH;
                }
                else
                {
                    ed.WriteMessage(string.Format("\n  [Cảnh báo] Không đọc được cao độ '{0}', dùng mặc định {1}.", rawH, defaultHText));
                }
            }

            if (Math.Abs(hMm - z1Mm) < 50.0)
            {
                hMm = defaultHMm;
                ed.WriteMessage(string.Format("\n  [Cảnh báo] Cao độ H trùng Z1, tự động đặt cao độ mặc định {0}.", defaultHText));
            }

            bool isUp = (hMm > z1Mm);
            ObjectId id = InsertTmcRiserAtPoint(doc, portWcs, trayDir, activeP, isUp, z1Mm, hMm);
            if (!id.IsNull)
            {
                ed.WriteMessage(string.Format("\n[TMC TRỤC ĐỨNG] Tự động chèn Co {0} {1:0}x{2:0}mm (EL {3} -> {4}) — sẵn sàng dựng 3D!\n",
                    isUp ? "LÊN" : "XUỐNG", activeP.WidthMm, activeP.HeightMm, FormatElevMeters(z1Mm), FormatElevMeters(hMm)));
            }
            return id;
        }

        /// <summary>
        /// Tạo Block tĩnh Tê Mổ Đáy chuẩn WxH (tỷ lệ 1:1) từ 3 file Block DWG thư viện:
        /// NTT Vertical Tee cable tray.dwg / trunking.dwg / ladder.dwg.
        /// Chiều dài chuẩn dọc trục: L = 3*H + 100mm (VD H=100 -> L=400mm, gốc (0,0) tại tâm lỗ mổ đáy).
        /// </summary>
        private static ObjectId EnsureSizedVerticalTeeBlockInTransaction(
            Database db,
            Transaction tr,
            ObjectId templateBtrId,
            CableTrayType type,
            double widthMm,
            double heightMm,
            out double totalLenMm)
        {
            double w = Math.Max(50.0, widthMm);
            double h = Math.Max(40.0, heightMm);
            totalLenMm = 3.0 * h + 100.0;
            int wInt = (int)Math.Round(w);
            int hInt = (int)Math.Round(h);
            bool isLadder = (type == CableTrayType.Ladder);
            string sysTag = isLadder ? "Ladder" : (type == CableTrayType.Tray ? "Tray" : "Trunking");
            string sizedName = string.Format("NTT_VerticalTee_{0}_{1}x{2}", sysTag, wInt, hInt);

            if (db == null || tr == null || templateBtrId.IsNull || !templateBtrId.IsValid) return templateBtrId;

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (bt.Has(sizedName))
            {
                ObjectId existingId = bt[sizedName];
                if (existingId.IsValid && !existingId.IsErased) return existingId;
            }

            // Nhân bản hình học từ DWG thư viện (chuẩn gốc W=300, L=400) và co dãn chính xác theo W & L=3*H+100
            double sx = totalLenMm / 400.0;
            double sy = w / 300.0;
            BlockTableRecord tplBtr = tr.GetObject(templateBtrId, OpenMode.ForRead) as BlockTableRecord;
            if (tplBtr == null || tplBtr.IsErased) return templateBtrId;

            bt.UpgradeOpen();
            BlockTableRecord newBtr = new BlockTableRecord();
            newBtr.Name = sizedName;
            newBtr.Origin = Point3d.Origin;
            ObjectId newBtrId = bt.Add(newBtr);
            tr.AddNewlyCreatedDBObject(newBtr, true);

            Matrix3d nonUniScale = new Matrix3d(new double[]
            {
                sx,  0.0, 0.0, 0.0,
                0.0, sy,  0.0, 0.0,
                0.0, 0.0, 1.0, 0.0,
                0.0, 0.0, 0.0, 1.0
            });

            foreach (ObjectId eid in tplBtr)
            {
                Entity src = tr.GetObject(eid, OpenMode.ForRead, false) as Entity;
                if (src == null || src.IsErased) continue;
                try
                {
                    Entity cloned = src.Clone() as Entity;
                    if (cloned == null) continue;
                    if (Math.Abs(sx - 1.0) > 1e-4 || Math.Abs(sy - 1.0) > 1e-4)
                    {
                        if (cloned is Polyline)
                        {
                            Polyline pl = (Polyline)cloned;
                            for (int vi = 0; vi < pl.NumberOfVertices; vi++)
                            {
                                Point2d pt = pl.GetPoint2dAt(vi);
                                pl.SetPointAt(vi, new Point2d(pt.X * sx, pt.Y * sy));
                            }
                        }
                        else if (cloned is Line)
                        {
                            Line ln = (Line)cloned;
                            ln.StartPoint = new Point3d(ln.StartPoint.X * sx, ln.StartPoint.Y * sy, ln.StartPoint.Z);
                            ln.EndPoint = new Point3d(ln.EndPoint.X * sx, ln.EndPoint.Y * sy, ln.EndPoint.Z);
                        }
                        else
                        {
                            try { cloned.TransformBy(nonUniScale); } catch { }
                        }
                    }
                    cloned.Layer = "0";
                    cloned.Color = Color.FromColorIndex(ColorMethod.ByBlock, 0);
                    newBtr.AppendEntity(cloned);
                    tr.AddNewlyCreatedDBObject(cloned, true);
                }
                catch { }
            }

            return newBtrId;
        }

        /// <summary>
        /// Chèn Block Tê Mổ Đáy (Vertical Bottom-Drop Tee) tại centerWcs theo hướng trayDirWcs.
        /// Nếu truyền splitHit (đoạn TMC ngang có sẵn), tự động cắt đôi đoạn ngang chừa đúng chiều dài Tê mổ đáy (0.000mm).
        /// </summary>
        public static ObjectId InsertTmcVerticalTeeAtPoint(
            Document doc,
            Point3d centerWcs,
            Vector3d trayDirWcs,
            CableTrayParams p,
            double z1Mm,
            double z2Mm)
        {
            return InsertTmcVerticalTeeAtPoint(doc, centerWcs, trayDirWcs, p, z1Mm, z2Mm, null);
        }

        private static ObjectId InsertTmcVerticalTeeAtPoint(
            Document doc,
            Point3d centerWcs,
            Vector3d trayDirWcs,
            CableTrayParams p,
            double z1Mm,
            double z2Mm,
            DetectedMainTrayHit splitHit)
        {
            if (doc == null || p == null) return ObjectId.Null;
            Database db = doc.Database;
            Vector3d dir2d = new Vector3d(trayDirWcs.X, trayDirWcs.Y, 0.0);
            if (dir2d.Length < 1e-6) dir2d = Vector3d.XAxis;
            dir2d = dir2d.GetNormal();

            bool isLadder = (p.Type == CableTrayType.Ladder);
            string dwgFile = isLadder
                ? "NTT Vertical Tee ladder.dwg"
                : (p.Type == CableTrayType.Tray ? "NTT Vertical Tee cable tray.dwg" : "NTT Vertical Tee trunking.dwg");
            string tplName = isLadder
                ? "_TPL_NTT_VerticalTee_Ladder"
                : (p.Type == CableTrayType.Tray ? "_TPL_NTT_VerticalTee_Tray" : "_TPL_NTT_VerticalTee_Trunking");

            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId tplBlkId = EnsureBlockImported(db, tplName, dwgFile);
                if (tplBlkId.IsNull || !tplBlkId.IsValid) return ObjectId.Null;

                ObjectId segTplId = ObjectId.Null;
                if (splitHit != null)
                {
                    segTplId = isLadder
                        ? EnsureBlockImported(db, "NTT_Ladder", "NTT Ladder.dwg")
                        : EnsureBlockImported(db, "NTT_Cable_Tray", "NTT Cable tray.dwg");
                }

                double rot = Math.Atan2(dir2d.Y, dir2d.X);
                ObjectId createdId = ObjectId.Null;

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerElecTmc, 30);
                    EnsureLayer(db, tr, LayerElecTmcText, 7);

                    double totalLenMm;
                    ObjectId sizedId = EnsureSizedVerticalTeeBlockInTransaction(
                        db, tr, tplBlkId, p.Type, p.WidthMm, p.HeightMm, out totalLenMm);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    CableTrayParams pCopy = new CableTrayParams
                    {
                        Type = p.Type,
                        WidthMm = p.WidthMm,
                        HeightMm = p.HeightMm,
                        ThicknessMm = p.ThicknessMm,
                        SupportSpacingM = p.SupportSpacingM,
                        InsertSupports = p.InsertSupports,
                        AddAnnotations = p.AddAnnotations,
                        ElevationText = FormatElevMeters(z1Mm),
                        StandardLengthM = p.StandardLengthM,
                        TextHeightMm = p.TextHeightMm,
                        Material = p.Material,
                        StdColorHex = p.StdColorHex,
                        ElbowStyle = p.ElbowStyle,
                        RiserStyle = p.RiserStyle,
                        JunctionStyle = p.JunctionStyle,
                        HasExplicitFittingStyle = p.HasExplicitFittingStyle
                    };

                    // Tự động cắt đôi đoạn TMC ngang nếu người dùng pick trực tiếp lên đoạn ngang có sẵn
                    if (splitHit != null && splitHit.MainBlockId.IsValid && !splitHit.MainBlockId.IsErased)
                    {
                        double halfL = totalLenMm * 0.5;
                        double leftLen = splitHit.ProjectedAlong - halfL;
                        double rightLen = splitHit.MainLength - (splitHit.ProjectedAlong + halfL);
                        double mainRot = Math.Atan2(splitHit.MainDir.Y, splitHit.MainDir.X);

                        Entity oldMain = tr.GetObject(splitHit.MainBlockId, OpenMode.ForWrite, false) as Entity;
                        if (oldMain != null && !oldMain.IsErased)
                        {
                            string oldLayer = oldMain.Layer;
                            Color oldColor = oldMain.Color;
                            oldMain.Erase(true);

                            if (leftLen > 20.0)
                            {
                                ObjectId leftBtrId = EnsureSizedSegmentBlockInTransaction(db, tr, segTplId, pCopy.Type, leftLen, pCopy.WidthMm);
                                BlockReference lBr = new BlockReference(splitHit.MainStart, leftBtrId);
                                lBr.Layer = oldLayer;
                                lBr.Color = oldColor;
                                lBr.Rotation = mainRot;
                                lBr.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                                ms.AppendEntity(lBr);
                                tr.AddNewlyCreatedDBObject(lBr, true);
                                AttachAttributesToBlockReference(lBr, leftBtrId, tr, pCopy, leftLen);
                                StampTmcXData(db, tr, lBr, pCopy);
                            }

                            if (rightLen > 20.0)
                            {
                                Point3d rightStart = splitHit.MainStart + splitHit.MainDir * (splitHit.ProjectedAlong + halfL);
                                ObjectId rightBtrId = EnsureSizedSegmentBlockInTransaction(db, tr, segTplId, pCopy.Type, rightLen, pCopy.WidthMm);
                                BlockReference rBr = new BlockReference(rightStart, rightBtrId);
                                rBr.Layer = oldLayer;
                                rBr.Color = oldColor;
                                rBr.Rotation = mainRot;
                                rBr.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                                ms.AppendEntity(rBr);
                                tr.AddNewlyCreatedDBObject(rBr, true);
                                AttachAttributesToBlockReference(rBr, rightBtrId, tr, pCopy, rightLen);
                                StampTmcXData(db, tr, rBr, pCopy);
                            }
                        }
                    }

                    BlockReference bref = new BlockReference(new Point3d(centerWcs.X, centerWcs.Y, 0.0), sizedId);
                    bref.Layer = LayerElecTmc;
                    bref.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    bref.Rotation = rot;
                    ms.AppendEntity(bref);
                    tr.AddNewlyCreatedDBObject(bref, true);
                    createdId = bref.ObjectId;

                    AttachAttributesToBlockReference(bref, sizedId, tr, pCopy, totalLenMm);
                    StampTmcVerticalTeeXData(db, tr, bref, pCopy, z1Mm, z2Mm);

                    if (p.AddAnnotations)
                    {
                        string typeLabel = isLadder ? "THANG CÁP" : (p.Type == CableTrayType.Tray ? "KHAY CÁP" : "MÁNG CÁP");
                        string note = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "TÊ MỔ ĐÁY {0} {1:0}x{2:0}\n(EL {3} -> {4})",
                            typeLabel, p.WidthMm, p.HeightMm, FormatElevMeters(z1Mm), FormatElevMeters(z2Mm));

                        double textH = p.TextHeightMm > 20.0 ? p.TextHeightMm : 160.0;
                        Vector3d normal2d = new Vector3d(-dir2d.Y, dir2d.X, 0.0);
                        Point3d txtPos = new Point3d(centerWcs.X, centerWcs.Y, 0.0) + normal2d * (p.WidthMm * 0.65 + textH * 0.8);

                        MText mt = new MText();
                        mt.SetDatabaseDefaults();
                        mt.Layer = LayerElecTmcText;
                        mt.Location = txtPos;
                        mt.TextHeight = textH;
                        mt.Attachment = AttachmentPoint.MiddleLeft;
                        mt.Contents = note;
                        ms.AppendEntity(mt);
                        tr.AddNewlyCreatedDBObject(mt, true);
                        StampTmcXData(db, tr, mt, pCopy);
                    }

                    tr.Commit();
                }

                return createdId;
            }
        }

        /// <summary>
        /// Lệnh tương tác chèn Tê Mổ Đáy (NTTTMCTEDAY / TMCTD):
        /// Pick trực tiếp vào thân đoạn TMC ngang (tự cắt đôi đoạn ngang, đọc WxH & Z1) hoặc pick điểm tự do -> nhập cao độ đích H.
        /// </summary>
        public static ObjectId DrawTmcVerticalTeeInteractive(Document doc, CableTrayParams fallbackParams)
        {
            if (doc == null) return ObjectId.Null;
            Editor ed = doc.Editor;
            CableTrayParams activeP = fallbackParams ?? ConsumeActiveParams() ?? new CableTrayParams();

            PromptPointOptions ppo = new PromptPointOptions("\n[TÊ MỔ ĐÁY] Pick trực tiếp lên thân đoạn TMC ngang (hoặc điểm đặt tự do): ");
            ppo.AllowNone = true;
            PromptPointResult ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) return ObjectId.Null;

            Matrix3d ucsToWcs = ed.CurrentUserCoordinateSystem;
            Point3d pickWcs = ppr.Value.TransformBy(ucsToWcs);
            Point3d centerWcs = new Point3d(pickWcs.X, pickWcs.Y, 0.0);
            Vector3d trayDir = Vector3d.XAxis;

            DetectedMainTrayHit hit = TryDetectMainTrayAtPoint(doc.Database, pickWcs, activeP, null);
            if (hit != null)
            {
                if (hit.MainParams != null)
                {
                    activeP = hit.MainParams;
                }
                else
                {
                    activeP.WidthMm = hit.MainWidth;
                    activeP.Type = hit.IsLadder ? CableTrayType.Ladder : activeP.Type;
                }
                centerWcs = hit.TeeCenter;
                trayDir = hit.MainDir;
                ed.WriteMessage(string.Format("\n  -> Đã bắt đoạn {0} {1:0}x{2:0}mm (EL {3}) — tự động cắt đôi nối khít Tê mổ đáy.",
                    activeP.Type == CableTrayType.Ladder ? "Thang cáp" : (activeP.Type == CableTrayType.Tray ? "Khay cáp" : "Máng cáp"),
                    activeP.WidthMm, activeP.HeightMm, string.IsNullOrEmpty(activeP.ElevationText) ? "+3.20m" : activeP.ElevationText));
            }
            else
            {
                PromptPointOptions dirOpt = new PromptPointOptions("\n[TÊ MỔ ĐÁY] Chọn hướng chạy ngang của máng: ");
                dirOpt.UseBasePoint = true;
                dirOpt.BasePoint = ppr.Value;
                PromptPointResult dirRes = ed.GetPoint(dirOpt);
                if (dirRes.Status != PromptStatus.OK) return ObjectId.Null;
                Point3d dirPtWcs = dirRes.Value.TransformBy(ucsToWcs);
                Vector3d v = new Vector3d(dirPtWcs.X - centerWcs.X, dirPtWcs.Y - centerWcs.Y, 0.0);
                if (v.Length > 1e-4) trayDir = v.GetNormal();
            }

            double z1Mm = 3200.0;
            double parsedZ1;
            if (!string.IsNullOrEmpty(activeP.ElevationText) && TryParseElevationMm(activeP.ElevationText, out parsedZ1))
                z1Mm = parsedZ1;

            double defDrop = Math.Max(300.0, z1Mm - 2900.0);
            PromptStringOptions hOpt = new PromptStringOptions(string.Format(
                "\n[TÊ MỔ ĐÁY] Nhập cao độ đích nhánh xuống H (VD: 0.3, +0.50m) <{0}>: ", FormatElevMeters(defDrop)));
            hOpt.AllowSpaces = false;
            PromptResult hRes = ed.GetString(hOpt);
            if (hRes.Status == PromptStatus.Cancel) return ObjectId.Null;

            double hDropMm = defDrop;
            string rawH = (hRes.Status == PromptStatus.OK && hRes.StringResult != null) ? hRes.StringResult.Trim() : "";
            if (!string.IsNullOrEmpty(rawH))
            {
                double parsedH;
                if (TryParseElevationMm(rawH, out parsedH)) hDropMm = parsedH;
            }
            if (hDropMm >= z1Mm - 50.0) hDropMm = defDrop;

            ObjectId id = InsertTmcVerticalTeeAtPoint(doc, centerWcs, trayDir, activeP, z1Mm, hDropMm, hit);
            if (!id.IsNull)
            {
                ed.WriteMessage(string.Format("\n[TÊ MỔ ĐÁY] Đã chèn Tê mổ đáy {0:0}x{1:0}mm (EL {2} -> {3}) — sẵn sàng dựng 3D!\n",
                    activeP.WidthMm, activeP.HeightMm, FormatElevMeters(z1Mm), FormatElevMeters(hDropMm)));
            }
            return id;
        }

        #region Phụ Kiện Chuyển Cao Độ Chữ Z (NTT Z45 / Z90) & Quét Nối 2 Đoạn (NTTTMCZ)

        public static ObjectId EnsureNttZBlockImported(
            Database targetDb,
            CableTrayType trayType,
            CableTrayZOffsetKind kind,
            bool isDown,
            out string resolvedBlockName)
        {
            bool isLadder = (trayType == CableTrayType.Ladder);
            string[] candidateFiles;

            if (kind == CableTrayZOffsetKind.Z45)
            {
                if (isLadder)
                {
                    resolvedBlockName = isDown ? "NTT_Z45_THANGCAP_DOWN" : "NTT_Z45_THANGCAP_UP";
                    candidateFiles = isDown
                        ? new[] { "NTT-Z-THANGCAP-DOWN.dwg", "NTT Elbow Z ladder.dwg", "NTT-Z-MANGCAP-DOWN.dwg" }
                        : new[] { "NTT-Z-THANGCAP-UP.dwg", "NTT Elbow Z ladder.dwg", "NTT-Z-MANGCAP-UP.dwg" };
                }
                else
                {
                    resolvedBlockName = isDown ? "NTT_Z45_MANGCAP_DOWN" : "NTT_Z45_MANGCAP_UP";
                    candidateFiles = isDown
                        ? new[] { "NTT-Z-MANGCAP-DOWN.dwg", "NTT Elbow Z cable tray.dwg" }
                        : new[] { "NTT-Z-MANGCAP-UP.dwg", "NTT Elbow Z cable tray.dwg" };
                }
            }
            else
            {
                if (isLadder)
                {
                    resolvedBlockName = "NTT_Z90_THANGCAP";
                    candidateFiles = new[] { "NTT Elbow Z ladder.dwg", "NTT Elbow down ladder.dwg" };
                }
                else
                {
                    resolvedBlockName = "NTT_Z90_MANGCAP";
                    candidateFiles = new[] { "NTT Elbow Z cable tray.dwg", "NTT-Z-MANGCAP-DOWN.dwg" };
                }
            }

            using (Transaction tr = targetDb.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(targetDb.BlockTableId, OpenMode.ForRead);
                if (bt.Has(resolvedBlockName))
                {
                    ObjectId existingId = bt[resolvedBlockName];
                    tr.Commit();
                    return existingId;
                }
                tr.Commit();
            }

            string libFolder = GetPrimaryLibraryPath();
            string foundFullPath = null;
            for (int i = 0; i < candidateFiles.Length; i++)
            {
                string cand = Path.Combine(libFolder, candidateFiles[i]);
                if (File.Exists(cand))
                {
                    foundFullPath = cand;
                    break;
                }
            }

            if (string.IsNullOrEmpty(foundFullPath))
            {
                Editor ed = Application.DocumentManager.MdiActiveDocument != null
                    ? Application.DocumentManager.MdiActiveDocument.Editor
                    : null;
                if (ed != null)
                {
                    ed.WriteMessage(string.Format(
                        "\n[NTT LỖI THƯ VIỆN] Không tìm thấy Block chữ Z tại {0} (cần {1}).",
                        libFolder, candidateFiles[0]));
                }
                return ObjectId.Null;
            }

            try
            {
                using (Database sourceDb = new Database(false, true))
                {
                    sourceDb.ReadDwgFile(foundFullPath, FileOpenMode.OpenForReadAndAllShare, true, "");
                    return targetDb.Insert(resolvedBlockName, sourceDb, true);
                }
            }
            catch (Exception ex)
            {
                Editor ed = Application.DocumentManager.MdiActiveDocument != null
                    ? Application.DocumentManager.MdiActiveDocument.Editor
                    : null;
                if (ed != null)
                    ed.WriteMessage(string.Format("\n[NTT Error] Lỗi nạp Block {0}: {1}", foundFullPath, ex.Message));
                return ObjectId.Null;
            }
        }

        public static ObjectId InsertTmcZOffsetAtPoint(
            Document doc,
            Point3d startPtWcs,
            Vector3d dir2d,
            CableTrayParams p,
            double z1Mm,
            double z2Mm,
            CableTrayZOffsetKind kind,
            out Point3d exitPtWcs,
            out double usedLengthMm)
        {
            exitPtWcs = startPtWcs;
            usedLengthMm = 0;
            if (doc == null || p == null) return ObjectId.Null;

            Database db = doc.Database;
            Vector3d dir = new Vector3d(dir2d.X, dir2d.Y, 0.0);
            if (dir.Length < 1e-6) dir = Vector3d.XAxis;
            dir = dir.GetNormal();
            Vector3d normal = new Vector3d(-dir.Y, dir.X, 0.0);

            double dz = z2Mm - z1Mm;
            bool isDown = dz <= 0.0;
            double absDz = Math.Abs(dz);
            double collar = 100.0;
            double rBend = Math.Max(100.0, p.BendRadiusMm > 10.0 ? p.BendRadiusMm : 150.0);
            usedLengthMm = (kind == CableTrayZOffsetKind.Z45)
                ? (absDz + 2.0 * collar)
                : (2.0 * rBend + 2.0 * collar);
            if (usedLengthMm < 200.0) usedLengthMm = 200.0;

            exitPtWcs = startPtWcs + dir * usedLengthMm;

            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId createdId = ObjectId.Null;

                // CẢ Z 45° VÀ Z 90° đều dùng ĐÚNG bộ Block chuẩn mới NTT_Elbow_Down/Up_{Type}_{W}x{H} (Scale 1:1, ByLayer, khớp khít bề rộng W)!
                bool isLadder = (p.Type == CableTrayType.Ladder);
                string dwgIn = isLadder
                    ? (isDown ? "NTT Elbow down ladder.dwg" : "NTT Elbow up ladder.dwg")
                    : (isDown ? "NTT Elbow down cable tray.dwg" : "NTT Elbow up cable tray.dwg");
                string tplIn = isLadder
                    ? (isDown ? "_TPL_NTT_Elbow_Down_Ladder" : "_TPL_NTT_Elbow_Up_Ladder")
                    : (isDown ? "_TPL_NTT_Elbow_Down_Tray" : "_TPL_NTT_Elbow_Up_Tray");

                string dwgOut = isLadder
                    ? (isDown ? "NTT Elbow up ladder.dwg" : "NTT Elbow down ladder.dwg")
                    : (isDown ? "NTT Elbow up cable tray.dwg" : "NTT Elbow down cable tray.dwg");
                string tplOut = isLadder
                    ? (isDown ? "_TPL_NTT_Elbow_Up_Ladder" : "_TPL_NTT_Elbow_Down_Ladder")
                    : (isDown ? "_TPL_NTT_Elbow_Up_Tray" : "_TPL_NTT_Elbow_Down_Tray");

                ObjectId tplInId = EnsureBlockImported(db, tplIn, dwgIn);
                ObjectId tplOutId = EnsureBlockImported(db, tplOut, dwgOut);
                if (tplInId.IsNull || tplOutId.IsNull) return ObjectId.Null;

                string segFile = isLadder ? "NTT Ladder.dwg" : "NTT Cable tray.dwg";
                string segName = isLadder ? "NTT_Ladder" : "NTT_Cable_Tray";
                ObjectId segTplId = EnsureBlockImported(db, segName, segFile);

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerElecTmc, 30);
                    EnsureLayer(db, tr, LayerElecTmcCenterline, 8);
                    EnsureLayer(db, tr, LayerElecTmcText, 7);

                    double portInX, shaftInX, portOutX, shaftOutX;
                    ObjectId blkInId = EnsureSizedRiserBlockInTransaction(
                        db, tr, tplInId, p.Type, !isDown, p.WidthMm, p.HeightMm, out portInX, out shaftInX, p.RiserStyle);
                    ObjectId blkOutId = EnsureSizedRiserBlockInTransaction(
                        db, tr, tplOutId, p.Type, isDown, p.WidthMm, p.HeightMm, out portOutX, out shaftOutX, p.RiserStyle);

                    double minPairLen = Math.Max(200.0, portInX + portOutX);
                    if (kind == CableTrayZOffsetKind.Z90)
                    {
                        usedLengthMm = minPairLen;
                    }
                    else
                    {
                        // Z 45°: chiều dài chiếu ngang = max(|ΔZ| + 200, minPairLen)
                        usedLengthMm = Math.Max(minPairLen, absDz + 200.0);
                    }

                    exitPtWcs = startPtWcs + dir * usedLengthMm;
                    Point3d midPt = startPtWcs + dir * (usedLengthMm * 0.5);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    // 1. Co đầu vào (tại startPtWcs, Scale 1:1, ByLayer) — mang XDATA ZOFFSET cho đồng bộ BIM 3D
                    Point3d posIn = new Point3d(startPtWcs.X + dir.X * portInX, startPtWcs.Y + dir.Y * portInX, 0.0);
                    BlockReference brIn = new BlockReference(posIn, blkInId);
                    brIn.Layer = LayerElecTmc;
                    brIn.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                    brIn.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    brIn.Rotation = Math.Atan2(-dir.Y, -dir.X);
                    btr.AppendEntity(brIn);
                    tr.AddNewlyCreatedDBObject(brIn, true);
                    AttachAttributesToBlockReference(brIn, blkInId, tr, p, usedLengthMm);
                    StampTmcZOffsetXData(db, tr, brIn, p, kind, z1Mm, z2Mm, usedLengthMm, portInX);
                    createdId = brIn.ObjectId;

                    // 2. Với Z 45° khi có khoảng nghiêng giữa 2 Co: chèn đoạn thân máng nối khít giữa 2 cổ Co (Scale 1:1, ByLayer)
                    // Gắn ZOFFSET_PARTNER để chỉ hiển thị 2D, không tạo đoạn ngang thừa trong BIM 3D
                    double midBridgeLen = usedLengthMm - (portInX + portOutX);
                    if (kind == CableTrayZOffsetKind.Z45 && midBridgeLen > 15.0 && !segTplId.IsNull)
                    {
                        Point3d bridgeStart = startPtWcs + dir * portInX;
                        Point3d bridgeEnd = exitPtWcs - dir * portOutX;
                        int dummySup = 0;
                        List<ObjectId> bridgeIds = new List<ObjectId>();
                        CableTrayParams bridgeP = new CableTrayParams
                        {
                            Type = p.Type,
                            WidthMm = p.WidthMm,
                            HeightMm = p.HeightMm,
                            ThicknessMm = p.ThicknessMm,
                            InsertSupports = false,
                            AddAnnotations = false,
                            ElevationText = FormatElevMeters((z1Mm + z2Mm) * 0.5),
                            Material = p.Material,
                            StdColorHex = p.StdColorHex
                        };
                        DrawSingleSegmentBlock(btr, tr, bridgeStart, bridgeEnd, bridgeP,
                            segTplId, isLadder ? 300.0 : 500.0, 300.0, ObjectId.Null, ref dummySup, bridgeIds);
                        for (int bIdx = 0; bIdx < bridgeIds.Count; bIdx++)
                        {
                            Entity bEnt = tr.GetObject(bridgeIds[bIdx], OpenMode.ForWrite) as Entity;
                            if (bEnt != null) StampTmcZOffsetPartnerXData(db, tr, bEnt, bridgeP, (z1Mm + z2Mm) * 0.5);
                        }
                    }

                    // 3. Co đầu ra (tại exitPtWcs, quay ngược 180°, Scale 1:1, ByLayer) — gắn ZOFFSET_PARTNER tránh dựng trùng trục đứng trong BIM 3D
                    Point3d posOut = new Point3d(exitPtWcs.X - dir.X * portOutX, exitPtWcs.Y - dir.Y * portOutX, 0.0);
                    BlockReference brOut = new BlockReference(posOut, blkOutId);
                    brOut.Layer = LayerElecTmc;
                    brOut.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                    brOut.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    brOut.Rotation = Math.Atan2(dir.Y, dir.X);
                    btr.AppendEntity(brOut);
                    tr.AddNewlyCreatedDBObject(brOut, true);
                    AttachAttributesToBlockReference(brOut, blkOutId, tr, p, usedLengthMm);
                    CableTrayParams pOut = new CableTrayParams
                    {
                        Type = p.Type,
                        WidthMm = p.WidthMm,
                        HeightMm = p.HeightMm,
                        ThicknessMm = p.ThicknessMm,
                        SupportSpacingM = p.SupportSpacingM,
                        ElevationText = FormatElevMeters(z2Mm),
                        Material = p.Material,
                        StdColorHex = p.StdColorHex,
                        ElbowStyle = p.ElbowStyle,
                        RiserStyle = p.RiserStyle,
                        JunctionStyle = p.JunctionStyle,
                        HasExplicitFittingStyle = p.HasExplicitFittingStyle
                    };
                    StampTmcZOffsetPartnerXData(db, tr, brOut, pOut, z2Mm);

                    if (p.AddAnnotations)
                    {
                        double halfW = Math.Max(50.0, p.WidthMm * 0.5);
                        double rot = Math.Atan2(dir.Y, dir.X);
                        MText mt = new MText();
                        mt.Location = midPt + normal * (halfW + 45.0);
                        mt.TextHeight = p.TextHeightMm > 20.0 ? Math.Min(p.TextHeightMm * 0.65, 130.0) : Math.Max(35.0, Math.Min(75.0, p.WidthMm / 4.5));
                        mt.Layer = LayerElecTmcText;
                        mt.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                        mt.Attachment = AttachmentPoint.MiddleCenter;
                        double textRot = rot;
                        if (textRot > Math.PI / 2.0) textRot -= Math.PI;
                        else if (textRot < -Math.PI / 2.0) textRot += Math.PI;
                        mt.Rotation = textRot;
                        string kindLabel = kind == CableTrayZOffsetKind.Z45 ? "Z45°" : "Z90°";
                        mt.Contents = string.Format("{0} {1} EL {2}→{3}", kindLabel, isDown ? "↓" : "↑", FormatElevMeters(z1Mm), FormatElevMeters(z2Mm));
                        btr.AppendEntity(mt);
                        tr.AddNewlyCreatedDBObject(mt, true);
                        StampTmcZOffsetXData(db, tr, mt, p, kind, z1Mm, z2Mm, usedLengthMm);
                    }

                    tr.Commit();
                }

                return createdId;
            }
        }

        private static CableTrayXDataInfo ExtractTrayXDataInfo(Transaction tr, Entity ent, CableTrayParams fallbackParams)
        {
            CableTrayParams fb = fallbackParams ?? new CableTrayParams();
            double defaultZ = 3200.0;
            double pz;
            if (!string.IsNullOrEmpty(fb.ElevationText) && TryParseElevationMm(fb.ElevationText, out pz))
                defaultZ = pz;

            CableTrayXDataInfo info = new CableTrayXDataInfo
            {
                HandleHex = ent != null ? ent.Handle.ToString() : "",
                Type = fb.Type,
                WidthMm = fb.WidthMm,
                HeightMm = fb.HeightMm,
                Z1Mm = defaultZ,
                Z2Mm = defaultZ,
                FittingKind = "STRAIGHT",
                BlockName = "",
                HasXData = false,
                RawParams = fb
            };
            if (ent == null) return info;

            CableTrayParams parsed;
            if (TryReadTmcXData(ent, out parsed) && parsed != null)
            {
                info.Type = parsed.Type;
                info.WidthMm = parsed.WidthMm > 10.0 ? parsed.WidthMm : fb.WidthMm;
                info.HeightMm = parsed.HeightMm > 10.0 ? parsed.HeightMm : fb.HeightMm;
                info.RawParams = parsed;
                double elMm;
                if (!string.IsNullOrEmpty(parsed.ElevationText) && TryParseElevationMm(parsed.ElevationText, out elMm))
                {
                    info.Z1Mm = elMm;
                    info.Z2Mm = elMm;
                }
                info.HasXData = true;
            }

            Line line = ent as Line;
            if (line != null)
            {
                info.StartX = line.StartPoint.X;
                info.StartY = line.StartPoint.Y;
                info.EndX = line.EndPoint.X;
                info.EndY = line.EndPoint.Y;
                if (!info.HasXData && Math.Abs(line.StartPoint.Z) > 0.1)
                {
                    info.Z1Mm = line.StartPoint.Z;
                    info.Z2Mm = line.EndPoint.Z;
                }
            }
            else
            {
                Polyline pl = ent as Polyline;
                if (pl != null && pl.NumberOfVertices >= 2)
                {
                    Point3d p0 = pl.GetPoint3dAt(0);
                    Point3d p1 = pl.GetPoint3dAt(pl.NumberOfVertices - 1);
                    info.StartX = p0.X;
                    info.StartY = p0.Y;
                    info.EndX = p1.X;
                    info.EndY = p1.Y;
                    if (!info.HasXData && Math.Abs(pl.Elevation) > 0.1)
                    {
                        info.Z1Mm = pl.Elevation;
                        info.Z2Mm = pl.Elevation;
                    }
                }
                else
                {
                    BlockReference br = ent as BlockReference;
                    if (br != null)
                    {
                        string bName = br.Name;
                        try
                        {
                            if (br.IsDynamicBlock)
                            {
                                BlockTableRecord dynBtr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                                if (dynBtr != null) bName = dynBtr.Name;
                            }
                        }
                        catch { }
                        info.BlockName = bName;
                        if (bName.ToUpperInvariant().Contains("LADDER") || bName.ToUpperInvariant().Contains("THANG"))
                            info.Type = CableTrayType.Ladder;

                        double len = 0.0;
                        try
                        {
                            if (br.IsDynamicBlock)
                            {
                                foreach (DynamicBlockReferenceProperty prop in br.DynamicBlockReferencePropertyCollection)
                                {
                                    string pn = prop.PropertyName.ToUpperInvariant();
                                    if (pn == "DISTANCE1" || pn == "DISTANCE" || pn == "LENGTH" || pn == "L")
                                    {
                                        double dVal = Convert.ToDouble(prop.Value);
                                        if (dVal > 10.0) len = dVal;
                                    }
                                    else if (pn == "WIDTH" || pn == "W" || pn == "DISTANCE2")
                                    {
                                        double wVal = Convert.ToDouble(prop.Value);
                                        if (wVal >= 50.0) info.WidthMm = wVal;
                                    }
                                }
                            }
                        }
                        catch { }

                        Vector3d dir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0);
                        Point3d pStart = br.Position;
                        Point3d pEnd = pStart + dir * (len > 10.0 ? len : 1000.0);

                        // Với Block tĩnh chuẩn 1:1 (như NTT_Tray_100x50_L...), đo chính xác 2 đầu mút bằng chiếu GeometricExtents lên trục tuyến!
                        if (len <= 10.0)
                        {
                            try
                            {
                                Extents3d ext = br.GeometricExtents;
                                Point3d[] corners = new Point3d[]
                                {
                                    new Point3d(ext.MinPoint.X, ext.MinPoint.Y, 0),
                                    new Point3d(ext.MaxPoint.X, ext.MinPoint.Y, 0),
                                    new Point3d(ext.MaxPoint.X, ext.MaxPoint.Y, 0),
                                    new Point3d(ext.MinPoint.X, ext.MaxPoint.Y, 0)
                                };
                                double minProj = double.MaxValue, maxProj = double.MinValue;
                                for (int c = 0; c < corners.Length; c++)
                                {
                                    double prj = (corners[c] - br.Position).DotProduct(dir);
                                    if (prj < minProj) minProj = prj;
                                    if (prj > maxProj) maxProj = prj;
                                }
                                if (maxProj - minProj > 20.0)
                                {
                                    pStart = br.Position + dir * minProj;
                                    pEnd = br.Position + dir * maxProj;
                                }
                            }
                            catch { }
                        }

                        info.StartX = pStart.X;
                        info.StartY = pStart.Y;
                        info.EndX = pEnd.X;
                        info.EndY = pEnd.Y;

                        if (!info.HasXData && Math.Abs(br.Position.Z) > 0.1)
                        {
                            info.Z1Mm = br.Position.Z;
                            info.Z2Mm = br.Position.Z;
                        }
                    }
                }
            }

            return info;
        }

        public static bool ConnectTwoTraysWithZOffset(Document doc, CableTrayParams defaultParams = null)
        {
            if (doc == null) return false;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            CableTrayParams fb = defaultParams ?? ActiveParams ?? new CableTrayParams();

            while (true)
            {
                PromptSelectionOptions pso = new PromptSelectionOptions();
                pso.MessageForAdding = "\n[NTTTMCZ] Quét chọn 2 đoạn máng (hoặc 2 đường tim máng) thẳng hàng khác cao độ: ";

                TypedValue[] filterVals = new TypedValue[]
                {
                    new TypedValue((int)DxfCode.Operator, "<OR"),
                    new TypedValue((int)DxfCode.Start, "INSERT"),
                    new TypedValue((int)DxfCode.Start, "LINE"),
                    new TypedValue((int)DxfCode.Start, "LWPOLYLINE"),
                    new TypedValue((int)DxfCode.Operator, "OR>")
                };
                PromptSelectionResult psr = ed.GetSelection(pso, new SelectionFilter(filterVals));
                if (psr.Status != PromptStatus.OK || psr.Value == null) return false;

                ObjectId[] selIds = psr.Value.GetObjectIds();
                List<ObjectId> pickedIds = new List<ObjectId>();
                List<CableTrayXDataInfo> pickedInfos = new List<CableTrayXDataInfo>();

                using (DocumentLock readLock = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    // Vòng 1: Tự động lọc & nhận diện CHÍNH XÁC Block Thang/Máng/Khay Cáp thẳng hiện hữu (bỏ qua kiến trúc, giá đỡ, co, tê...)
                    for (int i = 0; i < selIds.Length; i++)
                    {
                        BlockReference br = tr.GetObject(selIds[i], OpenMode.ForRead) as BlockReference;
                        if (br == null) continue;
                        if (!IsExistingStraightTrayBlock(tr, br)) continue;

                        CableTrayXDataInfo info = ExtractTrayXDataInfo(tr, br, fb);
                        bool duplicate = false;
                        for (int j = 0; j < pickedInfos.Count; j++)
                        {
                            double dMid = Math.Sqrt(
                                Math.Pow(((info.StartX + info.EndX) - (pickedInfos[j].StartX + pickedInfos[j].EndX)) * 0.5, 2) +
                                Math.Pow(((info.StartY + info.EndY) - (pickedInfos[j].StartY + pickedInfos[j].EndY)) * 0.5, 2));
                            if (dMid < 50.0) { duplicate = true; break; }
                        }
                        if (!duplicate)
                        {
                            pickedIds.Add(selIds[i]);
                            pickedInfos.Add(info);
                        }
                        if (pickedIds.Count >= 2) break;
                    }

                    // Vòng 2 (dự phòng): Nếu người dùng chỉ quét 2 đường tim Line/Polyline trên layer TMC
                    if (pickedIds.Count < 2)
                    {
                        for (int i = 0; i < selIds.Length; i++)
                        {
                            Entity ent = tr.GetObject(selIds[i], OpenMode.ForRead) as Entity;
                            if (ent == null || ent is BlockReference) continue;
                            bool isTmcLine = ent.Layer.Equals(LayerElecTmcCenterline, StringComparison.OrdinalIgnoreCase) ||
                                             ent.Layer.Equals(LayerElecTmc, StringComparison.OrdinalIgnoreCase) ||
                                             ent.GetXDataForApplication(RegAppTmcData) != null;
                            if (!isTmcLine) continue;

                            CableTrayXDataInfo info = ExtractTrayXDataInfo(tr, ent, fb);
                            bool duplicate = false;
                            for (int j = 0; j < pickedInfos.Count; j++)
                            {
                                double dMid = Math.Sqrt(
                                    Math.Pow(((info.StartX + info.EndX) - (pickedInfos[j].StartX + pickedInfos[j].EndX)) * 0.5, 2) +
                                    Math.Pow(((info.StartY + info.EndY) - (pickedInfos[j].StartY + pickedInfos[j].EndY)) * 0.5, 2));
                                if (dMid < 50.0) { duplicate = true; break; }
                            }
                            if (!duplicate)
                            {
                                pickedIds.Add(selIds[i]);
                                pickedInfos.Add(info);
                            }
                            if (pickedIds.Count >= 2) break;
                        }
                    }
                    tr.Commit();
                }

                if (pickedIds.Count < 2)
                {
                    ed.WriteMessage("\n[NTTTMCZ] Cần quét chọn đúng 2 đoạn máng (hoặc 2 đường tim) khác nhau!");
                    return false;
                }

                CableTrayXDataInfo seg1 = pickedInfos[0];
                CableTrayXDataInfo seg2 = pickedInfos[1];

                Point3d a1 = new Point3d(seg1.StartX, seg1.StartY, 0);
                Point3d a2 = new Point3d(seg1.EndX, seg1.EndY, 0);
                Point3d b1 = new Point3d(seg2.StartX, seg2.StartY, 0);
                Point3d b2 = new Point3d(seg2.EndX, seg2.EndY, 0);

                Point3d mid1 = a1 + (a2 - a1) * 0.5;
                Point3d mid2 = b1 + (b2 - b1) * 0.5;
                Vector3d dir1 = (a2 - a1).Length > 1.0 ? (a2 - a1).GetNormal() : Vector3d.XAxis;
                Vector3d dir2 = (b2 - b1).Length > 1.0 ? (b2 - b1).GetNormal() : Vector3d.YAxis;
                double parallelDot = Math.Abs(dir1.DotProduct(dir2));
                bool isPerpOrAngled = (parallelDot < 0.95);

                // Khóa cứng trục axis theo đúng phương máng gốc (tuyệt đối KHÔNG lấy mid2-mid1 chéo làm xoay méo 2 đoạn máng!)
                Vector3d axis = dir1;
                if ((mid2 - mid1).DotProduct(axis) < 0.0) axis = -axis;

                Vector3d perp1 = new Vector3d(-dir1.Y, dir1.X, 0.0);
                double lateralOffset = Math.Abs((mid2 - mid1).DotProduct(perp1));

                Point3d far1, near1, near2, far2;
                if (a1.DistanceTo(mid2) <= a2.DistanceTo(mid2)) { near1 = a1; far1 = a2; }
                else { near1 = a2; far1 = a1; }

                if (b1.DistanceTo(mid1) <= b2.DistanceTo(mid1)) { near2 = b1; far2 = b2; }
                else { near2 = b2; far2 = b1; }

                double gapDist = near1.DistanceTo(near2);
                Point3d rawMid = near1 + (near2 - near1) * 0.5;
                Point3d junctionMid = mid1 + axis * (rawMid - mid1).DotProduct(axis);

                // Nếu 2 đoạn máng giao nhau vuông góc / lệch góc (L-corner khác cao độ) -> tìm đúng giao điểm 2 trục tim
                Point3d interPt = junctionMid;
                bool hasInterPt = false;
                if (isPerpOrAngled)
                {
                    double det = dir1.X * (-dir2.Y) - dir1.Y * (-dir2.X);
                    if (Math.Abs(det) > 1e-4)
                    {
                        double dx = b1.X - a1.X;
                        double dy = b1.Y - a1.Y;
                        double t1 = (dx * (-dir2.Y) - dy * (-dir2.X)) / det;
                        interPt = new Point3d(a1.X + dir1.X * t1, a1.Y + dir1.Y * t1, 0.0);
                        hasInterPt = true;
                        lateralOffset = 0.0;
                    }
                }

                if (!seg1.HasXData && !seg2.HasXData && Math.Abs(seg1.Z1Mm - seg2.Z1Mm) < 1.0)
                {
                    seg2.Z1Mm = seg1.Z1Mm - 500.0;
                    seg2.Z2Mm = seg2.Z1Mm;
                }

                CableTrayZOffsetDialog dlg = new CableTrayZOffsetDialog(seg1, seg2, lateralOffset, gapDist);
                Application.ShowModalWindow(dlg);

                if (dlg.Result != null && dlg.Result.RequestRescan) continue;
                if (dlg.Result == null || !dlg.Result.Confirmed) return false;

                double z1 = dlg.Result.Z1Mm;
                double z2 = dlg.Result.Z2Mm;
                CableTrayZOffsetKind kind = dlg.Result.Kind;
                bool autoTrim = dlg.Result.AutoTrimSegments;

                CableTrayParams srcP = seg1.RawParams ?? seg2.RawParams ?? fb;
                TmcRiserStyle effRiserStyle = dlg.Result.RiserStyle;
                double w1Mm = seg1.WidthMm > 10.0 ? seg1.WidthMm : fb.WidthMm;
                double h1Mm = seg1.HeightMm > 10.0 ? seg1.HeightMm : fb.HeightMm;
                double w2Mm = seg2.WidthMm > 10.0 ? seg2.WidthMm : w1Mm;
                double h2Mm = seg2.HeightMm > 10.0 ? seg2.HeightMm : h1Mm;
                bool hasDiffSize = (Math.Abs(w1Mm - w2Mm) > 5.0 || Math.Abs(h1Mm - h2Mm) > 5.0);
                // Khi 2 máng lệch cỡ W/H: ưu tiên dựng Chữ Z theo cỡ nhỏ gọn + tự động chèn Côn thu 300mm nối khít 0.00mm với đầu máng lớn!
                double zW = hasDiffSize ? Math.Min(w1Mm, w2Mm) : w1Mm;
                double zH = hasDiffSize ? Math.Min(h1Mm, h2Mm) : h1Mm;
                if (zH > zW) zH = zW;
                bool needRed1 = hasDiffSize && (Math.Abs(w1Mm - zW) > 5.0 || Math.Abs(h1Mm - zH) > 5.0);
                bool needRed2 = hasDiffSize && (Math.Abs(w2Mm - zW) > 5.0 || Math.Abs(h2Mm - zH) > 5.0);

                CableTrayParams fitParams = new CableTrayParams
                {
                    Type = seg1.Type,
                    WidthMm = zW,
                    HeightMm = zH,
                    ThicknessMm = srcP.ThicknessMm,
                    BendRadiusMm = srcP.BendRadiusMm > 10.0 ? srcP.BendRadiusMm : 150.0,
                    ElevationText = FormatElevMeters(z1),
                    TextHeightMm = srcP.TextHeightMm,
                    Material = srcP.Material,
                    StdColorHex = srcP.StdColorHex,
                    AddAnnotations = dlg.Result.AddTextAnnotation,
                    ElbowStyle = srcP.ElbowStyle,
                    RiserStyle = effRiserStyle,
                    JunctionStyle = srcP.JunctionStyle,
                    HasExplicitFittingStyle = true
                };

                double absDz = Math.Abs(z2 - z1);
                double reqLen = (kind == CableTrayZOffsetKind.Z45)
                    ? (absDz + 200.0)
                    : (1.5 * fitParams.HeightMm + 200.0);

                if (isPerpOrAngled && hasInterPt)
                {
                    // TRƯỜNG HỢP 2 MÁNG VUÔNG GÓC (GÓC L) KHÁC CAO ĐỘ:
                    // Giữ thẳng tuyệt đối 0.00° cả 2 đoạn máng! Chèn Co 90° tại giao điểm ở Z1 + chèn Chữ Z dọc đúng trục seg2!
                    Vector3d u1FromCorner = (far1 - interPt).Length > 1.0 ? (far1 - interPt).GetNormal() : -dir1;
                    Vector3d u2FromCorner = (far2 - interPt).Length > 1.0 ? (far2 - interPt).GetNormal() : dir2;
                    double crossCorner = (-u1FromCorner).X * u2FromCorner.Y - (-u1FromCorner).Y * u2FromCorner.X;
                    double elbowFit = 0.0;
                    CableTrayParams elbParams = new CableTrayParams
                    {
                        Type = fitParams.Type, WidthMm = w1Mm, HeightMm = h1Mm, ThicknessMm = fitParams.ThicknessMm,
                        BendRadiusMm = fitParams.BendRadiusMm, ElevationText = FormatElevMeters(z1),
                        Material = fitParams.Material, StdColorHex = fitParams.StdColorHex,
                        ElbowStyle = fitParams.ElbowStyle, RiserStyle = fitParams.RiserStyle, JunctionStyle = fitParams.JunctionStyle,
                        HasExplicitFittingStyle = true
                    };
                    using (DocumentLock dlCorner = doc.LockDocument())
                    {
                        ObjectId tplHoleId = (fitParams.Type == CableTrayType.Tray)
                            ? EnsureBlockImported(db, "_TPL_NTT_CableTray_Base", "NTT cable tray.dwg")
                            : ObjectId.Null;
                        using (Transaction trC = db.TransactionManager.StartTransaction())
                        {
                            EnsureLayer(db, trC, LayerElecTmc, 30);
                            ObjectId elbId = EnsureSizedCurvedElbowBlockInTransaction(
                                db, trC, tplHoleId, fitParams.Type, false, w1Mm,
                                Math.Max(100.0, fitParams.BendRadiusMm), out elbowFit, fitParams.ElbowStyle);
                            if (!elbId.IsNull)
                            {
                                BlockTable btC = (BlockTable)trC.GetObject(db.BlockTableId, OpenMode.ForRead);
                                BlockTableRecord msC = (BlockTableRecord)trC.GetObject(btC[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                                BlockReference brE = new BlockReference(interPt, elbId);
                                brE.Layer = LayerElecTmc;
                                brE.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                                brE.Rotation = (crossCorner < 0) ? Math.Atan2(u1FromCorner.Y, u1FromCorner.X) : Math.Atan2(u2FromCorner.Y, u2FromCorner.X);
                                brE.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                                msC.AppendEntity(brE);
                                trC.AddNewlyCreatedDBObject(brE, true);
                                StampTmcXData(db, trC, brE, elbParams);
                            }
                            trC.Commit();
                        }
                    }

                    Point3d seg1TrimEnd = interPt + u1FromCorner * elbowFit;
                    Point3d zStartOn2 = interPt + u2FromCorner * elbowFit;
                    if (needRed1)
                    {
                        InsertTmcReducerAtPoint(doc, zStartOn2, u2FromCorner, elbParams, w1Mm, zW, h1Mm, zH);
                        zStartOn2 = zStartOn2 + u2FromCorner * 300.0;
                    }
                    Point3d outExit2;
                    double outLen2;
                    ObjectId zId2 = InsertTmcZOffsetAtPoint(doc, zStartOn2, u2FromCorner, fitParams, z1, z2, kind, out outExit2, out outLen2);
                    if (!zId2.IsNull)
                    {
                        Point3d seg2TrimStart = outExit2;
                        if (needRed2)
                        {
                            CableTrayParams red2P = new CableTrayParams
                            {
                                Type = fitParams.Type, WidthMm = w2Mm, HeightMm = h2Mm, ThicknessMm = fitParams.ThicknessMm,
                                ElevationText = FormatElevMeters(z2), Material = fitParams.Material, StdColorHex = fitParams.StdColorHex
                            };
                            InsertTmcReducerAtPoint(doc, outExit2, u2FromCorner, red2P, zW, w2Mm, zH, h2Mm);
                            seg2TrimStart = outExit2 + u2FromCorner * 300.0;
                        }
                        if (autoTrim)
                        {
                            using (DocumentLock docLock = doc.LockDocument())
                            using (Transaction tr = db.TransactionManager.StartTransaction())
                            {
                                AdjustSegmentEndpointForZ(db, tr, pickedIds[0], far1, seg1TrimEnd, seg1, z1);
                                AdjustSegmentEndpointForZ(db, tr, pickedIds[1], seg2TrimStart, far2, seg2, z2);
                                tr.Commit();
                            }
                        }
                        ed.UpdateScreen();
                        ed.WriteMessage(string.Format(
                            "\n[NTTTMCZ] Đã nối góc L khác cao độ: Co 90° (Z1={0}) + {1} ({0} → {2}, L={3:0}mm){4}!\n",
                            FormatElevMeters(z1), kind == CableTrayZOffsetKind.Z45 ? "Chữ Z 45°" : "Chữ Z 90°", FormatElevMeters(z2), outLen2,
                            hasDiffSize ? string.Format(" + Côn thu {0:0}/{1:0}W", Math.Max(w1Mm, w2Mm), Math.Min(w1Mm, w2Mm)) : ""));
                        return true;
                    }
                    return false;
                }

                Point3d fitStart = junctionMid - axis * (reqLen * 0.5);

                Point3d outExit;
                double outLen;
                ObjectId zId = InsertTmcZOffsetAtPoint(doc, fitStart, axis, fitParams, z1, z2, kind, out outExit, out outLen);
                if (!zId.IsNull)
                {
                    Point3d seg1End = fitStart;
                    Point3d seg2Start = outExit;
                    if (needRed1)
                    {
                        seg1End = fitStart - axis * 300.0;
                        CableTrayParams red1P = new CableTrayParams
                        {
                            Type = fitParams.Type, WidthMm = w1Mm, HeightMm = h1Mm, ThicknessMm = fitParams.ThicknessMm,
                            ElevationText = FormatElevMeters(z1), Material = fitParams.Material, StdColorHex = fitParams.StdColorHex
                        };
                        InsertTmcReducerAtPoint(doc, seg1End, axis, red1P, w1Mm, zW, h1Mm, zH);
                    }
                    if (needRed2)
                    {
                        CableTrayParams red2P = new CableTrayParams
                        {
                            Type = fitParams.Type, WidthMm = w2Mm, HeightMm = h2Mm, ThicknessMm = fitParams.ThicknessMm,
                            ElevationText = FormatElevMeters(z2), Material = fitParams.Material, StdColorHex = fitParams.StdColorHex
                        };
                        InsertTmcReducerAtPoint(doc, outExit, axis, red2P, zW, w2Mm, zH, h2Mm);
                        seg2Start = outExit + axis * 300.0;
                    }

                    if (autoTrim)
                    {
                        using (DocumentLock docLock = doc.LockDocument())
                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            AdjustSegmentEndpointForZ(db, tr, pickedIds[0], far1, seg1End, seg1, z1);
                            AdjustSegmentEndpointForZ(db, tr, pickedIds[1], seg2Start, far2, seg2, z2);
                            tr.Commit();
                        }
                    }

                    ed.UpdateScreen();
                    ed.WriteMessage(string.Format(
                        "\n[NTTTMCZ] Đã chèn phụ kiện {0} (EL {1} → {2}, L={3:0}mm){4} + ghi XDATA đồng bộ BIM 3D!\n",
                        kind == CableTrayZOffsetKind.Z45 ? "Chữ Z 45°" : "Chữ Z 90°",
                        FormatElevMeters(z1), FormatElevMeters(z2), outLen,
                        hasDiffSize ? string.Format(" + tự động chèn Côn thu {0:0}/{1:0}W", Math.Max(w1Mm, w2Mm), Math.Min(w1Mm, w2Mm)) : ""));
                    return true;
                }
                return false;
            }
        }

        private static void AdjustSegmentEndpointForZ(
            Database db,
            Transaction tr,
            ObjectId entId,
            Point3d newStart,
            Point3d newEnd,
            CableTrayXDataInfo info,
            double updatedZ)
        {
            Entity ent = tr.GetObject(entId, OpenMode.ForWrite) as Entity;
            if (ent == null) return;

            double newLen = newStart.DistanceTo(newEnd);
            if (newLen < 20.0) return;

            Line line = ent as Line;
            if (line != null)
            {
                line.StartPoint = new Point3d(newStart.X, newStart.Y, line.StartPoint.Z);
                line.EndPoint = new Point3d(newEnd.X, newEnd.Y, line.EndPoint.Z);
            }
            else
            {
                BlockReference br = ent as BlockReference;
                if (br != null)
                {
                    Vector3d newDir = (newEnd - newStart).GetNormal();
                    double oldLen = Math.Sqrt(
                        Math.Pow(info.EndX - info.StartX, 2) +
                        Math.Pow(info.EndY - info.StartY, 2));

                    // Kiểm tra xem có phải Dynamic Block có tham số chiều dài thật sự hay không
                    bool updatedDynLen = false;
                    if (br.IsDynamicBlock)
                    {
                        try
                        {
                            foreach (DynamicBlockReferenceProperty prop in br.DynamicBlockReferencePropertyCollection)
                            {
                                if (prop.ReadOnly) continue;
                                string pn = prop.PropertyName.Trim().ToUpperInvariant();
                                if (pn == "DISTANCE1" || pn == "DISTANCE" || pn == "LENGTH" || pn == "L")
                                {
                                    prop.Value = newLen;
                                    updatedDynLen = true;
                                    break;
                                }
                            }
                        }
                        catch { }
                    }

                    br.Position = new Point3d(newStart.X, newStart.Y, br.Position.Z);
                    br.Rotation = Math.Atan2(newDir.Y, newDir.X);

                    // Với Block tĩnh chuẩn 1:1 (NTT_Tray_100x50_L...), tính tỷ lệ theo ĐÚNG chiều dài thực tế (localLen)
                    // Tuyệt đối không chia cho 500mm cố định và không làm méo ScaleY (bề rộng W)!
                    if (!updatedDynLen && oldLen > 10.0)
                    {
                        double oldSx = Math.Abs(br.ScaleFactors.X) > 1e-4 ? Math.Abs(br.ScaleFactors.X) : 1.0;
                        double localLen = oldLen / oldSx;
                        if (localLen > 10.0)
                        {
                            double newSx = newLen / localLen;
                            if (newSx < 0.05) newSx = 0.05;
                            br.ScaleFactors = new Scale3d(newSx, br.ScaleFactors.Y, br.ScaleFactors.Z);
                        }
                    }
                }
            }

            CableTrayParams pUpd = info.RawParams ?? new CableTrayParams { Type = info.Type, WidthMm = info.WidthMm, HeightMm = info.HeightMm };
            pUpd.ElevationText = FormatElevMeters(updatedZ);
            StampTmcXData(db, tr, ent, pUpd);
        }

        private static bool IsExistingStraightTrayBlock(Transaction tr, BlockReference br)
        {
            if (br == null) return false;
            string bName = br.Name ?? "";
            try
            {
                if (br.IsDynamicBlock)
                {
                    BlockTableRecord dynBtr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (dynBtr != null && !string.IsNullOrEmpty(dynBtr.Name)) bName = dynBtr.Name;
                }
            }
            catch { }

            string up = bName.ToUpperInvariant();
            // Loại bỏ phụ kiện (Co, Tê, Thập, Côn thu, Giá đỡ, Z-Offset, Riser)
            if (up.Contains("ELBOW") || up.Contains("TEE") || up.Contains("CROSS") ||
                up.Contains("REDUCER") || up.Contains("GIADO") || up.Contains("CONLECH") ||
                up.Contains("Z45") || up.Contains("Z90") || up.Contains("Z-MANGCAP") ||
                up.Contains("CUT-") || up.Contains("VTEE") || up.Contains("RISER"))
                return false;

            // Kiểm tra XDATA RISER/VTEE/ZOFFSET/ZOFFSET_PARTNER
            bool rUp; double rZ1, rZ2, zLen; CableTrayZOffsetKind zk;
            if (TryReadTmcRiserXData(br, out rUp, out rZ1, out rZ2)) return false;
            if (TryReadTmcVerticalTeeXData(br, out rZ1, out rZ2)) return false;
            if (TryReadTmcZOffsetXData(br, out zk, out rZ1, out rZ2, out zLen)) return false;
            if (IsTmcZOffsetPartnerXData(br)) return false;

            // Nhận diện đúng đoạn thân Thang/Máng/Khay cáp hiện hữu
            CableTrayParams xd;
            if (TryReadTmcXData(br, out xd) && xd != null) return true;
            if (br.Layer.Equals(LayerElecTmc, StringComparison.OrdinalIgnoreCase) &&
                (up.Contains("TRAY") || up.Contains("TRUNKING") || up.Contains("LADDER") ||
                 up.Contains("MANG") || up.Contains("THANG") || up.Contains("CABLE")))
                return true;

            return false;
        }

        #endregion

        #region TÊ ĐỨNG ÁP TƯỜNG & CO VUÔNG ÁP TƯỜNG (WALL-TEE / WALL-ELBOW90 — PHÍM [N] TỪ BIM 3D STUDIO)

        private const string RegAppWallFit = "NTT_WALL_FIT";

        public struct WallFitData
        {
            public bool IsTee;
            public int FitKind; // 0=WallTee, 1=WallElbow90, 2=RiserHorizTee (Kiểu 4), 3=VerticalCross (Kiểu 5A)
            public double ZBranchMm;
            public double MainWMm;
            public double BranchWMm;
            public double HeightMm;
            public double BranchDirX;
            public double BranchDirY;
            public double BackDirX;
            public double BackDirY;
            public bool ElbowUp;
            public TmcRiserStyle Style;
        }

        public struct WallShaftData
        {
            public double Z1Mm;
            public double Z2Mm;
            public double WidthMm;
            public double HeightMm;
            public double OpenDirX;
            public double OpenDirY;
        }

        public static bool TryReadWallShaftXData(Entity ent, out WallShaftData ws)
        {
            ws = new WallShaftData();
            if (ent == null) return false;
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppWallFit);
                if (rb == null) return false;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string[] p = tv.Value.ToString().Split('|');
                            if (p.Length >= 7 && p[0] == "WALLSHAFT")
                            {
                                var inv = System.Globalization.CultureInfo.InvariantCulture;
                                double.TryParse(p[1], System.Globalization.NumberStyles.Any, inv, out ws.Z1Mm);
                                double.TryParse(p[2], System.Globalization.NumberStyles.Any, inv, out ws.Z2Mm);
                                double.TryParse(p[3], System.Globalization.NumberStyles.Any, inv, out ws.WidthMm);
                                double.TryParse(p[4], System.Globalization.NumberStyles.Any, inv, out ws.HeightMm);
                                double.TryParse(p[5], System.Globalization.NumberStyles.Any, inv, out ws.OpenDirX);
                                double.TryParse(p[6], System.Globalization.NumberStyles.Any, inv, out ws.OpenDirY);
                                return true;
                            }
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public static ObjectId InsertWallShaftAtPoint(Document doc, Point3d shaftPt2d, Vector3d openDir, double z1Mm, double z2Mm, CableTrayParams p)
        {
            if (doc == null || p == null) return ObjectId.Null;
            Database db = doc.Database;
            ObjectId createdId = ObjectId.Null;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                CadHelper.EnsureLayer(db, tr, LayerElecTmc, 30);
                string sysTag = p.Type == CableTrayType.Ladder ? "Ladder" : (p.Type == CableTrayType.Tray ? "Tray" : "Trunking");
                string blkName = string.Format("NTT_WallShaft_{0}_{1:0}x{2:0}", sysTag, p.WidthMm, p.HeightMm);
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                ObjectId blkId;
                if (bt.Has(blkName)) blkId = bt[blkName];
                else
                {
                    bt.UpgradeOpen();
                    BlockTableRecord btr = new BlockTableRecord();
                    btr.Name = blkName;
                    blkId = bt.Add(btr);
                    tr.AddNewlyCreatedDBObject(btr, true);
                    double hw = Math.Max(50.0, p.WidthMm) * 0.5;
                    double hh = Math.Max(40.0, p.HeightMm) * 0.5;
                    Polyline pl = new Polyline();
                    pl.AddVertexAt(0, new Point2d(-hh, -hw), 0, 0, 0);
                    pl.AddVertexAt(1, new Point2d(hh, -hw), 0, 0, 0);
                    pl.AddVertexAt(2, new Point2d(hh, hw), 0, 0, 0);
                    pl.AddVertexAt(3, new Point2d(-hh, hw), 0, 0, 0);
                    pl.Closed = true; pl.Layer = "0";
                    btr.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                }
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                BlockReference bref = new BlockReference(new Point3d(shaftPt2d.X, shaftPt2d.Y, 0.0), blkId);
                bref.Layer = LayerElecTmc;
                bref.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                bref.Rotation = Math.Atan2(openDir.Y, openDir.X);
                ms.AppendEntity(bref);
                tr.AddNewlyCreatedDBObject(bref, true);
                StampTmcXData(db, tr, bref, CloneTrayParams(p, Math.Min(z1Mm, z2Mm)));
                EnsureRegApp(db, tr, RegAppWallFit);
                string payload = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "WALLSHAFT|{0:0.##}|{1:0.##}|{2:0.##}|{3:0.##}|{4:0.####}|{5:0.####}",
                    z1Mm, z2Mm, p.WidthMm, p.HeightMm, openDir.X, openDir.Y);
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppWallFit),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    bref.XData = rb;
                }
                createdId = bref.ObjectId;
                tr.Commit();
            }
            return createdId;
        }

        public static void StampWallFitXData(Database db, Transaction tr, Entity ent, WallFitData wf)
        {
            if (db == null || tr == null || ent == null) return;
            try
            {
                EnsureRegApp(db, tr, RegAppWallFit);
                string tag = wf.FitKind == 2 ? "RISERHORIZTEE" : (wf.FitKind == 3 ? "VCROSS" : (wf.IsTee ? "WALLTEE" : "WALLELBOW"));
                string payload = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}|{1:0.##}|{2:0.##}|{3:0.##}|{4:0.##}|{5:0.####}|{6:0.####}|{7:0.####}|{8:0.####}|{9}|{10}",
                    tag,
                    wf.ZBranchMm, wf.MainWMm, wf.BranchWMm, wf.HeightMm,
                    wf.BranchDirX, wf.BranchDirY, wf.BackDirX, wf.BackDirY,
                    wf.ElbowUp ? "UP" : "DOWN",
                    (int)wf.Style);
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppWallFit),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    ent.XData = rb;
                }
            }
            catch { }
        }

        public static bool TryReadWallFitXData(Entity ent, out WallFitData wf)
        {
            wf = new WallFitData();
            if (ent == null) return false;
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppWallFit);
                if (rb == null) return false;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string[] p = tv.Value.ToString().Split('|');
                            if (p.Length >= 11 && (p[0] == "WALLTEE" || p[0] == "WALLELBOW" || p[0] == "RISERHORIZTEE" || p[0] == "VCROSS"))
                            {
                                var inv = System.Globalization.CultureInfo.InvariantCulture;
                                wf.IsTee = (p[0] == "WALLTEE");
                                wf.FitKind = (p[0] == "RISERHORIZTEE") ? 2 : (p[0] == "VCROSS" ? 3 : (p[0] == "WALLTEE" ? 0 : 1));
                                double.TryParse(p[1], System.Globalization.NumberStyles.Any, inv, out wf.ZBranchMm);
                                double.TryParse(p[2], System.Globalization.NumberStyles.Any, inv, out wf.MainWMm);
                                double.TryParse(p[3], System.Globalization.NumberStyles.Any, inv, out wf.BranchWMm);
                                double.TryParse(p[4], System.Globalization.NumberStyles.Any, inv, out wf.HeightMm);
                                double.TryParse(p[5], System.Globalization.NumberStyles.Any, inv, out wf.BranchDirX);
                                double.TryParse(p[6], System.Globalization.NumberStyles.Any, inv, out wf.BranchDirY);
                                double.TryParse(p[7], System.Globalization.NumberStyles.Any, inv, out wf.BackDirX);
                                double.TryParse(p[8], System.Globalization.NumberStyles.Any, inv, out wf.BackDirY);
                                wf.ElbowUp = string.Equals(p[9], "UP", StringComparison.OrdinalIgnoreCase);
                                int stInt = 0;
                                int.TryParse(p[10], out stInt);
                                wf.Style = (TmcRiserStyle)stInt;
                                return true;
                            }
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool TryExtractVerticalShaftInfo(
            BlockReference br,
            out Point3d shaftCenter,
            out Vector3d shaftFwd,
            out double shaftW,
            out double shaftH,
            out double zLow,
            out double zHigh,
            out CableTrayParams shaftParams)
        {
            shaftCenter = Point3d.Origin;
            shaftFwd = Vector3d.XAxis;
            shaftW = 300.0;
            shaftH = 100.0;
            zLow = 0.0;
            zHigh = 3200.0;
            shaftParams = null;
            if (br == null) return false;

            bool rUp; double rZ1, rZ2;
            if (!TryReadTmcRiserXData(br, out rUp, out rZ1, out rZ2)) return false;

            CableTrayParams tp;
            if (TryReadTmcXData(br, out tp) && tp != null)
            {
                shaftParams = tp;
                shaftW = Math.Max(50.0, tp.WidthMm);
                shaftH = Math.Max(40.0, tp.HeightMm);
            }
            zLow = Math.Min(rZ1, rZ2);
            zHigh = Math.Max(rZ1, rZ2);
            if (zHigh - zLow < 150.0) return false;

            double rot = br.Rotation;
            shaftFwd = new Vector3d(Math.Cos(rot), Math.Sin(rot), 0.0).GetNormal();
            // Khớp 1:1 với pShaft trong Mep3DExtractorService (shaftLocalX = H/2 cho static riser, hoặc 40..50*sc cho dynamic)
            string bUp = (br.Name ?? "").ToUpperInvariant();
            double sx = Math.Abs(br.ScaleFactors.X);
            bool isLad = shaftParams != null && shaftParams.Type == CableTrayType.Ladder;
            bool isSizedStatic = Math.Abs(sx - 1.0) < 0.02 && !br.IsDynamicBlock;
            double sc = isSizedStatic ? 1.0 : (isLad ? (shaftW / 300.0) : (shaftW / 200.0));
            double fwdOff = (bUp.Contains("ELBOW_UP") || bUp.Contains("ELBOW_DOWN"))
                ? (isSizedStatic ? (shaftH * 0.5) : ((isLad ? 40.0 : 50.0) * sc))
                : 0.0;
            shaftCenter = new Point3d(br.Position.X + shaftFwd.X * fwdOff, br.Position.Y + shaftFwd.Y * fwdOff, 0.0);
            return true;
        }

        private static bool TryDetectVerticalShaftAtPoint(
            Database db,
            Point3d wcsPt,
            double curZMm,
            out Point3d shaftCenter,
            out Vector3d shaftFwd,
            out double shaftW,
            out double shaftH,
            out double zLow,
            out double zHigh,
            out CableTrayParams shaftParams)
        {
            shaftCenter = Point3d.Origin;
            shaftFwd = Vector3d.XAxis;
            shaftW = 300.0;
            shaftH = 100.0;
            zLow = 0.0;
            zHigh = 3200.0;
            shaftParams = null;
            if (db == null) return false;

            Point3d p2d = new Point3d(wcsPt.X, wcsPt.Y, 0.0);
            double bestDist = double.MaxValue;
            bool found = false;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                foreach (ObjectId id in btr)
                {
                    if (id.IsNull || !id.IsValid || id.IsErased) continue;
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead, false) as BlockReference;
                    if (br == null) continue;
                    Point3d c; Vector3d f; double w, h, zl, zh; CableTrayParams sp;
                    if (!TryExtractVerticalShaftInfo(br, out c, out f, out w, out h, out zl, out zh, out sp)) continue;
                    if (curZMm < zl - 250.0 || curZMm > zh + 250.0) continue;

                    double d = p2d.DistanceTo(c);
                    double tol = Math.Max(320.0, w * 0.85 + 150.0);
                    if (d <= tol && d < bestDist)
                    {
                        bestDist = d;
                        shaftCenter = c;
                        shaftFwd = f;
                        shaftW = w;
                        shaftH = h;
                        zLow = zl;
                        zHigh = zh;
                        shaftParams = sp;
                        found = true;
                    }
                }
                tr.Commit();
            }
            return found;
        }

        private static ObjectId EnsureWallFittingBlock(
            Database db,
            Transaction tr,
            bool isTee,
            CableTrayParams p,
            double mainW,
            double branchW,
            double hMm,
            out string blkName)
        {
            string sysTag = p.Type == CableTrayType.Ladder ? "Ladder" : (p.Type == CableTrayType.Tray ? "Tray" : "Trunking");
            string stTag = isTee
                ? (p.RiserStyle == TmcRiserStyle.Square90 ? "SQ" : (p.RiserStyle == TmcRiserStyle.Curved ? "R150" : "M45"))
                : "SQ";
            blkName = string.Format("NTT_{0}_{1}_{2:0}x{3:0}x{4:0}_{5}",
                isTee ? "WallTee" : "WallElbow90", sysTag, mainW, branchW, hMm, stTag);

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (bt.Has(blkName)) return bt[blkName];

            bt.UpgradeOpen();
            BlockTableRecord btr = new BlockTableRecord();
            btr.Name = blkName;
            ObjectId btrId = bt.Add(btr);
            tr.AddNewlyCreatedDBObject(btr, true);

            double hw = mainW * 0.5;
            double hh = Math.Max(40.0, hMm) * 0.5;
            double chamfer = isTee
                ? (p.RiserStyle == TmcRiserStyle.Square90 ? 0.0 : (p.RiserStyle == TmcRiserStyle.Curved ? 150.0 : 100.0))
                : 0.0;
            double stub = hw + chamfer + 100.0;

            // Ký hiệu mặt bằng 2D gọn sạch (hình chiếu đứng của Tê/Co áp tường: thân trục + cổ nhánh >= 100mm)
            Polyline outline = new Polyline();
            outline.AddVertexAt(0, new Point2d(-hh, -hw), 0, 0, 0);
            outline.AddVertexAt(1, new Point2d(hh, -hw), 0, 0, 0);
            outline.AddVertexAt(2, new Point2d(hh, stub), 0, 0, 0);
            outline.AddVertexAt(3, new Point2d(-hh, stub), 0, 0, 0);
            outline.Closed = true;
            outline.Layer = "0";
            btr.AppendEntity(outline);
            tr.AddNewlyCreatedDBObject(outline, true);

            // Gạch phân tách cổ bắt vít nhánh
            Line sep = new Line(new Point3d(-hh, hw, 0), new Point3d(hh, hw, 0));
            sep.Layer = "0";
            btr.AppendEntity(sep);
            tr.AddNewlyCreatedDBObject(sep, true);

            // Chữ X nhỏ đánh dấu vị trí phụ kiện đứng trên mặt bằng 2D
            Line d1 = new Line(new Point3d(-hh, -hw, 0), new Point3d(hh, hw, 0));
            Line d2 = new Line(new Point3d(hh, -hw, 0), new Point3d(-hh, hw, 0));
            d1.Layer = "0"; d2.Layer = "0";
            btr.AppendEntity(d1); tr.AddNewlyCreatedDBObject(d1, true);
            btr.AppendEntity(d2); tr.AddNewlyCreatedDBObject(d2, true);

            return btrId;
        }

        public static ObjectId InsertWallFittingAtShaft(
            Document doc,
            Point3d shaftCenter2d,
            Vector3d shaftBackDir,
            Vector3d branchDir,
            double mainW,
            double branchW,
            double hMm,
            double zBranchMm,
            bool isTee,
            bool elbowUp,
            CableTrayParams p)
        {
            if (doc == null || p == null) return ObjectId.Null;
            Database db = doc.Database;
            ObjectId createdId = ObjectId.Null;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                CadHelper.EnsureLayer(db, tr, LayerElecTmc, 30);
                string blkName;
                ObjectId blkId = EnsureWallFittingBlock(db, tr, isTee, p, mainW, branchW, hMm, out blkName);
                if (!blkId.IsNull)
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    double rot = Math.Atan2(branchDir.Y, branchDir.X) - Math.PI * 0.5;
                    BlockReference bref = new BlockReference(new Point3d(shaftCenter2d.X, shaftCenter2d.Y, 0.0), blkId);
                    bref.Layer = LayerElecTmc;
                    bref.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                    bref.Rotation = rot;
                    bref.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    ms.AppendEntity(bref);
                    tr.AddNewlyCreatedDBObject(bref, true);

                    CableTrayParams stampP = CloneTrayParams(p, zBranchMm);
                    stampP.WidthMm = branchW;
                    stampP.HeightMm = hMm;
                    StampTmcXData(db, tr, bref, stampP);

                    WallFitData wf = new WallFitData
                    {
                        IsTee = isTee,
                        ZBranchMm = zBranchMm,
                        MainWMm = mainW,
                        BranchWMm = branchW,
                        HeightMm = hMm,
                        BranchDirX = branchDir.X,
                        BranchDirY = branchDir.Y,
                        BackDirX = shaftBackDir.X,
                        BackDirY = shaftBackDir.Y,
                        ElbowUp = elbowUp,
                        Style = isTee ? p.RiserStyle : TmcRiserStyle.Square90
                    };
                    StampWallFitXData(db, tr, bref, wf);
                    createdId = bref.ObjectId;
                }
                tr.Commit();
            }
            return createdId;
        }

        private static ObjectId EnsureRiserHorizOrCrossBlock(
            Database db,
            Transaction tr,
            bool isCross,
            CableTrayParams p,
            double mainW,
            double branchW,
            double hMm,
            out string blkName)
        {
            string sysTag = p.Type == CableTrayType.Ladder ? "Ladder" : (p.Type == CableTrayType.Tray ? "Tray" : "Trunking");
            blkName = string.Format("NTT_{0}_{1}_{2:0}x{3:0}x{4:0}",
                isCross ? "VerticalCross" : "RiserHorizTee", sysTag, mainW, branchW, hMm);

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (bt.Has(blkName)) return bt[blkName];

            bt.UpgradeOpen();
            BlockTableRecord btr = new BlockTableRecord();
            btr.Name = blkName;
            ObjectId btrId = bt.Add(btr);
            tr.AddNewlyCreatedDBObject(btr, true);

            double hwM = Math.Max(50.0, mainW) * 0.5;
            double hwB = Math.Max(50.0, branchW) * 0.5;
            double hh = Math.Max(40.0, hMm) * 0.5;
            double col = 100.0;

            // Ô chữ X trục đứng (H x W_main)
            Polyline xbox = new Polyline();
            xbox.AddVertexAt(0, new Point2d(-hh, -hwM), 0, 0, 0);
            xbox.AddVertexAt(1, new Point2d(hh, -hwM), 0, 0, 0);
            xbox.AddVertexAt(2, new Point2d(hh, hwM), 0, 0, 0);
            xbox.AddVertexAt(3, new Point2d(-hh, hwM), 0, 0, 0);
            xbox.Closed = true; xbox.Layer = "0";
            btr.AppendEntity(xbox); tr.AddNewlyCreatedDBObject(xbox, true);
            Line d1 = new Line(new Point3d(-hh, -hwM, 0), new Point3d(hh, hwM, 0)); d1.Layer = "0";
            Line d2 = new Line(new Point3d(hh, -hwM, 0), new Point3d(-hh, hwM, 0)); d2.Layer = "0";
            btr.AppendEntity(d1); tr.AddNewlyCreatedDBObject(d1, true);
            btr.AppendEntity(d2); tr.AddNewlyCreatedDBObject(d2, true);

            // Cổ bắt vít nhánh ngang (+X, dài >= 100mm, rộng W_branch)
            Polyline stub1 = new Polyline();
            stub1.AddVertexAt(0, new Point2d(hh, -hwB), 0, 0, 0);
            stub1.AddVertexAt(1, new Point2d(hh + col, -hwB), 0, 0, 0);
            stub1.AddVertexAt(2, new Point2d(hh + col, hwB), 0, 0, 0);
            stub1.AddVertexAt(3, new Point2d(hh, hwB), 0, 0, 0);
            stub1.Closed = true; stub1.Layer = "0";
            btr.AppendEntity(stub1); tr.AddNewlyCreatedDBObject(stub1, true);

            if (isCross)
            {
                // Cổ đối diện (-X, dài >= 100mm) cho Thập đứng 4 ngả
                Polyline stub2 = new Polyline();
                stub2.AddVertexAt(0, new Point2d(-hh - col, -hwB), 0, 0, 0);
                stub2.AddVertexAt(1, new Point2d(-hh, -hwB), 0, 0, 0);
                stub2.AddVertexAt(2, new Point2d(-hh, hwB), 0, 0, 0);
                stub2.AddVertexAt(3, new Point2d(-hh - col, hwB), 0, 0, 0);
                stub2.Closed = true; stub2.Layer = "0";
                btr.AppendEntity(stub2); tr.AddNewlyCreatedDBObject(stub2, true);
            }
            return btrId;
        }

        public static ObjectId InsertRiserHorizOrCrossAtShaft(
            Document doc,
            Point3d shaftCenter2d,
            Vector3d shaftOpenDir,
            Vector3d branchDir,
            double mainW,
            double branchW,
            double hMm,
            double zBranchMm,
            bool isCross,
            CableTrayParams p)
        {
            if (doc == null || p == null) return ObjectId.Null;
            Database db = doc.Database;
            ObjectId createdId = ObjectId.Null;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                CadHelper.EnsureLayer(db, tr, LayerElecTmc, 30);
                string blkName;
                ObjectId blkId = EnsureRiserHorizOrCrossBlock(db, tr, isCross, p, mainW, branchW, hMm, out blkName);
                if (!blkId.IsNull)
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    BlockReference bref = new BlockReference(new Point3d(shaftCenter2d.X, shaftCenter2d.Y, 0.0), blkId);
                    bref.Layer = LayerElecTmc;
                    bref.Color = Color.FromColorIndex(ColorMethod.ByAci, 30);
                    bref.Rotation = Math.Atan2(branchDir.Y, branchDir.X);
                    ms.AppendEntity(bref);
                    tr.AddNewlyCreatedDBObject(bref, true);

                    CableTrayParams stampP = CloneTrayParams(p, zBranchMm);
                    stampP.WidthMm = branchW;
                    stampP.HeightMm = hMm;
                    StampTmcXData(db, tr, bref, stampP);

                    WallFitData wf = new WallFitData
                    {
                        IsTee = false,
                        FitKind = isCross ? 3 : 2,
                        ZBranchMm = zBranchMm,
                        MainWMm = mainW,
                        BranchWMm = branchW,
                        HeightMm = hMm,
                        BranchDirX = branchDir.X,
                        BranchDirY = branchDir.Y,
                        BackDirX = shaftOpenDir.X,
                        BackDirY = shaftOpenDir.Y,
                        ElbowUp = true,
                        Style = p.RiserStyle
                    };
                    StampWallFitXData(db, tr, bref, wf);
                    createdId = bref.ObjectId;
                }
                tr.Commit();
            }
            return createdId;
        }

        /// <summary>
        /// PHÍM [N] — Nối thông minh 2 đầu máng đáy áp tường (Trục đứng + Máng ngang lật 90°/270°):
        /// - Nếu giao vào giữa thân trục đứng -> Tự kéo dài/cắt gọn đầu máng ngang + chèn Tê Đứng áp tường (NTT_WallTee) khít 0.00mm!
        /// - Nếu giao tại đầu mút (góc L) -> Tự kéo dài/cắt gọn đầu máng ngang + chèn Co Vuông áp tường (NTT_WallElbow90) khít 0.00mm!
        /// </summary>
        public static bool ConnectWallTraysFromStudio(Document doc, string handle1Hex, string handle2Hex, out string message)
        {
            message = "";
            if (doc == null || string.IsNullOrEmpty(handle1Hex) || string.IsNullOrEmpty(handle2Hex))
            {
                message = "Cần chọn đủ 2 đoạn máng áp tường để nối [N].";
                return false;
            }

            Database db = doc.Database;
            try
            {
                long h1 = Convert.ToInt64(handle1Hex, 16);
                long h2 = Convert.ToInt64(handle2Hex, 16);
                ObjectId id1, id2;
                if (!db.TryGetObjectId(new Handle(h1), out id1) || !db.TryGetObjectId(new Handle(h2), out id2))
                {
                    message = "Không tìm thấy 1 trong 2 đối tượng máng trong AutoCAD.";
                    return false;
                }

                Point3d shCenter = Point3d.Origin;
                Vector3d shFwd = Vector3d.XAxis;
                double shW = 300.0, shH = 100.0, shZLow = 0.0, shZHigh = 3200.0;
                CableTrayParams shParams = null;

                ObjectId horizId = ObjectId.Null;
                DetectedMainTrayHit horizSeg = null;
                CableTrayParams rawHorizXd = null;
                double horizRollDeg = 0.0;
                double zBranchMm = 1200.0;

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockReference b1 = tr.GetObject(id1, OpenMode.ForRead, false) as BlockReference;
                    BlockReference b2 = tr.GetObject(id2, OpenMode.ForRead, false) as BlockReference;
                    if (b1 == null || b2 == null)
                    {
                        message = "Cả 2 đối tượng được chọn phải là Block Máng/Khay/Thang cáp.";
                        return false;
                    }

                    bool b1IsShaft = TryExtractVerticalShaftInfo(b1, out shCenter, out shFwd, out shW, out shH, out shZLow, out shZHigh, out shParams);
                    bool b2IsShaft = false;
                    if (!b1IsShaft)
                        b2IsShaft = TryExtractVerticalShaftInfo(b2, out shCenter, out shFwd, out shW, out shH, out shZLow, out shZHigh, out shParams);

                    if (!b1IsShaft && !b2IsShaft)
                    {
                        message = "Cần chọn 1 Trục đứng + 1 Máng ngang áp tường để nối Tê/Co áp tường [N].";
                        return false;
                    }

                    BlockReference bHoriz = b1IsShaft ? b2 : b1;
                    horizId = bHoriz.ObjectId;
                    TryReadTmcXData(bHoriz, out rawHorizXd);
                    horizRollDeg = Mep3DExtractorService.ReadRollDeg(bHoriz);
                    CableTrayParams fallbackP = ActiveParams ?? new CableTrayParams { Type = CableTrayType.Trunking, WidthMm = 200, HeightMm = 100 };
                    if (!TryExtractMainTraySegment(bHoriz, tr, fallbackP, out horizSeg) || horizSeg == null)
                    {
                        message = "Không trích xuất được hình học đoạn máng ngang.";
                        return false;
                    }
                    if (horizSeg.MainParams != null && !string.IsNullOrEmpty(horizSeg.MainParams.ElevationText))
                        TryParseElevationMm(horizSeg.MainParams.ElevationText, out zBranchMm);
                    tr.Commit();
                }

                // Xác định máng ngang đang nằm phẳng (0°/180°) hay lật áp tường (90°/270°)
                double normHorizRoll = ((horizRollDeg % 360.0) + 360.0) % 360.0;
                bool isHorizWallRolled = (Math.Abs(normHorizRoll - 90.0) < 1.0 || Math.Abs(normHorizRoll - 270.0) < 1.0);

                Point3d pStart = horizSeg.MainStart;
                Point3d pEnd = horizSeg.MainStart + horizSeg.MainDir * horizSeg.MainLength;

                // NHÁNH A: Máng ngang nằm phẳng (0°/180°) gặp Trục đứng -> KIỂU 4 (Tê Đứng Mổ Ngang Ra Trần) hoặc KIỂU 5A (Thập Đứng 2 Chiều)!
                if (!isHorizWallRolled)
                {
                    CableTrayParams fitP0 = CloneTrayParams(rawHorizXd ?? shParams ?? ActiveParams ?? new CableTrayParams(), zBranchMm);
                    double brW0 = Math.Max(50.0, (rawHorizXd != null && rawHorizXd.WidthMm > 40.0) ? rawHorizXd.WidthMm : horizSeg.MainWidth);
                    double fitH0 = Math.Max(40.0, Math.Max(fitP0.HeightMm, shH));
                    double arm0 = fitH0 * 0.5 + 100.0;

                    double tProj = (shCenter - pStart).DotProduct(horizSeg.MainDir);
                    bool isMidHoriz = (tProj > arm0 + 50.0 && tProj < horizSeg.MainLength - arm0 - 50.0);

                    if (isMidHoriz)
                    {
                        // KIỂU 5A: THẬP ĐỨNG 2 CHIỀU (NTT_VerticalCross) — Tách máng ngang thành 2 khúc Trái/Phải khít 0.00mm!
                        Point3d leftEnd = pStart + horizSeg.MainDir * (tProj - arm0);
                        Point3d rightStart = pStart + horizSeg.MainDir * (tProj + arm0);
                        double leftLen = pStart.DistanceTo(leftEnd);
                        double rightLen = rightStart.DistanceTo(pEnd);

                        using (Transaction trSp = db.TransactionManager.StartTransaction())
                        {
                            BlockReference brL = trSp.GetObject(horizId, OpenMode.ForWrite, false) as BlockReference;
                            if (brL != null && leftLen >= 30.0)
                            {
                                SetStraightTrayBlockLength(brL, horizSeg.MainLength, leftLen);
                                if (rightLen >= 30.0)
                                {
                                    BlockReference brR = brL.Clone() as BlockReference;
                                    if (brR != null)
                                    {
                                        brR.Position = new Point3d(rightStart.X, rightStart.Y, brL.Position.Z);
                                        SetStraightTrayBlockLength(brR, leftLen, rightLen);
                                        BlockTable bt = (BlockTable)trSp.GetObject(db.BlockTableId, OpenMode.ForRead);
                                        BlockTableRecord ms = (BlockTableRecord)trSp.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                                        ms.AppendEntity(brR);
                                        trSp.AddNewlyCreatedDBObject(brR, true);
                                    }
                                }
                            }
                            trSp.Commit();
                        }

                        ObjectId vcId = InsertRiserHorizOrCrossAtShaft(doc, shCenter, shFwd, horizSeg.MainDir, shW, brW0, fitH0, zBranchMm, true, fitP0);
                        if (vcId.IsNull) { message = "Không thể chèn Thập đứng 2 chiều vào AutoCAD."; return false; }
                        message = string.Format("Đã nối Thập Đứng 2 Chiều ({0:0}×{1:0}×{2:0}) tại EL {3} — khít 0.00mm!", shW, brW0, fitH0, FormatElevMeters(zBranchMm));
                        return true;
                    }
                    else
                    {
                        // KIỂU 4: TÊ ĐỨNG MỔ NGANG RA TRẦN 0° (NTT_RiserHorizTee)
                        bool nearS0 = pStart.DistanceTo(shCenter) <= pEnd.DistanceTo(shCenter);
                        Point3d pFar0 = nearS0 ? pEnd : pStart;
                        Vector3d toFar0 = new Vector3d(pFar0.X - shCenter.X, pFar0.Y - shCenter.Y, 0.0);
                        Vector3d brDir0 = (toFar0.DotProduct(shFwd) >= 0.0) ? shFwd : -shFwd;
                        double farProj0 = Math.Max(arm0 + 50.0, toFar0.DotProduct(brDir0));
                        Point3d newNear0 = shCenter + brDir0 * arm0;
                        Point3d alignedFar0 = shCenter + brDir0 * farProj0;
                        double newLen0 = newNear0.DistanceTo(alignedFar0);

                        using (Transaction trUp0 = db.TransactionManager.StartTransaction())
                        {
                            BlockReference brH = trUp0.GetObject(horizId, OpenMode.ForWrite, false) as BlockReference;
                            if (brH != null && newLen0 >= 30.0)
                            {
                                Point3d fs = nearS0 ? newNear0 : alignedFar0;
                                Point3d fe = nearS0 ? alignedFar0 : newNear0;
                                brH.Position = new Point3d(fs.X, fs.Y, brH.Position.Z);
                                brH.Rotation = Math.Atan2(fe.Y - fs.Y, fe.X - fs.X);
                                SetStraightTrayBlockLength(brH, horizSeg.MainLength, newLen0);
                            }
                            trUp0.Commit();
                        }

                        ObjectId rhId = InsertRiserHorizOrCrossAtShaft(doc, shCenter, shFwd, brDir0, shW, brW0, fitH0, zBranchMm, false, fitP0);
                        if (rhId.IsNull) { message = "Không thể chèn Tê đứng mổ ngang vào AutoCAD."; return false; }
                        message = string.Format("Đã nối Tê Đứng Mổ Ngang Ra Trần 0° ({0:0}×{1:0}×{2:0}) tại EL {3} — khít 0.00mm!", shW, brW0, fitH0, FormatElevMeters(zBranchMm));
                        return true;
                    }
                }

                // NHÁNH B: Máng ngang lật áp tường (90°/270°) -> Tê Đứng áp tường (NTT_WallTee) hoặc Co Vuông áp tường (NTT_WallElbow90)
                double dStart = pStart.DistanceTo(shCenter);
                double dEnd = pEnd.DistanceTo(shCenter);
                bool nearStart = (dStart <= dEnd);
                Point3d pFar = nearStart ? pEnd : pStart;

                Vector3d toFar = new Vector3d(pFar.X - shCenter.X, pFar.Y - shCenter.Y, 0.0);
                if (toFar.Length < 50.0)
                {
                    message = "Đoạn máng ngang quá ngắn hoặc trùng tâm trục đứng.";
                    return false;
                }
                // Khóa hướng nhánh song song đúng mặt phẳng lưng trục đứng (vuông góc shFwd) để khít 0.00mm theo chiều sâu
                Vector3d shRight = new Vector3d(-shFwd.Y, shFwd.X, 0.0).GetNormal();
                double sideSign = toFar.DotProduct(shRight);
                Vector3d brDir = (Math.Abs(sideSign) > 10.0)
                    ? (sideSign >= 0.0 ? shRight : -shRight)
                    : (horizSeg.MainDir.DotProduct(toFar) >= 0.0 ? horizSeg.MainDir : -horizSeg.MainDir).GetNormal();

                bool isTee = (zBranchMm > shZLow + 150.0 && zBranchMm < shZHigh - 150.0);
                bool elbowUp = (zBranchMm < (shZLow + shZHigh) * 0.5);

                CableTrayParams fitP = CloneTrayParams(shParams ?? horizSeg.MainParams ?? ActiveParams ?? new CableTrayParams(), zBranchMm);
                if (ActiveParams != null) fitP.RiserStyle = ActiveParams.RiserStyle;
                // Ưu tiên lấy bề rộng thực W từ XData gốc rawHorizXd (vì TryExtractMainTraySegment ghi đè WidthMm bằng bề rộng hình chiếu 2D = H!)
                double brW = Math.Max(50.0, (rawHorizXd != null && rawHorizXd.WidthMm > 40.0) ? rawHorizXd.WidthMm : horizSeg.MainWidth);
                double fitH = Math.Max(40.0, Math.Max(fitP.HeightMm, shH));

                double chamfer = isTee
                    ? (fitP.RiserStyle == TmcRiserStyle.Square90 ? 0.0 : (fitP.RiserStyle == TmcRiserStyle.Curved ? 150.0 : 100.0))
                    : 0.0;
                double branchOut = shW * 0.5 + chamfer + 100.0;

                // Chiếu đầu xa pFar lên trục (shCenter + brDir * t) để thanh máng ngang thẳng hàng tuyệt đối với mặt phẳng trục đứng
                double farProj = Math.Max(branchOut + 50.0, toFar.DotProduct(brDir));
                Point3d newNearPt = shCenter + brDir * branchOut;
                Point3d alignedFar = shCenter + brDir * farProj;
                double newLen = newNearPt.DistanceTo(alignedFar);
                if (newLen < 40.0)
                {
                    message = "Khoảng cách từ miệng phụ kiện tới đầu còn lại của máng quá ngắn (< 40mm).";
                    return false;
                }

                // Cập nhật chiều dài & vị trí Block máng ngang về đúng miệng phụ kiện (khít 0.00mm)
                using (Transaction trUpd = db.TransactionManager.StartTransaction())
                {
                    BlockReference brH = trUpd.GetObject(horizId, OpenMode.ForWrite, false) as BlockReference;
                    if (brH != null)
                    {
                        Point3d finalStart = nearStart ? newNearPt : alignedFar;
                        Point3d finalEnd = nearStart ? alignedFar : newNearPt;
                        Vector3d segV = finalEnd - finalStart;
                        double segRot = Math.Atan2(segV.Y, segV.X);
                        brH.Position = new Point3d(finalStart.X, finalStart.Y, brH.Position.Z);
                        brH.Rotation = segRot;

                        // Tự động đồng bộ mặt mở chữ U của máng ngang áp tường (90°/270°) cùng hướng với mặt mở trục đứng (shFwd) -> không bao giờ bị ngược lưng!
                        Vector3d segDir2d = segV.GetNormal();
                        Vector3d openAt90 = new Vector3d(-segDir2d.Y, segDir2d.X, 0.0);
                        double syncedRollDeg = (openAt90.DotProduct(shFwd) >= 0.0) ? 90.0 : 270.0;
                        Mep3DExtractorService.SetRollDeg(db, trUpd, brH, syncedRollDeg);

                        bool setDyn = false;
                        if (brH.IsDynamicBlock)
                        {
                            try
                            {
                                foreach (DynamicBlockReferenceProperty dp in brH.DynamicBlockReferencePropertyCollection)
                                {
                                    if (!dp.ReadOnly && (dp.PropertyName.Equals("Distance1", StringComparison.OrdinalIgnoreCase) ||
                                        dp.PropertyName.Equals("Length", StringComparison.OrdinalIgnoreCase)))
                                    {
                                        dp.Value = newLen;
                                        setDyn = true;
                                        break;
                                    }
                                }
                            }
                            catch { }
                        }
                        if (!setDyn)
                        {
                            double oldSx = Math.Abs(brH.ScaleFactors.X) > 1e-4 ? Math.Abs(brH.ScaleFactors.X) : 1.0;
                            double baseL = horizSeg.MainLength / oldSx;
                            if (baseL > 10.0)
                                brH.ScaleFactors = new Scale3d(Math.Max(0.05, newLen / baseL), brH.ScaleFactors.Y, brH.ScaleFactors.Z);
                        }
                    }
                    trUpd.Commit();
                }

                ObjectId fitId = InsertWallFittingAtShaft(doc, shCenter, shFwd, brDir, shW, brW, fitH, zBranchMm, isTee, elbowUp, fitP);
                if (fitId.IsNull)
                {
                    message = "Không thể chèn phụ kiện áp tường vào AutoCAD.";
                    return false;
                }

                message = isTee
                    ? string.Format("Đã nối Tê Đứng áp tường ({0:0}×{1:0}×{2:0}) tại EL {3} — khít 0.00mm!", shW, brW, fitH, FormatElevMeters(zBranchMm))
                    : string.Format("Đã nối Co Vuông áp tường ({0:0}×{1:0}×{2:0}) tại EL {3} — khít 0.00mm!", shW, brW, fitH, FormatElevMeters(zBranchMm));
                return true;
            }
            catch (System.Exception ex)
            {
                message = "Lỗi nối phụ kiện áp tường [N]: " + ex.Message;
                return false;
            }
        }

        private static void SetStraightTrayBlockLength(BlockReference br, double oldLenMm, double newLenMm)
        {
            if (br == null || newLenMm < 10.0) return;
            bool setDyn = false;
            if (br.IsDynamicBlock)
            {
                try
                {
                    foreach (DynamicBlockReferenceProperty dp in br.DynamicBlockReferencePropertyCollection)
                    {
                        if (!dp.ReadOnly && (dp.PropertyName.Equals("Distance1", StringComparison.OrdinalIgnoreCase) ||
                            dp.PropertyName.Equals("Length", StringComparison.OrdinalIgnoreCase)))
                        {
                            dp.Value = newLenMm;
                            setDyn = true;
                            break;
                        }
                    }
                }
                catch { }
            }
            if (!setDyn && oldLenMm > 10.0)
            {
                double oldSx = Math.Abs(br.ScaleFactors.X) > 1e-4 ? Math.Abs(br.ScaleFactors.X) : 1.0;
                double baseL = oldLenMm / oldSx;
                if (baseL > 10.0)
                    br.ScaleFactors = new Scale3d(Math.Max(0.05, newLenMm / baseL), br.ScaleFactors.Y, br.ScaleFactors.Z);
            }
        }

        /// <summary>
        /// Kiểm tra nhanh 1 ObjectId có phải Block Thang/Máng/Khay Cáp (đoạn thẳng hoặc Trục đứng) hay không (phục vụ lệnh FI hợp nhất).
        /// </summary>
        public static bool IsStraightCableTrayEntity(Database db, ObjectId id)
        {
            if (db == null || id.IsNull || !id.IsValid || id.IsErased) return false;
            try
            {
                using (Transaction tr = db.TransactionManager.StartOpenCloseTransaction())
                {
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead, false) as BlockReference;
                    if (br == null) { tr.Commit(); return false; }
                    bool ok = IsExistingStraightTrayBlock(tr, br);
                    if (!ok)
                    {
                        Point3d sc; Vector3d sf; double sw, sh, zl, zh; CableTrayParams sp;
                        ok = TryExtractVerticalShaftInfo(br, out sc, out sf, out sw, out sh, out zl, out zh, out sp);
                    }
                    tr.Commit();
                    return ok;
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// Thu thập đoạn máng cùng đường tim rời (MEP_ELEC_TMC_TAM) và giá đỡ (NTT_GIADO*) thuộc riêng đoạn đó để xóa sạch trước khi gộp/dựng lại.
        /// </summary>
        private static void CollectTrayAndAccessoriesToErase(
            Transaction tr,
            BlockTableRecord ms,
            ObjectId trayId,
            Point3d pStart,
            Point3d pEnd,
            List<ObjectId> outEraseIds)
        {
            if (tr == null || ms == null || outEraseIds == null) return;
            if (trayId.IsValid && !trayId.IsErased && !outEraseIds.Contains(trayId))
                outEraseIds.Add(trayId);

            Point3d s2 = new Point3d(pStart.X, pStart.Y, 0.0);
            Point3d e2 = new Point3d(pEnd.X, pEnd.Y, 0.0);
            Vector3d v = e2 - s2;
            double len = v.Length;
            if (len < 10.0) return;
            Vector3d dir = v.GetNormal();
            Vector3d norm = new Vector3d(-dir.Y, dir.X, 0.0);

            foreach (ObjectId oid in ms)
            {
                if (!oid.IsValid || oid.IsErased || oid == trayId || outEraseIds.Contains(oid)) continue;
                Entity ent = tr.GetObject(oid, OpenMode.ForRead, false) as Entity;
                if (ent == null || ent.IsErased) continue;

                Line ln = ent as Line;
                if (ln != null && string.Equals(ln.Layer, LayerElecTmcCenterline, StringComparison.OrdinalIgnoreCase))
                {
                    Point3d lp1 = new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0.0);
                    Point3d lp2 = new Point3d(ln.EndPoint.X, ln.EndPoint.Y, 0.0);
                    Vector3d lv = lp2 - lp1;
                    if (lv.Length < 5.0) continue;
                    if (Math.Abs(lv.GetNormal().DotProduct(dir)) < 0.98) continue;
                    double t1 = (lp1 - s2).DotProduct(dir);
                    double t2 = (lp2 - s2).DotProduct(dir);
                    double d1 = Math.Abs((lp1 - s2).DotProduct(norm));
                    double d2 = Math.Abs((lp2 - s2).DotProduct(norm));
                    if (d1 <= 20.0 && d2 <= 20.0 && t1 >= -30.0 && t1 <= len + 30.0 && t2 >= -30.0 && t2 <= len + 30.0)
                    {
                        outEraseIds.Add(oid);
                    }
                    continue;
                }

                BlockReference br = ent as BlockReference;
                if (br != null)
                {
                    string bnU = GetEffectiveBlockName(br, tr).ToUpperInvariant();
                    if (bnU.Contains("GIADO"))
                    {
                        Point3d bp = new Point3d(br.Position.X, br.Position.Y, 0.0);
                        Vector3d bDir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                        if (Math.Abs(bDir.DotProduct(dir)) > 0.25) continue;
                        double t = (bp - s2).DotProduct(dir);
                        double d = Math.Abs((bp - s2).DotProduct(norm));
                        if (d <= 25.0 && t >= -25.0 && t <= len + 25.0)
                        {
                            outEraseIds.Add(oid);
                        }
                    }
                }
            }
        }

        private static CableTrayParams CloneTrayParamsFromInfo(CableTrayXDataInfo info, CableTrayParams fallback)
        {
            CableTrayParams src = (info != null && info.RawParams != null) ? info.RawParams : (fallback ?? new CableTrayParams());
            CableTrayParams res = new CableTrayParams
            {
                Type = (info != null) ? info.Type : src.Type,
                WidthMm = (info != null && info.WidthMm > 10.0) ? info.WidthMm : src.WidthMm,
                HeightMm = (info != null && info.HeightMm > 10.0) ? info.HeightMm : src.HeightMm,
                ThicknessMm = src.ThicknessMm,
                BendRadiusMm = src.BendRadiusMm > 50.0 ? src.BendRadiusMm : 150.0,
                ElevationText = (info != null) ? FormatElevMeters(info.Z1Mm) : src.ElevationText,
                TextHeightMm = src.TextHeightMm > 10.0 ? src.TextHeightMm : 150.0,
                Material = src.Material,
                StdColorHex = src.StdColorHex,
                AddAnnotations = false,
                InsertSupports = src.InsertSupports,
                SupportSpacingM = src.SupportSpacingM > 0.2 ? src.SupportSpacingM : 1.5,
                StandardLengthM = src.StandardLengthM > 0.5 ? src.StandardLengthM : 2.5,
                ElbowStyle = src.ElbowStyle,
                RiserStyle = src.RiserStyle,
                JunctionStyle = src.JunctionStyle,
                HasExplicitFittingStyle = true
            };
            return res;
        }

        private static bool MergeTwoCollinearTraysCore(
            Document doc,
            ObjectId id1,
            CableTrayXDataInfo seg1,
            ObjectId id2,
            CableTrayXDataInfo seg2,
            bool writeMessage)
        {
            if (doc == null || seg1 == null || seg2 == null) return false;
            Database db = doc.Database;

            Point3d a1 = new Point3d(seg1.StartX, seg1.StartY, 0.0);
            Point3d a2 = new Point3d(seg1.EndX, seg1.EndY, 0.0);
            Point3d b1 = new Point3d(seg2.StartX, seg2.StartY, 0.0);
            Point3d b2 = new Point3d(seg2.EndX, seg2.EndY, 0.0);

            Vector3d axis = (a2 - a1).Length > 1.0 ? (a2 - a1).GetNormal() : Vector3d.XAxis;
            Point3d[] allPts = new Point3d[] { a1, a2, b1, b2 };
            double minT = double.MaxValue, maxT = double.MinValue;
            Point3d far1 = a1, far2 = b2;
            for (int i = 0; i < allPts.Length; i++)
            {
                double t = (allPts[i] - a1).DotProduct(axis);
                if (t < minT) { minT = t; far1 = allPts[i]; }
                if (t > maxT) { maxT = t; far2 = allPts[i]; }
            }
            if (far1.DistanceTo(far2) < 30.0) return false;

            // Chiếu far2 lên đúng trục của far1 để thẳng tuyệt đối 0.00°
            far2 = far1 + axis * (far2 - far1).DotProduct(axis);

            List<ObjectId> eraseIds = new List<ObjectId>();
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                CollectTrayAndAccessoriesToErase(tr, ms, id1, a1, a2, eraseIds);
                CollectTrayAndAccessoriesToErase(tr, ms, id2, b1, b2, eraseIds);
                tr.Commit();
            }

            CableTrayParams pMerge = CloneTrayParamsFromInfo(seg1, GetCurrentTmcSettings());
            using (TmcAutoEraseService.BeginInternalScope())
            {
                List<ObjectId> created = new List<ObjectId>();
                CableTrayRouteResult res = RouteCableTrayAlongPointsInternal(
                    doc, new List<Point3d> { far1, far2 }, pMerge, eraseIds, created, false);
                if (res != null && writeMessage)
                {
                    doc.Editor.WriteMessage(string.Format(
                        "\n[FI — TMC] Đã gộp liền 2 đoạn máng {0:0}x{1:0} (EL {2}) thành 1 tuyến duy nhất dài {3:F2}m!\n",
                        pMerge.WidthMm, pMerge.HeightMm, pMerge.ElevationText, far1.DistanceTo(far2) / 1000.0));
                }
                return res != null;
            }
        }

        /// <summary>
        /// Tự động hàn nối 2 đoạn máng thẳng hàng cùng cỡ/cùng cao độ nằm 2 bên vị trí Tê / Chữ Thập vừa bị xóa (TmcAutoEraseService).
        /// </summary>
        public static bool TryAutoHealCollinearTraysAroundPoint(Document doc, Point3d juncCenter, double searchRadiusMm)
        {
            if (doc == null || doc.Database == null) return false;
            Database db = doc.Database;
            Point3d jc2 = new Point3d(juncCenter.X, juncCenter.Y, 0.0);
            double maxNearDist = Math.Max(350.0, searchRadiusMm);

            List<ObjectId> candIds = new List<ObjectId>();
            List<CableTrayXDataInfo> candInfos = new List<CableTrayXDataInfo>();
            CableTrayParams fb = GetCurrentTmcSettings();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                foreach (ObjectId oid in ms)
                {
                    if (!oid.IsValid || oid.IsErased) continue;
                    BlockReference br = tr.GetObject(oid, OpenMode.ForRead, false) as BlockReference;
                    if (br == null || !IsExistingStraightTrayBlock(tr, br)) continue;
                    CableTrayXDataInfo info = ExtractTrayXDataInfo(tr, br, fb);
                    if (info == null) continue;
                    Point3d p1 = new Point3d(info.StartX, info.StartY, 0.0);
                    Point3d p2 = new Point3d(info.EndX, info.EndY, 0.0);
                    double dNear = Math.Min(p1.DistanceTo(jc2), p2.DistanceTo(jc2));
                    if (dNear <= maxNearDist)
                    {
                        candIds.Add(oid);
                        candInfos.Add(info);
                    }
                }
                tr.Commit();
            }

            if (candIds.Count < 2) return false;

            HashSet<int> used = new HashSet<int>();
            bool anyMerged = false;

            for (int i = 0; i < candIds.Count; i++)
            {
                if (used.Contains(i)) continue;
                CableTrayXDataInfo s1 = candInfos[i];
                Point3d a1 = new Point3d(s1.StartX, s1.StartY, 0.0);
                Point3d a2 = new Point3d(s1.EndX, s1.EndY, 0.0);
                if (a1.DistanceTo(a2) < 15.0) continue;
                Vector3d d1 = (a2 - a1).GetNormal();
                Vector3d n1 = new Vector3d(-d1.Y, d1.X, 0.0);
                Point3d m1 = a1 + (a2 - a1) * 0.5;
                Point3d near1 = (a1.DistanceTo(jc2) <= a2.DistanceTo(jc2)) ? a1 : a2;

                int bestJ = -1;
                double bestGap = double.MaxValue;
                for (int j = i + 1; j < candIds.Count; j++)
                {
                    if (used.Contains(j)) continue;
                    CableTrayXDataInfo s2 = candInfos[j];
                    if (s1.Type != s2.Type) continue;
                    if (Math.Abs(s1.WidthMm - s2.WidthMm) > 5.0 || Math.Abs(s1.HeightMm - s2.HeightMm) > 5.0) continue;
                    if (Math.Abs(s1.Z1Mm - s2.Z1Mm) > 25.0) continue;

                    Point3d b1 = new Point3d(s2.StartX, s2.StartY, 0.0);
                    Point3d b2 = new Point3d(s2.EndX, s2.EndY, 0.0);
                    if (b1.DistanceTo(b2) < 15.0) continue;
                    Vector3d d2 = (b2 - b1).GetNormal();
                    if (Math.Abs(d1.DotProduct(d2)) < 0.985) continue;

                    Point3d m2 = b1 + (b2 - b1) * 0.5;
                    double latOff = Math.Abs((m2 - m1).DotProduct(n1));
                    if (latOff > 25.0) continue;

                    // Hai đoạn phải nằm 2 phía đối diện qua tâm Tê/Chữ Thập vừa xóa
                    double side1 = (m1 - jc2).DotProduct(d1);
                    double side2 = (m2 - jc2).DotProduct(d1);
                    if (side1 * side2 >= 0.0) continue;

                    Point3d near2 = (b1.DistanceTo(jc2) <= b2.DistanceTo(jc2)) ? b1 : b2;
                    double gap = near1.DistanceTo(near2);
                    if (gap <= maxNearDist * 2.2 && gap < bestGap)
                    {
                        bestGap = gap;
                        bestJ = j;
                    }
                }

                if (bestJ >= 0)
                {
                    if (MergeTwoCollinearTraysCore(doc, candIds[i], s1, candIds[bestJ], candInfos[bestJ], false))
                    {
                        used.Add(i);
                        used.Add(bestJ);
                        anyMerged = true;
                    }
                }
            }

            if (anyMerged)
            {
                doc.Editor.WriteMessage("\n[TMC AUTO-HEAL] Đã tự động hàn liền tuyến máng thẳng hàng sau khi xóa Tê / Chữ Thập!\n");
            }
            return anyMerged;
        }

        private static bool TryIntersect2DLines(Point3d p1, Vector3d d1, Point3d p2, Vector3d d2, out Point3d inter)
        {
            inter = Point3d.Origin;
            double cross = d1.X * d2.Y - d1.Y * d2.X;
            if (Math.Abs(cross) < 1e-4) return false;
            double dx = p2.X - p1.X;
            double dy = p2.Y - p1.Y;
            double t = (dx * d2.Y - dy * d2.X) / cross;
            inter = new Point3d(p1.X + d1.X * t, p1.Y + d1.Y * t, 0.0);
            return true;
        }

        /// <summary>
        /// Lệnh FI hợp nhất — Nối đa năng 2 đoạn Thang Máng Cáp cùng cao độ:
        /// 1) Thẳng hàng cùng cỡ -> Gộp liền 1 đoạn | 2) Thẳng hàng lệch cỡ -> Côn thu |
        /// 3) Đâm giữa thân -> Cắt đôi + Tê | 4) Góc -> Co 90°/45° | 5) Song song lệch trục -> 2 Co 45° chữ Z.
        /// </summary>
        public static bool ConnectTwoTraysSameElevation(Document doc, ObjectId firstTrayId, Point3d firstPickWcs)
        {
            if (doc == null) return false;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            CableTrayParams fb = GetCurrentTmcSettings();

            ObjectId curId1 = firstTrayId;
            Point3d curPick1 = firstPickWcs;
            bool anyDone = false;

            while (true)
            {
                if (curId1.IsNull || !curId1.IsValid || curId1.IsErased)
                {
                    PromptEntityOptions peo1 = new PromptEntityOptions("\n[FI — NỐI THANG MÁNG CÁP] Chọn đoạn Thang Máng Cáp thứ 1 (ESC thoát): ");
                    peo1.SetRejectMessage("\nVui lòng chọn Block Thang/Máng/Khay Cáp!");
                    peo1.AddAllowedClass(typeof(BlockReference), false);
                    PromptEntityResult per1 = ed.GetEntity(peo1);
                    if (per1.Status != PromptStatus.OK) break;
                    if (!IsStraightCableTrayEntity(db, per1.ObjectId))
                    {
                        ed.WriteMessage("\n[FI — TMC] Đối tượng vừa chọn không phải đoạn thân Thang Máng Cáp!\n");
                        continue;
                    }
                    curId1 = per1.ObjectId;
                    curPick1 = per1.PickedPoint.TransformBy(ed.CurrentUserCoordinateSystem);
                }

                PromptEntityOptions peo2 = new PromptEntityOptions("\n[FI — NỐI THANG MÁNG CÁP] Chọn đoạn Thang Máng Cáp / Trục đứng thứ 2: ");
                peo2.SetRejectMessage("\nVui lòng chọn Block Thang/Máng/Khay Cáp hoặc Trục đứng!");
                peo2.AddAllowedClass(typeof(BlockReference), false);
                PromptEntityResult per2 = ed.GetEntity(peo2);
                if (per2.Status != PromptStatus.OK) break;

                ObjectId curId2 = per2.ObjectId;
                Point3d curPick2 = per2.PickedPoint.TransformBy(ed.CurrentUserCoordinateSystem);

                if (curId1 == curId2)
                {
                    ed.WriteMessage("\n[FI — TMC] Cần chọn 2 đối tượng khác nhau!\n");
                    curId1 = ObjectId.Null;
                    continue;
                }

                CableTrayXDataInfo seg1 = null, seg2 = null;
                DetectedMainTrayHit hit1 = null, hit2 = null;
                bool isShaft1 = false, isShaft2 = false;
                double roll1 = 0.0, roll2 = 0.0;
                string h1Hex = "", h2Hex = "";
                using (DocumentLock rl = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockReference br1 = tr.GetObject(curId1, OpenMode.ForRead, false) as BlockReference;
                    BlockReference br2 = tr.GetObject(curId2, OpenMode.ForRead, false) as BlockReference;
                    if (br1 != null)
                    {
                        h1Hex = br1.Handle.ToString();
                        Point3d sc; Vector3d sf; double sw, sh, zl, zh; CableTrayParams sp;
                        isShaft1 = TryExtractVerticalShaftInfo(br1, out sc, out sf, out sw, out sh, out zl, out zh, out sp);
                        if (!isShaft1 && IsExistingStraightTrayBlock(tr, br1))
                        {
                            seg1 = ExtractTrayXDataInfo(tr, br1, fb);
                            TryExtractMainTraySegment(br1, tr, fb, out hit1);
                            roll1 = Mep3DExtractorService.ReadRollDeg(br1);
                        }
                    }
                    if (br2 != null)
                    {
                        h2Hex = br2.Handle.ToString();
                        Point3d sc; Vector3d sf; double sw, sh, zl, zh; CableTrayParams sp;
                        isShaft2 = TryExtractVerticalShaftInfo(br2, out sc, out sf, out sw, out sh, out zl, out zh, out sp);
                        if (!isShaft2 && IsExistingStraightTrayBlock(tr, br2))
                        {
                            seg2 = ExtractTrayXDataInfo(tr, br2, fb);
                            TryExtractMainTraySegment(br2, tr, fb, out hit2);
                            roll2 = Mep3DExtractorService.ReadRollDeg(br2);
                        }
                    }
                    tr.Commit();
                }

                // TÌNH HUỐNG A: 1 Trục đứng + 1 Máng ngang (Áp tường hoặc Phẳng) -> Nối trực tiếp bằng ConnectWallTraysFromStudio (giống phím [N] trong 3D)!
                if ((isShaft1 ^ isShaft2) && (isShaft1 ? seg2 != null : seg1 != null))
                {
                    string wallMsg;
                    bool okWall = ConnectWallTraysFromStudio(doc, h1Hex, h2Hex, out wallMsg);
                    ed.WriteMessage(string.Format("\n[FI — TMC] {0}\n", string.IsNullOrEmpty(wallMsg) ? (okWall ? "Đã nối Trục đứng với Máng ngang thành công!" : "Không thể nối Trục đứng với Máng ngang!") : wallMsg));
                    if (okWall) anyDone = true;
                    curId1 = ObjectId.Null;
                    continue;
                }

                if (seg1 == null || seg2 == null)
                {
                    ed.WriteMessage("\n[FI — TMC] Một trong 2 đối tượng không phải đoạn thân Thang Máng Cáp hoặc Trục đứng hợp lệ!\n");
                    curId1 = ObjectId.Null;
                    continue;
                }

                double nRoll1 = ((roll1 % 360.0) + 360.0) % 360.0;
                double nRoll2 = ((roll2 % 360.0) + 360.0) % 360.0;
                bool isWall1 = (Math.Abs(nRoll1 - 90.0) < 1.0 || Math.Abs(nRoll1 - 270.0) < 1.0);
                bool isWall2 = (Math.Abs(nRoll2 - 90.0) < 1.0 || Math.Abs(nRoll2 - 270.0) < 1.0);

                // TÌNH HUỐNG B: 1 Máng phẳng trần (roll 0°/180°) + 1 Máng áp tường dưới tủ (roll 90°/270°)
                // -> Tự cắt/kéo đầu máng phẳng về đúng vị trí trục đứng sát tường + Co đứng + Trục đứng + Co/Tê áp tường (0.00mm cả 2D & 3D)!
                if (isWall1 ^ isWall2)
                {
                    ObjectId flatId = isWall1 ? curId2 : curId1;
                    CableTrayXDataInfo flatSeg = isWall1 ? seg2 : seg1;
                    ObjectId wallId = isWall1 ? curId1 : curId2;
                    CableTrayXDataInfo wallSeg = isWall1 ? seg1 : seg2;
                    string wallHandleHex = isWall1 ? h1Hex : h2Hex;

                    double absDzFW = Math.Abs(flatSeg.Z1Mm - wallSeg.Z1Mm);
                    if (absDzFW < 150.0)
                    {
                        ed.WriteMessage(string.Format(
                            "\n[FI — TMC] Chênh cao độ giữa Máng phẳng (EL {0}) và Máng áp tường (EL {1}) quá nhỏ ({2:0}mm < 150mm) để dựng Co đứng!\n",
                            FormatElevMeters(flatSeg.Z1Mm), FormatElevMeters(wallSeg.Z1Mm), absDzFW));
                        curId1 = ObjectId.Null;
                        continue;
                    }

                    Point3d fA = new Point3d(flatSeg.StartX, flatSeg.StartY, 0.0);
                    Point3d fB = new Point3d(flatSeg.EndX, flatSeg.EndY, 0.0);
                    Point3d wA = new Point3d(wallSeg.StartX, wallSeg.StartY, 0.0);
                    Point3d wB = new Point3d(wallSeg.EndX, wallSeg.EndY, 0.0);
                    Vector3d fDir = (fB - fA).Length > 1.0 ? (fB - fA).GetNormal() : Vector3d.XAxis;
                    Vector3d wDir = (wB - wA).Length > 1.0 ? (wB - wA).GetNormal() : Vector3d.YAxis;

                    Point3d interFW;
                    if (!TryIntersect2DLines(fA, fDir, wA, wDir, out interFW))
                    {
                        ed.WriteMessage("\n[FI — TMC] Máng phẳng và Máng áp tường đang song song không giao nhau trên mặt bằng!\n");
                        curId1 = ObjectId.Null;
                        continue;
                    }

                    Point3d farFlat = (fA.DistanceTo(interFW) >= fB.DistanceTo(interFW)) ? fA : fB;
                    if (farFlat.DistanceTo(interFW) < 150.0)
                    {
                        ed.WriteMessage("\n[FI — TMC] Đoạn máng phẳng quá ngắn so với vị trí trục đứng áp tường!\n");
                        curId1 = ObjectId.Null;
                        continue;
                    }

                    Vector3d uFlat = (interFW - farFlat).GetNormal();
                    CableTrayParams pFlat = CloneTrayParamsFromInfo(flatSeg, fb);
                    double flatH = Math.Max(40.0, pFlat.HeightMm);
                    bool isRiserUp = wallSeg.Z1Mm > flatSeg.Z1Mm;

                    // 1) Chèn Co đứng + Trục đứng áp tường tại vị trí ước lượng, sau đó dịch chính xác 0.00mm để shaftCenter == interFW
                    Point3d initPortPt = interFW - uFlat * (flatH * 0.5 + 100.0);
                    double actualPortLocalX;
                    ObjectId riserId = ObjectId.Null;
                    using (TmcAutoEraseService.BeginInternalScope())
                    {
                        riserId = InsertTmcRiserAtPoint(doc, initPortPt, uFlat, pFlat, isRiserUp, flatSeg.Z1Mm, wallSeg.Z1Mm, out actualPortLocalX);
                        if (!riserId.IsNull && riserId.IsValid)
                        {
                            Point3d exactPortPt = interFW - uFlat * (actualPortLocalX - flatH * 0.5);
                            Vector3d shiftVec = exactPortPt - initPortPt;
                            if (shiftVec.Length > 0.2)
                            {
                                using (DocumentLock dl = doc.LockDocument())
                                using (Transaction trShift = db.TransactionManager.StartTransaction())
                                {
                                    BlockReference brR = trShift.GetObject(riserId, OpenMode.ForWrite, false) as BlockReference;
                                    if (brR != null && !brR.IsErased)
                                        brR.Position = brR.Position + shiftVec;
                                    trShift.Commit();
                                }
                            }

                            // 2) Tự cắt/kéo đầu máng phẳng từ farFlat -> exactPortPt khít 0.00mm vào cổ Co đứng
                            if (farFlat.DistanceTo(exactPortPt) >= 30.0)
                            {
                                List<ObjectId> eraseFlat = new List<ObjectId>();
                                using (DocumentLock dl = doc.LockDocument())
                                using (Transaction trF = db.TransactionManager.StartTransaction())
                                {
                                    BlockTable bt = (BlockTable)trF.GetObject(db.BlockTableId, OpenMode.ForRead);
                                    BlockTableRecord ms = (BlockTableRecord)trF.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                                    CollectTrayAndAccessoriesToErase(trF, ms, flatId, fA, fB, eraseFlat);
                                    trF.Commit();
                                }
                                RouteCableTrayAlongPointsInternal(doc, new List<Point3d> { farFlat, exactPortPt }, pFlat, eraseFlat, null, false);
                            }

                            // 3) Nối đáy Trục đứng với Máng áp tường bằng Co vuông áp tường (NTT_WallElbow90) hoặc Tê áp tường (NTT_WallTee)
                            string riserHandleHex = riserId.Handle.ToString();
                            string wallMsg;
                            bool okConn = ConnectWallTraysFromStudio(doc, riserHandleHex, wallHandleHex, out wallMsg);
                            ed.WriteMessage(string.Format(
                                "\n[FI — TMC] Đã nối Máng phẳng (EL {0}) ↔ Máng áp tường (EL {1}) qua Co đứng + Trục đứng + Phụ kiện áp tường (0.00mm)! {2}\n",
                                FormatElevMeters(flatSeg.Z1Mm), FormatElevMeters(wallSeg.Z1Mm), wallMsg ?? ""));
                            if (okConn) anyDone = true;
                        }
                    }

                    curId1 = ObjectId.Null;
                    continue;
                }

                if (Math.Abs(seg1.Z1Mm - seg2.Z1Mm) > 25.0)
                {
                    ed.WriteMessage(string.Format(
                        "\n[FI — TMC] 2 đoạn máng KHÁC CAO ĐỘ (EL {0} ≠ EL {1}) -> Hãy dùng lệnh NTTTMCZ để nối chuyển cao độ Z!\n",
                        FormatElevMeters(seg1.Z1Mm), FormatElevMeters(seg2.Z1Mm)));
                    curId1 = ObjectId.Null;
                    continue;
                }

                Point3d a1 = new Point3d(seg1.StartX, seg1.StartY, 0.0);
                Point3d a2 = new Point3d(seg1.EndX, seg1.EndY, 0.0);
                Point3d b1 = new Point3d(seg2.StartX, seg2.StartY, 0.0);
                Point3d b2 = new Point3d(seg2.EndX, seg2.EndY, 0.0);
                Vector3d d1 = (a2 - a1).Length > 1.0 ? (a2 - a1).GetNormal() : Vector3d.XAxis;
                Vector3d d2 = (b2 - b1).Length > 1.0 ? (b2 - b1).GetNormal() : Vector3d.XAxis;
                Vector3d n1 = new Vector3d(-d1.Y, d1.X, 0.0);
                Point3d m1 = a1 + (a2 - a1) * 0.5;
                Point3d m2 = b1 + (b2 - b1) * 0.5;

                double parallelDot = Math.Abs(d1.DotProduct(d2));
                bool sameWidth = Math.Abs(seg1.WidthMm - seg2.WidthMm) <= 5.0;
                bool sameHeight = Math.Abs(seg1.HeightMm - seg2.HeightMm) <= 5.0;

                if (parallelDot >= 0.985)
                {
                    // Song song hoặc thẳng hàng
                    double latOff = Math.Abs((m2 - m1).DotProduct(n1));
                    if (latOff <= 25.0)
                    {
                        if (sameWidth && sameHeight)
                        {
                            // TRƯỜNG HỢP 1: Thẳng hàng cùng cỡ -> Gộp liền thành 1 đoạn duy nhất!
                            if (MergeTwoCollinearTraysCore(doc, curId1, seg1, curId2, seg2, true))
                                anyDone = true;
                        }
                        else
                        {
                            // TRƯỜNG HỢP 2: Thẳng hàng lệch cỡ -> Chèn Côn thu 300mm (cổ >= 100mm) + cắt/kéo 2 đoạn khít 0.00mm
                            Point3d near1 = (a1.DistanceTo(m2) <= a2.DistanceTo(m2)) ? a1 : a2;
                            Point3d far1 = (near1 == a1) ? a2 : a1;
                            Point3d near2 = (b1.DistanceTo(m1) <= b2.DistanceTo(m1)) ? b1 : b2;
                            Point3d far2 = (near2 == b1) ? b2 : b1;

                            Vector3d axis = (m2 - m1).Length > 1.0 ? (m2 - m1).GetNormal() : d1;
                            Point3d midGap = near1 + (near2 - near1) * 0.5;
                            const double redLen = 300.0;
                            Point3d redEntry = midGap - axis * (redLen * 0.5);
                            Point3d redExit = midGap + axis * (redLen * 0.5);

                            if (far1.DistanceTo(redEntry) < 30.0 || far2.DistanceTo(redExit) < 30.0)
                            {
                                ed.WriteMessage("\n[FI — TMC] Đoạn máng quá ngắn để chèn Côn thu 300mm!\n");
                            }
                            else
                            {
                                List<ObjectId> erase1 = new List<ObjectId>();
                                List<ObjectId> erase2 = new List<ObjectId>();
                                using (DocumentLock dl = doc.LockDocument())
                                using (Transaction tr = db.TransactionManager.StartTransaction())
                                {
                                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                                    CollectTrayAndAccessoriesToErase(tr, ms, curId1, a1, a2, erase1);
                                    CollectTrayAndAccessoriesToErase(tr, ms, curId2, b1, b2, erase2);
                                    tr.Commit();
                                }

                                CableTrayParams p1 = CloneTrayParamsFromInfo(seg1, fb);
                                CableTrayParams p2 = CloneTrayParamsFromInfo(seg2, fb);
                                CableTrayReducerDialog fiDlg = new CableTrayReducerDialog(
                                    seg1.WidthMm, seg1.HeightMm, seg2.WidthMm, seg2.HeightMm, TmcReducerAlign.Symmetric,
                                    GetTmcTypeShortVi(p1.Type), FormatElevMeters(seg1.Z1Mm), "MEP_ELEC_TMC", true);
                                bool? fiOk = Application.ShowModalWindow(fiDlg);
                                if (fiOk == true)
                                {
                                    TmcReducerAlign fiAlign = fiDlg.SelectedAlign;
                                    _lastReducerAlign = fiAlign;
                                    Vector3d fiLeftNorm = new Vector3d(-axis.Y, axis.X, 0.0);
                                    double fiLatShift = (fiAlign == TmcReducerAlign.Left)
                                        ? ((seg1.WidthMm - seg2.WidthMm) * 0.5)
                                        : ((fiAlign == TmcReducerAlign.Right) ? (-(seg1.WidthMm - seg2.WidthMm) * 0.5) : 0.0);
                                    Point3d fiRedExit = redExit + fiLeftNorm * fiLatShift;
                                    Point3d fiFar2 = far2 + fiLeftNorm * fiLatShift;
                                    using (TmcAutoEraseService.BeginInternalScope())
                                    {
                                        RouteCableTrayAlongPointsInternal(doc, new List<Point3d> { far1, redEntry }, p1, erase1, null, false);
                                        RouteCableTrayAlongPointsInternal(doc, new List<Point3d> { fiRedExit, fiFar2 }, p2, erase2, null, false);
                                        InsertTmcReducerAtPoint(doc, redEntry, axis, p1, seg1.WidthMm, seg2.WidthMm, seg1.HeightMm, seg2.HeightMm, fiAlign);
                                    }
                                    string redDesc = (Math.Abs(seg1.HeightMm - seg2.HeightMm) > 1.0)
                                        ? string.Format("{0:0}/{1:0}Wx{2:0}/{3:0}H", seg1.WidthMm, seg2.WidthMm, seg1.HeightMm, seg2.HeightMm)
                                        : string.Format("{0:0}→{1:0}mm", seg1.WidthMm, seg2.WidthMm);
                                    string alignVi = (fiAlign == TmcReducerAlign.Left) ? " lệch trái" : (fiAlign == TmcReducerAlign.Right ? " lệch phải" : "");
                                    ed.WriteMessage(string.Format(
                                        "\n[FI — TMC] Đã chèn Côn thu{0} {1} (L=300mm, phẳng đáy BOP) nối khít 0.00mm 2 đoạn máng!\n",
                                        alignVi, redDesc));
                                    anyDone = true;
                                }
                            }
                        }
                    }
                    else
                    {
                        // TRƯỜNG HỢP 5A: Song song lệch cỡ & THẲNG MÉP (Trái hoặc Phải) -> Tự động chèn Côn thu lệch trái / lệch phải 300mm!
                        Point3d near1 = (a1.DistanceTo(m2) <= a2.DistanceTo(m2)) ? a1 : a2;
                        Point3d far1 = (near1 == a1) ? a2 : a1;
                        Point3d near2 = (b1.DistanceTo(m1) <= b2.DistanceTo(m1)) ? b1 : b2;
                        Point3d far2 = (near2 == b1) ? b2 : b1;

                        Vector3d runDir = (near1 - far1).Length > 1.0 ? (near1 - far1).GetNormal() : d1;
                        Vector3d latNorm = new Vector3d(-runDir.Y, runDir.X, 0.0);
                        double signedLat = (near2 - near1).DotProduct(latNorm);
                        double absLat = Math.Abs(signedLat);
                        double expectEcc = (seg1.WidthMm - seg2.WidthMm) * 0.5;
                        bool isFlushLeft = !sameWidth && Math.Abs(signedLat - expectEcc) <= 35.0;
                        bool isFlushRight = !sameWidth && Math.Abs(signedLat + expectEcc) <= 35.0;
                        if (isFlushLeft || isFlushRight)
                        {
                            TmcReducerAlign eccAlign = isFlushLeft ? TmcReducerAlign.Left : TmcReducerAlign.Right;
                            const double redLen = 300.0;
                            double alongMid = ((near2 - near1).DotProduct(runDir)) * 0.5;
                            Point3d redEntry = near1 + runDir * (alongMid - redLen * 0.5);
                            Point3d redExit = redEntry + runDir * redLen + latNorm * (isFlushLeft ? expectEcc : -expectEcc);

                            if (far1.DistanceTo(redEntry) >= 30.0 && far2.DistanceTo(redExit) >= 30.0)
                            {
                                List<ObjectId> erase1 = new List<ObjectId>();
                                List<ObjectId> erase2 = new List<ObjectId>();
                                using (DocumentLock dl = doc.LockDocument())
                                using (Transaction tr = db.TransactionManager.StartTransaction())
                                {
                                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                                    CollectTrayAndAccessoriesToErase(tr, ms, curId1, a1, a2, erase1);
                                    CollectTrayAndAccessoriesToErase(tr, ms, curId2, b1, b2, erase2);
                                    tr.Commit();
                                }
                                CableTrayParams p1 = CloneTrayParamsFromInfo(seg1, fb);
                                CableTrayParams p2 = CloneTrayParamsFromInfo(seg2, fb);
                                CableTrayReducerDialog fiEccDlg = new CableTrayReducerDialog(
                                    seg1.WidthMm, seg1.HeightMm, seg2.WidthMm, seg2.HeightMm, eccAlign,
                                    GetTmcTypeShortVi(p1.Type), FormatElevMeters(seg1.Z1Mm), "MEP_ELEC_TMC", true);
                                bool? fiEccOk = Application.ShowModalWindow(fiEccDlg);
                                if (fiEccOk == true)
                                {
                                    TmcReducerAlign chosenAlign = fiEccDlg.SelectedAlign;
                                    _lastReducerAlign = chosenAlign;
                                    double selShift = (chosenAlign == TmcReducerAlign.Left) ? expectEcc
                                        : (chosenAlign == TmcReducerAlign.Right ? -expectEcc : 0.0);
                                    Point3d selRedExit = redEntry + runDir * redLen + latNorm * selShift;
                                    Point3d selFar2 = selRedExit + runDir * (far2 - selRedExit).DotProduct(runDir);
                                    using (TmcAutoEraseService.BeginInternalScope())
                                    {
                                        RouteCableTrayAlongPointsInternal(doc, new List<Point3d> { far1, redEntry }, p1, erase1, null, false);
                                        RouteCableTrayAlongPointsInternal(doc, new List<Point3d> { selRedExit, selFar2 }, p2, erase2, null, false);
                                        InsertTmcReducerAtPoint(doc, redEntry, runDir, p1, seg1.WidthMm, seg2.WidthMm, seg1.HeightMm, seg2.HeightMm, chosenAlign);
                                    }
                                    string alignVi = (chosenAlign == TmcReducerAlign.Left) ? "lệch trái" : (chosenAlign == TmcReducerAlign.Right ? "lệch phải" : "đồng tâm");
                                    ed.WriteMessage(string.Format(
                                        "\n[FI — TMC] Đã chèn Côn thu {0} {1:0}/{2:0}W (L=300mm) nối khít 0.00mm!\n",
                                        alignVi, seg1.WidthMm, seg2.WidthMm));
                                    anyDone = true;
                                }
                                continue;
                            }
                        }

                        // TRƯỜNG HỢP 5B: Song song lệch trục -> Đá chữ Z bằng 2 Co 45° + đoạn chéo!
                        double alongGap = (near2 - near1).DotProduct(runDir);
                        double diagRun = Math.Max(absLat, 100.0);
                        double midAlong = alongGap * 0.5;
                        Point3d k1 = near1 + runDir * (midAlong - diagRun * 0.5);
                        Point3d k2 = near1 + runDir * (midAlong + diagRun * 0.5) + latNorm * signedLat;

                        // Giữ far2 chiếu chuẩn lên đường thẳng của k2
                        Point3d far2Aligned = k2 + runDir * (far2 - k2).DotProduct(runDir);

                        List<ObjectId> eraseAll = new List<ObjectId>();
                        using (DocumentLock dl = doc.LockDocument())
                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                            CollectTrayAndAccessoriesToErase(tr, ms, curId1, a1, a2, eraseAll);
                            CollectTrayAndAccessoriesToErase(tr, ms, curId2, b1, b2, eraseAll);
                            tr.Commit();
                        }

                        CableTrayParams pZ = CloneTrayParamsFromInfo(seg1, fb);
                        using (TmcAutoEraseService.BeginInternalScope())
                        {
                            RouteCableTrayAlongPointsInternal(doc, new List<Point3d> { far1, k1, k2, far2Aligned }, pZ, eraseAll, null, false);
                        }
                        ed.WriteMessage(string.Format(
                            "\n[FI — TMC] Đã nối 2 máng song song lệch trục (ΔY={0:0}mm) bằng 2 Co 45° chữ Z!\n", absLat));
                        anyDone = true;
                    }
                }
                else
                {
                    // Giao nhau (Vuông góc hoặc lệch góc)
                    Point3d interPt;
                    if (!TryIntersect2DLines(a1, d1, b1, d2, out interPt))
                    {
                        ed.WriteMessage("\n[FI — TMC] Không tìm thấy giao điểm hợp lệ giữa 2 đoạn máng!\n");
                        curId1 = ObjectId.Null;
                        continue;
                    }

                    double len1 = a1.DistanceTo(a2);
                    double len2 = b1.DistanceTo(b2);
                    double t1 = (interPt - a1).DotProduct(d1);
                    double t2 = (interPt - b1).DotProduct(d2);
                    double margin1 = seg2.WidthMm * 0.5 + 180.0;
                    double margin2 = seg1.WidthMm * 0.5 + 180.0;
                    bool inside1 = (t1 > margin1 && t1 < len1 - margin1);
                    bool inside2 = (t2 > margin2 && t2 < len2 - margin2);

                    if ((inside1 ^ inside2) && (inside1 ? hit1 != null : hit2 != null))
                    {
                        // TRƯỜNG HỢP 4: Đâm giữa thân -> Cắt đôi máng chính + Chèn Tê (khít 0.00mm cả 3 miệng!)
                        DetectedMainTrayHit mainHit = inside1 ? hit1 : hit2;
                        ObjectId branchId = inside1 ? curId2 : curId1;
                        CableTrayXDataInfo branchSeg = inside1 ? seg2 : seg1;
                        Point3d bp1 = inside1 ? b1 : a1;
                        Point3d bp2 = inside1 ? b2 : a2;
                        Point3d branchFar = (bp1.DistanceTo(interPt) >= bp2.DistanceTo(interPt)) ? bp1 : bp2;

                        Vector3d mainDir = mainHit.MainDir;
                        Vector3d mainNorm = new Vector3d(-mainDir.Y, mainDir.X, 0.0);
                        double sideSign = (branchFar - interPt).DotProduct(mainNorm) >= 0.0 ? 1.0 : -1.0;
                        Vector3d branchDir = mainNorm * sideSign;

                        mainHit.TeeCenter = interPt;
                        mainHit.ProjectedAlong = (interPt - mainHit.MainStart).DotProduct(mainDir);
                        CableTrayParams pBranch = CloneTrayParamsFromInfo(branchSeg, fb);

                        Point3d branchMouth;
                        double actualBranchW;
                        bool teeOk = false;
                        using (TmcAutoEraseService.BeginInternalScope())
                        {
                            teeOk = InsertBranchTeeAndSplitMainRun(doc, mainHit, branchDir, pBranch, out branchMouth, out actualBranchW);
                            if (teeOk)
                            {
                                List<ObjectId> eraseBranch = new List<ObjectId>();
                                using (DocumentLock dl = doc.LockDocument())
                                using (Transaction tr = db.TransactionManager.StartTransaction())
                                {
                                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                                    CollectTrayAndAccessoriesToErase(tr, ms, branchId, bp1, bp2, eraseBranch);
                                    tr.Commit();
                                }
                                Point3d farAligned = branchMouth + branchDir * (branchFar - branchMouth).DotProduct(branchDir);
                                if (farAligned.DistanceTo(branchMouth) >= 30.0)
                                {
                                    RouteCableTrayAlongPointsInternal(doc, new List<Point3d> { branchMouth, farAligned }, pBranch, eraseBranch, null, false);
                                }
                            }
                        }
                        if (teeOk)
                        {
                            ed.WriteMessage(string.Format(
                                "\n[FI — TMC] Đã cắt đôi máng chính {0:0} & chèn Tê nhánh {1:0} khít 0.00mm!\n",
                                mainHit.MainWidth, pBranch.WidthMm));
                            anyDone = true;
                        }
                    }
                    else
                    {
                        // TRƯỜNG HỢP 3: Góc L (90° / 45°) -> Tự kéo/cắt 2 đầu và chèn Co chuẩn ElbowStyle (cổ >= 100mm)
                        Point3d far1 = (a1.DistanceTo(interPt) >= a2.DistanceTo(interPt)) ? a1 : a2;
                        Point3d far2 = (b1.DistanceTo(interPt) >= b2.DistanceTo(interPt)) ? b1 : b2;

                        if (far1.DistanceTo(interPt) < 100.0 || far2.DistanceTo(interPt) < 100.0)
                        {
                            ed.WriteMessage("\n[FI — TMC] Giao điểm quá gần đầu xa của đoạn máng!\n");
                        }
                        else
                        {
                            List<ObjectId> eraseAll = new List<ObjectId>();
                            using (DocumentLock dl = doc.LockDocument())
                            using (Transaction tr = db.TransactionManager.StartTransaction())
                            {
                                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                                CollectTrayAndAccessoriesToErase(tr, ms, curId1, a1, a2, eraseAll);
                                CollectTrayAndAccessoriesToErase(tr, ms, curId2, b1, b2, eraseAll);
                                tr.Commit();
                            }

                            CableTrayParams pCorner = CloneTrayParamsFromInfo(seg1, fb);
                            using (TmcAutoEraseService.BeginInternalScope())
                            {
                                RouteCableTrayAlongPointsInternal(doc, new List<Point3d> { far1, interPt, far2 }, pCorner, eraseAll, null, false);
                            }
                            ed.WriteMessage(string.Format(
                                "\n[FI — TMC] Đã nối góc 2 đoạn máng {0:0}x{1:0} bằng Co chuẩn (khít 0.00mm)!\n",
                                pCorner.WidthMm, pCorner.HeightMm));
                            anyDone = true;
                        }
                    }
                }

                curId1 = ObjectId.Null;
            }

            return anyDone;
        }

        #endregion
    }
}
