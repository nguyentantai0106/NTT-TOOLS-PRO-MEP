using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;
using TaiAiAddin.Views;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Engine sinh Block DWG Hybrid 2D+3D (Layer "0" + Solid3d "NTT_3D_LOD300") cho Bộ 3 Chạc Ba Ống Gió
    /// có kích thước 3 nhánh độc lập (W1xH1, W2xH2, W3xH3 / D1, D2, D3) và lệnh VTE (Chèn mới / Sửa trực tiếp).
    /// </summary>
    public static class DuctParametricTeeService
    {
        public static DuctTeeParams LastParams = new DuctTeeParams();

        public static void ExecuteParametricTeeCommand()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            try
            {
                DuctBlockLibraryService.EnsureDuctLayers(db);

                // Đồng bộ hệ & cao độ mặc định từ ActiveConfig của VOG nếu chưa sửa
                DuctTeeParams initParams = LastParams.Clone();
                if (DuctDrawingService.ActiveConfig != null)
                {
                    initParams.SystemType = DuctDrawingService.ActiveConfig.SystemType;
                    initParams.BopMm = DuctDrawingService.ActiveConfig.BopElevationMm;
                }

                ObjectId editTargetId = ObjectId.Null;

                // Nếu kỹ sư đã chọn sẵn 1 Block Chạc ba trên CAD trước khi gõ VTE -> Tự nạp vào chế độ Sửa!
                PromptSelectionResult implied = ed.SelectImplied();
                if (implied.Status == PromptStatus.OK && implied.Value != null && implied.Value.Count == 1)
                {
                    ObjectId candId = implied.Value[0].ObjectId;
                    DuctTeeParams loaded;
                    if (TryReadTeeFromObjectId(db, candId, out loaded))
                    {
                        initParams = loaded;
                        editTargetId = candId;
                    }
                }

                while (true)
                {
                    DuctParametricTeeDialog dlg = new DuctParametricTeeDialog(initParams, !editTargetId.IsNull);
                    bool? res = Application.ShowModalWindow(dlg);
                    if (res != true) return;

                    if (dlg.RequestedPickExisting)
                    {
                        PromptEntityOptions peo = new PromptEntityOptions("\nChọn Block Chạc ba ống gió (VTE) trên bản vẽ để chỉnh sửa: ");
                        peo.SetRejectMessage("\nĐối tượng chọn phải là Block Chạc ba ống gió (VTE).");
                        peo.AddAllowedClass(typeof(BlockReference), true);
                        PromptEntityResult per = ed.GetEntity(peo);
                        if (per.Status == PromptStatus.OK)
                        {
                            DuctTeeParams pickedParams;
                            if (TryReadTeeFromObjectId(db, per.ObjectId, out pickedParams))
                            {
                                initParams = pickedParams;
                                editTargetId = per.ObjectId;
                                ed.WriteMessage("\n[VTE] Đã nạp tham số 3 nhánh từ Block đã chọn. Chỉnh sửa và bấm Cập nhật!");
                            }
                            else
                            {
                                ed.WriteMessage("\n[VTE] Block vừa chọn không phải Chạc ba tham số (NTT_HVAC_TEE).");
                            }
                        }
                        continue;
                    }

                    DuctTeeParams chosen = dlg.ResultParams;
                    if (chosen == null) return;
                    chosen.Normalize();
                    LastParams = chosen.Clone();

                    // Preload file Block DWG Hybrid 2D+3D TRƯỚC Transaction (chống eWrongDatabase)
                    string blkName;
                    string dwgPath = EnsureParametricTeeDwg(chosen, out blkName);
                    DuctBlockLibraryService.EnsureBlockLoaded(db, dwgPath, blkName);

                    if (!editTargetId.IsNull && dlg.ApplyToExisting)
                    {
                        UpdateExistingTeeBlock(doc, db, editTargetId, blkName, chosen);
                        ed.WriteMessage(string.Format("\n[VTE] Đã cập nhật trực tiếp Block {0} tại chỗ (giữ nguyên vị trí & góc xoay).\n", blkName));
                        return;
                    }

                    // Chế độ Chèn mới: chọn điểm đặt + hướng xoay (hỗ trợ lật trái/phải ngay lúc đặt)
                    PromptPointOptions ppo = new PromptPointOptions("\nChọn điểm đặt cửa vào chính (W1/D1) của Chạc ba: ");
                    ppo.AllowNone = false;
                    PromptPointResult ppr = ed.GetPoint(ppo);
                    if (ppr.Status != PromptStatus.OK) return;
                    Point3d insPt = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);

                    PromptAngleOptions pao = new PromptAngleOptions("\nChọn hướng dòng gió vào (+X) hoặc nhập góc xoay <0>: ");
                    pao.BasePoint = ppr.Value;
                    pao.UseBasePoint = true;
                    pao.DefaultValue = 0.0;
                    pao.AllowNone = true;
                    PromptDoubleResult par = ed.GetAngle(pao);
                    if (par.Status == PromptStatus.Cancel) return;
                    double rot = par.Status == PromptStatus.OK ? par.Value : 0.0;

                    InsertNewTeeBlock(doc, db, insPt, rot, blkName, chosen);
                    ed.WriteMessage(string.Format("\n[VTE] Đã chèn Block Chạc ba Hybrid 2D+3D: {0} (BOP +{1:0}mm).\n", blkName, chosen.BopMm));
                    return;
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage("\n[NTT VTE] Lỗi thực thi: " + ex.Message + "\n");
            }
        }

        private static bool TryReadTeeFromObjectId(Database db, ObjectId id, out DuctTeeParams result)
        {
            result = null;
            if (id.IsNull) return false;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                Entity ent = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                if (ent != null)
                {
                    DuctTeeParams p = DuctTeeParams.ReadFromEntity(ent);
                    if (p != null)
                    {
                        DuctMetadata meta = DuctMetadata.ReadFromEntity(ent);
                        if (meta != null)
                        {
                            if (meta.BopMm > 1.0) p.BopMm = meta.BopMm;
                            if (!string.IsNullOrEmpty(meta.SystemCode))
                                p.SystemType = ParseSystemCode(meta.SystemCode);
                        }
                        result = p;
                        tr.Commit();
                        return true;
                    }
                }
                tr.Commit();
            }
            return false;
        }

        private static DuctSystemType ParseSystemCode(string code)
        {
            string c = (code ?? "").Trim().ToUpperInvariant();
            if (c == "RA" || c == "RAD") return DuctSystemType.RA;
            if (c == "FA" || c == "FAD") return DuctSystemType.FA;
            if (c == "EA" || c == "EAD") return DuctSystemType.EA;
            if (c == "SEA" || c == "SEAD") return DuctSystemType.SEA;
            return DuctSystemType.SA;
        }

        private static void InsertNewTeeBlock(Document doc, Database db, Point3d insPt, double rot, string blkName, DuctTeeParams p)
        {
            using (DocumentLock dl = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    if (!bt.Has(blkName)) { tr.Commit(); return; }
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    BlockReference br = new BlockReference(insPt, bt[blkName]);
                    br.Rotation = rot;
                    br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    br.Layer = SmacnaStandards.GetSystemLayerName(p.SystemType);
                    ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);

                    AttachAllTeeMetadata(tr, db, br, p);
                    tr.Commit();
                }
            }
        }

        private static void UpdateExistingTeeBlock(Document doc, Database db, ObjectId targetId, string blkName, DuctTeeParams p)
        {
            using (DocumentLock dl = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    if (!bt.Has(blkName)) { tr.Commit(); return; }
                    BlockReference oldBr = tr.GetObject(targetId, OpenMode.ForWrite, false) as BlockReference;
                    if (oldBr == null) { tr.Commit(); return; }

                    Point3d pos = oldBr.Position;
                    double rot = oldBr.Rotation;
                    BlockTableRecord owner = (BlockTableRecord)tr.GetObject(oldBr.OwnerId, OpenMode.ForWrite);

                    BlockReference newBr = new BlockReference(pos, bt[blkName]);
                    newBr.Rotation = rot;
                    newBr.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    newBr.Layer = SmacnaStandards.GetSystemLayerName(p.SystemType);
                    owner.AppendEntity(newBr);
                    tr.AddNewlyCreatedDBObject(newBr, true);

                    AttachAllTeeMetadata(tr, db, newBr, p);
                    oldBr.Erase(true);
                    tr.Commit();
                }
            }
        }

        private static void AttachAllTeeMetadata(Transaction tr, Database db, Entity ent, DuctTeeParams p)
        {
            string partType = p.Style == DuctTeeStyle.PantsWye1 ? "TEE_PANTS1"
                            : (p.Style == DuctTeeStyle.RadiusBranchTee2 ? "TEE_RAD2" : "WYE45_ROUND");
            double estLen = p.Style == DuctTeeStyle.PantsWye1
                ? (p.CollarLen * 2.0 + p.InnerRadius + Math.Max(p.W2, p.W3))
                : p.MainLen;
            double areaM2 = p.Style == DuctTeeStyle.RoundLateralWye45
                ? (SmacnaStandards.CalcRoundAreaM2(p.W1, p.MainLen) + SmacnaStandards.CalcRoundAreaM2(p.W3, p.BranchLen))
                : (SmacnaStandards.CalcRectAreaM2(p.W1, p.H1, estLen) * 1.15);

            DuctMetadata meta = new DuctMetadata
            {
                PartType = partType,
                SystemCode = SmacnaStandards.GetSystemCode(p.SystemType),
                Shape = p.Style == DuctTeeStyle.RoundLateralWye45 ? "ROUND" : "RECT",
                W1 = p.W1,
                H1 = p.H1,
                W2 = p.W2,
                H2 = p.H2,
                LengthMm = estLen,
                AngleDeg = p.Style == DuctTeeStyle.RoundLateralWye45 ? 45.0 : 90.0,
                Flange = p.Style == DuctTeeStyle.RoundLateralWye45 ? "Spiral" : "TDC",
                BopMm = p.BopMm,
                AreaM2 = areaM2,
                GaugeMm = SmacnaStandards.GetSheetThicknessMm(Math.Max(p.W1, p.H1))
            };
            DuctMetadata.AttachToEntity(tr, db, ent, meta);
            DuctTeeParams.AttachToEntity(tr, db, ent, p);
        }

        /// <summary>
        /// Sinh (hoặc lấy lại) file DWG Hybrid 2D+3D đúng 1:1 mm tại Thư Viện\DHKK\Ong gio 3D\02_Co_Cut_ReNhanh\Fittings\.
        /// </summary>
        public static string EnsureParametricTeeDwg(DuctTeeParams p, out string blockName)
        {
            p.Normalize();
            string tag = ComputeShortHash(p.Serialize());
            string prefix = p.Style == DuctTeeStyle.PantsWye1 ? "NTT-3D-TEE1"
                          : (p.Style == DuctTeeStyle.RadiusBranchTee2 ? "NTT-3D-TEE2" : "NTT-3D-WYER");
            blockName = string.Format(CultureInfo.InvariantCulture, "{0}-{1:0}x{2:0}-{3}", prefix, p.W1, p.H1, tag);

            string folder = Path.Combine(Duct3DBlockLibraryService.Get3DLibraryRoot(), "02_Co_Cut_ReNhanh", "Fittings");
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, blockName + ".dwg");

            if (!File.Exists(path))
            {
                using (Database db = new Database(true, true))
                {
                    Database prevDb = HostApplicationServices.WorkingDatabase;
                    HostApplicationServices.WorkingDatabase = db;
                    try
                    {
                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            EnsureLayer(tr, db, Duct3DBlockLibraryService.Layer3D, 9);
                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                            if (p.Style == DuctTeeStyle.PantsWye1)
                                BuildPantsWye1Geometry(tr, ms, p);
                            else if (p.Style == DuctTeeStyle.RadiusBranchTee2)
                                BuildRadiusBranchTee2Geometry(tr, ms, p);
                            else
                                BuildRoundLateralWye45Geometry(tr, ms, p);

                            tr.Commit();
                        }
                        db.SaveAs(path, DwgVersion.Current);
                    }
                    finally
                    {
                        HostApplicationServices.WorkingDatabase = prevDb;
                    }
                }
            }
            return path;
        }

        // =========================================================================
        // KIỂU 1: CHẠC BA KIỂU 1 (TÊ QUẦN 2 NHÁNH CONG ĐỘC LẬP W1xH1 -> W2xH2 + W3xH3)
        // =========================================================================
        private static void BuildPantsWye1Geometry(Transaction tr, BlockTableRecord ms, DuctTeeParams p)
        {
            double w1 = p.W1, h1 = p.H1;
            double w2 = p.W2, h2 = p.H2; // Nhánh phải (-Y)
            double w3 = p.W3, h3 = p.H3; // Nhánh trái (+Y)
            double r = p.InnerRadius;
            double col = p.CollarLen;
            double hw1 = w1 * 0.5;
            double flg = 22.0;

            double ySplit = -hw1 + w1 * (w2 / Math.Max(1.0, w2 + w3));
            double yOutR = -(hw1 + r + col);
            double yOutL = +(hw1 + r + col);

            // 1. Lấy mẫu 2D + Polygon 3D cho Nhánh Phải (-Y, rộng W2)
            List<Point2d> rInner = SampleArc2D(col, -hw1 - r, r, Math.PI * 0.5, 0.0, 12);
            List<Point2d> rOuter = SampleCubic2D(
                new Point2d(col, ySplit),
                new Point2d(col + (r + w2) * 0.62, ySplit),
                new Point2d(col + r + w2, -hw1 - r + (ySplit + hw1 + r) * 0.45),
                new Point2d(col + r + w2, -hw1 - r), 12);

            // 2. Lấy mẫu 2D + Polygon 3D cho Nhánh Trái (+Y, rộng W3)
            List<Point2d> lInner = SampleArc2D(col, hw1 + r, r, -Math.PI * 0.5, 0.0, 12);
            List<Point2d> lOuter = SampleCubic2D(
                new Point2d(col, ySplit),
                new Point2d(col + (r + w3) * 0.62, ySplit),
                new Point2d(col + r + w3, hw1 + r - (hw1 + r - ySplit) * 0.45),
                new Point2d(col + r + w3, hw1 + r), 12);

            // --- 2D Shopdrawing (Layer "0") ---
            // Cổ vào
            Add2DLine(tr, ms, 0, -hw1, col, -hw1);
            Add2DLine(tr, ms, 0, hw1, col, hw1);
            Add2DLine(tr, ms, 0, -hw1 - flg, 0, hw1 + flg); // Bích W1
            // Đường cong nhánh phải (-Y)
            Add2DPoly(tr, ms, rInner, false);
            Add2DPoly(tr, ms, rOuter, false);
            Add2DLine(tr, ms, col + r, -hw1 - r, col + r, yOutR);
            Add2DLine(tr, ms, col + r + w2, -hw1 - r, col + r + w2, yOutR);
            Add2DLine(tr, ms, col + r - flg, yOutR, col + r + w2 + flg, yOutR); // Bích W2
            // Đường cong nhánh trái (+Y)
            Add2DPoly(tr, ms, lInner, false);
            Add2DPoly(tr, ms, lOuter, false);
            Add2DLine(tr, ms, col + r, hw1 + r, col + r, yOutL);
            Add2DLine(tr, ms, col + r + w3, hw1 + r, col + r + w3, yOutL);
            Add2DLine(tr, ms, col + r - flg, yOutL, col + r + w3 + flg, yOutL); // Bích W3
            // Đường chia gió ở cổ
            Add2DLine(tr, ms, 0, ySplit, col, ySplit, 8);

            // --- 3D Solid3d (Layer "NTT_3D_LOD300") ---
            AddBox3D(tr, ms, col, w1, h1, new Point3d(col * 0.5, 0, h1 * 0.5));
            // Polygon nhánh phải (-Y)
            List<Point2d> polyR = new List<Point2d>();
            polyR.Add(new Point2d(col, -hw1));
            polyR.AddRange(rInner);
            polyR.Add(new Point2d(col + r, yOutR));
            polyR.Add(new Point2d(col + r + w2, yOutR));
            for (int i = rOuter.Count - 1; i >= 0; i--) polyR.Add(rOuter[i]);
            AddExtrudedPoly3D(tr, ms, polyR, h2, p.GetBranchZOffset(h2));

            // Polygon nhánh trái (+Y)
            List<Point2d> polyL = new List<Point2d>();
            polyL.Add(new Point2d(col, ySplit));
            polyL.AddRange(lOuter);
            polyL.Add(new Point2d(col + r + w3, yOutL));
            polyL.Add(new Point2d(col + r, yOutL));
            for (int i = lInner.Count - 1; i >= 0; i--) polyL.Add(lInner[i]);
            AddExtrudedPoly3D(tr, ms, polyL, h3, p.GetBranchZOffset(h3));

            // 3 mặt bích TDC 3D
            AddBox3D(tr, ms, 20, w1 + 48, h1 + 48, new Point3d(10, 0, h1 * 0.5));
            AddBox3D(tr, ms, w2 + 48, 20, h2 + 48, new Point3d(col + r + w2 * 0.5, yOutR + 10, p.GetBranchZOffset(h2) + h2 * 0.5));
            AddBox3D(tr, ms, w3 + 48, 20, h3 + 48, new Point3d(col + r + w3 * 0.5, yOutL - 10, p.GetBranchZOffset(h3) + h3 * 0.5));
        }

        // =========================================================================
        // KIỂU 2: CHẠC BA KIỂU 2 — TÊ BO CONG 90° CHUẨN ẢNH MẪU (2 CUNG ĐỒNG TÂM R_in & R_out = R_in + W3)
        // =========================================================================
        private static void BuildRadiusBranchTee2Geometry(Transaction tr, BlockTableRecord ms, DuctTeeParams p)
        {
            double w1 = p.W1, h1 = p.H1;
            double w2 = p.W2, h2 = p.H2;
            double w3 = p.W3, h3 = p.H3;
            double rIn = p.InnerRadius;
            double rOut = rIn + w3;
            double col = p.CollarLen;
            double hw1 = w1 * 0.5;
            double sgn = p.FlipSide ? -1.0 : 1.0; // +1: rẽ lên +Y; -1: rẽ xuống -Y
            double flg = 22.0;

            double yBack = -sgn * hw1;
            double yBr1 = sgn * hw1;
            double yBr2 = yBack + sgn * w2;
            double cx = col;
            double cy = yBr1 + sgn * rIn;
            double yOut3 = cy + sgn * col;

            double dy = Math.Abs(cy - yBr2);
            double ratio = Math.Max(0.0, Math.Min(0.97, dy / Math.Max(1.0, rOut)));
            double dxHit = Math.Sqrt(Math.Max(1.0, rOut * rOut - (ratio * rOut) * (ratio * rOut)));
            double xHit = cx + dxHit;
            double mainL = Math.Max(p.MainLen, Math.Max(cx + rOut + col, xHit + 180.0));

            // 1. Cung trong R_in: từ (cx, yBr1) bo 90° ra (cx + rIn, cy)
            double aIn0 = sgn > 0 ? -Math.PI * 0.5 : Math.PI * 0.5;
            List<Point2d> arcIn = SampleArc2D(cx, cy, rIn, aIn0, 0.0, 20);

            // 2. Cung ngoài R_out = R_in + W3: từ (cx + rOut, cy) quét mượt về điểm cắt (xHit, yBr2)
            double aHit = -sgn * Math.Asin(ratio);
            List<Point2d> arcOut = SampleArc2D(cx, cy, rOut, 0.0, aHit, 20);

            // --- 2D Shopdrawing (Layer "0") ---
            // Cạnh lưng thẳng 100% từ x=0 đến mainL
            Add2DLine(tr, ms, 0, yBack, mainL, yBack);
            // Cổ vào nhánh + cung trong R_in + cổ ra nhánh W3
            Add2DLine(tr, ms, 0, yBr1, cx, yBr1);
            Add2DPoly(tr, ms, arcIn, false);
            Add2DLine(tr, ms, cx + rIn, cy, cx + rIn, yOut3);
            // Cổ ra nhánh ngoài + cung ngoài R_out + cạnh thẳng cửa W2
            Add2DLine(tr, ms, cx + rOut, yOut3, cx + rOut, cy);
            Add2DPoly(tr, ms, arcOut, false);
            Add2DLine(tr, ms, arcOut[arcOut.Count - 1].X, yBr2, mainL, yBr2);
            // 3 mặt bích TDC
            Add2DLine(tr, ms, 0, -hw1 - flg, 0, hw1 + flg);
            double y2Min = Math.Min(yBack, yBr2), y2Max = Math.Max(yBack, yBr2);
            Add2DLine(tr, ms, mainL, y2Min - flg, mainL, y2Max + flg);
            Add2DLine(tr, ms, cx + rIn - flg, yOut3, cx + rOut + flg, yOut3);

            // --- 3D Solid3d (Layer "NTT_3D_LOD300") — Khối liền mạch đúng ảnh mẫu ---
            List<Point2d> fullPoly = new List<Point2d>();
            fullPoly.Add(new Point2d(0, yBack));
            fullPoly.Add(new Point2d(mainL, yBack));
            fullPoly.Add(new Point2d(mainL, yBr2));
            for (int i = arcOut.Count - 1; i >= 0; i--) fullPoly.Add(arcOut[i]);
            fullPoly.Add(new Point2d(cx + rOut, yOut3));
            fullPoly.Add(new Point2d(cx + rIn, yOut3));
            for (int i = arcIn.Count - 1; i >= 0; i--) fullPoly.Add(arcIn[i]);
            fullPoly.Add(new Point2d(0, yBr1));
            AddExtrudedPoly3D(tr, ms, fullPoly, h1, 0.0);

            // 3 mặt bích TDC 3D
            AddBox3D(tr, ms, 20, w1 + 48, h1 + 48, new Point3d(10, 0, h1 * 0.5));
            AddBox3D(tr, ms, 20, w2 + 48, h2 + 48, new Point3d(mainL - 10, 0.5 * (yBack + yBr2), p.GetBranchZOffset(h2) + h2 * 0.5));
            AddBox3D(tr, ms, w3 + 48, 20, h3 + 48, new Point3d(cx + rIn + w3 * 0.5, yOut3 - sgn * 10, p.GetBranchZOffset(h3) + h3 * 0.5));
        }

        // =========================================================================
        // KIỂU 3: CHẠC BA ỐNG GIÓ TRÒN (CHẠC Y 45°: D1 -> D2 + D3 NGHIÊNG 45°)
        // =========================================================================
        private static void BuildRoundLateralWye45Geometry(Transaction tr, BlockTableRecord ms, DuctTeeParams p)
        {
            double d1 = p.W1, r1 = d1 * 0.5;
            double d2 = p.W2, r2 = d2 * 0.5;
            double d3 = p.W3, r3 = d3 * 0.5;
            double mainL = p.MainLen;
            double brL = p.BranchLen;
            double col = p.CollarLen;
            double sgn = p.FlipSide ? -1.0 : 1.0;

            double xStartBr = col + r1 * 0.65 + r3 * 0.65;
            double c45 = 0.70710678;
            double s45 = sgn * 0.70710678;
            // Vector pháp tuyến nhánh 45°
            double nx = -s45, ny = c45;

            double bxEnd = xStartBr + c45 * brL;
            double byEnd = s45 * brL;

            // --- 2D Shopdrawing (Layer "0") ---
            // Thân ống tròn chính D1 -> D2
            if (Math.Abs(d1 - d2) < 1.0)
            {
                Add2DLine(tr, ms, 0, r1, mainL, r1);
                Add2DLine(tr, ms, 0, -r1, mainL, -r1);
            }
            else
            {
                double xTap0 = mainL - Math.Max(col + 120.0, (d1 - d2) * 1.2);
                double xTap1 = mainL - col;
                Add2DPoly(tr, ms, new List<Point2d> { new Point2d(0, r1), new Point2d(xTap0, r1), new Point2d(xTap1, r2), new Point2d(mainL, r2) }, false);
                Add2DPoly(tr, ms, new List<Point2d> { new Point2d(0, -r1), new Point2d(xTap0, -r1), new Point2d(xTap1, -r2), new Point2d(mainL, -r2) }, false);
            }
            // Đầu vào & đầu ra chính + gân Duct Beads
            Add2DLine(tr, ms, 0, -r1, 0, r1);
            Add2DLine(tr, ms, col * 0.6, -r1, col * 0.6, r1, 8);
            Add2DLine(tr, ms, mainL, -r2, mainL, r2);
            Add2DLine(tr, ms, mainL - col * 0.6, -r2, mainL - col * 0.6, r2, 8);
            // Nhánh nghiêng 45° (đường kính D3)
            Add2DLine(tr, ms, xStartBr + nx * r3, ny * r3, bxEnd + nx * r3, byEnd + ny * r3);
            Add2DLine(tr, ms, xStartBr - nx * r3, -ny * r3, bxEnd - nx * r3, byEnd - ny * r3);
            Add2DLine(tr, ms, bxEnd - nx * r3, byEnd - ny * r3, bxEnd + nx * r3, byEnd + ny * r3);
            double bBead = brL - col * 0.6;
            double bbx = xStartBr + c45 * bBead, bby = s45 * bBead;
            Add2DLine(tr, ms, bbx - nx * r3, bby - ny * r3, bbx + nx * r3, bby + ny * r3, 8);
            // Tim ống
            Add2DLine(tr, ms, 0, 0, mainL, 0, 8);
            Add2DLine(tr, ms, xStartBr, 0, bxEnd, byEnd, 8);

            // --- 3D Solid3d (Layer "NTT_3D_LOD300") ---
            double zCtr = r1;
            Solid3d mainCyl = new Solid3d();
            mainCyl.CreateFrustum(mainL, r1, r1, r2);
            mainCyl.TransformBy(Matrix3d.Rotation(Math.PI * 0.5, Vector3d.YAxis, Point3d.Origin));
            mainCyl.TransformBy(Matrix3d.Displacement(new Vector3d(mainL * 0.5, 0, zCtr)));
            AppendSolid3D(tr, ms, mainCyl);

            Solid3d brCyl = new Solid3d();
            brCyl.CreateFrustum(brL, r3, r3, r3);
            brCyl.TransformBy(Matrix3d.Rotation(Math.PI * 0.5, Vector3d.YAxis, Point3d.Origin));
            brCyl.TransformBy(Matrix3d.Rotation(sgn * Math.PI * 0.25, Vector3d.ZAxis, Point3d.Origin));
            brCyl.TransformBy(Matrix3d.Displacement(new Vector3d(xStartBr + c45 * brL * 0.5, s45 * brL * 0.5, zCtr)));
            AppendSolid3D(tr, ms, brCyl);
        }

        // =========================================================================
        // HELPERS HÌNH HỌC 2D & 3D (CHUẨN SIDE DATABASE — CHỐNG eWrongDatabase)
        // =========================================================================
        private static List<Point2d> SampleArc2D(double cx, double cy, double r, double a0, double a1, int segs)
        {
            List<Point2d> pts = new List<Point2d>(segs + 1);
            for (int i = 0; i <= segs; i++)
            {
                double a = a0 + (a1 - a0) * i / segs;
                pts.Add(new Point2d(cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
            }
            return pts;
        }

        private static List<Point2d> SampleCubic2D(Point2d p0, Point2d p1, Point2d p2, Point2d p3, int segs)
        {
            List<Point2d> pts = new List<Point2d>(segs + 1);
            for (int i = 0; i <= segs; i++)
            {
                double t = (double)i / segs;
                double mt = 1.0 - t;
                double x = mt * mt * mt * p0.X + 3.0 * mt * mt * t * p1.X + 3.0 * mt * t * t * p2.X + t * t * t * p3.X;
                double y = mt * mt * mt * p0.Y + 3.0 * mt * mt * t * p1.Y + 3.0 * mt * t * t * p2.Y + t * t * t * p3.Y;
                pts.Add(new Point2d(x, y));
            }
            return pts;
        }

        private static void EnsureLayer(Transaction tr, Database db, string name, short aci)
        {
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(name)) return;
            lt.UpgradeOpen();
            LayerTableRecord ltr = new LayerTableRecord();
            ltr.Name = name;
            ltr.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByAci, aci);
            lt.Add(ltr);
            tr.AddNewlyCreatedDBObject(ltr, true);
        }

        private static void Add2DLine(Transaction tr, BlockTableRecord ms, double x1, double y1, double x2, double y2, short colorIndex = 256)
        {
            Line ln = new Line(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0));
            ms.AppendEntity(ln);
            ln.Layer = "0";
            if (colorIndex != 256) ln.ColorIndex = colorIndex;
            tr.AddNewlyCreatedDBObject(ln, true);
        }

        private static void Add2DPoly(Transaction tr, BlockTableRecord ms, List<Point2d> pts, bool closed, short colorIndex = 256)
        {
            if (pts == null || pts.Count < 2) return;
            Polyline pl = new Polyline(pts.Count);
            for (int i = 0; i < pts.Count; i++) pl.AddVertexAt(i, pts[i], 0, 0, 0);
            pl.Closed = closed;
            ms.AppendEntity(pl);
            pl.Layer = "0";
            if (colorIndex != 256) pl.ColorIndex = colorIndex;
            tr.AddNewlyCreatedDBObject(pl, true);
        }

        private static void AppendSolid3D(Transaction tr, BlockTableRecord ms, Solid3d s)
        {
            ms.AppendEntity(s);
            s.Layer = Duct3DBlockLibraryService.Layer3D;
            tr.AddNewlyCreatedDBObject(s, true);
        }

        private static void AddBox3D(Transaction tr, BlockTableRecord ms, double sx, double sy, double sz, Point3d center)
        {
            if (sx < 1.0 || sy < 1.0 || sz < 1.0) return;
            Solid3d s = new Solid3d();
            s.CreateBox(sx, sy, sz);
            s.TransformBy(Matrix3d.Displacement(center - Point3d.Origin));
            AppendSolid3D(tr, ms, s);
        }

        private static void AddExtrudedPoly3D(Transaction tr, BlockTableRecord ms, List<Point2d> pts, double heightZ, double zBase)
        {
            if (pts == null || pts.Count < 3 || heightZ < 1.0) return;
            // Lọc các đỉnh trùng nhau liên tiếp để Region.CreateFromCurves không lỗi
            List<Point2d> clean = new List<Point2d>();
            for (int i = 0; i < pts.Count; i++)
            {
                if (clean.Count == 0 || pts[i].GetDistanceTo(clean[clean.Count - 1]) > 0.5)
                    clean.Add(pts[i]);
            }
            if (clean.Count >= 3 && clean[0].GetDistanceTo(clean[clean.Count - 1]) < 0.5)
                clean.RemoveAt(clean.Count - 1);
            if (clean.Count < 3) return;

            try
            {
                using (Polyline pl = new Polyline(clean.Count))
                {
                    for (int i = 0; i < clean.Count; i++) pl.AddVertexAt(i, clean[i], 0, 0, 0);
                    pl.Closed = true;
                    DBObjectCollection curves = new DBObjectCollection();
                    curves.Add(pl);
                    DBObjectCollection regs = Region.CreateFromCurves(curves);
                    if (regs != null && regs.Count > 0)
                    {
                        Region reg = regs[0] as Region;
                        if (reg != null)
                        {
                            using (reg)
                            {
                                Solid3d s = new Solid3d();
                                s.Extrude(reg, heightZ, 0.0);
                                if (Math.Abs(zBase) > 0.1)
                                    s.TransformBy(Matrix3d.Displacement(new Vector3d(0, 0, zBase)));
                                AppendSolid3D(tr, ms, s);
                            }
                        }
                        for (int i = 1; i < regs.Count; i++) { if (regs[i] != null) regs[i].Dispose(); }
                    }
                }
            }
            catch { }
        }

        private static string ComputeShortHash(string input)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] b = md5.ComputeHash(Encoding.UTF8.GetBytes(input ?? ""));
                return string.Format(CultureInfo.InvariantCulture, "{0:X2}{1:X2}{2:X2}", b[0], b[1], b[2]);
            }
        }
    }
}
