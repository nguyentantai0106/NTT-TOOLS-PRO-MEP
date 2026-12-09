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
            if (initialStartPoint.HasValue)
            {
                currentPt = initialStartPoint.Value;
            }
            else
            {
                PromptPointOptions ppo = new PromptPointOptions("\nChọn điểm bắt đầu tuyến ống gió (click lên ống chính để tự sinh Gót giày) [W/H/D/S/J/B/E/I]: ");
                ppo.Keywords.Add("W", "W", "W-Rộng");
                ppo.Keywords.Add("H", "H", "H-Cao");
                ppo.Keywords.Add("D", "D", "D-Tròn");
                ppo.Keywords.Add("S", "S", "S-Hệ");
                ppo.Keywords.Add("J", "J", "J-Canh lề");
                ppo.Keywords.Add("B", "B", "B-Bích");
                ppo.Keywords.Add("E", "E", "E-BOP");
                ppo.Keywords.Add("C", "C", "C-Kiểu Co");
                ppo.Keywords.Add("I", "I", "I-Bảo ôn");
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

                // Tự động kiểm tra nếu điểm bắt đầu nằm trên/sát ống gió chính -> chuẩn bị tự sinh Gót giày & khóa đồng tâm H!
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

            Vector3d? prevDir = initialDirection;
            DuctDesignConfig prevCfg = cfg.Clone();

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
                    break;
                }

                Point3d targetPt = jig.CurrentEndPointWcs;
                Vector3d rawVec = targetPt - currentPt;
                double dist = rawVec.Length;
                if (dist < 50.0) continue;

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

            // Chia đốt theo chiều dài bích SMACNA chuẩn (1110 / 1180 / 1200mm)
            double stdLen = Math.Max(500.0, cfg.SegmentLengthMm);
            List<double> segLens = new List<double>();
            double rem = totalLen;
            while (rem > stdLen + 120.0)
            {
                segLens.Add(stdLen);
                rem -= stdLen;
            }
            if (rem > 10.0) segLens.Add(rem);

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
                    string.Format("\n[VOG {0} {1}] Điểm tiếp theo [W/H/D/S/J/B/E/C/I/U/X-Nắp bịt]: ",
                        SmacnaStandards.GetSystemCode(_cfg.SystemType), _cfg.GetSizeText()));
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
                jppo.Keywords.Add("U", "U", "U-Undo");
                jppo.Keywords.Add("X", "X", "X-Nắp bịt");

                PromptPointResult ppr = prompts.AcquirePoint(jppo);
                if (ppr.Status == PromptStatus.Keyword) return SamplerStatus.OK;
                if (ppr.Status != PromptStatus.OK) return SamplerStatus.Cancel;

                if (ppr.Value.DistanceTo(CurrentEndPointWcs) < 1.0) return SamplerStatus.NoChange;
                CurrentEndPointWcs = ppr.Value;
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

                // Vạch chia đốt bích preview theo chuẩn SegmentLengthMm
                double step = Math.Max(500.0, _cfg.SegmentLengthMm);
                for (double d = step; d < len - 120.0; d += step)
                {
                    Point3d c = _startWcs + dir * d;
                    draw.Geometry.WorldLine(c - nLeft * (halfW + 20.0), c + nLeft * (halfW + 20.0));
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

                return true;
            }
        }

        #endregion
    }
}
