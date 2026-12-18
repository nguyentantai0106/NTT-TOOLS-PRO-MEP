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
        public const string LayerSteelRigid = "MEP_ELEC_STEEL_CONDUIT";
        public const string LayerSteelFmc = "MEP_ELEC_STEEL_FMC";
        public const string LayerSteelFit = "MEP_ELEC_STEEL_FITTING";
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

        public static string GetSteelConduitLibraryPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string bundlePath = Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thư Viện\Điện\Ống thép luồn dây điện");
            if (Directory.Exists(bundlePath)) return bundlePath;

            try
            {
                string asmLoc = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(asmLoc))
                {
                    string dir = Path.GetDirectoryName(asmLoc);
                    string p1 = Path.Combine(dir, @"Thư Viện\Điện\Ống thép luồn dây điện");
                    if (Directory.Exists(p1)) return p1;
                }
            }
            catch { }

            string devPath = @"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\Thư Viện\Điện\Ống thép luồn dây điện";
            if (Directory.Exists(devPath)) return devPath;

            return bundlePath;
        }

        private static string GetPipeLayer(ConduitParams p)
        {
            if (p != null && p.IsSteel)
                return (p.Kind == ConduitKind.Flex) ? LayerSteelFmc : LayerSteelRigid;
            return (p != null && p.Kind == ConduitKind.Flex) ? LayerConduitFlex : LayerConduitRigid;
        }

        private static string GetFitLayer(ConduitParams p)
        {
            return (p != null && p.IsSteel) ? LayerSteelFit : LayerConduitFit;
        }

        private static string GetStraightPipeBlockName(ConduitParams p, int d)
        {
            if (p != null && p.IsSteel)
            {
                if (p.Kind == ConduitKind.Flex) return "NTT_FMC_Thang_D" + d;
                return (p.Material == ConduitMaterial.SteelImc) ? ("NTT_IMC_OngThang_D" + d) : ("NTT_EMT_OngThang_D" + d);
            }
            return (p != null && p.Kind == ConduitKind.Flex) ? ("NTT_RuotGa_Thang_D" + d) : ("NTT_OngCung_D" + d);
        }

        private static string GetCouplingBlockName(ConduitParams p, int d)
        {
            if (p != null && p.Material == ConduitMaterial.SteelEmt) return "NTT_EMT_KhopNoi_D" + d;
            if (p != null && p.Material == ConduitMaterial.SteelImc) return "NTT_IMC_KhopNoiRen_D" + d;
            return "NTT_MangSong_D" + d;
        }

        private static string GetClampBlockName(ConduitParams p, int d)
        {
            if (p != null && p.IsSteel)
            {
                if (p.ClampKind == ConduitClampKind.HangerSki) return "NTT_Thep_KepTreoTy_D" + d;
                if (p.ClampKind == ConduitClampKind.Omega) return "NTT_Thep_KepOmega_D" + d;
                return "NTT_Thep_KepC_D" + d;
            }
            return (p != null && p.ClampKind == ConduitClampKind.Omega) ? ("NTT_KepOng_Omega_D" + d) : ("NTT_KepOng_C_D" + d);
        }

        private static string GetBoxConnectorBlockName(ConduitParams p, int d)
        {
            if (p != null && p.IsSteel)
            {
                if (p.Kind == ConduitKind.Flex) return "NTT_FMC_DauNoiHop_D" + d;
                return (p.Material == ConduitMaterial.SteelImc) ? ("NTT_IMC_DauNoiHop_D" + d) : ("NTT_EMT_DauNoiHop_D" + d);
            }
            return (p != null && p.Kind == ConduitKind.Flex) ? ("NTT_DauNoiRuotGa_D" + d) : ("NTT_DauNoiRen_D" + d);
        }

        private static string GetJoinerBlockName(ConduitParams p, int d)
        {
            if (p != null && p.Material == ConduitMaterial.SteelEmt) return "NTT_EMT_NoiFMC_D" + d;
            if (p != null && p.Material == ConduitMaterial.SteelImc) return "NTT_IMC_NoiFMC_D" + d;
            return "NTT_NoiCungRuotGa_D" + d;
        }

        private static string GetRoundBoxBlockName(bool isSteel, string variant, int d)
        {
            return isSteel
                ? ("NTT_Thep_BoxTron_" + variant + "_D" + d)
                : ("NTT_BoxChiaNga_" + variant + "_D" + d);
        }

        private static string GetPipeLabelPrefix(ConduitParams p)
        {
            if (p != null && p.IsSteel)
            {
                if (p.Kind == ConduitKind.Flex) return "FMC";
                return (p.Material == ConduitMaterial.SteelImc) ? "IMC" : "EMT";
            }
            return (p != null && p.Kind == ConduitKind.Flex) ? "FLEX" : "PVC";
        }

        private static string GetPipeDisplayTitle(ConduitParams p)
        {
            if (p != null && p.IsSteel)
            {
                if (p.Kind == ConduitKind.Flex) return "RUỘT GÀ LÕI THÉP";
                return (p.Material == ConduitMaterial.SteelImc) ? "ỐNG THÉP IMC" : "ỐNG THÉP EMT";
            }
            return (p != null && p.Kind == ConduitKind.Flex) ? "RUỘT GÀ" : "ỐNG CỨNG uPVC";
        }

        public static void PublishActiveParams(ConduitParams p)
        {
            if (p == null) return;
            try
            {
                string packed = string.Format(CultureInfo.InvariantCulture,
                    "CDT|{0}|{1}|{2}|{3}|{4}|{5:F3}|{6:F3}|{7}|{8}|{9}|{10:F2}|{11}",
                    (int)p.Kind,
                    ConduitParams.NormalizeDiameterForMaterial(p.DiameterMm, p.Material),
                    (int)p.JunctionMode,
                    (int)p.ClampKind,
                    (p.ElevationText ?? "+3.20m").Replace("|", "/").Trim(),
                    p.ClampSpacingM > 0.2 ? p.ClampSpacingM : 1.2,
                    p.StickLengthM > 0.5 ? p.StickLengthM : (p.IsSteel ? 3.05 : 2.92),
                    p.InsertCouplings ? 1 : 0,
                    p.InsertClamps ? 1 : 0,
                    p.AddAnnotations ? 1 : 0,
                    p.TextHeightMm > 0.5 ? p.TextHeightMm : 200.0,
                    (int)p.Material);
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
            int matVal;
            if (parts.Length >= 13 && int.TryParse(parts[12], out matVal))
                p.Material = (ConduitMaterial)matVal;
            p.DiameterMm = ConduitParams.NormalizeDiameterForMaterial(p.DiameterMm, p.Material);
            return p;
        }

        private static string StripMTextHeightOverrides(string contents)
        {
            if (string.IsNullOrEmpty(contents)) return contents;
            return Regex.Replace(contents, @"\\H[0-9.,]+[xX]?;", "", RegexOptions.IgnoreCase);
        }

        private static bool IsConduitAnnotationText(Entity ent)
        {
            if (ent == null) return false;
            if (string.Equals(ent.Layer, LayerConduitText, StringComparison.OrdinalIgnoreCase))
                return true;

            ConduitKind xk; int xd; string xe; double xl;
            if (TryReadConduitXData(ent, out xk, out xd, out xe, out xl))
                return true;

            string rawText = null;
            MText mt = ent as MText;
            if (mt != null) rawText = mt.Text;
            else
            {
                DBText dt = ent as DBText;
                if (dt != null) rawText = dt.TextString;
            }

            if (!string.IsNullOrWhiteSpace(rawText))
            {
                string u = rawText.Trim().ToUpperInvariant();
                if (u.StartsWith("PVC Ø") || u.StartsWith("FLEX Ø") ||
                    u.StartsWith("EMT Ø") || u.StartsWith("IMC Ø") || u.StartsWith("FMC Ø") ||
                    u.StartsWith("LÊN Ø") || u.StartsWith("XUỐNG Ø") ||
                    u.StartsWith("ĐÁ Z"))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Cập nhật cỡ chữ ghi chú trên bản vẽ:
        /// - Khi người dùng chọn sẵn hoặc quét chọn (interactivePick): hỗ trợ MỌI MText, DBText, MLeader và Attribute trong Block (không giới hạn layer).
        /// - Khi không chọn vùng (áp dụng toàn bản vẽ): cập nhật toàn bộ nhãn Ống Điện đã xuất (MEP_ELEC_CONDUIT_TEXT / XData / PVC Ø / FLEX Ø / LÊN / XUỐNG / ĐÁ Z).
        /// Tự động xóa mã ghi đè chiều cao \H...; bên trong MText để 100% chữ đổi cỡ đúng thực tế.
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
                    pso.MessageForAdding = string.Format(
                        "\n[CỠ CHỮ {0:0.#}mm] Quét chọn BẤT KỲ chữ/nhãn/MLeader/Block nào cần đổi cỡ (hoặc ENTER áp dụng TOÀN BỘ nhãn Ống Điện): ",
                        textHeightMm);
                    TypedValue[] filterVals = new TypedValue[]
                    {
                        new TypedValue((int)DxfCode.Start, "MTEXT,TEXT,MULTILEADER,INSERT")
                    };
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
                        if (ent == null) continue;

                        bool isConduitLbl = IsConduitAnnotationText(ent);
                        if (!useSelection && !isConduitLbl)
                            continue;

                        if (ent is MText)
                        {
                            ent.UpgradeOpen();
                            MText mt = (MText)ent;
                            // Chỉ khóa đáy BottomCenter cho nhãn ống điện dọc thân ống để không đè vào ống; chữ tự do khác giữ nguyên Attachment gốc
                            if (isConduitLbl && mt.Attachment != AttachmentPoint.BottomCenter && mt.Attachment != AttachmentPoint.MiddleLeft)
                            {
                                Vector3d upDir = new Vector3d(-Math.Sin(mt.Rotation), Math.Cos(mt.Rotation), 0.0);
                                double oldH = mt.TextHeight;
                                if (mt.Attachment == AttachmentPoint.MiddleCenter || mt.Attachment == AttachmentPoint.MiddleRight)
                                    mt.Location = mt.Location - upDir * (oldH * 0.5);
                                else if (mt.Attachment == AttachmentPoint.TopCenter || mt.Attachment == AttachmentPoint.TopLeft || mt.Attachment == AttachmentPoint.TopRight)
                                    mt.Location = mt.Location - upDir * oldH;
                                mt.Attachment = AttachmentPoint.BottomCenter;
                            }
                            string cleaned = StripMTextHeightOverrides(mt.Contents);
                            if (!string.Equals(cleaned, mt.Contents, StringComparison.Ordinal))
                                mt.Contents = cleaned;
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
                        else if (useSelection && ent is MLeader)
                        {
                            try
                            {
                                ent.UpgradeOpen();
                                MLeader ml = (MLeader)ent;
                                ml.TextHeight = textHeightMm;
                                if (ml.ContentType == ContentType.MTextContent && ml.MText != null)
                                {
                                    MText mlMt = ml.MText;
                                    string cleanedMl = StripMTextHeightOverrides(mlMt.Contents);
                                    if (!string.Equals(cleanedMl, mlMt.Contents, StringComparison.Ordinal))
                                        mlMt.Contents = cleanedMl;
                                    mlMt.TextHeight = textHeightMm;
                                    ml.MText = mlMt;
                                }
                                updated++;
                            }
                            catch { }
                        }
                        else if (useSelection && ent is BlockReference)
                        {
                            BlockReference br = (BlockReference)ent;
                            if (br.AttributeCollection != null && br.AttributeCollection.Count > 0)
                            {
                                foreach (ObjectId attId in br.AttributeCollection)
                                {
                                    if (!attId.IsValid || attId.IsErased) continue;
                                    AttributeReference ar = tr.GetObject(attId, OpenMode.ForRead) as AttributeReference;
                                    if (ar == null || ar.Invisible) continue;
                                    ar.UpgradeOpen();
                                    ar.Height = textHeightMm;
                                    updated++;
                                }
                            }
                        }
                    }
                    tr.Commit();
                }

                try { db.TransactionManager.QueueForGraphicsFlush(); } catch { }
            }

            if (updated > 0)
            {
                try { ed.Regen(); } catch { }
                ed.WriteMessage(string.Format("\n[CỠ CHỮ] ✓ Đã cập nhật cỡ chữ {0:0.#}mm cho {1} đối tượng chữ trên bản vẽ!\n", textHeightMm, updated));
            }
            else if (interactivePick)
            {
                ed.WriteMessage("\n[CỠ CHỮ] Không tìm thấy đối tượng chữ nào để cập nhật.\n");
            }
            return updated;
        }

        private static void EnsureLayer(Database db, Transaction tr, string layerName, short colorIndex)
        {
            CadHelper.EnsureLayer(db, tr, layerName, colorIndex);
        }

        private static void EnsureAllConduitLayers(Database db, Transaction tr)
        {
            EnsureLayer(db, tr, LayerConduitRigid, 2);
            EnsureLayer(db, tr, LayerConduitFit, 3);
            EnsureLayer(db, tr, LayerConduitFlex, 4);
            EnsureLayer(db, tr, LayerSteelRigid, 4);
            EnsureLayer(db, tr, LayerSteelFmc, 130);
            EnsureLayer(db, tr, LayerSteelFit, 3);
            EnsureLayer(db, tr, LayerConduitCenter, 8);
            EnsureLayer(db, tr, LayerConduitText, 7);
        }

        private static void EnsureRegApp(Database db, Transaction tr, string appName)
        {
            CadHelper.EnsureRegApp(db, tr, appName);
        }

        private static string _currentRouteId = null;

        private static void StampConduitXData(Database db, Transaction tr, Entity ent, ConduitParams p, double lengthMm, string extraSuffix = null)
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
                if (!string.IsNullOrEmpty(extraSuffix))
                    payload += "|" + extraSuffix;
                if (p.Material == ConduitMaterial.SteelEmt && payload.IndexOf("|MAT:", StringComparison.Ordinal) < 0)
                    payload += "|MAT:EMT";
                else if (p.Material == ConduitMaterial.SteelImc && payload.IndexOf("|MAT:", StringComparison.Ordinal) < 0)
                    payload += "|MAT:IMC";
                if (!string.IsNullOrEmpty(_currentRouteId) && payload.IndexOf("|RT:", StringComparison.Ordinal) < 0)
                    payload += "|RT:" + _currentRouteId;
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, ConduitXDataAppName),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    ent.XData = rb;
                }
            }
            catch { }
        }

        internal static bool TryReadConduitRouteId(Entity ent, out string routeId)
        {
            routeId = null;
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
                            for (int i = 7; i < parts.Length; i++)
                            {
                                if (parts[i].StartsWith("RT:") && parts[i].Length > 3)
                                {
                                    routeId = parts[i].Substring(3);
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

        internal static bool TryReadConduitMaterial(Entity ent, out ConduitMaterial mat)
        {
            mat = ConduitMaterial.Pvc;
            if (ent == null) return false;
            try
            {
                using (ResultBuffer rb = ent.GetXDataForApplication(ConduitXDataAppName))
                {
                    if (rb != null)
                    {
                        foreach (TypedValue tv in rb)
                        {
                            if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                            {
                                string s = tv.Value.ToString();
                                if (s.IndexOf("|MAT:IMC", StringComparison.OrdinalIgnoreCase) >= 0) { mat = ConduitMaterial.SteelImc; return true; }
                                if (s.IndexOf("|MAT:EMT", StringComparison.OrdinalIgnoreCase) >= 0) { mat = ConduitMaterial.SteelEmt; return true; }
                            }
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        internal static void UpdateConduitRouteIdOnEntity(Database db, Transaction tr, Entity ent, string newRouteId)
        {
            if (db == null || tr == null || ent == null || string.IsNullOrEmpty(newRouteId)) return;
            try
            {
                string existingPayload = null;
                using (ResultBuffer rb = ent.GetXDataForApplication(ConduitXDataAppName))
                {
                    if (rb != null)
                    {
                        foreach (TypedValue tv in rb)
                        {
                            if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                            {
                                string s = tv.Value.ToString();
                                if (s.StartsWith("CDT|")) { existingPayload = s; break; }
                            }
                        }
                    }
                }

                string updatedPayload;
                if (!string.IsNullOrEmpty(existingPayload))
                {
                    string[] parts = existingPayload.Split('|');
                    List<string> kept = new List<string>();
                    for (int i = 0; i < parts.Length; i++)
                    {
                        if (!parts[i].StartsWith("RT:")) kept.Add(parts[i]);
                    }
                    kept.Add("RT:" + newRouteId);
                    updatedPayload = string.Join("|", kept.ToArray());
                }
                else
                {
                    updatedPayload = "CDT|0|20|0|0|+3.20m|0.0|RT:" + newRouteId;
                }

                EnsureRegApp(db, tr, ConduitXDataAppName);
                ent.UpgradeOpen();
                using (ResultBuffer newRb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, ConduitXDataAppName),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, updatedPayload)))
                {
                    ent.XData = newRb;
                }
            }
            catch { }
        }

        internal static bool TryReadConduitRunMetaInternal(Entity ent, out string runId, out bool isCenter, out bool capStart, out bool capEnd)
        {
            return TryReadConduitRunMeta(ent, out runId, out isCenter, out capStart, out capEnd);
        }

        internal static bool TryReadConduitXDataInternal(Entity ent, out ConduitKind kind, out int diamMm, out string elevText, out double lenMm)
        {
            return TryReadConduitXData(ent, out kind, out diamMm, out elevText, out lenMm);
        }

        internal static string GetEffectiveBlockNameInternal(BlockReference br, Transaction tr)
        {
            return GetEffectiveBlockName(br, tr);
        }

        private static bool TryReadConduitRunMeta(Entity ent, out string runId, out bool isCenter, out bool capStart, out bool capEnd)
        {
            runId = null;
            isCenter = false;
            capStart = true;
            capEnd = true;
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
                            for (int i = 7; i < parts.Length; i++)
                            {
                                if (parts[i].StartsWith("RUN:"))
                                    runId = parts[i].Substring(4);
                                else if (parts[i] == "CENTER")
                                    isCenter = true;
                                else if (parts[i].StartsWith("CAP:") && parts[i].Length >= 6)
                                {
                                    capStart = (parts[i][4] == '1');
                                    capEnd = (parts[i][5] == '1');
                                }
                            }
                            return !string.IsNullOrEmpty(runId);
                        }
                    }
                }
            }
            catch { }
            return false;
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
            if (!File.Exists(filePath))
            {
                string steelDir = GetSteelConduitLibraryPath();
                string steelPath = Path.Combine(steelDir, blockName + ".dwg");
                if (File.Exists(steelPath)) filePath = steelPath;
                else return ObjectId.Null;
            }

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
            vd.SubEntityTraits.Color = (short)((p.Kind == ConduitKind.Flex || p.IsSteel) ? 4 : 2);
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

        internal class DetectedTmcEdgeHit
        {
            public Point3d CenterlinePt { get; set; }
            public Point3d OuterEdgePt { get; set; }
            public Vector3d MainNormal { get; set; }
            public Vector3d OutwardDir { get; set; }
            public string ElevationText { get; set; }
            public double MainWidth { get; set; }
            public double MainHeight { get; set; }
        }

        internal class CachedTmcSegment
        {
            public Point3d StartPt;
            public Vector3d Dir;
            public Vector3d Normal;
            public double LengthMm;
            public double WidthMm;
            public double HeightMm;
            public string ElevationText;
        }

        public static bool CanConduitConnectToTray(double conduitDiameterMm, double trayHeightMm, out double maxAllowedMm)
        {
            double h = trayHeightMm > 10.0 ? trayHeightMm : 100.0;
            maxAllowedMm = h * 0.5;
            return conduitDiameterMm <= maxAllowedMm + 0.01;
        }

        public static string ComputeTrayMidHeightElevationText(string trayElevText, double trayHeightMm)
        {
            double baseMm = 3200.0;
            double parsed;
            if (!string.IsNullOrEmpty(trayElevText) && TryParseElevationMm(trayElevText, out parsed))
                baseMm = parsed;
            double h = trayHeightMm > 10.0 ? trayHeightMm : 100.0;
            double midM = (baseMm + h * 0.5) / 1000.0;
            return string.Format(CultureInfo.InvariantCulture, "{0}{1:0.00}m", midM >= 0.0 ? "+" : "", midM);
        }

        private static bool AreConduitAndTraySameLevel(string trayElevText, double trayHeightMm, string conduitElevText)
        {
            if (string.IsNullOrEmpty(trayElevText)) return true;
            if (AreSameElevation(trayElevText, conduitElevText)) return true;
            double zTray, zCond;
            if (TryParseElevationMm(trayElevText, out zTray) && TryParseElevationMm(conduitElevText, out zCond))
            {
                double h = trayHeightMm > 10.0 ? trayHeightMm : 100.0;
                return Math.Abs(zCond - (zTray + h * 0.5)) <= 35.0 || (zCond >= zTray - 15.0 && zCond <= zTray + h + 15.0);
            }
            return false;
        }

        private static bool TryReadTmcElevationFromXData(Entity ent, out string elevText, out double widthMm, out double heightMm)
        {
            elevText = "";
            widthMm = 0.0;
            heightMm = 100.0;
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
                            if (parts.Length >= 4)
                            {
                                double parsedH;
                                if (double.TryParse(parts[3], NumberStyles.Any, CultureInfo.InvariantCulture, out parsedH) && parsedH > 10.0)
                                    heightMm = parsedH;
                            }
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

        private static bool IsHtoolsOrGenericTmcBlock(string upperBlockName)
        {
            if (string.IsNullOrEmpty(upperBlockName)) return false;
            if (upperBlockName.Contains("TEE") || upperBlockName.Contains("ELBOW") ||
                upperBlockName.Contains("GIADO") || upperBlockName.Contains("CROSS") ||
                upperBlockName.Contains("REDUCER") || upperBlockName.Contains("CONLECH") ||
                upperBlockName.Contains("SUPPORT") || upperBlockName.Contains("HANGER") ||
                upperBlockName.Contains("CUT-") || upperBlockName.Contains("CUT_") ||
                upperBlockName.Contains(" UP ") || upperBlockName.EndsWith(" UP") || upperBlockName.Contains("-UP") || upperBlockName.Contains("_UP") ||
                upperBlockName.Contains(" DOWN") || upperBlockName.Contains("-DOWN") || upperBlockName.Contains("_DOWN") ||
                upperBlockName.Contains(" 45 ") || upperBlockName.Contains("ELBOW Z") || upperBlockName.Contains("-Z-"))
                return false;

            return upperBlockName.Contains("CABLE_TRAY") ||
                   upperBlockName.Contains("CABLE TRAY") ||
                   upperBlockName.Contains("CABLETRAY") ||
                   upperBlockName.Contains("LADDER") ||
                   upperBlockName.Contains("TRUNKING") ||
                   upperBlockName.Contains("MANGCAP") ||
                   upperBlockName.Contains("MANG_CAP") ||
                   upperBlockName.Contains("MANG CAP") ||
                   upperBlockName.Contains("THANGCAP") ||
                   upperBlockName.Contains("THANG_CAP") ||
                   upperBlockName.Contains("THANG CAP") ||
                   upperBlockName.Contains("KHAYCAP") ||
                   upperBlockName.Contains("KHAY_CAP") ||
                   upperBlockName.Contains("KHAY CAP") ||
                   upperBlockName.StartsWith("HTS_TRAY") ||
                   upperBlockName.StartsWith("HTS_TMC");
        }

        private static bool TryReadTmcElevationAny(BlockReference br, Transaction tr, out string elevText, out double widthMm)
        {
            double ignoredH;
            return TryReadTmcElevationAny(br, tr, out elevText, out widthMm, out ignoredH);
        }

        private static bool TryReadTmcElevationAny(BlockReference br, Transaction tr, out string elevText, out double widthMm, out double heightMm)
        {
            if (TryReadTmcElevationFromXData(br, out elevText, out widthMm, out heightMm))
                return true;

            elevText = "";
            widthMm = 0.0;
            heightMm = 100.0;
            if (br == null) return false;

            // 1. Thử đọc cao độ từ XData của Htools / HTS nếu có
            try
            {
                using (ResultBuffer rb = br.XData)
                {
                    if (rb != null)
                    {
                        foreach (TypedValue tv in rb)
                        {
                            if (tv.Value == null) continue;
                            string s = tv.Value.ToString().Trim();
                            if (string.IsNullOrEmpty(s)) continue;
                            Match mEl = Regex.Match(s, @"(?:EL|CAODO|ELEV|Z)\s*[=:]?\s*([+-]?\d+(?:\.\d+)?)\s*(m|mm)?", RegexOptions.IgnoreCase);
                            if (mEl.Success)
                            {
                                double val;
                                if (double.TryParse(mEl.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out val))
                                {
                                    bool isMm = string.Equals(mEl.Groups[2].Value, "mm", StringComparison.OrdinalIgnoreCase) || Math.Abs(val) > 50.0;
                                    double meters = isMm ? (val / 1000.0) : val;
                                    elevText = string.Format(CultureInfo.InvariantCulture, "{0:+0.00;-0.00;0.00}m", meters);
                                    return true;
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            // 2. Thử đọc từ Attribute của block (nếu có tag EL / CAODO / ELEV)
            try
            {
                if (tr != null && br.AttributeCollection != null && br.AttributeCollection.Count > 0)
                {
                    foreach (ObjectId attId in br.AttributeCollection)
                    {
                        if (!attId.IsValid || attId.IsErased) continue;
                        AttributeReference ar = tr.GetObject(attId, OpenMode.ForRead) as AttributeReference;
                        if (ar == null || string.IsNullOrEmpty(ar.TextString)) continue;
                        string tag = (ar.Tag ?? "").ToUpperInvariant();
                        if (tag.Contains("EL") || tag.Contains("CAODO") || tag == "Z")
                        {
                            Match mNum = Regex.Match(ar.TextString, @"([+-]?\d+(?:\.\d+)?)");
                            if (mNum.Success)
                            {
                                double val;
                                if (double.TryParse(mNum.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out val))
                                {
                                    double meters = Math.Abs(val) > 50.0 ? (val / 1000.0) : val;
                                    elevText = string.Format(CultureInfo.InvariantCulture, "{0:+0.00;-0.00;0.00}m", meters);
                                    return true;
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            // 3. Fallback tọa độ Z thực tế của block (nếu có đặt cao độ Z != 0)
            try
            {
                if (Math.Abs(br.Position.Z) > 1.0)
                {
                    double meters = br.Position.Z / 1000.0;
                    elevText = string.Format(CultureInfo.InvariantCulture, "{0:+0.00;-0.00;0.00}m", meters);
                    return true;
                }
            }
            catch { }

            return false;
        }

        /// <summary>
        /// Trích xuất chính xác hình học thân thẳng (StartPt, Dir, Normal, LengthMm, WidthMm) của Block động TMC Htools
        /// từ BlockTableRecord thực tế (*U... sau khi kéo dãn) kết hợp DynamicBlockReferenceProperty & BlockTransform.
        /// </summary>
        private static bool TryExtractTmcGeometryFromBlock(
            BlockReference br,
            Transaction tr,
            out Point3d startPt,
            out Vector3d dir,
            out Vector3d normal,
            out double lengthMm,
            out double widthMm)
        {
            startPt = Point3d.Origin;
            dir = Vector3d.XAxis;
            normal = Vector3d.YAxis;
            lengthMm = 0.0;
            widthMm = 0.0;
            if (br == null || tr == null) return false;

            // Đọc gợi ý Width/Length từ DynamicBlockReferenceProperty (nếu có) để phân biệt đúng trục rộng/dài cả khi đoạn ngắn
            double dynWidth = 0.0;
            double dynLength = 0.0;
            try
            {
                if (br.IsDynamicBlock)
                {
                    DynamicBlockReferencePropertyCollection props = br.DynamicBlockReferencePropertyCollection;
                    if (props != null)
                    {
                        foreach (DynamicBlockReferenceProperty prop in props)
                        {
                            if (prop == null || prop.Value == null) continue;
                            double v;
                            if (prop.Value is double) v = (double)prop.Value;
                            else if (prop.Value is int) v = (int)prop.Value;
                            else if (!double.TryParse(prop.Value.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out v)) continue;
                            if (v <= 10.0) continue;

                            string pn = (prop.PropertyName ?? "").ToUpperInvariant();
                            if (pn.Contains("WIDTH") || pn.Contains("RONG") || pn == "W" || pn == "B")
                            {
                                dynWidth = v;
                            }
                            else if (pn.Contains("LENGTH") || pn.Contains("DAI") || pn.Contains("DISTANCE1") || pn == "DISTANCE" || pn == "L")
                            {
                                if (dynLength <= 0.0 || pn.Contains("LENGTH") || pn.Contains("DAI"))
                                    dynLength = v;
                            }
                        }
                    }
                }
            }
            catch { }

            // Đo bounding box cục bộ thực tế trong BlockTableRecord (*U... chứa hình học đã kéo dãn của Dynamic Block)
            bool hasBounds = false;
            double minX = double.MaxValue, maxX = double.MinValue;
            double minY = double.MaxValue, maxY = double.MinValue;
            try
            {
                BlockTableRecord btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                if (btr != null)
                {
                    foreach (ObjectId eid in btr)
                    {
                        if (!eid.IsValid || eid.IsErased) continue;
                        Entity ent = tr.GetObject(eid, OpenMode.ForRead) as Entity;
                        if (ent == null || !ent.Visible) continue;
                        if (ent is AttributeDefinition || ent is DBText || ent is MText || ent is DBPoint || ent is Xline || ent is Ray)
                            continue;
                        try
                        {
                            Extents3d ex = ent.GeometricExtents;
                            if (ex.MinPoint.X < minX) minX = ex.MinPoint.X;
                            if (ex.MaxPoint.X > maxX) maxX = ex.MaxPoint.X;
                            if (ex.MinPoint.Y < minY) minY = ex.MinPoint.Y;
                            if (ex.MaxPoint.Y > maxY) maxY = ex.MaxPoint.Y;
                            hasBounds = true;
                        }
                        catch { }
                    }
                }
            }
            catch { }

            if (!hasBounds || maxX <= minX + 1.0 || maxY <= minY + 1.0)
                return false;

            double scaleX = Math.Abs(br.ScaleFactors.X);
            double scaleY = Math.Abs(br.ScaleFactors.Y);
            if (scaleX < 1e-6) scaleX = 1.0;
            if (scaleY < 1e-6) scaleY = 1.0;

            double spanX = (maxX - minX) * scaleX;
            double spanY = (maxY - minY) * scaleY;

            // Xác định trục dọc của thân máng (mặc định trục dài hơn; nếu có dynWidth rõ ràng thì khớp theo dynWidth)
            bool alongX = (spanX >= spanY);
            if (dynWidth > 40.0)
            {
                double errWIfAlongX = Math.Abs(spanY - dynWidth);
                double errWIfAlongY = Math.Abs(spanX - dynWidth);
                if (errWIfAlongX < 25.0 && errWIfAlongX + 10.0 < errWIfAlongY) alongX = true;
                else if (errWIfAlongY < 25.0 && errWIfAlongY + 10.0 < errWIfAlongX) alongX = false;
            }
            else if (dynLength > 40.0)
            {
                double errLIfAlongX = Math.Abs(spanX - dynLength);
                double errLIfAlongY = Math.Abs(spanY - dynLength);
                if (errLIfAlongX < 25.0 && errLIfAlongX + 10.0 < errLIfAlongY) alongX = true;
                else if (errLIfAlongY < 25.0 && errLIfAlongY + 10.0 < errLIfAlongX) alongX = false;
            }

            Point3d localStart, localEnd;
            if (alongX)
            {
                double midY = (minY + maxY) * 0.5;
                localStart = new Point3d(minX, midY, 0.0);
                localEnd = new Point3d(maxX, midY, 0.0);
                widthMm = spanY;
            }
            else
            {
                double midX = (minX + maxX) * 0.5;
                localStart = new Point3d(midX, minY, 0.0);
                localEnd = new Point3d(midX, maxY, 0.0);
                widthMm = spanX;
            }

            Matrix3d xform = br.BlockTransform;
            Point3d wStart = localStart.TransformBy(xform);
            Point3d wEnd = localEnd.TransformBy(xform);
            Point3d p1 = new Point3d(wStart.X, wStart.Y, 0.0);
            Point3d p2 = new Point3d(wEnd.X, wEnd.Y, 0.0);
            Vector3d vAxis = p2 - p1;
            if (vAxis.Length < 20.0 || widthMm < 40.0)
                return false;

            startPt = p1;
            lengthMm = vAxis.Length;
            dir = vAxis.GetNormal();
            normal = new Vector3d(-dir.Y, dir.X, 0.0);
            return true;
        }

        internal static List<CachedTmcSegment> ScanAllTmcSegments(Database db)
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

                    double segW = 0.0, segL = 0.0;
                    Point3d startPt = new Point3d(br.Position.X, br.Position.Y, 0.0);
                    Vector3d dir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                    Vector3d normal = new Vector3d(-dir.Y, dir.X, 0.0);

                    Match m = Regex.Match(bn, @"^NTT_(TRAY|TRUNKING|LADDER)_(\d+)X(\d+)$");
                    if (m.Success)
                    {
                        double.TryParse(m.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out segW);
                        double.TryParse(m.Groups[3].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out segL);
                        segW *= Math.Abs(br.ScaleFactors.Y);
                        segL *= Math.Abs(br.ScaleFactors.X);
                    }
                    else if (IsHtoolsOrGenericTmcBlock(bn))
                    {
                        Point3d gStart;
                        Vector3d gDir, gNormal;
                        double gLen, gWid;
                        if (TryExtractTmcGeometryFromBlock(br, tr, out gStart, out gDir, out gNormal, out gLen, out gWid))
                        {
                            startPt = gStart;
                            dir = gDir;
                            normal = gNormal;
                            segL = gLen;
                            segW = gWid;
                        }
                        else
                        {
                            bool isLad = bn.Contains("LADDER");
                            segW = Math.Abs(br.ScaleFactors.Y) * 300.0;
                            segL = Math.Abs(br.ScaleFactors.X) * (isLad ? 300.0 : 500.0);
                        }

                        // Mở rộng theo đường tim TMC (nếu là đoạn Ladder NTT cũ có vẽ centerline)
                        Point3d p0 = startPt;
                        for (int ci = 0; ci < centerLines.Count; ci++)
                        {
                            Line cln = centerLines[ci];
                            Point3d lp1 = new Point3d(cln.StartPoint.X, cln.StartPoint.Y, 0.0);
                            Point3d lp2 = new Point3d(cln.EndPoint.X, cln.EndPoint.Y, 0.0);
                            double lLen = lp1.DistanceTo(lp2);
                            if (lLen <= segL + 5.0) continue;
                            if (lp1.DistanceTo(p0) < 15.0 && (lp2 - lp1).GetNormal().DotProduct(dir) > 0.99)
                            {
                                segL = lLen;
                                break;
                            }
                            if (lp2.DistanceTo(p0) < 15.0 && (lp1 - lp2).GetNormal().DotProduct(dir) > 0.99)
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
                    double xdW, xdH;
                    TryReadTmcElevationAny(br, tr, out tmcElev, out xdW, out xdH);
                    if (xdW > 40.0 && segW <= 1.0) segW = xdW;
                    if (segW < 40.0 || segL < 20.0) continue;

                    list.Add(new CachedTmcSegment
                    {
                        StartPt = startPt,
                        Dir = dir,
                        Normal = normal,
                        LengthMm = segL,
                        WidthMm = segW,
                        HeightMm = xdH > 10.0 ? xdH : 100.0,
                        ElevationText = tmcElev
                    });
                }
                tr.Commit();
            }
            return list;
        }

        internal static DetectedTmcEdgeHit FindBestTmcEdgeHit(List<CachedTmcSegment> segs, Point3d wcsPt)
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
                        MainWidth = s.WidthMm,
                        MainHeight = s.HeightMm > 10.0 ? s.HeightMm : 100.0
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
        internal static void DrawTmcEdgeSnapMarker(Gi.ViewportDraw vd, DetectedTmcEdgeHit hit, ConduitParams p)
        {
            if (vd == null || hit == null || p == null) return;
            bool sameElev = AreConduitAndTraySameLevel(hit.ElevationText, hit.MainHeight, p.ElevationText);
            double maxD;
            bool sizeOk = CanConduitConnectToTray(p.DiameterMm, hit.MainHeight, out maxD);
            Gi.ViewportGeometry geom = vd.Geometry;
            vd.SubEntityTraits.Color = (short)((sameElev && sizeOk) ? 3 : 1); // Xanh lá = hợp lệ (<= 50% H & cùng cốt); Đỏ = khác cốt hoặc ống quá lớn (> 50% H)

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
        internal static Point3d InsertTmcEdgeConnector(
            Document doc,
            DetectedTmcEdgeHit tmcHit,
            ConduitParams p,
            List<ObjectId> outCreatedIds)
        {
            int d = ConduitParams.NormalizeDiameterForMaterial(p.DiameterMm, p.Material);
            string connBlockName = GetBoxConnectorBlockName(p, d);
            string connLayer = (p.Kind == ConduitKind.Flex) ? (p.IsSteel ? LayerSteelFmc : LayerConduitFlex) : GetFitLayer(p);

            // Trong block NTT_DauNoiRen_D* & NTT_DauNoiRuotGa_D*:
            // x = -lSock .. 0 (cổ nong ống), x = 0 .. 4.5 (vai lục giác ngoài), x = 4.5 .. lThd (ren + đai ốc khóa trong)
            double lSock = 1.0 * d + 6.0;
            double lFlange = 4.5;

            // Đặt Origin tại OuterEdgePt + OutwardDir * lFlange, xoay +X hướng VÀO TRONG TMC (-OutwardDir)
            Point3d insertPt = tmcHit.OuterEdgePt + tmcHit.OutwardDir * lFlange;
            Vector3d inwardDir = -tmcHit.OutwardDir;
            double rot = Math.Atan2(inwardDir.Y, inwardDir.X);
            Point3d socketMouthPt = tmcHit.OuterEdgePt + tmcHit.OutwardDir * (lFlange + lSock);

            // Đồng bộ cao độ kết nối:
            // - Với thành Máng cáp TMC (MainHeight > 10mm): nâng tâm đầu nối lên đúng giữa thành H/2 (VD EL +3.20m, H=100 -> +3.25m).
            // - Với Hộp vuông PullBox (MainHeight <= 10mm): giữ nguyên đúng cốt tâm hộp/ống (KHÔNG cộng thừa +50mm gây tụt ống!).
            ConduitParams connParamsAtMid = p.Clone();
            if (tmcHit.MainHeight > 10.0)
                connParamsAtMid.ElevationText = ComputeTrayMidHeightElevationText(tmcHit.ElevationText, tmcHit.MainHeight);
            else if (!string.IsNullOrEmpty(tmcHit.ElevationText))
                connParamsAtMid.ElevationText = tmcHit.ElevationText;

            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId btrId = EnsureConduitBlockImported(doc.Database, connBlockName);
                if (btrId.IsNull) return tmcHit.OuterEdgePt;

                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    EnsureAllConduitLayers(doc.Database, tr);
                    BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    BlockReference br = InsertBlockWithAtts(ms, tr, btrId, insertPt, rot, new Scale3d(1, 1, 1), connLayer, connParamsAtMid, 0.0);
                    if (br != null && outCreatedIds != null) outCreatedIds.Add(br.ObjectId);
                    tr.Commit();
                }
            }

            return socketMouthPt;
        }

        private static double GetConnectorLengthFromEdgeMm(int diameterMm)
        {
            int d = ConduitParams.NormalizeDiameter(diameterMm);
            return 4.5 + (1.0 * d + 6.0); // lFlange + lSock
        }

        #endregion

        #region Nhận diện & Chia điểm Point kết nối tự động trên Hộp Vuông (NTT_BoxVuong_*)

        internal class CachedSquareBox
        {
            public ObjectId BoxId;
            public Point3d CenterPt;
            public Vector3d DirX;
            public Vector3d DirY;
            public double WidthMm;
            public double HeightMm;
            public string ElevationText;
            public string BlockName;
            public bool IsWallMountedTopPort;
        }

        internal class DetectedBoxPortHit
        {
            public Point3d PortPt;
            public Vector3d OutwardDir;
            public Vector3d EdgeTangent;
            public double EdgeLengthMm;
            public int PortIndex;
            public int PortCount;
            public List<Point3d> AllEdgePorts;
            public string ElevationText;
            public string BoxName;
            public bool IsWallMountedTopPort;
        }

        /// <summary>
        /// Tự động tính số lượng & chia đều tọa độ các điểm Point đấu ống dọc theo 1 cạnh Hộp Vuông (trừ 2 góc bắt vít).
        /// VD: Cạnh 150mm -> 3 ống Ø16/Ø20, 2 ống Ø25/Ø32, 1 ống Ø40; Cạnh 200mm -> 4 ống Ø20, 3 ống Ø25...
        /// </summary>
        private static List<double> ComputeSquareBoxEdgePortOffsets(double edgeLenMm, int diameterMm)
        {
            List<double> res = new List<double>();
            int d = ConduitParams.NormalizeDiameter(diameterMm);
            double cornerMargin = (edgeLenMm <= 115.0) ? 16.0 : 20.0;
            double usable = Math.Max(10.0, edgeLenMm - 2.0 * cornerMargin);

            double minPitch;
            switch (d)
            {
                case 16: minPitch = 30.0; break;
                case 20: minPitch = 34.0; break;
                case 25: minPitch = 46.0; break;
                case 32: minPitch = 54.0; break;
                default: minPitch = 68.0; break; // D40
            }

            int count = Math.Max(1, (int)Math.Floor(usable / minPitch));
            if (count == 1)
            {
                res.Add(0.0);
                return res;
            }

            double step = usable / count;
            double start = -usable * 0.5 + step * 0.5;
            for (int i = 0; i < count; i++)
            {
                res.Add(start + i * step);
            }
            return res;
        }

        /// <summary>
        /// Dọn sạch mọi DBPoint cũ trên layer MEP_ELEC_CONDUIT_CENTER trong BlockTableRecord Hộp Vuông
        /// (tránh bị PDMODE hiển thị vòng tròn chữ thập rối mắt; vẫn giữ 100% chức năng chia cổng & hút nam châm GPU PointMonitor).
        /// </summary>
        internal static void EnsureSquareBoxNodePointsInBtr(Database db, Transaction tr, ObjectId btrId, double minX, double maxX, double minY, double maxY)
        {
            if (db == null || tr == null || btrId.IsNull) return;
            try
            {
                BlockTableRecord btr = tr.GetObject(btrId, OpenMode.ForRead) as BlockTableRecord;
                if (btr == null || btr.IsLayout || btr.IsFromExternalReference) return;

                List<ObjectId> pointsToRemove = new List<ObjectId>();
                foreach (ObjectId eid in btr)
                {
                    if (!eid.IsValid || eid.IsErased) continue;
                    DBPoint existingPt = tr.GetObject(eid, OpenMode.ForRead) as DBPoint;
                    if (existingPt != null && string.Equals(existingPt.Layer, LayerConduitCenter, StringComparison.OrdinalIgnoreCase))
                    {
                        pointsToRemove.Add(eid);
                    }
                }

                if (pointsToRemove.Count > 0)
                {
                    btr.UpgradeOpen();
                    for (int i = 0; i < pointsToRemove.Count; i++)
                    {
                        DBObject ptObj = tr.GetObject(pointsToRemove[i], OpenMode.ForWrite);
                        if (ptObj != null && !ptObj.IsErased) ptObj.Erase(true);
                    }
                }
            }
            catch { }
        }

        private static bool IsSquareBoxBlockName(string upperBn)
        {
            if (string.IsNullOrEmpty(upperBn)) return false;
            return upperBn.EndsWith("_WALL") ||
                   upperBn.StartsWith("NTT_BOXVUONG_") ||
                   upperBn.Contains("BOXVUONG") ||
                   upperBn.Contains("BOX_VUONG") ||
                   upperBn.Contains("PULLBOX") ||
                   upperBn.Contains("PULL_BOX") ||
                   upperBn.Contains("JUNCTION_BOX") ||
                   upperBn.Contains("HOPNOI");
        }

        internal static List<CachedSquareBox> ScanAllSquareBoxes(Database db, bool ensureNodePoints = false)
        {
            List<CachedSquareBox> list = new List<CachedSquareBox>();
            if (db == null) return list;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId id in ms)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null) continue;

                    string bn = GetEffectiveBlockName(br, tr).ToUpperInvariant();
                    if (!IsSquareBoxBlockName(bn)) continue;

                    double minX = double.MaxValue, maxX = double.MinValue;
                    double minY = double.MaxValue, maxY = double.MinValue;
                    bool hasBounds = false;
                    try
                    {
                        BlockTableRecord btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                        if (btr != null)
                        {
                            foreach (ObjectId eid in btr)
                            {
                                if (!eid.IsValid || eid.IsErased) continue;
                                Entity ent = tr.GetObject(eid, OpenMode.ForRead) as Entity;
                                if (ent == null || !ent.Visible) continue;
                                if (ent is AttributeDefinition || ent is DBText || ent is MText || ent is DBPoint) continue;
                                try
                                {
                                    Extents3d ex = ent.GeometricExtents;
                                    if (ex.MinPoint.X < minX) minX = ex.MinPoint.X;
                                    if (ex.MaxPoint.X > maxX) maxX = ex.MaxPoint.X;
                                    if (ex.MinPoint.Y < minY) minY = ex.MinPoint.Y;
                                    if (ex.MaxPoint.Y > maxY) maxY = ex.MaxPoint.Y;
                                    hasBounds = true;
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }

                    double wMm = 0.0, hMm = 0.0;
                    Point3d localCenter = Point3d.Origin;
                    if (hasBounds && maxX > minX + 20.0 && maxY > minY + 20.0)
                    {
                        wMm = (maxX - minX) * Math.Abs(br.ScaleFactors.X);
                        hMm = (maxY - minY) * Math.Abs(br.ScaleFactors.Y);
                        localCenter = new Point3d((minX + maxX) * 0.5, (minY + maxY) * 0.5, 0.0);
                        if (ensureNodePoints)
                        {
                            EnsureSquareBoxNodePointsInBtr(db, tr, br.BlockTableRecord, minX, maxX, minY, maxY);
                        }
                    }
                    else
                    {
                        Match mSz = Regex.Match(bn, @"(\d+)X(\d+)");
                        if (mSz.Success)
                        {
                            double.TryParse(mSz.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out wMm);
                            double.TryParse(mSz.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out hMm);
                            wMm *= Math.Abs(br.ScaleFactors.X);
                            hMm *= Math.Abs(br.ScaleFactors.Y);
                        }
                    }

                    if (wMm < 40.0 || hMm < 40.0) continue;

                    Matrix3d xf = br.BlockTransform;
                    Point3d wCenter = localCenter.TransformBy(xf);
                    Point3d wRight = (localCenter + Vector3d.XAxis * 100.0).TransformBy(xf);
                    Point3d wUp = (localCenter + Vector3d.YAxis * 100.0).TransformBy(xf);
                    Vector3d dirX = new Vector3d(wRight.X - wCenter.X, wRight.Y - wCenter.Y, 0.0);
                    Vector3d dirY = new Vector3d(wUp.X - wCenter.X, wUp.Y - wCenter.Y, 0.0);
                    if (dirX.Length < 1e-4 || dirY.Length < 1e-4) continue;
                    dirX = dirX.GetNormal();
                    dirY = dirY.GetNormal();

                    string boxElev = "";
                    ConduitKind tmpK; int tmpD; double tmpL;
                    if (!TryReadConduitXData(br, out tmpK, out tmpD, out boxElev, out tmpL))
                    {
                        double tmpW;
                        TryReadTmcElevationAny(br, tr, out boxElev, out tmpW);
                    }
                    bool isWallTop = bn.EndsWith("_WALL");
                    if (string.IsNullOrWhiteSpace(boxElev))
                    {
                        try
                        {
                            ResultBuffer rbM3d = br.GetXDataForApplication(Mep3DExtractorService.RegAppMep3D);
                            if (rbM3d != null)
                            {
                                using (rbM3d)
                                {
                                    foreach (TypedValue tv in rbM3d.AsArray())
                                    {
                                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                                        {
                                            string s = tv.Value.ToString();
                                            if (s.StartsWith("M3D|"))
                                            {
                                                string[] ps = s.Split('|');
                                                double emm;
                                                if (ps.Length >= 2 && double.TryParse(ps[1], NumberStyles.Any, CultureInfo.InvariantCulture, out emm))
                                                    boxElev = string.Format(CultureInfo.InvariantCulture, "{0:+0.00;-0.00;+0.00}m", emm / 1000.0);
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    list.Add(new CachedSquareBox
                    {
                        BoxId = id,
                        CenterPt = new Point3d(wCenter.X, wCenter.Y, 0.0),
                        DirX = dirX,
                        DirY = dirY,
                        WidthMm = wMm,
                        HeightMm = hMm,
                        ElevationText = boxElev ?? "",
                        BlockName = bn,
                        IsWallMountedTopPort = isWallTop
                    });
                }
                tr.Commit();
            }
            return list;
        }

        internal static DetectedBoxPortHit FindBestSquareBoxPortHit(List<CachedSquareBox> boxes, Point3d wcsPt, int diameterMm)
        {
            if (boxes == null || boxes.Count == 0) return null;
            Point3d pt2d = new Point3d(wcsPt.X, wcsPt.Y, 0.0);
            DetectedBoxPortHit best = null;
            double bestDist = double.MaxValue;

            for (int bi = 0; bi < boxes.Count; bi++)
            {
                CachedSquareBox box = boxes[bi];
                Vector3d rel = pt2d - box.CenterPt;
                double lx = rel.DotProduct(box.DirX);
                double ly = rel.DotProduct(box.DirY);
                double hx = box.WidthMm * 0.5;
                double hy = box.HeightMm * 0.5;

                // Hộp gắn tường (*_WALL): KHÔNG bắt cổng 4 cạnh xung quanh — CHỈ bắt duy nhất tâm vòng tròn đỉnh hộp để ống từ trên cắm xuống!
                if (box.IsWallMountedTopPort)
                {
                    double dc = pt2d.DistanceTo(box.CenterPt);
                    double snapRad = Math.Max(hx, hy) + 35.0;
                    if (dc <= snapRad && dc < bestDist)
                    {
                        bestDist = dc;
                        best = new DetectedBoxPortHit
                        {
                            PortPt = box.CenterPt,
                            OutwardDir = box.DirY,
                            EdgeTangent = box.DirX,
                            EdgeLengthMm = box.WidthMm,
                            PortIndex = 0,
                            PortCount = 1,
                            AllEdgePorts = new List<Point3d> { box.CenterPt },
                            ElevationText = box.ElevationText,
                            BoxName = box.BlockName,
                            IsWallMountedTopPort = true
                        };
                    }
                    continue;
                }

                // Vùng hút nam châm quanh hộp vuông (+70mm bên ngoài mỗi cạnh)
                if (Math.Abs(lx) > hx + 70.0 || Math.Abs(ly) > hy + 70.0) continue;

                // 4 cạnh hộp: 0=Phải (+X), 1=Trái (-X), 2=Trên (+Y), 3=Dưới (-Y)
                Point3d[] edgeCenters = new Point3d[]
                {
                    box.CenterPt + box.DirX * hx,
                    box.CenterPt - box.DirX * hx,
                    box.CenterPt + box.DirY * hy,
                    box.CenterPt - box.DirY * hy
                };
                Vector3d[] outDirs = new Vector3d[] { box.DirX, -box.DirX, box.DirY, -box.DirY };
                Vector3d[] tangDirs = new Vector3d[] { box.DirY, box.DirY, box.DirX, box.DirX };
                double[] edgeLens = new double[] { box.HeightMm, box.HeightMm, box.WidthMm, box.WidthMm };

                for (int ei = 0; ei < 4; ei++)
                {
                    List<double> portOffs = ComputeSquareBoxEdgePortOffsets(edgeLens[ei], diameterMm);
                    List<Point3d> edgePorts = new List<Point3d>(portOffs.Count);
                    for (int pi = 0; pi < portOffs.Count; pi++)
                    {
                        edgePorts.Add(edgeCenters[ei] + tangDirs[ei] * portOffs[pi]);
                    }

                    for (int pi = 0; pi < edgePorts.Count; pi++)
                    {
                        double dist = pt2d.DistanceTo(edgePorts[pi]);
                        if (dist <= 75.0 && dist < bestDist)
                        {
                            bestDist = dist;
                            best = new DetectedBoxPortHit
                            {
                                PortPt = edgePorts[pi],
                                OutwardDir = outDirs[ei],
                                EdgeTangent = tangDirs[ei],
                                EdgeLengthMm = edgeLens[ei],
                                PortIndex = pi,
                                PortCount = edgePorts.Count,
                                AllEdgePorts = edgePorts,
                                ElevationText = box.ElevationText,
                                BoxName = box.BlockName
                            };
                        }
                    }
                }
            }
            return best;
        }

        /// <summary>
        /// Vẽ GPU Overlay toàn bộ các điểm Point chia đều trên cạnh Hộp Vuông và làm nổi bật cổng đang hút nam châm.
        /// </summary>
        internal static void DrawSquareBoxPortSnapOverlay(Gi.ViewportDraw vd, DetectedBoxPortHit hit, ConduitParams p)
        {
            if (vd == null || hit == null || p == null) return;
            Gi.ViewportGeometry geom = vd.Geometry;
            Vector3d outD = hit.OutwardDir;
            Vector3d tang = hit.EdgeTangent;

            if (hit.IsWallMountedTopPort)
            {
                // Đánh dấu cổng cắm ống từ trên xuống ngay tâm vòng tròn đỉnh hộp (xanh lá sáng)
                vd.SubEntityTraits.Color = 3;
                Point3d cp = hit.PortPt;
                double rMark = Math.Max(13.0, p.DiameterMm * 0.65);
                geom.Circle(cp, rMark, Vector3d.ZAxis);
                geom.WorldLine(cp - tang * (rMark * 1.45), cp + tang * (rMark * 1.45));
                geom.WorldLine(cp - outD * (rMark * 1.45), cp + outD * (rMark * 1.45));
                return;
            }

            // Vẽ tất cả các vị trí Point chia đều trên cạnh hộp (dấu + màu vàng sáng)
            if (hit.AllEdgePorts != null)
            {
                vd.SubEntityTraits.Color = 2;
                double mk = 7.0;
                for (int i = 0; i < hit.AllEdgePorts.Count; i++)
                {
                    Point3d mp = hit.AllEdgePorts[i];
                    geom.WorldLine(mp - tang * mk, mp + tang * mk);
                    geom.WorldLine(mp - outD * mk, mp + outD * mk);
                }
            }

            // Làm nổi bật cổng đang bắt dính bằng hình thoi xanh lá + trục đi ra
            vd.SubEntityTraits.Color = 3;
            Point3d ep = hit.PortPt;
            double sz = Math.Max(14.0, p.DiameterMm * 0.75);
            Point3d p1 = ep + tang * sz;
            Point3d p2 = ep + outD * sz;
            Point3d p3 = ep - tang * sz;
            Point3d p4 = ep - outD * sz;
            geom.WorldLine(p1, p2);
            geom.WorldLine(p2, p3);
            geom.WorldLine(p3, p4);
            geom.WorldLine(p4, p1);
            geom.WorldLine(ep, ep + outD * (sz * 2.2));
        }

        internal static Point3d InsertSquareBoxPortConnector(
            Document doc,
            DetectedBoxPortHit boxHit,
            ConduitParams p,
            List<ObjectId> outCreatedIds)
        {
            DetectedTmcEdgeHit proxyHit = new DetectedTmcEdgeHit
            {
                CenterlinePt = boxHit.PortPt,
                OuterEdgePt = boxHit.PortPt,
                MainNormal = boxHit.OutwardDir,
                OutwardDir = boxHit.OutwardDir,
                ElevationText = boxHit.ElevationText,
                MainWidth = boxHit.EdgeLengthMm
            };
            return InsertTmcEdgeConnector(doc, proxyHit, p, outCreatedIds);
        }

        #endregion

        #region Hộp Chia Ngả Tròn V240 (Tự Động Nâng Cấp 1 -> 2/2L -> 3 -> 4 & Hạ Cấp Khi Xóa Ống)

        internal class CachedV240Box
        {
            public ObjectId BoxId;
            public Point3d CenterPt;
            public string Variant;       // "1", "2", "2L", "3", "4"
            public bool IsSteel;         // false = NTT_BoxChiaNga_*, true = NTT_Thep_BoxTron_*
            public int DiameterMm;
            public double RadiusMm;
            public double SocketMm;
            public double MouthDistMm;
            public double BaseRot;       // Góc trục slot 0 trong WCS
            public Vector3d[] SlotDirs;  // 4 hướng trực giao chuẩn hóa (slot 0..3: +0°, +90°, +180°, +270°)
            public int OccupiedMask;     // 4-bit mask các ngả đang mở trên block hiện tại
            public string LayerName;
            public string ElevationText;
            public string BlockName;
        }

        internal class DetectedV240PortHit
        {
            public CachedV240Box Box;
            public int SlotIndex;
            public Point3d MouthPt;
            public Vector3d OutwardDir;
            public List<Point3d> AllOpenMouths;
            public string TargetVariant;
            public double TargetRot;
        }

        private class V240DowngradePlan
        {
            public ObjectId OldBoxId;
            public Point3d Position;
            public string LayerName;
            public int DiameterMm;
            public string ElevationText;
            public string OldVariant;
            public string TargetVariant;
            public string TargetBlockName;
            public double TargetRot;
            public bool EraseInsteadOfDowngrade;
        }

        private static bool TryParseV240BlockName(string upperBn, out string variant, out int diameterMm, out bool isSteel)
        {
            variant = "";
            diameterMm = 20;
            isSteel = false;
            if (string.IsNullOrEmpty(upperBn)) return false;
            Match m = Regex.Match(upperBn, @"^NTT_(BOXCHIANGA|THEP_BOXTRON)_(1|2L|2|3|4)_D(\d+)$");
            if (!m.Success) return false;
            isSteel = (m.Groups[1].Value == "THEP_BOXTRON");
            variant = m.Groups[2].Value;
            int d;
            if (!int.TryParse(m.Groups[3].Value, out d)) return false;
            diameterMm = ConduitParams.NormalizeDiameter(d);
            return true;
        }

        private static Vector3d[] GetV240LocalPortVectors(string variant)
        {
            if (variant == "1")
                return new Vector3d[] { new Vector3d(1, 0, 0) };
            if (variant == "2")
                return new Vector3d[] { new Vector3d(1, 0, 0), new Vector3d(-1, 0, 0) };
            if (variant == "2L")
                return new Vector3d[] { new Vector3d(1, 0, 0), new Vector3d(0, 1, 0) };
            if (variant == "3")
                return new Vector3d[] { new Vector3d(1, 0, 0), new Vector3d(0, 1, 0), new Vector3d(-1, 0, 0) };
            return new Vector3d[] { new Vector3d(1, 0, 0), new Vector3d(0, 1, 0), new Vector3d(-1, 0, 0), new Vector3d(0, -1, 0) };
        }

        private static void ComputeV240Geometry(int diameterMm, out double rb, out double s, out double mouthDist)
        {
            int d = ConduitParams.NormalizeDiameter(diameterMm);
            rb = Math.Max(32.5, 1.32 * d);
            s = 0.85 * d;
            mouthDist = rb + s;
        }

        private static bool ResolveV240VariantAndRotation(int mask, double baseRot, out string targetVariant, out double targetRot)
        {
            targetVariant = "1";
            targetRot = baseRot;
            int m4 = mask & 0xF;
            if (m4 == 0) return false;

            int cnt = 0;
            for (int k = 0; k < 4; k++)
            {
                if ((m4 & (1 << k)) != 0) cnt++;
            }

            if (cnt == 1)
            {
                for (int k = 0; k < 4; k++)
                {
                    if ((m4 & (1 << k)) != 0)
                    {
                        targetVariant = "1";
                        targetRot = baseRot + k * (Math.PI / 2.0);
                        return true;
                    }
                }
            }
            else if (cnt == 2)
            {
                if (m4 == 0x5) // slots 0 & 2
                {
                    targetVariant = "2";
                    targetRot = baseRot;
                    return true;
                }
                if (m4 == 0xA) // slots 1 & 3
                {
                    targetVariant = "2";
                    targetRot = baseRot + Math.PI / 2.0;
                    return true;
                }
                // 2 ngả kề nhau (góc vuông 90°): block NTT_BoxChiaNga_2L có ngả local tại 0° và +90°
                for (int k = 0; k < 4; k++)
                {
                    int next = (k + 1) % 4;
                    if ((m4 & (1 << k)) != 0 && (m4 & (1 << next)) != 0)
                    {
                        targetVariant = "2L";
                        targetRot = baseRot + k * (Math.PI / 2.0);
                        return true;
                    }
                }
            }
            else if (cnt == 3)
            {
                // Block NTT_BoxChiaNga_3 có 3 ngả local tại 0°, +90°, 180° (thiếu 270° = slot 3)
                for (int miss = 0; miss < 4; miss++)
                {
                    if ((m4 & (1 << miss)) == 0)
                    {
                        targetVariant = "3";
                        targetRot = baseRot + ((miss + 1) % 4) * (Math.PI / 2.0);
                        return true;
                    }
                }
            }
            else if (cnt == 4)
            {
                targetVariant = "4";
                targetRot = baseRot;
                return true;
            }
            return false;
        }

        private static CachedV240Box TryBuildCachedV240Box(BlockReference br, Transaction tr)
        {
            if (br == null || tr == null) return null;
            string bn = GetEffectiveBlockName(br, tr).ToUpperInvariant();
            string variant;
            int dBox;
            bool isSteel;
            if (!TryParseV240BlockName(bn, out variant, out dBox, out isSteel)) return null;

            Matrix3d xf = br.BlockTransform;
            Point3d wCenter3 = Point3d.Origin.TransformBy(xf);
            Point3d wCenter = new Point3d(wCenter3.X, wCenter3.Y, 0.0);
            Point3d wX3 = (Point3d.Origin + Vector3d.XAxis * 100.0).TransformBy(xf);
            Vector3d worldX = new Vector3d(wX3.X - wCenter.X, wX3.Y - wCenter.Y, 0.0);
            if (worldX.Length < 1e-4) return null;
            worldX = worldX.GetNormal();

            double baseRot = Math.Atan2(worldX.Y, worldX.X);
            Vector3d[] slotDirs = new Vector3d[4];
            for (int k = 0; k < 4; k++)
            {
                double ang = baseRot + k * (Math.PI / 2.0);
                slotDirs[k] = new Vector3d(Math.Cos(ang), Math.Sin(ang), 0.0);
            }

            Vector3d[] localPorts = GetV240LocalPortVectors(variant);
            int occMask = 0;
            for (int pi = 0; pi < localPorts.Length; pi++)
            {
                Point3d wp = (Point3d.Origin + localPorts[pi] * 100.0).TransformBy(xf);
                Vector3d wv = new Vector3d(wp.X - wCenter.X, wp.Y - wCenter.Y, 0.0);
                if (wv.Length < 1e-4) continue;
                wv = wv.GetNormal();

                int bestSlot = 0;
                double bestDot = -2.0;
                for (int k = 0; k < 4; k++)
                {
                    double dot = wv.DotProduct(slotDirs[k]);
                    if (dot > bestDot) { bestDot = dot; bestSlot = k; }
                }
                if (bestDot > 0.7) occMask |= (1 << bestSlot);
            }

            double rb, s, mouthDist;
            ComputeV240Geometry(dBox, out rb, out s, out mouthDist);

            string boxElev = "";
            ConduitKind tmpK; int tmpD; double tmpL;
            TryReadConduitXData(br, out tmpK, out tmpD, out boxElev, out tmpL);

            return new CachedV240Box
            {
                BoxId = br.ObjectId,
                CenterPt = wCenter,
                Variant = variant,
                IsSteel = isSteel,
                DiameterMm = dBox,
                RadiusMm = rb,
                SocketMm = s,
                MouthDistMm = mouthDist,
                BaseRot = baseRot,
                SlotDirs = slotDirs,
                OccupiedMask = occMask,
                LayerName = br.Layer ?? LayerConduitFit,
                ElevationText = boxElev ?? "",
                BlockName = bn
            };
        }

        internal static List<CachedV240Box> ScanAllV240Boxes(Database db)
        {
            List<CachedV240Box> list = new List<CachedV240Box>();
            if (db == null) return list;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId id in ms)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null) continue;
                    CachedV240Box box = TryBuildCachedV240Box(br, tr);
                    if (box != null) list.Add(box);
                }
                tr.Commit();
            }
            return list;
        }

        internal static DetectedV240PortHit FindBestV240OpenPortHit(List<CachedV240Box> boxes, Point3d wcsPt)
        {
            if (boxes == null || boxes.Count == 0) return null;
            Point3d pt2d = new Point3d(wcsPt.X, wcsPt.Y, 0.0);
            DetectedV240PortHit best = null;
            double bestDist = double.MaxValue;

            for (int bi = 0; bi < boxes.Count; bi++)
            {
                CachedV240Box box = boxes[bi];
                if (box == null || (box.OccupiedMask & 0xF) == 0xF) continue;

                double maxSearchR = box.MouthDistMm + 60.0;
                if (pt2d.DistanceTo(box.CenterPt) > maxSearchR) continue;

                // Tìm khoảng cách gần nhất tới các ngả ĐÃ CÓ ỐNG (tránh hút nhầm sang ngả trống khi kỹ sư đang bấm vào đầu ống cũ)
                double minOccupiedDist = double.MaxValue;
                List<Point3d> openMouths = new List<Point3d>();
                for (int k = 0; k < 4; k++)
                {
                    Point3d mp = box.CenterPt + box.SlotDirs[k] * box.MouthDistMm;
                    if ((box.OccupiedMask & (1 << k)) != 0)
                    {
                        double od = pt2d.DistanceTo(mp);
                        if (od < minOccupiedDist) minOccupiedDist = od;
                    }
                    else
                    {
                        openMouths.Add(mp);
                    }
                }
                if (openMouths.Count == 0) continue;

                double snapTol = Math.Max(55.0, box.MouthDistMm * 1.15);
                for (int k = 0; k < 4; k++)
                {
                    if ((box.OccupiedMask & (1 << k)) != 0) continue;
                    Vector3d dir = box.SlotDirs[k];
                    Point3d mouthPt = box.CenterPt + dir * box.MouthDistMm;
                    Point3d rimPt = box.CenterPt + dir * box.RadiusMm;

                    double distMouth = pt2d.DistanceTo(mouthPt);
                    double distRim = pt2d.DistanceTo(rimPt);
                    double scoreDist = Math.Min(distMouth, distRim);

                    // Bắt buộc con trỏ nằm đúng nửa phía hướng ngả trống đó (không nằm ngược bên kia tâm hộp)
                    Vector3d fromCenter = pt2d - box.CenterPt;
                    if (fromCenter.Length > 6.0 && fromCenter.GetNormal().DotProduct(dir) < 0.35) continue;

                    // Nếu con trỏ đang nằm sát ngay miệng ngả ĐÃ CÓ ỐNG hơn ngả trống -> nhường cho ống hiện hữu
                    if (minOccupiedDist < 26.0 && minOccupiedDist < scoreDist) continue;

                    if (scoreDist <= snapTol && scoreDist < bestDist)
                    {
                        int nextMask = box.OccupiedMask | (1 << k);
                        string tgtVar;
                        double tgtRot;
                        if (!ResolveV240VariantAndRotation(nextMask, box.BaseRot, out tgtVar, out tgtRot)) continue;

                        bestDist = scoreDist;
                        best = new DetectedV240PortHit
                        {
                            Box = box,
                            SlotIndex = k,
                            MouthPt = mouthPt,
                            OutwardDir = dir,
                            AllOpenMouths = openMouths,
                            TargetVariant = tgtVar,
                            TargetRot = tgtRot
                        };
                    }
                }
            }
            return best;
        }

        internal static void DrawV240OpenPortSnapOverlay(Gi.ViewportDraw vd, DetectedV240PortHit hit, ConduitParams p)
        {
            if (vd == null || hit == null || hit.Box == null || p == null) return;
            Gi.ViewportGeometry geom = vd.Geometry;
            Vector3d outD = hit.OutwardDir;
            Vector3d tang = new Vector3d(-outD.Y, outD.X, 0.0);

            // Vẽ dấu + màu vàng ở tất cả các hướng ngả còn trống của Hộp V240
            if (hit.AllOpenMouths != null)
            {
                vd.SubEntityTraits.Color = 2;
                double mk = 7.0;
                for (int i = 0; i < hit.AllOpenMouths.Count; i++)
                {
                    Point3d mp = hit.AllOpenMouths[i];
                    geom.WorldLine(mp - Vector3d.XAxis * mk, mp + Vector3d.XAxis * mk);
                    geom.WorldLine(mp - Vector3d.YAxis * mk, mp + Vector3d.YAxis * mk);
                }
            }

            // Vẽ hình thoi xanh lá + mũi tên hướng ra tại miệng ngả đang bắt dính
            vd.SubEntityTraits.Color = 3;
            Point3d ep = hit.MouthPt;
            double sz = Math.Max(14.0, hit.Box.DiameterMm * 0.72);
            Point3d p1 = ep + tang * sz;
            Point3d p2 = ep + outD * sz;
            Point3d p3 = ep - tang * sz;
            Point3d p4 = ep - outD * sz;
            geom.WorldLine(p1, p2);
            geom.WorldLine(p2, p3);
            geom.WorldLine(p3, p4);
            geom.WorldLine(p4, p1);
            Point3d tip = ep + outD * (sz * 2.3);
            geom.WorldLine(ep, tip);
            geom.WorldLine(tip, tip - outD * (sz * 0.55) + tang * (sz * 0.35));
            geom.WorldLine(tip, tip - outD * (sz * 0.55) - tang * (sz * 0.35));
        }

        /// <summary>
        /// Nâng cấp Hộp chia ngả tròn V240 (1 -> 2 / 2L -> 3 -> 4 ngả) giữ nguyên tâm & các nhánh đang nối,
        /// đồng thời tự chèn nối giảm (nếu ống cứng lệch D) hoặc khớp nối cứng–ruột gà (nếu vẽ ruột gà)
        /// và trả về điểm miệng ống nối tiếp khít 0.00mm cùng độ bù khoảng cách kẹp đầu 100mm.
        /// </summary>
        internal static bool UpgradeV240BoxAndPrepareMouth(
            Document doc,
            DetectedV240PortHit v240Hit,
            ConduitParams p,
            List<ObjectId> outCreatedIds,
            List<CachedV240Box> cachedBoxes,
            out Point3d pipeMouthPt,
            out double offsetFromEdgeMm,
            out int addedReducers,
            out int addedJoiners)
        {
            pipeMouthPt = (v240Hit != null) ? v240Hit.MouthPt : Point3d.Origin;
            offsetFromEdgeMm = 0.0;
            addedReducers = 0;
            addedJoiners = 0;

            if (doc == null || v240Hit == null || v240Hit.Box == null || p == null) return false;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            CachedV240Box box = v240Hit.Box;

            int newMask = box.OccupiedMask | (1 << v240Hit.SlotIndex);
            string targetVariant;
            double targetRot;
            if (!ResolveV240VariantAndRotation(newMask, box.BaseRot, out targetVariant, out targetRot))
                return false;

            string targetBlockName = GetRoundBoxBlockName(box.IsSteel, targetVariant, box.DiameterMm);
            string oldVariant = box.Variant;

            // Xác định phụ kiện chuyển tiếp tại miệng cổ hộp (nối giảm cho ống cứng lệch cỡ)
            string extraFitBlockName = "";
            string extraFitLayer = box.IsSteel ? LayerSteelFit : LayerConduitFit;
            double extraHalfL = 0.0;
            double extraRot = 0.0;
            bool isExtraReducer = false;
            bool isExtraJoiner = false;

            if (p.Kind == ConduitKind.Rigid)
            {
                if (p.DiameterMm != box.DiameterMm)
                {
                    string redName = GetReducerBlockName(box.DiameterMm, p.DiameterMm, box.IsSteel || p.IsSteel);
                    if (!string.IsNullOrEmpty(redName))
                    {
                        extraFitBlockName = redName;
                        extraFitLayer = LayerConduitFit;
                        int bigD = Math.Max(box.DiameterMm, p.DiameterMm);
                        extraHalfL = (2.1 * bigD + 12.0) / 2.0;
                        extraRot = (box.DiameterMm > p.DiameterMm)
                            ? Math.Atan2(v240Hit.OutwardDir.Y, v240Hit.OutwardDir.X)
                            : Math.Atan2(-v240Hit.OutwardDir.Y, -v240Hit.OutwardDir.X);
                        isExtraReducer = true;
                    }
                    else
                    {
                        int oldD = p.DiameterMm;
                        p.DiameterMm = box.DiameterMm;
                        ed.WriteMessage(string.Format(
                            "\n[HỘP V240] Không có nối giảm trực tiếp Ø{0}↔Ø{1} -> Đã tự đồng bộ ống sang Ø{1} khớp hộp V240!\n",
                            oldD, box.DiameterMm));
                    }
                }
            }
            else
            {
                // Ống ruột gà cắm trực tiếp khít 0.00mm vào cổ Hộp chia ngả V240 (không chèn thêm khớp nối chồng cổ hộp)
                if (p.DiameterMm != box.DiameterMm)
                {
                    int oldD = p.DiameterMm;
                    p.DiameterMm = box.DiameterMm;
                    ed.WriteMessage(string.Format(
                        "\n[HỘP V240] Đã tự đồng bộ Ruột gà Ø{0} -> Ø{1} khớp cỡ Hộp V240!\n",
                        oldD, box.DiameterMm));
                }
            }

            using (ConduitAutoEraseService.BeginInternalScope())
            using (DocumentLock docLock = doc.LockDocument())
            {
                // Preload block đích & phụ kiện ngoài Transaction ghi (chuẩn an toàn CAD API)
                ObjectId targetBtrId = EnsureConduitBlockImported(db, targetBlockName);
                if (targetBtrId.IsNull) return false;

                ObjectId extraFitBtrId = ObjectId.Null;
                if (!string.IsNullOrEmpty(extraFitBlockName))
                {
                    extraFitBtrId = EnsureConduitBlockImported(db, extraFitBlockName);
                    if (extraFitBtrId.IsNull && isExtraReducer)
                    {
                        int oldD = p.DiameterMm;
                        p.DiameterMm = box.DiameterMm;
                        isExtraReducer = false;
                        ed.WriteMessage(string.Format(
                            "\n[HỘP V240] Thiếu file block {0} -> Đã tự đồng bộ ống Ø{1} -> Ø{2}!\n",
                            extraFitBlockName, oldD, box.DiameterMm));
                    }
                }

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureAllConduitLayers(db, tr);
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    Point3d boxPos = box.CenterPt;
                    string boxLayer = string.IsNullOrEmpty(box.LayerName) ? LayerConduitFit : box.LayerName;
                    string boxElev = string.IsNullOrEmpty(box.ElevationText) ? (p.ElevationText ?? "+3.20m") : box.ElevationText;

                    BlockReference oldBr = null;
                    if (box.BoxId.IsValid && !box.BoxId.IsErased)
                    {
                        oldBr = tr.GetObject(box.BoxId, OpenMode.ForWrite) as BlockReference;
                        if (oldBr != null)
                        {
                            boxPos = oldBr.Position;
                            if (!string.IsNullOrEmpty(oldBr.Layer)) boxLayer = oldBr.Layer;
                        }
                    }

                    // Hộp V240 dùng chung nhiều nhánh -> KHÔNG gắn _currentRouteId để xóa 1 nhánh không xóa mất hộp!
                    ConduitParams boxP = p.Clone();
                    boxP.Kind = ConduitKind.Rigid;
                    boxP.DiameterMm = box.DiameterMm;
                    boxP.ElevationText = boxElev;

                    BlockReference newBoxBr;
                    string savedRouteId = _currentRouteId;
                    _currentRouteId = null;
                    try
                    {
                        newBoxBr = InsertBlockWithAtts(ms, tr, targetBtrId, boxPos, targetRot, new Scale3d(1, 1, 1), boxLayer, boxP, 0.0);
                    }
                    finally
                    {
                        _currentRouteId = savedRouteId;
                    }

                    if (oldBr != null && !oldBr.IsErased)
                        oldBr.Erase(true);

                    // Cập nhật cache Hộp V240 ngay để lần bắt tiếp theo trên cùng hộp luôn chính xác
                    if (newBoxBr != null)
                    {
                        box.BoxId = newBoxBr.ObjectId;
                        box.Variant = targetVariant;
                        box.OccupiedMask = newMask;
                        box.BlockName = targetBlockName.ToUpperInvariant();
                    }

                    // Chèn phụ kiện chuyển tiếp (Nối giảm / Khớp nối Cứng-RG) gắn đúng _currentRouteId của nhánh mới
                    if (!extraFitBtrId.IsNull && extraHalfL > 1.0)
                    {
                        Point3d fitCenter = v240Hit.MouthPt + v240Hit.OutwardDir * extraHalfL;
                        BlockReference brFit = InsertBlockWithAtts(ms, tr, extraFitBtrId, fitCenter, extraRot, new Scale3d(1, 1, 1), extraFitLayer, p, 0.0);
                        if (brFit != null && outCreatedIds != null) outCreatedIds.Add(brFit.ObjectId);
                        pipeMouthPt = v240Hit.MouthPt + v240Hit.OutwardDir * (2.0 * extraHalfL);
                        offsetFromEdgeMm = 2.0 * extraHalfL;
                        if (isExtraReducer) addedReducers = 1;
                        if (isExtraJoiner) addedJoiners = 1;
                    }
                    else
                    {
                        pipeMouthPt = v240Hit.MouthPt;
                        offsetFromEdgeMm = 0.0;
                    }

                    tr.Commit();
                }
            }

            ed.WriteMessage(string.Format(
                "\n[HỘP V240] ✓ Đã tự nâng cấp Hộp chia ngả Ø{0}: {1} ngả → {2} ngả ({3}){4}!\n",
                box.DiameterMm,
                oldVariant,
                targetVariant,
                targetBlockName,
                addedReducers > 0 ? (" + Nối giảm " + extraFitBlockName)
                    : (addedJoiners > 0 ? (" + Khớp nối " + extraFitBlockName) : "")));

            return true;
        }

        private static bool IsErasedEndpointOnV240Slot(List<Point3d> polyPts, Point3d mouthPt, Vector3d slotDir)
        {
            if (polyPts == null || polyPts.Count < 2) return false;
            Vector3d perp = new Vector3d(-slotDir.Y, slotDir.X, 0.0);

            Point3d[] ends = new Point3d[] { polyPts[0], polyPts[polyPts.Count - 1] };
            Vector3d[] tangs = new Vector3d[]
            {
                (polyPts[1] - polyPts[0]),
                (polyPts[polyPts.Count - 2] - polyPts[polyPts.Count - 1])
            };

            for (int i = 0; i < 2; i++)
            {
                Point3d ep = new Point3d(ends[i].X, ends[i].Y, 0.0);
                if (ep.DistanceTo(mouthPt) <= 22.0) return true;

                // Trường hợp ống nối qua Nối giảm / Khớp nối Cứng-RG (tối đa ~115mm dọc theo trục ngả)
                Vector3d rel = ep - mouthPt;
                double along = rel.DotProduct(slotDir);
                double offPerp = Math.Abs(rel.DotProduct(perp));
                if (along >= -15.0 && along <= 120.0 && offPerp <= 16.0)
                {
                    Vector3d tg = new Vector3d(tangs[i].X, tangs[i].Y, 0.0);
                    if (tg.Length < 1e-3 || Math.Abs(tg.GetNormal().DotProduct(slotDir)) >= 0.75)
                        return true;
                }
            }
            return false;
        }

        private static List<Point3d> CollectSurvivingConduitConnectionPoints(BlockTableRecord ms, Transaction tr)
        {
            List<Point3d> pts = new List<Point3d>();
            foreach (ObjectId oid in ms)
            {
                if (!oid.IsValid || oid.IsErased) continue;
                Entity ent = tr.GetObject(oid, OpenMode.ForRead) as Entity;
                if (ent == null) continue;

                BlockReference br = ent as BlockReference;
                if (br != null)
                {
                    string bn = GetEffectiveBlockName(br, tr).ToUpperInvariant();
                    if (bn.StartsWith("NTT_ONGCUNGLIEN_") || bn.StartsWith("NTT_RUOTGALIEN_"))
                    {
                        List<Point3d> cPts = ExtractCenterlineSamplePointsFromPipe(br, tr);
                        if (cPts.Count >= 2)
                        {
                            pts.Add(cPts[0]);
                            pts.Add(cPts[cPts.Count - 1]);
                        }
                    }
                    else if (Regex.IsMatch(bn, @"^NTT_(ONGCUNG|RUOTGA_THANG)_D(\d+)$"))
                    {
                        double lenMm = Math.Abs(br.ScaleFactors.X) * 1000.0;
                        Vector3d dir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0);
                        Point3d s = new Point3d(br.Position.X, br.Position.Y, 0.0);
                        pts.Add(s);
                        pts.Add(s + dir * lenMm);
                    }
                    else if (bn.StartsWith("NTT_NOIGIAM_") || bn.StartsWith("NTT_NOICUNGRUOTGA_"))
                    {
                        int dFit = 20;
                        Match md = Regex.Match(bn, @"D(\d+)");
                        if (md.Success) int.TryParse(md.Groups[1].Value, out dFit);
                        double halfL = bn.StartsWith("NTT_NOIGIAM_")
                            ? ((2.1 * dFit + 12.0) / 2.0)
                            : ((2.2 * dFit + 10.0) / 2.0);
                        Vector3d dir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0);
                        Point3d c = new Point3d(br.Position.X, br.Position.Y, 0.0);
                        pts.Add(c - dir * halfL);
                        pts.Add(c + dir * halfL);
                    }
                    continue;
                }

                Polyline pl = ent as Polyline;
                if (pl != null && string.Equals(pl.Layer, LayerConduitCenter, StringComparison.OrdinalIgnoreCase) && pl.NumberOfVertices >= 2)
                {
                    Point3d p0 = pl.GetPoint3dAt(0);
                    Point3d pN = pl.GetPoint3dAt(pl.NumberOfVertices - 1);
                    pts.Add(new Point3d(p0.X, p0.Y, 0.0));
                    pts.Add(new Point3d(pN.X, pN.Y, 0.0));
                }
            }
            return pts;
        }

        /// <summary>
        /// Kiểm tra các Hộp chia ngả V240 (2/2L/3/4 ngả) bị ảnh hưởng sau khi xóa ống và tự động hạ cấp
        /// (4 -> 3 -> 2/2L -> 1) khớp chính xác các nhánh ống còn sống.
        /// (Phải gọi trong DocumentLock + ConduitAutoEraseService.BeginInternalScope(), ngoài Transaction đang mở).
        /// </summary>
        internal static int DowngradeV240BoxesAfterPipeErase(
            Database db,
            List<List<Point3d>> erasedPipePolys,
            HashSet<string> erasedRouteIds)
        {
            if (db == null || erasedPipePolys == null || erasedPipePolys.Count == 0) return 0;

            List<V240DowngradePlan> plans = new List<V240DowngradePlan>();

            // Phase 1: Quét chỉ đọc để lập kế hoạch hạ cấp
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                List<CachedV240Box> candidateBoxes = new List<CachedV240Box>();
                Dictionary<ObjectId, bool> boxBelongsToErasedRoute = new Dictionary<ObjectId, bool>();

                foreach (ObjectId oid in ms)
                {
                    if (!oid.IsValid || oid.IsErased) continue;
                    BlockReference br = tr.GetObject(oid, OpenMode.ForRead) as BlockReference;
                    if (br == null) continue;

                    CachedV240Box box = TryBuildCachedV240Box(br, tr);
                    if (box == null || box.Variant == "1") continue;

                    // Chỉ xét hộp nằm gần ít nhất 1 đầu mút ống vừa xóa
                    double nearR = box.MouthDistMm + 135.0;
                    bool nearErased = false;
                    for (int pi = 0; pi < erasedPipePolys.Count && !nearErased; pi++)
                    {
                        List<Point3d> poly = erasedPipePolys[pi];
                        if (poly == null || poly.Count < 2) continue;
                        Point3d p0 = new Point3d(poly[0].X, poly[0].Y, 0.0);
                        Point3d pN = new Point3d(poly[poly.Count - 1].X, poly[poly.Count - 1].Y, 0.0);
                        if (p0.DistanceTo(box.CenterPt) <= nearR || pN.DistanceTo(box.CenterPt) <= nearR)
                            nearErased = true;
                    }
                    if (!nearErased) continue;

                    candidateBoxes.Add(box);
                    string rt;
                    bool sameRt = erasedRouteIds != null && TryReadConduitRouteId(br, out rt) && erasedRouteIds.Contains(rt);
                    boxBelongsToErasedRoute[box.BoxId] = sameRt;
                }

                if (candidateBoxes.Count == 0)
                {
                    tr.Commit();
                    return 0;
                }

                List<Point3d> survivingPts = CollectSurvivingConduitConnectionPoints(ms, tr);

                for (int bi = 0; bi < candidateBoxes.Count; bi++)
                {
                    CachedV240Box box = candidateBoxes[bi];
                    int newMask = box.OccupiedMask;

                    for (int k = 0; k < 4; k++)
                    {
                        if ((box.OccupiedMask & (1 << k)) == 0) continue;
                        Vector3d dir = box.SlotDirs[k];
                        Point3d mouthPt = box.CenterPt + dir * box.MouthDistMm;

                        bool touchedErased = false;
                        for (int pi = 0; pi < erasedPipePolys.Count; pi++)
                        {
                            if (IsErasedEndpointOnV240Slot(erasedPipePolys[pi], mouthPt, dir))
                            {
                                touchedErased = true;
                                break;
                            }
                        }
                        if (!touchedErased) continue;

                        // Đảm bảo không còn ống/phụ kiện sống nào vẫn bám vào đúng ngả này
                        bool hasSurviving = false;
                        for (int si = 0; si < survivingPts.Count; si++)
                        {
                            if (survivingPts[si].DistanceTo(mouthPt) <= 22.0)
                            {
                                hasSurviving = true;
                                break;
                            }
                        }
                        if (!hasSurviving)
                        {
                            newMask &= ~(1 << k);
                        }
                    }

                    if (newMask == box.OccupiedMask) continue;

                    if (newMask == 0)
                    {
                        // Hộp 2L sinh ra theo chính tuyến vừa xóa sạch cả 2 nhánh -> xóa kèm cho gọn
                        bool ownedByRoute = boxBelongsToErasedRoute.ContainsKey(box.BoxId) && boxBelongsToErasedRoute[box.BoxId];
                        if (box.Variant == "2L" && ownedByRoute)
                        {
                            plans.Add(new V240DowngradePlan
                            {
                                OldBoxId = box.BoxId,
                                OldVariant = box.Variant,
                                EraseInsteadOfDowngrade = true
                            });
                        }
                        continue;
                    }

                    string tgtVar;
                    double tgtRot;
                    if (!ResolveV240VariantAndRotation(newMask, box.BaseRot, out tgtVar, out tgtRot)) continue;

                    BlockReference brPos = tr.GetObject(box.BoxId, OpenMode.ForRead) as BlockReference;
                    Point3d exactPos = (brPos != null) ? brPos.Position : box.CenterPt;

                    plans.Add(new V240DowngradePlan
                    {
                        OldBoxId = box.BoxId,
                        Position = exactPos,
                        LayerName = string.IsNullOrEmpty(box.LayerName) ? (box.IsSteel ? LayerSteelFit : LayerConduitFit) : box.LayerName,
                        DiameterMm = box.DiameterMm,
                        ElevationText = string.IsNullOrEmpty(box.ElevationText) ? "+3.20m" : box.ElevationText,
                        OldVariant = box.Variant,
                        TargetVariant = tgtVar,
                        TargetBlockName = GetRoundBoxBlockName(box.IsSteel, tgtVar, box.DiameterMm),
                        TargetRot = tgtRot,
                        EraseInsteadOfDowngrade = false
                    });
                }

                tr.Commit();
            }

            if (plans.Count == 0) return 0;

            // Phase 2: Preload toàn bộ Block đích ngoài Transaction ghi
            Dictionary<string, ObjectId> importedBtrs = new Dictionary<string, ObjectId>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < plans.Count; i++)
            {
                V240DowngradePlan pl = plans[i];
                if (pl.EraseInsteadOfDowngrade || string.IsNullOrEmpty(pl.TargetBlockName)) continue;
                if (!importedBtrs.ContainsKey(pl.TargetBlockName))
                {
                    importedBtrs[pl.TargetBlockName] = EnsureConduitBlockImported(db, pl.TargetBlockName);
                }
            }

            // Phase 3: Thực thi đổi block / hạ cấp an toàn
            int downgradedCount = 0;
            using (Transaction trW = db.TransactionManager.StartTransaction())
            {
                EnsureAllConduitLayers(db, trW);
                BlockTable bt = (BlockTable)trW.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)trW.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                string savedRouteId = _currentRouteId;
                _currentRouteId = null;
                try
                {
                    for (int i = 0; i < plans.Count; i++)
                    {
                        V240DowngradePlan pl = plans[i];
                        if (!pl.OldBoxId.IsValid || pl.OldBoxId.IsErased) continue;
                        BlockReference oldBr = trW.GetObject(pl.OldBoxId, OpenMode.ForWrite) as BlockReference;
                        if (oldBr == null || oldBr.IsErased) continue;

                        if (pl.EraseInsteadOfDowngrade)
                        {
                            oldBr.Erase(true);
                            continue;
                        }

                        ObjectId btrId;
                        if (!importedBtrs.TryGetValue(pl.TargetBlockName, out btrId) || btrId.IsNull) continue;

                        ConduitParams boxP = new ConduitParams
                        {
                            Kind = ConduitKind.Rigid,
                            DiameterMm = pl.DiameterMm,
                            ElevationText = pl.ElevationText
                        };
                        InsertBlockWithAtts(ms, trW, btrId, pl.Position, pl.TargetRot, new Scale3d(1, 1, 1), pl.LayerName, boxP, 0.0);
                        oldBr.Erase(true);
                        downgradedCount++;
                    }
                }
                finally
                {
                    _currentRouteId = savedRouteId;
                }

                trW.Commit();
            }

            return downgradedCount;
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
            public bool IsContinuousPolyline { get; set; }
            public string RunId { get; set; }
            public int HitSegmentIndex { get; set; }
            public bool CapStart { get; set; }
            public bool CapEnd { get; set; }
            public bool IsArcBendHit { get; set; }
            public Vector3d ArcLegInDir { get; set; }
            public Vector3d ArcLegOutDir { get; set; }
        }

        private static bool TryDetectArcBendAtSegment(
            Polyline pl,
            Matrix3d xform,
            int k,
            Point3d pt2d,
            int diamMm,
            out Point3d cornerPt,
            out Vector3d legInDir,
            out Vector3d legOutDir,
            out double hitScoreDist)
        {
            cornerPt = Point3d.Origin;
            legInDir = Vector3d.XAxis;
            legOutDir = Vector3d.YAxis;
            hitScoreDist = double.MaxValue;
            if (pl == null || k < 0 || k >= pl.NumberOfVertices - 1) return false;
            if (pl.GetSegmentType(k) != SegmentType.Arc) return false;

            try
            {
                CircularArc2d arc2d = pl.GetArcSegment2dAt(k);
                double bulge = Math.Abs(pl.GetBulgeAt(k));
                double sweep = 4.0 * Math.Atan(bulge);
                if (arc2d == null || arc2d.Radius < 10.0) return false;
                if (sweep < 1.0 || sweep > 2.15) return false; // chỉ áp dụng cho cung bo ~90° (57°..123°)

                double tanHalf = Math.Tan(sweep * 0.5);
                if (tanHalf < 1e-4) return false;

                Vector2d rStart = arc2d.StartPoint - arc2d.Center;
                Vector2d rEnd = arc2d.EndPoint - arc2d.Center;
                Vector2d tanIn2 = arc2d.IsClockWise
                    ? new Vector2d(rStart.Y, -rStart.X)
                    : new Vector2d(-rStart.Y, rStart.X);
                Vector2d tanOut2 = arc2d.IsClockWise
                    ? new Vector2d(rEnd.Y, -rEnd.X)
                    : new Vector2d(-rEnd.Y, rEnd.X);
                if (tanIn2.Length < 1e-6 || tanOut2.Length < 1e-6) return false;

                tanIn2 = tanIn2.GetNormal();
                tanOut2 = tanOut2.GetNormal();
                double setback = arc2d.Radius * tanHalf;
                Point3d locCorner = new Point3d(
                    arc2d.StartPoint.X + tanIn2.X * setback,
                    arc2d.StartPoint.Y + tanIn2.Y * setback,
                    0.0);
                Point3d wCorner = locCorner.TransformBy(xform);
                cornerPt = new Point3d(wCorner.X, wCorner.Y, 0.0);

                Point3d wArcStart = new Point3d(arc2d.StartPoint.X, arc2d.StartPoint.Y, 0.0).TransformBy(xform);
                Point3d wArcEnd = new Point3d(arc2d.EndPoint.X, arc2d.EndPoint.Y, 0.0).TransformBy(xform);
                Point3d wArcStart2 = new Point3d(wArcStart.X, wArcStart.Y, 0.0);
                Point3d wArcEnd2 = new Point3d(wArcEnd.X, wArcEnd.Y, 0.0);

                Vector3d vIn = wArcStart2 - cornerPt;
                Vector3d vOut = wArcEnd2 - cornerPt;
                if (vIn.Length < 1e-4 || vOut.Length < 1e-4) return false;
                legInDir = vIn.GetNormal();
                legOutDir = vOut.GetNormal();

                // Khoảng cách từ pt2d tới cung tròn (chỉ tính nếu nằm trong góc quét của cung)
                Point3d wCenter = new Point3d(arc2d.Center.X, arc2d.Center.Y, 0.0).TransformBy(xform);
                Point3d wCenter2 = new Point3d(wCenter.X, wCenter.Y, 0.0);
                double wRadius = wCenter2.DistanceTo(wArcStart2);
                double dCorner = pt2d.DistanceTo(cornerPt);

                double dArc = double.MaxValue;
                Point3d wMid = new Point3d(
                    arc2d.Center.X + (rStart.X + rEnd.X) * 0.5,
                    arc2d.Center.Y + (rStart.Y + rEnd.Y) * 0.5,
                    0.0);
                Vector2d midDir = new Vector2d(wMid.X - arc2d.Center.X, wMid.Y - arc2d.Center.Y);
                if (midDir.Length > 1e-6)
                {
                    midDir = midDir.GetNormal();
                    Point3d wMidPt = new Point3d(
                        arc2d.Center.X + midDir.X * arc2d.Radius,
                        arc2d.Center.Y + midDir.Y * arc2d.Radius,
                        0.0).TransformBy(xform);
                    Point3d wMidPt2 = new Point3d(wMidPt.X, wMidPt.Y, 0.0);
                    Vector3d relC = pt2d - wCenter2;
                    Vector3d midVec = (wMidPt2 - wCenter2).GetNormal();
                    if (relC.Length > 1e-3 && relC.GetNormal().DotProduct(midVec) >= Math.Cos(sweep * 0.55))
                    {
                        dArc = Math.Abs(relC.Length - wRadius);
                    }
                    else
                    {
                        dArc = Math.Min(pt2d.DistanceTo(wArcStart2), Math.Min(pt2d.DistanceTo(wArcEnd2), pt2d.DistanceTo(wMidPt2)));
                    }
                }

                double arcTol = Math.Max(45.0, diamMm * 2.0);
                double cornerTol = Math.Max(55.0, wRadius * 0.72);
                if (dArc <= arcTol || dCorner <= cornerTol)
                {
                    // Ưu tiên bắt cung bo tròn hơn đoạn thẳng kề khi người dùng click trực tiếp trên/gần cung
                    hitScoreDist = Math.Min(dArc, dCorner * 0.45) * 0.85;
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static bool TryResolveArcBendBranchDir(DetectedConduitHit arcHit, Vector3d desiredOutDir, out Vector3d snappedBranchDir)
        {
            snappedBranchDir = Vector3d.XAxis;
            if (arcHit == null || !arcHit.IsArcBendHit || desiredOutDir.Length < 1e-6) return false;
            Vector3d u = new Vector3d(desiredOutDir.X, desiredOutDir.Y, 0.0).GetNormal();
            // Tránh trùng hướng với 2 nhánh cũ đã tồn tại
            if (u.DotProduct(arcHit.ArcLegInDir) > 0.7 || u.DotProduct(arcHit.ArcLegOutDir) > 0.7)
                return false;

            Vector3d cand1 = -arcHit.ArcLegInDir;
            Vector3d cand2 = -arcHit.ArcLegOutDir;
            double d1 = u.DotProduct(cand1);
            double d2 = u.DotProduct(cand2);
            if (d1 >= d2 && d1 > 0.45)
            {
                snappedBranchDir = cand1;
                return true;
            }
            if (d2 > 0.45)
            {
                snappedBranchDir = cand2;
                return true;
            }
            return false;
        }

        private static Polyline FindCenterlinePolylineInBlock(BlockReference br, Transaction tr)
        {
            if (br == null || tr == null) return null;
            try
            {
                BlockTableRecord btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                if (btr == null) return null;
                Polyline fallbackPl = null;
                foreach (ObjectId eid in btr)
                {
                    if (!eid.IsValid || eid.IsErased) continue;
                    Polyline pl = tr.GetObject(eid, OpenMode.ForRead) as Polyline;
                    if (pl == null) continue;
                    if (!string.Equals(pl.Layer, LayerConduitCenter, StringComparison.OrdinalIgnoreCase)) continue;
                    string rId;
                    bool isCenter, cS, cE;
                    if (TryReadConduitRunMeta(pl, out rId, out isCenter, out cS, out cE) && isCenter)
                        return pl;
                    if (fallbackPl == null) fallbackPl = pl;
                }
                return fallbackPl;
            }
            catch { return null; }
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

                    Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null) continue;

                    // A. Quét tuyến ống cứng uốn liên tục dạng Polyline (tương thích ngược)
                    Polyline pl = ent as Polyline;
                    if (pl != null && string.Equals(pl.Layer, LayerConduitCenter, StringComparison.OrdinalIgnoreCase))
                    {
                        string runId;
                        bool isCenter, capS, capE;
                        if (TryReadConduitRunMeta(pl, out runId, out isCenter, out capS, out capE) && isCenter)
                        {
                            ConduitKind xdKind;
                            int xdDiam;
                            string xdElev;
                            double xdLen;
                            if (TryReadConduitXData(pl, out xdKind, out xdDiam, out xdElev, out xdLen))
                            {
                                int segTotal = pl.NumberOfVertices - 1;
                                for (int k = 0; k < segTotal; k++)
                                {
                                    if (pl.GetSegmentType(k) == SegmentType.Arc && xdKind == ConduitKind.Rigid)
                                    {
                                        Point3d arcCorner;
                                        Vector3d legIn, legOut;
                                        double arcScore;
                                        if (TryDetectArcBendAtSegment(pl, Matrix3d.Identity, k, pt2d, xdDiam, out arcCorner, out legIn, out legOut, out arcScore) &&
                                            arcScore < bestDist)
                                        {
                                            bestDist = arcScore;
                                            best = new DetectedConduitHit
                                            {
                                                BlockId = id,
                                                Kind = xdKind,
                                                DiameterMm = xdDiam,
                                                ElevationText = xdElev ?? "",
                                                StartPt = arcCorner,
                                                EndPt = arcCorner,
                                                Dir = legOut,
                                                Normal = legIn,
                                                LengthMm = 2000.0,
                                                ProjAlong = 1000.0,
                                                CenterPt = arcCorner,
                                                IsAtEndpoint = false,
                                                IsAtEnd = false,
                                                IsContinuousPolyline = true,
                                                RunId = runId,
                                                HitSegmentIndex = k,
                                                CapStart = capS,
                                                CapEnd = capE,
                                                IsArcBendHit = true,
                                                ArcLegInDir = legIn,
                                                ArcLegOutDir = legOut
                                            };
                                        }
                                        continue;
                                    }
                                    if (pl.GetSegmentType(k) != SegmentType.Line) continue;
                                    Point3d pA = pl.GetPoint3dAt(k);
                                    Point3d pB = pl.GetPoint3dAt(k + 1);
                                    Point3d s2 = new Point3d(pA.X, pA.Y, 0.0);
                                    Point3d e2 = new Point3d(pB.X, pB.Y, 0.0);
                                    Vector3d vSeg = e2 - s2;
                                    double sLen = vSeg.Length;
                                    if (sLen < 15.0) continue;

                                    Vector3d sDir = vSeg.GetNormal();
                                    Vector3d sNorm = new Vector3d(-sDir.Y, sDir.X, 0.0);
                                    Vector3d rel = pt2d - s2;
                                    double tAlong = rel.DotProduct(sDir);
                                    double dPerp = Math.Abs(rel.DotProduct(sNorm));

                                    if (tAlong < -35.0 || tAlong > sLen + 35.0) continue;
                                    double tol = Math.Max(35.0, xdDiam * 1.4);
                                    if (dPerp > tol) continue;

                                    if (dPerp < bestDist)
                                    {
                                        bestDist = dPerp;
                                        bool nearStart = (k == 0) && Math.Abs(tAlong) <= 35.0;
                                        bool nearEnd = (k == segTotal - 1) && Math.Abs(tAlong - sLen) <= 35.0;
                                        double clampedT = Math.Max(0.0, Math.Min(sLen, tAlong));

                                        best = new DetectedConduitHit
                                        {
                                            BlockId = id,
                                            Kind = xdKind,
                                            DiameterMm = xdDiam,
                                            ElevationText = xdElev ?? "",
                                            StartPt = s2,
                                            EndPt = e2,
                                            Dir = sDir,
                                            Normal = sNorm,
                                            LengthMm = sLen,
                                            ProjAlong = clampedT,
                                            CenterPt = s2 + sDir * clampedT,
                                            IsAtEndpoint = nearStart || nearEnd,
                                            IsAtEnd = nearEnd && !nearStart,
                                            IsContinuousPolyline = true,
                                            RunId = runId,
                                            HitSegmentIndex = k,
                                            CapStart = capS,
                                            CapEnd = capE
                                        };
                                    }
                                }
                            }
                        }
                        continue;
                    }

                    BlockReference br = ent as BlockReference;
                    if (br == null) continue;

                    string bn = GetEffectiveBlockName(br, tr).ToUpperInvariant();

                    // B. Quét Block ống cứng / ruột gà uốn liên tục duy nhất (NTT_OngCungLien_D*_* / NTT_RuotGaLien_D*_*)
                    Match mLien = Regex.Match(bn, @"^NTT_(ONGCUNGLIEN|RUOTGALIEN)_D(\d+)_");
                    if (mLien.Success)
                    {
                        ConduitKind lienKind = (mLien.Groups[1].Value == "RUOTGALIEN") ? ConduitKind.Flex : ConduitKind.Rigid;
                        int diamL = 20;
                        int.TryParse(mLien.Groups[2].Value, out diamL);
                        diamL = ConduitParams.NormalizeDiameter(diamL);

                        ConduitKind xdKindL;
                        int xdDiamL;
                        string xdElevL;
                        double xdLenL;
                        if (TryReadConduitXData(br, out xdKindL, out xdDiamL, out xdElevL, out xdLenL))
                        {
                            diamL = xdDiamL;
                        }
                        else
                        {
                            xdElevL = "";
                        }

                        string runIdL;
                        bool isCL, capSL, capEL;
                        if (!TryReadConduitRunMeta(br, out runIdL, out isCL, out capSL, out capEL))
                        {
                            capSL = true;
                            capEL = true;
                        }

                        Polyline blkPl = FindCenterlinePolylineInBlock(br, tr);
                        if (blkPl != null && blkPl.NumberOfVertices >= 2)
                        {
                            Matrix3d xform = br.BlockTransform;
                            int segTotal = blkPl.NumberOfVertices - 1;
                            for (int k = 0; k < segTotal; k++)
                            {
                                if (blkPl.GetSegmentType(k) == SegmentType.Arc && lienKind == ConduitKind.Rigid)
                                {
                                    Point3d arcCorner;
                                    Vector3d legIn, legOut;
                                    double arcScore;
                                    if (TryDetectArcBendAtSegment(blkPl, xform, k, pt2d, diamL, out arcCorner, out legIn, out legOut, out arcScore) &&
                                        arcScore < bestDist)
                                    {
                                        bestDist = arcScore;
                                        best = new DetectedConduitHit
                                        {
                                            BlockId = id,
                                            Kind = lienKind,
                                            DiameterMm = diamL,
                                            ElevationText = xdElevL ?? "",
                                            StartPt = arcCorner,
                                            EndPt = arcCorner,
                                            Dir = legOut,
                                            Normal = legIn,
                                            LengthMm = 2000.0,
                                            ProjAlong = 1000.0,
                                            CenterPt = arcCorner,
                                            IsAtEndpoint = false,
                                            IsAtEnd = false,
                                            IsContinuousPolyline = true,
                                            RunId = runIdL,
                                            HitSegmentIndex = k,
                                            CapStart = capSL,
                                            CapEnd = capEL,
                                            IsArcBendHit = true,
                                            ArcLegInDir = legIn,
                                            ArcLegOutDir = legOut
                                        };
                                    }
                                    continue;
                                }
                                if (blkPl.GetSegmentType(k) != SegmentType.Line) continue;
                                Point3d pA = blkPl.GetPoint3dAt(k).TransformBy(xform);
                                Point3d pB = blkPl.GetPoint3dAt(k + 1).TransformBy(xform);
                                Point3d s2 = new Point3d(pA.X, pA.Y, 0.0);
                                Point3d e2 = new Point3d(pB.X, pB.Y, 0.0);
                                Vector3d vSeg = e2 - s2;
                                double sLen = vSeg.Length;
                                if (sLen < 15.0) continue;

                                Vector3d sDir = vSeg.GetNormal();
                                Vector3d sNorm = new Vector3d(-sDir.Y, sDir.X, 0.0);
                                Vector3d rel = pt2d - s2;
                                double tAlong = rel.DotProduct(sDir);
                                double dPerp = Math.Abs(rel.DotProduct(sNorm));

                                if (tAlong < -35.0 || tAlong > sLen + 35.0) continue;
                                double tol = Math.Max(35.0, diamL * 1.4);
                                if (dPerp > tol) continue;

                                if (dPerp < bestDist)
                                {
                                    bestDist = dPerp;
                                    bool nearStart = (k == 0) && Math.Abs(tAlong) <= 35.0;
                                    bool nearEnd = (k == segTotal - 1) && Math.Abs(tAlong - sLen) <= 35.0;
                                    double clampedT = Math.Max(0.0, Math.Min(sLen, tAlong));

                                    best = new DetectedConduitHit
                                    {
                                        BlockId = id,
                                        Kind = lienKind,
                                        DiameterMm = diamL,
                                        ElevationText = xdElevL ?? "",
                                        StartPt = s2,
                                        EndPt = e2,
                                        Dir = sDir,
                                        Normal = sNorm,
                                        LengthMm = sLen,
                                        ProjAlong = clampedT,
                                        CenterPt = s2 + sDir * clampedT,
                                        IsAtEndpoint = nearStart || nearEnd,
                                        IsAtEnd = nearEnd && !nearStart,
                                        IsContinuousPolyline = true,
                                        RunId = runIdL,
                                        HitSegmentIndex = k,
                                        CapStart = capSL,
                                        CapEnd = capEL
                                    };
                                }
                            }
                        }
                        continue;
                    }

                    // C. Quét block ống cứng / ruột gà truyền thống (NTT_OngCung_D* / NTT_RuotGa_Thang_D*)
                    Match m = Regex.Match(bn, @"^NTT_(ONGCUNG|RUOTGA_THANG)_D(\d+)$");
                    if (!m.Success) continue;

                    ConduitKind kind = (m.Groups[1].Value == "RUOTGA_THANG") ? ConduitKind.Flex : ConduitKind.Rigid;
                    int diam = 20;
                    int.TryParse(m.Groups[2].Value, out diam);
                    diam = ConduitParams.NormalizeDiameter(diam);

                    double baseLen = (kind == ConduitKind.Flex) ? 500.0 : 1000.0;
                    double segLen = Math.Abs(br.ScaleFactors.X) * baseLen;

                    ConduitKind xdKindB;
                    int xdDiamB;
                    string xdElevB;
                    double xdLenB;
                    if (TryReadConduitXData(br, out xdKindB, out xdDiamB, out xdElevB, out xdLenB))
                    {
                        if (xdLenB > 10.0) segLen = xdLenB;
                    }
                    else
                    {
                        xdElevB = "";
                    }

                    if (segLen < 15.0) continue;

                    Point3d pStart = new Point3d(br.Position.X, br.Position.Y, 0.0);
                    Vector3d dir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                    Vector3d normal = new Vector3d(-dir.Y, dir.X, 0.0);
                    Point3d pEnd = pStart + dir * segLen;

                    Vector3d relB = pt2d - pStart;
                    double tAlongB = relB.DotProduct(dir);
                    double dPerpB = Math.Abs(relB.DotProduct(normal));

                    if (tAlongB < -35.0 || tAlongB > segLen + 35.0) continue;
                    double tolB = Math.Max(35.0, diam * 1.4);
                    if (dPerpB > tolB) continue;

                    if (dPerpB < bestDist)
                    {
                        bestDist = dPerpB;
                        bool nearStart = Math.Abs(tAlongB) <= 35.0;
                        bool nearEnd = Math.Abs(tAlongB - segLen) <= 35.0;
                        double clampedT = Math.Max(0.0, Math.Min(segLen, tAlongB));

                        best = new DetectedConduitHit
                        {
                            BlockId = id,
                            Kind = kind,
                            DiameterMm = diam,
                            ElevationText = xdElevB,
                            StartPt = pStart,
                            EndPt = pEnd,
                            Dir = dir,
                            Normal = normal,
                            LengthMm = segLen,
                            ProjAlong = clampedT,
                            CenterPt = pStart + dir * clampedT,
                            IsAtEndpoint = nearStart || nearEnd,
                            IsAtEnd = nearEnd && !nearStart,
                            IsContinuousPolyline = false
                        };
                    }
                }
                tr.Commit();
            }
            return best;
        }

        private static string GetReducerBlockName(int d1, int d2, bool isSteel = false)
        {
            int big = Math.Max(d1, d2);
            int small = Math.Min(d1, d2);
            if (isSteel)
            {
                if (big == 25 && small == 20) return "NTT_Thep_NoiGiam_D25x20";
                if (big == 32 && small == 25) return "NTT_Thep_NoiGiam_D32x25";
                if (big == 40 && small == 32) return "NTT_Thep_NoiGiam_D40x32";
                if (big == 50 && small == 40) return "NTT_Thep_NoiGiam_D50x40";
                return null;
            }
            if (big == 20 && small == 16) return "NTT_NoiGiam_D20x16";
            if (big == 25 && small == 20) return "NTT_NoiGiam_D25x20";
            if (big == 32 && small == 25) return "NTT_NoiGiam_D32x25";
            if (big == 40 && small == 32) return "NTT_NoiGiam_D40x32";
            return null;
        }

        private static void SplitCenterlinePolylineCorners(
            Polyline centerPl,
            Matrix3d xform,
            int splitSegIdx,
            Point3d cutLeftPt,
            Point3d cutRightPt,
            out List<Point3d> leftPts,
            out List<Point3d> rightPts)
        {
            leftPts = new List<Point3d>();
            rightPts = new List<Point3d>();
            if (centerPl == null || centerPl.NumberOfVertices < 2) return;

            int vCount = centerPl.NumberOfVertices;
            int segTotal = vCount - 1;

            Point3d pFirst = centerPl.GetPoint3dAt(0).TransformBy(xform);
            leftPts.Add(new Point3d(pFirst.X, pFirst.Y, 0.0));

            for (int k = 0; k < segTotal; k++)
            {
                SegmentType st = centerPl.GetSegmentType(k);
                if (st == SegmentType.Arc)
                {
                    try
                    {
                        CircularArc2d arc2d = centerPl.GetArcSegment2dAt(k);
                        double bulge = Math.Abs(centerPl.GetBulgeAt(k));
                        double sweep = 4.0 * Math.Atan(bulge);
                        double tanHalf = Math.Tan(sweep * 0.5);
                        if (arc2d != null && tanHalf > 1e-4)
                        {
                            Vector2d rStart = arc2d.StartPoint - arc2d.Center;
                            Vector2d tanIn = arc2d.IsClockWise
                                ? new Vector2d(rStart.Y, -rStart.X)
                                : new Vector2d(-rStart.Y, rStart.X);
                            if (tanIn.Length > 1e-6)
                            {
                                tanIn = tanIn.GetNormal();
                                double setback = arc2d.Radius * tanHalf;
                                Point3d localCorner = new Point3d(
                                    arc2d.StartPoint.X + tanIn.X * setback,
                                    arc2d.StartPoint.Y + tanIn.Y * setback,
                                    0.0);
                                Point3d wCorner = localCorner.TransformBy(xform);
                                Point3d cornerPt = new Point3d(wCorner.X, wCorner.Y, 0.0);
                                if (k < splitSegIdx) leftPts.Add(cornerPt);
                                else if (k > splitSegIdx) rightPts.Add(cornerPt);
                            }
                        }
                    }
                    catch { }
                }
                else if (st == SegmentType.Line)
                {
                    if (k + 1 < vCount - 1 && centerPl.GetSegmentType(k + 1) != SegmentType.Arc)
                    {
                        Point3d pv = centerPl.GetPoint3dAt(k + 1).TransformBy(xform);
                        Point3d pt2 = new Point3d(pv.X, pv.Y, 0.0);
                        if (k < splitSegIdx) leftPts.Add(pt2);
                        else if (k > splitSegIdx) rightPts.Add(pt2);
                    }
                }
            }

            Point3d cutL2 = new Point3d(cutLeftPt.X, cutLeftPt.Y, 0.0);
            if (leftPts.Count > 0 && leftPts[leftPts.Count - 1].DistanceTo(cutL2) > 5.0)
                leftPts.Add(cutL2);

            Point3d cutR2 = new Point3d(cutRightPt.X, cutRightPt.Y, 0.0);
            rightPts.Insert(0, cutR2);
            Point3d pLast = centerPl.GetPoint3dAt(vCount - 1).TransformBy(xform);
            Point3d pLast2 = new Point3d(pLast.X, pLast.Y, 0.0);
            if (rightPts[rightPts.Count - 1].DistanceTo(pLast2) > 5.0)
                rightPts.Add(pLast2);
        }

        internal static List<Point3d> ExtractCenterlineSamplePointsFromPipe(BlockReference br, Transaction tr)
        {
            List<Point3d> pts = new List<Point3d>();
            if (br == null || tr == null) return pts;
            try
            {
                string bn = GetEffectiveBlockName(br, tr).ToUpperInvariant();
                if (bn.StartsWith("NTT_ONGCUNGLIEN_") || bn.StartsWith("NTT_RUOTGALIEN_"))
                {
                    Polyline cPl = FindCenterlinePolylineInBlock(br, tr);
                    if (cPl != null && cPl.NumberOfVertices >= 2)
                    {
                        Matrix3d xf = br.BlockTransform;
                        for (int i = 0; i < cPl.NumberOfVertices; i++)
                        {
                            Point3d p = cPl.GetPoint3dAt(i).TransformBy(xf);
                            pts.Add(new Point3d(p.X, p.Y, 0.0));
                        }
                        return pts;
                    }
                }

                Match m = Regex.Match(bn, @"^NTT_(ONGCUNG|RUOTGA_THANG)_D(\d+)$");
                if (m.Success)
                {
                    double baseLen = (m.Groups[1].Value == "RUOTGA_THANG") ? 500.0 : 1000.0;
                    double segLen = Math.Abs(br.ScaleFactors.X) * baseLen;
                    ConduitKind xk; int xd; string xe; double xl;
                    if (TryReadConduitXData(br, out xk, out xd, out xe, out xl) && xl > 10.0) segLen = xl;
                    Point3d p0 = new Point3d(br.Position.X, br.Position.Y, 0.0);
                    Vector3d dir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                    pts.Add(p0);
                    pts.Add(p0 + dir * segLen);
                }
            }
            catch { }
            return pts;
        }

        private class ExtractedPipeInfo
        {
            public ObjectId EntityId;
            public ObjectId BtrIdToPurge;
            public ConduitKind Kind;
            public int DiameterMm;
            public string ElevationText;
            public string RouteId;
            public bool CapStart;
            public bool CapEnd;
            public List<Point3d> CornerPts;
        }

        private static ExtractedPipeInfo ExtractPipeCornerInfo(BlockReference br, Transaction tr)
        {
            if (br == null || tr == null) return null;
            string bn = GetEffectiveBlockName(br, tr).ToUpperInvariant();

            Match mLien = Regex.Match(bn, @"^NTT_(ONGCUNGLIEN|RUOTGALIEN)_D(\d+)_");
            if (mLien.Success)
            {
                ConduitKind kind = (mLien.Groups[1].Value == "RUOTGALIEN") ? ConduitKind.Flex : ConduitKind.Rigid;
                int diam = 20;
                int.TryParse(mLien.Groups[2].Value, out diam);
                diam = ConduitParams.NormalizeDiameter(diam);

                ConduitKind xk; int xd; string xe; double xl;
                if (TryReadConduitXData(br, out xk, out xd, out xe, out xl)) diam = xd;
                else xe = "+3.20m";

                string runId; bool isC, capS, capE;
                if (!TryReadConduitRunMeta(br, out runId, out isC, out capS, out capE)) { capS = true; capE = true; }
                string routeId;
                TryReadConduitRouteId(br, out routeId);

                Polyline cPl = FindCenterlinePolylineInBlock(br, tr);
                if (cPl == null || cPl.NumberOfVertices < 2) return null;

                Matrix3d xform = br.BlockTransform;
                List<Point3d> corners = new List<Point3d>();
                int vCount = cPl.NumberOfVertices;
                Point3d p0 = cPl.GetPoint3dAt(0).TransformBy(xform);
                corners.Add(new Point3d(p0.X, p0.Y, 0.0));

                for (int k = 0; k < vCount - 1; k++)
                {
                    SegmentType st = cPl.GetSegmentType(k);
                    if (st == SegmentType.Arc)
                    {
                        try
                        {
                            CircularArc2d arc2d = cPl.GetArcSegment2dAt(k);
                            double bulge = Math.Abs(cPl.GetBulgeAt(k));
                            double sweep = 4.0 * Math.Atan(bulge);
                            double tanHalf = Math.Tan(sweep * 0.5);
                            if (arc2d != null && tanHalf > 1e-4)
                            {
                                Vector2d rStart = arc2d.StartPoint - arc2d.Center;
                                Vector2d tanIn = arc2d.IsClockWise
                                    ? new Vector2d(rStart.Y, -rStart.X)
                                    : new Vector2d(-rStart.Y, rStart.X);
                                if (tanIn.Length > 1e-6)
                                {
                                    tanIn = tanIn.GetNormal();
                                    double sb = arc2d.Radius * tanHalf;
                                    Point3d locCorner = new Point3d(
                                        arc2d.StartPoint.X + tanIn.X * sb,
                                        arc2d.StartPoint.Y + tanIn.Y * sb, 0.0);
                                    Point3d wCorner = locCorner.TransformBy(xform);
                                    Point3d c2 = new Point3d(wCorner.X, wCorner.Y, 0.0);
                                    if (corners[corners.Count - 1].DistanceTo(c2) > 3.0) corners.Add(c2);
                                }
                            }
                        }
                        catch { }
                    }
                    else if (st == SegmentType.Line)
                    {
                        if (k + 1 < vCount - 1 && cPl.GetSegmentType(k + 1) != SegmentType.Arc)
                        {
                            Point3d pv = cPl.GetPoint3dAt(k + 1).TransformBy(xform);
                            Point3d p2 = new Point3d(pv.X, pv.Y, 0.0);
                            if (corners[corners.Count - 1].DistanceTo(p2) > 3.0) corners.Add(p2);
                        }
                    }
                }

                Point3d pLast = cPl.GetPoint3dAt(vCount - 1).TransformBy(xform);
                Point3d pLast2 = new Point3d(pLast.X, pLast.Y, 0.0);
                if (corners[corners.Count - 1].DistanceTo(pLast2) > 3.0) corners.Add(pLast2);
                if (corners.Count < 2) return null;

                return new ExtractedPipeInfo
                {
                    EntityId = br.ObjectId,
                    BtrIdToPurge = br.BlockTableRecord,
                    Kind = kind,
                    DiameterMm = diam,
                    ElevationText = string.IsNullOrEmpty(xe) ? "+3.20m" : xe,
                    RouteId = routeId,
                    CapStart = capS,
                    CapEnd = capE,
                    CornerPts = corners
                };
            }

            Match mStd = Regex.Match(bn, @"^NTT_(ONGCUNG|RUOTGA_THANG)_D(\d+)$");
            if (mStd.Success)
            {
                ConduitKind kind = (mStd.Groups[1].Value == "RUOTGA_THANG") ? ConduitKind.Flex : ConduitKind.Rigid;
                int diam = 20;
                int.TryParse(mStd.Groups[2].Value, out diam);
                diam = ConduitParams.NormalizeDiameter(diam);

                double baseLen = (kind == ConduitKind.Flex) ? 500.0 : 1000.0;
                double segLen = Math.Abs(br.ScaleFactors.X) * baseLen;
                ConduitKind xk; int xd; string xe; double xl;
                if (TryReadConduitXData(br, out xk, out xd, out xe, out xl))
                {
                    if (xl > 10.0) segLen = xl;
                }
                else xe = "+3.20m";

                string routeId;
                TryReadConduitRouteId(br, out routeId);
                Point3d pStart = new Point3d(br.Position.X, br.Position.Y, 0.0);
                Vector3d dir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                Point3d pEnd = pStart + dir * segLen;

                return new ExtractedPipeInfo
                {
                    EntityId = br.ObjectId,
                    BtrIdToPurge = ObjectId.Null,
                    Kind = kind,
                    DiameterMm = diam,
                    ElevationText = string.IsNullOrEmpty(xe) ? "+3.20m" : xe,
                    RouteId = routeId,
                    CapStart = true,
                    CapEnd = true,
                    CornerPts = new List<Point3d> { pStart, pEnd }
                };
            }

            return null;
        }

        /// <summary>
        /// Cắt thân ống cứng chính (hỗ trợ cả Block NTT_OngCung_D*, Block uốn liền NTT_OngCungLien_D*_* và LWPOLYLINE)
        /// và luôn chèn Hộp chia ngả 3 ngả kiểu V (V240: NTT_BoxChiaNga_3_D*) tại mọi điểm rẽ/đâm nhánh.
        /// Trả về điểm miệng nhánh để bắt đầu ống nhánh khít 0.00mm.
        /// </summary>
        private static double MinDistanceToPolyline2d(List<Point3d> polyPts, Point3d pt)
        {
            if (polyPts == null || polyPts.Count < 2) return double.MaxValue;
            Point3d p2 = new Point3d(pt.X, pt.Y, 0.0);
            double best = double.MaxValue;
            for (int i = 0; i < polyPts.Count - 1; i++)
            {
                Point3d a = new Point3d(polyPts[i].X, polyPts[i].Y, 0.0);
                Point3d b = new Point3d(polyPts[i + 1].X, polyPts[i + 1].Y, 0.0);
                Vector3d v = b - a;
                double lenSq = v.LengthSqrd;
                double d;
                if (lenSq < 1e-6) d = p2.DistanceTo(a);
                else
                {
                    double t = Math.Max(0.0, Math.Min(1.0, (p2 - a).DotProduct(v) / lenSq));
                    Point3d proj = a + v * t;
                    d = p2.DistanceTo(proj);
                }
                if (d < best) best = d;
            }
            return best;
        }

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
            // Đọc vật liệu thực tế & ROUTE_ID gốc từ ống chính bị cắt trước khi preload block
            ConduitMaterial mainMat = branchParams.Material;
            string oldMainRouteId = null;
            if (hit.BlockId.IsValid && !hit.BlockId.IsErased)
            {
                using (Transaction trPeek = doc.Database.TransactionManager.StartTransaction())
                {
                    Entity hitEnt = trPeek.GetObject(hit.BlockId, OpenMode.ForRead) as Entity;
                    if (hitEnt != null)
                    {
                        ConduitMaterial detectedMat;
                        if (TryReadConduitMaterial(hitEnt, out detectedMat))
                            mainMat = detectedMat;
                        else if (string.Equals(hitEnt.Layer, LayerSteelRigid, StringComparison.OrdinalIgnoreCase))
                            mainMat = ConduitMaterial.SteelEmt;
                        else
                            mainMat = ConduitMaterial.Pvc;
                        TryReadConduitRouteId(hitEnt, out oldMainRouteId);
                    }
                    trPeek.Commit();
                }
            }

            bool isMainSteel = (mainMat == ConduitMaterial.SteelEmt || mainMat == ConduitMaterial.SteelImc);
            string juncBlockName = GetRoundBoxBlockName(isMainSteel, "3", dMain);

            // Khoảng cắt khớp 0.00mm theo kích thước thực tế Hộp tròn V240 / Hộp thép tròn: rb + s
            double halfCut = Math.Max(32.5, 1.32 * dMain) + 0.85 * dMain;

            // Xoay Hộp tròn 3 ngả sao cho nhánh +Y trùng cổ rẽ 90° (2 ngả thẳng 0° & 180° nằm dọc 2 ống thẳng hàng)
            Vector3d boxBranchPortDir = branchDir;
            if (hit.IsArcBendHit)
            {
                if (branchDir.DotProduct(hit.ArcLegInDir) < -0.7)
                    boxBranchPortDir = hit.ArcLegOutDir;
                else if (branchDir.DotProduct(hit.ArcLegOutDir) < -0.7)
                    boxBranchPortDir = hit.ArcLegInDir;
            }
            double rotJunc = Math.Atan2(boxBranchPortDir.Y, boxBranchPortDir.X) - Math.PI / 2.0;
            branchMouthPt = hit.CenterPt + branchDir * halfCut;

            string branchRedName = (branchParams.Kind == ConduitKind.Rigid && branchParams.DiameterMm != dMain)
                ? GetReducerBlockName(dMain, branchParams.DiameterMm)
                : null;

            ConduitParams mainP = branchParams.Clone();
            mainP.Material = mainMat;
            mainP.Kind = ConduitKind.Rigid;
            mainP.DiameterMm = dMain;
            mainP.JunctionMode = ConduitJunctionMode.ElbowAndTee;
            mainP.ElevationText = string.IsNullOrEmpty(hit.ElevationText) ? branchParams.ElevationText : hit.ElevationText;

            using (ConduitAutoEraseService.BeginInternalScope())
            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId juncBtrId = EnsureConduitBlockImported(doc.Database, juncBlockName);
                ObjectId pipeBtrId = hit.IsContinuousPolyline ? ObjectId.Null : EnsureConduitBlockImported(doc.Database, GetStraightPipeBlockName(mainP, dMain));
                ObjectId branchRedBtrId = !string.IsNullOrEmpty(branchRedName) ? EnsureConduitBlockImported(doc.Database, branchRedName) : ObjectId.Null;
                if (juncBtrId.IsNull || (!hit.IsContinuousPolyline && pipeBtrId.IsNull)) return false;

                string savedRouteId = _currentRouteId;
                string leftRouteId = Guid.NewGuid().ToString("N").Substring(0, 10);
                string rightRouteId = Guid.NewGuid().ToString("N").Substring(0, 10);

                try
                {
                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    EnsureAllConduitLayers(doc.Database, tr);
                    BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    List<Point3d> leftPts = null, rightPts = null;

                    if (hit.IsContinuousPolyline && hit.BlockId.IsValid && !hit.BlockId.IsErased)
                    {
                        DBObject hitObj = tr.GetObject(hit.BlockId, OpenMode.ForRead);
                        Polyline centerPl = null;
                        Matrix3d xform = Matrix3d.Identity;
                        BlockReference hitBr = hitObj as BlockReference;

                        if (hitBr != null)
                        {
                            centerPl = FindCenterlinePolylineInBlock(hitBr, tr);
                            xform = hitBr.BlockTransform;
                        }
                        else
                        {
                            centerPl = hitObj as Polyline;
                        }

                        if (centerPl != null)
                        {
                            Point3d cutL = hit.IsArcBendHit
                                ? (hit.CenterPt + hit.ArcLegInDir * halfCut)
                                : (hit.CenterPt - hit.Dir * halfCut);
                            Point3d cutR = hit.IsArcBendHit
                                ? (hit.CenterPt + hit.ArcLegOutDir * halfCut)
                                : (hit.CenterPt + hit.Dir * halfCut);
                            SplitCenterlinePolylineCorners(centerPl, xform, hit.HitSegmentIndex, cutL, cutR, out leftPts, out rightPts);
                        }

                        if (hitBr != null)
                        {
                            ObjectId oldBtrId = hitBr.BlockTableRecord;
                            hitBr.UpgradeOpen();
                            hitBr.Erase(true);
                            try
                            {
                                BlockTableRecord oldBtr = tr.GetObject(oldBtrId, OpenMode.ForRead) as BlockTableRecord;
                                if (oldBtr != null && oldBtr.GetBlockReferenceIds(true, false).Count == 0)
                                {
                                    oldBtr.UpgradeOpen();
                                    oldBtr.Erase(true);
                                }
                            }
                            catch { }
                        }
                        else if (!string.IsNullOrEmpty(hit.RunId))
                        {
                            List<ObjectId> toErase = new List<ObjectId>();
                            foreach (ObjectId oid in ms)
                            {
                                if (!oid.IsValid || oid.IsErased) continue;
                                Entity eChk = tr.GetObject(oid, OpenMode.ForRead) as Entity;
                                if (eChk == null) continue;
                                string rId;
                                bool isC, cS, cE;
                                if (TryReadConduitRunMeta(eChk, out rId, out isC, out cS, out cE) &&
                                    string.Equals(rId, hit.RunId, StringComparison.OrdinalIgnoreCase))
                                {
                                    toErase.Add(oid);
                                }
                            }
                            for (int ei = 0; ei < toErase.Count; ei++)
                            {
                                DBObject delObj = tr.GetObject(toErase[ei], OpenMode.ForWrite);
                                if (delObj != null && !delObj.IsErased) delObj.Erase(true);
                            }
                        }

                        double tmpLen;
                        double[] tmpTS, tmpTE;
                        if (leftPts != null && leftPts.Count >= 2 && (hit.ProjAlong - halfCut >= 10.0 || leftPts.Count > 2))
                        {
                            _currentRouteId = leftRouteId;
                            DrawContinuousSmoothRigidConduitInTransaction(
                                doc.Database, tr, ms, leftPts, mainP, hit.CapStart, false, null,
                                out tmpLen, out tmpTS, out tmpTE);
                        }
                        if (rightPts != null && rightPts.Count >= 2 && (hit.LengthMm - (hit.ProjAlong + halfCut) >= 10.0 || rightPts.Count > 2))
                        {
                            _currentRouteId = rightRouteId;
                            DrawContinuousSmoothRigidConduitInTransaction(
                                doc.Database, tr, ms, rightPts, mainP, false, hit.CapEnd, null,
                                out tmpLen, out tmpTS, out tmpTE);
                        }
                    }
                    else
                    {
                        if (hit.BlockId.IsValid && !hit.BlockId.IsErased)
                        {
                            DBObject oldEnt = tr.GetObject(hit.BlockId, OpenMode.ForWrite);
                            if (oldEnt != null && !oldEnt.IsErased) oldEnt.Erase(true);
                        }

                        double mainRot = Math.Atan2(hit.Dir.Y, hit.Dir.X);
                        double leftLen = hit.ProjAlong - halfCut;
                        if (leftLen >= 10.0)
                        {
                            _currentRouteId = leftRouteId;
                            Point3d lEnd = hit.StartPt + hit.Dir * leftLen;
                            leftPts = new List<Point3d> { hit.StartPt, lEnd };
                            InsertBlockWithAtts(ms, tr, pipeBtrId, hit.StartPt, mainRot,
                                new Scale3d(leftLen / 1000.0, 1.0, 1.0), GetPipeLayer(mainP), mainP, leftLen);
                        }

                        double rightStartAlong = hit.ProjAlong + halfCut;
                        double rightLen = hit.LengthMm - rightStartAlong;
                        if (rightLen >= 10.0)
                        {
                            _currentRouteId = rightRouteId;
                            Point3d rStart = hit.StartPt + hit.Dir * rightStartAlong;
                            Point3d rEnd = rStart + hit.Dir * rightLen;
                            rightPts = new List<Point3d> { rStart, rEnd };
                            InsertBlockWithAtts(ms, tr, pipeBtrId, rStart, mainRot,
                                new Scale3d(rightLen / 1000.0, 1.0, 1.0), GetPipeLayer(mainP), mainP, rightLen);
                        }
                    }

                    // Phân bổ lại ROUTE_ID cho toàn bộ kẹp, khớp nối, đầu nối & nhãn chữ cũ của tuyến chính về đúng nửa trái/phải
                    // (xóa kẹp/khớp nối bị đè ngay tại vùng Hộp chia ngả 3 ngả mới chèn)
                    if (!string.IsNullOrEmpty(oldMainRouteId) && ((leftPts != null && leftPts.Count >= 2) || (rightPts != null && rightPts.Count >= 2)))
                    {
                        Point3d cutCenter2d = new Point3d(hit.CenterPt.X, hit.CenterPt.Y, 0.0);
                        List<ObjectId> overlapToErase = new List<ObjectId>();
                        List<ObjectId> toLeft = new List<ObjectId>();
                        List<ObjectId> toRight = new List<ObjectId>();

                        foreach (ObjectId oid in ms)
                        {
                            if (!oid.IsValid || oid.IsErased) continue;
                            Entity ent = tr.GetObject(oid, OpenMode.ForRead) as Entity;
                            if (ent == null) continue;
                            string ert;
                            if (!TryReadConduitRouteId(ent, out ert) || !string.Equals(ert, oldMainRouteId, StringComparison.OrdinalIgnoreCase))
                                continue;

                            Point3d ePos;
                            bool isClampOrCoup = false;
                            BlockReference bAcc = ent as BlockReference;
                            if (bAcc != null)
                            {
                                string bn = GetEffectiveBlockName(bAcc, tr).ToUpperInvariant();
                                if (bn.StartsWith("NTT_ONGCUNGLIEN_") || bn.StartsWith("NTT_RUOTGALIEN_")) continue;
                                ePos = new Point3d(bAcc.Position.X, bAcc.Position.Y, 0.0);
                                isClampOrCoup = bn.StartsWith("NTT_KEPONG_") || bn.StartsWith("NTT_THEP_KEP") ||
                                                bn.StartsWith("NTT_MANGSONG_") || bn.StartsWith("NTT_EMT_KHOPNOI_") || bn.StartsWith("NTT_IMC_KHOPNOIREN_");
                            }
                            else if (ent is MText)
                            {
                                MText mt = (MText)ent;
                                ePos = new Point3d(mt.Location.X, mt.Location.Y, 0.0);
                            }
                            else continue;

                            if (isClampOrCoup && ePos.DistanceTo(cutCenter2d) <= halfCut + 20.0)
                            {
                                overlapToErase.Add(oid);
                                continue;
                            }

                            double dL = MinDistanceToPolyline2d(leftPts, ePos);
                            double dR = MinDistanceToPolyline2d(rightPts, ePos);
                            if (dL <= dR) toLeft.Add(oid);
                            else toRight.Add(oid);
                        }

                        for (int i = 0; i < overlapToErase.Count; i++)
                        {
                            DBObject del = tr.GetObject(overlapToErase[i], OpenMode.ForWrite);
                            if (del != null && !del.IsErased) del.Erase(true);
                        }
                        for (int i = 0; i < toLeft.Count; i++)
                        {
                            Entity e = tr.GetObject(toLeft[i], OpenMode.ForRead) as Entity;
                            if (e != null && !e.IsErased) UpdateConduitRouteIdOnEntity(doc.Database, tr, e, leftRouteId);
                        }
                        for (int i = 0; i < toRight.Count; i++)
                        {
                            Entity e = tr.GetObject(toRight[i], OpenMode.ForRead) as Entity;
                            if (e != null && !e.IsErased) UpdateConduitRouteIdOnEntity(doc.Database, tr, e, rightRouteId);
                        }
                    }

                    // Hộp 3 ngả dùng chung -> KHÔNG gắn _currentRouteId
                    _currentRouteId = null;
                    InsertBlockWithAtts(ms, tr, juncBtrId, hit.CenterPt, rotJunc,
                        new Scale3d(1.0, 1.0, 1.0), GetFitLayer(mainP), mainP, 0.0);

                    // Nếu nhánh mới lệch cỡ với ống chính -> tự chèn nối giảm khít 0.00mm tại miệng nhánh
                    if (!branchRedBtrId.IsNull)
                    {
                        int bigD = Math.Max(dMain, branchParams.DiameterMm);
                        double halfRedL = (2.1 * bigD + 12.0) / 2.0;
                        Point3d redCenter = branchMouthPt + branchDir * halfRedL;
                        double redRot = (dMain > branchParams.DiameterMm)
                            ? Math.Atan2(branchDir.Y, branchDir.X)
                            : Math.Atan2(-branchDir.Y, -branchDir.X);
                        InsertBlockWithAtts(ms, tr, branchRedBtrId, redCenter, redRot,
                            new Scale3d(1.0, 1.0, 1.0), GetFitLayer(mainP), branchParams, 0.0);
                        branchMouthPt = branchMouthPt + branchDir * (2.0 * halfRedL);
                    }

                    tr.Commit();
                }
                }
                finally
                {
                    _currentRouteId = savedRouteId;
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

        /// <summary>
        /// Vẽ toàn bộ tuyến ống cứng uPVC (D16–D40, chế độ Co/Uốn) thành 5 đường LWPOLYLINE liên tục trong 1 Block duy nhất
        /// (2 biên ngoài vàng + 2 nét thành trong xám + 1 tim xám), không có vạch cắt ngang hay cổ phụ kiện Co rời:
        /// - D16/D20/D25: uốn cong mượt 1 cung tròn R = 6×D (hoặc bán kính tùy chỉnh).
        /// - D32/D40 tại góc cua ~90° (75°–105°, khi không ép bán kính R riêng): tự tách thành dáng uốn 2 góc 45° (R = 3.2×D)
        ///   kẹp giữa 1 đoạn thẳng ngắn 2×D xuyên suốt liền mạch trong đúng 1 Block.
        /// </summary>
        private static void DrawContinuousSmoothRigidConduitInTransaction(
            Database db,
            Transaction tr,
            BlockTableRecord ms,
            List<Point3d> rawPts,
            ConduitParams p,
            bool capStart,
            bool capEnd,
            List<ObjectId> outCreatedIds,
            out double totalLenMm,
            out double[] trimStart,
            out double[] trimEnd,
            double customBendRadiusMm = 0.0)
        {
            totalLenMm = 0.0;
            int rawSegCount = (rawPts != null && rawPts.Count >= 2) ? (rawPts.Count - 1) : 0;
            trimStart = new double[rawSegCount];
            trimEnd = new double[rawSegCount];
            if (db == null || tr == null || ms == null || rawPts == null || rawPts.Count < 2 || p == null) return;

            int d = ConduitParams.NormalizeDiameter(p.DiameterMm);
            double r = d / 2.0;
            double ri = Math.Max(1.0, r - 1.8);

            // Bước 1: Lọc điểm trùng & giữ ánh xạ về chỉ số đoạn gốc
            List<Point3d> basePts = new List<Point3d>();
            List<int> baseOrigIdxMap = new List<int>();
            for (int i = 0; i < rawPts.Count; i++)
            {
                Point3d pt2 = new Point3d(rawPts[i].X, rawPts[i].Y, 0.0);
                if (basePts.Count == 0 || basePts[basePts.Count - 1].DistanceTo(pt2) >= 2.0)
                {
                    basePts.Add(pt2);
                    baseOrigIdxMap.Add(i);
                }
            }
            if (basePts.Count < 2) return;

            // Bước 2: Với D32/D40 (khi không có bán kính R riêng từ lệnh FI), tự tách mỗi đỉnh góc ~90° (75°–105°)
            // thành 2 đỉnh góc 45° cách nhau 1 đoạn thẳng 2×D để tạo biên dạng 1 ống xuyên suốt dáng 2×45°
            List<Point3d> pts = new List<Point3d>();
            List<int> origIdxMap = new List<int>(); // -1 nếu là đỉnh phụ nội bộ từ tách góc 2×45°
            List<double> vertexBendR = new List<double>();
            List<bool> vertexIsDouble45 = new List<bool>();

            bool useDouble45Mode = (d >= 32 && customBendRadiusMm <= r + 2.0);
            pts.Add(basePts[0]);
            origIdxMap.Add(baseOrigIdxMap[0]);
            vertexBendR.Add(0.0);
            vertexIsDouble45.Add(false);

            for (int i = 1; i < basePts.Count - 1; i++)
            {
                bool expanded = false;
                if (useDouble45Mode)
                {
                    Vector3d vIn = basePts[i] - basePts[i - 1];
                    Vector3d vOut = basePts[i + 1] - basePts[i];
                    double lenIn = vIn.Length;
                    double lenOut = vOut.Length;
                    if (lenIn > 10.0 && lenOut > 10.0)
                    {
                        Vector3d dIn = vIn.GetNormal();
                        Vector3d dOut = vOut.GetNormal();
                        double dot = Math.Max(-1.0, Math.Min(1.0, dIn.DotProduct(dOut)));
                        double turnRad = Math.Acos(dot);
                        double turnDeg = turnRad * 180.0 / Math.PI;

                        if (turnDeg >= 75.0 && turnDeg <= 105.0)
                        {
                            double halfTurn = turnRad * 0.5;
                            double tanQuarter = Math.Tan(halfTurn * 0.5);
                            double cosHalf = Math.Cos(halfTurn);
                            double radB = 3.2 * d;
                            double lMid = 2.0 * d;
                            double t45 = radB * tanQuarter;
                            double diagLen = 2.0 * t45 + lMid;
                            double leg = (cosHalf > 0.1) ? (diagLen / (2.0 * cosHalf)) : (diagLen * 0.70710678);
                            double totalSb = leg + t45;
                            double maxTotalSb = Math.Min(lenIn, lenOut) * 0.46;

                            if (totalSb > maxTotalSb && totalSb > 1e-3)
                            {
                                double kScale = maxTotalSb / totalSb;
                                radB *= kScale;
                                lMid *= kScale;
                                t45 *= kScale;
                                leg *= kScale;
                                totalSb = maxTotalSb;
                            }

                            if (radB > r + 2.0 && leg > 2.0 && t45 > 1.0)
                            {
                                Point3d c1 = basePts[i] - dIn * leg;
                                Point3d c2 = basePts[i] + dOut * leg;

                                pts.Add(c1);
                                origIdxMap.Add(-1);
                                vertexBendR.Add(radB);
                                vertexIsDouble45.Add(true);

                                pts.Add(c2);
                                origIdxMap.Add(-1);
                                vertexBendR.Add(radB);
                                vertexIsDouble45.Add(true);

                                int origPrevSeg = baseOrigIdxMap[i] - 1;
                                int origNextSeg = baseOrigIdxMap[i];
                                if (origPrevSeg >= 0 && origPrevSeg < rawSegCount)
                                    trimEnd[origPrevSeg] = Math.Max(trimEnd[origPrevSeg], totalSb);
                                if (origNextSeg >= 0 && origNextSeg < rawSegCount)
                                    trimStart[origNextSeg] = Math.Max(trimStart[origNextSeg], totalSb);

                                expanded = true;
                            }
                        }
                    }
                }

                if (!expanded)
                {
                    pts.Add(basePts[i]);
                    origIdxMap.Add(baseOrigIdxMap[i]);
                    vertexBendR.Add(useDouble45Mode ? (3.2 * d) : 0.0);
                    vertexIsDouble45.Add(false);
                }
            }

            pts.Add(basePts[basePts.Count - 1]);
            origIdxMap.Add(baseOrigIdxMap[baseOrigIdxMap.Count - 1]);
            vertexBendR.Add(0.0);
            vertexIsDouble45.Add(false);

            int segCount = pts.Count - 1;
            Vector3d[] dirs = new Vector3d[segCount];
            Vector3d[] norms = new Vector3d[segCount];
            double[] segLens = new double[segCount];
            for (int s = 0; s < segCount; s++)
            {
                Vector3d v = pts[s + 1] - pts[s];
                segLens[s] = v.Length;
                dirs[s] = v.GetNormal();
                norms[s] = new Vector3d(-dirs[s].Y, dirs[s].X, 0.0);
            }

            bool[] hasBend = new bool[pts.Count];
            double[] setbacks = new double[pts.Count];
            double[] bulges = new double[pts.Count];

            for (int i = 1; i < pts.Count - 1; i++)
            {
                Vector3d dIn = dirs[i - 1];
                Vector3d dOut = dirs[i];
                double dot = Math.Max(-1.0, Math.Min(1.0, dIn.DotProduct(dOut)));
                double turnRad = Math.Acos(dot);
                double turnDeg = turnRad * 180.0 / Math.PI;
                if (turnDeg < 15.0 || turnDeg > 175.0) continue;

                double tanHalf = Math.Tan(turnRad / 2.0);
                if (tanHalf < 0.01) continue;

                double defaultR = (vertexBendR[i] > r + 2.0) ? vertexBendR[i] : (6.0 * d);
                double bendR = (customBendRadiusMm > r + 2.0) ? customBendRadiusMm : defaultR;
                double maxRatio = vertexIsDouble45[i] ? 0.48 : 0.45;
                double maxSetback = Math.Min(segLens[i - 1], segLens[i]) * maxRatio;
                double sb = bendR * tanHalf;
                if (sb > maxSetback)
                {
                    sb = maxSetback;
                    bendR = sb / tanHalf;
                }

                // Đảm bảo biên trong đồng tâm không tự cắt (bendR > r + 2mm)
                if (bendR <= r + 2.0 || sb < 1.0) continue;

                double crossZ = dIn.X * dOut.Y - dIn.Y * dOut.X;
                hasBend[i] = true;
                setbacks[i] = sb;
                bulges[i] = (crossZ >= 0.0 ? 1.0 : -1.0) * Math.Tan(turnRad / 4.0);

                if (origIdxMap[i] >= 0)
                {
                    int origPrevSeg = origIdxMap[i] - 1;
                    int origNextSeg = origIdxMap[i];
                    if (origPrevSeg >= 0 && origPrevSeg < rawSegCount)
                        trimEnd[origPrevSeg] = Math.Max(trimEnd[origPrevSeg], sb);
                    if (origNextSeg >= 0 && origNextSeg < rawSegCount)
                        trimStart[origNextSeg] = Math.Max(trimStart[origNextSeg], sb);
                }
            }

            string runId = Guid.NewGuid().ToString("N").Substring(0, 12);
            string blkName = string.Format("NTT_OngCungLien_D{0}_{1}", d, runId);
            Point3d originPt = pts[0];

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            while (bt.Has(blkName))
            {
                runId = Guid.NewGuid().ToString("N").Substring(0, 12);
                blkName = string.Format("NTT_OngCungLien_D{0}_{1}", d, runId);
            }
            bt.UpgradeOpen();
            BlockTableRecord btr = new BlockTableRecord();
            btr.Name = blkName;
            btr.Origin = Point3d.Origin;
            ObjectId btrId = bt.Add(btr);
            tr.AddNewlyCreatedDBObject(btr, true);

            string outerRigidLay = GetPipeLayer(p);
            double[] offsets = new double[] { 0.0, r, -r, ri, -ri };
            string[] layers = new string[]
            {
                LayerConduitCenter,
                outerRigidLay,
                outerRigidLay,
                LayerConduitCenter,
                LayerConduitCenter
            };

            string centerSuffix = string.Format("RUN:{0}|CENTER|CAP:{1}{2}", runId, capStart ? 1 : 0, capEnd ? 1 : 0);
            string shellSuffix = string.Format("RUN:{0}|SHELL", runId);

            for (int li = 0; li < offsets.Length; li++)
            {
                double off = offsets[li];
                Polyline pl = new Polyline();
                int vIdx = 0;

                Point3d pStart = pts[0] + norms[0] * off;
                pl.AddVertexAt(vIdx++, new Point2d(pStart.X - originPt.X, pStart.Y - originPt.Y), 0.0, 0.0, 0.0);

                for (int i = 1; i < pts.Count - 1; i++)
                {
                    if (hasBend[i])
                    {
                        Point3d pIn = (pts[i] - dirs[i - 1] * setbacks[i]) + norms[i - 1] * off;
                        Point3d pOut = (pts[i] + dirs[i] * setbacks[i]) + norms[i] * off;
                        pl.AddVertexAt(vIdx++, new Point2d(pIn.X - originPt.X, pIn.Y - originPt.Y), bulges[i], 0.0, 0.0);
                        pl.AddVertexAt(vIdx++, new Point2d(pOut.X - originPt.X, pOut.Y - originPt.Y), 0.0, 0.0, 0.0);
                    }
                    else
                    {
                        Vector3d sumN = norms[i - 1] + norms[i];
                        double denom = 1.0 + norms[i - 1].DotProduct(norms[i]);
                        Vector3d miter = (denom > 0.2) ? (sumN / denom) : norms[i - 1];
                        if (miter.Length > 2.0) miter = miter.GetNormal() * 2.0;
                        Point3d pM = pts[i] + miter * off;
                        pl.AddVertexAt(vIdx++, new Point2d(pM.X - originPt.X, pM.Y - originPt.Y), 0.0, 0.0, 0.0);
                    }
                }

                Point3d pEnd = pts[pts.Count - 1] + norms[segCount - 1] * off;
                pl.AddVertexAt(vIdx++, new Point2d(pEnd.X - originPt.X, pEnd.Y - originPt.Y), 0.0, 0.0, 0.0);

                pl.Layer = layers[li];
                pl.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);

                btr.AppendEntity(pl);
                tr.AddNewlyCreatedDBObject(pl, true);

                if (li == 0)
                {
                    totalLenMm = pl.Length;
                    StampConduitXData(db, tr, pl, p, totalLenMm, centerSuffix);
                }
                else
                {
                    StampConduitXData(db, tr, pl, p, 0.0, shellSuffix);
                }
            }

            if (capStart)
            {
                Point3d sA = (pts[0] - norms[0] * r);
                Point3d sB = (pts[0] + norms[0] * r);
                Line capS = new Line(
                    new Point3d(sA.X - originPt.X, sA.Y - originPt.Y, 0.0),
                    new Point3d(sB.X - originPt.X, sB.Y - originPt.Y, 0.0));
                capS.Layer = outerRigidLay;
                capS.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                btr.AppendEntity(capS);
                tr.AddNewlyCreatedDBObject(capS, true);
                StampConduitXData(db, tr, capS, p, 0.0, shellSuffix);
            }

            if (capEnd)
            {
                Point3d pLast = pts[pts.Count - 1];
                Vector3d nLast = norms[segCount - 1];
                Point3d eA = pLast - nLast * r;
                Point3d eB = pLast + nLast * r;
                Line capE = new Line(
                    new Point3d(eA.X - originPt.X, eA.Y - originPt.Y, 0.0),
                    new Point3d(eB.X - originPt.X, eB.Y - originPt.Y, 0.0));
                capE.Layer = outerRigidLay;
                capE.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                btr.AppendEntity(capE);
                tr.AddNewlyCreatedDBObject(capE, true);
                StampConduitXData(db, tr, capE, p, 0.0, shellSuffix);
            }

            // Chèn DUY NHẤT 1 BlockReference cho toàn bộ tuyến ống uốn liên tục
            BlockReference brPipeRun = new BlockReference(originPt, btrId);
            brPipeRun.Layer = LayerConduitRigid;
            brPipeRun.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
            ms.AppendEntity(brPipeRun);
            tr.AddNewlyCreatedDBObject(brPipeRun, true);
            StampConduitXData(db, tr, brPipeRun, p, totalLenMm, centerSuffix);
            if (outCreatedIds != null) outCreatedIds.Add(brPipeRun.ObjectId);
        }

        /// <summary>
        /// Nội suy đường cong mềm Centripetal Catmull-Rom đi qua mọi điểm click (dùng cho chế độ CongMem của ống ruột gà).
        /// </summary>
        private static List<Point3d> SampleSmoothCatmullRomCurve(List<Point3d> ctrlPts, double approxStepMm)
        {
            List<Point3d> result = new List<Point3d>();
            if (ctrlPts == null || ctrlPts.Count == 0) return result;
            if (ctrlPts.Count <= 2)
            {
                for (int i = 0; i < ctrlPts.Count; i++) result.Add(ctrlPts[i]);
                return result;
            }

            double step = Math.Max(8.0, approxStepMm);
            int n = ctrlPts.Count;
            for (int i = 0; i < n - 1; i++)
            {
                Point3d p0 = (i == 0) ? (ctrlPts[0] + (ctrlPts[0] - ctrlPts[1])) : ctrlPts[i - 1];
                Point3d p1 = ctrlPts[i];
                Point3d p2 = ctrlPts[i + 1];
                Point3d p3 = (i + 2 < n) ? ctrlPts[i + 2] : (ctrlPts[n - 1] + (ctrlPts[n - 1] - ctrlPts[n - 2]));

                double d01 = Math.Max(1.0, p0.DistanceTo(p1));
                double d12 = Math.Max(1.0, p1.DistanceTo(p2));
                double d23 = Math.Max(1.0, p2.DistanceTo(p3));

                double t0 = 0.0;
                double t1 = t0 + Math.Sqrt(d01);
                double t2 = t1 + Math.Sqrt(d12);
                double t3 = t2 + Math.Sqrt(d23);

                int subDivs = Math.Max(6, Math.Min(64, (int)Math.Ceiling(d12 / step)));
                for (int s = 0; s < subDivs; s++)
                {
                    if (i > 0 && s == 0) continue;
                    double u = t1 + (t2 - t1) * ((double)s / subDivs);
                    Point3d pt = EvalCatmullRom(p0, p1, p2, p3, t0, t1, t2, t3, u);
                    if (result.Count == 0 || result[result.Count - 1].DistanceTo(pt) >= 2.0)
                        result.Add(pt);
                }
            }

            Point3d lastP = ctrlPts[n - 1];
            if (result.Count == 0 || result[result.Count - 1].DistanceTo(lastP) >= 1.0)
                result.Add(lastP);

            return result;
        }

        private static Point3d EvalCatmullRom(
            Point3d p0, Point3d p1, Point3d p2, Point3d p3,
            double t0, double t1, double t2, double t3, double t)
        {
            Point3d a1 = LerpPt(p0, p1, (t - t0) / Math.Max(1e-6, t1 - t0));
            Point3d a2 = LerpPt(p1, p2, (t - t1) / Math.Max(1e-6, t2 - t1));
            Point3d a3 = LerpPt(p2, p3, (t - t2) / Math.Max(1e-6, t3 - t2));
            Point3d b1 = LerpPt(a1, a2, (t - t0) / Math.Max(1e-6, t2 - t0));
            Point3d b2 = LerpPt(a2, a3, (t - t1) / Math.Max(1e-6, t3 - t1));
            return LerpPt(b1, b2, (t - t1) / Math.Max(1e-6, t2 - t1));
        }

        private static Point3d LerpPt(Point3d a, Point3d b, double f)
        {
            return new Point3d(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f, 0.0);
        }

        /// <summary>
        /// Vẽ toàn bộ tuyến Ống Ruột Gà (D16-D40) thành DUY NHẤT 1 Block liền mạch (NTT_RuotGaLien_D*_*):
        /// - Chế độ BoGoc (mặc định): bo cung tròn Bulge mọi góc rẽ từ 10° đến 170° với R = FlexBendFactor × D (3/4/6×D).
        /// - Chế độ CongMem: nội suy cong chữ S / Spline mượt qua các điểm click.
        /// - Tự động rải vạch gân ruột gà vuông góc liên tục dọc theo CẢ đoạn thẳng LẪN cung cong!
        /// </summary>
        private static void DrawContinuousFlexConduitInTransaction(
            Database db,
            Transaction tr,
            BlockTableRecord ms,
            List<Point3d> rawPts,
            ConduitParams p,
            bool capStart,
            bool capEnd,
            List<ObjectId> outCreatedIds,
            out double totalLenMm,
            out double[] trimStart,
            out double[] trimEnd,
            double customBendRadiusMm = 0.0)
        {
            totalLenMm = 0.0;
            int rawSegCount = (rawPts != null && rawPts.Count >= 2) ? (rawPts.Count - 1) : 0;
            trimStart = new double[rawSegCount];
            trimEnd = new double[rawSegCount];
            if (db == null || tr == null || ms == null || rawPts == null || rawPts.Count < 2 || p == null) return;

            int d = ConduitParams.NormalizeDiameter(p.DiameterMm);
            double r = d / 2.0;
            double bendFactor = (p.FlexBendFactor >= 2.0) ? p.FlexBendFactor : 3.0;

            List<Point3d> pts = new List<Point3d>();
            List<int> origIdxMap = new List<int>();
            for (int i = 0; i < rawPts.Count; i++)
            {
                Point3d pt2 = new Point3d(rawPts[i].X, rawPts[i].Y, 0.0);
                if (pts.Count == 0 || pts[pts.Count - 1].DistanceTo(pt2) >= 2.0)
                {
                    pts.Add(pt2);
                    origIdxMap.Add(i);
                }
            }
            if (pts.Count < 2) return;

            string runId = Guid.NewGuid().ToString("N").Substring(0, 12);
            string blkName = string.Format("NTT_RuotGaLien_D{0}_{1}", d, runId);
            Point3d originPt = pts[0];

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            while (bt.Has(blkName))
            {
                runId = Guid.NewGuid().ToString("N").Substring(0, 12);
                blkName = string.Format("NTT_RuotGaLien_D{0}_{1}", d, runId);
            }
            bt.UpgradeOpen();
            BlockTableRecord btr = new BlockTableRecord();
            btr.Name = blkName;
            btr.Origin = Point3d.Origin;
            ObjectId btrId = bt.Add(btr);
            tr.AddNewlyCreatedDBObject(btr, true);

            string centerSuffix = string.Format("RUN:{0}|CENTER|CAP:{1}{2}", runId, capStart ? 1 : 0, capEnd ? 1 : 0);
            string shellSuffix = string.Format("RUN:{0}|SHELL", runId);

            Polyline centerPl = new Polyline();
            Polyline leftPl = new Polyline();
            Polyline rightPl = new Polyline();
            Vector3d startNorm = Vector3d.YAxis;
            Vector3d endNorm = Vector3d.YAxis;
            Point3d lastLocalPt = Point3d.Origin;

            if (p.FlexSmoothSpline && pts.Count >= 3)
            {
                List<Point3d> sampled = SampleSmoothCatmullRomCurve(pts, Math.Max(10.0, d * 0.6));
                int mCount = sampled.Count;
                for (int k = 0; k < mCount; k++)
                {
                    Vector3d tan;
                    if (k == 0) tan = (sampled[1] - sampled[0]).GetNormal();
                    else if (k == mCount - 1) tan = (sampled[mCount - 1] - sampled[mCount - 2]).GetNormal();
                    else
                    {
                        Vector3d tPrev = (sampled[k] - sampled[k - 1]).GetNormal();
                        Vector3d tNext = (sampled[k + 1] - sampled[k]).GetNormal();
                        Vector3d avg = tPrev + tNext;
                        tan = (avg.Length > 1e-4) ? avg.GetNormal() : tNext;
                    }
                    Vector3d norm = new Vector3d(-tan.Y, tan.X, 0.0);
                    if (k == 0) startNorm = norm;
                    if (k == mCount - 1) endNorm = norm;

                    Point3d loc = new Point3d(sampled[k].X - originPt.X, sampled[k].Y - originPt.Y, 0.0);
                    lastLocalPt = loc;
                    centerPl.AddVertexAt(k, new Point2d(loc.X, loc.Y), 0.0, 0.0, 0.0);
                    leftPl.AddVertexAt(k, new Point2d(loc.X + norm.X * r, loc.Y + norm.Y * r), 0.0, 0.0, 0.0);
                    rightPl.AddVertexAt(k, new Point2d(loc.X - norm.X * r, loc.Y - norm.Y * r), 0.0, 0.0, 0.0);
                }
            }
            else
            {
                int segCount = pts.Count - 1;
                Vector3d[] dirs = new Vector3d[segCount];
                Vector3d[] norms = new Vector3d[segCount];
                double[] segLens = new double[segCount];
                for (int s = 0; s < segCount; s++)
                {
                    Vector3d v = pts[s + 1] - pts[s];
                    segLens[s] = v.Length;
                    dirs[s] = v.GetNormal();
                    norms[s] = new Vector3d(-dirs[s].Y, dirs[s].X, 0.0);
                }
                startNorm = norms[0];
                endNorm = norms[segCount - 1];

                bool[] hasBend = new bool[pts.Count];
                double[] setbacks = new double[pts.Count];
                double[] bulges = new double[pts.Count];

                // Hỗ trợ MỌI góc uốn từ 10° đến 170° (15°, 30°, 45°, 60°, 90°, 120°, 135°...)
                for (int i = 1; i < pts.Count - 1; i++)
                {
                    Vector3d dIn = dirs[i - 1];
                    Vector3d dOut = dirs[i];
                    double dot = Math.Max(-1.0, Math.Min(1.0, dIn.DotProduct(dOut)));
                    double turnRad = Math.Acos(dot);
                    double turnDeg = turnRad * 180.0 / Math.PI;
                    if (turnDeg < 10.0 || turnDeg > 170.0) continue;

                    double tanHalf = Math.Tan(turnRad / 2.0);
                    if (tanHalf < 0.01) continue;

                    double bendR = (customBendRadiusMm > r + 2.0) ? customBendRadiusMm : (bendFactor * d);
                    double maxSetback = Math.Min(segLens[i - 1], segLens[i]) * 0.45;
                    double sb = bendR * tanHalf;
                    if (sb > maxSetback)
                    {
                        sb = maxSetback;
                        bendR = sb / tanHalf;
                    }
                    if (bendR <= r + 2.0 || sb < 1.0) continue;

                    double crossZ = dIn.X * dOut.Y - dIn.Y * dOut.X;
                    hasBend[i] = true;
                    setbacks[i] = sb;
                    bulges[i] = (crossZ >= 0.0 ? 1.0 : -1.0) * Math.Tan(turnRad / 4.0);

                    int origPrevSeg = origIdxMap[i] - 1;
                    int origNextSeg = origIdxMap[i];
                    if (origPrevSeg >= 0 && origPrevSeg < rawSegCount)
                        trimEnd[origPrevSeg] = Math.Max(trimEnd[origPrevSeg], sb);
                    if (origNextSeg >= 0 && origNextSeg < rawSegCount)
                        trimStart[origNextSeg] = Math.Max(trimStart[origNextSeg], sb);
                }

                Polyline[] pls = new Polyline[] { centerPl, leftPl, rightPl };
                double[] offs = new double[] { 0.0, r, -r };
                for (int li = 0; li < 3; li++)
                {
                    double off = offs[li];
                    Polyline pl = pls[li];
                    int vIdx = 0;

                    Point3d pStart = pts[0] + norms[0] * off;
                    pl.AddVertexAt(vIdx++, new Point2d(pStart.X - originPt.X, pStart.Y - originPt.Y), 0.0, 0.0, 0.0);

                    for (int i = 1; i < pts.Count - 1; i++)
                    {
                        if (hasBend[i])
                        {
                            Point3d pIn = (pts[i] - dirs[i - 1] * setbacks[i]) + norms[i - 1] * off;
                            Point3d pOut = (pts[i] + dirs[i] * setbacks[i]) + norms[i] * off;
                            pl.AddVertexAt(vIdx++, new Point2d(pIn.X - originPt.X, pIn.Y - originPt.Y), bulges[i], 0.0, 0.0);
                            pl.AddVertexAt(vIdx++, new Point2d(pOut.X - originPt.X, pOut.Y - originPt.Y), 0.0, 0.0, 0.0);
                        }
                        else
                        {
                            Vector3d sumN = norms[i - 1] + norms[i];
                            double denom = 1.0 + norms[i - 1].DotProduct(norms[i]);
                            Vector3d miter = (denom > 0.2) ? (sumN / denom) : norms[i - 1];
                            if (miter.Length > 2.0) miter = miter.GetNormal() * 2.0;
                            Point3d pM = pts[i] + miter * off;
                            pl.AddVertexAt(vIdx++, new Point2d(pM.X - originPt.X, pM.Y - originPt.Y), 0.0, 0.0, 0.0);
                        }
                    }

                    Point3d pEnd = pts[pts.Count - 1] + norms[segCount - 1] * off;
                    pl.AddVertexAt(vIdx++, new Point2d(pEnd.X - originPt.X, pEnd.Y - originPt.Y), 0.0, 0.0, 0.0);
                }
                lastLocalPt = new Point3d(pts[pts.Count - 1].X - originPt.X, pts[pts.Count - 1].Y - originPt.Y, 0.0);
            }

            string flexLay = p.IsSteel ? LayerSteelFmc : LayerConduitFlex;
            centerPl.Layer = LayerConduitCenter;
            centerPl.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
            leftPl.Layer = flexLay;
            leftPl.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
            rightPl.Layer = flexLay;
            rightPl.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);

            btr.AppendEntity(centerPl);
            tr.AddNewlyCreatedDBObject(centerPl, true);
            totalLenMm = centerPl.Length;
            StampConduitXData(db, tr, centerPl, p, totalLenMm, centerSuffix);

            btr.AppendEntity(leftPl);
            tr.AddNewlyCreatedDBObject(leftPl, true);
            btr.AppendEntity(rightPl);
            tr.AddNewlyCreatedDBObject(rightPl, true);

            // Rải vạch gân ruột gà vuông góc liên tục dọc theo CẢ đoạn thẳng LẪN mọi cung uốn / đường cong mềm!
            double ribStep = Math.Max(8.0, Math.Min(18.0, d * 0.55));
            if (totalLenMm / ribStep > 1600.0)
                ribStep = totalLenMm / 1600.0; // Giữ mượt 60 FPS với tuyến siêu dài

            double distCursor = ribStep;
            while (distCursor < totalLenMm - ribStep * 0.45)
            {
                try
                {
                    Point3d cPt = centerPl.GetPointAtDist(distCursor);
                    Vector3d deriv = centerPl.GetFirstDerivative(cPt);
                    Vector3d tan2 = new Vector3d(deriv.X, deriv.Y, 0.0);
                    if (tan2.Length > 1e-5)
                    {
                        tan2 = tan2.GetNormal();
                        Vector3d n2 = new Vector3d(-tan2.Y, tan2.X, 0.0);
                        Line rib = new Line(cPt - n2 * r, cPt + n2 * r);
                        rib.Layer = flexLay;
                        rib.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                        btr.AppendEntity(rib);
                        tr.AddNewlyCreatedDBObject(rib, true);
                    }
                }
                catch { }
                distCursor += ribStep;
            }

            if (capStart)
            {
                Line capS = new Line(Point3d.Origin - startNorm * r, Point3d.Origin + startNorm * r);
                capS.Layer = flexLay;
                capS.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                btr.AppendEntity(capS);
                tr.AddNewlyCreatedDBObject(capS, true);
            }

            if (capEnd)
            {
                Line capE = new Line(lastLocalPt - endNorm * r, lastLocalPt + endNorm * r);
                capE.Layer = flexLay;
                capE.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                btr.AppendEntity(capE);
                tr.AddNewlyCreatedDBObject(capE, true);
            }

            BlockReference brFlexRun = new BlockReference(originPt, btrId);
            brFlexRun.Layer = flexLay;
            brFlexRun.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
            ms.AppendEntity(brFlexRun);
            tr.AddNewlyCreatedDBObject(brFlexRun, true);
            StampConduitXData(db, tr, brFlexRun, p, totalLenMm, centerSuffix);
            if (outCreatedIds != null) outCreatedIds.Add(brFlexRun.ObjectId);
        }

        /// <summary>
        /// Chèn Block ký hiệu Ống Lên / Xuống Đứng 90° khi đổi cao độ liên tục ([CaoDo]) + ghi chú + gắn chiều dài |ΔZ| vào BOQ.
        /// </summary>
        public static ObjectId InsertRoundJunctionBoxAtPoint(
            Document doc,
            Point3d posWcs,
            string variant,
            double rotRad,
            ConduitParams p)
        {
            if (doc == null || p == null) return ObjectId.Null;
            int d = ConduitParams.NormalizeDiameterForMaterial(p.DiameterMm, p.Material);
            string blkName = GetRoundBoxBlockName(p.IsSteel, string.IsNullOrEmpty(variant) ? "2" : variant, d);
            Database db = doc.Database;
            using (DocumentLock dl = doc.LockDocument())
            {
                ObjectId btrId = EnsureConduitBlockImported(db, blkName);
                if (btrId.IsNull) return ObjectId.Null;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureAllConduitLayers(db, tr);
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    BlockReference br = new BlockReference(posWcs, btrId);
                    br.Rotation = rotRad;
                    br.Layer = GetFitLayer(p);
                    br.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                    ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);
                    StampConduitXData(db, tr, br, p, 0.0, "BOX_LAMP");
                    tr.Commit();
                    return br.ObjectId;
                }
            }
        }

        public static void InsertElevationDropSymbol(
            Document doc,
            Point3d posWcs,
            Vector3d refDir,
            ConduitParams p,
            string oldElev,
            string newElev,
            double absDeltaZMm,
            bool goingUp)
        {
            if (doc == null || p == null) return;
            int d = ConduitParams.NormalizeDiameter(p.DiameterMm);
            double r = d / 2.0;
            double ri = Math.Max(1.0, r - 1.8);
            string tag = goingUp ? "UP" : "DN";
            string lay = (p.Kind == ConduitKind.Flex) ? LayerConduitFlex : LayerConduitRigid;
            string runId = Guid.NewGuid().ToString("N").Substring(0, 8);
            string blkName = string.Format("NTT_OngLenXuong_D{0}_{1}_{2}", d, tag, runId);

            using (DocumentLock docLock = doc.LockDocument())
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                EnsureAllConduitLayers(doc.Database, tr);
                BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                bt.UpgradeOpen();
                BlockTableRecord btr = new BlockTableRecord();
                btr.Name = blkName;
                btr.Origin = Point3d.Origin;
                ObjectId btrId = bt.Add(btr);
                tr.AddNewlyCreatedDBObject(btr, true);

                Circle cOut = new Circle(Point3d.Origin, Vector3d.ZAxis, r);
                cOut.Layer = lay;
                cOut.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                btr.AppendEntity(cOut);
                tr.AddNewlyCreatedDBObject(cOut, true);

                Circle cIn = new Circle(Point3d.Origin, Vector3d.ZAxis, ri);
                cIn.Layer = LayerConduitCenter;
                cIn.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                btr.AppendEntity(cIn);
                tr.AddNewlyCreatedDBObject(cIn, true);

                if (goingUp)
                {
                    // Ký hiệu đi LÊN: vòng tròn tâm nhỏ + dấu cộng
                    Circle cDot = new Circle(Point3d.Origin, Vector3d.ZAxis, Math.Max(1.5, r * 0.28));
                    cDot.Layer = lay;
                    cDot.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                    btr.AppendEntity(cDot);
                    tr.AddNewlyCreatedDBObject(cDot, true);
                }
                else
                {
                    // Ký hiệu đi XUỐNG: chữ X bên trong ống
                    double k = ri * 0.7;
                    Line x1 = new Line(new Point3d(-k, -k, 0.0), new Point3d(k, k, 0.0));
                    Line x2 = new Line(new Point3d(-k, k, 0.0), new Point3d(k, -k, 0.0));
                    x1.Layer = lay; x1.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                    x2.Layer = lay; x2.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                    btr.AppendEntity(x1); tr.AddNewlyCreatedDBObject(x1, true);
                    btr.AppendEntity(x2); tr.AddNewlyCreatedDBObject(x2, true);
                }

                BlockReference br = new BlockReference(posWcs, btrId);
                br.Layer = lay;
                br.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                ms.AppendEntity(br);
                tr.AddNewlyCreatedDBObject(br, true);
                string vertExtra = string.Format("VERT_DROP|Z1:{0}|Z2:{1}",
                    (oldElev ?? "+3.00m").Replace("|", "/").Trim(),
                    (newElev ?? "+3.00m").Replace("|", "/").Trim());
                StampConduitXData(doc.Database, tr, br, p, absDeltaZMm, vertExtra);

                if (p.AddAnnotations)
                {
                    Vector3d nOff = (refDir.Length > 1e-4) ? new Vector3d(-refDir.Y, refDir.X, 0.0).GetNormal() : Vector3d.YAxis;
                    double th = (p.TextHeightMm > 0.5) ? p.TextHeightMm : 200.0;
                    MText mt = new MText();
                    mt.Layer = LayerConduitText;
                    mt.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                    mt.TextHeight = th;
                    mt.Attachment = AttachmentPoint.MiddleLeft;
                    mt.Location = posWcs + nOff * (r + th * 0.75);
                    mt.Contents = string.Format("{0} Ø{1} ({2}→{3}, L={4:F2}m)",
                        goingUp ? "LÊN" : "XUỐNG", d, oldElev, newElev, absDeltaZMm / 1000.0);
                    ms.AppendEntity(mt);
                    tr.AddNewlyCreatedDBObject(mt, true);
                }

                tr.Commit();
            }
        }

        /// <summary>
        /// Vẽ đoạn Đá Z (45°) đổi cao độ liên tục ([DaZ]) thành 1 Block NTT_DaZ_D*_* + ghi chú + gắn chiều dài xiên 3D vào BOQ.
        /// Trả về điểm cuối trên mặt bằng để vẽ tiếp liền mạch trên cao độ mới!
        /// </summary>
        private static void PromptConduitElevationXDataDialog(
            string targetElText,
            string targetLabel,
            string targetMeta,
            bool targetIsTray,
            ConduitParams curParams,
            string curElText,
            out bool connectConfirmed,
            out bool useOldElev,
            out CableTrayZOffsetKind chosenKind,
            out string finalOldEl,
            out string finalNewEl,
            out double leadDistMm)
        {
            connectConfirmed = false;
            useOldElev = false;
            chosenKind = CableTrayZOffsetKind.Z45;
            finalOldEl = !string.IsNullOrWhiteSpace(targetElText) ? targetElText : "+3.20m";
            finalNewEl = !string.IsNullOrWhiteSpace(curElText) ? curElText : "+3.20m";
            leadDistMm = 300.0;

            double z1Mm = 3200.0, z2Mm = 3200.0;
            if (!TryParseElevationMm(finalOldEl, out z1Mm)) z1Mm = 3200.0;
            if (!TryParseElevationMm(finalNewEl, out z2Mm)) z2Mm = 3200.0;

            int diam = curParams != null ? curParams.DiameterMm : 20;
            bool isFlex = curParams != null && curParams.Kind == ConduitKind.Flex;
            string matTag = isFlex ? ("Ruột gà Ø" + diam) : (curParams != null && curParams.IsSteel ? ("Thép Ø" + diam) : ("uPVC Ø" + diam));
            string condMeta2 = string.Format("{0} Ø{1}",
                isFlex ? "Ống ruột gà" : (curParams != null && curParams.IsSteel ? "Ống thép" : "Ống cứng uPVC"),
                diam);
            string targetTag = targetIsTray ? "TÂM THÀNH MÁNG" : "TIM ỐNG CŨ";

            try
            {
                TaiAiAddin.Views.ConduitElevationDialog dlg = new TaiAiAddin.Views.ConduitElevationDialog(
                    targetLabel, targetMeta, targetTag, z1Mm, z2Mm, diam, matTag, condMeta2,
                    isFlex, targetIsTray, 300.0, curParams == null || curParams.AddAnnotations);
                Autodesk.AutoCAD.ApplicationServices.Application.ShowModalWindow(dlg);
                if (dlg.Result != null && dlg.Result.Confirmed && !dlg.Result.CrossOverOnly)
                {
                    connectConfirmed = true;
                    useOldElev = dlg.Result.UseOldElevation;
                    chosenKind = dlg.Result.Kind;
                    leadDistMm = Math.Max(150.0, dlg.Result.LeadDistMm);
                    double rZ1 = dlg.Result.Z1Mm;
                    double rZ2 = dlg.Result.Z2Mm;
                    finalOldEl = string.Format(CultureInfo.InvariantCulture, "{0:+0.00;-0.00;+0.00}m", rZ1 / 1000.0);
                    finalNewEl = string.Format(CultureInfo.InvariantCulture, "{0:+0.00;-0.00;+0.00}m", rZ2 / 1000.0);
                }
            }
            catch { }
        }

        private static void AccumulateConduitRouteResult(ConduitRouteResult acc, ConduitRouteResult cur)
        {
            if (acc == null || cur == null) return;
            acc.TotalLengthM += cur.TotalLengthM;
            acc.CouplingCount += cur.CouplingCount;
            acc.ClampCount += cur.ClampCount;
            acc.Elbow90Count += cur.Elbow90Count;
            acc.Elbow45Count += cur.Elbow45Count;
            acc.BoxCount += cur.BoxCount;
        }

        private static List<ObjectId> CleanupTempRouteEntitiesAndKeepConnectors(Document doc, Database db, List<ObjectId> routeEntities)
        {
            List<ObjectId> keptConns = new List<ObjectId>();
            if (doc == null || db == null || routeEntities == null) return keptConns;

            using (ConduitAutoEraseService.BeginInternalScope())
            using (DocumentLock docLock = doc.LockDocument())
            using (Transaction trDel = db.TransactionManager.StartTransaction())
            {
                List<ObjectId> tempBtrsToPurge = new List<ObjectId>();
                for (int k = 0; k < routeEntities.Count; k++)
                {
                    ObjectId oid = routeEntities[k];
                    if (!oid.IsValid || oid.IsErased) continue;
                    BlockReference brChk = trDel.GetObject(oid, OpenMode.ForRead) as BlockReference;
                    if (brChk != null)
                    {
                        string bn = GetEffectiveBlockName(brChk, trDel).ToUpperInvariant();
                        if (bn.Contains("DAUNOIREN") || bn.Contains("DAUNOIRUOTGA") || bn.Contains("DAUNOIHOP") || bn.Contains("NOIGIAM") || bn.Contains("NOICUNGRUOTGA") || bn.Contains("NOIFMC"))
                        {
                            keptConns.Add(oid);
                            continue;
                        }
                        if (bn.StartsWith("NTT_ONGCUNGLIEN_") || bn.StartsWith("NTT_RUOTGALIEN_"))
                            tempBtrsToPurge.Add(brChk.BlockTableRecord);
                    }
                    DBObject obj = trDel.GetObject(oid, OpenMode.ForWrite);
                    if (obj != null && !obj.IsErased) obj.Erase(true);
                }
                for (int bi = 0; bi < tempBtrsToPurge.Count; bi++)
                {
                    try
                    {
                        ObjectId btrIdDel = tempBtrsToPurge[bi];
                        if (!btrIdDel.IsValid || btrIdDel.IsErased) continue;
                        BlockTableRecord btrDel = trDel.GetObject(btrIdDel, OpenMode.ForRead) as BlockTableRecord;
                        if (btrDel != null && btrDel.GetBlockReferenceIds(true, false).Count == 0)
                        {
                            btrDel.UpgradeOpen();
                            btrDel.Erase(true);
                        }
                    }
                    catch { }
                }
                trDel.Commit();
            }
            return keptConns;
        }

        private static Point3d InsertZOffsetElevationTransition(
            Document doc,
            Point3d startWcs,
            Vector3d dir,
            ConduitParams p,
            string oldElev,
            string newElev,
            double absDeltaZMm,
            bool goingUp)
        {
            int d = ConduitParams.NormalizeDiameter(p.DiameterMm);
            double r = d / 2.0;
            double ri = Math.Max(1.0, r - 1.8);
            Vector3d uDir = (dir.Length > 1e-4) ? new Vector3d(dir.X, dir.Y, 0.0).GetNormal() : Vector3d.XAxis;
            double planLen = Math.Max(Math.Max(120.0, 5.0 * d), Math.Min(600.0, absDeltaZMm));
            double trueLenMm = Math.Sqrt(planLen * planLen + absDeltaZMm * absDeltaZMm);
            Point3d endWcs = startWcs + uDir * planLen;

            string lay = (p.Kind == ConduitKind.Flex) ? LayerConduitFlex : LayerConduitRigid;
            string runId = Guid.NewGuid().ToString("N").Substring(0, 8);
            string blkName = string.Format("NTT_DaZ_D{0}_{1}", d, runId);
            double rot = Math.Atan2(uDir.Y, uDir.X);

            using (DocumentLock docLock = doc.LockDocument())
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                EnsureAllConduitLayers(doc.Database, tr);
                BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                bt.UpgradeOpen();
                BlockTableRecord btr = new BlockTableRecord();
                btr.Name = blkName;
                btr.Origin = Point3d.Origin;
                ObjectId btrId = bt.Add(btr);
                tr.AddNewlyCreatedDBObject(btr, true);

                // 2 biên ống dọc + 1 đường tim + 2 vạch gãy đá Z 45° + ký hiệu chữ Z
                Line[] lines = new Line[]
                {
                    new Line(new Point3d(0, r, 0), new Point3d(planLen, r, 0)),
                    new Line(new Point3d(0, -r, 0), new Point3d(planLen, -r, 0)),
                    new Line(new Point3d(0, ri, 0), new Point3d(planLen, ri, 0)),
                    new Line(new Point3d(0, -ri, 0), new Point3d(planLen, -ri, 0)),
                    new Line(new Point3d(0, 0, 0), new Point3d(planLen, 0, 0)),
                    // Vạch gãy 45° tại 25% và 75% đoạn đá Z
                    new Line(new Point3d(planLen * 0.22, -r, 0), new Point3d(planLen * 0.32, r, 0)),
                    new Line(new Point3d(planLen * 0.68, -r, 0), new Point3d(planLen * 0.78, r, 0)),
                    // Đường chéo Z nổi bật nối 2 vạch gãy
                    new Line(new Point3d(planLen * 0.27, -r * 0.7, 0), new Point3d(planLen * 0.73, r * 0.7, 0))
                };
                string[] lays = new string[] { lay, lay, LayerConduitCenter, LayerConduitCenter, LayerConduitCenter, lay, lay, LayerConduitFit };
                for (int i = 0; i < lines.Length; i++)
                {
                    lines[i].Layer = lays[i];
                    lines[i].Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                    btr.AppendEntity(lines[i]);
                    tr.AddNewlyCreatedDBObject(lines[i], true);
                }

                BlockReference br = new BlockReference(startWcs, btrId);
                br.Rotation = rot;
                br.Layer = lay;
                br.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                ms.AppendEntity(br);
                tr.AddNewlyCreatedDBObject(br, true);
                string dazExtra = string.Format("Z_OFFSET|Z1:{0}|Z2:{1}",
                    (oldElev ?? "+3.00m").Replace("|", "/").Trim(),
                    (newElev ?? "+3.00m").Replace("|", "/").Trim());
                StampConduitXData(doc.Database, tr, br, p, trueLenMm, dazExtra);

                if (p.AddAnnotations)
                {
                    Vector3d norm = new Vector3d(-uDir.Y, uDir.X, 0.0);
                    double th = (p.TextHeightMm > 0.5) ? p.TextHeightMm : 200.0;
                    double txtRot = rot;
                    if (txtRot > Math.PI / 2.0) txtRot -= Math.PI;
                    if (txtRot < -Math.PI / 2.0) txtRot += Math.PI;

                    MText mt = new MText();
                    mt.Layer = LayerConduitText;
                    mt.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                    mt.TextHeight = th;
                    mt.Rotation = txtRot;
                    mt.Attachment = AttachmentPoint.BottomCenter;
                    mt.Location = startWcs + uDir * (planLen * 0.5) + norm * (r + th * 0.45);
                    mt.Contents = string.Format("ĐÁ Z {0} ({1}→{2}, L={3:F2}m)",
                        goingUp ? "LÊN" : "XUỐNG", oldElev, newElev, trueLenMm / 1000.0);
                    ms.AppendEntity(mt);
                    tr.AddNewlyCreatedDBObject(mt, true);
                }

                tr.Commit();
            }

            return endWcs;
        }

        public static ConduitRouteResult DrawConduitAlongPoints(
            Document doc,
            List<Point3d> pts,
            ConduitParams p,
            List<ObjectId> outCreatedIds = null,
            bool capStart = true,
            bool capEnd = true,
            double startOffsetFromEdgeMm = -1.0,
            double endOffsetFromEdgeMm = -1.0,
            double customBendRadiusMm = 0.0)
        {
            ConduitRouteResult res = new ConduitRouteResult();
            if (doc == null || pts == null || pts.Count < 2 || p == null) return res;

            string prevRouteId = _currentRouteId;
            bool ownRouteId = string.IsNullOrEmpty(_currentRouteId);
            if (ownRouteId) _currentRouteId = Guid.NewGuid().ToString("N").Substring(0, 10);
            try
            {

            int d = ConduitParams.NormalizeDiameter(p.DiameterMm);
            p.DiameterMm = d;
            Database db = doc.Database;

            // Toàn bộ ống cứng uPVC (D16–D40) chế độ Co/Uốn -> 1 Block uốn liền NTT_OngCungLien_D*_*
            // (D16/D20/D25 uốn mượt R=6×D; D32/D40 góc ~90° uốn 1 ống xuyên suốt dáng 2×45° + đoạn thẳng 2×D)
            // Khi đổi sang chế độ Box V240 (JunctionBoxV240) vẫn chèn NTT_BoxChiaNga_2L_D* bình thường!
            bool useContinuousSmoothRigid = (p.Kind == ConduitKind.Rigid &&
                p.JunctionMode == ConduitJunctionMode.ElbowAndTee);
            // Toàn bộ ống ruột gà (D16-D40) -> 1 Block uốn liền NTT_RuotGaLien_D*_*
            bool useContinuousFlex = (p.Kind == ConduitKind.Flex);
            bool useContinuousSingleBlock = useContinuousSmoothRigid || useContinuousFlex;

            string pipeBlkName = GetStraightPipeBlockName(p, d);
            string elbow90BlkName = (p.Kind == ConduitKind.Flex)
                ? (p.IsSteel ? ("NTT_FMC_Cong90_D" + d) : ("NTT_RuotGa_Cong90_D" + d))
                : (p.JunctionMode == ConduitJunctionMode.JunctionBoxV240 ? GetRoundBoxBlockName(p.IsSteel, "2L", d) : (p.IsSteel ? ("NTT_Thep_Co90_D" + d) : ("NTT_Co90_Ong_D" + d)));
            string elbow45BlkName = (p.Kind == ConduitKind.Flex)
                ? (p.IsSteel ? ("NTT_FMC_Cong90_D" + d) : ("NTT_RuotGa_Cong90_D" + d))
                : (p.IsSteel ? ("NTT_Thep_Co45_D" + d) : ("NTT_Co45_Ong_D" + d));
            string coupBlkName = GetCouplingBlockName(p, d);
            string clampBlkName = GetClampBlockName(p, d);
            string activePipeLay = GetPipeLayer(p);
            string activeFitLay = GetFitLayer(p);

            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId pipeBtrId = useContinuousSingleBlock ? ObjectId.Null : EnsureConduitBlockImported(db, pipeBlkName);
                ObjectId elbow90BtrId = useContinuousSingleBlock ? ObjectId.Null : EnsureConduitBlockImported(db, elbow90BlkName);
                ObjectId elbow45BtrId = useContinuousSingleBlock ? ObjectId.Null : EnsureConduitBlockImported(db, elbow45BlkName);
                ObjectId coupBtrId = (p.Kind == ConduitKind.Rigid && p.InsertCouplings) ? EnsureConduitBlockImported(db, coupBlkName) : ObjectId.Null;
                ObjectId clampBtrId = p.InsertClamps
                    ? EnsureConduitBlockImported(db, clampBlkName, p.ClampKind == ConduitClampKind.ClipC_V280)
                    : ObjectId.Null;

                if (!useContinuousSingleBlock && pipeBtrId.IsNull) return res;

                int segCount = pts.Count - 1;
                double[] trimStart = new double[segCount];
                double[] trimEnd = new double[segCount];

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureAllConduitLayers(db, tr);
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    if (useContinuousSmoothRigid)
                    {
                        double smoothLenMm;
                        DrawContinuousSmoothRigidConduitInTransaction(
                            db, tr, ms, pts, p, capStart, capEnd, outCreatedIds,
                            out smoothLenMm, out trimStart, out trimEnd, customBendRadiusMm);
                        res.TotalLengthM += smoothLenMm / 1000.0;
                    }
                    else if (useContinuousFlex)
                    {
                        double flexLenMm;
                        DrawContinuousFlexConduitInTransaction(
                            db, tr, ms, pts, p, capStart, capEnd, outCreatedIds,
                            out flexLenMm, out trimStart, out trimEnd, customBendRadiusMm);
                        res.TotalLengthM += flexLenMm / 1000.0;
                    }
                    else
                    {
                    // 1. Chèn Co/Lơi (D32/D40 góc vuông 90° ghép 2 lơi 45° + mẩu nối 2×D) hoặc Box 2L V240 tại các đỉnh góc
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

                        // D32 & D40 rẽ góc vuông ~90° (chế độ Co/Uốn): GHÉP 2 LƠI 45° (NTT_Co45_Ong_D32/D40) + Mẩu ống nối L_mid = 2×D!
                        bool useDouble45For90 = (p.Kind == ConduitKind.Rigid &&
                            p.JunctionMode == ConduitJunctionMode.ElbowAndTee &&
                            d >= 32 &&
                            turnDeg >= 75.0 && turnDeg <= 105.0 &&
                            !elbow45BtrId.IsNull);

                        if (useDouble45For90)
                        {
                            double s45 = GetCornerSetback(p, true);
                            double midLen = 2.0 * d; // D32 -> 64mm, D40 -> 80mm
                            double diagDist = 2.0 * s45 + midLen;
                            double leg = diagDist / Math.Sqrt(2.0);
                            double totalSetback = leg + s45;

                            // Nếu đoạn 2 bên đủ dài để lắp 2 lơi 45° + mẩu nối
                            if (totalSetback <= lenIn * 0.48 && totalSetback <= lenOut * 0.48)
                            {
                                trimEnd[i - 1] = Math.Max(trimEnd[i - 1], totalSetback);
                                trimStart[i] = Math.Max(trimStart[i], totalSetback);

                                Point3d c1 = pts[i] - dIn * leg;
                                Point3d c2 = pts[i] + dOut * leg;
                                Vector3d dMid = (c2 - c1).GetNormal();
                                double rot2 = Math.Atan2(dMid.Y, dMid.X);

                                // Lơi 45° thứ nhất
                                BlockReference b45_1 = InsertBlockWithAtts(ms, tr, elbow45BtrId, c1, rotCorner, sclCorner, LayerConduitFit, p, 0.0);
                                if (b45_1 != null && outCreatedIds != null) outCreatedIds.Add(b45_1.ObjectId);

                                // Mẩu ống cứng nối giữa 2 lơi 45° (khớp 0.00mm với 2 miệng lơi)
                                Point3d midStart = c1 + dMid * s45;
                                double actualMidLen = Math.Max(10.0, c1.DistanceTo(c2) - 2.0 * s45);
                                BlockReference bMidPipe = InsertBlockWithAtts(ms, tr, pipeBtrId, midStart, rot2,
                                    new Scale3d(actualMidLen / 1000.0, 1.0, 1.0), LayerConduitRigid, p, actualMidLen);
                                if (bMidPipe != null && outCreatedIds != null) outCreatedIds.Add(bMidPipe.ObjectId);
                                res.TotalLengthM += actualMidLen / 1000.0;

                                // Lơi 45° thứ hai
                                BlockReference b45_2 = InsertBlockWithAtts(ms, tr, elbow45BtrId, c2, rot2, sclCorner, LayerConduitFit, p, 0.0);
                                if (b45_2 != null && outCreatedIds != null) outCreatedIds.Add(b45_2.ObjectId);

                                res.Elbow45Count += 2;
                                continue;
                            }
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
                    }

                    // 2. Chèn thân ống (nếu không phải 1 Block liền mạch), rải Măng sông E242, Kẹp V280/Omega (100mm đầu + cuối) & Nhãn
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

                        if (!useContinuousSingleBlock)
                            res.TotalLengthM += netLen / 1000.0;

                        if (!useContinuousSingleBlock)
                        {
                            // Ống cứng uPVC (D32/D40 hoặc chế độ Box V240): chèn block NTT_OngCung_D*
                            BlockReference brPipe = InsertBlockWithAtts(ms, tr, pipeBtrId, sPt, rot,
                                new Scale3d(netLen / 1000.0, 1.0, 1.0), activePipeLay, p, netLen);
                            if (brPipe != null && outCreatedIds != null) outCreatedIds.Add(brPipe.ObjectId);
                        }

                        // Rải Khớp nối / Măng sông mỗi cây (2.92m uPVC / 3.05m Thép EMT-IMC) cho ống cứng
                        if (p.Kind == ConduitKind.Rigid && p.InsertCouplings && !coupBtrId.IsNull)
                        {
                            double stickMm = Math.Max(500.0, p.StickLengthM * 1000.0);
                            double cPos = stickMm;
                            while (cPos < netLen - 80.0)
                            {
                                Point3d cp = sPt + dir * cPos;
                                BlockReference brC = InsertBlockWithAtts(ms, tr, coupBtrId, cp, rot,
                                    new Scale3d(1.0, 1.0, 1.0), activeFitLay, p, 0.0);
                                if (brC != null && outCreatedIds != null) outCreatedIds.Add(brC.ObjectId);
                                res.CouplingCount++;
                                cPos += stickMm;
                            }
                        }

                        // Rải Kẹp giữ ống V280 / Omega chuẩn thi công:
                        // - Kẹp đầu tiên cách mép block kết nối đúng 100mm (nếu đoạn đầu ngắn < 115mm -> đặt 1 kẹp giữa đoạn)
                        // - Mọi đoạn thẳng giữa 2 khúc cua (>= 45mm) đều được bổ sung ít nhất 1 kẹp giữ ống
                        // - Đầu cuối tuyến LUÔN thả cố định 1 kẹp (cách đầu cuối / mép block cuối 100mm hoặc giữa đoạn nếu ngắn)
                        if (p.InsertClamps && !clampBtrId.IsNull && netLen >= 45.0)
                        {
                            double stepMm = Math.Max(250.0, p.ClampSpacingM * 1000.0);
                            bool isFirstSeg = (i == 0);
                            bool isLastSeg = (i == segCount - 1);

                            double firstPos;
                            if (isFirstSeg)
                            {
                                if (startOffsetFromEdgeMm >= 0.0)
                                    firstPos = Math.Max(15.0, 100.0 - startOffsetFromEdgeMm - trimStart[i]);
                                else
                                    firstPos = Math.Min(100.0, netLen * 0.5);
                                if (firstPos > netLen - 15.0)
                                    firstPos = netLen * 0.5;
                            }
                            else
                            {
                                firstPos = (netLen < 260.0) ? (netLen * 0.5) : Math.Min(150.0, netLen * 0.5);
                            }

                            double lastPos = -1.0;
                            if (isLastSeg)
                            {
                                double backDist = (endOffsetFromEdgeMm >= 0.0)
                                    ? Math.Max(15.0, 100.0 - endOffsetFromEdgeMm - trimEnd[i])
                                    : 100.0;
                                lastPos = netLen - backDist;
                            }

                            List<double> clampPositions = new List<double>();
                            if (firstPos >= 10.0 && firstPos <= netLen - 10.0)
                            {
                                if (!isFirstSeg && !isLastSeg && netLen < 260.0)
                                {
                                    // Đoạn giữa ngắn giữa 2 khúc cua: đặt 1 kẹp chính giữa đoạn
                                    clampPositions.Add(netLen * 0.5);
                                }
                                else if (isLastSeg && lastPos < firstPos + 80.0)
                                {
                                    // Đoạn ngắn: đặt 1 kẹp tối ưu (ưu tiên cách mép block kết nối 100mm hoặc giữa đoạn)
                                    double singlePos = (isFirstSeg && startOffsetFromEdgeMm >= 0.0 && firstPos <= netLen - 15.0)
                                        ? firstPos
                                        : (netLen * 0.5);
                                    clampPositions.Add(singlePos);
                                }
                                else
                                {
                                    clampPositions.Add(firstPos);
                                    double upperLimit = isLastSeg ? (lastPos - 220.0) : (netLen - 120.0);
                                    double kPos = firstPos + stepMm;
                                    while (kPos <= upperLimit)
                                    {
                                        clampPositions.Add(kPos);
                                        kPos += stepMm;
                                    }
                                    if (isLastSeg && lastPos >= 15.0 && lastPos <= netLen - 15.0)
                                    {
                                        clampPositions.Add(lastPos);
                                    }
                                    else if (!isLastSeg && netLen >= 500.0 && (netLen - 120.0 - clampPositions[clampPositions.Count - 1]) > 300.0)
                                    {
                                        clampPositions.Add(netLen - 120.0);
                                    }
                                }
                            }

                            for (int ci = 0; ci < clampPositions.Count; ci++)
                            {
                                Point3d kp = sPt + dir * clampPositions[ci];
                                BlockReference brK = InsertBlockWithAtts(ms, tr, clampBtrId, kp, rot,
                                    new Scale3d(1.0, 1.0, 1.0), activeFitLay, p, 0.0);
                                if (brK != null && outCreatedIds != null) outCreatedIds.Add(brK.ObjectId);
                                res.ClampCount++;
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
                                string labelText = string.Format("{0} Ø{1}", GetPipeLabelPrefix(p), d);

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
            finally
            {
                if (ownRouteId) _currentRouteId = prevRouteId;
            }
        }

        #endregion

        #region Lệnh FI — Fillet Nối Bo Cong 2 Ống Điện Thành 1 Block Liên Tục

        private static bool TryCompute2DRayIntersection(Point3d p1, Vector3d d1, Point3d p2, Vector3d d2, out Point3d interPt)
        {
            interPt = Point3d.Origin;
            double det = d1.X * d2.Y - d1.Y * d2.X;
            if (Math.Abs(det) < 0.05) return false;
            double dx = p2.X - p1.X;
            double dy = p2.Y - p1.Y;
            double t = (dx * d2.Y - dy * d2.X) / det;
            interPt = new Point3d(p1.X + d1.X * t, p1.Y + d1.Y * t, 0.0);
            return true;
        }

        private static void CleanupClampsNearPointAndStampRoute(
            Database db,
            Transaction tr,
            BlockTableRecord ms,
            Point3d cornerPt,
            double eraseRadiusMm,
            string oldRoute1,
            string oldRoute2,
            string newRouteId,
            List<Point3d> keptClampPositions)
        {
            List<ObjectId> clampsToErase = new List<ObjectId>();
            foreach (ObjectId oid in ms)
            {
                if (!oid.IsValid || oid.IsErased) continue;
                Entity ent = tr.GetObject(oid, OpenMode.ForRead) as Entity;
                if (ent == null) continue;

                string entRt;
                bool fromOldRoutes = TryReadConduitRouteId(ent, out entRt) &&
                    ((!string.IsNullOrEmpty(oldRoute1) && string.Equals(entRt, oldRoute1, StringComparison.OrdinalIgnoreCase)) ||
                     (!string.IsNullOrEmpty(oldRoute2) && string.Equals(entRt, oldRoute2, StringComparison.OrdinalIgnoreCase)));

                BlockReference br = ent as BlockReference;
                if (br != null)
                {
                    string bn = GetEffectiveBlockName(br, tr).ToUpperInvariant();
                    if (bn.StartsWith("NTT_KEPONG_"))
                    {
                        Point3d pos = new Point3d(br.Position.X, br.Position.Y, 0.0);
                        if (pos.DistanceTo(cornerPt) <= eraseRadiusMm)
                        {
                            clampsToErase.Add(oid);
                            continue;
                        }
                        if (keptClampPositions != null) keptClampPositions.Add(pos);
                    }
                    if (fromOldRoutes && !IsSquareBoxBlockName(bn) && !bn.StartsWith("NTT_BOXCHIANGA_3_") && !bn.StartsWith("NTT_BOXCHIANGA_4_"))
                    {
                        UpdateConduitRouteIdOnEntity(db, tr, br, newRouteId);
                    }
                }
                else if (fromOldRoutes && ent is MText)
                {
                    UpdateConduitRouteIdOnEntity(db, tr, ent, newRouteId);
                }
            }

            for (int i = 0; i < clampsToErase.Count; i++)
            {
                DBObject del = tr.GetObject(clampsToErase[i], OpenMode.ForWrite);
                if (del != null && !del.IsErased) del.Erase(true);
            }
        }

        private static bool HasClampNearPoint(List<Point3d> clampPts, Point3d targetPt, double minDistMm)
        {
            if (clampPts == null) return false;
            for (int i = 0; i < clampPts.Count; i++)
            {
                if (clampPts[i].DistanceTo(targetPt) < minDistMm) return true;
            }
            return false;
        }

        /// <summary>
        /// Lệnh FI (Fillet Ống Điện): chọn 2 ống điện rời nhau (thẳng hoặc đã có góc uốn) -> kéo dài/cắt gặp nhau tại giao điểm,
        /// bo cong liền mạch thành 1 Block duy nhất (NTT_OngCungLien_* / NTT_RuotGaLien_*, D32/D40 ghép 2 lơi 45° + mẩu nối),
        /// tự dọn kẹp cũ bị đè ở góc bo và đặt lại 2 kẹp cố định gọn đẹp ngay sát trước & sau cung uốn (100mm).
        /// Hỗ trợ 2 ống song song lệch trục tự đá chữ S/Z và từ khóa [R] đổi bán kính uốn tùy ý!
        /// </summary>
        public static void FilletTwoConduits(Document doc, ConduitParams defaultParams)
        {
            if (doc == null) return;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            double customRadiusMm = 0.0; // 0 = dùng R chuẩn (6×D ống cứng / 3×D ruột gà)

            while (true)
            {
                string rDesc = (customRadiusMm > 10.0) ? string.Format("R={0:0.#}mm", customRadiusMm) : "R chuẩn (6D/3D)";
                PromptEntityOptions peo1 = new PromptEntityOptions(string.Format(
                    "\n[FI — NỐI ỐNG ĐIỆN / THANG MÁNG CÁP | {0}] Chọn Ống điện hoặc Thang Máng Cáp thứ 1 (ESC thoát) [R]: ", rDesc));
                peo1.SetRejectMessage("\nVui lòng chọn Block Ống điện hoặc Thang Máng Cáp!");
                peo1.AddAllowedClass(typeof(BlockReference), false);
                peo1.Keywords.Add("R");
                peo1.AllowNone = true;

                PromptEntityResult per1 = ed.GetEntity(peo1);
                if (per1.Status == PromptStatus.Keyword)
                {
                    PromptDoubleOptions pdo = new PromptDoubleOptions("\n[FI] Nhập bán kính bo cong R (mm, nhập 0 về mặc định 6×D / 3×D): ");
                    pdo.DefaultValue = customRadiusMm;
                    pdo.AllowNegative = false;
                    PromptDoubleResult pdr = ed.GetDouble(pdo);
                    if (pdr.Status == PromptStatus.OK) customRadiusMm = pdr.Value;
                    continue;
                }
                if (per1.Status != PromptStatus.OK) break;

                // Nếu đối tượng thứ 1 là Thang Máng Cáp -> chuyển sang động cơ nối đa năng 2 máng cùng cao độ!
                if (CableTrayService.IsStraightCableTrayEntity(db, per1.ObjectId))
                {
                    Point3d tmcPick1 = per1.PickedPoint.TransformBy(ed.CurrentUserCoordinateSystem);
                    CableTrayService.ConnectTwoTraysSameElevation(doc, per1.ObjectId, tmcPick1);
                    break;
                }

                PromptEntityOptions peo2 = new PromptEntityOptions("\n[FI — NỐI BO CONG ỐNG] Chọn đoạn ống điện thứ 2: ");
                peo2.SetRejectMessage("\nVui lòng chọn Block ống điện cứng hoặc ống ruột gà!");
                peo2.AddAllowedClass(typeof(BlockReference), false);
                PromptEntityResult per2 = ed.GetEntity(peo2);
                if (per2.Status != PromptStatus.OK) break;

                if (per1.ObjectId == per2.ObjectId)
                {
                    ed.WriteMessage("\n[FI] Cần chọn 2 đoạn ống khác nhau!\n");
                    continue;
                }

                Point3d pick1Wcs = per1.PickedPoint.TransformBy(ed.CurrentUserCoordinateSystem);
                Point3d pick2Wcs = per2.PickedPoint.TransformBy(ed.CurrentUserCoordinateSystem);
                Point3d pick1 = new Point3d(pick1Wcs.X, pick1Wcs.Y, 0.0);
                Point3d pick2 = new Point3d(pick2Wcs.X, pick2Wcs.Y, 0.0);

                ExtractedPipeInfo info1 = null, info2 = null;
                using (Transaction trRead = db.TransactionManager.StartTransaction())
                {
                    BlockReference br1 = trRead.GetObject(per1.ObjectId, OpenMode.ForRead) as BlockReference;
                    BlockReference br2 = trRead.GetObject(per2.ObjectId, OpenMode.ForRead) as BlockReference;
                    info1 = ExtractPipeCornerInfo(br1, trRead);
                    info2 = ExtractPipeCornerInfo(br2, trRead);
                    trRead.Commit();
                }

                if (info1 == null || info2 == null)
                {
                    ed.WriteMessage("\n[FI] Đối tượng vừa chọn không phải ống điện cứng/ruột gà NTT hợp lệ!\n");
                    continue;
                }
                if (info1.Kind != info2.Kind || info1.DiameterMm != info2.DiameterMm)
                {
                    ed.WriteMessage(string.Format(
                        "\n[FI] Cảnh báo: 2 ống khác loại hoặc khác đường kính ({0} Ø{1} ≠ {2} Ø{3}) — không thể bo cong liền!\n",
                        info1.Kind == ConduitKind.Flex ? "Ruột gà" : "Ống cứng", info1.DiameterMm,
                        info2.Kind == ConduitKind.Flex ? "Ruột gà" : "Ống cứng", info2.DiameterMm));
                    continue;
                }

                // Chọn cặp đầu nối gần nhau nhất (kết hợp vị trí pick point và khoảng cách giữa 2 đầu)
                List<Point3d> pts1 = new List<Point3d>(info1.CornerPts);
                List<Point3d> pts2 = new List<Point3d>(info2.CornerPts);
                bool cap1S = info1.CapStart, cap1E = info1.CapEnd;
                bool cap2S = info2.CapStart, cap2E = info2.CapEnd;

                Point3d a0 = pts1[0], a1 = pts1[pts1.Count - 1];
                Point3d b0 = pts2[0], b1 = pts2[pts2.Count - 1];

                // 4 tổ hợp (endOf1, startOf2) — ưu tiên đầu gần pick point nhất và gần đầu ống kia nhất
                double[] scores = new double[]
                {
                    a1.DistanceTo(b0) + 0.35 * (a1.DistanceTo(pick1) + b0.DistanceTo(pick2)), // nối a1 -> b0
                    a1.DistanceTo(b1) + 0.35 * (a1.DistanceTo(pick1) + b1.DistanceTo(pick2)), // nối a1 -> b1 (đảo pts2)
                    a0.DistanceTo(b0) + 0.35 * (a0.DistanceTo(pick1) + b0.DistanceTo(pick2)), // nối a0 -> b0 (đảo pts1)
                    a0.DistanceTo(b1) + 0.35 * (a0.DistanceTo(pick1) + b1.DistanceTo(pick2))  // nối a0 -> b1 (đảo cả 2)
                };
                int bestCombo = 0;
                for (int ci = 1; ci < 4; ci++)
                    if (scores[ci] < scores[bestCombo]) bestCombo = ci;

                if (bestCombo == 2 || bestCombo == 3)
                {
                    pts1.Reverse();
                    bool tmp = cap1S; cap1S = cap1E; cap1E = tmp;
                }
                if (bestCombo == 1 || bestCombo == 3)
                {
                    pts2.Reverse();
                    bool tmp = cap2S; cap2S = cap2E; cap2E = tmp;
                }

                Point3d p1Prev = pts1[pts1.Count - 2];
                Point3d p1End = pts1[pts1.Count - 1];
                Point3d p2Start = pts2[0];
                Point3d p2Next = pts2[1];
                Vector3d d1 = (p1End - p1Prev).GetNormal();
                Vector3d d2 = (p2Next - p2Start).GetNormal();

                List<Point3d> mergedPts = new List<Point3d>();
                List<Point3d> bendCornerPts = new List<Point3d>();
                Point3d interPt;
                bool hasIntersection = TryCompute2DRayIntersection(p1Prev, d1, p2Next, -d2, out interPt);

                if (hasIntersection)
                {
                    // Kiểm tra giao điểm không đi ngược lại sau gốc p1Prev / p2Next
                    double len1New = (interPt - p1Prev).DotProduct(d1);
                    double len2New = (p2Next - interPt).DotProduct(d2);
                    if (len1New < 25.0 || len2New < 25.0)
                    {
                        ed.WriteMessage("\n[FI] Giao điểm 2 đoạn ống nằm quá gần hoặc ngược hướng — hãy chọn lại đầu ống cần nối!\n");
                        continue;
                    }

                    for (int i = 0; i < pts1.Count - 1; i++) mergedPts.Add(pts1[i]);
                    mergedPts.Add(interPt);
                    for (int i = 1; i < pts2.Count; i++) mergedPts.Add(pts2[i]);
                    bendCornerPts.Add(interPt);
                }
                else
                {
                    // 2 ống song song: kiểm tra thẳng hàng hay lệch trục (đá chữ S/Z mượt!)
                    Vector3d norm1 = new Vector3d(-d1.Y, d1.X, 0.0);
                    Vector3d diff = p2Start - p1End;
                    double perpOff = Math.Abs(diff.DotProduct(norm1));
                    if (perpOff < 5.0)
                    {
                        // Thẳng hàng -> nối thành 1 tuyến thẳng liền mạch
                        for (int i = 0; i < pts1.Count - 1; i++) mergedPts.Add(pts1[i]);
                        for (int i = 1; i < pts2.Count; i++) mergedPts.Add(pts2[i]);
                    }
                    else
                    {
                        // Song song lệch trục -> tạo 2 góc uốn nối chữ S/Z mượt
                        double gapAlong = diff.DotProduct(d1);
                        double diagProj = Math.Max(perpOff, Math.Min(Math.Abs(gapAlong) * 0.6, perpOff * 1.5));
                        if (gapAlong < perpOff * 0.5) diagProj = perpOff * 0.5;
                        Point3d midLine1 = p1End + d1 * Math.Max(20.0, (gapAlong - diagProj) * 0.5);
                        Point3d midLine2 = p2Start - d1 * Math.Max(20.0, (gapAlong - diagProj) * 0.5);

                        for (int i = 0; i < pts1.Count - 1; i++) mergedPts.Add(pts1[i]);
                        mergedPts.Add(midLine1);
                        mergedPts.Add(midLine2);
                        for (int i = 1; i < pts2.Count; i++) mergedPts.Add(pts2[i]);
                        bendCornerPts.Add(midLine1);
                        bendCornerPts.Add(midLine2);
                    }
                }

                ConduitParams fiParams = (defaultParams != null) ? defaultParams.Clone() : new ConduitParams();
                fiParams.Kind = info1.Kind;
                fiParams.DiameterMm = info1.DiameterMm;
                fiParams.ElevationText = info1.ElevationText;
                fiParams.JunctionMode = ConduitJunctionMode.ElbowAndTee;
                // Không rải lại toàn bộ kẹp/măng sông/nhãn cũ (chỉ căn lại 2 kẹp sát cung uốn & giữ nguyên kẹp cũ trên 2 nhánh!)
                bool wantClamps = fiParams.InsertClamps;
                fiParams.InsertClamps = false;
                fiParams.InsertCouplings = false;
                fiParams.AddAnnotations = false;

                string newRouteId = Guid.NewGuid().ToString("N").Substring(0, 10);
                bool fiUseDouble45 = (fiParams.Kind == ConduitKind.Rigid && fiParams.DiameterMm >= 32 &&
                                      customRadiusMm <= fiParams.DiameterMm * 0.5 + 2.0);
                double defaultR = (fiParams.Kind == ConduitKind.Flex)
                    ? (3.0 * fiParams.DiameterMm)
                    : (fiUseDouble45 ? (3.2 * fiParams.DiameterMm) : (6.0 * fiParams.DiameterMm));
                double effR = (customRadiusMm > fiParams.DiameterMm * 0.5 + 2.0) ? customRadiusMm : defaultR;
                double d45TotalSbEst = (3.2 * fiParams.DiameterMm * Math.Tan(Math.PI / 8.0) * 2.0 + 2.0 * fiParams.DiameterMm) / Math.Sqrt(2.0)
                                       + 3.2 * fiParams.DiameterMm * Math.Tan(Math.PI / 8.0);
                double clampEraseRadius = fiUseDouble45
                    ? (d45TotalSbEst + 140.0)
                    : (effR + 140.0);

                List<Point3d> keptClamps = new List<Point3d>();
                using (ConduitAutoEraseService.BeginInternalScope())
                using (DocumentLock docLock = doc.LockDocument())
                {
                    ObjectId clampBtrId = wantClamps
                        ? EnsureConduitBlockImported(db,
                            (fiParams.ClampKind == ConduitClampKind.Omega)
                                ? ("NTT_KepOng_Omega_D" + fiParams.DiameterMm)
                                : ("NTT_KepOng_C_D" + fiParams.DiameterMm),
                            fiParams.ClampKind == ConduitClampKind.ClipC_V280)
                        : ObjectId.Null;

                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        EnsureAllConduitLayers(db, tr);
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                        // 1. Xóa 2 Block ống cũ & dọn BlockTableRecord cũ
                        ObjectId[] oldEnts = new ObjectId[] { info1.EntityId, info2.EntityId };
                        ObjectId[] oldBtrs = new ObjectId[] { info1.BtrIdToPurge, info2.BtrIdToPurge };
                        for (int oi = 0; oi < 2; oi++)
                        {
                            if (oldEnts[oi].IsValid && !oldEnts[oi].IsErased)
                            {
                                DBObject del = tr.GetObject(oldEnts[oi], OpenMode.ForWrite);
                                if (del != null && !del.IsErased) del.Erase(true);
                            }
                            if (!oldBtrs[oi].IsNull && oldBtrs[oi].IsValid && !oldBtrs[oi].IsErased)
                            {
                                try
                                {
                                    BlockTableRecord btrDel = tr.GetObject(oldBtrs[oi], OpenMode.ForRead) as BlockTableRecord;
                                    if (btrDel != null && btrDel.GetBlockReferenceIds(true, false).Count == 0)
                                    {
                                        btrDel.UpgradeOpen();
                                        btrDel.Erase(true);
                                    }
                                }
                                catch { }
                            }
                        }

                        // 2. Dọn kẹp cũ bị đè trong vùng cung uốn / đoạn bị cắt & đồng bộ chung ROUTE_ID mới
                        Point3d refCenter = (bendCornerPts.Count > 0) ? bendCornerPts[0] : p1End;
                        CleanupClampsNearPointAndStampRoute(
                            db, tr, ms, refCenter, clampEraseRadius,
                            info1.RouteId, info2.RouteId, newRouteId, keptClamps);
                        if (bendCornerPts.Count > 1)
                        {
                            CleanupClampsNearPointAndStampRoute(
                                db, tr, ms, bendCornerPts[1], clampEraseRadius,
                                info1.RouteId, info2.RouteId, newRouteId, null);
                        }

                        tr.Commit();
                    }

                    // 3. Dựng tuyến nối bo cong hợp nhất (1 Block duy nhất cho D16-D25 cứng & D16-D40 ruột gà; 2 lơi 45° cho D32/D40)
                    string prevRt = _currentRouteId;
                    _currentRouteId = newRouteId;
                    try
                    {
                        DrawConduitAlongPoints(doc, mergedPts, fiParams, null, cap1S, cap2E, -1.0, -1.0, customRadiusMm);

                        // 4. Đặt lại 2 kẹp cố định gọn đẹp ngay sát trước & sau cung uốn (cách đầu cung uốn ~100mm, y hệt hình mẫu!)
                        if (wantClamps && !clampBtrId.IsNull && hasIntersection)
                        {
                            double dot = Math.Max(-1.0, Math.Min(1.0, d1.DotProduct(d2)));
                            double turnRad = Math.Acos(dot);
                            double turnDeg = turnRad * 180.0 / Math.PI;
                            double sb;
                            if (fiUseDouble45 && turnDeg >= 75.0 && turnDeg <= 105.0)
                            {
                                double halfT = turnRad * 0.5;
                                double t45 = 3.2 * fiParams.DiameterMm * Math.Tan(halfT * 0.5);
                                double diag = 2.0 * t45 + 2.0 * fiParams.DiameterMm;
                                double leg = diag / (2.0 * Math.Cos(halfT));
                                sb = leg + t45;
                            }
                            else
                            {
                                sb = effR * Math.Tan(turnRad * 0.5);
                            }
                            double clampOffFromCorner = sb + 100.0;

                            Point3d k1Pt = interPt - d1 * clampOffFromCorner;
                            Point3d k2Pt = interPt + d2 * clampOffFromCorner;
                            double len1Avail = p1Prev.DistanceTo(interPt);
                            double len2Avail = interPt.DistanceTo(p2Next);

                            using (Transaction trK = db.TransactionManager.StartTransaction())
                            {
                                BlockTable btK = (BlockTable)trK.GetObject(db.BlockTableId, OpenMode.ForRead);
                                BlockTableRecord msK = (BlockTableRecord)trK.GetObject(btK[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                                if (len1Avail > clampOffFromCorner + 20.0 && !HasClampNearPoint(keptClamps, k1Pt, 140.0))
                                {
                                    InsertBlockWithAtts(msK, trK, clampBtrId, k1Pt, Math.Atan2(d1.Y, d1.X),
                                        new Scale3d(1, 1, 1), LayerConduitFit, fiParams, 0.0);
                                }
                                if (len2Avail > clampOffFromCorner + 20.0 && !HasClampNearPoint(keptClamps, k2Pt, 140.0))
                                {
                                    InsertBlockWithAtts(msK, trK, clampBtrId, k2Pt, Math.Atan2(d2.Y, d2.X),
                                        new Scale3d(1, 1, 1), LayerConduitFit, fiParams, 0.0);
                                }
                                trK.Commit();
                            }
                        }
                    }
                    finally
                    {
                        _currentRouteId = prevRt;
                    }
                }

                ed.WriteMessage(string.Format(
                    "\n[FI] ✓ Đã nối bo cong 2 ống {0} Ø{1} thành 1 tuyến liền mạch (kèm căn chỉnh kẹp sát góc uốn)!\n",
                    fiParams.Kind == ConduitKind.Flex ? "Ruột gà" : "Ống cứng uPVC", fiParams.DiameterMm));
            }
        }

        #endregion

        #region Lệnh vẽ Live tương tác (OD / RG - mượt 120 FPS, đổi cỡ bằng bàn phím, tự nối TMC & rẽ nhánh)

        private static bool ApplyKeywordToParams(string kw, ConduitParams p, Editor ed)
        {
            if (string.IsNullOrEmpty(kw) || p == null) return false;
            string u = kw.Trim().ToUpperInvariant();
            if (u == "D16") { p.DiameterMm = p.IsSteel ? 20 : 16; ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Đổi cỡ -> Ø{0}mm", p.DiameterMm)); return true; }
            if (u == "D20") { p.DiameterMm = 20; ed.WriteMessage("\n[ỐNG ĐIỆN] Đổi cỡ -> Ø20mm"); return true; }
            if (u == "D25") { p.DiameterMm = 25; ed.WriteMessage("\n[ỐNG ĐIỆN] Đổi cỡ -> Ø25mm"); return true; }
            if (u == "D32") { p.DiameterMm = 32; ed.WriteMessage("\n[ỐNG ĐIỆN] Đổi cỡ -> Ø32mm"); return true; }
            if (u == "D40") { p.DiameterMm = 40; ed.WriteMessage("\n[ỐNG ĐIỆN] Đổi cỡ -> Ø40mm"); return true; }
            if (u == "D50") { p.DiameterMm = p.IsSteel ? 50 : 40; ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Đổi cỡ -> Ø{0}mm", p.DiameterMm)); return true; }
            if (u == "CO") { p.JunctionMode = ConduitJunctionMode.ElbowAndTee; ed.WriteMessage("\n[ỐNG ĐIỆN] Chế độ góc/nhánh -> Co/Uốn (D32/D40 ghép 2 lơi 45°)"); return true; }
            if (u == "BOX") { p.JunctionMode = ConduitJunctionMode.JunctionBoxV240; ed.WriteMessage("\n[ỐNG ĐIỆN] Chế độ góc/nhánh -> Hộp chia ngả V240"); return true; }
            if (u == "R3") { p.FlexBendFactor = 3.0; p.FlexSmoothSpline = false; ed.WriteMessage("\n[RUỘT GÀ] Bán kính uốn -> R = 3×D (góc gấp gọn)"); return true; }
            if (u == "R4") { p.FlexBendFactor = 4.0; p.FlexSmoothSpline = false; ed.WriteMessage("\n[RUỘT GÀ] Bán kính uốn -> R = 4×D (uốn vừa)"); return true; }
            if (u == "R6") { p.FlexBendFactor = 6.0; p.FlexSmoothSpline = false; ed.WriteMessage("\n[RUỘT GÀ] Bán kính uốn -> R = 6×D (uốn rộng êm)"); return true; }
            if (u == "CONGMEM") { p.FlexSmoothSpline = true; ed.WriteMessage("\n[RUỘT GÀ] Chế độ -> Uốn cong mềm chữ S / Spline mượt qua nhiều điểm"); return true; }
            if (u == "BOGOC") { p.FlexSmoothSpline = false; ed.WriteMessage(string.Format("\n[RUỘT GÀ] Chế độ -> Bo cung tròn mọi góc 10°–170° (R = {0:0.#}×D)", p.FlexBendFactor)); return true; }
            return false;
        }

        private static bool PromptNewElevationText(Editor ed, string currentElev, out string newElevText, out double deltaZMm)
        {
            newElevText = currentElev;
            deltaZMm = 0.0;
            double oldMm;
            if (!TryParseElevationMm(currentElev, out oldMm)) oldMm = 3200.0;

            PromptStringOptions pso = new PromptStringOptions(string.Format(
                "\n[ĐỔI CAO ĐỘ] Hiện tại {0} — Nhập cao độ mới theo mét (VD: 2.8, +2.60m, -0.5) hoặc mm (VD: 2800): ",
                currentElev ?? "+3.20m"));
            pso.AllowSpaces = false;
            PromptResult pr = ed.GetString(pso);
            if (pr.Status != PromptStatus.OK || string.IsNullOrWhiteSpace(pr.StringResult)) return false;

            double newMm;
            if (!TryParseElevationMm(pr.StringResult, out newMm))
            {
                ed.WriteMessage("\n[ĐỔI CAO ĐỘ] Giá trị cao độ không hợp lệ!");
                return false;
            }
            deltaZMm = newMm - oldMm;
            newElevText = string.Format(CultureInfo.InvariantCulture, "{0:+0.00;-0.00;0.00}m", newMm / 1000.0);
            return true;
        }

        /// <summary>
        /// Thu hồi 1 ống hiện hữu (để vẽ nối tiếp từ đầu/cuối ống tự thành Co liền mạch trong 1 Block duy nhất):
        /// xóa ống cũ + kẹp/măng sông/nhãn cũ thuộc cùng RouteId (GIỮ NGUYÊN Đầu nối E258/Ruột gà ở đầu xa),
        /// trả về danh sách đỉnh góc đã sắp xếp đúng chiều để nối tiếp.
        /// </summary>
        private static bool ConsumePipeForSeamlessContinuation(
            Document doc,
            ObjectId pipeId,
            Point3d touchWcs,
            bool touchIsAtEndOfReturnedPts,
            out ExtractedPipeInfo info,
            out List<Point3d> orderedPts,
            out bool farEndCap)
        {
            info = null;
            orderedPts = null;
            farEndCap = true;
            if (doc == null || !pipeId.IsValid || pipeId.IsErased) return false;

            Database db = doc.Database;
            Point3d t2 = new Point3d(touchWcs.X, touchWcs.Y, 0.0);

            using (ConduitAutoEraseService.BeginInternalScope())
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockReference br = tr.GetObject(pipeId, OpenMode.ForRead) as BlockReference;
                if (br == null) { tr.Commit(); return false; }

                info = ExtractPipeCornerInfo(br, tr);
                if (info == null || info.CornerPts == null || info.CornerPts.Count < 2) { tr.Commit(); return false; }

                orderedPts = new List<Point3d>(info.CornerPts);
                bool capS = info.CapStart;
                bool capE = info.CapEnd;
                bool touchedStart = orderedPts[0].DistanceTo(t2) <= orderedPts[orderedPts.Count - 1].DistanceTo(t2);

                if (touchIsAtEndOfReturnedPts)
                {
                    // Cần điểm chạm nằm ở CUỐI danh sách (orderedPts[last]) để vẽ tiếp sang điểm mới
                    if (touchedStart)
                    {
                        orderedPts.Reverse();
                        bool tmp = capS; capS = capE; capE = tmp;
                    }
                    farEndCap = capS;
                }
                else
                {
                    // Cần điểm chạm nằm ở ĐẦU danh sách (orderedPts[0]) để nối vào cuối pathPts hiện tại
                    if (!touchedStart)
                    {
                        orderedPts.Reverse();
                        bool tmp = capS; capS = capE; capE = tmp;
                    }
                    farEndCap = capE;
                }

                // Xóa ống cũ + dọn BlockTableRecord cũ
                br.UpgradeOpen();
                br.Erase(true);
                if (!info.BtrIdToPurge.IsNull && info.BtrIdToPurge.IsValid && !info.BtrIdToPurge.IsErased)
                {
                    try
                    {
                        BlockTableRecord btrDel = tr.GetObject(info.BtrIdToPurge, OpenMode.ForRead) as BlockTableRecord;
                        if (btrDel != null && btrDel.GetBlockReferenceIds(true, false).Count == 0)
                        {
                            btrDel.UpgradeOpen();
                            btrDel.Erase(true);
                        }
                    }
                    catch { }
                }

                // Xóa các kẹp/măng sông/nhãn cũ thuộc cùng RouteId (GIỮ NGUYÊN Đầu nối E258/Ruột gà) để rải lại đồng đều không bị trùng
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                List<ObjectId> accToErase = new List<ObjectId>();
                foreach (ObjectId oid in ms)
                {
                    if (!oid.IsValid || oid.IsErased) continue;
                    Entity ent = tr.GetObject(oid, OpenMode.ForRead) as Entity;
                    if (ent == null) continue;

                    string entRt;
                    bool sameRt = !string.IsNullOrEmpty(info.RouteId) && TryReadConduitRouteId(ent, out entRt) &&
                                  string.Equals(entRt, info.RouteId, StringComparison.OrdinalIgnoreCase);

                    BlockReference bAcc = ent as BlockReference;
                    if (bAcc != null)
                    {
                        string bn = GetEffectiveBlockName(bAcc, tr).ToUpperInvariant();
                        if (bn.Contains("DAUNOIREN") || bn.Contains("DAUNOIRUOTGA")) continue;
                        if (sameRt && (bn.StartsWith("NTT_KEPONG_") || bn.StartsWith("NTT_MANGSONG_")))
                        {
                            accToErase.Add(oid);
                            continue;
                        }
                        // Fallback nếu ống cũ chưa có RouteId: chỉ xóa kẹp gần điểm chạm (<= 140mm) để không bị đè vào cung uốn mới
                        if (!sameRt && bn.StartsWith("NTT_KEPONG_"))
                        {
                            Point3d kp = new Point3d(bAcc.Position.X, bAcc.Position.Y, 0.0);
                            if (kp.DistanceTo(t2) <= 140.0) accToErase.Add(oid);
                        }
                    }
                    else if (sameRt && ent is MText && string.Equals(ent.Layer, LayerConduitText, StringComparison.OrdinalIgnoreCase))
                    {
                        accToErase.Add(oid);
                    }
                }

                for (int i = 0; i < accToErase.Count; i++)
                {
                    DBObject del = tr.GetObject(accToErase[i], OpenMode.ForWrite);
                    if (del != null && !del.IsErased) del.Erase(true);
                }

                tr.Commit();
            }
            return true;
        }

        public static ConduitRouteResult DrawConduitLive(
            Document doc,
            ConduitParams p,
            Point3d? preselectedStartWcs = null,
            bool preStartedOnJunction = false)
        {
            if (doc == null || p == null) return null;
            try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch { }
            Editor ed = doc.Editor;
            Database db = doc.Database;
            p.DiameterMm = ConduitParams.NormalizeDiameterForMaterial(p.DiameterMm, p.Material);

            // Cache danh sách TMC, Hộp Vuông & Hộp V240 1 lần duy nhất để PointMonitor hút nam châm mượt 120 FPS (0 lag)
            List<CachedTmcSegment> cachedTmcSegs = ScanAllTmcSegments(db);
            List<CachedSquareBox> cachedSquareBoxes = ScanAllSquareBoxes(db, true);
            List<CachedV240Box> cachedV240Boxes = ScanAllV240Boxes(db);

            Point3d wcsStart = preselectedStartWcs.HasValue ? preselectedStartWcs.Value : Point3d.Origin;
            if (!preselectedStartWcs.HasValue)
            {
            while (true)
            {
                string kindLbl = GetPipeDisplayTitle(p);
                string modeLbl = (p.Kind == ConduitKind.Flex)
                    ? (p.FlexSmoothSpline ? "CongMem" : string.Format("BoGoc R={0:0.#}D", p.FlexBendFactor))
                    : (p.JunctionMode == ConduitJunctionMode.JunctionBoxV240 ? (p.IsSteel ? "Hộp thép tròn" : "Box V240") : "Co/Uốn");
                string szKw = p.IsSteel ? "D20/D25/D32/D40/D50" : "D16/D20/D25/D32/D40";
                string kwHint = (p.Kind == ConduitKind.Flex)
                    ? ("[" + szKw + "/R3/R4/R6/CongMem/BoGoc/CaoDo]")
                    : ("[" + szKw + "/Co/Box/CaoDo]");

                PromptPointOptions ppo1 = new PromptPointOptions(string.Format(
                    "\n[{0} Ø{1} | {2} | EL {3}] Click điểm đầu (hút TMC / Hộp Vuông / ngả trống Hộp tròn, ENTER chọn Polyline) {4}: ",
                    kindLbl, p.DiameterMm, modeLbl, p.ElevationText ?? "+3.20m", kwHint));
                if (!p.IsSteel) ppo1.Keywords.Add("D16");
                ppo1.Keywords.Add("D20");
                ppo1.Keywords.Add("D25");
                ppo1.Keywords.Add("D32");
                ppo1.Keywords.Add("D40");
                if (p.IsSteel) ppo1.Keywords.Add("D50");
                if (p.Kind == ConduitKind.Flex)
                {
                    ppo1.Keywords.Add("R3");
                    ppo1.Keywords.Add("R4");
                    ppo1.Keywords.Add("R6");
                    ppo1.Keywords.Add("CongMem");
                    ppo1.Keywords.Add("BoGoc");
                }
                else
                {
                    ppo1.Keywords.Add("Co");
                    ppo1.Keywords.Add("Box");
                }
                ppo1.Keywords.Add("CaoDo");
                ppo1.AllowNone = true;

                PointMonitorEventHandler startMonitor = delegate(object sender, PointMonitorEventArgs e)
                {
                    try
                    {
                        Point3d curWcs = ((e.Context.History & PointHistoryBits.ObjectSnapped) != 0)
                            ? e.Context.ObjectSnappedPoint
                            : e.Context.ComputedPoint;
                        DetectedBoxPortHit hoverBox = FindBestSquareBoxPortHit(cachedSquareBoxes, curWcs, p.DiameterMm);
                        if (hoverBox != null)
                        {
                            DrawSquareBoxPortSnapOverlay(e.Context.DrawContext, hoverBox, p);
                            return;
                        }
                        DetectedV240PortHit hoverV240 = FindBestV240OpenPortHit(cachedV240Boxes, curWcs);
                        if (hoverV240 != null)
                        {
                            DrawV240OpenPortSnapOverlay(e.Context.DrawContext, hoverV240, p);
                            return;
                        }
                        DetectedTmcEdgeHit hoverHit = FindBestTmcEdgeHit(cachedTmcSegs, curWcs);
                        if (hoverHit != null)
                        {
                            DrawTmcEdgeSnapMarker(e.Context.DrawContext, hoverHit, p);
                        }
                    }
                    catch { }
                };

                PromptPointResult ppr1;
                try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch { }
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
                    if (string.Equals(ppr1.StringResult, "CaoDo", StringComparison.OrdinalIgnoreCase))
                    {
                        string newEl; double dz;
                        if (PromptNewElevationText(ed, p.ElevationText, out newEl, out dz))
                        {
                            p.ElevationText = newEl;
                            ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Đã đặt cao độ vẽ -> EL {0}", p.ElevationText));
                        }
                        continue;
                    }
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
            }

            List<ObjectId> routeEntities = new List<ObjectId>();
            bool startedOnJunction = preStartedOnJunction;
            double startOffsetFromEdgeMm = preStartedOnJunction ? 0.0 : -1.0;
            double endOffsetFromEdgeMm = -1.0;
            int extraConnectors = 0, extraTees = 0, extraBoxes = 0, extraJoiners = 0, extraReducers = 0;
            double extraElevationLenM = 0.0;

            // Kiểm tra điểm đầu: Cổng Hộp Vuông -> Ngả trống Hộp V240 -> Mép TMC -> Ống điện hiện hữu (chỉ khi người dùng tự click điểm đầu)
            DetectedBoxPortHit pendingStartBoxHit = preselectedStartWcs.HasValue ? null : FindBestSquareBoxPortHit(cachedSquareBoxes, wcsStart, p.DiameterMm);
            DetectedV240PortHit pendingStartV240Hit = (preselectedStartWcs.HasValue || pendingStartBoxHit != null) ? null : FindBestV240OpenPortHit(cachedV240Boxes, wcsStart);
            DetectedTmcEdgeHit pendingStartTmcHit = (preselectedStartWcs.HasValue || pendingStartBoxHit != null || pendingStartV240Hit != null) ? null : FindBestTmcEdgeHit(cachedTmcSegs, wcsStart);
            DetectedConduitHit startConduitHit = null;

            string targetInstallElevText = !string.IsNullOrWhiteSpace(p.ElevationText) ? p.ElevationText : "+3.20m";
            bool pendingAutoReturnToTargetElev = false;
            CableTrayZOffsetKind pendingAutoReturnKind = CableTrayZOffsetKind.Z45;
            double remainingLeadMm = 300.0;
            Point3d autoReturnOriginPt = wcsStart;

            if (pendingStartBoxHit != null)
            {
                wcsStart = pendingStartBoxHit.PortPt;
                ed.WriteMessage(string.Format(
                    "\n[ỐNG ĐIỆN] Đã hút cổng {0}/{1} trên Hộp Vuông {2} (cạnh {3:F0}mm) -> kéo chuột hướng ống đi ra để tự chèn {4} Ø{5} & kẹp đầu cách mép hộp 100mm!\n",
                    pendingStartBoxHit.PortIndex + 1, pendingStartBoxHit.PortCount, pendingStartBoxHit.BoxName,
                    pendingStartBoxHit.EdgeLengthMm,
                    p.Kind == ConduitKind.Flex ? "Đầu nối ruột gà" : "Đầu nối ren E258", p.DiameterMm));
            }
            else if (pendingStartV240Hit != null)
            {
                wcsStart = pendingStartV240Hit.MouthPt;
                ed.WriteMessage(string.Format(
                    "\n[HỘP V240] Đã bắt ngả trống trên Hộp V240 {0} ngả Ø{1} -> kéo chuột vẽ ống để tự nâng cấp sang {2} ngả (kẹp đầu cách mép hộp 100mm)!\n",
                    pendingStartV240Hit.Box.Variant, pendingStartV240Hit.Box.DiameterMm, pendingStartV240Hit.TargetVariant));
            }
            else if (pendingStartTmcHit != null)
            {
                double maxAllowedD;
                if (!CanConduitConnectToTray(p.DiameterMm, pendingStartTmcHit.MainHeight, out maxAllowedD))
                {
                    ed.WriteMessage(string.Format(
                        "\n[CẢNH BÁO KẾT NỐI] Không thể kết nối ống điện Ø{0} vào máng cáp H={1:F0}mm vì ống quá lớn (vượt quá 50% H của máng, tối đa Ø{2:F0})!\n",
                        p.DiameterMm, pendingStartTmcHit.MainHeight, maxAllowedD));
                    pendingStartTmcHit = null;
                }
                else
                {
                    string trayMidEl = ComputeTrayMidHeightElevationText(pendingStartTmcHit.ElevationText, pendingStartTmcHit.MainHeight);
                    bool sameLevel = AreConduitAndTraySameLevel(pendingStartTmcHit.ElevationText, pendingStartTmcHit.MainHeight, targetInstallElevText);
                    if (!sameLevel && !AreSameElevation(trayMidEl, targetInstallElevText))
                    {
                        bool connOk, useOld;
                        CableTrayZOffsetKind chosenKind;
                        string outOldEl, outNewEl;
                        double outLeadMm;
                        string tmcMeta = string.Format("W{0:F0} × H{1:F0} • Máng/Khay cáp", pendingStartTmcHit.MainWidth, pendingStartTmcHit.MainHeight);
                        PromptConduitElevationXDataDialog(
                            trayMidEl, "Máng / Khay cáp (Tâm thành)", tmcMeta, true, p, targetInstallElevText,
                            out connOk, out useOld, out chosenKind, out outOldEl, out outNewEl, out outLeadMm);
                        if (!connOk)
                        {
                            ed.WriteMessage("\n[ỐNG ĐIỆN ↔ TMC] Đã chọn đi vượt qua độc lập (không đấu nối vào máng).\n");
                            pendingStartTmcHit = null;
                        }
                        else if (useOld)
                        {
                            p.ElevationText = outOldEl;
                            targetInstallElevText = outOldEl;
                            wcsStart = pendingStartTmcHit.OuterEdgePt;
                            autoReturnOriginPt = wcsStart;
                            pendingAutoReturnToTargetElev = false;
                            ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN ↔ TMC] Hút & dùng đồng mức EL {0} — chèn {1} Ø{2}!\n",
                                outOldEl, p.Kind == ConduitKind.Flex ? "Đầu nối ruột gà" : "Đầu nối ren E258", p.DiameterMm));
                        }
                        else
                        {
                            p.ElevationText = outOldEl;
                            targetInstallElevText = outNewEl;
                            wcsStart = pendingStartTmcHit.OuterEdgePt;
                            autoReturnOriginPt = wcsStart;
                            pendingAutoReturnToTargetElev = !AreSameElevation(outOldEl, outNewEl);
                            pendingAutoReturnKind = chosenKind;
                            remainingLeadMm = outLeadMm;
                            ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN ↔ TMC] Hút EL {0} → ra {1:F0}mm sẽ {2} về EL {3}!\n",
                                outOldEl, outLeadMm, chosenKind == CableTrayZOffsetKind.Z90 ? "Co đứng 90°" : "Đá Z 45°", outNewEl));
                        }
                    }
                    else
                    {
                        p.ElevationText = trayMidEl;
                        wcsStart = pendingStartTmcHit.OuterEdgePt;
                        autoReturnOriginPt = wcsStart;
                        ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN ↔ TMC] Bắt mép TMC (W{0:F0}×H{1:F0}) -> Kết nối tại tâm thành H={2:F0}mm (EL {3}), kéo chuột để chèn {4} Ø{5}!\n",
                            pendingStartTmcHit.MainWidth, pendingStartTmcHit.MainHeight, pendingStartTmcHit.MainHeight * 0.5, p.ElevationText,
                            p.Kind == ConduitKind.Flex ? "Đầu nối ruột gà" : "Đầu nối ren E258", p.DiameterMm));
                    }
                }
            }
            else if (!preselectedStartWcs.HasValue)
            {
                startConduitHit = TryDetectConduitAtPoint(db, wcsStart, null);
                if (startConduitHit != null)
                {
                    if (!string.IsNullOrEmpty(startConduitHit.ElevationText) && !AreSameElevation(startConduitHit.ElevationText, targetInstallElevText))
                    {
                        bool connOk, useOld;
                        CableTrayZOffsetKind chosenKind;
                        string outOldEl, outNewEl;
                        double outLeadMm;
                        string condMeta1 = string.Format("{0} Ø{1}",
                            startConduitHit.Kind == ConduitKind.Flex ? "Ruột gà" : "Ống cứng", startConduitHit.DiameterMm);
                        PromptConduitElevationXDataDialog(
                            startConduitHit.ElevationText, "Ống điện hiện hữu (Cũ)", condMeta1, false, p, targetInstallElevText,
                            out connOk, out useOld, out chosenKind, out outOldEl, out outNewEl, out outLeadMm);
                        if (!connOk)
                        {
                            ed.WriteMessage("\n[ỐNG ĐIỆN] Đã chọn đi vượt qua độc lập (không đấu nối vào ống cũ).\n");
                            startConduitHit = null;
                        }
                        else if (useOld)
                        {
                            wcsStart = startConduitHit.CenterPt;
                            autoReturnOriginPt = wcsStart;
                            p.ElevationText = outOldEl;
                            targetInstallElevText = outOldEl;
                            pendingAutoReturnToTargetElev = false;
                            ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Hút & dùng đồng mức EL {0} từ ống cũ Ø{1}!\n",
                                outOldEl, startConduitHit.DiameterMm));
                        }
                        else
                        {
                            wcsStart = startConduitHit.CenterPt;
                            autoReturnOriginPt = wcsStart;
                            p.ElevationText = outOldEl;
                            targetInstallElevText = outNewEl;
                            pendingAutoReturnToTargetElev = !AreSameElevation(outOldEl, outNewEl);
                            pendingAutoReturnKind = chosenKind;
                            remainingLeadMm = outLeadMm;
                            ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Hút EL {0} → ra {1:F0}mm sẽ {2} về EL {3}!\n",
                                outOldEl, outLeadMm, chosenKind == CableTrayZOffsetKind.Z90 ? "Co đứng 90°" : "Đá Z 45°", outNewEl));
                        }
                    }
                    else
                    {
                        wcsStart = startConduitHit.CenterPt;
                        autoReturnOriginPt = wcsStart;
                        ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Đã bắt ống hiện hữu Ø{0} (EL {1}) -> kéo chuột chọn hướng đi!\n",
                            startConduitHit.DiameterMm, p.ElevationText));
                    }
                }
            }

            List<Point3d> pathPts = new List<Point3d> { wcsStart };
            ConduitRouteResult lastRes = new ConduitRouteResult();
            ConduitRouteResult accumulatedRes = new ConduitRouteResult();

            string prevRouteId = _currentRouteId;
            _currentRouteId = Guid.NewGuid().ToString("N").Substring(0, 10);
            try
            {
            while (true)
            {
                Point3d lastWcs = pathPts[pathPts.Count - 1];
                Matrix3d ucsToWcs = ed.CurrentUserCoordinateSystem;
                Matrix3d wcsToUcs = ucsToWcs.Inverse();

                string szKw2 = p.IsSteel ? "D20/D25/D32/D40/D50" : "D16/D20/D25/D32/D40";
                string nextKwHint = (p.Kind == ConduitKind.Flex)
                    ? ("[" + szKw2 + "/R3/R4/R6/CongMem/BoGoc/CaoDo/DaZ/CRG]")
                    : ("[" + szKw2 + "/Co/Box/CaoDo/DaZ/CRG]");
                PromptPointOptions ppoNext = new PromptPointOptions(string.Format(
                    "\n[{0} LIVE Ø{1} | EL {2}] Click điểm tiếp theo (Zoom/Pan tự do, ENTER hoàn tất) {3}: ",
                    GetPipeDisplayTitle(p), p.DiameterMm, p.ElevationText ?? "+3.20m", nextKwHint));
                ppoNext.UseBasePoint = true;
                ppoNext.BasePoint = lastWcs.TransformBy(wcsToUcs);
                ppoNext.UseDashedLine = false;
                ppoNext.AllowNone = true;
                if (!p.IsSteel) ppoNext.Keywords.Add("D16");
                ppoNext.Keywords.Add("D20");
                ppoNext.Keywords.Add("D25");
                ppoNext.Keywords.Add("D32");
                ppoNext.Keywords.Add("D40");
                if (p.IsSteel) ppoNext.Keywords.Add("D50");
                if (p.Kind == ConduitKind.Flex)
                {
                    ppoNext.Keywords.Add("R3");
                    ppoNext.Keywords.Add("R4");
                    ppoNext.Keywords.Add("R6");
                    ppoNext.Keywords.Add("CongMem");
                    ppoNext.Keywords.Add("BoGoc");
                }
                else
                {
                    ppoNext.Keywords.Add("Co");
                    ppoNext.Keywords.Add("Box");
                }
                ppoNext.Keywords.Add("CaoDo");
                ppoNext.Keywords.Add("DaZ");
                ppoNext.Keywords.Add("CRG");
                ppoNext.Keywords.Add("A");

                bool lastConduitWasOsnapped = false;
                PointMonitorEventHandler monitor = delegate(object sender, PointMonitorEventArgs e)
                {
                    try
                    {
                        bool isOsnapped = ((e.Context.History & PointHistoryBits.ObjectSnapped) != 0);
                        lastConduitWasOsnapped = isOsnapped;
                        Point3d rawWcs = isOsnapped
                            ? e.Context.ObjectSnappedPoint
                            : e.Context.ComputedPoint;
                        bool isAngLocked;
                        double angDeg;
                        Point3d ptWcs = MepAngleSnapHelper.SnapPoint(lastWcs, rawWcs, out isAngLocked, out angDeg, isOsnapped);
                        DrawConduitOverlay(e.Context.DrawContext, lastWcs, ptWcs, p);
                        MepAngleSnapHelper.DrawOverlay(e.Context.DrawContext, lastWcs, ptWcs, Math.Max(20.0, p.DiameterMm * 0.5), isAngLocked, angDeg);
                        DetectedBoxPortHit hoverEndBox = FindBestSquareBoxPortHit(cachedSquareBoxes, ptWcs, p.DiameterMm);
                        if (hoverEndBox != null)
                        {
                            DrawSquareBoxPortSnapOverlay(e.Context.DrawContext, hoverEndBox, p);
                            return;
                        }
                        DetectedV240PortHit hoverEndV240 = FindBestV240OpenPortHit(cachedV240Boxes, ptWcs);
                        if (hoverEndV240 != null)
                        {
                            DrawV240OpenPortSnapOverlay(e.Context.DrawContext, hoverEndV240, p);
                            return;
                        }
                        DetectedTmcEdgeHit hoverEndTmc = FindBestTmcEdgeHit(cachedTmcSegs, ptWcs);
                        if (hoverEndTmc != null)
                        {
                            DrawTmcEdgeSnapMarker(e.Context.DrawContext, hoverEndTmc, p);
                        }
                    }
                    catch { }
                };

                PromptPointResult prNext;
                try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch { }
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
                    string kwUpper = prNext.StringResult.Trim().ToUpperInvariant();
                    if (kwUpper == "A")
                    {
                        MepAngleSnapHelper.CycleMode(ed);
                        continue;
                    }
                    if (kwUpper == "CRG")
                    {
                        // Chuyển đổi trực tiếp Ống Cứng <-> Khớp nối Cứng-RG (NTT_NoiCungRuotGa_D*) <-> Ống Ruột Gà (RG) không thoát lệnh!
                        Vector3d joinDir = Vector3d.XAxis;
                        if (pathPts.Count >= 2)
                        {
                            joinDir = (pathPts[pathPts.Count - 1] - pathPts[pathPts.Count - 2]).GetNormal();
                        }
                        else
                        {
                            PromptPointOptions ppoJDir = new PromptPointOptions("\n[CRG] Click hướng đặt Khớp nối Cứng↔Ruột gà: ");
                            ppoJDir.UseBasePoint = true;
                            ppoJDir.BasePoint = lastWcs.TransformBy(wcsToUcs);
                            PromptPointResult prJDir = ed.GetPoint(ppoJDir);
                            if (prJDir.Status == PromptStatus.OK)
                            {
                                Point3d jdPt = prJDir.Value.TransformBy(ucsToWcs);
                                if (jdPt.DistanceTo(lastWcs) > 5.0)
                                    joinDir = (jdPt - lastWcs).GetNormal();
                            }
                        }

                        // Nếu đã có nhánh ống trước đó, vẽ lại bỏ nét bịt đầu cuối (capEnd = false) để cắm khít vào khớp nối CRG
                        if (pathPts.Count >= 2 && routeEntities.Count > 0)
                        {
                            using (ConduitAutoEraseService.BeginInternalScope())
                            using (DocumentLock dlClean = doc.LockDocument())
                            using (Transaction trClean = db.TransactionManager.StartTransaction())
                            {
                                List<ObjectId> btrsDel = new List<ObjectId>();
                                for (int k = 0; k < routeEntities.Count; k++)
                                {
                                    ObjectId oid = routeEntities[k];
                                    if (!oid.IsValid || oid.IsErased) continue;
                                    BlockReference brChk = trClean.GetObject(oid, OpenMode.ForRead) as BlockReference;
                                    if (brChk != null)
                                    {
                                        string bn = GetEffectiveBlockName(brChk, trClean).ToUpperInvariant();
                                        if (bn.Contains("DAUNOIREN") || bn.Contains("DAUNOIRUOTGA") || bn.Contains("DAUNOIHOP") || bn.Contains("NOIGIAM") || bn.Contains("NOICUNGRUOTGA") || bn.Contains("NOIFMC")) continue;
                                        if (bn.StartsWith("NTT_ONGCUNGLIEN_") || bn.StartsWith("NTT_RUOTGALIEN_"))
                                            btrsDel.Add(brChk.BlockTableRecord);
                                    }
                                    DBObject obj = trClean.GetObject(oid, OpenMode.ForWrite);
                                    if (obj != null && !obj.IsErased) obj.Erase(true);
                                }
                                for (int bi = 0; bi < btrsDel.Count; bi++)
                                {
                                    try
                                    {
                                        BlockTableRecord bd = trClean.GetObject(btrsDel[bi], OpenMode.ForRead) as BlockTableRecord;
                                        if (bd != null && bd.GetBlockReferenceIds(true, false).Count == 0) { bd.UpgradeOpen(); bd.Erase(true); }
                                    }
                                    catch { }
                                }
                                trClean.Commit();
                            }
                            lastRes = DrawConduitAlongPoints(
                                doc, pathPts, p, null,
                                !startedOnJunction, false,
                                startOffsetFromEdgeMm, 0.0);
                        }

                        if (lastRes != null)
                        {
                            accumulatedRes.TotalLengthM += lastRes.TotalLengthM;
                            accumulatedRes.CouplingCount += lastRes.CouplingCount;
                            accumulatedRes.ClampCount += lastRes.ClampCount;
                            accumulatedRes.Elbow90Count += lastRes.Elbow90Count;
                            accumulatedRes.Elbow45Count += lastRes.Elbow45Count;
                            accumulatedRes.BoxCount += lastRes.BoxCount;
                            lastRes = new ConduitRouteResult();
                        }

                        int dJoin = ConduitParams.NormalizeDiameter(p.DiameterMm);
                        double halfL = (2.2 * dJoin + 10.0) / 2.0;
                        Point3d joinCenter = lastWcs + joinDir * halfL;
                        bool fromRigidToFlex = (p.Kind == ConduitKind.Rigid);
                        double joinRot = fromRigidToFlex
                            ? Math.Atan2(joinDir.Y, joinDir.X)
                            : Math.Atan2(-joinDir.Y, -joinDir.X);
                        Point3d resumePt = lastWcs + joinDir * (2.0 * halfL);

                        using (DocumentLock dlJoin = doc.LockDocument())
                        {
                            ObjectId jId = EnsureConduitBlockImported(db, GetJoinerBlockName(p, dJoin));
                            if (!jId.IsNull)
                            {
                                using (Transaction trJ = db.TransactionManager.StartTransaction())
                                {
                                    EnsureAllConduitLayers(db, trJ);
                                    BlockTable btJ = (BlockTable)trJ.GetObject(db.BlockTableId, OpenMode.ForRead);
                                    BlockTableRecord msJ = (BlockTableRecord)trJ.GetObject(btJ[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                                    InsertBlockWithAtts(msJ, trJ, jId, joinCenter, joinRot, new Scale3d(1, 1, 1), p.IsSteel ? LayerSteelFmc : LayerConduitFlex, p, 0.0);
                                    trJ.Commit();
                                }
                                extraJoiners++;
                            }
                            else
                            {
                                resumePt = lastWcs;
                            }
                        }

                        p.Kind = fromRigidToFlex ? ConduitKind.Flex : ConduitKind.Rigid;
                        pathPts = new List<Point3d> { resumePt };
                        routeEntities = new List<ObjectId>();
                        _currentRouteId = Guid.NewGuid().ToString("N").Substring(0, 10);
                        startedOnJunction = true;
                        startOffsetFromEdgeMm = 0.0;
                        endOffsetFromEdgeMm = -1.0;
                        pendingStartBoxHit = null;
                        pendingStartV240Hit = null;
                        pendingStartTmcHit = null;
                        startConduitHit = null;

                        ed.WriteMessage(string.Format(
                            "\n[CRG] ✓ Đã chèn Khớp nối Cứng↔Ruột gà Ø{0} & chuyển sang vẽ tiếp {1} ({2}) liền mạch!\n",
                            dJoin,
                            p.Kind == ConduitKind.Flex ? "RUỘT GÀ" : "ỐNG CỨNG uPVC",
                            p.Kind == ConduitKind.Flex ? "RG" : "OD"));
                        continue;
                    }

                    if (kwUpper == "CAODO" || kwUpper == "DAZ")
                    {
                        string oldEl = p.ElevationText ?? "+3.20m";
                        string newEl;
                        double dzMm;
                        if (PromptNewElevationText(ed, oldEl, out newEl, out dzMm))
                        {
                            double absDz = Math.Abs(dzMm);
                            bool goingUp = (dzMm >= 0.0);
                            if (absDz < 10.0) absDz = 300.0; // Mặc định 0.30m nếu nhập trùng để vẫn minh họa đổi cao độ

                            Vector3d lastDir = (pathPts.Count >= 2)
                                ? (pathPts[pathPts.Count - 1] - pathPts[pathPts.Count - 2]).GetNormal()
                                : Vector3d.XAxis;

                            // Cộng dồn kết quả nhánh cũ & giữ nguyên trên bản vẽ (không xóa khi vẽ nhánh cao độ mới)
                            AccumulateConduitRouteResult(accumulatedRes, lastRes);
                            lastRes = new ConduitRouteResult();

                            Point3d resumePt = lastWcs;
                            if (kwUpper == "CAODO")
                            {
                                InsertElevationDropSymbol(doc, lastWcs, lastDir, p, oldEl, newEl, absDz, goingUp);
                                extraElevationLenM += absDz / 1000.0;
                                ed.WriteMessage(string.Format(
                                    "\n[ĐỔI CAO ĐỘ ĐỨNG] {0} {1} → {2} (L đứng = {3:F2}m) — Tiếp tục vẽ liền mạch trên EL {2}!\n",
                                    goingUp ? "LÊN" : "XUỐNG", oldEl, newEl, absDz / 1000.0));
                            }
                            else
                            {
                                // Đá Z 45° theo hướng tuyến đang đi (nếu mới có 1 điểm thì hỏi click hướng đá Z)
                                if (pathPts.Count < 2)
                                {
                                    PromptPointOptions ppoZDir = new PromptPointOptions("\n[ĐÁ Z] Click hướng đi của đoạn đá Z: ");
                                    ppoZDir.UseBasePoint = true;
                                    ppoZDir.BasePoint = lastWcs.TransformBy(wcsToUcs);
                                    PromptPointResult prZDir = ed.GetPoint(ppoZDir);
                                    if (prZDir.Status == PromptStatus.OK)
                                    {
                                        Point3d zDirPt = prZDir.Value.TransformBy(ucsToWcs);
                                        if (zDirPt.DistanceTo(lastWcs) > 5.0)
                                            lastDir = (zDirPt - lastWcs).GetNormal();
                                    }
                                }
                                resumePt = InsertZOffsetElevationTransition(doc, lastWcs, lastDir, p, oldEl, newEl, absDz, goingUp);
                                double planL = lastWcs.DistanceTo(resumePt);
                                extraElevationLenM += Math.Sqrt(planL * planL + absDz * absDz) / 1000.0;
                                ed.WriteMessage(string.Format(
                                    "\n[ĐÁ Z ĐỔI CAO ĐỘ] {0} {1} → {2} — Tiếp tục vẽ liền mạch từ cuối đoạn đá Z trên EL {2}!\n",
                                    goingUp ? "LÊN" : "XUỐNG", oldEl, newEl));
                            }

                            p.ElevationText = newEl;
                            pathPts = new List<Point3d> { resumePt };
                            routeEntities = new List<ObjectId>();
                            _currentRouteId = Guid.NewGuid().ToString("N").Substring(0, 10);
                            startedOnJunction = true;
                            startOffsetFromEdgeMm = 0.0;
                            endOffsetFromEdgeMm = -1.0;
                            pendingStartBoxHit = null;
                            pendingStartV240Hit = null;
                            pendingStartTmcHit = null;
                            startConduitHit = null;
                        }
                        continue;
                    }

                    ApplyKeywordToParams(prNext.StringResult, p, ed);
                    continue;
                }
                if (prNext.Status != PromptStatus.OK) break;

                Point3d rawNextWcs = prNext.Value.TransformBy(ucsToWcs);
                bool dummyCLocked;
                double dummyCDeg;
                Point3d nextWcs = MepAngleSnapHelper.SnapPoint(lastWcs, rawNextWcs, out dummyCLocked, out dummyCDeg, lastConduitWasOsnapped);
                if (nextWcs.DistanceTo(lastWcs) < 5.0) continue;

                // Chốt điểm đầu trên cổng Hộp Vuông -> chèn Đầu nối E258 / Ruột gà ngay mép hộp & khóa kẹp đầu 100mm từ mép hộp!
                if (pendingStartBoxHit != null && pathPts.Count == 1)
                {
                    Point3d mouthPt = InsertSquareBoxPortConnector(doc, pendingStartBoxHit, p, routeEntities);
                    extraConnectors++;
                    startedOnJunction = true;
                    startOffsetFromEdgeMm = GetConnectorLengthFromEdgeMm(p.DiameterMm);
                    pathPts[0] = mouthPt;
                    lastWcs = mouthPt;
                    pendingStartBoxHit = null;
                }

                // Chốt điểm đầu trên ngả trống Hộp V240 -> tự nâng cấp block (1 -> 2/2L -> 3 -> 4), chèn nối giảm/khớp nối nếu cần!
                if (pendingStartV240Hit != null && pathPts.Count == 1)
                {
                    Point3d vMouthPt;
                    double vEdgeOff;
                    int addRed, addJoin;
                    if (UpgradeV240BoxAndPrepareMouth(doc, pendingStartV240Hit, p, routeEntities, cachedV240Boxes,
                        out vMouthPt, out vEdgeOff, out addRed, out addJoin))
                    {
                        extraReducers += addRed;
                        extraJoiners += addJoin;
                        startedOnJunction = true;
                        startOffsetFromEdgeMm = vEdgeOff;
                        pathPts[0] = vMouthPt;
                        lastWcs = vMouthPt;
                    }
                    pendingStartV240Hit = null;
                    if (nextWcs.DistanceTo(lastWcs) < 5.0) continue;
                }

                // Chốt hướng thành TMC đi ra và chèn Đầu nối ren E258 / Đầu nối ruột gà ngay mép thành TMC!
                if (pendingStartTmcHit != null && pathPts.Count == 1)
                {
                    double exitSign = (nextWcs - pendingStartTmcHit.CenterlinePt).DotProduct(pendingStartTmcHit.MainNormal) >= 0.0 ? 1.0 : -1.0;
                    pendingStartTmcHit.OutwardDir = pendingStartTmcHit.MainNormal * exitSign;
                    pendingStartTmcHit.OuterEdgePt = pendingStartTmcHit.CenterlinePt + pendingStartTmcHit.OutwardDir * (pendingStartTmcHit.MainWidth / 2.0);
                    Point3d mouthPt = InsertTmcEdgeConnector(doc, pendingStartTmcHit, p, routeEntities);
                    extraConnectors++;
                    startedOnJunction = true;
                    startOffsetFromEdgeMm = GetConnectorLengthFromEdgeMm(p.DiameterMm);
                    pathPts[0] = mouthPt;
                    lastWcs = mouthPt;
                    pendingStartTmcHit = null;
                }

                // Xử lý rẽ nhánh / chuyển tiếp tại điểm đầu (nếu bắt ống hiện hữu)
                if (startConduitHit != null && pathPts.Count == 1)
                {
                    Vector3d segDir = (nextWcs - lastWcs).GetNormal();
                    double alignDot = Math.Abs(segDir.DotProduct(startConduitHit.Dir));

                    if (startConduitHit.IsAtEndpoint)
                    {
                        // Bắt tại ĐẦU/CUỐI ống hiện hữu:
                        // 1) Cùng loại & cùng đường kính -> NỐI TIẾP LIỀN MẠCH TỰ THÀNH CO (KHÔNG chèn Hộp V240 3 ngả!)
                        if (startConduitHit.Kind == p.Kind && startConduitHit.DiameterMm == p.DiameterMm)
                        {
                            ExtractedPipeInfo contInfo;
                            List<Point3d> contPts;
                            bool farCap;
                            if (ConsumePipeForSeamlessContinuation(doc, startConduitHit.BlockId, startConduitHit.CenterPt, true, out contInfo, out contPts, out farCap))
                            {
                                if (!string.IsNullOrEmpty(contInfo.RouteId))
                                    _currentRouteId = contInfo.RouteId;
                                pathPts = contPts;
                                lastWcs = pathPts[pathPts.Count - 1];
                                startedOnJunction = !farCap;
                                startOffsetFromEdgeMm = startedOnJunction ? GetConnectorLengthFromEdgeMm(p.DiameterMm) : -1.0;
                                ed.WriteMessage("\n[ỐNG ĐIỆN] Đã nối tiếp từ đầu ống cũ -> tự động bo cong thành Co liền mạch (1 Block duy nhất)!\n");
                            }
                        }
                        // 2) Nối thẳng đổi loại (Cứng <-> Ruột gà)
                        else if (alignDot > 0.85 && startConduitHit.Kind != p.Kind && startConduitHit.DiameterMm == p.DiameterMm)
                        {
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
                                    startedOnJunction = true;
                                    startOffsetFromEdgeMm = 0.0;
                                    pathPts[0] = lastWcs + segDir * (2.0 * halfL);
                                }
                            }
                        }
                        // 3) Nối thẳng đổi cỡ (Nối giảm)
                        else if (alignDot > 0.85 && startConduitHit.Kind == ConduitKind.Rigid && p.Kind == ConduitKind.Rigid && startConduitHit.DiameterMm != p.DiameterMm)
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
                                        startedOnJunction = true;
                                        startOffsetFromEdgeMm = 0.0;
                                        pathPts[0] = lastWcs + segDir * (2.0 * halfL);
                                    }
                                }
                            }
                        }
                    }
                    else if (startConduitHit.IsArcBendHit && startConduitHit.Kind == ConduitKind.Rigid)
                    {
                        // Bắt đầu vẽ nhánh thứ 3 từ cung bo tròn 90° -> tự động xóa cung cũ & chèn Hộp chia ngả 3!
                        Vector3d branchDir;
                        Point3d mouthPt;
                        if (TryResolveArcBendBranchDir(startConduitHit, segDir, out branchDir) &&
                            SplitRigidConduitAndInsertBranchJunction(doc, startConduitHit, branchDir, p, out mouthPt))
                        {
                            extraBoxes++;
                            startedOnJunction = true;
                            startOffsetFromEdgeMm = 0.0;
                            pathPts[0] = mouthPt;
                            ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Đã chuyển cung bo tròn Ø{0} thành Hộp tròn chia ngả 3 (khít 0.00mm)!\n",
                                startConduitHit.DiameterMm));
                        }
                    }
                    else if (!startConduitHit.IsAtEndpoint && startConduitHit.Kind == ConduitKind.Rigid && alignDot < 0.7)
                    {
                        // Chỉ chèn Hộp chia ngả 3 ngả V240 khi rẽ nhánh từ GIỮA thân ống chính!
                        double sideSign = segDir.DotProduct(startConduitHit.Normal) >= 0.0 ? 1.0 : -1.0;
                        Vector3d branchDir = startConduitHit.Normal * sideSign;
                        Point3d mouthPt;
                        if (SplitRigidConduitAndInsertBranchJunction(doc, startConduitHit, branchDir, p, out mouthPt))
                        {
                            extraBoxes++;
                            startedOnJunction = true;
                            startOffsetFromEdgeMm = 0.0;
                            pathPts[0] = mouthPt;
                        }
                    }
                    startConduitHit = null;
                }

                // TỰ ĐỘNG RA 300MM RỒI ĐÁ Z 45° VỀ CAO ĐỘ CÀI ĐẶT (khi vừa hút cao độ từ Máng/Ống hiện hữu)
                if (pendingAutoReturnToTargetElev && pathPts.Count >= 1)
                {
                    Point3d segStartWcs = pathPts[pathPts.Count - 1];
                    Vector3d segVec = nextWcs - segStartWcs;
                    double curSegLen = segVec.Length;
                    double oldZMm, newZMm;
                    if (curSegLen > 10.0 &&
                        TryParseElevationMm(p.ElevationText, out oldZMm) &&
                        TryParseElevationMm(targetInstallElevText, out newZMm))
                    {
                        double absDz = Math.Abs(newZMm - oldZMm);
                        if (absDz >= 20.0)
                        {
                            Vector3d segDir = segVec.GetNormal();
                            int dNorm = ConduitParams.NormalizeDiameter(p.DiameterMm);
                            double expectedZPlanLen = (pendingAutoReturnKind == CableTrayZOffsetKind.Z90)
                                ? 0.0
                                : Math.Max(Math.Max(120.0, 5.0 * dNorm), Math.Min(600.0, absDz));
                            double alreadyMoved = (pathPts.Count == 1) ? segStartWcs.DistanceTo(autoReturnOriginPt) : 0.0;
                            double leadDist = Math.Max(150.0, remainingLeadMm - alreadyMoved);

                            if (curSegLen >= leadDist + expectedZPlanLen + 50.0)
                            {
                                Point3d zStartPt = segStartWcs + segDir * leadDist;
                                pathPts.Add(zStartPt);
                                routeEntities = CleanupTempRouteEntitiesAndKeepConnectors(doc, db, routeEntities);
                                ConduitRouteResult preRes = DrawConduitAlongPoints(
                                    doc, pathPts, p, routeEntities,
                                    !startedOnJunction, false,
                                    startOffsetFromEdgeMm, 0.0);
                                AccumulateConduitRouteResult(accumulatedRes, preRes);

                                Point3d zEndPt = zStartPt;
                                if (pendingAutoReturnKind == CableTrayZOffsetKind.Z90)
                                {
                                    InsertElevationDropSymbol(doc, zStartPt, segDir, p, p.ElevationText, targetInstallElevText, absDz, newZMm > oldZMm);
                                    extraElevationLenM += absDz / 1000.0;
                                }
                                else
                                {
                                    zEndPt = InsertZOffsetElevationTransition(doc, zStartPt, segDir, p, p.ElevationText, targetInstallElevText, absDz, newZMm > oldZMm);
                                    double zPlanL = zStartPt.DistanceTo(zEndPt);
                                    extraElevationLenM += Math.Sqrt(zPlanL * zPlanL + absDz * absDz) / 1000.0;
                                }

                                ed.WriteMessage(string.Format(
                                    "\n[TỰ ĐỘNG CHUYỂN EL] Đã ra {0:F0}mm ở EL {1} → {2} về cao độ cài đặt EL {3}!\n",
                                    leadDist + alreadyMoved, p.ElevationText,
                                    pendingAutoReturnKind == CableTrayZOffsetKind.Z90 ? "Co đứng 90°" : "Đá Z 45°",
                                    targetInstallElevText));

                                p.ElevationText = targetInstallElevText;
                                pendingAutoReturnToTargetElev = false;
                                pathPts = new List<Point3d> { zEndPt };
                                routeEntities = new List<ObjectId>();
                                _currentRouteId = Guid.NewGuid().ToString("N").Substring(0, 10);
                                startedOnJunction = true;
                                startOffsetFromEdgeMm = 0.0;
                                endOffsetFromEdgeMm = -1.0;
                                lastWcs = zEndPt;
                                lastRes = new ConduitRouteResult();
                            }
                            else
                            {
                                remainingLeadMm = Math.Max(100.0, remainingLeadMm - curSegLen);
                            }
                        }
                        else
                        {
                            p.ElevationText = targetInstallElevText;
                            pendingAutoReturnToTargetElev = false;
                        }
                    }
                }

                // Kiểm tra điểm vừa bấm có ĐÂM VÀO cổng Hộp Vuông / mép TMC / thân ống khác cùng cao độ không
                bool endedOnJunction = false;
                endOffsetFromEdgeMm = -1.0;

                DetectedBoxPortHit endBoxHit = FindBestSquareBoxPortHit(cachedSquareBoxes, nextWcs, p.DiameterMm);
                DetectedV240PortHit endV240Hit = (endBoxHit == null) ? FindBestV240OpenPortHit(cachedV240Boxes, nextWcs) : null;
                DetectedTmcEdgeHit endTmcHit = (endBoxHit == null && endV240Hit == null) ? FindBestTmcEdgeHit(cachedTmcSegs, nextWcs) : null;

                // CHIỀU ĐẾN: Nếu điểm cuối đâm vào Máng/Ống hiện hữu khác cao độ -> bật Bảng chọn XDATA!
                if (!pendingAutoReturnToTargetElev && endBoxHit == null && endV240Hit == null && pathPts.Count >= 1)
                {
                    string targetEndEl = null;
                    string endTargetLabel = null;
                    string endTargetMeta = null;
                    bool isEndTmc = false;
                    if (endTmcHit != null)
                    {
                        double maxDChk;
                        if (CanConduitConnectToTray(p.DiameterMm, endTmcHit.MainHeight, out maxDChk) &&
                            !AreConduitAndTraySameLevel(endTmcHit.ElevationText, endTmcHit.MainHeight, p.ElevationText))
                        {
                            targetEndEl = ComputeTrayMidHeightElevationText(endTmcHit.ElevationText, endTmcHit.MainHeight);
                            endTargetLabel = "Máng / Khay cáp đích";
                            endTargetMeta = string.Format("W{0:F0} × H{1:F0} • Máng/Khay cáp", endTmcHit.MainWidth, endTmcHit.MainHeight);
                            isEndTmc = true;
                        }
                    }
                    else
                    {
                        HashSet<ObjectId> exclEnd = new HashSet<ObjectId>(routeEntities);
                        DetectedConduitHit endCondPre = TryDetectConduitAtPoint(db, nextWcs, exclEnd);
                        if (endCondPre != null && !string.IsNullOrEmpty(endCondPre.ElevationText) &&
                            !AreSameElevation(endCondPre.ElevationText, p.ElevationText))
                        {
                            targetEndEl = endCondPre.ElevationText;
                            endTargetLabel = "Ống điện đích (Cũ)";
                            endTargetMeta = string.Format("{0} Ø{1}",
                                endCondPre.Kind == ConduitKind.Flex ? "Ruột gà" : "Ống cứng", endCondPre.DiameterMm);
                        }
                    }

                    if (!string.IsNullOrEmpty(targetEndEl) && !AreSameElevation(targetEndEl, p.ElevationText))
                    {
                        bool connOk, useOld;
                        CableTrayZOffsetKind chosenKind;
                        string outEndEl, outCurEl;
                        double outLeadEndMm;
                        PromptConduitElevationXDataDialog(
                            targetEndEl, endTargetLabel, endTargetMeta, isEndTmc, p, p.ElevationText,
                            out connOk, out useOld, out chosenKind, out outEndEl, out outCurEl, out outLeadEndMm);
                        if (!connOk)
                        {
                            if (isEndTmc) endTmcHit = null;
                            ed.WriteMessage("\n[ỐNG ĐIỆN] Đã chọn đi vượt qua độc lập (không đấu nối vào điểm đích).\n");
                        }
                        else if (useOld)
                        {
                            p.ElevationText = outEndEl;
                        }
                        else
                        {
                            Point3d segStartWcs = pathPts[pathPts.Count - 1];
                            Vector3d segVec = nextWcs - segStartWcs;
                            double curSegLen = segVec.Length;
                            double curZMm, endZMm;
                            if (TryParseElevationMm(outCurEl, out curZMm) && TryParseElevationMm(outEndEl, out endZMm))
                            {
                                double absDz = Math.Abs(endZMm - curZMm);
                                int dNorm = ConduitParams.NormalizeDiameter(p.DiameterMm);
                                double expectedZPlanLen = (chosenKind == CableTrayZOffsetKind.Z90)
                                    ? 0.0
                                    : Math.Max(Math.Max(120.0, 5.0 * dNorm), Math.Min(600.0, absDz));
                                if (absDz >= 20.0 && curSegLen >= expectedZPlanLen + outLeadEndMm + 50.0)
                                {
                                    Vector3d segDir = segVec.GetNormal();
                                    Point3d zEndTarget = nextWcs - segDir * outLeadEndMm;
                                    Point3d zStartTarget = zEndTarget - segDir * expectedZPlanLen;

                                    pathPts.Add(zStartTarget);
                                    routeEntities = CleanupTempRouteEntitiesAndKeepConnectors(doc, db, routeEntities);
                                    ConduitRouteResult preRes = DrawConduitAlongPoints(
                                        doc, pathPts, p, routeEntities,
                                        !startedOnJunction, false,
                                        startOffsetFromEdgeMm, 0.0);
                                    AccumulateConduitRouteResult(accumulatedRes, preRes);

                                    Point3d actualZEnd = zStartTarget;
                                    if (chosenKind == CableTrayZOffsetKind.Z90)
                                    {
                                        InsertElevationDropSymbol(doc, zStartTarget, segDir, p, outCurEl, outEndEl, absDz, endZMm > curZMm);
                                        extraElevationLenM += absDz / 1000.0;
                                    }
                                    else
                                    {
                                        actualZEnd = InsertZOffsetElevationTransition(doc, zStartTarget, segDir, p, outCurEl, outEndEl, absDz, endZMm > curZMm);
                                        double zPlanL = zStartTarget.DistanceTo(actualZEnd);
                                        extraElevationLenM += Math.Sqrt(zPlanL * zPlanL + absDz * absDz) / 1000.0;
                                    }

                                    ed.WriteMessage(string.Format(
                                        "\n[TỰ ĐỘNG CHUYỂN EL ĐẾN] {0} {1} → {2} trước điểm nối 300mm!\n",
                                        chosenKind == CableTrayZOffsetKind.Z90 ? "Co đứng 90°" : "Đá Z 45°",
                                        outCurEl, outEndEl));

                                    p.ElevationText = outEndEl;
                                    pathPts = new List<Point3d> { actualZEnd };
                                    routeEntities = new List<ObjectId>();
                                    _currentRouteId = Guid.NewGuid().ToString("N").Substring(0, 10);
                                    startedOnJunction = true;
                                    startOffsetFromEdgeMm = 0.0;
                                    endOffsetFromEdgeMm = -1.0;
                                    lastWcs = actualZEnd;
                                    lastRes = new ConduitRouteResult();
                                }
                            }
                        }
                    }
                }

                List<Point3d> appendedEndPipePts = null;
                if (endBoxHit != null)
                {
                    if (endBoxHit.IsWallMountedTopPort)
                    {
                        nextWcs = endBoxHit.PortPt;
                        endedOnJunction = true;
                        double pipeZMm;
                        if (!TryParseElevationMm(p.ElevationText, out pipeZMm)) pipeZMm = 3000.0;
                        double boxZMm = pipeZMm;
                        if (!string.IsNullOrWhiteSpace(endBoxHit.ElevationText))
                        {
                            double tmpBoxZ;
                            if (TryParseElevationMm(endBoxHit.ElevationText, out tmpBoxZ)) boxZMm = tmpBoxZ;
                        }
                        double dzBox = Math.Abs(boxZMm - pipeZMm);
                        if (dzBox > 30.0)
                        {
                            string boxElFmt = string.Format(CultureInfo.InvariantCulture, "{0:+0.00;-0.00;+0.00}m", boxZMm / 1000.0);
                            Vector3d refD = (nextWcs - lastWcs).Length > 1.0 ? (nextWcs - lastWcs).GetNormal() : Vector3d.XAxis;
                            InsertElevationDropSymbol(doc, nextWcs, refD, p, p.ElevationText, boxElFmt, dzBox, boxZMm > pipeZMm);
                            extraElevationLenM += dzBox / 1000.0;
                            ed.WriteMessage(string.Format(
                                "\n[ỐNG ĐIỆN] Đã cắm thẳng từ trên ({0} → {1}) vào tâm đỉnh hộp gắn tường {2}!\n",
                                p.ElevationText, boxElFmt, endBoxHit.BoxName));
                        }
                        else
                        {
                            ed.WriteMessage(string.Format(
                                "\n[ỐNG ĐIỆN] Đã kết nối vào tâm lỗ đột đỉnh hộp gắn tường {0}!\n",
                                endBoxHit.BoxName));
                        }
                    }
                    else
                    {
                        Point3d mouthPt = InsertSquareBoxPortConnector(doc, endBoxHit, p, routeEntities);
                        extraConnectors++;
                        nextWcs = mouthPt;
                        endedOnJunction = true;
                        endOffsetFromEdgeMm = GetConnectorLengthFromEdgeMm(p.DiameterMm);
                        ed.WriteMessage(string.Format(
                            "\n[ỐNG ĐIỆN] Đã tự hút cổng {0}/{1} trên Hộp Vuông {2} & chèn {3} Ø{4}!\n",
                            endBoxHit.PortIndex + 1, endBoxHit.PortCount, endBoxHit.BoxName,
                            p.Kind == ConduitKind.Flex ? "Đầu nối ruột gà" : "Đầu nối ren E258", p.DiameterMm));
                    }
                }
                else if (endV240Hit != null)
                {
                    Point3d vMouthPt;
                    double vEdgeOff;
                    int addRed, addJoin;
                    if (UpgradeV240BoxAndPrepareMouth(doc, endV240Hit, p, routeEntities, cachedV240Boxes,
                        out vMouthPt, out vEdgeOff, out addRed, out addJoin))
                    {
                        extraReducers += addRed;
                        extraJoiners += addJoin;
                        nextWcs = vMouthPt;
                        endedOnJunction = true;
                        endOffsetFromEdgeMm = vEdgeOff;
                    }
                }
                else if (endTmcHit != null)
                {
                    double maxAllowedD;
                    if (!CanConduitConnectToTray(p.DiameterMm, endTmcHit.MainHeight, out maxAllowedD))
                    {
                        ed.WriteMessage(string.Format(
                            "\n[CẢNH BÁO KẾT NỐI] Không thể kết nối ống điện Ø{0} vào máng cáp H={1:F0}mm vì ống quá lớn (vượt quá 50% H của máng, tối đa Ø{2:F0})!\n",
                            p.DiameterMm, endTmcHit.MainHeight, maxAllowedD));
                    }
                    else if (!AreConduitAndTraySameLevel(endTmcHit.ElevationText, endTmcHit.MainHeight, p.ElevationText))
                    {
                        ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Khác cao độ TMC (EL {0} ≠ EL {1}) -> Vẽ vượt qua độc lập!\n",
                            endTmcHit.ElevationText, p.ElevationText));
                    }
                    else
                    {
                        p.ElevationText = ComputeTrayMidHeightElevationText(endTmcHit.ElevationText, endTmcHit.MainHeight);
                        double approachSign = (lastWcs - endTmcHit.CenterlinePt).DotProduct(endTmcHit.MainNormal) >= 0.0 ? 1.0 : -1.0;
                        endTmcHit.OutwardDir = endTmcHit.MainNormal * approachSign;
                        endTmcHit.OuterEdgePt = endTmcHit.CenterlinePt + endTmcHit.OutwardDir * (endTmcHit.MainWidth / 2.0);
                        Point3d mouthPt = InsertTmcEdgeConnector(doc, endTmcHit, p, routeEntities);
                        extraConnectors++;
                        nextWcs = mouthPt;
                        endedOnJunction = true;
                        endOffsetFromEdgeMm = GetConnectorLengthFromEdgeMm(p.DiameterMm);
                        ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN ↔ TMC] Đã chèn {0} Ø{1} vào giữa thành máng H={2:F0}mm (vị trí H={3:F0}mm | EL {4})!\n",
                            p.Kind == ConduitKind.Flex ? "Đầu nối ruột gà" : "Đầu nối ren E258", p.DiameterMm,
                            endTmcHit.MainHeight, endTmcHit.MainHeight * 0.5, p.ElevationText));
                    }
                }
                else
                {
                    HashSet<ObjectId> excludeSet = new HashSet<ObjectId>(routeEntities);
                    DetectedConduitHit endCondHit = TryDetectConduitAtPoint(db, nextWcs, excludeSet);
                    if (endCondHit != null && endCondHit.IsAtEndpoint && endCondHit.Kind == p.Kind && endCondHit.DiameterMm == p.DiameterMm)
                    {
                        // Đâm vào ĐẦU MÚT ống cùng cỡ/cùng loại -> nối liền tự thành Co trong 1 Block duy nhất!
                        if (string.IsNullOrEmpty(endCondHit.ElevationText) || AreSameElevation(endCondHit.ElevationText, p.ElevationText))
                        {
                            ExtractedPipeInfo endInfo;
                            List<Point3d> endPts;
                            bool farCap;
                            if (ConsumePipeForSeamlessContinuation(doc, endCondHit.BlockId, endCondHit.CenterPt, false, out endInfo, out endPts, out farCap))
                            {
                                nextWcs = endPts[0];
                                if (endPts.Count > 1)
                                {
                                    appendedEndPipePts = new List<Point3d>();
                                    for (int ei = 1; ei < endPts.Count; ei++) appendedEndPipePts.Add(endPts[ei]);
                                }
                                endedOnJunction = !farCap;
                                endOffsetFromEdgeMm = endedOnJunction ? GetConnectorLengthFromEdgeMm(p.DiameterMm) : -1.0;
                                ed.WriteMessage("\n[ỐNG ĐIỆN] Đã nối liền vào đầu ống đích thành 1 tuyến bo cong duy nhất!\n");
                            }
                        }
                    }
                    else if (endCondHit != null && endCondHit.Kind == ConduitKind.Rigid && !endCondHit.IsAtEndpoint)
                    {
                        if (!string.IsNullOrEmpty(endCondHit.ElevationText) && !AreSameElevation(endCondHit.ElevationText, p.ElevationText))
                        {
                            ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Khác cao độ ống chính (EL {0} ≠ EL {1}) -> Không đấu nối Tê/Box!\n",
                                endCondHit.ElevationText, p.ElevationText));
                        }
                        else if (endCondHit.IsArcBendHit)
                        {
                            Vector3d incomingDir = (endCondHit.CenterPt - lastWcs).GetNormal();
                            Vector3d bDir;
                            Point3d mouthPt;
                            if (TryResolveArcBendBranchDir(endCondHit, -incomingDir, out bDir) &&
                                SplitRigidConduitAndInsertBranchJunction(doc, endCondHit, bDir, p, out mouthPt))
                            {
                                extraBoxes++;
                                nextWcs = mouthPt;
                                endedOnJunction = true;
                                endOffsetFromEdgeMm = 0.0;
                                ed.WriteMessage(string.Format("\n[ỐNG ĐIỆN] Đã chuyển cung bo tròn Ø{0} thành Hộp tròn chia ngả 3 (khít 0.00mm)!\n",
                                    endCondHit.DiameterMm));
                            }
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
                                    endOffsetFromEdgeMm = 0.0;
                                }
                            }
                        }
                    }
                }

                pathPts.Add(nextWcs);
                bool mergedEndPipe = (appendedEndPipePts != null && appendedEndPipePts.Count > 0);
                if (mergedEndPipe)
                {
                    for (int ei = 0; ei < appendedEndPipePts.Count; ei++) pathPts.Add(appendedEndPipePts[ei]);
                }

                // Xóa tuyến tạm bước trước (giữ lại connector đầu/cuối, đồng thời dọn sạch BlockTableRecord tạm NTT_ONGCUNGLIEN_* / NTT_RUOTGALIEN_*)
                routeEntities = CleanupTempRouteEntitiesAndKeepConnectors(doc, db, routeEntities);

                lastRes = DrawConduitAlongPoints(
                    doc, pathPts, p, routeEntities,
                    !startedOnJunction, !endedOnJunction,
                    startOffsetFromEdgeMm, endOffsetFromEdgeMm);
                if (endedOnJunction || mergedEndPipe) break;
            }
            }
            finally
            {
                _currentRouteId = prevRouteId;
            }

            if (lastRes != null)
            {
                lastRes.TotalLengthM += accumulatedRes.TotalLengthM + extraElevationLenM;
                lastRes.CouplingCount += accumulatedRes.CouplingCount;
                lastRes.ClampCount += accumulatedRes.ClampCount;
                lastRes.Elbow90Count += accumulatedRes.Elbow90Count;
                lastRes.Elbow45Count += accumulatedRes.Elbow45Count;
                lastRes.BoxCount += accumulatedRes.BoxCount + extraBoxes;
                lastRes.ConnectorCount += extraConnectors;
                lastRes.TeeCount += extraTees;
                lastRes.JoinerCount += extraJoiners;
                lastRes.ReducerCount += extraReducers;

                ed.WriteMessage(string.Format(
                    "\n[ỐNG ĐIỆN] Hoàn tất tuyến {0} Ø{1} (EL {2}): Dài {3:F2}m | {4} Co90 | {5} Lơi45 | {6} Tê | {7} Box V240 | {8} Đầu răng | {9} Măng sông | {10} Kẹp.\n",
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

            List<CachedTmcSegment> cachedTmcSegs = (fittingMode == "CONN") ? ScanAllTmcSegments(db) : null;
            List<CachedSquareBox> cachedSquareBoxes = (fittingMode == "CONN") ? ScanAllSquareBoxes(db, true) : null;
            PointMonitorEventHandler connTmcMonitor = null;
            if (fittingMode == "CONN" && ((cachedTmcSegs != null && cachedTmcSegs.Count > 0) || (cachedSquareBoxes != null && cachedSquareBoxes.Count > 0)))
            {
                connTmcMonitor = delegate (object sender, PointMonitorEventArgs e)
                {
                    try
                    {
                        if (e == null || e.Context == null || !e.Context.PointComputed) return;
                        ConduitParams previewParams = p.Clone();
                        previewParams.Kind = isFlexConn ? ConduitKind.Flex : ConduitKind.Rigid;
                        previewParams.DiameterMm = d;

                        DetectedBoxPortHit hoverBox = FindBestSquareBoxPortHit(cachedSquareBoxes, e.Context.ComputedPoint, d);
                        if (hoverBox != null)
                        {
                            DrawSquareBoxPortSnapOverlay(e.Context.DrawContext, hoverBox, previewParams);
                            return;
                        }
                        DetectedTmcEdgeHit hoverHit = FindBestTmcEdgeHit(cachedTmcSegs, e.Context.ComputedPoint);
                        if (hoverHit != null)
                        {
                            DrawTmcEdgeSnapMarker(e.Context.DrawContext, hoverHit, previewParams);
                        }
                    }
                    catch { }
                };
                ed.PointMonitor += connTmcMonitor;
            }

            try
            {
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

                // Nếu chạy lệnh CRG rời (fittingMode == "JOIN") và click vào đầu mút 1 ống hiện hữu -> tự hút, chèn CRG & nhảy thẳng sang vẽ RG/OD!
                if (fittingMode == "JOIN")
                {
                    DetectedConduitHit joinEndHit = TryDetectConduitAtPoint(db, posWcs, null);
                    if (joinEndHit != null && joinEndHit.IsAtEndpoint)
                    {
                        int jd = joinEndHit.DiameterMm;
                        Vector3d outDir = joinEndHit.IsAtEnd ? joinEndHit.Dir : -joinEndHit.Dir;
                        double halfL = (2.2 * jd + 10.0) / 2.0;
                        Point3d jCenter = joinEndHit.CenterPt + outDir * halfL;
                        bool fromRigid = (joinEndHit.Kind == ConduitKind.Rigid);
                        double jRot = fromRigid ? Math.Atan2(outDir.Y, outDir.X) : Math.Atan2(-outDir.Y, -outDir.X);
                        Point3d resumePt = joinEndHit.CenterPt + outDir * (2.0 * halfL);

                        using (DocumentLock dl = doc.LockDocument())
                        {
                            ObjectId jId = EnsureConduitBlockImported(db, "NTT_NoiCungRuotGa_D" + jd);
                            if (!jId.IsNull)
                            {
                                using (Transaction tr = db.TransactionManager.StartTransaction())
                                {
                                    EnsureAllConduitLayers(db, tr);
                                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                                    InsertBlockWithAtts(ms, tr, jId, jCenter, jRot, new Scale3d(1, 1, 1), LayerConduitFlex, p, 0.0);
                                    tr.Commit();
                                }
                                ConduitParams nextP = p.Clone();
                                nextP.DiameterMm = jd;
                                nextP.Kind = fromRigid ? ConduitKind.Flex : ConduitKind.Rigid;
                                if (!string.IsNullOrEmpty(joinEndHit.ElevationText)) nextP.ElevationText = joinEndHit.ElevationText;
                                ed.WriteMessage(string.Format(
                                    "\n[CRG] ✓ Đã tự chèn Khớp nối Cứng↔RG Ø{0} tại đầu ống & chuyển thẳng sang vẽ {1}!\n",
                                    jd, nextP.Kind == ConduitKind.Flex ? "RUỘT GÀ [RG]" : "ỐNG CỨNG [OD]"));
                                DrawConduitLive(doc, nextP, resumePt, true);
                                break;
                            }
                        }
                    }
                }

                // Nếu chèn Đầu nối (CONN) gần cổng Hộp Vuông hoặc mép TMC -> tự hút 1-Click khít mép & xoay cổ ren vào trong
                if (fittingMode == "CONN")
                {
                    DetectedBoxPortHit boxHit = FindBestSquareBoxPortHit(cachedSquareBoxes, posWcs, d);
                    if (boxHit != null)
                    {
                        ConduitParams connParams = p.Clone();
                        connParams.Kind = isFlexConn ? ConduitKind.Flex : ConduitKind.Rigid;
                        connParams.DiameterMm = d;
                        InsertSquareBoxPortConnector(doc, boxHit, connParams, null);
                        ed.WriteMessage(string.Format("\n[PHỤ KIỆN ỐNG] Đã tự hút cổng {0}/{1} trên Hộp Vuông {2} & chèn {3}!",
                            boxHit.PortIndex + 1, boxHit.PortCount, boxHit.BoxName, blkName));
                        continue;
                    }

                    if (cachedTmcSegs != null && cachedTmcSegs.Count > 0)
                    {
                        DetectedTmcEdgeHit tmcHit = FindBestTmcEdgeHit(cachedTmcSegs, posWcs);
                        if (tmcHit != null)
                        {
                            double maxAllowedD;
                            if (!CanConduitConnectToTray(d, tmcHit.MainHeight, out maxAllowedD))
                            {
                                ed.WriteMessage(string.Format(
                                    "\n[CẢNH BÁO KẾT NỐI] Không thể kết nối đầu nối Ø{0} vào máng cáp H={1:F0}mm vì ống quá lớn (vượt quá 50% H, tối đa Ø{2:F0})!\n",
                                    d, tmcHit.MainHeight, maxAllowedD));
                                continue;
                            }
                            bool sameElev = AreConduitAndTraySameLevel(tmcHit.ElevationText, tmcHit.MainHeight, p.ElevationText);
                            if (sameElev)
                            {
                                ConduitParams connParams = p.Clone();
                                connParams.Kind = isFlexConn ? ConduitKind.Flex : ConduitKind.Rigid;
                                connParams.DiameterMm = d;
                                connParams.ElevationText = ComputeTrayMidHeightElevationText(tmcHit.ElevationText, tmcHit.MainHeight);
                                InsertTmcEdgeConnector(doc, tmcHit, connParams, null);
                                ed.WriteMessage(string.Format("\n[PHỤ KIỆN ỐNG ↔ TMC] Đã chèn {0} vào giữa thành TMC (H={1:F0}mm -> vị trí H={2:F0}mm | EL {3})!",
                                    blkName, tmcHit.MainHeight, tmcHit.MainHeight * 0.5, connParams.ElevationText));
                                continue;
                            }
                            else
                            {
                                ed.WriteMessage(string.Format("\n[PHỤ KIỆN ỐNG] Lưu ý: TMC đang ở cao độ {0} khác cao độ ống {1} — đặt tự do.\n", tmcHit.ElevationText, p.ElevationText));
                            }
                        }
                    }
                }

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
                        if (blkName.StartsWith("NTT_BoxVuong_", StringComparison.OrdinalIgnoreCase))
                        {
                            // Bổ sung sẵn các điểm Point (OSNAP NODE) chia đều trên 4 cạnh của hộp vuông vừa nạp
                            BlockTableRecord boxBtr = tr.GetObject(btrId, OpenMode.ForRead) as BlockTableRecord;
                            if (boxBtr != null)
                            {
                                double mnX = double.MaxValue, mxX = double.MinValue, mnY = double.MaxValue, mxY = double.MinValue;
                                bool okB = false;
                                foreach (ObjectId eid in boxBtr)
                                {
                                    Entity eBox = tr.GetObject(eid, OpenMode.ForRead) as Entity;
                                    if (eBox == null || !eBox.Visible || eBox is DBText || eBox is MText || eBox is DBPoint || eBox is AttributeDefinition) continue;
                                    try
                                    {
                                        Extents3d ex = eBox.GeometricExtents;
                                        if (ex.MinPoint.X < mnX) mnX = ex.MinPoint.X;
                                        if (ex.MaxPoint.X > mxX) mxX = ex.MaxPoint.X;
                                        if (ex.MinPoint.Y < mnY) mnY = ex.MinPoint.Y;
                                        if (ex.MaxPoint.Y > mxY) mxY = ex.MaxPoint.Y;
                                        okB = true;
                                    }
                                    catch { }
                                }
                                if (okB && mxX > mnX + 20.0 && mxY > mnY + 20.0)
                                    EnsureSquareBoxNodePointsInBtr(db, tr, btrId, mnX, mxX, mnY, mxY);
                            }
                        }
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                        InsertBlockWithAtts(ms, tr, btrId, posWcs, rot, new Scale3d(1, 1, 1), layerName, p, 0.0);
                        tr.Commit();
                    }
                }
                ed.WriteMessage(string.Format("\n[PHỤ KIỆN ỐNG] Đã chèn {0} thành công!", blkName));
            }
            }
            finally
            {
                if (connTmcMonitor != null)
                {
                    try { ed.PointMonitor -= connTmcMonitor; } catch { }
                }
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
            TypedValue[] filterVals = new TypedValue[] { new TypedValue((int)DxfCode.Start, "INSERT,LWPOLYLINE") };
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
                    Entity scanEnt = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (scanEnt == null) continue;

                    // Thống kê tuyến ống cứng uốn liên tục (LWPOLYLINE đường tim có XData RUN:*|CENTER)
                    Polyline plPipe = scanEnt as Polyline;
                    if (plPipe != null)
                    {
                        if (!string.Equals(plPipe.Layer, LayerConduitCenter, StringComparison.OrdinalIgnoreCase)) continue;
                        string rId;
                        bool isCenter, cS, cE;
                        if (!TryReadConduitRunMeta(plPipe, out rId, out isCenter, out cS, out cE) || !isCenter) continue;

                        ConduitKind plKind;
                        int plDiam;
                        string plElev;
                        double plLenXd;
                        if (!TryReadConduitXData(plPipe, out plKind, out plDiam, out plElev, out plLenXd)) continue;
                        if (plKind != ConduitKind.Rigid) continue;

                        double plLenM = plPipe.Length / 1000.0;
                        if (plLenM <= 0.001) continue;

                        string plKey = "01_ONGCUNG_D" + plDiam;
                        ConduitBoqRow plRow;
                        if (!stats.TryGetValue(plKey, out plRow))
                        {
                            plRow = new ConduitBoqRow
                            {
                                Name = "Ống điện cứng uPVC Ø" + plDiam,
                                Unit = "m",
                                Qty = 0.0,
                                Note = string.Format("Quy đổi cây {0:0.##}m", stickM)
                            };
                            stats[plKey] = plRow;
                        }
                        plRow.Qty += plLenM;
                        continue;
                    }

                    BlockReference br = scanEnt as BlockReference;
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
                    else if ((m = Regex.Match(bn, @"^NTT_ONGCUNGLIEN_D(\d+)_")).Success)
                    {
                        string dStr = m.Groups[1].Value;
                        double lenMm = 0.0;
                        ConduitKind xk; int xd; string xe;
                        ConduitMaterial xMat;
                        TryReadConduitMaterial(br, out xMat);
                        if (TryReadConduitXData(br, out xk, out xd, out xe, out lenMm) && lenMm > 1.0)
                        {
                            lenMm *= Math.Abs(br.ScaleFactors.X);
                        }
                        else
                        {
                            Polyline cPl = FindCenterlinePolylineInBlock(br, tr);
                            if (cPl != null) lenMm = cPl.Length * Math.Abs(br.ScaleFactors.X);
                        }
                        if (xMat == ConduitMaterial.SteelEmt)
                        {
                            key = "01B_EMT_D" + dStr;
                            label = "Ống thép luồn dây EMT Ø" + dStr;
                            note = "UL 797 — Quy đổi cây 3.05m";
                        }
                        else if (xMat == ConduitMaterial.SteelImc)
                        {
                            key = "01C_IMC_D" + dStr;
                            label = "Ống thép ren IMC Ø" + dStr;
                            note = "UL 1242 — Quy đổi cây 3.05m";
                        }
                        else
                        {
                            key = "01_ONGCUNG_D" + dStr;
                            label = "Ống điện cứng uPVC Ø" + dStr;
                            note = string.Format("Quy đổi cây {0:0.##}m", stickM);
                        }
                        unit = "m";
                        addQty = lenMm / 1000.0;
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
                    else if ((m = Regex.Match(bn, @"^NTT_RUOTGALIEN_D(\d+)_")).Success)
                    {
                        string dStr = m.Groups[1].Value;
                        double lenMm = 0.0;
                        ConduitKind xk; int xd; string xe;
                        ConduitMaterial xMat;
                        TryReadConduitMaterial(br, out xMat);
                        if (TryReadConduitXData(br, out xk, out xd, out xe, out lenMm) && lenMm > 1.0)
                        {
                            lenMm *= Math.Abs(br.ScaleFactors.X);
                        }
                        else
                        {
                            Polyline cPl = FindCenterlinePolylineInBlock(br, tr);
                            if (cPl != null) lenMm = cPl.Length * Math.Abs(br.ScaleFactors.X);
                        }
                        if (xMat != ConduitMaterial.Pvc)
                        {
                            key = "02B_FMC_D" + dStr;
                            label = "Ống ruột gà lõi thép FMC Ø" + dStr;
                            note = "Ruột gà lõi thép mạ kẽm";
                        }
                        else
                        {
                            key = "02_RUOTGA_D" + dStr;
                            label = "Ống ruột gà luồn dây Ø" + dStr;
                            note = "Ống mềm chống cháy";
                        }
                        unit = "m";
                        addQty = lenMm / 1000.0;
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_(ONGLENXUONG|DAZ)_D(\d+)_")).Success)
                    {
                        string dStr = m.Groups[2].Value;
                        double lenMm = 0.0;
                        ConduitKind xk = ConduitKind.Rigid;
                        int xd; string xe;
                        if (TryReadConduitXData(br, out xk, out xd, out xe, out lenMm) && lenMm > 1.0)
                        {
                            if (xk == ConduitKind.Flex)
                            {
                                key = "02_RUOTGA_D" + dStr;
                                label = "Ống ruột gà luồn dây Ø" + dStr;
                                note = "Ống mềm chống cháy";
                            }
                            else
                            {
                                key = "01_ONGCUNG_D" + dStr;
                                label = "Ống điện cứng uPVC Ø" + dStr;
                                note = string.Format("Quy đổi cây {0:0.##}m", stickM);
                            }
                            unit = "m";
                            addQty = lenMm / 1000.0;
                        }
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
                    else if ((m = Regex.Match(bn, @"^NTT_EMT_ONGTHANG_D(\d+)$")).Success)
                    {
                        key = "01B_EMT_D" + m.Groups[1].Value;
                        label = "Ống thép luồn dây EMT Ø" + m.Groups[1].Value;
                        unit = "m"; addQty = Math.Abs(br.ScaleFactors.X) * 1.0; note = "UL 797 — Quy đổi cây 3.05m";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_IMC_ONGTHANG_D(\d+)$")).Success)
                    {
                        key = "01C_IMC_D" + m.Groups[1].Value;
                        label = "Ống thép ren IMC Ø" + m.Groups[1].Value;
                        unit = "m"; addQty = Math.Abs(br.ScaleFactors.X) * 1.0; note = "UL 1242 — Quy đổi cây 3.05m";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_FMC_THANG_D(\d+)$")).Success)
                    {
                        key = "02B_FMC_D" + m.Groups[1].Value;
                        label = "Ống ruột gà lõi thép FMC Ø" + m.Groups[1].Value;
                        unit = "m"; addQty = Math.Abs(br.ScaleFactors.X) * 0.5; note = "Ruột gà lõi thép mạ kẽm";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_EMT_KHOPNOI_D(\d+)$")).Success)
                    {
                        key = "20_EMT_KN_D" + m.Groups[1].Value; label = "Khớp nối trơn bắt vít EMT Ø" + m.Groups[1].Value; note = "Phụ kiện ống thép EMT";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_IMC_KHOPNOIREN_D(\d+)$")).Success)
                    {
                        key = "21_IMC_KN_D" + m.Groups[1].Value; label = "Khớp nối ren IMC Ø" + m.Groups[1].Value; note = "Phụ kiện ống thép IMC";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_(EMT|IMC|FMC)_DAUNOIHOP_D(\d+)$")).Success)
                    {
                        key = "22_THEP_DNH_" + m.Groups[1].Value + "_D" + m.Groups[2].Value;
                        label = string.Format("Đầu nối hộp/TMC ống {0} Ø{1}", m.Groups[1].Value, m.Groups[2].Value); note = "Phụ kiện ống thép";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_(EMT|IMC)_NOIFMC_D(\d+)$")).Success)
                    {
                        key = "23_THEP_NOIFMC_" + m.Groups[1].Value + "_D" + m.Groups[2].Value;
                        label = string.Format("Khớp nối chuyển tiếp {0} ↔ Ruột gà lõi thép Ø{1}", m.Groups[1].Value, m.Groups[2].Value); note = "Phụ kiện ống thép";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_THEP_NOIGIAM_D(\d+)X(\d+)$")).Success)
                    {
                        key = "24_THEP_NG_" + m.Groups[1].Value + "X" + m.Groups[2].Value;
                        label = string.Format("Cút thu nối giảm ống thép Ø{0}/Ø{1}", m.Groups[1].Value, m.Groups[2].Value); note = "Phụ kiện ống thép";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_THEP_BOXTRON_([1234L]+)_D(\d+)$")).Success)
                    {
                        key = "25_THEP_BOX_" + m.Groups[1].Value + "_D" + m.Groups[2].Value;
                        label = string.Format("Hộp chia ngả kim loại tròn ({0} ngả) Ø{1}", m.Groups[1].Value, m.Groups[2].Value); note = "Phụ kiện ống thép";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_THEP_CODUC_(LB|LL|LR|T|C|90)_D(\d+)$")).Success)
                    {
                        string ct = m.Groups[1].Value;
                        key = "26_THEP_CODUC_" + ct + "_D" + m.Groups[2].Value;
                        label = (ct == "90")
                            ? ("Co đúc cong 90° có nắp mở (NQT) Ø" + m.Groups[2].Value)
                            : string.Format("Co đúc kiểm tra {0} ống thép Ø{1}", ct, m.Groups[2].Value);
                        note = "Conduit Body / NQT";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_THEP_TEDUC_D(\d+)$")).Success)
                    {
                        key = "26B_THEP_TEDUC_D" + m.Groups[1].Value;
                        label = "Tê đúc kiểm tra nắp chữ T (NQT) Ø" + m.Groups[1].Value;
                        note = "Phụ kiện ống thép NQT";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_THEP_KEP(C|OMEGA|TREOTY|TIEPDIA)_D(\d+)$")).Success)
                    {
                        string kT = m.Groups[1].Value;
                        string kName = (kT == "TREOTY") ? "Kẹp treo ống thép ty ren (SKI)"
                            : (kT == "OMEGA" ? "Kẹp Omega 2 tai thép"
                            : (kT == "TIEPDIA" ? "Kẹp tiếp địa ống thép (PE)" : "Kẹp chữ C thép có đế"));
                        key = "27_THEP_KEP_" + kT + "_D" + m.Groups[2].Value;
                        label = kName + " Ø" + m.Groups[2].Value; note = "Phụ kiện ống thép";
                    }
                    else if ((m = Regex.Match(bn, @"^NTT_THEP_BOXVUONG_(\d+)X(\d+)$")).Success)
                    {
                        key = "28_THEP_PB_" + m.Groups[1].Value + "X" + m.Groups[2].Value;
                        label = string.Format("Hộp đấu dây Pullbox thép {0}x{1}mm", m.Groups[1].Value, m.Groups[2].Value); note = "Hộp thép mạ kẽm";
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

                double txtH = (defaultParams != null && defaultParams.TextHeightMm >= 20.0) ? defaultParams.TextHeightMm : 200.0;
                double titleH = txtH * 1.35;
                double hdrH = txtH * 1.10;
                double dataH = txtH;
                double rowH = txtH * 2.4;

                int totalRows = sorted.Count + 2;
                tbl.SetSize(totalRows, 5);
                tbl.SetRowHeight(rowH);
                tbl.Rows[0].Height = txtH * 3.0;
                tbl.Rows[1].Height = txtH * 2.6;
                tbl.Columns[0].Width = txtH * 5.0;
                tbl.Columns[1].Width = txtH * 36.0;
                tbl.Columns[2].Width = txtH * 6.5;
                tbl.Columns[3].Width = txtH * 9.5;
                tbl.Columns[4].Width = txtH * 24.0;

                tbl.Cells[0, 0].TextHeight = titleH;
                tbl.Cells[0, 0].Alignment = CellAlignment.MiddleCenter;
                tbl.Cells[0, 0].TextString = "BẢNG TỔNG HỢP KHỐI LƯỢNG ỐNG ĐIỆN & PHỤ KIỆN (BS 4607 / SINO-VANLOCK)";

                string[] headers = new string[] { "STT", "Danh Mục Ống / Phụ Kiện", "ĐVT", "Số Lượng", "Quy Cách / Ghi Chú" };
                for (int c = 0; c < 5; c++)
                {
                    tbl.Cells[1, c].TextHeight = hdrH;
                    tbl.Cells[1, c].Alignment = CellAlignment.MiddleCenter;
                    tbl.Cells[1, c].TextString = headers[c];
                }

                for (int i = 0; i < sorted.Count; i++)
                {
                    ConduitBoqRow item = sorted[i].Value;
                    int rIdx = i + 2;
                    for (int c = 0; c < 5; c++)
                    {
                        tbl.Cells[rIdx, c].TextHeight = dataH;
                        tbl.Cells[rIdx, c].Alignment = (c == 1 || c == 4) ? CellAlignment.MiddleLeft : CellAlignment.MiddleCenter;
                    }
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
                tbl.GenerateLayout();

                ms.AppendEntity(tbl);
                tr.AddNewlyCreatedDBObject(tbl, true);
                tr.Commit();
            }

            ed.WriteMessage(string.Format("\n[BOQ ỐNG ĐIỆN] Đã xuất bảng thống kê gồm {0} hạng mục thành công!\n", sorted.Count));
        }

        private static string FormatElevMeters(double zMm)
        {
            double r = Math.Round(zMm);
            return (r >= 0.0 ? "+" : "") + r.ToString("0", CultureInfo.InvariantCulture) + "mm";
        }

        private static void InsertSlopedZOffsetExact(
            Document doc,
            Point3d p1,
            Point3d p2,
            ConduitParams p)
        {
            int d = ConduitParams.NormalizeDiameterForMaterial(p.DiameterMm, p.Material);
            double r = d / 2.0;
            double ri = Math.Max(1.0, r - 1.8);
            Point3d startWcs = new Point3d(p1.X, p1.Y, 0.0);
            Point3d endWcs = new Point3d(p2.X, p2.Y, 0.0);
            Vector3d dv = endWcs - startWcs;
            double planLen = dv.Length;
            if (planLen < 20.0) return;
            Vector3d uDir = dv / planLen;
            double absDz = Math.Abs(p2.Z - p1.Z);
            double trueLenMm = Math.Sqrt(planLen * planLen + absDz * absDz);

            string lay = GetPipeLayer(p);
            string runId = Guid.NewGuid().ToString("N").Substring(0, 8);
            string blkName = string.Format("NTT_DaZ_D{0}_{1}", d, runId);
            double rot = Math.Atan2(uDir.Y, uDir.X);

            using (DocumentLock docLock = doc.LockDocument())
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                EnsureAllConduitLayers(doc.Database, tr);
                BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                bt.UpgradeOpen();
                BlockTableRecord btr = new BlockTableRecord();
                btr.Name = blkName;
                btr.Origin = Point3d.Origin;
                ObjectId btrId = bt.Add(btr);
                tr.AddNewlyCreatedDBObject(btr, true);

                Line[] lines = new Line[]
                {
                    new Line(new Point3d(0, r, 0), new Point3d(planLen, r, 0)),
                    new Line(new Point3d(0, -r, 0), new Point3d(planLen, -r, 0)),
                    new Line(new Point3d(0, ri, 0), new Point3d(planLen, ri, 0)),
                    new Line(new Point3d(0, -ri, 0), new Point3d(planLen, -ri, 0)),
                    new Line(new Point3d(0, 0, 0), new Point3d(planLen, 0, 0)),
                    new Line(new Point3d(planLen * 0.22, -r, 0), new Point3d(planLen * 0.32, r, 0)),
                    new Line(new Point3d(planLen * 0.68, -r, 0), new Point3d(planLen * 0.78, r, 0)),
                    new Line(new Point3d(planLen * 0.27, -r * 0.7, 0), new Point3d(planLen * 0.73, r * 0.7, 0))
                };
                string[] lays = new string[] { lay, lay, LayerConduitCenter, LayerConduitCenter, LayerConduitCenter, lay, lay, LayerConduitFit };
                for (int i = 0; i < lines.Length; i++)
                {
                    lines[i].Layer = lays[i];
                    lines[i].Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                    btr.AppendEntity(lines[i]);
                    tr.AddNewlyCreatedDBObject(lines[i], true);
                }

                BlockReference br = new BlockReference(startWcs, btrId);
                br.Rotation = rot;
                br.Layer = lay;
                br.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                ms.AppendEntity(br);
                tr.AddNewlyCreatedDBObject(br, true);

                string dazExtra = string.Format("Z_OFFSET|Z1:{0}|Z2:{1}", FormatElevMeters(p1.Z), FormatElevMeters(p2.Z));
                StampConduitXData(doc.Database, tr, br, p, trueLenMm, dazExtra);
                tr.Commit();
            }
        }

        private static bool TryInsertConduitBranchBox3(Document doc, Point3d wcs2d, Vector3d branchDir, ConduitParams p, List<ObjectId> createdIds)
        {
            Database db = doc.Database;
            bool nearExistingConduit = false;
            double mainRot = Math.Atan2(branchDir.Y, branchDir.X) + Math.PI * 0.5;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                foreach (ObjectId id in ms)
                {
                    Entity ent = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                    if (ent == null || ent.IsErased) continue;
                    string lu = (ent.Layer ?? "").ToUpperInvariant();
                    if (!lu.Contains("MEP_ELEC_CONDUIT") && !lu.Contains("MEP_ELEC_FLEX") && !lu.Contains("MEP_ELEC_STEEL")) continue;
                    try
                    {
                        Extents3d ext = ent.GeometricExtents;
                        if (wcs2d.X >= ext.MinPoint.X - 60.0 && wcs2d.X <= ext.MaxPoint.X + 60.0 &&
                            wcs2d.Y >= ext.MinPoint.Y - 60.0 && wcs2d.Y <= ext.MaxPoint.Y + 60.0)
                        {
                            nearExistingConduit = true;
                            break;
                        }
                    }
                    catch { }
                }
                tr.Commit();
            }

            if (!nearExistingConduit) return false;
            int d = ConduitParams.NormalizeDiameterForMaterial(p.DiameterMm, p.Material);
            string boxBlk = GetRoundBoxBlockName(p.IsSteel, "3", d);
            ObjectId boxBtrId = EnsureConduitBlockImported(db, boxBlk);
            if (boxBtrId.IsNull) return false;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                EnsureAllConduitLayers(db, tr);
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                BlockReference br = new BlockReference(wcs2d, boxBtrId);
                br.Rotation = mainRot;
                br.Layer = GetFitLayer(p);
                br.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256);
                ObjectId oid = ms.AppendEntity(br);
                tr.AddNewlyCreatedDBObject(br, true);
                StampConduitXData(db, tr, br, p, 0.0, "BOX3");
                if (createdIds != null) createdIds.Add(oid);
                tr.Commit();
            }
            return true;
        }

        /// <summary>
        /// Dựng tuyến Ống Điện 3D (uPVC cứng / Ruột gà uPVC / Ống thép EMT-IMC / Ruột gà lõi thép FMC)
        /// trực tiếp từ BIM 3D MEP STUDIO xuống AutoCAD (100% Block thư viện chuẩn SINO-VANLOCK / EMT-FMC,
        /// tự chèn Đầu nối ren thành TMC hoặc Box chia ngã 3, không tự chèn Text nhãn).
        /// </summary>
        public static bool RouteConduit3DFromStudio(
            List<Point3d> pts3d,
            string conduitType,
            int diamMm,
            out string message)
        {
            message = "";
            if (pts3d == null || pts3d.Count < 2)
            {
                message = "Cần ít nhất 2 điểm để vẽ ống điện 3D.";
                return false;
            }

            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                message = "Không có bản vẽ AutoCAD nào đang mở.";
                return false;
            }

            string tUp = (conduitType ?? "PvcRigid").Trim().ToUpperInvariant();
            ConduitMaterial mat = (tUp == "STEELEMT" || tUp == "STEELIMC" || tUp == "STEELFMC")
                ? ConduitMaterial.SteelEmt
                : ConduitMaterial.Pvc;
            ConduitKind kind = (tUp == "PVCFLEX" || tUp == "STEELFMC" || tUp == "FLEX")
                ? ConduitKind.Flex
                : ConduitKind.Rigid;

            ConduitParams p = new ConduitParams
            {
                Material = mat,
                Kind = kind,
                DiameterMm = ConduitParams.NormalizeDiameterForMaterial(diamMm > 0 ? diamMm : 20, mat),
                JunctionMode = ConduitJunctionMode.ElbowAndTee,
                ClampKind = mat == ConduitMaterial.Pvc ? ConduitClampKind.ClipC_V280 : ConduitClampKind.Omega,
                ElevationText = FormatElevMeters(pts3d[0].Z),
                ClampSpacingM = 1.2,
                StickLengthM = 2.92,
                InsertCouplings = false,
                InsertClamps = true,
                AddAnnotations = false,
                FlexBendFactor = 3.0,
                FlexSmoothSpline = (kind == ConduitKind.Flex)
            };

            try
            {
                List<Point3d> workPts = new List<Point3d>(pts3d);
                List<ObjectId> createdIds = new List<ObjectId>();
                bool placedTmcConn = false;
                bool placedBranchBox = false;
                int horizRuns = 0;
                int vertRuns = 0;
                int slopeRuns = 0;

                using (DocumentLock dl = doc.LockDocument())
                {
                    Point3d p0_2d = new Point3d(workPts[0].X, workPts[0].Y, 0.0);
                    List<CachedSquareBox> sqBoxes = ScanAllSquareBoxes(doc.Database, false);
                    DetectedBoxPortHit boxHit = FindBestSquareBoxPortHit(sqBoxes, p0_2d, p.DiameterMm);
                    DetectedTmcEdgeHit tmcHit = (boxHit == null) ? TryDetectTmcEdgeAtPoint(doc.Database, p0_2d) : null;
                    if (boxHit != null)
                    {
                        boxHit.ElevationText = p.ElevationText;
                        Point3d sockPt = InsertSquareBoxPortConnector(doc, boxHit, p, createdIds);
                        workPts[0] = new Point3d(sockPt.X, sockPt.Y, workPts[0].Z);
                        placedTmcConn = true;
                    }
                    else if (tmcHit != null)
                    {
                        Point3d sockPt = InsertTmcEdgeConnector(doc, tmcHit, p, createdIds);
                        workPts[0] = new Point3d(sockPt.X, sockPt.Y, workPts[0].Z);
                        placedTmcConn = true;
                    }
                    else if (workPts.Count >= 2)
                    {
                        Vector3d d0 = new Vector3d(workPts[1].X - workPts[0].X, workPts[1].Y - workPts[0].Y, 0.0);
                        if (d0.Length > 30.0)
                            placedBranchBox = TryInsertConduitBranchBox3(doc, p0_2d, d0.GetNormal(), p, createdIds);
                    }

                    List<Point3d> curHoriz = new List<Point3d>();
                    double curHorizZ = workPts[0].Z;
                    curHoriz.Add(new Point3d(workPts[0].X, workPts[0].Y, 0.0));

                    for (int i = 0; i < workPts.Count - 1; i++)
                    {
                        Point3d a = workPts[i];
                        Point3d b = workPts[i + 1];
                        double dx = b.X - a.X;
                        double dy = b.Y - a.Y;
                        double hLen = Math.Sqrt(dx * dx + dy * dy);
                        double dz = Math.Abs(b.Z - a.Z);

                        if (dz < 40.0)
                        {
                            if (hLen >= 15.0)
                                curHoriz.Add(new Point3d(b.X, b.Y, 0.0));
                        }
                        else
                        {
                            // Đẩy đoạn ngang trước đó nếu có >= 2 điểm
                            if (curHoriz.Count >= 2)
                            {
                                p.ElevationText = FormatElevMeters(curHorizZ);
                                DrawConduitAlongPoints(doc, curHoriz, p, createdIds, true, true);
                                horizRuns++;
                            }

                            if (hLen < 60.0)
                            {
                                // Trục đứng 90° (Lên / Xuống)
                                Vector3d refDir = Vector3d.XAxis;
                                if (curHoriz.Count >= 2)
                                {
                                    Vector3d lastV = curHoriz[curHoriz.Count - 1] - curHoriz[curHoriz.Count - 2];
                                    if (lastV.Length > 1.0) refDir = lastV.GetNormal();
                                }
                                p.ElevationText = FormatElevMeters(b.Z);
                                InsertElevationDropSymbol(doc, new Point3d(a.X, a.Y, 0.0), refDir, p, FormatElevMeters(a.Z), FormatElevMeters(b.Z), dz, b.Z > a.Z);
                                vertRuns++;
                            }
                            else
                            {
                                // Đoạn Đá Z / Ống nghiêng 3D (hoặc Ruột gà uốn 3D)
                                p.ElevationText = FormatElevMeters(b.Z);
                                InsertSlopedZOffsetExact(doc, a, b, p);
                                slopeRuns++;
                            }

                            curHoriz = new List<Point3d>();
                            curHorizZ = b.Z;
                            curHoriz.Add(new Point3d(b.X, b.Y, 0.0));
                        }
                    }

                    if (curHoriz.Count >= 2)
                    {
                        p.ElevationText = FormatElevMeters(curHorizZ);
                        DrawConduitAlongPoints(doc, curHoriz, p, createdIds, true, true);
                        horizRuns++;
                    }
                }

                doc.Editor.UpdateScreen();
                string dispName = p.IsSteel
                    ? (p.Kind == ConduitKind.Flex ? "Ruột gà lõi thép FMC" : "Ống thép EMT/IMC")
                    : (p.Kind == ConduitKind.Flex ? "Ruột gà uPVC" : "Ống cứng uPVC");
                string extra = placedTmcConn ? " + Đầu nối ren thành TMC" : (placedBranchBox ? " + Box chia ngã 3" : "");
                message = string.Format("Đã dựng {0} Ø{1} ({2} tuyến ngang, {3} trục đứng, {4} đoạn đá Z{5}).",
                    dispName, p.DiameterMm, horizRuns, vertRuns, slopeRuns, extra);
                return true;
            }
            catch (System.Exception ex)
            {
                message = "Lỗi dựng ống điện 3D: " + ex.Message;
                return false;
            }
        }

        #endregion
    }
}
