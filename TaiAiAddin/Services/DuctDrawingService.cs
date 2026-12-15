using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using TaiAiAddin.Models;
using TaiAiAddin.Views;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Bộ công cụ vẽ ống gió HVAC chuẩn SMACNA + TCVN 5687:2024 dạng Block DWG thực thụ
    /// (Phong cách thao tác nhanh kiểu Lisp Nam / HVAC 15: VOG, VON, VOPL, VPK, VOM).
    /// </summary>
    public static class DuctDrawingService
    {
        public static DuctDesignConfig ActiveConfig = new DuctDesignConfig();

        private class PlacedSegmentRecord
        {
            public Point3d StartPt;
            public Point3d EndPt;
            public Vector3d Dir;
            public DuctDesignConfig ConfigSnapshot;
            public List<ObjectId> ElbowIds;
            public List<ObjectId> StraightIds;
        }

        #region 1. LỆNH VOG - VẼ ỐNG GIÓ LIÊN TỤC LIVE JIG 60 FPS

        public static void ExecuteLiveDuctDrawing(Point3d? initialStartPoint = null, Vector3d? initialDirection = null)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            // Preload 100% Block DWG thư viện & Layer TRƯỚC khi mở Transaction vẽ
            DuctBlockLibraryService.EnsureDuctLayers(db);
            DuctBlockLibraryService.PreloadCoreDuctBlocks(db);
            if (ActiveConfig != null && ActiveConfig.Shape == DuctShape.Rectangular && ActiveConfig.ElbowStyle == DuctElbowStyle.SquareVanes)
            {
                string sqBlkVopl;
                string sqPathVopl = DuctBlockLibraryService.EnsureSquareElbow90Dwg(ActiveConfig.ActivePlanWidthMm, 100.0, out sqBlkVopl);
                DuctBlockLibraryService.EnsureBlockLoaded(db, sqPathVopl, sqBlkVopl);
            }

            DuctDesignConfig cfg = ActiveConfig.Clone();
            List<PlacedSegmentRecord> history = new List<PlacedSegmentRecord>();

            ed.WriteMessage(string.Format(
                "\n[NTT VOG] Vẽ ống gió SMACNA Block | Hệ: {0} | Cỡ: {1} | Bích: {2} | Đốt: {3:0}mm | BOP: +{4:0}mm\n",
                SmacnaStandards.GetSystemCode(cfg.SystemType),
                cfg.GetSizeText(),
                cfg.FlangeType,
                cfg.SegmentLengthMm,
                cfg.BopElevationMm));

            Point3d currentPt;
            MainDuctSnapInfo vogStartSnap = null;
            List<ObjectId> fcuAutoInitIds = null;
            bool hasPlacedAnyMainDuct = false;
            Vector3d? prevDir = initialDirection;
            if (initialStartPoint.HasValue)
            {
                currentPt = initialStartPoint.Value;
            }
            else
            {
                PromptPointOptions ppo = new PromptPointOptions(string.Format(
                    "\nChọn điểm bắt đầu tuyến ống gió (click ống chính -> Gót giày | click FCU -> Mở hộp thoại kết nối | Ống liền: {0}) [W/H/D/S/J/B/E/C/I/L/V/P]: ",
                    cfg.NoSplitSegments ? "BẬT" : "TẮT"));
                ppo.Keywords.Add("W", "W", "W-Rộng");
                ppo.Keywords.Add("H", "H", "H-Cao");
                ppo.Keywords.Add("D", "D", "D-Tròn");
                ppo.Keywords.Add("S", "S", "S-Hệ");
                ppo.Keywords.Add("J", "J", "J-Canh lề");
                ppo.Keywords.Add("B", "B", "B-Bích");
                ppo.Keywords.Add("E", "E", "E-BOP");
                ppo.Keywords.Add("C", "C", "C-Kiểu Co");
                ppo.Keywords.Add("I", "I", "I-Bảo ôn");
                ppo.Keywords.Add("L", "L", "L-Chia đoạn");
                ppo.Keywords.Add("V", "V", "V-Canvas");
                ppo.Keywords.Add("P", "P", "P-Plenum");
                ppo.AllowNone = true;

                while (true)
                {
                    PromptPointResult ppr = ed.GetPoint(ppo);
                    if (ppr.Status == PromptStatus.Keyword)
                    {
                        HandleConfigKeyword(ed, cfg, ppr.StringResult);
                        ActiveConfig = cfg.Clone();
                        continue;
                    }
                    if (ppr.Status != PromptStatus.OK) return;
                    currentPt = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                    break;
                }

                // Ưu tiên 1: Tự động nhận diện click vào block FCU / VRV-IDU / Hộp Plenum -> Chèn Canvas + Côn chuyển + Plenum hồi đồng tâm EL!
                FcuSnapInfo fcuSnap = TryFindNearbyFcuOrPlenum(db, currentPt, cfg);
                if (fcuSnap != null)
                {
                    cfg.SystemType = fcuSnap.SystemType;
                    if (fcuSnap.SystemType == DuctSystemType.FA && fcuSnap.IsFromPlenum)
                    {
                        cfg.Shape = DuctShape.Round;
                        cfg.DiameterMm = 150.0;
                        cfg.FlangeType = DuctFlangeType.Spiral;
                    }
                    double activeH = cfg.Shape == DuctShape.Round ? cfg.DiameterMm : cfg.HeightMm;
                    cfg.BopElevationMm = Math.Round(fcuSnap.CollarCenterZMm - activeH * 0.5);

                    List<ObjectId> spawnedIds = new List<ObjectId>();
                    Point3d nextStartPt = fcuSnap.PortPtWcs;

                    if (fcuSnap.IsFromPlenum)
                    {
                        // Bắt trực tiếp từ cổ sau (RAD) hoặc cổ bên -X (FAD) của Plenum có sẵn
                        currentPt = fcuSnap.PortPtWcs;
                        prevDir = fcuSnap.OutDir;
                        ed.WriteMessage(string.Format(
                            "\n[VOG-FCU] Bắt cổ {0} trên Hộp Plenum ({1}) | BOP đồng tâm: +{2:0}mm.",
                            fcuSnap.SystemType == DuctSystemType.FA ? "Gió tươi FAD Ø150" : "Gió hồi RAD",
                            fcuSnap.BlockName, cfg.BopElevationMm));
                    }
                    else if (fcuSnap.IsSupplyFromFcu)
                    {
                        // Hiện hộp thoại cấu hình kết nối FCU (chọn Côn vát êm / Box cấp / Thẳng, Đồng tâm / Lệch trái / Lệch phải, kích thước, Canvas, Box hồi)
                        double fcuElInit = fcuSnap.CollarCenterZMm - fcuSnap.CollarHeightMm * 0.5;
                        FcuDuctConnectionDialog dlg = new FcuDuctConnectionDialog(
                            fcuSnap.BlockName,
                            fcuSnap.CollarWidthMm, fcuSnap.CollarHeightMm,
                            cfg.ActivePlanWidthMm, cfg.Shape == DuctShape.Round ? cfg.DiameterMm : cfg.HeightMm,
                            fcuElInit);
                        bool? dlgOk = Application.ShowModalWindow(dlg);
                        if (dlgOk != true) return;

                        double colW = dlg.CollarWidthMm;
                        double colH = dlg.CollarHeightMm;
                        double outW = dlg.SupplyType == FcuSupplyConnType.Straight ? colW : dlg.OutWidthMm;
                        double outH = dlg.SupplyType == FcuSupplyConnType.Straight ? colH : dlg.OutHeightMm;
                        double fcuEl = dlg.FcuElevationMm;
                        double colCtrZ = fcuEl + colH * 0.5;

                        cfg.Shape = DuctShape.Rectangular;
                        cfg.WidthMm = outW;
                        cfg.HeightMm = outH;
                        cfg.BopElevationMm = Math.Round(colCtrZ - outH * 0.5);
                        ActiveConfig = cfg.Clone();

                        // Preload toàn bộ Block DWG Hybrid TRƯỚC khi mở Transaction
                        string canvasBlk = null;
                        double canvasLen = dlg.CanvasLengthMm;
                        if (dlg.IncludeCanvas)
                        {
                            string cPath = DuctBlockLibraryService.EnsureFcuCanvasDwg(colW, colH, canvasLen, out canvasBlk);
                            DuctBlockLibraryService.EnsureBlockLoaded(db, cPath, canvasBlk);
                        }

                        string transBlk = null;
                        double transLen = dlg.TransitionLengthMm;
                        bool needReducer = (dlg.SupplyType == FcuSupplyConnType.SmoothReducer) && (Math.Abs(colW - outW) > 10.0 || Math.Abs(colH - outH) > 10.0);
                        bool needSupBox = (dlg.SupplyType == FcuSupplyConnType.SupplyBox);
                        double supBoxH = Math.Max(colH, outH);

                        if (needReducer)
                        {
                            string rPath = DuctBlockLibraryService.EnsureCustomReducerDwg(false, colW, outW, transLen, dlg.Alignment, out transBlk);
                            DuctBlockLibraryService.EnsureBlockLoaded(db, rPath, transBlk);
                        }
                        else if (needSupBox)
                        {
                            string spPath = DuctBlockLibraryService.EnsureFcuSupplyPlenumDwg(colW, colH, transLen, outW, outH, out transBlk, dlg.Alignment);
                            DuctBlockLibraryService.EnsureBlockLoaded(db, spPath, transBlk);
                        }

                        string plenumBlk = null;
                        bool insertPlenum = (dlg.ReturnMode != FcuReturnPlenumMode.None) && !HasExistingPlenumNear(db, fcuSnap.ReturnCollarPtWcs);
                        bool compactRet = (dlg.ReturnMode == FcuReturnPlenumMode.Compact250);
                        double plenumDepth = compactRet ? 250.0 : 300.0;
                        double faDia = compactRet ? 0.0 : 150.0;
                        double retWUse = Math.Max(colW, fcuSnap.ReturnCollarWMm);
                        double retHUse = Math.Max(colH, fcuSnap.ReturnCollarHMm);
                        if (insertPlenum)
                        {
                            string pPath = DuctBlockLibraryService.EnsureFcuReturnPlenumDwg(retWUse, retHUse, plenumDepth, faDia, out plenumBlk, compactRet);
                            DuctBlockLibraryService.EnsureBlockLoaded(db, pPath, plenumBlk);
                        }

                        using (DocumentLock dl = doc.LockDocument())
                        {
                            using (Transaction tr = db.TransactionManager.StartTransaction())
                            {
                                Point3d cursor = fcuSnap.PortPtWcs;
                                if (!string.IsNullOrEmpty(canvasBlk))
                                {
                                    InsertFcuCanvasFitting(tr, db, cursor, fcuSnap.OutDir, colW, colH, canvasLen, fcuEl, cfg, canvasBlk, spawnedIds);
                                    cursor = cursor + fcuSnap.OutDir * canvasLen;
                                }

                                if (needReducer && !string.IsNullOrEmpty(transBlk))
                                {
                                    DuctDesignConfig collarCfg = cfg.Clone();
                                    collarCfg.WidthMm = colW;
                                    collarCfg.HeightMm = colH;
                                    DuctDesignConfig targetRedCfg = cfg.Clone();
                                    targetRedCfg.Justification = dlg.Alignment;
                                    // BopMm của côn thu là cao độ đáy ĐẦU VÀO (khớp sát Canvas = fcuEl); 3D Studio tự cộng yShift = 0.5*(H1-H2) ra đúng đáy đầu ra (cfg.BopElevationMm)!
                                    targetRedCfg.BopElevationMm = fcuEl;
                                    cursor = InsertReducerFitting(tr, db, cursor, fcuSnap.OutDir, collarCfg, targetRedCfg, transLen, transBlk, spawnedIds);
                                }
                                else if (needSupBox && !string.IsNullOrEmpty(transBlk))
                                {
                                    InsertFcuSupplyPlenumFitting(tr, db, cursor, fcuSnap.OutDir,
                                        colW, supBoxH, transLen, outW, outH,
                                        colCtrZ - supBoxH * 0.5, transBlk, spawnedIds);
                                    double latShift = 0.0;
                                    if (dlg.Alignment == DuctJustification.Left) latShift = 0.5 * (colW - outW);
                                    else if (dlg.Alignment == DuctJustification.Right) latShift = -0.5 * (colW - outW);
                                    Vector3d nLeft = new Vector3d(-fcuSnap.OutDir.Y, fcuSnap.OutDir.X, 0.0);
                                    cursor = cursor + fcuSnap.OutDir * transLen + nLeft * latShift;
                                }

                                if (insertPlenum && !string.IsNullOrEmpty(plenumBlk))
                                {
                                    InsertFcuPlenumFitting(tr, db, fcuSnap.ReturnCollarPtWcs, fcuSnap.ReturnOutDir,
                                        retWUse, retHUse, plenumDepth, faDia, Math.Round(colCtrZ - retHUse * 0.5), plenumBlk, spawnedIds);
                                }

                                tr.Commit();
                                nextStartPt = cursor;
                            }
                        }

                        if (spawnedIds.Count > 0)
                        {
                            fcuAutoInitIds = spawnedIds;
                            history.Add(new PlacedSegmentRecord
                            {
                                StartPt = fcuSnap.PortPtWcs,
                                EndPt = nextStartPt,
                                Dir = fcuSnap.OutDir,
                                ConfigSnapshot = cfg.Clone(),
                                ElbowIds = spawnedIds,
                                StraightIds = new List<ObjectId>()
                            });
                        }
                        currentPt = nextStartPt;
                        prevDir = fcuSnap.OutDir;
                        string modeTxt = needReducer ? string.Format("Côn {0:0}mm", transLen)
                                       : (needSupBox ? string.Format("Box cấp {0:0}mm", transLen) : "Đi thẳng");
                        ed.WriteMessage(string.Format(
                            "\n[VOG-FCU] Kết nối {0} ({1:0}x{2:0}) -> {3}{4} -> {5} | BOP: +{6:0}mm.",
                            fcuSnap.BlockName, colW, colH,
                            !string.IsNullOrEmpty(canvasBlk) ? string.Format("Canvas {0:0}mm + ", canvasLen) : "",
                            modeTxt, cfg.GetSizeText(), cfg.BopElevationMm));
                    }
                    else
                    {
                        // Mặt Hồi (+Y) trực tiếp của FCU: nếu bật Plenum & chưa có -> tự gắn Plenum rồi kéo RAD từ cổ sau Plenum!
                        bool insertPlenum = cfg.AutoInsertFcuPlenum && !HasExistingPlenumNear(db, fcuSnap.ReturnCollarPtWcs);
                        double plenumDepth = 300.0;
                        double faDia = 150.0;
                        if (insertPlenum)
                        {
                            string plenumBlk;
                            string pPath = DuctBlockLibraryService.EnsureFcuReturnPlenumDwg(fcuSnap.ReturnCollarWMm, fcuSnap.ReturnCollarHMm, plenumDepth, faDia, out plenumBlk);
                            DuctBlockLibraryService.EnsureBlockLoaded(db, pPath, plenumBlk);
                            using (DocumentLock dl = doc.LockDocument())
                            {
                                using (Transaction tr = db.TransactionManager.StartTransaction())
                                {
                                    InsertFcuPlenumFitting(tr, db, fcuSnap.ReturnCollarPtWcs, fcuSnap.ReturnOutDir,
                                        fcuSnap.ReturnCollarWMm, fcuSnap.ReturnCollarHMm, plenumDepth, faDia,
                                        fcuSnap.ReturnBopMm, plenumBlk, spawnedIds);
                                    tr.Commit();
                                }
                            }
                            nextStartPt = fcuSnap.ReturnCollarPtWcs + fcuSnap.ReturnOutDir * (plenumDepth + 60.0);
                            fcuAutoInitIds = spawnedIds;
                            history.Add(new PlacedSegmentRecord
                            {
                                StartPt = fcuSnap.ReturnCollarPtWcs,
                                EndPt = nextStartPt,
                                Dir = fcuSnap.ReturnOutDir,
                                ConfigSnapshot = cfg.Clone(),
                                ElbowIds = spawnedIds,
                                StraightIds = new List<ObjectId>()
                            });
                        }
                        currentPt = nextStartPt;
                        prevDir = fcuSnap.OutDir;
                        ed.WriteMessage(string.Format(
                            "\n[VOG-FCU] Đã bắt cổ HỒI {0} -> Hệ RAD{1} | BOP đồng tâm: +{2:0}mm.",
                            fcuSnap.BlockName,
                            insertPlenum ? " + Plenum hồi 300mm" : "",
                            cfg.BopElevationMm));
                    }
                }
                else
                {
                    // Ưu tiên 2: Kiểm tra nếu điểm bắt đầu nằm trên/sát ống gió chính -> tự sinh Gót giày & khóa đồng tâm H!
                    vogStartSnap = TryFindNearbyMainDuct(db, currentPt);
                    if (vogStartSnap != null)
                    {
                        cfg.SystemType = vogStartSnap.SysType;
                        double mainClearH = vogStartSnap.IsMainRound ? vogStartSnap.MainW : vogStartSnap.MainH;
                        if (cfg.Shape == DuctShape.Round)
                        {
                            if (cfg.DiameterMm > mainClearH) cfg.DiameterMm = mainClearH;
                            cfg.BopElevationMm = vogStartSnap.BopMm + 0.5 * (mainClearH - cfg.DiameterMm);
                        }
                        else
                        {
                            if (cfg.HeightMm > mainClearH) cfg.HeightMm = mainClearH;
                            cfg.BopElevationMm = vogStartSnap.BopMm + 0.5 * (mainClearH - cfg.HeightMm);
                        }
                        ed.WriteMessage(string.Format("\n[VOG] Đã bắt ống chính {0} {1:0}x{2:0} -> Tự sinh Gót giày 45° (BOP +{3:0}mm đồng tâm H).",
                            SmacnaStandards.GetSystemDuctPrefix(cfg.SystemType), vogStartSnap.MainW, vogStartSnap.MainH, cfg.BopElevationMm));
                    }
                }
            }

            DuctDesignConfig prevCfg = cfg.Clone();
            bool hasPendingRiserExit = false;
            ObjectId pendingRiserShaftId = ObjectId.Null;
            double pendingRiserSgnZ = 1.0;
            double pendingRiserEl1 = 0.0;
            double pendingRiserZStart = 0.0;

            while (true)
            {
                DuctLiveJig jig = new DuctLiveJig(currentPt, cfg);
                PromptResult pr = ed.Drag(jig);

                if (pr.Status == PromptStatus.Keyword)
                {
                    string kw = pr.StringResult.ToUpperInvariant();
                    if (kw == "U")
                    {
                        if (history.Count > 0)
                        {
                            PlacedSegmentRecord last = history[history.Count - 1];
                            history.RemoveAt(history.Count - 1);
                            EraseIds(doc, db, last.StraightIds);
                            EraseIds(doc, db, last.ElbowIds);
                            currentPt = last.StartPt;
                            prevDir = history.Count > 0 ? (Vector3d?)history[history.Count - 1].Dir : null;
                            prevCfg = history.Count > 0 ? history[history.Count - 1].ConfigSnapshot.Clone() : cfg.Clone();
                            ed.WriteMessage("\n[VOG] Đã hoàn tác đoạn ống gió vừa vẽ.");
                        }
                        else
                        {
                            ed.WriteMessage("\n[VOG] Không còn đoạn nào để hoàn tác.");
                        }
                        continue;
                    }
                    if (kw == "A")
                    {
                        MepAngleSnapHelper.CycleMode(ed);
                        continue;
                    }
                    if (kw == "R")
                    {
                        double el1Mm = cfg.BopElevationMm;
                        double defEl2 = el1Mm + 3300.0;
                        PromptStringOptions elOpt = new PromptStringOptions(string.Format(
                            "\n[VOG TRỤC ĐỨNG] Nhập cao độ đích EL2 (VD: 6.5, +6.50m, 0.5 hoặc 6500 | Hiện tại +{0:0.##}m) <{1:0.##}m>: ",
                            el1Mm / 1000.0, defEl2 / 1000.0));
                        elOpt.AllowSpaces = false;
                        PromptResult elRes = ed.GetString(elOpt);
                        if (elRes.Status == PromptStatus.Cancel) continue;
                        double el2Mm = defEl2;
                        string rawEl = (elRes.Status == PromptStatus.OK && elRes.StringResult != null) ? elRes.StringResult.Trim() : "";
                        if (!string.IsNullOrEmpty(rawEl))
                        {
                            double parsedEl2;
                            if (!CadHelper.TryParseElevationMm(rawEl, out parsedEl2))
                            {
                                ed.WriteMessage(string.Format("\n  [Cảnh báo] Không đọc được cao độ '{0}'.", rawEl));
                                continue;
                            }
                            el2Mm = parsedEl2;
                        }
                        if (Math.Abs(el2Mm - el1Mm) < 50.0)
                        {
                            ed.WriteMessage("\n  [Cảnh báo] Cao độ đích EL2 trùng cao độ hiện tại (chênh < 50mm).");
                            continue;
                        }

                        Point3d nextRiserPt;
                        List<ObjectId> riserIds;
                        ObjectId riserShaftId;
                        double riserZStart;
                        Vector3d rDir = prevDir.HasValue ? prevDir.Value : Vector3d.XAxis;
                        if (InsertDuctVerticalRiserRun(doc, db, currentPt, rDir, cfg, el1Mm, el2Mm, prevDir.HasValue, false, out nextRiserPt, out riserIds, out riserShaftId, out riserZStart))
                        {
                            history.Add(new PlacedSegmentRecord
                            {
                                StartPt = currentPt,
                                EndPt = nextRiserPt,
                                Dir = rDir,
                                ConfigSnapshot = cfg.Clone(),
                                ElbowIds = riserIds,
                                StraightIds = new List<ObjectId>()
                            });
                            cfg.BopElevationMm = el2Mm;
                            ActiveConfig = cfg.Clone();
                            currentPt = nextRiserPt;
                            prevCfg = cfg.Clone();
                            prevDir = null;
                            hasPendingRiserExit = !riserShaftId.IsNull;
                            pendingRiserShaftId = riserShaftId;
                            pendingRiserSgnZ = (el2Mm >= el1Mm) ? 1.0 : -1.0;
                            pendingRiserEl1 = el1Mm;
                            pendingRiserZStart = riserZStart;
                            ed.WriteMessage(string.Format(
                                "\n[VOG TRỤC ĐỨNG] Đã chèn {0} {1} {2} (EL +{3:0.##}m -> +{4:0.##}m | H={5:0}mm). Kéo tiếp ở EL mới (tự chèn Co đứng đầu ra) hoặc ENTER/ESC xong!\n",
                                el2Mm > el1Mm ? "Co LÊN + Trục đứng" : "Co XUỐNG + Trục đứng",
                                SmacnaStandards.GetSystemCode(cfg.SystemType),
                                cfg.GetSizeText(),
                                el1Mm / 1000.0, el2Mm / 1000.0, Math.Abs(el2Mm - el1Mm)));
                        }
                        continue;
                    }
                    if (kw == "X")
                    {
                        // Kết thúc và gắn Nắp bịt End Cap ở đầu cuối
                        if (prevDir.HasValue)
                        {
                            using (DocumentLock dl = doc.LockDocument())
                            {
                                using (Transaction tr = db.TransactionManager.StartTransaction())
                                {
                                    List<ObjectId> capIds = new List<ObjectId>();
                                    InsertEndCap(tr, db, currentPt, prevDir.Value, cfg, capIds);
                                    tr.Commit();
                                }
                            }
                            ed.WriteMessage("\n[VOG] Đã gắn Nắp bịt (End Cap) cuối tuyến.");
                        }
                        break;
                    }

                    DuctDesignConfig beforeChange = cfg.Clone();
                    HandleConfigKeyword(ed, cfg, kw);
                    ActiveConfig = cfg.Clone();

                    // Nếu vừa đổi kích thước hoặc hình dạng khi đang đi tuyến -> Tự động chèn Côn thu SMACNA!
                    bool sizeChanged = (beforeChange.Shape != cfg.Shape)
                        || Math.Abs(beforeChange.ActivePlanWidthMm - cfg.ActivePlanWidthMm) > 1.0
                        || Math.Abs(beforeChange.HeightMm - cfg.HeightMm) > 1.0;

                    if (sizeChanged && prevDir.HasValue)
                    {
                        double transLen = SmacnaStandards.GetMinTransitionLengthMm(
                            beforeChange.ActivePlanWidthMm, beforeChange.Shape == DuctShape.Round ? beforeChange.DiameterMm : beforeChange.HeightMm,
                            cfg.ActivePlanWidthMm, cfg.Shape == DuctShape.Round ? cfg.DiameterMm : cfg.HeightMm);

                        // Preload DWG Côn thu đúng tỷ lệ TRƯỚC Transaction
                        string redBlockName;
                        string redPath = DuctBlockLibraryService.EnsureCustomReducerDwg(
                            beforeChange.Shape == DuctShape.Round && cfg.Shape == DuctShape.Round,
                            beforeChange.ActivePlanWidthMm,
                            cfg.ActivePlanWidthMm,
                            transLen,
                            cfg.Justification,
                            out redBlockName);
                        DuctBlockLibraryService.EnsureBlockLoaded(db, redPath, redBlockName);

                        using (DocumentLock dl = doc.LockDocument())
                        {
                            using (Transaction tr = db.TransactionManager.StartTransaction())
                            {
                                List<ObjectId> redIds = new List<ObjectId>();
                                Point3d nextStart = InsertReducerFitting(tr, db, currentPt, prevDir.Value, beforeChange, cfg, transLen, redBlockName, redIds);
                                tr.Commit();

                                history.Add(new PlacedSegmentRecord
                                {
                                    StartPt = currentPt,
                                    EndPt = nextStart,
                                    Dir = prevDir.Value,
                                    ConfigSnapshot = cfg.Clone(),
                                    ElbowIds = redIds,
                                    StraightIds = new List<ObjectId>()
                                });
                                currentPt = nextStart;
                                prevCfg = cfg.Clone();
                            }
                        }
                        ed.WriteMessage(string.Format("\n[VOG] Tự động chèn Côn thu SMACNA {0} -> {1} (L={2:0}mm).",
                            beforeChange.GetSizeText(), cfg.GetSizeText(), transLen));
                    }
                    continue;
                }

                if (pr.Status != PromptStatus.OK)
                {
                    // Nhấn ESC ngay sau khi bắt FCU mà chưa vẽ đoạn ống nào -> hủy sạch cụm Canvas + Côn + Plenum vừa sinh!
                    if (pr.Status == PromptStatus.Cancel && !hasPlacedAnyMainDuct && fcuAutoInitIds != null && fcuAutoInitIds.Count > 0)
                    {
                        EraseIds(doc, db, fcuAutoInitIds);
                        ed.WriteMessage("\n[VOG-FCU] Đã hủy sạch cụm kết nối FCU (Canvas / Côn / Plenum).");
                    }
                    break;
                }

                Point3d targetPt = jig.CurrentEndPointWcs;
                Vector3d rawVec = targetPt - currentPt;
                double dist = rawVec.Length;
                if (dist < 50.0) continue;
                hasPlacedAnyMainDuct = true;

                Vector3d newDir = rawVec.GetNormal();
                double planW = cfg.ActivePlanWidthMm;

                // Tính điểm tim thực tế theo Canh lề (Center / Left / Right)
                Point3d segStart = currentPt;
                Point3d segEnd = targetPt;
                List<ObjectId> elbowIds = new List<ObjectId>();
                List<ObjectId> straightIds = new List<ObjectId>();

                // Nếu đoạn đầu tiên xuất phát từ thành ống chính -> tự động chèn Gót giày đúng loại ống trước khi nối ống thẳng!
                Duct3DBlockSpec startShoeSpec = null;
                Point3d startShoePt = Point3d.Origin;
                double startShoeRot = 0.0;
                double startShoeSign = 1.0;
                if (vogStartSnap != null && history.Count == 0)
                {
                    Vector3d uMain = vogStartSnap.MainDir;
                    Vector3d uLeft = new Vector3d(-uMain.Y, uMain.X, 0.0);
                    double sideDot = (targetPt - vogStartSnap.OnAxisPt).DotProduct(uLeft);
                    startShoeSign = sideDot >= 0.0 ? 1.0 : -1.0;
                    Vector3d bNorm = uLeft * startShoeSign;
                    startShoePt = vogStartSnap.OnAxisPt + bNorm * (vogStartSnap.MainW * 0.5);
                    startShoeRot = vogStartSnap.MainRot;

                    double bH = cfg.Shape == DuctShape.Round ? cfg.DiameterMm : cfg.HeightMm;
                    startShoeSpec = ResolveMatchingShoeTapSpec(vogStartSnap.IsMainRound, cfg.Shape == DuctShape.Round, vogStartSnap.MainW, planW, bH);
                    double neckL = startShoeSpec != null ? startShoeSpec.L : (0.7 * planW);
                    if (startShoeSpec != null)
                    {
                        string spPath = Duct3DBlockLibraryService.EnsureSingleSpecDwg(startShoeSpec);
                        DuctBlockLibraryService.EnsureBlockLoaded(db, spPath, startShoeSpec.BlockName);
                    }
                    segStart = startShoePt + bNorm * neckL;
                    vogStartSnap = null;
                }

                // Nếu vừa đi trục đứng [R] và giờ kéo tiếp ống ngang ở EL2 -> tự chèn Co đứng 90° đầu ra (VERT_ELBOW90 dùng BlkVertNode sạch 2D) + bắt khít 0.00mm mép ô chữ X!
                bool insertExitVertElbow = false;
                double exitVertSb = 0.0;
                if (hasPendingRiserExit)
                {
                    bool isRndEx = (cfg.Shape == DuctShape.Round);
                    double pHEx = Math.Max(80.0, isRndEx ? cfg.DiameterMm : cfg.HeightMm);
                    double rInEx = Math.Max(60.0, pHEx * 0.25);
                    double rMidEx = rInEx + pHEx * 0.5;
                    double totDzEx = Math.Abs(cfg.BopElevationMm - pendingRiserEl1);
                    exitVertSb = Math.Min(rMidEx, totDzEx * 0.45);
                    double halfBox2D = pHEx * 0.5;
                    if (dist > halfBox2D + 20.0)
                    {
                        insertExitVertElbow = true;
                        segStart = currentPt + newDir * halfBox2D;
                        DuctBlockLibraryService.EnsureBlockLoaded(db, DuctBlockLibraryService.GetDuctDwgPath(DuctBlockLibraryService.BlkVertNode), DuctBlockLibraryService.BlkVertNode);
                    }
                    hasPendingRiserExit = false;
                }

                // Preload Block Co vuông hướng dòng đúng cỡ W TRƯỚC Transaction (chống eWrongDatabase)
                if (cfg.Shape == DuctShape.Rectangular && cfg.ElbowStyle == DuctElbowStyle.SquareVanes)
                {
                    string sqBlk;
                    string sqPath = DuctBlockLibraryService.EnsureSquareElbow90Dwg(planW, 100.0, out sqBlk);
                    DuctBlockLibraryService.EnsureBlockLoaded(db, sqPath, sqBlk);
                }

                using (DocumentLock dl = doc.LockDocument())
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        if (insertExitVertElbow)
                        {
                            BlockTable btEx = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord msEx = (BlockTableRecord)tr.GetObject(btEx[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                            bool isRndEx = (cfg.Shape == DuctShape.Round);
                            double pHEx = Math.Max(80.0, isRndEx ? cfg.DiameterMm : cfg.HeightMm);
                            double rInEx = Math.Max(100.0, pHEx * 0.35);
                            double rMidEx = rInEx + pHEx * 0.5;
                            string sysLayerEx = SmacnaStandards.GetSystemLayerName(cfg.SystemType);
                            string sysCodeEx = SmacnaStandards.GetSystemCode(cfg.SystemType);
                            double gaugeEx = SmacnaStandards.GetSheetThicknessMm(Math.Max(planW, pHEx));

                            // 1. Cắt ngắn thân trục đứng (RISER) đúng tới cổng P1 của Co đứng đầu ra EL2 = (EL2 + H/2) - sgnZ * vSb
                            if (pendingRiserShaftId.IsValid && !pendingRiserShaftId.IsErased)
                            {
                                BlockReference brShaft = tr.GetObject(pendingRiserShaftId, OpenMode.ForWrite, false) as BlockReference;
                                if (brShaft != null)
                                {
                                    DuctMetadata oldRMeta = DuctMetadata.ReadFromEntity(brShaft);
                                    if (oldRMeta != null)
                                    {
                                        double zPort2 = (cfg.BopElevationMm + pHEx * 0.5) - pendingRiserSgnZ * exitVertSb;
                                        double newShaftLen = Math.Abs(zPort2 - pendingRiserZStart);
                                        if (newShaftLen >= 10.0)
                                        {
                                            oldRMeta.BopMm = Math.Min(pendingRiserZStart, zPort2);
                                            oldRMeta.LengthMm = newShaftLen;
                                            double newArea = isRndEx
                                                ? (Math.PI * (planW / 1000.0) * (newShaftLen / 1000.0))
                                                : SmacnaStandards.CalcRectAreaM2(planW, pHEx, newShaftLen);
                                            oldRMeta.AreaM2 = newArea;
                                            oldRMeta.InsulAreaM2 = cfg.HasInsulation ? newArea : 0.0;
                                            DuctMetadata.AttachToEntity(tr, db, brShaft, oldRMeta);
                                        }
                                        else
                                        {
                                            brShaft.Erase(true);
                                        }
                                    }
                                }
                            }

                            // 2. Chèn nút dữ liệu Co đứng 90° đầu ra (BlkVertNode sạch nét trên 2D, dựng đủ Co đứng 90° trên BIM 3D)
                            string vNodeBlk2 = btEx.Has(DuctBlockLibraryService.BlkVertNode)
                                ? DuctBlockLibraryService.BlkVertNode
                                : DuctBlockLibraryService.BlkRiserShaft;
                            if (btEx.Has(vNodeBlk2))
                            {
                                BlockReference brV2 = new BlockReference(currentPt, btEx[vNodeBlk2]);
                                brV2.Rotation = Math.Atan2(newDir.Y, newDir.X);
                                brV2.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                                brV2.Layer = sysLayerEx;
                                msEx.AppendEntity(brV2);
                                tr.AddNewlyCreatedDBObject(brV2, true);
                                elbowIds.Add(brV2.ObjectId);

                                double arcLen2 = Math.PI * 0.5 * rMidEx;
                                double area2 = isRndEx
                                    ? (Math.PI * (planW / 1000.0) * (arcLen2 / 1000.0))
                                    : SmacnaStandards.CalcRectAreaM2(planW, pHEx, arcLen2);
                                DuctMetadata v2Meta = new DuctMetadata
                                {
                                    PartType = "VERT_ELBOW90",
                                    SystemCode = sysCodeEx,
                                    Shape = isRndEx ? "ROUND" : "RECT",
                                    W1 = planW,
                                    H1 = pHEx,
                                    W2 = planW,
                                    H2 = pHEx,
                                    LengthMm = exitVertSb,
                                    AngleDeg = 90.0,
                                    Flange = cfg.FlangeType.ToString(),
                                    BopMm = cfg.BopElevationMm,
                                    AreaM2 = area2,
                                    InsulAreaM2 = cfg.HasInsulation ? area2 : 0.0,
                                    GaugeMm = gaugeEx
                                };
                                DuctMetadata.AttachToEntity(tr, db, brV2, v2Meta);
                                bool useSq2 = (cfg.ElbowStyle == DuctElbowStyle.SquareVanes);
                                string slopePayload2 = string.Format(CultureInfo.InvariantCulture,
                                    "0|0|{0:0.####}|{1:0.####}|{2:0.####}|0|{3:0.##}|{4}",
                                    pendingRiserSgnZ, newDir.X, newDir.Y, rInEx, useSq2 ? "SQ" : "RAD");
                                AttachSlopeZData(tr, db, brV2, slopePayload2);
                            }
                            pendingRiserShaftId = ObjectId.Null;
                        }

                        if (startShoeSpec != null)
                        {
                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            if (bt.Has(startShoeSpec.BlockName))
                            {
                                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                                BlockReference brShoe = new BlockReference(startShoePt, bt[startShoeSpec.BlockName]);
                                brShoe.Rotation = startShoeRot;
                                brShoe.ScaleFactors = new Scale3d(1.0, startShoeSign >= 0.0 ? 1.0 : -1.0, 1.0);
                                brShoe.Layer = SmacnaStandards.GetSystemLayerName(cfg.SystemType);
                                ObjectId shId = ms.AppendEntity(brShoe);
                                tr.AddNewlyCreatedDBObject(brShoe, true);
                                elbowIds.Add(shId);

                                double bH = cfg.Shape == DuctShape.Round ? cfg.DiameterMm : cfg.HeightMm;
                                DuctMetadata shMeta = new DuctMetadata
                                {
                                    PartType = startShoeSpec.Kind,
                                    SystemCode = SmacnaStandards.GetSystemCode(cfg.SystemType),
                                    Shape = cfg.Shape == DuctShape.Round ? "ROUND" : "RECT",
                                    W1 = planW,
                                    H1 = bH,
                                    LengthMm = startShoeSpec.L,
                                    AngleDeg = 45.0,
                                    Flange = cfg.FlangeType.ToString(),
                                    BopMm = cfg.BopElevationMm,
                                    AreaM2 = SmacnaStandards.CalcRectAreaM2(planW, bH, startShoeSpec.L),
                                    GaugeMm = SmacnaStandards.GetSheetThicknessMm(Math.Max(planW, bH))
                                };
                                DuctMetadata.AttachToEntity(tr, db, brShoe, shMeta);
                            }
                        }

                        // Nếu có đoạn trước đó và góc bẻ từ 25°..125° -> Chèn Co 90° hoặc Co 45° tự động
                        if (prevDir.HasValue && history.Count > 0)
                        {
                            double dot = Clamp(prevDir.Value.DotProduct(newDir), -1.0, 1.0);
                            double angleDeg = Math.Acos(dot) * 180.0 / Math.PI;
                            if (angleDeg >= 25.0 && angleDeg <= 125.0)
                            {
                                bool is45 = angleDeg < 67.5;
                                double setback = GetElbowSetbackMm(cfg, is45);
                                PlacedSegmentRecord prevRec = history[history.Count - 1];
                                double prevLen = (prevRec.EndPt - prevRec.StartPt).Length;

                                if (prevRec.StraightIds.Count > 0 && prevLen > setback + 80.0 && dist > setback + 80.0)
                                {
                                    // CHỈ xóa và vẽ lại đoạn thẳng (StraightIds), GIỮ NGUYÊN 100% Co ở đầu đoạn trước (ElbowIds)!
                                    EraseIdsInTransaction(tr, prevRec.StraightIds);
                                    prevRec.StraightIds.Clear();
                                    Point3d trimmedPrevEnd = currentPt - prevDir.Value * setback;
                                    InsertStraightDuctRun(tr, db, prevRec.StartPt, trimmedPrevEnd, prevRec.ConfigSnapshot, prevRec.StraightIds);
                                    prevRec.EndPt = trimmedPrevEnd;

                                    // Chèn Block Co 90° hoặc 45° vào elbowIds riêng biệt
                                    InsertElbowFitting(tr, db, currentPt, prevDir.Value, newDir, cfg, is45, elbowIds);

                                    // Đoạn mới bắt đầu từ mặt bích ra của Co
                                    segStart = currentPt + newDir * setback;
                                }
                            }
                        }

                        InsertStraightDuctRun(tr, db, segStart, segEnd, cfg, straightIds);
                        tr.Commit();
                    }
                }

                history.Add(new PlacedSegmentRecord
                {
                    StartPt = segStart,
                    EndPt = segEnd,
                    Dir = newDir,
                    ConfigSnapshot = cfg.Clone(),
                    ElbowIds = elbowIds,
                    StraightIds = straightIds
                });

                currentPt = segEnd;
                prevDir = newDir;
                prevCfg = cfg.Clone();
            }

            ed.WriteMessage(string.Format("\n[NTT VOG] Hoàn tất tuyến ống gió ({0} phân đoạn Block SMACNA).\n", history.Count));
        }

        #endregion

        #region 2. LỆNH VON - RẼ NHÁNH SIÊU TỐC 2-CLICK CHỌN HƯỚNG (TƯƠNG TỰ VOG)

        public static void ExecuteBranchTapFromMainDuct()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            DuctBlockLibraryService.EnsureDuctLayers(db);
            DuctBlockLibraryService.PreloadCoreDuctBlocks(db);
            if (ActiveConfig != null && ActiveConfig.Shape == DuctShape.Rectangular && ActiveConfig.ElbowStyle == DuctElbowStyle.SquareVanes)
            {
                string sqBlkVopl;
                string sqPathVopl = DuctBlockLibraryService.EnsureSquareElbow90Dwg(ActiveConfig.ActivePlanWidthMm, 100.0, out sqBlkVopl);
                DuctBlockLibraryService.EnsureBlockLoaded(db, sqPathVopl, sqBlkVopl);
            }

            // Click 1: Pick trực tiếp vị trí cần rẽ trên ống chính (mặc định Gót giày 45° theo loại ống)
            bool isRadiusTee = false;
            DuctBranchStyle branchStyle = DuctBranchStyle.ShoeTap45;
            double? customBranchW = null;

            PromptEntityOptions peo = new PromptEntityOptions("\n[NTT VON] Click vị trí rẽ nhánh trên ống gió chính [W-Rộng nhánh/K-Kiểu rẽ]: ");
            peo.SetRejectMessage("\nVui lòng click trực tiếp lên Block ống gió chính.");
            peo.AddAllowedClass(typeof(BlockReference), true);
            peo.Keywords.Add("W", "W", "W-Rộng nhánh");
            peo.Keywords.Add("K", "K", "K-Kiểu rẽ");

            PromptEntityResult per = null;
            while (true)
            {
                per = ed.GetEntity(peo);
                if (per.Status == PromptStatus.Keyword)
                {
                    string kw = per.StringResult.ToUpperInvariant();
                    if (kw == "W")
                    {
                        PromptDoubleOptions pdoW = new PromptDoubleOptions(string.Format("\nNhập bề rộng cổ nhánh W (mm) <{0:0}>: ", ActiveConfig.WidthMm));
                        pdoW.DefaultValue = ActiveConfig.WidthMm;
                        pdoW.AllowNegative = false;
                        pdoW.AllowZero = false;
                        PromptDoubleResult pdrW = ed.GetDouble(pdoW);
                        if (pdrW.Status == PromptStatus.OK) customBranchW = pdrW.Value;
                    }
                    else if (kw == "K")
                    {
                        PromptKeywordOptions pkoK = new PromptKeywordOptions("\nKiểu rẽ nhánh [R-Tê bo cong/G-Gót giày ShoeTap/T-Tê 90/Y-Chạc Y45] <R>: ");
                        pkoK.Keywords.Add("R", "R", "R-Tê bo cong");
                        pkoK.Keywords.Add("G", "G", "G-Gót giày ShoeTap");
                        pkoK.Keywords.Add("T", "T", "T-Tê 90");
                        pkoK.Keywords.Add("Y", "Y", "Y-Chạc Y45");
                        pkoK.Keywords.Default = "R";
                        PromptResult prK = ed.GetKeywords(pkoK);
                        if (prK.Status == PromptStatus.OK)
                        {
                            string sc = prK.StringResult.ToUpperInvariant();
                            isRadiusTee = (sc == "R");
                            branchStyle = sc == "T" ? DuctBranchStyle.Tee90 : (sc == "Y" ? DuctBranchStyle.Wye45 : DuctBranchStyle.ShoeTap45);
                        }
                    }
                    continue;
                }
                if (per.Status != PromptStatus.OK) return;
                break;
            }

            Point3d tapPt = per.PickedPoint.TransformBy(ed.CurrentUserCoordinateSystem);
            Point3d mainOrigin;
            double mainRot;
            double mainW = 500.0;
            double mainH = 250.0;
            bool isMainRound = false;
            DuctSystemType sysType = ActiveConfig.SystemType;
            double bopMm = ActiveConfig.BopElevationMm;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockReference br = tr.GetObject(per.ObjectId, OpenMode.ForRead) as BlockReference;
                if (br == null) return;
                mainOrigin = br.Position;
                mainRot = br.Rotation;
                DuctMetadata meta = DuctMetadata.ReadFromEntity(br);
                if (meta != null)
                {
                    mainW = meta.W1 > 0 ? meta.W1 : mainW;
                    mainH = meta.H1 > 0 ? meta.H1 : mainH;
                    isMainRound = string.Equals(meta.Shape, "ROUND", StringComparison.OrdinalIgnoreCase);
                    bopMm = meta.BopMm > 0 ? meta.BopMm : bopMm;
                    DuctSystemType parsed;
                    if (Enum.TryParse<DuctSystemType>(meta.SystemCode, true, out parsed)) sysType = parsed;
                }
                else
                {
                    mainW = Math.Max(100.0, Math.Abs(br.ScaleFactors.Y) * 1000.0);
                }
                tr.Commit();
            }

            bool isBranchRound = ActiveConfig.Shape == DuctShape.Round;
            double branchW = customBranchW.HasValue ? customBranchW.Value : Math.Min(mainW, ActiveConfig.ActivePlanWidthMm);
            double mainClearH = isMainRound ? mainW : mainH;
            double branchH;
            if (isBranchRound)
            {
                if (branchW > mainClearH)
                {
                    ed.WriteMessage(string.Format("\n[NTT VON] Khóa đường kính nhánh Ø{0:0} -> Ø{1:0} (không vượt quá H ống chính = {1:0}mm).", branchW, mainClearH));
                    branchW = mainClearH;
                }
                branchH = branchW;
            }
            else
            {
                branchH = Math.Min(ActiveConfig.HeightMm, mainClearH);
                if (ActiveConfig.HeightMm > mainClearH)
                {
                    ed.WriteMessage(string.Format("\n[NTT VON] Khóa chiều cao nhánh H={0:0} -> H={1:0}mm (không vượt quá H ống chính).", ActiveConfig.HeightMm, mainClearH));
                }
            }
            // Căn tâm nhánh trùng tuyệt đối với tâm H của ống chính: BOP_nhánh = BOP_chính + (H_chính - H_nhánh) / 2
            double branchBopMm = bopMm + 0.5 * (mainClearH - branchH);

            // Click 2: Chọn hướng rẽ (hỗ trợ phím tắt [W] đổi rộng nhánh ngay lúc kéo chọn hướng)
            PromptPointOptions ppoSide = new PromptPointOptions(
                string.Format("\n[NTT VON {0:0}x{1:0}] Chọn hướng rẽ nhánh (trái hoặc phải ống chính) [W-Đổi rộng]: ", branchW, mainH));
            ppoSide.UseBasePoint = true;
            ppoSide.BasePoint = per.PickedPoint;
            ppoSide.Keywords.Add("W", "W", "W-Đổi rộng");

            Point3d sidePt;
            while (true)
            {
                PromptPointResult pprSide = ed.GetPoint(ppoSide);
                if (pprSide.Status == PromptStatus.Keyword)
                {
                    PromptDoubleOptions pdoW = new PromptDoubleOptions(string.Format("\nNhập bề rộng cổ nhánh W (mm) <{0:0}>: ", branchW));
                    pdoW.DefaultValue = branchW;
                    pdoW.AllowNegative = false;
                    pdoW.AllowZero = false;
                    PromptDoubleResult pdrW = ed.GetDouble(pdoW);
                    if (pdrW.Status == PromptStatus.OK) branchW = pdrW.Value;
                    continue;
                }
                if (pprSide.Status != PromptStatus.OK) return;
                sidePt = pprSide.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                break;
            }

            Vector3d uMain = new Vector3d(Math.Cos(mainRot), Math.Sin(mainRot), 0.0);
            Vector3d uNormalLeft = new Vector3d(-uMain.Y, uMain.X, 0.0);

            double projS = (tapPt - mainOrigin).DotProduct(uMain);
            Point3d onAxis = mainOrigin + uMain * projS;

            double sideDot = (sidePt - onAxis).DotProduct(uNormalLeft);
            double sign = sideDot >= 0.0 ? 1.0 : -1.0;
            Vector3d branchNormal = uNormalLeft * sign;
            Point3d edgePt = onAxis + branchNormal * (mainW * 0.5);

            // Tự động chọn đúng Block Gót giày theo cặp (Ống chính -> Ống nhánh): loại nào gót đó!
            Duct3DBlockSpec autoShoeSpec = null;
            string blkName;
            double neckLen;
            if (!isRadiusTee && branchStyle == DuctBranchStyle.ShoeTap45)
            {
                autoShoeSpec = ResolveMatchingShoeTapSpec(isMainRound, isBranchRound, mainW, branchW, mainH);
                if (autoShoeSpec != null)
                {
                    string spPath = Duct3DBlockLibraryService.EnsureSingleSpecDwg(autoShoeSpec);
                    DuctBlockLibraryService.EnsureBlockLoaded(db, spPath, autoShoeSpec.BlockName);
                    blkName = autoShoeSpec.BlockName;
                    neckLen = autoShoeSpec.L;
                }
                else
                {
                    blkName = DuctBlockLibraryService.BlkRectShoeTap;
                    neckLen = 0.7 * branchW;
                }
            }
            else
            {
                blkName = isRadiusTee
                    ? DuctBlockLibraryService.BlkRectRadiusTee
                    : (branchStyle == DuctBranchStyle.Tee90 ? DuctBlockLibraryService.BlkRectTee90 : DuctBlockLibraryService.BlkRectWye45);
                neckLen = isRadiusTee ? (0.7 * branchW) : (branchStyle == DuctBranchStyle.Tee90 ? (0.6 * branchW) : (0.7 * branchW));
            }

            Point3d branchOutletPt = (!isRadiusTee && branchStyle == DuctBranchStyle.Wye45)
                ? (edgePt + (uMain + branchNormal).GetNormal() * (branchW * 1.0))
                : (edgePt + branchNormal * neckLen);
            Vector3d branchOutDir = (!isRadiusTee && branchStyle == DuctBranchStyle.Wye45)
                ? (uMain + branchNormal).GetNormal()
                : branchNormal;

            using (DocumentLock dl = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    if (!bt.Has(blkName)) return;
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    BlockReference br = new BlockReference(edgePt, bt[blkName]);
                    if (autoShoeSpec != null)
                    {
                        // Block 3D kích thước thực (1:1) -> chỉ lật chiều nếu rẽ phía -Y
                        br.Rotation = mainRot;
                        br.ScaleFactors = new Scale3d(1.0, sign >= 0.0 ? 1.0 : -1.0, 1.0);
                    }
                    else if (isRadiusTee || branchStyle == DuctBranchStyle.Tee90)
                    {
                        br.Rotation = sign >= 0.0 ? mainRot : (mainRot + Math.PI);
                        br.ScaleFactors = new Scale3d(branchW / 1000.0, branchW / 1000.0, 1.0);
                    }
                    else
                    {
                        br.Rotation = mainRot;
                        br.ScaleFactors = new Scale3d(branchW / 1000.0, sign * (branchW / 1000.0), 1.0);
                    }
                    br.Layer = SmacnaStandards.GetSystemLayerName(sysType);
                    ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);

                    DuctMetadata meta = new DuctMetadata
                    {
                        PartType = autoShoeSpec != null ? autoShoeSpec.Kind : (isRadiusTee ? "RADTEE" : (branchStyle == DuctBranchStyle.Tee90 ? "TEE" : (branchStyle == DuctBranchStyle.Wye45 ? "WYE" : "SHOETAP"))),
                        SystemCode = SmacnaStandards.GetSystemCode(sysType),
                        Shape = isBranchRound ? "ROUND" : "RECT",
                        W1 = branchW,
                        H1 = branchH,
                        W2 = mainW,
                        H2 = mainClearH,
                        LengthMm = neckLen,
                        AngleDeg = branchStyle == DuctBranchStyle.Tee90 ? 90.0 : 45.0,
                        Flange = SmacnaStandards.GetRecommendedFlange(Math.Max(branchW, branchH), isBranchRound ? DuctShape.Round : DuctShape.Rectangular).ToString(),
                        BopMm = branchBopMm,
                        InsulMm = ActiveConfig.HasInsulation ? ActiveConfig.InsulationThicknessMm : 0.0,
                        AreaM2 = SmacnaStandards.CalcRectAreaM2(branchW, branchH, neckLen * 1.35),
                        InsulAreaM2 = ActiveConfig.HasInsulation ? SmacnaStandards.CalcRectInsulAreaM2(branchW, branchH, neckLen * 1.35, ActiveConfig.InsulationThicknessMm) : 0.0,
                        GaugeMm = SmacnaStandards.GetSheetThicknessMm(Math.Max(branchW, branchH))
                    };
                    DuctMetadata.AttachToEntity(tr, db, br, meta);
                    tr.Commit();
                }
            }

            ed.WriteMessage(string.Format("\n[NTT VON] Đã rẽ nhánh {0:0}x{1:0} (BOP +{2:0}mm, đồng tâm H ống chính) — Kéo tiếp tuyến nhánh (ESC để dừng)...\n", branchW, branchH, branchBopMm));

            DuctDesignConfig saved = ActiveConfig.Clone();
            ActiveConfig.SystemType = sysType;
            ActiveConfig.Shape = isBranchRound ? DuctShape.Round : DuctShape.Rectangular;
            ActiveConfig.WidthMm = branchW;
            ActiveConfig.HeightMm = branchH;
            ActiveConfig.DiameterMm = branchW;
            ActiveConfig.BopElevationMm = branchBopMm;
            try
            {
                ExecuteLiveDuctDrawing(branchOutletPt, branchOutDir);
            }
            finally
            {
                ActiveConfig = saved;
            }
        }

        #endregion

        #region 3. LỆNH VOPL - CHUYỂN POLYLINE ĐỊNH TUYẾN SANG BLOCK ỐNG GIÓ SMACNA

        public static void ExecuteConvertPolylineToDuctBlocks()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            DuctBlockLibraryService.EnsureDuctLayers(db);
            DuctBlockLibraryService.PreloadCoreDuctBlocks(db);
            if (ActiveConfig != null && ActiveConfig.Shape == DuctShape.Rectangular && ActiveConfig.ElbowStyle == DuctElbowStyle.SquareVanes)
            {
                string sqBlkVopl;
                string sqPathVopl = DuctBlockLibraryService.EnsureSquareElbow90Dwg(ActiveConfig.ActivePlanWidthMm, 100.0, out sqBlkVopl);
                DuctBlockLibraryService.EnsureBlockLoaded(db, sqPathVopl, sqBlkVopl);
            }

            TypedValue[] filter = new TypedValue[]
            {
                new TypedValue((int)DxfCode.Start, "LWPOLYLINE,LINE")
            };
            PromptSelectionOptions pso = new PromptSelectionOptions();
            pso.MessageForAdding = "\n[NTT VOPL] Chọn các đường PL / Line tim tuyến ống gió cần chuyển thành Block SMACNA: ";
            PromptSelectionResult psr = ed.GetSelection(pso, new SelectionFilter(filter));
            if (psr.Status != PromptStatus.OK) return;

            DuctDesignConfig cfg = ActiveConfig.Clone();
            double planW = cfg.ActivePlanWidthMm;
            int totalSegs = 0;
            int totalElbows = 0;

            using (DocumentLock dl = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    ObjectId[] selIds = psr.Value.GetObjectIds();
                    for (int s = 0; s < selIds.Length; s++)
                    {
                        Entity ent = tr.GetObject(selIds[s], OpenMode.ForRead) as Entity;
                        List<Point3d> pts = ExtractVertices(ent);
                        if (pts.Count < 2) continue;

                        List<ObjectId> created = new List<ObjectId>();
                        Point3d currStart = pts[0];

                        for (int i = 0; i < pts.Count - 1; i++)
                        {
                            Point3d pA = pts[i];
                            Point3d pB = pts[i + 1];
                            Vector3d vCurr = pB - pA;
                            if (vCurr.Length < 40.0) continue;
                            Vector3d uCurr = vCurr.GetNormal();

                            Point3d segEnd = pB;
                            bool hasNextElbow = false;
                            bool nextIs45 = false;
                            Vector3d uNext = new Vector3d(1, 0, 0);
                            double nextSetback = 0.0;

                            if (i < pts.Count - 2)
                            {
                                Vector3d vNext = pts[i + 2] - pB;
                                if (vNext.Length >= 40.0)
                                {
                                    uNext = vNext.GetNormal();
                                    double dot = Clamp(uCurr.DotProduct(uNext), -1.0, 1.0);
                                    double angDeg = Math.Acos(dot) * 180.0 / Math.PI;
                                    if (angDeg >= 30.0 && angDeg <= 120.0)
                                    {
                                        nextIs45 = angDeg < 67.5;
                                        nextSetback = GetElbowSetbackMm(cfg, nextIs45);
                                        if ((pB - currStart).Length > nextSetback + 50.0 && vNext.Length > nextSetback + 50.0)
                                        {
                                            hasNextElbow = true;
                                            segEnd = pB - uCurr * nextSetback;
                                        }
                                    }
                                }
                            }

                            InsertStraightDuctRun(tr, db, currStart, segEnd, cfg, created);
                            totalSegs++;

                            if (hasNextElbow)
                            {
                                InsertElbowFitting(tr, db, pB, uCurr, uNext, cfg, nextIs45, created);
                                totalElbows++;
                                currStart = pB + uNext * nextSetback;
                            }
                            else
                            {
                                currStart = pB;
                            }
                        }
                    }

                    tr.Commit();
                }
            }

            ed.WriteMessage(string.Format(
                "\n[NTT VOPL] Đã chuyển đổi thành công {0} đoạn ống thẳng + {1} Co phụ kiện Block SMACNA ({2} {3}).\n",
                totalSegs, totalElbows, SmacnaStandards.GetSystemCode(cfg.SystemType), cfg.GetSizeText()));
        }

        #endregion

        #region 4. LỆNH VPK - CHÈN NHANH PHỤ KIỆN & VAN GIÓ TRÊN TUYẾN

        public static void ExecuteInsertDuctAccessory()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            DuctBlockLibraryService.EnsureDuctLayers(db);
            DuctBlockLibraryService.PreloadCoreDuctBlocks(db);
            if (ActiveConfig != null && ActiveConfig.Shape == DuctShape.Rectangular && ActiveConfig.ElbowStyle == DuctElbowStyle.SquareVanes)
            {
                string sqBlkVopl;
                string sqPathVopl = DuctBlockLibraryService.EnsureSquareElbow90Dwg(ActiveConfig.ActivePlanWidthMm, 100.0, out sqBlkVopl);
                DuctBlockLibraryService.EnsureBlockLoaded(db, sqPathVopl, sqBlkVopl);
            }

            PromptKeywordOptions pko = new PromptKeywordOptions(
                "\n[NTT VPK] Chọn phụ kiện/van [1-VCD Vuông/2-VCD Tròn/3-FD Chặn lửa/4-MFD Motor/5-RND 1 chiều/6-Cổ bạt mềm/7-Vuông sang Tròn/8-Co Z/9-Nắp bịt/10-Trục đứng Riser/11-Miệng gió khe Slot/12-Chạc ba 3 nhánh (VTE)] <1>: ");
            pko.Keywords.Add("1", "1", "1-VCD Vuông");
            pko.Keywords.Add("2", "2", "2-VCD Tròn");
            pko.Keywords.Add("3", "3", "3-FD Chặn lửa");
            pko.Keywords.Add("4", "4", "4-MFD Motor");
            pko.Keywords.Add("5", "5", "5-RND 1 chiều");
            pko.Keywords.Add("6", "6", "6-Cổ bạt mềm");
            pko.Keywords.Add("7", "7", "7-Vuông sang Tròn");
            pko.Keywords.Add("8", "8", "8-Co Z");
            pko.Keywords.Add("9", "9", "9-Nắp bịt");
            pko.Keywords.Add("10", "10", "10-Trục đứng Riser");
            pko.Keywords.Add("11", "11", "11-Miệng gió khe Slot");
            pko.Keywords.Add("12", "12", "12-Chạc ba 3 nhánh (VTE)");
            pko.Keywords.Default = "1";
            pko.AllowNone = true;

            PromptResult pr = ed.GetKeywords(pko);
            if (pr.Status == PromptStatus.Cancel) return;
            string choice = pr.Status == PromptStatus.OK ? pr.StringResult : "1";
            if (choice == "12")
            {
                DuctParametricTeeService.ExecuteParametricTeeCommand();
                return;
            }

            string dwgPath = null;
            string blockName = null;
            string partType = "DAMPER_VCD";
            bool isUnit1000 = false;

            switch (choice)
            {
                case "1":
                    dwgPath = DuctBlockLibraryService.ResolveAccessoryDwgPath("NTT_Van gio vuong VCD.dwg");
                    blockName = "NTT_Van gio vuong VCD";
                    partType = "DAMPER_VCD";
                    break;
                case "2":
                    dwgPath = DuctBlockLibraryService.ResolveAccessoryDwgPath("NTT_Van gio tron VCD.dwg");
                    blockName = "NTT_Van gio tron VCD";
                    partType = "DAMPER_VCD";
                    break;
                case "3":
                    dwgPath = DuctBlockLibraryService.ResolveAccessoryDwgPath("NTT_Van chan lua FD.dwg");
                    blockName = "NTT_Van chan lua FD";
                    partType = "DAMPER_FD";
                    break;
                case "4":
                    dwgPath = DuctBlockLibraryService.ResolveAccessoryDwgPath("NTT_Van chan lua dieu khien bang motor MFD.dwg");
                    blockName = "NTT_Van chan lua dieu khien bang motor MFD";
                    partType = "DAMPER_MFD";
                    break;
                case "5":
                    dwgPath = DuctBlockLibraryService.ResolveAccessoryDwgPath("NTT_Van gio mot chieu RND.dwg");
                    blockName = "NTT_Van gio mot chieu RND";
                    partType = "DAMPER_RND";
                    break;
                case "6":
                    dwgPath = DuctBlockLibraryService.ResolveAccessoryDwgPath(
                        ActiveConfig.Shape == DuctShape.Round ? "NTT_Khop noi mem tron.dwg" : "NTT_Khop noi mem vuong.dwg");
                    blockName = ActiveConfig.Shape == DuctShape.Round ? "NTT_Khop noi mem tron" : "NTT_Khop noi mem vuong";
                    partType = "CANVAS";
                    break;
                case "7":
                    dwgPath = DuctBlockLibraryService.GetDuctDwgPath(DuctBlockLibraryService.BlkRect2Round);
                    blockName = DuctBlockLibraryService.BlkRect2Round;
                    partType = "RECT2ROUND";
                    isUnit1000 = true;
                    break;
                case "8":
                    dwgPath = DuctBlockLibraryService.GetDuctDwgPath(DuctBlockLibraryService.BlkOffsetZ);
                    blockName = DuctBlockLibraryService.BlkOffsetZ;
                    partType = "OFFSET_Z";
                    isUnit1000 = true;
                    break;
                case "9":
                    dwgPath = DuctBlockLibraryService.GetDuctDwgPath(DuctBlockLibraryService.BlkEndCap);
                    blockName = DuctBlockLibraryService.BlkEndCap;
                    partType = "ENDCAP";
                    isUnit1000 = true;
                    break;
                case "10":
                    dwgPath = DuctBlockLibraryService.GetDuctDwgPath(DuctBlockLibraryService.BlkRiserShaft);
                    blockName = DuctBlockLibraryService.BlkRiserShaft;
                    partType = "RISER";
                    isUnit1000 = true;
                    break;
                case "11":
                    dwgPath = DuctBlockLibraryService.GetDuctDwgPath(DuctBlockLibraryService.BlkSlotDiffuser);
                    blockName = DuctBlockLibraryService.BlkSlotDiffuser;
                    partType = "DIFFUSER";
                    isUnit1000 = true;
                    break;
            }

            if (string.IsNullOrEmpty(dwgPath) || !File.Exists(dwgPath))
            {
                ed.WriteMessage(string.Format("\n[LỖI VPK] Không tìm thấy file Block thư viện: {0}\n", blockName));
                return;
            }

            ObjectId btrId = DuctBlockLibraryService.EnsureBlockLoaded(db, dwgPath, blockName);
            if (btrId.IsNull)
            {
                ed.WriteMessage("\n[LỖI VPK] Không thể nạp Block từ file DWG thư viện.\n");
                return;
            }

            PromptPointOptions ppo = new PromptPointOptions("\nChọn điểm chèn phụ kiện/van trên tuyến ống gió: ");
            PromptPointResult ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) return;
            Point3d insPt = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);

            PromptAngleOptions pao = new PromptAngleOptions("\nChọn hướng xoay phụ kiện <0>: ");
            pao.UseBasePoint = true;
            pao.BasePoint = ppr.Value;
            pao.DefaultValue = 0.0;
            pao.AllowNone = true;
            PromptDoubleResult par = ed.GetAngle(pao);
            if (par.Status == PromptStatus.Cancel) return;
            double rot = par.Status == PromptStatus.OK ? par.Value : 0.0;

            DuctDesignConfig cfg = ActiveConfig.Clone();
            double planW = cfg.ActivePlanWidthMm;

            using (DocumentLock dl = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    BlockReference br = new BlockReference(insPt, btrId);
                    br.Rotation = rot;
                    if (isUnit1000)
                    {
                        if (partType == "ENDCAP")
                        {
                            br.ScaleFactors = new Scale3d(1.0, planW / 1000.0, 1.0);
                        }
                        else if (partType == "RISER")
                        {
                            br.ScaleFactors = new Scale3d(planW / 1000.0, cfg.HeightMm / 1000.0, 1.0);
                        }
                        else if (partType == "DIFFUSER")
                        {
                            // Miệng gió khe dài chuẩn 3500x120
                            br.ScaleFactors = new Scale3d(3.5, 0.12, 1.0);
                        }
                        else
                        {
                            double sx = Math.Max(300.0, planW) / 1000.0;
                            double sy = planW / 1000.0;
                            br.ScaleFactors = new Scale3d(sx, sy, 1.0);
                        }
                    }
                    else
                    {
                        br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    }
                    br.Layer = SmacnaStandards.GetSystemLayerName(cfg.SystemType);
                    ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);

                    DuctMetadata meta = new DuctMetadata
                    {
                        PartType = partType,
                        SystemCode = SmacnaStandards.GetSystemCode(cfg.SystemType),
                        Shape = cfg.Shape == DuctShape.Round ? "ROUND" : "RECT",
                        W1 = planW,
                        H1 = cfg.Shape == DuctShape.Round ? planW : cfg.HeightMm,
                        LengthMm = isUnit1000 ? Math.Max(300.0, planW) : 200.0,
                        Flange = cfg.FlangeType.ToString(),
                        BopMm = cfg.BopElevationMm,
                        AreaM2 = isUnit1000 ? SmacnaStandards.CalcRectAreaM2(planW, cfg.HeightMm, Math.Max(300.0, planW)) : 0.0,
                        GaugeMm = SmacnaStandards.GetSheetThicknessMm(Math.Max(planW, cfg.HeightMm))
                    };
                    DuctMetadata.AttachToEntity(tr, db, br, meta);
                    tr.Commit();
                }
            }

            ed.WriteMessage(string.Format("\n[NTT VPK] Đã chèn Block '{0}' ({1} {2}).\n", blockName, SmacnaStandards.GetSystemCode(cfg.SystemType), cfg.GetSizeText()));
        }

        /// <summary>
        /// Lệnh VOGD: Vẽ Ống Gió Trục Đứng (hỗ trợ cả Co đứng Lên/Xuống nối từ ống ngang lẫn Trục đứng thông tầng độc lập cho ống vuông W×H & ống tròn ØD).
        /// Đồng bộ 100% BIM 3D Studio & BOQOG.
        /// </summary>
        public static void ExecuteVerticalDuctRiser()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            DuctBlockLibraryService.EnsureDuctLayers(db);
            DuctBlockLibraryService.PreloadCoreDuctBlocks(db);
            DuctDesignConfig cfg = ActiveConfig != null ? ActiveConfig.Clone() : new DuctDesignConfig();
            bool elbowMode = true;
            bool addLabel = true;

            Point3d pickPt = Point3d.Origin;
            while (true)
            {
                string modeLabel = elbowMode ? "Co đứng Lên/Xuống" : "Trục đứng thông tầng";
                PromptPointOptions ppo = new PromptPointOptions(string.Format(
                    "\n[VOGD {0} {1} | {2} | Nhãn:{3}] Chọn đầu ống gió ngang hoặc điểm đặt trục đứng [W/H/D/S/E/M-Chế độ/N-Nhãn]: ",
                    SmacnaStandards.GetSystemCode(cfg.SystemType),
                    cfg.GetSizeText(),
                    modeLabel,
                    addLabel ? "BẬT" : "TẮT"));
                ppo.Keywords.Add("W", "W", "W-Rộng");
                ppo.Keywords.Add("H", "H", "H-Cao");
                ppo.Keywords.Add("D", "D", "D-Tròn");
                ppo.Keywords.Add("S", "S", "S-Hệ");
                ppo.Keywords.Add("E", "E", "E-BOP");
                ppo.Keywords.Add("M", "M", "M-Chế độ");
                ppo.Keywords.Add("N", "N", "N-Nhãn");
                ppo.AllowNone = true;

                PromptPointResult ppr = ed.GetPoint(ppo);
                if (ppr.Status == PromptStatus.Keyword)
                {
                    string kw = (ppr.StringResult ?? "").ToUpperInvariant();
                    if (kw == "M")
                    {
                        elbowMode = !elbowMode;
                        ed.WriteMessage(string.Format("\n[VOGD] Đã chuyển chế độ sang: {0}.", elbowMode ? "Co đứng Lên/Xuống (nối từ ống ngang)" : "Trục đứng thông tầng độc lập"));
                    }
                    else if (kw == "N")
                    {
                        addLabel = !addLabel;
                        ed.WriteMessage(string.Format("\n[VOGD] Ghi nhãn Text 2D: {0}.", addLabel ? "BẬT" : "TẮT"));
                    }
                    else
                    {
                        HandleConfigKeyword(ed, cfg, kw);
                        ActiveConfig = cfg.Clone();
                    }
                    continue;
                }
                if (ppr.Status != PromptStatus.OK) return;
                pickPt = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                break;
            }

            // Tự động hút thông số & hướng nếu pick gần đầu/thân ống gió ngang hiện hữu
            Vector3d ductDir = Vector3d.XAxis;
            Point3d placePt = pickPt;
            bool snappedDuct = TrySnapNearestDuctForRiser(db, pickPt, cfg, out placePt, out ductDir);
            if (snappedDuct)
            {
                ed.WriteMessage(string.Format(
                    "\n[VOGD] Đã hút ống ngang {0} {1} (EL +{2:0.##}m) -> Khớp khít đầu ống!",
                    SmacnaStandards.GetSystemCode(cfg.SystemType), cfg.GetSizeText(), cfg.BopElevationMm / 1000.0));
            }
            else if (elbowMode)
            {
                // Nếu đặt tự do ở chế độ Co đứng -> cho chọn nhanh hướng miệng nối (hoặc Enter mặc định +X)
                PromptPointOptions dirOpt = new PromptPointOptions("\n[VOGD] Chọn hướng chạy ống (Enter mặc định theo trục +X): ");
                dirOpt.UseBasePoint = true;
                dirOpt.BasePoint = placePt.TransformBy(ed.CurrentUserCoordinateSystem.Inverse());
                dirOpt.AllowNone = true;
                PromptPointResult dirRes = ed.GetPoint(dirOpt);
                if (dirRes.Status == PromptStatus.OK)
                {
                    Point3d pDir = dirRes.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                    Vector3d v = new Vector3d(pDir.X - placePt.X, pDir.Y - placePt.Y, 0.0);
                    if (v.Length > 10.0) ductDir = v.GetNormal();
                }
            }

            double el1Mm = cfg.BopElevationMm;
            double defEl2 = el1Mm + 3300.0;
            PromptStringOptions elOpt = new PromptStringOptions(string.Format(
                "\n[VOGD] Nhập cao độ đích EL2 (VD: 6.5, +6.50m, 0.5 hoặc 6500 | EL1=+{0:0.##}m) <{1:0.##}m>: ",
                el1Mm / 1000.0, defEl2 / 1000.0));
            elOpt.AllowSpaces = false;
            PromptResult elRes = ed.GetString(elOpt);
            if (elRes.Status == PromptStatus.Cancel) return;

            double el2Mm = defEl2;
            string rawEl = (elRes.Status == PromptStatus.OK && elRes.StringResult != null) ? elRes.StringResult.Trim() : "";
            if (!string.IsNullOrEmpty(rawEl))
            {
                double parsedEl2;
                if (!CadHelper.TryParseElevationMm(rawEl, out parsedEl2))
                {
                    ed.WriteMessage(string.Format("\n[VOGD] Không đọc được cao độ '{0}'.", rawEl));
                    return;
                }
                el2Mm = parsedEl2;
            }
            if (Math.Abs(el2Mm - el1Mm) < 50.0)
            {
                ed.WriteMessage("\n[VOGD] Cao độ EL2 trùng EL1 (chênh < 50mm), hủy chèn.");
                return;
            }

            Point3d nextPt;
            List<ObjectId> created;
            ObjectId dummyShaftId;
            double dummyZStart;
            if (InsertDuctVerticalRiserRun(doc, db, placePt, ductDir, cfg, el1Mm, el2Mm, elbowMode, addLabel, out nextPt, out created, out dummyShaftId, out dummyZStart))
            {
                ActiveConfig = cfg.Clone();
                ed.WriteMessage(string.Format(
                    "\n[VOGD] Đã vẽ {0} {1} {2} (EL +{3:0.##}m -> +{4:0.##}m | H={5:0}mm) — đồng bộ BIM 3D & BOQOG!\n",
                    elbowMode ? (el2Mm > el1Mm ? "Co đứng LÊN + Trục đứng" : "Co đứng XUỐNG + Trục đứng") : "Trục đứng thông tầng",
                    SmacnaStandards.GetSystemCode(cfg.SystemType),
                    cfg.GetSizeText(),
                    el1Mm / 1000.0, el2Mm / 1000.0, Math.Abs(el2Mm - el1Mm)));
            }
        }

        private static bool TrySnapNearestDuctForRiser(Database db, Point3d pickPt, DuctDesignConfig cfg, out Point3d snapPt, out Vector3d snapDir)
        {
            snapPt = pickPt;
            snapDir = Vector3d.XAxis;
            if (db == null || cfg == null) return false;

            double bestDist = 600.0;
            bool found = false;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                foreach (ObjectId oid in ms)
                {
                    BlockReference br = tr.GetObject(oid, OpenMode.ForRead, false) as BlockReference;
                    if (br == null || br.IsErased) continue;
                    DuctMetadata meta = DuctMetadata.ReadFromEntity(br);
                    if (meta == null) continue;
                    if (!string.Equals(meta.PartType, "STRAIGHT", StringComparison.OrdinalIgnoreCase)) continue;

                    double len = meta.LengthMm > 10.0 ? meta.LengthMm : Math.Abs(br.ScaleFactors.X) * 1000.0;
                    if (len < 20.0) continue;
                    Vector3d dir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                    Point3d p0 = new Point3d(br.Position.X, br.Position.Y, 0.0);
                    Point3d p1 = p0 + dir * len;

                    double d0 = pickPt.DistanceTo(p0);
                    double d1 = pickPt.DistanceTo(p1);
                    double dBest = Math.Min(d0, d1);
                    if (dBest < bestDist)
                    {
                        bestDist = dBest;
                        found = true;
                        snapPt = (d1 <= d0) ? p1 : p0;
                        snapDir = (d1 <= d0) ? dir : -dir;
                        cfg.SystemType = ParseSystemTypeFromCode(meta.SystemCode, cfg.SystemType);
                        if (string.Equals(meta.Shape, "ROUND", StringComparison.OrdinalIgnoreCase))
                        {
                            cfg.Shape = DuctShape.Round;
                            if (meta.W1 >= 80.0) cfg.DiameterMm = meta.W1;
                        }
                        else
                        {
                            cfg.Shape = DuctShape.Rectangular;
                            if (meta.W1 >= 100.0) cfg.WidthMm = meta.W1;
                            if (meta.H1 >= 80.0) cfg.HeightMm = meta.H1;
                        }
                        cfg.BopElevationMm = meta.BopMm;
                    }
                }
                tr.Commit();
            }
            return found;
        }

        private static DuctSystemType ParseSystemTypeFromCode(string sysCode, DuctSystemType fallback)
        {
            string s = (sysCode ?? "").Trim().ToUpperInvariant();
            if (s == "SA") return DuctSystemType.SA;
            if (s == "RA") return DuctSystemType.RA;
            if (s == "FA") return DuctSystemType.FA;
            if (s == "EA") return DuctSystemType.EA;
            if (s == "SEA") return DuctSystemType.SEA;
            return fallback;
        }

        private static bool InsertDuctVerticalRiserRun(
            Document doc,
            Database db,
            Point3d startPtWcs,
            Vector3d horizDirWcs,
            DuctDesignConfig cfg,
            double el1Mm,
            double el2Mm,
            bool includeVerticalElbow,
            bool addLabel,
            out Point3d nextOriginWcs,
            out List<ObjectId> createdIds,
            out ObjectId riserShaftId,
            out double outZStart)
        {
            nextOriginWcs = startPtWcs;
            createdIds = new List<ObjectId>();
            riserShaftId = ObjectId.Null;
            outZStart = el1Mm;
            if (doc == null || db == null || cfg == null) return false;

            bool isRound = (cfg.Shape == DuctShape.Round);
            double planW = Math.Max(100.0, cfg.ActivePlanWidthMm);
            double planH = Math.Max(80.0, isRound ? cfg.DiameterMm : cfg.HeightMm);
            double dzTotal = Math.Abs(el2Mm - el1Mm);
            if (dzTotal < 50.0) return false;
            double sgnZ = (el2Mm >= el1Mm) ? 1.0 : -1.0;

            Vector3d hDir = new Vector3d(horizDirWcs.X, horizDirWcs.Y, 0.0);
            if (hDir.Length < 1e-4) hDir = Vector3d.XAxis;
            hDir = hDir.GetNormal();
            double rot = Math.Atan2(hDir.Y, hDir.X);

            string riserBlkName = isRound ? DuctBlockLibraryService.BlkRiserRound : DuctBlockLibraryService.BlkRiserShaft;
            string riserDwgPath = DuctBlockLibraryService.GetDuctDwgPath(riserBlkName);
            DuctBlockLibraryService.EnsureBlockLoaded(db, riserDwgPath, riserBlkName);
            if (includeVerticalElbow)
            {
                DuctBlockLibraryService.EnsureBlockLoaded(db, DuctBlockLibraryService.GetDuctDwgPath(DuctBlockLibraryService.BlkVertNode), DuctBlockLibraryService.BlkVertNode);
            }

            double rInVert = Math.Max(60.0, planH * 0.25);
            double rMidVert = rInVert + planH * 0.5;
            double vSb = includeVerticalElbow ? Math.Min(rMidVert, dzTotal * 0.45) : 0.0;

            // Đặt tâm ô chữ X (H x W) cách đầu ống ngang đúng H/2 để 2D ghép khít 0.00mm không có 2 ô cổ thừa!
            Point3d shaftPt = includeVerticalElbow
                ? new Point3d(startPtWcs.X + hDir.X * (planH * 0.5), startPtWcs.Y + hDir.Y * (planH * 0.5), 0.0)
                : new Point3d(startPtWcs.X, startPtWcs.Y, 0.0);
            nextOriginWcs = shaftPt;

            string sysLayer = SmacnaStandards.GetSystemLayerName(cfg.SystemType);
            string sysCode = SmacnaStandards.GetSystemCode(cfg.SystemType);
            double gaugeMm = SmacnaStandards.GetSheetThicknessMm(Math.Max(planW, planH));

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                CadHelper.EnsureLayer(db, tr, sysLayer, SmacnaStandards.GetSystemColorIndex(cfg.SystemType));
                CadHelper.EnsureLayer(db, tr, "M-HVAC-TEXT", 7);

                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                // 1. Nút dữ liệu Co đứng 90° (BlkVertNode sạch nét trên 2D, dựng đủ Co đứng 90° khít 0.00mm trên BIM 3D)
                string vNodeBlk = bt.Has(DuctBlockLibraryService.BlkVertNode)
                    ? DuctBlockLibraryService.BlkVertNode
                    : DuctBlockLibraryService.BlkRiserShaft;
                if (includeVerticalElbow && bt.Has(vNodeBlk))
                {
                    BlockReference brV = new BlockReference(shaftPt, bt[vNodeBlk]);
                    brV.Rotation = rot;
                    brV.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    brV.Layer = sysLayer;
                    ms.AppendEntity(brV);
                    tr.AddNewlyCreatedDBObject(brV, true);
                    createdIds.Add(brV.ObjectId);

                    double elbowArcLen = Math.PI * 0.5 * rMidVert;
                    double elbowArea = isRound
                        ? (Math.PI * (planW / 1000.0) * (elbowArcLen / 1000.0))
                        : SmacnaStandards.CalcRectAreaM2(planW, planH, elbowArcLen);
                    DuctMetadata vMeta = new DuctMetadata
                    {
                        PartType = "VERT_ELBOW90",
                        SystemCode = sysCode,
                        Shape = isRound ? "ROUND" : "RECT",
                        W1 = planW,
                        H1 = planH,
                        W2 = planW,
                        H2 = planH,
                        LengthMm = vSb,
                        AngleDeg = 90.0,
                        Flange = cfg.FlangeType.ToString(),
                        BopMm = el1Mm,
                        AreaM2 = elbowArea,
                        InsulAreaM2 = cfg.HasInsulation ? elbowArea : 0.0,
                        GaugeMm = gaugeMm
                    };
                    DuctMetadata.AttachToEntity(tr, db, brV, vMeta);
                    bool useSq = (cfg.ElbowStyle == DuctElbowStyle.SquareVanes);
                    string slopePayload = string.Format(CultureInfo.InvariantCulture,
                        "{0:0.####}|{1:0.####}|0|0|0|{2:0.####}|{3:0.##}|{4}",
                        hDir.X, hDir.Y, sgnZ, rInVert, useSq ? "SQ" : "RAD");
                    AttachSlopeZData(tr, db, brV, slopePayload);
                }

                // 2. Thân ống gió trục đứng (RISER) — khớp khít 0.00mm vào cổng P2 của Co đứng (tâm ống el1 + H/2 + sgnZ * vSb)
                double zStart = includeVerticalElbow ? ((el1Mm + planH * 0.5) + sgnZ * vSb) : el1Mm;
                double zEnd = includeVerticalElbow ? (el2Mm + planH * 0.5) : el2Mm;
                outZStart = zStart;
                double shaftLen = Math.Abs(zEnd - zStart);
                if (shaftLen >= 25.0 && bt.Has(riserBlkName))
                {
                    BlockReference brR = new BlockReference(shaftPt, bt[riserBlkName]);
                    brR.Rotation = rot;
                    brR.ScaleFactors = isRound
                        ? new Scale3d(planW / 1000.0, planW / 1000.0, 1.0)
                        : new Scale3d(planH / 1000.0, planW / 1000.0, 1.0);
                    brR.Layer = sysLayer;
                    ms.AppendEntity(brR);
                    tr.AddNewlyCreatedDBObject(brR, true);
                    createdIds.Add(brR.ObjectId);
                    riserShaftId = brR.ObjectId;

                    double shaftArea = isRound
                        ? (Math.PI * (planW / 1000.0) * (shaftLen / 1000.0))
                        : SmacnaStandards.CalcRectAreaM2(planW, planH, shaftLen);
                    DuctMetadata rMeta = new DuctMetadata
                    {
                        PartType = "RISER",
                        SystemCode = sysCode,
                        Shape = isRound ? "ROUND" : "RECT",
                        W1 = isRound ? planW : planH,
                        H1 = planW,
                        W2 = isRound ? planW : planH,
                        H2 = planW,
                        LengthMm = shaftLen,
                        Flange = cfg.FlangeType.ToString(),
                        BopMm = Math.Min(zStart, zEnd),
                        AreaM2 = shaftArea,
                        InsulAreaM2 = cfg.HasInsulation ? shaftArea : 0.0,
                        GaugeMm = gaugeMm
                    };
                    DuctMetadata.AttachToEntity(tr, db, brR, rMeta);
                }

                // 3. Nhãn Text cao độ 2D (tùy chọn)
                if (addLabel)
                {
                    Vector3d nLeft = new Vector3d(-hDir.Y, hDir.X, 0.0);
                    Point3d txtPos = shaftPt + nLeft * (planW * 0.6 + 120.0);
                    MText mt = new MText();
                    mt.SetDatabaseDefaults();
                    mt.Layer = "M-HVAC-TEXT";
                    mt.Location = txtPos;
                    mt.TextHeight = 150.0;
                    mt.Attachment = AttachmentPoint.MiddleLeft;
                    mt.Contents = string.Format(CultureInfo.InvariantCulture,
                        "{0} {1} ({2})\nEL +{3:0.00}m -> +{4:0.00}m",
                        sysCode, cfg.GetSizeText(),
                        sgnZ > 0 ? "LÊN" : "XUỐNG",
                        el1Mm / 1000.0, el2Mm / 1000.0);
                    ms.AppendEntity(mt);
                    tr.AddNewlyCreatedDBObject(mt, true);
                    createdIds.Add(mt.ObjectId);
                }

                tr.Commit();
            }
            return createdIds.Count > 0;
        }

        /// <summary>
        /// Nút hút cao độ & kích thước ống gió hiện hữu (Eyedropper 💧) từ Palette vào ActiveConfig.
        /// </summary>
        public static bool PickDuctElevationAndSize(Document doc, DuctDesignConfig cfg, out string summary)
        {
            summary = "";
            if (doc == null || cfg == null) return false;
            Editor ed = doc.Editor;
            Database db = doc.Database;

            PromptEntityOptions peo = new PromptEntityOptions("\n[HÚT CAO ĐỘ ỐNG GIÓ] Chọn 1 đoạn ống gió hiện hữu trên bản vẽ: ");
            peo.SetRejectMessage("\nChỉ chọn Block ống gió SMACNA!");
            peo.AddAllowedClass(typeof(BlockReference), false);
            PromptEntityResult per = ed.GetEntity(peo);
            if (per.Status != PromptStatus.OK) return false;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockReference br = tr.GetObject(per.ObjectId, OpenMode.ForRead, false) as BlockReference;
                if (br == null) { tr.Commit(); return false; }
                DuctMetadata meta = DuctMetadata.ReadFromEntity(br);
                if (meta == null)
                {
                    ed.WriteMessage("\n[HÚT CAO ĐỘ] Block được chọn chưa có XData ống gió SMACNA.\n");
                    tr.Commit();
                    return false;
                }
                cfg.SystemType = ParseSystemTypeFromCode(meta.SystemCode, cfg.SystemType);
                if (string.Equals(meta.Shape, "ROUND", StringComparison.OrdinalIgnoreCase))
                {
                    cfg.Shape = DuctShape.Round;
                    if (meta.W1 >= 80.0) cfg.DiameterMm = meta.W1;
                }
                else
                {
                    cfg.Shape = DuctShape.Rectangular;
                    if (meta.W1 >= 100.0) cfg.WidthMm = meta.W1;
                    if (meta.H1 >= 80.0) cfg.HeightMm = meta.H1;
                }
                cfg.BopElevationMm = meta.BopMm;
                ActiveConfig = cfg.Clone();
                summary = string.Format("✓ Đã hút {0} {1} | EL +{2:0.00}m",
                    SmacnaStandards.GetSystemCode(cfg.SystemType), cfg.GetSizeText(), cfg.BopElevationMm / 1000.0);
                tr.Commit();
                return true;
            }
        }

        #endregion

        #region 5. LỆNH VOM - VẼ ỐNG GIÓ MỀM TỰ DO 360° LIVE GÂN XOẮN + TỰ SINH GÓT GIÀY TỪ ỐNG CHÍNH VOG

        private class MainDuctSnapInfo
        {
            public Point3d OnAxisPt;
            public Vector3d MainDir;
            public double MainRot;
            public double MainW;
            public double MainH;
            public bool IsMainRound;
            public DuctSystemType SysType;
            public double BopMm;
        }

        /// <summary>
        /// Tự động chọn đúng Block Gót giày theo loại ống chính & ống nhánh:
        /// - Ống chính Tròn -> Gót giày Yên ngựa Tròn-Tròn (SADDLE45_ROUND)
        /// - Ống chính Vuông + Nhánh Tròn/Ống mềm VOM -> Gót giày Vuông-Tròn (SHOETAP_R2C)
        /// - Ống chính Vuông + Nhánh Vuông -> Gót giày Vuông-Vuông (SHOETAP_RECT)
        /// </summary>
        private static Duct3DBlockSpec ResolveMatchingShoeTapSpec(bool isMainRound, bool isBranchRound, double mainW, double branchW, double branchH)
        {
            string targetKind = isMainRound ? "SADDLE45_ROUND" : (isBranchRound ? "SHOETAP_R2C" : "SHOETAP_RECT");
            List<Duct3DBlockSpec> cat = Duct3DBlockLibraryService.GetCatalog();
            Duct3DBlockSpec best = null;
            double bestScore = double.MaxValue;

            for (int i = 0; i < cat.Count; i++)
            {
                Duct3DBlockSpec sp = cat[i];
                if (!string.Equals(sp.Kind, targetKind, StringComparison.OrdinalIgnoreCase)) continue;
                double score = Math.Abs(sp.W - branchW);
                if (targetKind == "SADDLE45_ROUND") score += Math.Abs(sp.W2 - mainW) * 0.4;
                else if (targetKind == "SHOETAP_RECT") score += Math.Abs(sp.H - branchH) * 0.5;

                if (score < bestScore)
                {
                    bestScore = score;
                    best = sp;
                }
            }
            return best;
        }

        private class FcuSnapInfo
        {
            public string BlockName;
            public Point3d PortPtWcs;
            public Vector3d OutDir;
            public DuctSystemType SystemType;
            public double CollarWidthMm;
            public double CollarHeightMm;
            public double CollarCenterZMm;
            public bool IsSupplyFromFcu;
            public bool IsFromPlenum;
            public Point3d ReturnCollarPtWcs;
            public Vector3d ReturnOutDir;
            public double ReturnCollarWMm;
            public double ReturnCollarHMm;
            public double ReturnBopMm;
        }

        private static string GetEffectiveBlockName(Transaction tr, BlockReference br)
        {
            return CadHelper.GetEffectiveBlockName(tr, br);
        }

        private static bool IsDuctedFcuBlockName(string bUpper)
        {
            if (string.IsNullOrEmpty(bUpper)) return false;
            if (bUpper.Contains("ODU") || bUpper.Contains("VRV4") || bUpper.Contains("RXYQ") || bUpper.Contains("RZQ") || bUpper.Contains("RZR")) return false;
            if (bUpper.Contains("FXFQ") || bUpper.Contains("FXZQ") || bUpper.Contains("FXCQ") || bUpper.Contains("FXHQ")
                || bUpper.Contains("FXA") || bUpper.Contains("FXVQ") || bUpper.Contains("FCFC") || bUpper.Contains("FHQ")
                || bUpper.Contains("FAQ") || bUpper.Contains("FVQ")) return false;
            return bUpper.Contains("FXSQ") || bUpper.Contains("FXMQ") || bUpper.Contains("FXDQ")
                || bUpper.Contains("FBA") || bUpper.Contains("FBQ") || bUpper.Contains("FDBNQ")
                || bUpper.Contains("FDN") || bUpper.Contains("FDR") || bUpper.Contains("FDMRN")
                || bUpper.Contains("SKY_IU") || bUpper.Contains("FCU") || bUpper.Contains("AHU") || bUpper.Contains("PAU")
                || bUpper.Contains("DL-VRV") || bUpper.Contains("DANLANH")
                || bUpper.Contains("IDU");
        }

        private static double TryReadFcuElevationMm(BlockReference br, double fallbackElMm)
        {
            try
            {
                ResultBuffer rb = br.GetXDataForApplication("NTT_MEP3D_DATA");
                if (rb != null)
                {
                    try
                    {
                        TypedValue[] tvs = rb.AsArray();
                        for (int i = 0; i < tvs.Length; i++)
                        {
                            if (tvs[i].TypeCode == (int)DxfCode.ExtendedDataAsciiString && tvs[i].Value != null)
                            {
                                string s = tvs[i].Value.ToString();
                                string[] parts = s.Split('|');
                                for (int j = 0; j < parts.Length; j++)
                                {
                                    string p = parts[j].Trim();
                                    if (p.StartsWith("EL:", StringComparison.OrdinalIgnoreCase))
                                    {
                                        double v;
                                        if (double.TryParse(p.Substring(3).Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v))
                                            return v;
                                    }
                                }
                            }
                        }
                    }
                    finally { rb.Dispose(); }
                }
            }
            catch { }

            if (Math.Abs(br.Position.Z) > 50.0) return br.Position.Z;
            return fallbackElMm;
        }

        internal static bool TryGetBlockLocalFootprint(Transaction tr, BlockReference br, out double minX, out double maxX, out double minY, out double maxY)
        {
            minX = -550.0; maxX = 550.0; minY = -360.0; maxY = 360.0;
            try
            {
                ObjectId btrId = br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord;
                BlockTableRecord btr = tr.GetObject(btrId, OpenMode.ForRead, false) as BlockTableRecord;
                if (btr == null) return false;
                double lx0 = double.MaxValue, lx1 = double.MinValue;
                double ly0 = double.MaxValue, ly1 = double.MinValue;
                List<Extents3d> exts = new List<Extents3d>();
                foreach (ObjectId eid in btr)
                {
                    Entity ent = tr.GetObject(eid, OpenMode.ForRead, false) as Entity;
                    if (ent == null || !ent.Visible) continue;
                    try
                    {
                        Extents3d ex = ent.GeometricExtents;
                        exts.Add(ex);
                        if (ex.MinPoint.X < lx0) lx0 = ex.MinPoint.X;
                        if (ex.MaxPoint.X > lx1) lx1 = ex.MaxPoint.X;
                        if (ex.MinPoint.Y < ly0) ly0 = ex.MinPoint.Y;
                        if (ex.MaxPoint.Y > ly1) ly1 = ex.MaxPoint.Y;
                    }
                    catch { }
                }
                if (exts.Count > 0 && (lx1 - lx0) > 100.0 && (ly1 - ly0) > 100.0)
                {
                    // Tự động bỏ qua "lỗ thăm" bên hông (nếu block cũ trong bản vẽ vẫn còn lỗ thăm 450x450)
                    double spanX = lx1 - lx0, spanY = ly1 - ly0;
                    double shortSpan = Math.Min(spanX, spanY);
                    double longSpan = Math.Max(spanX, spanY);
                    if (shortSpan >= 500.0 && longSpan > shortSpan * 1.45 && exts.Count >= 10)
                    {
                        bool longIsX = spanX >= spanY;
                        double longMin = longIsX ? lx0 : ly0;
                        double step = 60.0;
                        int nBins = Math.Max(8, (int)Math.Ceiling(longSpan / step));
                        double[] bMinC = new double[nBins];
                        double[] bMaxC = new double[nBins];
                        int[] bCnt = new int[nBins];
                        for (int i = 0; i < nBins; i++) { bMinC[i] = double.MaxValue; bMaxC[i] = double.MinValue; }
                        for (int i = 0; i < exts.Count; i++)
                        {
                            double e0 = longIsX ? exts[i].MinPoint.X : exts[i].MinPoint.Y;
                            double e1 = longIsX ? exts[i].MaxPoint.X : exts[i].MaxPoint.Y;
                            double c0 = longIsX ? exts[i].MinPoint.Y : exts[i].MinPoint.X;
                            double c1 = longIsX ? exts[i].MaxPoint.Y : exts[i].MaxPoint.X;
                            int bi0 = Math.Max(0, Math.Min(nBins - 1, (int)Math.Floor((e0 - longMin) / step)));
                            int bi1 = Math.Max(0, Math.Min(nBins - 1, (int)Math.Floor((e1 - longMin) / step)));
                            for (int b = bi0; b <= bi1; b++)
                            {
                                if (c0 < bMinC[b]) bMinC[b] = c0;
                                if (c1 > bMaxC[b]) bMaxC[b] = c1;
                                bCnt[b]++;
                            }
                        }
                        int bestS = -1, bestE = -1, curS = -1;
                        for (int b = 0; b < nBins; b++)
                        {
                            bool isBody = bCnt[b] > 0 && (bMaxC[b] - bMinC[b]) >= shortSpan * 0.72;
                            if (isBody)
                            {
                                if (curS < 0) curS = b;
                                if (bestS < 0 || (b - curS) > (bestE - bestS)) { bestS = curS; bestE = b; }
                            }
                            else curS = -1;
                        }
                        if (bestS >= 0 && ((bestE - bestS + 1) * step) < longSpan - 180.0)
                        {
                            double coreMin = longMin + bestS * step;
                            double coreMax = Math.Min(longMin + longSpan, longMin + (bestE + 1) * step);
                            if (longIsX) { lx0 = coreMin; lx1 = coreMax; }
                            else { ly0 = coreMin; ly1 = coreMax; }
                        }
                    }

                    double sx = Math.Abs(br.ScaleFactors.X) > 1e-4 ? Math.Abs(br.ScaleFactors.X) : 1.0;
                    double sy = Math.Abs(br.ScaleFactors.Y) > 1e-4 ? Math.Abs(br.ScaleFactors.Y) : 1.0;
                    minX = lx0 * sx; maxX = lx1 * sx;
                    minY = ly0 * sy; maxY = ly1 * sy;
                    return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Quét chính xác các nét bích miệng cấp/hồi nằm sát mép ngoài cùng (strip 45mm) trên cạnh vừa chọn của Block FCU,
        /// trả về đúng tâm ngang (mouthMidCross) và bề rộng thật (mouthWidth) của miệng gió (kể cả khi miệng cấp bị lệch về 1 bên né hộp điện/ống xả như FXMQ40 / FBA).
        /// </summary>
        internal static bool TryDetectExactMouthOnEdge(
            Transaction tr, BlockReference br,
            double minX, double maxX, double minY, double maxY,
            bool edgeIsX, bool isMaxEdge,
            out double mouthMidCross, out double mouthWidth)
        {
            mouthMidCross = edgeIsX ? 0.5 * (minY + maxY) : 0.5 * (minX + maxX);
            mouthWidth = edgeIsX ? (maxY - minY) : (maxX - minX);
            try
            {
                ObjectId btrId = br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord;
                BlockTableRecord btr = tr.GetObject(btrId, OpenMode.ForRead, false) as BlockTableRecord;
                if (btr == null) return false;

                double sx = Math.Abs(br.ScaleFactors.X) > 1e-4 ? Math.Abs(br.ScaleFactors.X) : 1.0;
                double sy = Math.Abs(br.ScaleFactors.Y) > 1e-4 ? Math.Abs(br.ScaleFactors.Y) : 1.0;
                double edgeCoord = edgeIsX ? (isMaxEdge ? maxX : minX) : (isMaxEdge ? maxY : minY);
                double fullCross = edgeIsX ? (maxY - minY) : (maxX - minX);
                double crossMinBound = (edgeIsX ? minY : minX) - 20.0;
                double crossMaxBound = (edgeIsX ? maxY : maxX) + 20.0;
                double stripTol = 42.0; // Vùng cổ bích nhô ra ngoài thân FCU (~30..50mm)

                double m0 = double.MaxValue, m1 = double.MinValue;
                int hitCount = 0;

                foreach (ObjectId eid in btr)
                {
                    Entity ent = tr.GetObject(eid, OpenMode.ForRead, false) as Entity;
                    if (ent == null || !ent.Visible) continue;
                    try
                    {
                        Extents3d ex = ent.GeometricExtents;
                        double x0 = ex.MinPoint.X * sx, x1 = ex.MaxPoint.X * sx;
                        double y0 = ex.MinPoint.Y * sy, y1 = ex.MaxPoint.Y * sy;

                        double eMin = edgeIsX ? x0 : y0;
                        double eMax = edgeIsX ? x1 : y1;
                        double cMin = edgeIsX ? y0 : x0;
                        double cMax = edgeIsX ? y1 : x1;

                        // Bỏ qua nét thuộc lỗ thăm nằm ngoài vùng thân FCU
                        if (cMax < crossMinBound || cMin > crossMaxBound) continue;

                        bool inOuterStrip = isMaxEdge
                            ? (eMax >= edgeCoord - stripTol && eMin >= edgeCoord - 95.0)
                            : (eMin <= edgeCoord + stripTol && eMax <= edgeCoord + 95.0);

                        if (inOuterStrip)
                        {
                            if (cMin < m0) m0 = cMin;
                            if (cMax > m1) m1 = cMax;
                            hitCount++;
                        }
                    }
                    catch { }
                }

                if (hitCount >= 2 && m1 > m0)
                {
                    double wDetected = m1 - m0;
                    // Chỉ chấp nhận nếu bề rộng bích miệng hợp lý (30%..98% bề rộng thân FCU)
                    if (wDetected >= Math.Max(200.0, fullCross * 0.30) && wDetected <= fullCross * 0.99)
                    {
                        mouthMidCross = 0.5 * (m0 + m1);
                        mouthWidth = Math.Round(wDetected / 5.0) * 5.0;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool HasExistingPlenumNear(Database db, Point3d ptWcs)
        {
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                foreach (ObjectId id in ms)
                {
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead, false) as BlockReference;
                    if (br == null) continue;
                    string bName = GetEffectiveBlockName(tr, br).ToUpperInvariant();
                    if (!bName.StartsWith("NTT-3D-PLENUM")) continue;
                    double d = Math.Sqrt(Math.Pow(br.Position.X - ptWcs.X, 2) + Math.Pow(br.Position.Y - ptWcs.Y, 2));
                    if (d <= 280.0) return true;
                }
            }
            return false;
        }

        private static FcuSnapInfo TryFindNearbyFcuOrPlenum(Database db, Point3d pickWcs, DuctDesignConfig cfg)
        {
            FcuSnapInfo best = null;
            double bestScore = double.MaxValue;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId id in ms)
                {
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead, false) as BlockReference;
                    if (br == null) continue;
                    string rawName = GetEffectiveBlockName(tr, br);
                    string bUpper = rawName.ToUpperInvariant();

                    // 1. Kiểm tra click vào Hộp gió hồi Plenum đã có sẵn (NTT-3D-PLENUM-*)
                    if (bUpper.StartsWith("NTT-3D-PLENUM"))
                    {
                        DuctMetadata meta = DuctMetadata.ReadFromEntity(br);
                        double pw = (meta != null && meta.W1 > 100.0) ? meta.W1 : 800.0;
                        double ph = (meta != null && meta.H1 > 80.0) ? meta.H1 : 220.0;
                        double pdep = (meta != null && meta.LengthMm > 100.0) ? meta.LengthMm : 300.0;
                        double pbop = (meta != null && meta.BopMm > 100.0) ? meta.BopMm : cfg.BopElevationMm;

                        Vector3d uPlenumRear = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0);
                        Vector3d uFa = new Vector3d(-uPlenumRear.Y, uPlenumRear.X, 0.0); // +Y cục bộ = phía -X của FCU (cổ gió tươi)
                        Point3d p0 = new Point3d(br.Position.X, br.Position.Y, 0.0);
                        Point3d rearPort = p0 + uPlenumRear * (pdep + 60.0);
                        Point3d faPort = p0 + uPlenumRear * (pdep * 0.5) + uFa * (pw * 0.5 + 70.0);

                        double dRear = Math.Sqrt(Math.Pow(pickWcs.X - rearPort.X, 2) + Math.Pow(pickWcs.Y - rearPort.Y, 2));
                        double dFa = Math.Sqrt(Math.Pow(pickWcs.X - faPort.X, 2) + Math.Pow(pickWcs.Y - faPort.Y, 2));
                        double dMin = Math.Min(dRear, dFa);

                        if (dMin <= Math.Max(320.0, pw * 0.45) && dMin < bestScore)
                        {
                            bestScore = dMin;
                            bool isFa = (dFa < dRear && dFa <= 240.0);
                            best = new FcuSnapInfo
                            {
                                BlockName = rawName,
                                PortPtWcs = isFa ? faPort : rearPort,
                                OutDir = isFa ? uFa : uPlenumRear,
                                SystemType = isFa ? DuctSystemType.FA : DuctSystemType.RA,
                                CollarWidthMm = isFa ? 150.0 : Math.Max(200.0, Math.Round((pw * 0.55) / 50.0) * 50.0),
                                CollarHeightMm = isFa ? 150.0 : Math.Max(120.0, Math.Round((ph * 0.78) / 10.0) * 10.0),
                                CollarCenterZMm = pbop + ph * 0.5,
                                IsSupplyFromFcu = false,
                                IsFromPlenum = true
                            };
                        }
                        continue;
                    }

                    // 2. Kiểm tra click vào block FCU / Dàn lạnh giấu trần VRV & SkyAir (FXSQ/FXMQ/FXDQ/FBA/FBQ/FCU/AHU...)
                    if (!IsDuctedFcuBlockName(bUpper)) continue;

                    double minX, maxX, minY, maxY;
                    TryGetBlockLocalFootprint(tr, br, out minX, out maxX, out minY, out maxY);
                    double rawW = Math.Max(450.0, Math.Min(2600.0, maxX - minX));
                    double rawD = Math.Max(450.0, Math.Min(2600.0, maxY - minY));
                    double cxLocal = 0.5 * (minX + maxX);
                    double cyLocal = 0.5 * (minY + maxY);

                    Vector3d uLocX = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0);
                    Vector3d uLocY = new Vector3d(-uLocX.Y, uLocX.X, 0.0);
                    Point3d centerWcs = new Point3d(br.Position.X, br.Position.Y, 0.0) + uLocX * cxLocal + uLocY * cyLocal;

                    Vector3d rel = new Point3d(pickWcs.X, pickWcs.Y, 0.0) - centerWcs;
                    double lx = rel.DotProduct(uLocX);
                    double ly = rel.DotProduct(uLocY);

                    if (Math.Abs(lx) <= (rawW * 0.5 + 320.0) && Math.Abs(ly) <= (rawD * 0.5 + 320.0))
                    {
                        double distToCenter = Math.Sqrt(lx * lx + ly * ly);
                        if (distToCenter < bestScore)
                        {
                            bestScore = distToCenter;

                            // Chọn chính xác 1 trong 4 cạnh (±X hoặc ±Y) mà kỹ sư vừa click gần nhất -> chuẩn 100% với cả FCU vuông (FXMQ40) lẫn chữ nhật ngang/dọc!
                            double dRight = Math.Abs(lx - rawW * 0.5);
                            double dLeft  = Math.Abs(lx + rawW * 0.5);
                            double dTop   = Math.Abs(ly - rawD * 0.5);
                            double dBot   = Math.Abs(ly + rawD * 0.5);
                            double dMinEdge = Math.Min(Math.Min(dRight, dLeft), Math.Min(dTop, dBot));

                            Vector3d clickedOutDir;
                            Vector3d crossAxis;
                            bool edgeIsX;
                            bool isMaxEdge;
                            double dw; // Bề rộng cạnh miệng vừa click
                            double dd; // Chiều sâu máy dọc theo hướng thổi
                            if (dMinEdge == dRight)
                            {
                                clickedOutDir = uLocX; crossAxis = uLocY; edgeIsX = true; isMaxEdge = true; dw = rawD; dd = rawW;
                            }
                            else if (dMinEdge == dLeft)
                            {
                                clickedOutDir = -uLocX; crossAxis = uLocY; edgeIsX = true; isMaxEdge = false; dw = rawD; dd = rawW;
                            }
                            else if (dMinEdge == dTop)
                            {
                                clickedOutDir = uLocY; crossAxis = uLocX; edgeIsX = false; isMaxEdge = true; dw = rawW; dd = rawD;
                            }
                            else
                            {
                                clickedOutDir = -uLocY; crossAxis = uLocX; edgeIsX = false; isMaxEdge = false; dw = rawW; dd = rawD;
                            }

                            // Đo chính xác tâm & bề rộng MIỆNG CẤP (cạnh vừa click) và MIỆNG HỒI (cạnh đối diện) trực tiếp từ hình học bích miệng trong Block FCU!
                            double dh = bUpper.Contains("FXDQ") ? 200.0
                                      : (bUpper.Contains("FXSQ") || bUpper.Contains("FBA") ? 245.0
                                      : (bUpper.Contains("FXMQ") ? 300.0 : 280.0));
                            double fcuElMm = TryReadFcuElevationMm(br, cfg.BopElevationMm);

                            double defaultCrossMid = edgeIsX ? cyLocal : cxLocal;
                            double supMouthMid, supMouthW;
                            bool foundSupMouth = TryDetectExactMouthOnEdge(tr, br, minX, maxX, minY, maxY, edgeIsX, isMaxEdge, out supMouthMid, out supMouthW);
                            double retMouthMid, retMouthW;
                            bool foundRetMouth = TryDetectExactMouthOnEdge(tr, br, minX, maxX, minY, maxY, edgeIsX, !isMaxEdge, out retMouthMid, out retMouthW);

                            double supW = foundSupMouth ? supMouthW : Math.Max(300.0, Math.Round((dw * 0.80) / 10.0) * 10.0);
                            double supH = Math.Max(140.0, Math.Round((dh * 0.75) / 10.0) * 10.0);
                            double retW = foundRetMouth ? retMouthW : Math.Max(350.0, Math.Round((dw * 0.88) / 10.0) * 10.0);
                            double retH = Math.Max(160.0, Math.Round((dh * 0.82) / 10.0) * 10.0);

                            double collarOffset = dd * 0.5;
                            double supCrossShift = foundSupMouth ? (supMouthMid - defaultCrossMid) : 0.0;
                            double retCrossShift = foundRetMouth ? (retMouthMid - defaultCrossMid) : 0.0;
                            Point3d clickedPort = centerWcs + clickedOutDir * collarOffset + crossAxis * supCrossShift;
                            Point3d oppositePort = centerWcs - clickedOutDir * collarOffset + crossAxis * retCrossShift;

                            // Nếu đang chọn hệ RA -> vẽ Hồi ở cạnh click; ngược lại (mặc định SA) -> cạnh click là CẤP
                            bool drawAsSupply = (cfg.SystemType != DuctSystemType.RA);

                            best = new FcuSnapInfo
                            {
                                BlockName = rawName,
                                PortPtWcs = clickedPort,
                                OutDir = clickedOutDir,
                                SystemType = drawAsSupply ? DuctSystemType.SA : DuctSystemType.RA,
                                CollarWidthMm = drawAsSupply ? supW : retW,
                                CollarHeightMm = drawAsSupply ? supH : retH,
                                CollarCenterZMm = fcuElMm + dh * 0.5,
                                IsSupplyFromFcu = drawAsSupply,
                                IsFromPlenum = false,
                                ReturnCollarPtWcs = drawAsSupply ? oppositePort : clickedPort,
                                ReturnOutDir = drawAsSupply ? -clickedOutDir : clickedOutDir,
                                ReturnCollarWMm = retW,
                                ReturnCollarHMm = retH,
                                ReturnBopMm = Math.Round(fcuElMm + dh * 0.5 - retH * 0.5)
                            };
                        }
                    }
                }
            }

            return best;
        }

        private static void InsertFcuCanvasFitting(
            Transaction tr, Database db,
            Point3d insPt, Vector3d dir,
            double wMm, double hMm, double lenMm, double bopMm,
            DuctDesignConfig cfg, string blockName,
            List<ObjectId> createdIds)
        {
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (!bt.Has(blockName)) return;
            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

            BlockReference br = new BlockReference(insPt, bt[blockName]);
            br.Rotation = Math.Atan2(dir.Y, dir.X);
            br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
            br.Layer = SmacnaStandards.GetSystemLayerName(cfg.SystemType);
            ObjectId id = ms.AppendEntity(br);
            tr.AddNewlyCreatedDBObject(br, true);
            createdIds.Add(id);

            DuctMetadata meta = new DuctMetadata
            {
                PartType = "CANVAS",
                SystemCode = SmacnaStandards.GetSystemCode(cfg.SystemType),
                Shape = "RECT",
                W1 = wMm,
                H1 = hMm,
                W2 = wMm,
                H2 = hMm,
                LengthMm = lenMm,
                Flange = "TDC",
                BopMm = bopMm,
                InsulMm = 0.0,
                AreaM2 = 2.0 * (wMm + hMm) * lenMm / 1e6,
                GaugeMm = 0.8
            };
            DuctMetadata.AttachToEntity(tr, db, br, meta);
        }

        private static void InsertFcuSupplyPlenumFitting(
            Transaction tr, Database db,
            Point3d insPt, Vector3d dir,
            double wMm, double hMm, double depthMm, double outWMm, double outHMm, double bopMm,
            string blockName, List<ObjectId> createdIds)
        {
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (!bt.Has(blockName)) return;
            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

            BlockReference br = new BlockReference(insPt, bt[blockName]);
            br.Rotation = Math.Atan2(dir.Y, dir.X);
            br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
            br.Layer = SmacnaStandards.GetSystemLayerName(DuctSystemType.SA);
            ObjectId id = ms.AppendEntity(br);
            tr.AddNewlyCreatedDBObject(br, true);
            createdIds.Add(id);

            DuctMetadata meta = new DuctMetadata
            {
                PartType = "PLENUM_SUP",
                SystemCode = "SA",
                Shape = "RECT",
                W1 = wMm,
                H1 = hMm,
                W2 = outWMm,
                H2 = outHMm,
                LengthMm = depthMm,
                Flange = "TDC",
                BopMm = bopMm,
                InsulMm = 25.0,
                AreaM2 = (2.0 * (wMm + hMm) * depthMm + wMm * hMm) / 1e6,
                GaugeMm = SmacnaStandards.GetSheetThicknessMm(Math.Max(wMm, hMm))
            };
            DuctMetadata.AttachToEntity(tr, db, br, meta);
        }

        private static void InsertFcuPlenumFitting(
            Transaction tr, Database db,
            Point3d insPt, Vector3d dir,
            double wMm, double hMm, double depthMm, double faDiaMm, double bopMm,
            string blockName, List<ObjectId> createdIds)
        {
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (!bt.Has(blockName)) return;
            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

            BlockReference br = new BlockReference(insPt, bt[blockName]);
            br.Rotation = Math.Atan2(dir.Y, dir.X);
            br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
            br.Layer = SmacnaStandards.GetSystemLayerName(DuctSystemType.RA);
            ObjectId id = ms.AppendEntity(br);
            tr.AddNewlyCreatedDBObject(br, true);
            createdIds.Add(id);

            DuctMetadata meta = new DuctMetadata
            {
                PartType = "PLENUM_RET",
                SystemCode = "RA",
                Shape = "RECT",
                W1 = wMm,
                H1 = hMm,
                W2 = faDiaMm,
                H2 = hMm,
                LengthMm = depthMm,
                Flange = "TDC",
                BopMm = bopMm,
                InsulMm = 25.0,
                AreaM2 = (2.0 * (wMm + hMm) * depthMm + wMm * hMm) / 1e6,
                GaugeMm = SmacnaStandards.GetSheetThicknessMm(Math.Max(wMm, hMm))
            };
            DuctMetadata.AttachToEntity(tr, db, br, meta);
        }

        private static MainDuctSnapInfo TryFindNearbyMainDuct(Database db, Point3d pickWcs)
        {
            MainDuctSnapInfo best = null;
            double bestDist = double.MaxValue;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId id in ms)
                {
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead, false) as BlockReference;
                    if (br == null) continue;
                    DuctMetadata meta = DuctMetadata.ReadFromEntity(br);
                    if (meta == null || !string.Equals(meta.PartType, "STRAIGHT", StringComparison.OrdinalIgnoreCase)) continue;

                    double len = Math.Max(100.0, meta.LengthMm);
                    double w = Math.Max(100.0, meta.W1);
                    Vector3d uMain = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0);
                    Vector3d uLeft = new Vector3d(-uMain.Y, uMain.X, 0.0);

                    Vector3d rel = new Point3d(pickWcs.X, pickWcs.Y, 0.0) - new Point3d(br.Position.X, br.Position.Y, 0.0);
                    double s = rel.DotProduct(uMain);
                    double n = Math.Abs(rel.DotProduct(uLeft));

                    // Kiểm tra điểm pick nằm trong phạm vi chiều dài đốt ống & sát thành ống
                    if (s >= -150.0 && s <= len + 150.0 && n <= (w * 0.5 + 260.0))
                    {
                        double edgeGap = Math.Abs(n - w * 0.5);
                        if (edgeGap < bestDist)
                        {
                            bestDist = edgeGap;
                            double clampedS = Clamp(s, 0.0, len);
                            DuctSystemType sys = ActiveConfig.SystemType;
                            DuctSystemType parsed;
                            if (Enum.TryParse<DuctSystemType>(meta.SystemCode, true, out parsed)) sys = parsed;

                            best = new MainDuctSnapInfo
                            {
                                OnAxisPt = new Point3d(br.Position.X, br.Position.Y, 0.0) + uMain * clampedS,
                                MainDir = uMain,
                                MainRot = br.Rotation,
                                MainW = w,
                                MainH = meta.H1 > 0 ? meta.H1 : 250.0,
                                IsMainRound = string.Equals(meta.Shape, "ROUND", StringComparison.OrdinalIgnoreCase),
                                SysType = sys,
                                BopMm = meta.BopMm > 0 ? meta.BopMm : ActiveConfig.BopElevationMm
                            };
                        }
                    }
                }
                tr.Commit();
            }

            return best;
        }

        public static void ExecuteFlexDuctConnection()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            DuctBlockLibraryService.EnsureDuctLayers(db);
            DuctBlockLibraryService.PreloadCoreDuctBlocks(db);
            if (ActiveConfig != null && ActiveConfig.Shape == DuctShape.Rectangular && ActiveConfig.ElbowStyle == DuctElbowStyle.SquareVanes)
            {
                string sqBlkVopl;
                string sqPathVopl = DuctBlockLibraryService.EnsureSquareElbow90Dwg(ActiveConfig.ActivePlanWidthMm, 100.0, out sqBlkVopl);
                DuctBlockLibraryService.EnsureBlockLoaded(db, sqPathVopl, sqBlkVopl);
            }

            PromptDoubleOptions pdoD = new PromptDoubleOptions(string.Format("\n[NTT VOM] Đường kính ống gió mềm ØD (mm) <{0:0}>: ", ActiveConfig.DiameterMm));
            pdoD.DefaultValue = ActiveConfig.DiameterMm;
            pdoD.AllowNegative = false;
            pdoD.AllowZero = false;
            PromptDoubleResult pdrD = ed.GetDouble(pdoD);
            if (pdrD.Status == PromptStatus.Cancel) return;
            double diaMm = pdrD.Status == PromptStatus.OK ? pdrD.Value : pdoD.DefaultValue;
            ActiveConfig.DiameterMm = diaMm;

            // Chọn điểm bắt đầu ống mềm (tự nhận diện nếu click trên/sát ống gió chính VOG)
            PromptPointOptions ppoStart = new PromptPointOptions(string.Format("\n[VOM Ø{0:0}] Chọn điểm bắt đầu ống mềm (click lên ống chính để tự sinh Gót giày): ", diaMm));
            PromptPointResult pprStart = ed.GetPoint(ppoStart);
            if (pprStart.Status != PromptStatus.OK) return;

            Point3d rawStartWcs = pprStart.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            MainDuctSnapInfo snappedMain = TryFindNearbyMainDuct(db, rawStartWcs);
            DuctSystemType activeSys = snappedMain != null ? snappedMain.SysType : ActiveConfig.SystemType;
            double activeBop = snappedMain != null ? snappedMain.BopMm : ActiveConfig.BopElevationMm;
            bool flipShoeDir = false;

            if (snappedMain != null)
            {
                double mainClearH = snappedMain.IsMainRound ? snappedMain.MainW : snappedMain.MainH;
                if (diaMm > mainClearH)
                {
                    ed.WriteMessage(string.Format("\n[VOM] Khóa đường kính ống mềm Ø{0:0} -> Ø{1:0} (không vượt quá H ống chính = {1:0}mm).", diaMm, mainClearH));
                    diaMm = mainClearH;
                }
                // Căn tâm ống mềm trùng tuyệt đối với tâm H của ống chính
                activeBop = snappedMain.BopMm + 0.5 * (mainClearH - diaMm);
                ed.WriteMessage(string.Format("\n[VOM] Đã bắt ống chính {0} {1:0}x{2:0} -> Gót giày tự động (BOP +{3:0}mm đồng tâm H, gõ [F] đảo hướng).",
                    SmacnaStandards.GetSystemDuctPrefix(activeSys), snappedMain.MainW, snappedMain.MainH, activeBop));
            }

            List<Point3d> wcsPts = new List<Point3d>();
            wcsPts.Add(snappedMain != null ? snappedMain.OnAxisPt : rawStartWcs);

            // Vòng lặp Live Jig 360°: hiện trực tiếp ống mềm gân xoắn + Gót giày ShoeTap (nếu từ ống chính)
            while (true)
            {
                FlexDuctLiveJig jig = new FlexDuctLiveJig(wcsPts, diaMm, activeSys, snappedMain, flipShoeDir);
                PromptResult pr = ed.Drag(jig);

                if (pr.Status == PromptStatus.Keyword)
                {
                    string kw = pr.StringResult.ToUpperInvariant();
                    if (kw == "U")
                    {
                        if (wcsPts.Count > 1)
                        {
                            wcsPts.RemoveAt(wcsPts.Count - 1);
                            ed.WriteMessage("\n[VOM] Đã hoàn tác góc vừa click.");
                        }
                        continue;
                    }
                    if (kw == "D")
                    {
                        pdoD.DefaultValue = diaMm;
                        pdrD = ed.GetDouble(pdoD);
                        if (pdrD.Status == PromptStatus.OK)
                        {
                            diaMm = pdrD.Value;
                            ActiveConfig.DiameterMm = diaMm;
                        }
                        continue;
                    }
                    if (kw == "F")
                    {
                        flipShoeDir = !flipShoeDir;
                        ed.WriteMessage("\n[VOM] Đã đảo chiều vát đón gió của Gót giày ShoeTap 45°.");
                        continue;
                    }
                }
                else if (pr.Status == PromptStatus.OK)
                {
                    Point3d nextPt = jig.CurrentPointWcs;
                    if (nextPt.DistanceTo(wcsPts[wcsPts.Count - 1]) >= 40.0)
                    {
                        wcsPts.Add(nextPt);
                    }
                    continue;
                }
                else if (pr.Status == PromptStatus.None || jig.FinishedByEnter)
                {
                    break;
                }
                else
                {
                    return;
                }
            }

            if (wcsPts.Count < 2) return;

            // Tính điểm bắt đầu thực của ống mềm & tự động chọn đúng Block Gót giày theo loại ống chính:
            // - Ống chính Vuông -> Gót giày Vuông-Tròn cho ống mềm (NTT-3D-SHOETAP-VOM-D*)
            // - Ống chính Tròn  -> Gót giày Yên ngựa Tròn-Tròn (NTT-3D-SADDLE45-D*-D*)
            List<Point3d> finalFlexPts = new List<Point3d>(wcsPts);
            Point3d shoeEdgePt = Point3d.Origin;
            double shoeRot = 0.0;
            double shoeScaleY = 1.0;
            bool placeShoeTap = false;
            Duct3DBlockSpec vomShoeSpec = null;

            if (snappedMain != null)
            {
                vomShoeSpec = ResolveMatchingShoeTapSpec(snappedMain.IsMainRound, true, snappedMain.MainW, diaMm, snappedMain.MainH);
                Vector3d uMain = snappedMain.MainDir;
                Vector3d uLeft = new Vector3d(-uMain.Y, uMain.X, 0.0);
                double sideDot = (wcsPts[1] - snappedMain.OnAxisPt).DotProduct(uLeft);
                double sideSign = sideDot >= 0.0 ? 1.0 : -1.0;
                Vector3d branchNormal = uLeft * sideSign;

                shoeEdgePt = snappedMain.OnAxisPt + branchNormal * (snappedMain.MainW * 0.5);
                double neckLen = vomShoeSpec != null ? vomShoeSpec.L : (0.7 * diaMm);
                Point3d shoeOutPt = shoeEdgePt + branchNormal * neckLen;

                shoeRot = flipShoeDir ? (snappedMain.MainRot + Math.PI) : snappedMain.MainRot;
                double effectiveSign = flipShoeDir ? -sideSign : sideSign;
                shoeScaleY = vomShoeSpec != null ? (effectiveSign >= 0.0 ? 1.0 : -1.0) : (effectiveSign * (diaMm / 1000.0));
                placeShoeTap = true;

                finalFlexPts[0] = shoeOutPt;

                if (vomShoeSpec != null)
                {
                    string spPath = Duct3DBlockLibraryService.EnsureSingleSpecDwg(vomShoeSpec);
                    DuctBlockLibraryService.EnsureBlockLoaded(db, spPath, vomShoeSpec.BlockName);
                }
            }

            Point3d origin = finalFlexPts[0];
            List<Point2d> localPts = new List<Point2d>(finalFlexPts.Count);
            for (int i = 0; i < finalFlexPts.Count; i++)
            {
                localPts.Add(new Point2d(finalFlexPts[i].X - origin.X, finalFlexPts[i].Y - origin.Y));
            }

            string flexBlkName;
            double totalLenMm;
            string flexPath = DuctBlockLibraryService.EnsurePolylineFlexDwg(localPts, diaMm, out flexBlkName, out totalLenMm);
            ObjectId btrId = DuctBlockLibraryService.EnsureBlockLoaded(db, flexPath, flexBlkName);
            if (btrId.IsNull) return;

            using (DocumentLock dl = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    string sysLayer = SmacnaStandards.GetSystemLayerName(activeSys);

                    // 1. Chèn đúng Block Gót giày (Vuông-Tròn cho VOM hoặc Yên ngựa Tròn-Tròn)
                    string shoeBlkName = vomShoeSpec != null ? vomShoeSpec.BlockName : DuctBlockLibraryService.BlkRectShoeTap;
                    if (placeShoeTap && bt.Has(shoeBlkName))
                    {
                        BlockReference brShoe = new BlockReference(shoeEdgePt, bt[shoeBlkName]);
                        brShoe.Rotation = shoeRot;
                        brShoe.ScaleFactors = vomShoeSpec != null
                            ? new Scale3d(1.0, shoeScaleY, 1.0)
                            : new Scale3d(diaMm / 1000.0, shoeScaleY, 1.0);
                        brShoe.Layer = sysLayer;
                        ms.AppendEntity(brShoe);
                        tr.AddNewlyCreatedDBObject(brShoe, true);

                        DuctMetadata shoeMeta = new DuctMetadata
                        {
                            PartType = vomShoeSpec != null ? vomShoeSpec.Kind : "SHOETAP",
                            SystemCode = SmacnaStandards.GetSystemCode(activeSys),
                            Shape = snappedMain.IsMainRound ? "ROUND" : "RECT",
                            W1 = diaMm,
                            H1 = diaMm,
                            W2 = snappedMain.MainW,
                            H2 = snappedMain.MainH,
                            LengthMm = vomShoeSpec != null ? vomShoeSpec.L : (0.7 * diaMm),
                            AngleDeg = 45.0,
                            Flange = "C",
                            BopMm = activeBop,
                            AreaM2 = SmacnaStandards.CalcRectAreaM2(diaMm, diaMm, diaMm),
                            GaugeMm = SmacnaStandards.GetSheetThicknessMm(diaMm)
                        };
                        DuctMetadata.AttachToEntity(tr, db, brShoe, shoeMeta);
                    }

                    // 2. Chèn Block Ống gió mềm 360° nối khít từ cổ gót giày
                    BlockReference br = new BlockReference(origin, btrId);
                    br.Rotation = 0.0;
                    br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    br.Layer = sysLayer;
                    ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);

                    DuctMetadata meta = new DuctMetadata
                    {
                        PartType = "FLEX",
                        SystemCode = SmacnaStandards.GetSystemCode(activeSys),
                        Shape = "ROUND",
                        W1 = diaMm,
                        H1 = diaMm,
                        LengthMm = totalLenMm,
                        Flange = "Spiral",
                        BopMm = activeBop
                    };
                    DuctMetadata.AttachToEntity(tr, db, br, meta);

                    // Lưu chuỗi điểm đường cong 360° vào XData để BIM 3D MEP STUDIO dựng trùng khớp 100%
                    AttachFlexCurvePathXData(tr, db, br, finalFlexPts, diaMm);
                    tr.Commit();
                }
            }

            ed.WriteMessage(string.Format("\n[NTT VOM] Đã vẽ xong ống gió mềm Ø{0:0}{1} ({2} điểm uốn, L={3:0}mm).\n",
                diaMm, placeShoeTap ? " + Gót giày ShoeTap 45°" : "", wcsPts.Count, totalLenMm));
        }

        private class FlexDuctLiveJig : DrawJig
        {
            private readonly List<Point3d> _fixedPts;
            private readonly double _diaMm;
            private readonly DuctSystemType _sys;
            private readonly MainDuctSnapInfo _mainSnap;
            private readonly bool _flipShoeDir;
            public Point3d CurrentPointWcs { get; private set; }
            public bool FinishedByEnter { get; private set; }

            public FlexDuctLiveJig(List<Point3d> fixedPts, double diaMm, DuctSystemType sys, MainDuctSnapInfo mainSnap, bool flipShoeDir)
            {
                _fixedPts = fixedPts;
                _diaMm = diaMm;
                _sys = sys;
                _mainSnap = mainSnap;
                _flipShoeDir = flipShoeDir;
                CurrentPointWcs = fixedPts[fixedPts.Count - 1];
                FinishedByEnter = false;
            }

            protected override SamplerStatus Sampler(JigPrompts prompts)
            {
                string promptMsg = _mainSnap != null
                    ? string.Format("\n[VOM Ø{0:0} + Gót giày] Click tạo góc 360° hoặc Enter xong [F-Đảo chiều gót giày/U-Undo/D-Đổi ØD]: ", _diaMm)
                    : string.Format("\n[VOM Ø{0:0}] Click tạo góc 360° hoặc Enter hoàn tất [U-Undo/D-Đổi ØD]: ", _diaMm);
                JigPromptPointOptions jppo = new JigPromptPointOptions(promptMsg);
                jppo.UseBasePoint = true;
                jppo.BasePoint = _fixedPts[_fixedPts.Count - 1];
                jppo.UserInputControls = UserInputControls.Accept3dCoordinates | UserInputControls.NullResponseAccepted;
                if (_mainSnap != null) jppo.Keywords.Add("F", "F", "F-Đảo chiều gót giày");
                jppo.Keywords.Add("U", "U", "U-Undo");
                jppo.Keywords.Add("D", "D", "D-Đổi ØD");

                PromptPointResult ppr = prompts.AcquirePoint(jppo);
                if (ppr.Status == PromptStatus.Keyword) return SamplerStatus.OK;
                if (ppr.Status == PromptStatus.None)
                {
                    FinishedByEnter = true;
                    return SamplerStatus.Cancel;
                }
                if (ppr.Status != PromptStatus.OK) return SamplerStatus.Cancel;

                if (ppr.Value.DistanceTo(CurrentPointWcs) < 2.0) return SamplerStatus.NoChange;
                CurrentPointWcs = ppr.Value;
                return SamplerStatus.OK;
            }

            protected override bool WorldDraw(WorldDraw draw)
            {
                List<Point3d> workPts = new List<Point3d>(_fixedPts);
                if (CurrentPointWcs.DistanceTo(_fixedPts[_fixedPts.Count - 1]) > 15.0)
                {
                    workPts.Add(CurrentPointWcs);
                }
                if (workPts.Count < 2) return true;

                draw.SubEntityTraits.Color = SmacnaStandards.GetSystemColorIndex(_sys);

                // 1. Live Preview Gót giày ShoeTap 45° nếu xuất phát từ ống chính VOG
                if (_mainSnap != null)
                {
                    Vector3d uMain = _mainSnap.MainDir;
                    Vector3d uLeft = new Vector3d(-uMain.Y, uMain.X, 0.0);
                    double sideDot = (workPts[1] - _mainSnap.OnAxisPt).DotProduct(uLeft);
                    double sideSign = sideDot >= 0.0 ? 1.0 : -1.0;
                    Vector3d bNorm = uLeft * sideSign;
                    Vector3d shoeU = _flipShoeDir ? -uMain : uMain;

                    Point3d edgePt = _mainSnap.OnAxisPt + bNorm * (_mainSnap.MainW * 0.5);
                    double s = _diaMm / 1000.0;
                    double neckLen = 0.7 * _diaMm;
                    Point3d shoeOut = edgePt + bNorm * neckLen;

                    Point3d pSlope0 = edgePt - shoeU * (900.0 * s);
                    Point3d pSlope1 = edgePt - shoeU * (500.0 * s) + bNorm * (400.0 * s);
                    Point3d pSlope2 = edgePt - shoeU * (500.0 * s) + bNorm * neckLen;
                    Point3d pStr0 = edgePt + shoeU * (500.0 * s);
                    Point3d pStr1 = edgePt + shoeU * (500.0 * s) + bNorm * neckLen;

                    draw.Geometry.WorldLine(pSlope0, pSlope1);
                    draw.Geometry.WorldLine(pSlope1, pSlope2);
                    draw.Geometry.WorldLine(pStr0, pStr1);
                    draw.Geometry.WorldLine(pSlope0, pStr0);
                    draw.Geometry.WorldLine(pSlope2, pStr1);

                    // Bắt đầu ống mềm live ngay từ mặt bích ra của Gót giày
                    workPts[0] = shoeOut;
                }

                // 2. Live Preview 100% Ống gió mềm gân xoắn lượn sóng thật (Resample đều ~40mm/vòng)
                List<Point2d> raw = new List<Point2d>(workPts.Count);
                for (int i = 0; i < workPts.Count; i++) raw.Add(new Point2d(workPts[i].X, workPts[i].Y));

                List<Point2d> smooth = DuctBlockLibraryService.BuildSmoothFlexCenterline(raw, _diaMm);
                double dummyLen;
                List<Point2d> sampled = DuctBlockLibraryService.ResamplePolylineByStep(
                    smooth, Math.Max(30.0, Math.Min(45.0, _diaMm * 0.22)), out dummyLen);
                if (sampled.Count < 2) return true;

                double halfD = _diaMm * 0.5;
                Point3d prevTop = Point3d.Origin;
                Point3d prevBot = Point3d.Origin;

                for (int i = 0; i < sampled.Count; i++)
                {
                    Vector2d tang = (i == 0) ? (sampled[1] - sampled[0])
                        : ((i == sampled.Count - 1) ? (sampled[i] - sampled[i - 1]) : (sampled[i + 1] - sampled[i - 1]));
                    if (tang.Length < 1e-6) tang = new Vector2d(1.0, 0.0);
                    else tang = tang.GetNormal();

                    Vector2d norm = new Vector2d(-tang.Y, tang.X);
                    double wave = (i == 0 || i == sampled.Count - 1) ? 0.0 : ((i % 2 == 0) ? 7.0 : -5.0);
                    double rOut = halfD + wave;

                    Point3d tPt = new Point3d(sampled[i].X + norm.X * rOut, sampled[i].Y + norm.Y * rOut, 0.0);
                    Point3d bPt = new Point3d(sampled[i].X - norm.X * rOut, sampled[i].Y - norm.Y * rOut, 0.0);

                    if (i > 0)
                    {
                        draw.Geometry.WorldLine(prevTop, tPt);
                        draw.Geometry.WorldLine(prevBot, bPt);
                    }
                    draw.Geometry.WorldLine(bPt, tPt);
                    prevTop = tPt;
                    prevBot = bPt;
                }

                return true;
            }
        }

        #endregion

        #region Core Block Insertion Helpers (100% BlockReference Từ Thư Viện DWG)

        private static void InsertStraightDuctRun(
            Transaction tr, Database db,
            Point3d pStart, Point3d pEnd,
            DuctDesignConfig cfg,
            List<ObjectId> createdIds)
        {
            Vector3d vec = pEnd - pStart;
            double totalLen = vec.Length;
            if (totalLen < 20.0) return;

            Vector3d dir = vec.GetNormal();
            double rot = Math.Atan2(dir.Y, dir.X);
            double planW = cfg.ActivePlanWidthMm;
            double heightMm = cfg.Shape == DuctShape.Round ? cfg.DiameterMm : cfg.HeightMm;
            double maxDim = Math.Max(planW, heightMm);
            double gauge = SmacnaStandards.GetSheetThicknessMm(maxDim);

            string sysLayer = SmacnaStandards.GetSystemLayerName(cfg.SystemType);
            string blkName = cfg.Shape == DuctShape.Round
                ? DuctBlockLibraryService.BlkRoundStraight
                : (cfg.FlangeType == DuctFlangeType.C ? DuctBlockLibraryService.BlkRectStraightC : DuctBlockLibraryService.BlkRectStraightTdc);

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (!bt.Has(blkName)) return;
            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

            // Chia đốt theo chiều dài bích SMACNA chuẩn (hoặc giữ nguyên 1 ống liền nếu bật NoSplitSegments)
            List<double> segLens = new List<double>();
            if (cfg.NoSplitSegments)
            {
                segLens.Add(totalLen);
            }
            else
            {
                double stdLen = Math.Max(500.0, cfg.SegmentLengthMm);
                double rem = totalLen;
                while (rem > stdLen + 120.0)
                {
                    segLens.Add(stdLen);
                    rem -= stdLen;
                }
                if (rem > 10.0) segLens.Add(rem);
            }

            double cursor = 0.0;
            for (int i = 0; i < segLens.Count; i++)
            {
                double dLen = segLens[i];
                Point3d insPt = pStart + dir * cursor;

                BlockReference br = new BlockReference(insPt, bt[blkName]);
                br.Rotation = rot;
                br.ScaleFactors = new Scale3d(dLen / 1000.0, planW / 1000.0, 1.0);
                br.Layer = sysLayer;
                ObjectId id = ms.AppendEntity(br);
                tr.AddNewlyCreatedDBObject(br, true);
                createdIds.Add(id);

                double areaM2 = cfg.Shape == DuctShape.Round
                    ? SmacnaStandards.CalcRoundAreaM2(planW, dLen)
                    : SmacnaStandards.CalcRectAreaM2(planW, heightMm, dLen);
                double insulAreaM2 = 0.0;
                if (cfg.HasInsulation && cfg.InsulationThicknessMm > 0.0)
                {
                    insulAreaM2 = cfg.Shape == DuctShape.Round
                        ? SmacnaStandards.CalcRoundInsulAreaM2(planW, dLen, cfg.InsulationThicknessMm)
                        : SmacnaStandards.CalcRectInsulAreaM2(planW, heightMm, dLen, cfg.InsulationThicknessMm);
                }

                DuctMetadata meta = new DuctMetadata
                {
                    PartType = "STRAIGHT",
                    SystemCode = SmacnaStandards.GetSystemCode(cfg.SystemType),
                    Shape = cfg.Shape == DuctShape.Round ? "ROUND" : "RECT",
                    W1 = planW,
                    H1 = heightMm,
                    W2 = planW,
                    H2 = heightMm,
                    LengthMm = dLen,
                    AngleDeg = 0.0,
                    Flange = cfg.FlangeType.ToString(),
                    BopMm = cfg.BopElevationMm,
                    InsulMm = cfg.HasInsulation ? cfg.InsulationThicknessMm : 0.0,
                    AreaM2 = areaM2,
                    InsulAreaM2 = insulAreaM2,
                    GaugeMm = gauge,
                    FlowCmh = cfg.AirflowCmh
                };
                DuctMetadata.AttachToEntity(tr, db, br, meta);

                // Vỏ bọc bảo ôn dạng Block DWG trên Layer M-HVAC-INSUL (nét đứt rõ ràng)
                if (cfg.HasInsulation && cfg.InsulationThicknessMm > 0.0 && bt.Has(DuctBlockLibraryService.BlkInsulBand))
                {
                    BlockReference brIns = new BlockReference(insPt, bt[DuctBlockLibraryService.BlkInsulBand]);
                    brIns.Rotation = rot;
                    brIns.ScaleFactors = new Scale3d(dLen / 1000.0, (planW + 2.0 * cfg.InsulationThicknessMm) / 1000.0, 1.0);
                    brIns.Layer = DuctBlockLibraryService.LayerInsul;
                    brIns.LinetypeScale = 20.0;
                    ObjectId insId = ms.AppendEntity(brIns);
                    tr.AddNewlyCreatedDBObject(brIns, true);
                    createdIds.Add(insId);
                }

                cursor += dLen;
            }

            // Đường tim ống gió (nét CENTER2 thanh gọn)
            if (cfg.DrawCenterline)
            {
                Line cl = new Line(pStart, pEnd);
                cl.Layer = DuctBlockLibraryService.LayerCenter;
                cl.LinetypeScale = 25.0;
                ObjectId clId = ms.AppendEntity(cl);
                tr.AddNewlyCreatedDBObject(cl, true);
                createdIds.Add(clId);
            }

            // Nhãn kích thước chuẩn mẫu (SAD-500x250 / RAD-500x250) đặt thoáng phía trên thành ống (không bị ô trắng che chữ)
            if (cfg.DrawLabel && totalLen >= 550.0)
            {
                Vector3d nUp = new Vector3d(-dir.Y, dir.X, 0.0);
                if (nUp.Y < -0.01 || (Math.Abs(nUp.Y) <= 0.01 && nUp.X < 0.0)) nUp = -nUp;
                Point3d labelPt = pStart + dir * (totalLen * 0.5) + nUp * (planW * 0.5 + 90.0);
                string prefix = SmacnaStandards.GetSystemDuctPrefix(cfg.SystemType);
                string txt = cfg.ShowBopInLabel
                    ? string.Format("{0}-{1} (BOP +{2:0.00}m)", prefix, cfg.GetSizeText(), cfg.BopElevationMm / 1000.0)
                    : string.Format("{0}-{1}", prefix, cfg.GetSizeText());
                ObjectId lblId = CreateDuctLabel(tr, ms, labelPt, rot, txt);
                createdIds.Add(lblId);
            }
        }

        private static bool IsSquareVaneElbow90(DuctDesignConfig cfg, bool is45)
        {
            return !is45 && cfg != null && cfg.Shape == DuctShape.Rectangular && cfg.ElbowStyle == DuctElbowStyle.SquareVanes;
        }

        private static double GetElbowSetbackMm(DuctDesignConfig cfg, bool is45)
        {
            double planW = cfg.ActivePlanWidthMm;
            if (is45) return planW * Math.Tan(Math.PI / 8.0);
            if (IsSquareVaneElbow90(cfg, false)) return 100.0 + planW * 0.5;
            return planW;
        }

        private static void InsertElbowFitting(
            Transaction tr, Database db,
            Point3d vertex, Vector3d uIn, Vector3d uOut,
            DuctDesignConfig cfg, bool is45,
            List<ObjectId> createdIds)
        {
            double planW = cfg.ActivePlanWidthMm;
            double heightMm = cfg.Shape == DuctShape.Round ? cfg.DiameterMm : cfg.HeightMm;
            double cross = uIn.X * uOut.Y - uIn.Y * uOut.X;
            bool isSqVane = IsSquareVaneElbow90(cfg, is45);
            double setback = GetElbowSetbackMm(cfg, is45);
            double scale = planW / 1000.0;

            // Luôn dùng ScaleFactors DƯƠNG để tránh lỗi lật Arc trong AutoCAD!
            // Rẽ trái (cross >= 0): đặt từ đầu vào theo hướng +uIn.
            // Rẽ phải (cross < 0): đặt ngược từ đầu ra theo hướng -uOut (hình học khít bích 100%).
            Point3d insPt;
            double rot;
            if (cross >= 0.0)
            {
                insPt = vertex - uIn * setback;
                rot = Math.Atan2(uIn.Y, uIn.X);
            }
            else
            {
                insPt = vertex + uOut * setback;
                rot = Math.Atan2(-uOut.Y, -uOut.X);
            }

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            string blkName;
            bool exactOneToOne = false;
            if (cfg.Shape == DuctShape.Round)
            {
                blkName = is45 ? DuctBlockLibraryService.BlkRoundElbow45 : DuctBlockLibraryService.BlkRoundElbow90;
            }
            else if (isSqVane)
            {
                string exactSqBlk = string.Format(CultureInfo.InvariantCulture, "NTT-DUCT-RECT-ELBOW90-SQ-{0:0}", Math.Max(100.0, Math.Round(planW)));
                if (bt.Has(exactSqBlk))
                {
                    blkName = exactSqBlk;
                    exactOneToOne = true;
                }
                else
                {
                    blkName = DuctBlockLibraryService.BlkRectElbow90Vane;
                }
            }
            else
            {
                blkName = is45 ? DuctBlockLibraryService.BlkRectElbow45 : DuctBlockLibraryService.BlkRectElbow90;
            }

            if (!bt.Has(blkName)) return;
            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

            BlockReference br = new BlockReference(insPt, bt[blkName]);
            br.Rotation = rot;
            br.ScaleFactors = exactOneToOne ? new Scale3d(1.0, 1.0, 1.0) : new Scale3d(scale, scale, 1.0);
            br.Layer = SmacnaStandards.GetSystemLayerName(cfg.SystemType);
            ObjectId id = ms.AppendEntity(br);
            tr.AddNewlyCreatedDBObject(br, true);
            createdIds.Add(id);

            double angleDeg = is45 ? 45.0 : 90.0;
            double areaM2 = SmacnaStandards.CalcElbowAreaM2(cfg.Shape, planW, heightMm, angleDeg, cfg.ElbowStyle);
            DuctMetadata meta = new DuctMetadata
            {
                PartType = is45 ? "ELBOW45" : (isSqVane ? "ELBOW90_VANE" : "ELBOW90"),
                SystemCode = SmacnaStandards.GetSystemCode(cfg.SystemType),
                Shape = cfg.Shape == DuctShape.Round ? "ROUND" : "RECT",
                W1 = planW,
                H1 = heightMm,
                W2 = planW,
                H2 = heightMm,
                LengthMm = setback * 2.0,
                AngleDeg = angleDeg,
                Flange = cfg.FlangeType.ToString(),
                BopMm = cfg.BopElevationMm,
                InsulMm = cfg.HasInsulation ? cfg.InsulationThicknessMm : 0.0,
                AreaM2 = areaM2,
                InsulAreaM2 = cfg.HasInsulation ? areaM2 * 1.12 : 0.0,
                GaugeMm = SmacnaStandards.GetSheetThicknessMm(Math.Max(planW, heightMm))
            };
            DuctMetadata.AttachToEntity(tr, db, br, meta);
        }

        private static Point3d InsertReducerFitting(
            Transaction tr, Database db,
            Point3d insPt, Vector3d dir,
            DuctDesignConfig fromCfg, DuctDesignConfig toCfg,
            double transLen, string reducerBlockName,
            List<ObjectId> createdIds)
        {
            double w1 = fromCfg.ActivePlanWidthMm;
            double h1 = fromCfg.Shape == DuctShape.Round ? fromCfg.DiameterMm : fromCfg.HeightMm;
            double w2 = toCfg.ActivePlanWidthMm;
            double h2 = toCfg.Shape == DuctShape.Round ? toCfg.DiameterMm : toCfg.HeightMm;
            double rot = Math.Atan2(dir.Y, dir.X);

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

            if (bt.Has(reducerBlockName))
            {
                BlockReference br = new BlockReference(insPt, bt[reducerBlockName]);
                br.Rotation = rot;
                br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                br.Layer = SmacnaStandards.GetSystemLayerName(toCfg.SystemType);
                ObjectId id = ms.AppendEntity(br);
                tr.AddNewlyCreatedDBObject(br, true);
                createdIds.Add(id);

                double areaM2 = SmacnaStandards.CalcReducerAreaM2(toCfg.Shape, w1, h1, w2, h2, transLen);
                DuctMetadata meta = new DuctMetadata
                {
                    PartType = (fromCfg.Shape != toCfg.Shape) ? "RECT2ROUND" : "REDUCER",
                    SystemCode = SmacnaStandards.GetSystemCode(toCfg.SystemType),
                    Shape = toCfg.Shape == DuctShape.Round ? "ROUND" : "RECT",
                    W1 = w1,
                    H1 = h1,
                    W2 = w2,
                    H2 = h2,
                    LengthMm = transLen,
                    Flange = toCfg.FlangeType.ToString(),
                    BopMm = toCfg.BopElevationMm,
                    InsulMm = toCfg.HasInsulation ? toCfg.InsulationThicknessMm : 0.0,
                    AreaM2 = areaM2,
                    InsulAreaM2 = toCfg.HasInsulation ? areaM2 * 1.12 : 0.0,
                    GaugeMm = SmacnaStandards.GetSheetThicknessMm(Math.Max(Math.Max(w1, h1), Math.Max(w2, h2)))
                };
                DuctMetadata.AttachToEntity(tr, db, br, meta);
            }

            // Tính điểm tim đầu ra của Côn thu (có bù lệch tâm nếu Canh lề Trái/Phải)
            double latShift = 0.0;
            if (toCfg.Justification == DuctJustification.Left) latShift = 0.5 * (w1 - w2);
            else if (toCfg.Justification == DuctJustification.Right) latShift = -0.5 * (w1 - w2);

            Vector3d nLeft = new Vector3d(-dir.Y, dir.X, 0.0);
            return insPt + dir * transLen + nLeft * latShift;
        }

        private static void InsertEndCap(
            Transaction tr, Database db,
            Point3d insPt, Vector3d dir,
            DuctDesignConfig cfg,
            List<ObjectId> createdIds)
        {
            double planW = cfg.ActivePlanWidthMm;
            double heightMm = cfg.Shape == DuctShape.Round ? cfg.DiameterMm : cfg.HeightMm;
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (!bt.Has(DuctBlockLibraryService.BlkEndCap)) return;
            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

            BlockReference br = new BlockReference(insPt, bt[DuctBlockLibraryService.BlkEndCap]);
            br.Rotation = Math.Atan2(dir.Y, dir.X);
            br.ScaleFactors = new Scale3d(1.0, planW / 1000.0, 1.0);
            br.Layer = SmacnaStandards.GetSystemLayerName(cfg.SystemType);
            ObjectId id = ms.AppendEntity(br);
            tr.AddNewlyCreatedDBObject(br, true);
            createdIds.Add(id);

            DuctMetadata meta = new DuctMetadata
            {
                PartType = "ENDCAP",
                SystemCode = SmacnaStandards.GetSystemCode(cfg.SystemType),
                Shape = cfg.Shape == DuctShape.Round ? "ROUND" : "RECT",
                W1 = planW,
                H1 = heightMm,
                LengthMm = 80.0,
                Flange = cfg.FlangeType.ToString(),
                BopMm = cfg.BopElevationMm,
                AreaM2 = (planW * heightMm) / 1000000.0,
                GaugeMm = SmacnaStandards.GetSheetThicknessMm(Math.Max(planW, heightMm))
            };
            DuctMetadata.AttachToEntity(tr, db, br, meta);
        }

        public const string RegAppFlexPath = "NTT_HVAC_FLEX_PTS";

        private static void AttachFlexCurvePathXData(Transaction tr, Database db, Entity ent, List<Point3d> wcsPts, double diaMm)
        {
            if (ent == null || wcsPts == null || wcsPts.Count < 2) return;
            RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!rat.Has(RegAppFlexPath))
            {
                rat.UpgradeOpen();
                RegAppTableRecord rec = new RegAppTableRecord();
                rec.Name = RegAppFlexPath;
                rat.Add(rec);
                tr.AddNewlyCreatedDBObject(rec, true);
            }

            List<Point2d> raw = new List<Point2d>(wcsPts.Count);
            for (int i = 0; i < wcsPts.Count; i++) raw.Add(new Point2d(wcsPts[i].X, wcsPts[i].Y));
            List<Point2d> smooth = DuctBlockLibraryService.BuildSmoothFlexCenterline(raw, diaMm);

            List<TypedValue> tvs = new List<TypedValue>();
            tvs.Add(new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppFlexPath));
            int step = Math.Max(1, smooth.Count / 40);
            for (int i = 0; i < smooth.Count; i += step)
            {
                tvs.Add(new TypedValue((int)DxfCode.ExtendedDataWorldXCoordinate, new Point3d(smooth[i].X, smooth[i].Y, 0.0)));
            }
            if ((smooth.Count - 1) % step != 0)
            {
                Point2d last = smooth[smooth.Count - 1];
                tvs.Add(new TypedValue((int)DxfCode.ExtendedDataWorldXCoordinate, new Point3d(last.X, last.Y, 0.0)));
            }
            ent.XData = new ResultBuffer(tvs.ToArray());
        }

        private static ObjectId CreateDuctLabel(Transaction tr, BlockTableRecord ms, Point3d pos, double rotRad, string text)
        {
            double cleanRot = rotRad;
            while (cleanRot > Math.PI) cleanRot -= 2.0 * Math.PI;
            while (cleanRot <= -Math.PI) cleanRot += 2.0 * Math.PI;
            if (cleanRot > Math.PI * 0.5 || cleanRot <= -Math.PI * 0.5)
            {
                cleanRot += Math.PI;
            }

            MText mt = new MText();
            mt.Location = pos;
            mt.Rotation = cleanRot;
            mt.TextHeight = 105.0;
            mt.Attachment = AttachmentPoint.BottomCenter;
            mt.Contents = text;
            mt.Layer = DuctBlockLibraryService.LayerText;
            ObjectId id = ms.AppendEntity(mt);
            tr.AddNewlyCreatedDBObject(mt, true);
            return id;
        }

        private static void HandleConfigKeyword(Editor ed, DuctDesignConfig cfg, string kw)
        {
            string k = (kw ?? "").ToUpperInvariant();
            if (k == "W")
            {
                PromptDoubleOptions pdo = new PromptDoubleOptions(string.Format("\nNhập chiều rộng ống chữ nhật W (mm) <{0:0}>: ", cfg.WidthMm));
                pdo.DefaultValue = cfg.WidthMm;
                pdo.AllowNegative = false;
                pdo.AllowZero = false;
                PromptDoubleResult r = ed.GetDouble(pdo);
                if (r.Status == PromptStatus.OK)
                {
                    cfg.Shape = DuctShape.Rectangular;
                    cfg.WidthMm = r.Value;
                    cfg.FlangeType = SmacnaStandards.GetRecommendedFlange(Math.Max(cfg.WidthMm, cfg.HeightMm), cfg.Shape);
                }
            }
            else if (k == "H")
            {
                PromptDoubleOptions pdo = new PromptDoubleOptions(string.Format("\nNhập chiều cao ống chữ nhật H (mm) <{0:0}>: ", cfg.HeightMm));
                pdo.DefaultValue = cfg.HeightMm;
                pdo.AllowNegative = false;
                pdo.AllowZero = false;
                PromptDoubleResult r = ed.GetDouble(pdo);
                if (r.Status == PromptStatus.OK)
                {
                    cfg.Shape = DuctShape.Rectangular;
                    cfg.HeightMm = r.Value;
                    cfg.FlangeType = SmacnaStandards.GetRecommendedFlange(Math.Max(cfg.WidthMm, cfg.HeightMm), cfg.Shape);
                }
            }
            else if (k == "D")
            {
                PromptDoubleOptions pdo = new PromptDoubleOptions(string.Format("\nChuyển sang Ống tròn xoắn — Nhập đường kính ØD (mm) <{0:0}>: ", cfg.DiameterMm));
                pdo.DefaultValue = cfg.DiameterMm;
                pdo.AllowNegative = false;
                pdo.AllowZero = false;
                PromptDoubleResult r = ed.GetDouble(pdo);
                if (r.Status == PromptStatus.OK)
                {
                    cfg.Shape = DuctShape.Round;
                    cfg.DiameterMm = r.Value;
                    cfg.FlangeType = DuctFlangeType.Spiral;
                }
            }
            else if (k == "S")
            {
                PromptKeywordOptions pko = new PromptKeywordOptions("\nChọn hệ thống gió [SA/RA/FA/EA/SEA] <SA>: ");
                pko.Keywords.Add("SA");
                pko.Keywords.Add("RA");
                pko.Keywords.Add("FA");
                pko.Keywords.Add("EA");
                pko.Keywords.Add("SEA");
                pko.Keywords.Default = cfg.SystemType.ToString();
                PromptResult r = ed.GetKeywords(pko);
                if (r.Status == PromptStatus.OK)
                {
                    DuctSystemType parsed;
                    if (Enum.TryParse<DuctSystemType>(r.StringResult, true, out parsed))
                    {
                        cfg.SystemType = parsed;
                        cfg.HasInsulation = (parsed == DuctSystemType.SA || parsed == DuctSystemType.RA);
                    }
                }
            }
            else if (k == "J")
            {
                PromptKeywordOptions pko = new PromptKeywordOptions("\nChọn canh lề ống [C-Tim/L-Trái/R-Phải] <C>: ");
                pko.Keywords.Add("C", "C", "C-Tim");
                pko.Keywords.Add("L", "L", "L-Trái");
                pko.Keywords.Add("R", "R", "R-Phải");
                PromptResult r = ed.GetKeywords(pko);
                if (r.Status == PromptStatus.OK)
                {
                    string j = r.StringResult.ToUpperInvariant();
                    cfg.Justification = j == "L" ? DuctJustification.Left : (j == "R" ? DuctJustification.Right : DuctJustification.Center);
                }
            }
            else if (k == "B")
            {
                PromptKeywordOptions pko = new PromptKeywordOptions("\nChọn kiểu bích nối đốt [TDC/C] <TDC>: ");
                pko.Keywords.Add("TDC");
                pko.Keywords.Add("C");
                PromptResult r = ed.GetKeywords(pko);
                if (r.Status == PromptStatus.OK)
                {
                    cfg.FlangeType = r.StringResult.Equals("C", StringComparison.OrdinalIgnoreCase) ? DuctFlangeType.C : DuctFlangeType.TDC;
                }
            }
            else if (k == "E")
            {
                PromptDoubleOptions pdo = new PromptDoubleOptions(string.Format("\nNhập cao độ đáy ống BOP (mm) <{0:0}>: ", cfg.BopElevationMm));
                pdo.DefaultValue = cfg.BopElevationMm;
                PromptDoubleResult r = ed.GetDouble(pdo);
                if (r.Status == PromptStatus.OK) cfg.BopElevationMm = r.Value;
            }
            else if (k == "C")
            {
                cfg.ElbowStyle = cfg.ElbowStyle == DuctElbowStyle.RadiusStandard ? DuctElbowStyle.SquareVanes : DuctElbowStyle.RadiusStandard;
                ed.WriteMessage(string.Format("\n[VOG] Kiểu co 90°: {0}",
                    cfg.ElbowStyle == DuctElbowStyle.SquareVanes ? "Co vuông có cánh hướng dòng" : "Co cong chuẩn SMACNA (R=W)"));
            }
            else if (k == "I")
            {
                cfg.HasInsulation = !cfg.HasInsulation;
                ed.WriteMessage(string.Format("\n[VOG] Bọc bảo ôn ngoài thành ống: {0}", cfg.HasInsulation ? "BẬT" : "TẮT"));
            }
            else if (k == "L")
            {
                cfg.NoSplitSegments = !cfg.NoSplitSegments;
                ed.WriteMessage(string.Format("\n[VOG] Chế độ vẽ ống gió: {0}",
                    cfg.NoSplitSegments ? "KHÔNG CHIA ĐOẠN (Ống liền)" : string.Format("CHIA ĐỐT SMACNA ({0:0}mm)", cfg.SegmentLengthMm)));
            }
            else if (k == "V")
            {
                cfg.AutoInsertFcuCanvas = !cfg.AutoInsertFcuCanvas;
                ed.WriteMessage(string.Format("\n[VOG-FCU] Tự động chèn khớp nối mềm Canvas (150mm): {0}", cfg.AutoInsertFcuCanvas ? "BẬT" : "TẮT"));
            }
            else if (k == "P")
            {
                cfg.AutoInsertFcuPlenum = !cfg.AutoInsertFcuPlenum;
                ed.WriteMessage(string.Format("\n[VOG-FCU] Tự động gắn Hộp gió hồi Plenum (300mm + FA Ø150): {0}", cfg.AutoInsertFcuPlenum ? "BẬT" : "TẮT"));
            }
        }

        private static List<Point3d> ExtractVertices(Entity ent)
        {
            List<Point3d> pts = new List<Point3d>();
            if (ent is Autodesk.AutoCAD.DatabaseServices.Polyline)
            {
                Autodesk.AutoCAD.DatabaseServices.Polyline pl = (Autodesk.AutoCAD.DatabaseServices.Polyline)ent;
                for (int i = 0; i < pl.NumberOfVertices; i++)
                {
                    pts.Add(pl.GetPoint3dAt(i));
                }
            }
            else if (ent is Line)
            {
                Line ln = (Line)ent;
                pts.Add(ln.StartPoint);
                pts.Add(ln.EndPoint);
            }
            return pts;
        }

        private static void EraseIds(Document doc, Database db, List<ObjectId> ids)
        {
            if (ids == null || ids.Count == 0) return;
            using (DocumentLock dl = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EraseIdsInTransaction(tr, ids);
                    tr.Commit();
                }
            }
        }

        private static void EraseIdsInTransaction(Transaction tr, List<ObjectId> ids)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                if (ids[i].IsNull || ids[i].IsErased) continue;
                DBObject obj = tr.GetObject(ids[i], OpenMode.ForWrite, false);
                if (obj != null && !obj.IsErased) obj.Erase(true);
            }
        }

        private static double Clamp(double val, double min, double max)
        {
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }

        #endregion

        #region Live 60 FPS DrawJig Preview

        private class DuctLiveJig : DrawJig
        {
            private readonly Point3d _startWcs;
            private readonly DuctDesignConfig _cfg;
            private bool _isAngleLocked;
            private double _lockedAngleDeg;
            public Point3d CurrentEndPointWcs { get; private set; }

            public DuctLiveJig(Point3d startWcs, DuctDesignConfig cfg)
            {
                _startWcs = startWcs;
                _cfg = cfg;
                CurrentEndPointWcs = startWcs;
            }

            protected override SamplerStatus Sampler(JigPrompts prompts)
            {
                JigPromptPointOptions jppo = new JigPromptPointOptions(
                    string.Format("\n[VOG {0} {1} | {2}] Điểm tiếp theo [W/H/D/S/J/B/E/C/I/L/R-Trục đứng/A-Góc/U/X-Nắp bịt]: ",
                        SmacnaStandards.GetSystemCode(_cfg.SystemType), _cfg.GetSizeText(), MepAngleSnapHelper.GetModeShortLabel()));
                jppo.UseBasePoint = true;
                jppo.BasePoint = _startWcs;
                jppo.UserInputControls = UserInputControls.Accept3dCoordinates | UserInputControls.NullResponseAccepted;
                jppo.Keywords.Add("W", "W", "W-Rộng");
                jppo.Keywords.Add("H", "H", "H-Cao");
                jppo.Keywords.Add("D", "D", "D-Tròn");
                jppo.Keywords.Add("S", "S", "S-Hệ");
                jppo.Keywords.Add("J", "J", "J-Canh lề");
                jppo.Keywords.Add("B", "B", "B-Bích");
                jppo.Keywords.Add("E", "E", "E-BOP");
                jppo.Keywords.Add("C", "C", "C-Co");
                jppo.Keywords.Add("I", "I", "I-Bảo ôn");
                jppo.Keywords.Add("L", "L", "L-Chia đoạn");
                jppo.Keywords.Add("R", "R", "R-Trục đứng");
                jppo.Keywords.Add("A", "A", "A-Góc");
                jppo.Keywords.Add("U", "U", "U-Undo");
                jppo.Keywords.Add("X", "X", "X-Nắp bịt");

                PromptPointResult ppr = prompts.AcquirePoint(jppo);
                if (ppr.Status == PromptStatus.Keyword) return SamplerStatus.OK;
                if (ppr.Status != PromptStatus.OK) return SamplerStatus.Cancel;

                Point3d snapped = MepAngleSnapHelper.SnapPoint(_startWcs, ppr.Value, out _isAngleLocked, out _lockedAngleDeg, false);
                if (snapped.DistanceTo(CurrentEndPointWcs) < 1.0) return SamplerStatus.NoChange;
                CurrentEndPointWcs = snapped;
                return SamplerStatus.OK;
            }

            protected override bool WorldDraw(WorldDraw draw)
            {
                Vector3d vec = CurrentEndPointWcs - _startWcs;
                double len = vec.Length;
                if (len < 10.0) return true;

                Vector3d dir = vec.GetNormal();
                Vector3d nLeft = new Vector3d(-dir.Y, dir.X, 0.0);
                double halfW = _cfg.ActivePlanWidthMm * 0.5;

                // Màu preview theo hệ gió
                draw.SubEntityTraits.Color = SmacnaStandards.GetSystemColorIndex(_cfg.SystemType);

                Point3d p1L = _startWcs + nLeft * halfW;
                Point3d p2L = CurrentEndPointWcs + nLeft * halfW;
                Point3d p1R = _startWcs - nLeft * halfW;
                Point3d p2R = CurrentEndPointWcs - nLeft * halfW;

                draw.Geometry.WorldLine(p1L, p2L);
                draw.Geometry.WorldLine(p1R, p2R);
                draw.Geometry.WorldLine(p1L, p1R);
                draw.Geometry.WorldLine(p2L, p2R);

                // Vạch chia đốt bích preview theo chuẩn SegmentLengthMm (ẩn khi bật Không chia đoạn)
                if (!_cfg.NoSplitSegments)
                {
                    double step = Math.Max(500.0, _cfg.SegmentLengthMm);
                    for (double d = step; d < len - 120.0; d += step)
                    {
                        Point3d c = _startWcs + dir * d;
                        draw.Geometry.WorldLine(c - nLeft * (halfW + 20.0), c + nLeft * (halfW + 20.0));
                    }
                }

                // Vỏ bảo ôn preview (màu xám 8)
                if (_cfg.HasInsulation && _cfg.InsulationThicknessMm > 0.0)
                {
                    draw.SubEntityTraits.Color = 8;
                    double insH = halfW + _cfg.InsulationThicknessMm;
                    draw.Geometry.WorldLine(_startWcs + nLeft * insH, CurrentEndPointWcs + nLeft * insH);
                    draw.Geometry.WorldLine(_startWcs - nLeft * insH, CurrentEndPointWcs - nLeft * insH);
                }

                // Đường tim preview (đỏ nhạt)
                draw.SubEntityTraits.Color = 1;
                draw.Geometry.WorldLine(_startWcs, CurrentEndPointWcs);

                // La bàn khóa góc 8 hướng + nhãn L=... màu xanh lá
                MepAngleSnapHelper.DrawOverlay(draw, _startWcs, CurrentEndPointWcs, halfW, _isAngleLocked, _lockedAngleDeg);

                return true;
            }
        }

        public const string RegAppSlopeZ = "NTT_HVAC_SLOPE_Z";

        private static void AttachSlopeZData(Transaction tr, Database db, Entity ent, string payload)
        {
            if (ent == null || string.IsNullOrEmpty(payload)) return;
            RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!rat.Has(RegAppSlopeZ))
            {
                rat.UpgradeOpen();
                RegAppTableRecord rec = new RegAppTableRecord { Name = RegAppSlopeZ };
                rat.Add(rec);
                tr.AddNewlyCreatedDBObject(rec, true);
            }
            using (ResultBuffer rb = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppSlopeZ),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
            {
                ent.XData = rb;
            }
        }

        /// <summary>
        /// Dựng tuyến Ống Gió SMACNA (Vuông / Tròn / Mềm Flex + Co 90°/45° ngang & đứng + Ống nghiêng 3D
        /// + Đầu nối Vuông→Tròn cuối ống + Gót giày BKVN rẽ nhánh + Trục đứng Riser)
        /// trực tiếp từ BIM 3D MEP STUDIO xuống AutoCAD (100% Block thư viện, không chia đốt nhỏ, không tự chèn Text).
        /// </summary>
        public static bool RouteDuct3DFromStudio(
            List<Point3d> pts3d,
            string ductKind,
            string sysCode,
            double widthMm,
            double heightMm,
            double diaMm,
            out string message,
            string elbowStyleStr = "Radius")
        {
            message = "";
            if (pts3d == null || pts3d.Count < 2)
            {
                message = "Cần ít nhất 2 điểm để vẽ ống gió 3D.";
                return false;
            }

            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                message = "Không có bản vẽ AutoCAD nào đang mở.";
                return false;
            }

            Database db = doc.Database;
            bool isFlex = string.Equals(ductKind, "Flex", StringComparison.OrdinalIgnoreCase);
            bool isRound = string.Equals(ductKind, "Round", StringComparison.OrdinalIgnoreCase) || isFlex;
            bool useSquareVanes = string.Equals(elbowStyleStr, "SquareVanes", StringComparison.OrdinalIgnoreCase);

            DuctSystemType sysType = DuctSystemType.SA;
            string sUp = (sysCode ?? "SA").Trim().ToUpperInvariant();
            if (sUp == "RA") sysType = DuctSystemType.RA;
            else if (sUp == "FA") sysType = DuctSystemType.FA;
            else if (sUp == "EA") sysType = DuctSystemType.EA;
            else if (sUp == "SEA") sysType = DuctSystemType.SEA;

            double wClamped = Math.Max(100.0, widthMm);
            double hClamped = Math.Max(100.0, heightMm);
            double dClamped = Math.Max(100.0, diaMm > 10.0 ? diaMm : widthMm);
            double planW = isRound ? dClamped : wClamped;
            double planH = isRound ? dClamped : hClamped;

            try
            {
                using (DocumentLock dl = doc.LockDocument())
                {
                    DuctBlockLibraryService.EnsureDuctLayers(db);
                    DuctBlockLibraryService.PreloadCoreDuctBlocks(db);
                    if (!isRound && useSquareVanes)
                    {
                        string sqBlk;
                        string sqPath = DuctBlockLibraryService.EnsureSquareElbow90Dwg(planW, 100.0, out sqBlk);
                        DuctBlockLibraryService.EnsureBlockLoaded(db, sqPath, sqBlk);
                    }

                    // Kiểm tra điểm đầu có bắt dính ống gió chính hiện hữu không:
                    // - Cuối ống gió vuông thẳng (|dir . uMain| > 0.72) + nhánh Tròn/Flex -> Đầu nối Vuông→Tròn (RECT2ROUND)
                    // - Rẽ nhánh ngang từ thân ống chính -> Gót giày BKVN 45° (SHOETAP_R2C / SHOETAP_RECT / SADDLE45_ROUND)
                    MainDuctSnapInfo snappedMain = TryFindNearbyMainDuct(db, new Point3d(pts3d[0].X, pts3d[0].Y, 0.0));
                    List<Point3d> workPts = new List<Point3d>(pts3d);
                    Point3d shoeEdgePt = Point3d.Origin;
                    double shoeRot = 0.0;
                    double shoeScaleY = 1.0;
                    bool placeShoeTap = false;
                    bool placeRect2Round = false;
                    Point3d r2rStartPt = Point3d.Origin;
                    double r2rRot = 0.0;
                    double r2rLen = 260.0;
                    Duct3DBlockSpec shoeSpec = null;

                    if (snappedMain != null && workPts.Count >= 2)
                    {
                        Vector3d firstHoriz = new Vector3d(workPts[1].X - workPts[0].X, workPts[1].Y - workPts[0].Y, 0.0);
                        if (firstHoriz.Length > 60.0)
                        {
                            Vector3d uMain = snappedMain.MainDir;
                            double alignDot = firstHoriz.GetNormal().DotProduct(uMain);
                            if (!snappedMain.IsMainRound && isRound && Math.Abs(alignDot) > 0.72)
                            {
                                // Cuối ống gió vuông thẳng -> chèn Đầu nối Vuông → Tròn (RECT2ROUND)
                                Vector3d r2rDir = alignDot >= 0.0 ? uMain : -uMain;
                                r2rStartPt = new Point3d(workPts[0].X, workPts[0].Y, 0.0);
                                r2rRot = Math.Atan2(r2rDir.Y, r2rDir.X);
                                r2rLen = Math.Max(220.0, Math.Min(400.0, snappedMain.MainW * 0.55));
                                Point3d r2rOutPt = r2rStartPt + r2rDir * r2rLen;
                                placeRect2Round = true;
                                workPts[0] = new Point3d(r2rOutPt.X, r2rOutPt.Y, workPts[0].Z);
                            }
                            else
                            {
                                // Rẽ nhánh từ thân ống chính -> Gót giày BKVN 45°
                                shoeSpec = ResolveMatchingShoeTapSpec(snappedMain.IsMainRound, isRound, snappedMain.MainW, planW, snappedMain.MainH);
                                Vector3d uLeft = new Vector3d(-uMain.Y, uMain.X, 0.0);
                                double sideDot = firstHoriz.DotProduct(uLeft);
                                double sideSign = sideDot >= 0.0 ? 1.0 : -1.0;
                                Vector3d branchNormal = uLeft * sideSign;

                                shoeEdgePt = snappedMain.OnAxisPt + branchNormal * (snappedMain.MainW * 0.5);
                                double neckLen = shoeSpec != null ? shoeSpec.L : (0.7 * planW);
                                Point3d shoeOutPt = shoeEdgePt + branchNormal * neckLen;

                                shoeRot = snappedMain.MainRot;
                                shoeScaleY = shoeSpec != null ? (sideSign >= 0.0 ? 1.0 : -1.0) : (sideSign * (planW / 1000.0));
                                placeShoeTap = true;

                                workPts[0] = new Point3d(shoeOutPt.X, shoeOutPt.Y, workPts[0].Z);
                                if (shoeSpec != null)
                                {
                                    string spPath = Duct3DBlockLibraryService.EnsureSingleSpecDwg(shoeSpec);
                                    DuctBlockLibraryService.EnsureBlockLoaded(db, spPath, shoeSpec.BlockName);
                                }
                            }
                        }
                    }

                    string sysLayer = SmacnaStandards.GetSystemLayerName(sysType);

                    if (isFlex)
                    {
                        Point3d origin2d = new Point3d(workPts[0].X, workPts[0].Y, 0.0);
                        List<Point2d> localPts = new List<Point2d>(workPts.Count);
                        double minZ = workPts[0].Z;
                        for (int i = 0; i < workPts.Count; i++)
                        {
                            if (workPts[i].Z < minZ) minZ = workPts[i].Z;
                            localPts.Add(new Point2d(workPts[i].X - origin2d.X, workPts[i].Y - origin2d.Y));
                        }

                        string flexBlkName;
                        double totalLenMm;
                        string flexPath = DuctBlockLibraryService.EnsurePolylineFlexDwg(localPts, dClamped, out flexBlkName, out totalLenMm);
                        ObjectId btrId = DuctBlockLibraryService.EnsureBlockLoaded(db, flexPath, flexBlkName);
                        if (btrId.IsNull)
                        {
                            message = "Không nạp được Block ống gió mềm.";
                            return false;
                        }

                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                            if (placeRect2Round && bt.Has(DuctBlockLibraryService.BlkRect2Round))
                            {
                                BlockReference brR2R = new BlockReference(r2rStartPt, bt[DuctBlockLibraryService.BlkRect2Round]);
                                brR2R.Rotation = r2rRot;
                                brR2R.ScaleFactors = new Scale3d(r2rLen / 1000.0, snappedMain.MainW / 1000.0, 1.0);
                                brR2R.Layer = sysLayer;
                                ms.AppendEntity(brR2R);
                                tr.AddNewlyCreatedDBObject(brR2R, true);

                                DuctMetadata r2rMeta = new DuctMetadata
                                {
                                    PartType = "RECT2ROUND",
                                    SystemCode = SmacnaStandards.GetSystemCode(sysType),
                                    Shape = "RECT",
                                    W1 = snappedMain.MainW,
                                    H1 = snappedMain.MainH,
                                    W2 = dClamped,
                                    H2 = dClamped,
                                    LengthMm = r2rLen,
                                    Flange = "TDC",
                                    BopMm = snappedMain.BopMm
                                };
                                DuctMetadata.AttachToEntity(tr, db, brR2R, r2rMeta);
                            }
                            else if (placeShoeTap)
                            {
                                string shoeBlkName = shoeSpec != null ? shoeSpec.BlockName : DuctBlockLibraryService.BlkRectShoeTap;
                                if (bt.Has(shoeBlkName))
                                {
                                    BlockReference brShoe = new BlockReference(shoeEdgePt, bt[shoeBlkName]);
                                    brShoe.Rotation = shoeRot;
                                    brShoe.ScaleFactors = shoeSpec != null
                                        ? new Scale3d(1.0, shoeScaleY, 1.0)
                                        : new Scale3d(dClamped / 1000.0, shoeScaleY, 1.0);
                                    brShoe.Layer = sysLayer;
                                    ms.AppendEntity(brShoe);
                                    tr.AddNewlyCreatedDBObject(brShoe, true);

                                    DuctMetadata shoeMeta = new DuctMetadata
                                    {
                                        PartType = shoeSpec != null ? shoeSpec.Kind : "SHOETAP",
                                        SystemCode = SmacnaStandards.GetSystemCode(sysType),
                                        Shape = snappedMain.IsMainRound ? "ROUND" : "RECT",
                                        W1 = dClamped,
                                        H1 = dClamped,
                                        W2 = snappedMain.MainW,
                                        H2 = snappedMain.MainH,
                                        LengthMm = shoeSpec != null ? shoeSpec.L : (0.7 * dClamped),
                                        AngleDeg = 45.0,
                                        Flange = "C",
                                        BopMm = workPts[0].Z
                                    };
                                    DuctMetadata.AttachToEntity(tr, db, brShoe, shoeMeta);
                                }
                            }

                            BlockReference br = new BlockReference(origin2d, btrId);
                            br.Rotation = 0.0;
                            br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                            br.Layer = sysLayer;
                            ms.AppendEntity(br);
                            tr.AddNewlyCreatedDBObject(br, true);

                            DuctMetadata meta = new DuctMetadata
                            {
                                PartType = "FLEX",
                                SystemCode = SmacnaStandards.GetSystemCode(sysType),
                                Shape = "ROUND",
                                W1 = dClamped,
                                H1 = dClamped,
                                LengthMm = totalLenMm,
                                Flange = "Spiral",
                                BopMm = minZ
                            };
                            DuctMetadata.AttachToEntity(tr, db, br, meta);
                            AttachFlexCurvePathXData(tr, db, br, workPts, dClamped);
                            tr.Commit();
                        }

                        doc.Editor.UpdateScreen();
                        string connTxt = placeRect2Round ? " + Đầu nối Vuông→Tròn" : (placeShoeTap ? " + Gót giày 45°" : "");
                        message = string.Format("Đã dựng Ống mềm Flex Ø{0:0} ({1}){2}.",
                            dClamped, SmacnaStandards.GetSystemCode(sysType), connTxt);
                        return true;
                    }

                    // Ống gió Vuông / Tròn: 1 đoạn thẳng = 1 Block liền (NoSplitSegments = true), không tự chèn Text
                    DuctDesignConfig cfg = new DuctDesignConfig
                    {
                        SystemType = sysType,
                        Shape = isRound ? DuctShape.Round : DuctShape.Rectangular,
                        WidthMm = wClamped,
                        HeightMm = hClamped,
                        DiameterMm = dClamped,
                        FlangeType = isRound ? DuctFlangeType.Spiral : DuctFlangeType.TDC,
                        SegmentLengthMm = 1110.0,
                        NoSplitSegments = true,
                        Justification = DuctJustification.Center,
                        ElbowStyle = useSquareVanes ? DuctElbowStyle.SquareVanes : DuctElbowStyle.RadiusStandard,
                        BranchStyle = DuctBranchStyle.ShoeTap45,
                        BopElevationMm = workPts[0].Z,
                        HasInsulation = false,
                        DrawLabel = false,
                        DrawCenterline = false,
                        ShowBopInLabel = false
                    };

                    List<ObjectId> createdIds = new List<ObjectId>();
                    int segCount = 0;
                    int riserCount = 0;
                    int elbowCount = 0;
                    int vElbowCount = 0;

                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                        if (placeRect2Round && bt.Has(DuctBlockLibraryService.BlkRect2Round))
                        {
                            BlockReference brR2R = new BlockReference(r2rStartPt, bt[DuctBlockLibraryService.BlkRect2Round]);
                            brR2R.Rotation = r2rRot;
                            brR2R.ScaleFactors = new Scale3d(r2rLen / 1000.0, snappedMain.MainW / 1000.0, 1.0);
                            brR2R.Layer = sysLayer;
                            ms.AppendEntity(brR2R);
                            tr.AddNewlyCreatedDBObject(brR2R, true);

                            DuctMetadata r2rMeta = new DuctMetadata
                            {
                                PartType = "RECT2ROUND",
                                SystemCode = SmacnaStandards.GetSystemCode(sysType),
                                Shape = "RECT",
                                W1 = snappedMain.MainW,
                                H1 = snappedMain.MainH,
                                W2 = planW,
                                H2 = planW,
                                LengthMm = r2rLen,
                                Flange = "TDC",
                                BopMm = snappedMain.BopMm
                            };
                            DuctMetadata.AttachToEntity(tr, db, brR2R, r2rMeta);
                        }
                        else if (placeShoeTap)
                        {
                            string shoeBlkName = shoeSpec != null ? shoeSpec.BlockName : DuctBlockLibraryService.BlkRectShoeTap;
                            if (bt.Has(shoeBlkName))
                            {
                                BlockReference brShoe = new BlockReference(shoeEdgePt, bt[shoeBlkName]);
                                brShoe.Rotation = shoeRot;
                                brShoe.ScaleFactors = shoeSpec != null
                                    ? new Scale3d(1.0, shoeScaleY, 1.0)
                                    : new Scale3d(planW / 1000.0, shoeScaleY, 1.0);
                                brShoe.Layer = sysLayer;
                                ms.AppendEntity(brShoe);
                                tr.AddNewlyCreatedDBObject(brShoe, true);

                                DuctMetadata shoeMeta = new DuctMetadata
                                {
                                    PartType = shoeSpec != null ? shoeSpec.Kind : "SHOETAP",
                                    SystemCode = SmacnaStandards.GetSystemCode(sysType),
                                    Shape = snappedMain.IsMainRound ? "ROUND" : "RECT",
                                    W1 = planW,
                                    H1 = planH,
                                    W2 = snappedMain.MainW,
                                    H2 = snappedMain.MainH,
                                    LengthMm = shoeSpec != null ? shoeSpec.L : (0.7 * planW),
                                    AngleDeg = 45.0,
                                    Flange = cfg.FlangeType.ToString(),
                                    BopMm = workPts[0].Z
                                };
                                DuctMetadata.AttachToEntity(tr, db, brShoe, shoeMeta);
                            }
                        }

                        // Phân loại từng đoạn: 0=Ngang, 1=Đứng, 2=Nghiêng 3D
                        int nSeg = workPts.Count - 1;
                        int[] segType = new int[nSeg];
                        Vector3d[] dirs3d = new Vector3d[nSeg];
                        Vector3d[] hDirs = new Vector3d[nSeg];
                        double[] trimStart3d = new double[nSeg];
                        double[] trimEnd3d = new double[nSeg];

                        for (int i = 0; i < nSeg; i++)
                        {
                            Vector3d dv = workPts[i + 1] - workPts[i];
                            double hLen = Math.Sqrt(dv.X * dv.X + dv.Y * dv.Y);
                            double dz = Math.Abs(dv.Z);
                            double len3 = dv.Length;
                            if (len3 < 30.0)
                            {
                                segType[i] = -1;
                                dirs3d[i] = new Vector3d(0.0, 0.0, 0.0);
                                hDirs[i] = new Vector3d(0.0, 0.0, 0.0);
                            }
                            else if (dz >= 40.0 && hLen < 60.0)
                            {
                                segType[i] = 1; // Trục đứng
                                dirs3d[i] = new Vector3d(0.0, 0.0, dv.Z >= 0.0 ? 1.0 : -1.0);
                                hDirs[i] = new Vector3d(0.0, 0.0, 0.0);
                            }
                            else if (dz >= 40.0 && hLen >= 60.0)
                            {
                                segType[i] = 2; // Ống nghiêng 3D
                                dirs3d[i] = dv / len3;
                                hDirs[i] = new Vector3d(dv.X / hLen, dv.Y / hLen, 0.0);
                            }
                            else
                            {
                                segType[i] = 0; // Ống ngang
                                dirs3d[i] = new Vector3d(dv.X / hLen, dv.Y / hLen, 0.0);
                                hDirs[i] = dirs3d[i];
                            }
                        }

                        // Chèn Co ngang (90°/45°) và Co đứng / Co lơi đứng 45° tại các đỉnh giao nhau
                        double rInVert = Math.Max(80.0, planH * 0.35);
                        double rMidVert = rInVert + planH * 0.5;

                        for (int i = 0; i < nSeg - 1; i++)
                        {
                            if (segType[i] < 0 || segType[i + 1] < 0) continue;

                            if (segType[i] == 0 && segType[i + 1] == 0)
                            {
                                // Chuyển hướng ngang: Co 90° (bo tròn / vuông có lá) hoặc Co lơi 45°
                                double dot = Math.Max(-1.0, Math.Min(1.0, hDirs[i].DotProduct(hDirs[i + 1])));
                                double turnDeg = Math.Acos(dot) * 180.0 / Math.PI;
                                if (turnDeg >= 22.0 && turnDeg <= 125.0)
                                {
                                    bool is45 = turnDeg < 67.5;
                                    double sb = GetElbowSetbackMm(cfg, is45);
                                    trimEnd3d[i] = sb;
                                    trimStart3d[i + 1] = sb;
                                    cfg.BopElevationMm = workPts[i + 1].Z;
                                    Point3d v2d = new Point3d(workPts[i + 1].X, workPts[i + 1].Y, 0.0);
                                    InsertElbowFitting(tr, db, v2d, hDirs[i], hDirs[i + 1], cfg, is45, createdIds);
                                    elbowCount++;
                                }
                            }
                            else
                            {
                                // Chuyển hướng đứng hoặc nghiêng (Ngang<->Đứng, Ngang<->Nghiêng, Đứng<->Nghiêng)
                                double dot3 = Math.Max(-1.0, Math.Min(1.0, dirs3d[i].DotProduct(dirs3d[i + 1])));
                                double turnRad = Math.Acos(dot3);
                                double turnDeg = turnRad * 180.0 / Math.PI;
                                if (turnDeg >= 15.0 && turnDeg <= 125.0)
                                {
                                    bool isV45 = turnDeg < 67.5;
                                    double vSb = rMidVert * Math.Tan(turnRad * 0.5);
                                    trimEnd3d[i] = vSb;
                                    trimStart3d[i + 1] = vSb;

                                    if (bt.Has(DuctBlockLibraryService.BlkRiserShaft))
                                    {
                                        Point3d vPt = workPts[i + 1];
                                        BlockReference brV = new BlockReference(new Point3d(vPt.X, vPt.Y, 0.0), bt[DuctBlockLibraryService.BlkRiserShaft]);
                                        Vector3d refH = hDirs[i].Length > 0.5 ? hDirs[i] : (hDirs[i + 1].Length > 0.5 ? hDirs[i + 1] : Vector3d.XAxis);
                                        brV.Rotation = Math.Atan2(refH.Y, refH.X);
                                        brV.ScaleFactors = new Scale3d(Math.Max(0.1, vSb / 500.0), planW / 1000.0, 1.0);
                                        brV.Layer = sysLayer;
                                        ms.AppendEntity(brV);
                                        tr.AddNewlyCreatedDBObject(brV, true);

                                        DuctMetadata vMeta = new DuctMetadata
                                        {
                                            PartType = isV45 ? "VERT_ELBOW45" : "VERT_ELBOW90",
                                            SystemCode = SmacnaStandards.GetSystemCode(sysType),
                                            Shape = isRound ? "ROUND" : "RECT",
                                            W1 = planW,
                                            H1 = planH,
                                            W2 = planW,
                                            H2 = planH,
                                            LengthMm = vSb,
                                            AngleDeg = turnDeg,
                                            Flange = cfg.FlangeType.ToString(),
                                            BopMm = vPt.Z
                                        };
                                        DuctMetadata.AttachToEntity(tr, db, brV, vMeta);
                                        string slopePayload = string.Format(CultureInfo.InvariantCulture,
                                            "{0:0.####}|{1:0.####}|{2:0.####}|{3:0.####}|{4:0.####}|{5:0.####}|{6:0.##}|{7}",
                                            dirs3d[i].X, dirs3d[i].Y, dirs3d[i].Z,
                                            dirs3d[i + 1].X, dirs3d[i + 1].Y, dirs3d[i + 1].Z,
                                            rInVert, useSquareVanes && !isV45 ? "SQ" : "RAD");
                                        AttachSlopeZData(tr, db, brV, slopePayload);
                                        vElbowCount++;
                                    }
                                }
                            }
                        }

                        // Dựng từng đoạn thẳng ngang / đứng / nghiêng 3D sau khi đã trừ setback chuẩn
                        for (int i = 0; i < nSeg; i++)
                        {
                            if (segType[i] < 0) continue;
                            Point3d p1 = workPts[i] + dirs3d[i] * trimStart3d[i];
                            Point3d p2 = workPts[i + 1] - dirs3d[i] * trimEnd3d[i];
                            if ((p2 - p1).DotProduct(dirs3d[i]) < 25.0) continue;

                            if (segType[i] == 1)
                            {
                                double dz = Math.Abs(p2.Z - p1.Z);
                                double zMin = Math.Min(p1.Z, p2.Z);
                                if (bt.Has(DuctBlockLibraryService.BlkRiserShaft))
                                {
                                    // Căn hướng xoay trục đứng trùng hướng ống ngang liền kề để khớp mặt W x H 100%!
                                    Vector3d refH = (i > 0 && hDirs[i - 1].Length > 0.5)
                                        ? hDirs[i - 1]
                                        : ((i + 1 < nSeg && hDirs[i + 1].Length > 0.5) ? hDirs[i + 1] : Vector3d.XAxis);
                                    double rRot = Math.Atan2(refH.Y, refH.X);

                                    BlockReference brR = new BlockReference(new Point3d(p1.X, p1.Y, 0.0), bt[DuctBlockLibraryService.BlkRiserShaft]);
                                    brR.Rotation = rRot;
                                    brR.ScaleFactors = new Scale3d(planH / 1000.0, planW / 1000.0, 1.0);
                                    brR.Layer = sysLayer;
                                    ms.AppendEntity(brR);
                                    tr.AddNewlyCreatedDBObject(brR, true);

                                    DuctMetadata rMeta = new DuctMetadata
                                    {
                                        PartType = "RISER",
                                        SystemCode = SmacnaStandards.GetSystemCode(sysType),
                                        Shape = isRound ? "ROUND" : "RECT",
                                        W1 = planH,
                                        H1 = planW,
                                        W2 = planH,
                                        H2 = planW,
                                        LengthMm = dz,
                                        Flange = cfg.FlangeType.ToString(),
                                        BopMm = zMin
                                    };
                                    DuctMetadata.AttachToEntity(tr, db, brR, rMeta);
                                    riserCount++;
                                }
                            }
                            else if (segType[i] == 2)
                            {
                                // Đoạn ống nghiêng 3D (SLOPED): lưu Z1|Z2 vào XData NTT_HVAC_SLOPE_Z
                                Point3d a2d = new Point3d(p1.X, p1.Y, 0.0);
                                Point3d b2d = new Point3d(p2.X, p2.Y, 0.0);
                                double hLen = a2d.DistanceTo(b2d);
                                if (hLen >= 25.0)
                                {
                                    string blkStraight = isRound
                                        ? DuctBlockLibraryService.BlkRoundStraight
                                        : (cfg.FlangeType == DuctFlangeType.TDC ? DuctBlockLibraryService.BlkRectStraightTdc : DuctBlockLibraryService.BlkRectStraightC);
                                    if (bt.Has(blkStraight))
                                    {
                                        BlockReference brSl = new BlockReference(a2d, bt[blkStraight]);
                                        brSl.Rotation = Math.Atan2(b2d.Y - a2d.Y, b2d.X - a2d.X);
                                        brSl.ScaleFactors = new Scale3d(hLen / 1000.0, planW / 1000.0, 1.0);
                                        brSl.Layer = sysLayer;
                                        ms.AppendEntity(brSl);
                                        tr.AddNewlyCreatedDBObject(brSl, true);

                                        DuctMetadata slMeta = new DuctMetadata
                                        {
                                            PartType = "SLOPED",
                                            SystemCode = SmacnaStandards.GetSystemCode(sysType),
                                            Shape = isRound ? "ROUND" : "RECT",
                                            W1 = planW,
                                            H1 = planH,
                                            W2 = planW,
                                            H2 = planH,
                                            LengthMm = hLen,
                                            Flange = cfg.FlangeType.ToString(),
                                            BopMm = p1.Z
                                        };
                                        DuctMetadata.AttachToEntity(tr, db, brSl, slMeta);
                                        AttachSlopeZData(tr, db, brSl, string.Format(CultureInfo.InvariantCulture, "{0:0.##}|{1:0.##}", p1.Z, p2.Z));
                                        segCount++;
                                    }
                                }
                            }
                            else
                            {
                                Point3d a2d = new Point3d(p1.X, p1.Y, 0.0);
                                Point3d b2d = new Point3d(p2.X, p2.Y, 0.0);
                                cfg.BopElevationMm = p1.Z;
                                InsertStraightDuctRun(tr, db, a2d, b2d, cfg, createdIds);
                                segCount++;
                            }
                        }

                        tr.Commit();
                    }

                    doc.Editor.UpdateScreen();
                    string connInfo = placeRect2Round ? ", + Đầu nối Vuông→Tròn" : (placeShoeTap ? ", + Gót giày 45°" : "");
                    message = string.Format("Đã dựng Ống gió {0} {1} ({2} đoạn, {3} co ngang, {4} co đứng/lơi, {5} trục đứng{6}).",
                        SmacnaStandards.GetSystemCode(sysType),
                        isRound ? ("Ø" + dClamped.ToString("0")) : (wClamped.ToString("0") + "x" + hClamped.ToString("0")),
                        segCount, elbowCount, vElbowCount, riserCount, connInfo);
                    return true;
                }
            }
            catch (System.Exception ex)
            {
                message = "Lỗi dựng ống gió 3D: " + ex.Message;
                return false;
            }
        }

        #endregion
    }
}
