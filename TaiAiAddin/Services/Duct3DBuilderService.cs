using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Bộ lệnh BIM 3D HVAC Hybrid 2D+3D LOD 300:
    /// - TAOKHO3D: Khởi tạo trọn bộ 464 file Block Hybrid 2D+3D (tiền tố NTT-3D-...) trong Thư Viện\DHKK\Ong gio 3D\.
    /// - OG3D: Dựng/đồng bộ mô hình 3D LOD 300 trực tiếp từ tuyến ống gió 2D SMACNA theo cao độ BOP.
    /// - TB3D: Tra cứu nhanh theo từ khóa & chèn trực tiếp bất kỳ Block nào trong kho 464 Block Hybrid 2D+3D.
    /// </summary>
    public static class Duct3DBuilderService
    {
        public const string RegApp3DMirror = "NTT_HVAC_3D_SYNC";

        #region 1. LỆNH TAOKHO3D - KHỞI TẠO KHO 464 BLOCK HYBRID 2D+3D LOD 300

        public static void ExecuteGenerateFull3DLibrary()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            PromptKeywordOptions pko = new PromptKeywordOptions(
                "\n[NTT TAOKHO3D] Tạo kho 464 Block Hybrid 2D+3D (NTT-3D-...) [M-Chỉ tạo file thiếu/G-Ghi đè toàn bộ 464 file] <M>: ");
            pko.Keywords.Add("M", "M", "M-Chỉ tạo file thiếu");
            pko.Keywords.Add("G", "G", "G-Ghi đè toàn bộ");
            pko.Keywords.Default = "M";
            pko.AllowNone = true;
            PromptResult pr = ed.GetKeywords(pko);
            if (pr.Status == PromptStatus.Cancel) return;
            bool force = pr.Status == PromptStatus.OK && pr.StringResult.Equals("G", StringComparison.OrdinalIgnoreCase);

            Stopwatch sw = Stopwatch.StartNew();
            ed.WriteMessage("\n[NTT TAOKHO3D] Đang khởi tạo kho 464 Block Hybrid 2D+3D LOD 300 tại Thư Viện\\DHKK\\Ong gio 3D\\...\n");

            int created = Duct3DBlockLibraryService.GenerateAllLibraryBlocks(force, delegate(int done, int total, string name)
            {
                ed.WriteMessage(string.Format("\n  -> Tiến độ {0}/{1}: {2}", done, total, name));
            });

            sw.Stop();
            ed.WriteMessage(string.Format(
                "\n[NTT TAOKHO3D] HOÀN TẤT! Tổng thư viện: {0} Block Hybrid 2D+3D (vừa tạo mới/cập nhật: {1} file) trong {2:0.0} giây.\n" +
                "[NTT TAOKHO3D] Thư mục: {3}\n",
                Duct3DBlockLibraryService.GetCatalog().Count, created, sw.Elapsed.TotalSeconds, Duct3DBlockLibraryService.Get3DLibraryRoot()));
        }

        #endregion

        #region 2. LỆNH OG3D - DỰNG / ĐỒNG BỘ MÔ HÌNH BIM 3D LOD 300 TỪ TUYẾN 2D THEO CAO ĐỘ BOP

        public static void ExecuteBuild3DFrom2DDucts()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            Duct3DBlockLibraryService.EnsureLayer3DInDatabase(db);

            // Đảm bảo 6 Block lõi 3D đã có sẵn trên đĩa & nạp trước vào Database
            List<Duct3DBlockSpec> catalog = Duct3DBlockLibraryService.GetCatalog();
            string[] coreNames = new string[]
            {
                "NTT-3D-CORE-RECT-TDC", "NTT-3D-CORE-RECT-C", "NTT-3D-CORE-ROUND",
                "NTT-3D-CORE-ELBOW90", "NTT-3D-CORE-ELBOW45", "NTT-3D-CORE-ENDCAP"
            };
            for (int i = 0; i < coreNames.Length; i++)
            {
                Duct3DBlockSpec sp = catalog.FirstOrDefault(x => x.BlockName == coreNames[i]);
                if (sp != null)
                {
                    string dwgPath = Duct3DBlockLibraryService.EnsureSingleSpecDwg(sp);
                    DuctBlockLibraryService.EnsureBlockLoaded(db, dwgPath, sp.BlockName);
                }
            }

            PromptKeywordOptions pkoScope = new PromptKeywordOptions("\n[NTT OG3D] Phạm vi dựng BIM 3D ống gió [T-Toàn bản vẽ/C-Chọn vùng] <T>: ");
            pkoScope.Keywords.Add("T", "T", "T-Toàn bản vẽ");
            pkoScope.Keywords.Add("C", "C", "C-Chọn vùng");
            pkoScope.Keywords.Default = "T";
            pkoScope.AllowNone = true;
            PromptResult prScope = ed.GetKeywords(pkoScope);
            if (prScope.Status == PromptStatus.Cancel) return;
            bool manual = prScope.Status == PromptStatus.OK && prScope.StringResult.Equals("C", StringComparison.OrdinalIgnoreCase);

            List<ObjectId> targetIds = new List<ObjectId>();
            if (manual)
            {
                TypedValue[] flt = new TypedValue[] { new TypedValue((int)DxfCode.Start, "INSERT") };
                PromptSelectionResult psr = ed.GetSelection(new SelectionFilter(flt));
                if (psr.Status != PromptStatus.OK) return;
                targetIds.AddRange(psr.Value.GetObjectIds());
            }

            int builtCount = 0;
            int erasedOldCount = 0;

            using (DocumentLock dl = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    // 1. Dọn các đối tượng 3D đồng bộ cũ nếu chạy lại toàn bản vẽ (tránh trùng lặp)
                    if (!manual)
                    {
                        foreach (ObjectId id in ms)
                        {
                            Entity e = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                            if (e == null) continue;
                            ResultBuffer rbSync = e.GetXDataForApplication(RegApp3DMirror);
                            if (rbSync != null)
                            {
                                rbSync.Dispose();
                                e.UpgradeOpen();
                                e.Erase(true);
                                erasedOldCount++;
                            }
                            else if (e is BlockReference)
                            {
                                targetIds.Add(id);
                            }
                        }
                    }

                    EnsureRegApp(tr, db, RegApp3DMirror);

                    // 2. Dựng Block 3D LOD 300 theo đúng cao độ BOP cho từng đối tượng ống gió 2D
                    for (int i = 0; i < targetIds.Count; i++)
                    {
                        BlockReference br2d = tr.GetObject(targetIds[i], OpenMode.ForRead, false) as BlockReference;
                        if (br2d == null || br2d.IsErased) continue;
                        DuctMetadata meta = DuctMetadata.ReadFromEntity(br2d);
                        if (meta == null) continue;

                        string part = (meta.PartType ?? "STRAIGHT").ToUpperInvariant();
                        double bopZ = meta.BopMm > 0 ? meta.BopMm : 2800.0;
                        double w1 = Math.Max(80.0, meta.W1);
                        double h1 = Math.Max(80.0, meta.H1 > 0 ? meta.H1 : w1);
                        double len = Math.Max(50.0, meta.LengthMm);
                        short sysColor = GetColorFromSysCode(meta.SystemCode);

                        Point3d pos3d = new Point3d(br2d.Position.X, br2d.Position.Y, bopZ);
                        string targetCore = null;
                        Scale3d sc = new Scale3d(1, 1, 1);

                        if (part == "STRAIGHT")
                        {
                            if (meta.Shape == "ROUND")
                            {
                                targetCore = "NTT-3D-CORE-ROUND";
                                sc = new Scale3d(len / 1000.0, w1 / 1000.0, w1 / 1000.0);
                            }
                            else
                            {
                                targetCore = meta.Flange == "C" ? "NTT-3D-CORE-RECT-C" : "NTT-3D-CORE-RECT-TDC";
                                sc = new Scale3d(len / 1000.0, w1 / 1000.0, h1 / 1000.0);
                            }
                        }
                        else if (part == "ELBOW90" || part == "ELBOW45")
                        {
                            targetCore = part == "ELBOW45" ? "NTT-3D-CORE-ELBOW45" : "NTT-3D-CORE-ELBOW90";
                            sc = new Scale3d(w1 / 1000.0, w1 / 1000.0, h1 / 1000.0);
                        }
                        else if (part == "ENDCAP")
                        {
                            targetCore = "NTT-3D-CORE-ENDCAP";
                            sc = new Scale3d(1.0, w1 / 1000.0, h1 / 1000.0);
                        }
                        else
                        {
                            // Các phụ kiện khác (Reducer, ShoeTap, Tee, Flex, Damper, Diffuser): tạo Solid3d chuẩn BOP
                            Solid3d s3d = new Solid3d();
                            if (meta.Shape == "ROUND")
                            {
                                s3d.CreateFrustum(len, w1 * 0.5, w1 * 0.5, w1 * 0.5);
                                s3d.TransformBy(Matrix3d.Rotation(Math.PI * 0.5, Vector3d.YAxis, Point3d.Origin));
                                s3d.TransformBy(Matrix3d.Displacement(new Vector3d(len * 0.5, 0, w1 * 0.5)));
                            }
                            else
                            {
                                s3d.CreateBox(len, w1, h1);
                                s3d.TransformBy(Matrix3d.Displacement(new Vector3d(len * 0.5, 0, h1 * 0.5)));
                            }
                            s3d.TransformBy(Matrix3d.Rotation(br2d.Rotation, Vector3d.ZAxis, Point3d.Origin));
                            s3d.TransformBy(Matrix3d.Displacement(pos3d - Point3d.Origin));
                            s3d.Layer = Duct3DBlockLibraryService.Layer3D;
                            s3d.Color = Color.FromColorIndex(ColorMethod.ByAci, sysColor);
                            ms.AppendEntity(s3d);
                            tr.AddNewlyCreatedDBObject(s3d, true);
                            AttachSyncXData(s3d, br2d.Handle.ToString());
                            builtCount++;
                            continue;
                        }

                        if (!string.IsNullOrEmpty(targetCore) && bt.Has(targetCore))
                        {
                            BlockReference br3d = new BlockReference(pos3d, bt[targetCore]);
                            br3d.Rotation = br2d.Rotation;
                            br3d.ScaleFactors = sc;
                            br3d.Layer = Duct3DBlockLibraryService.Layer3D;
                            br3d.Color = Color.FromColorIndex(ColorMethod.ByAci, sysColor);
                            ms.AppendEntity(br3d);
                            tr.AddNewlyCreatedDBObject(br3d, true);
                            AttachSyncXData(br3d, br2d.Handle.ToString());
                            builtCount++;
                        }
                    }

                    tr.Commit();
                }
            }

            ed.WriteMessage(string.Format(
                "\n[NTT OG3D] Đã dựng/đồng bộ {0} cấu kiện BIM 3D LOD 300 (dọn {1} bản cũ) trên Layer '{2}' theo đúng cao độ BOP!\n" +
                "[NTT OG3D] Gõ 'NTT3DLAYER' để bật/tắt 3D nhanh, hoặc 'NTT3DWEB' để xem WebGL & kiểm tra va chạm.\n",
                builtCount, erasedOldCount, Duct3DBlockLibraryService.Layer3D));
        }

        #endregion

        #region 3. LỆNH TB3D - TRA CỨU & CHÈN TRỰC TIẾP TRONG 464 BLOCK HYBRID 2D+3D

        public static void ExecuteInsert3DHvacBlock()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            DuctBlockLibraryService.EnsureDuctLayers(db);
            Duct3DBlockLibraryService.EnsureLayer3DInDatabase(db);

            List<Duct3DBlockSpec> catalog = Duct3DBlockLibraryService.GetCatalog();

            PromptStringOptions pso = new PromptStringOptions(
                "\n[NTT TB3D] Nhập từ khóa tìm trong 464 Block NTT-3D (VD: AXIAL, CENT, JET, ROOF, FCU, AHU, ERV, VCD, VAV, FD, MFD, SLOT, LOUVER, HOOD, HANGER, 500x250): ");
            pso.AllowSpaces = true;
            PromptResult prKey = ed.GetString(pso);
            if (prKey.Status != PromptStatus.OK) return;
            string kw = (prKey.StringResult ?? "").Trim();

            List<Duct3DBlockSpec> matches = catalog.Where(s =>
                string.IsNullOrEmpty(kw)
                || s.BlockName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                || (s.Description ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                || (s.Category ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            if (matches.Count == 0)
            {
                ed.WriteMessage(string.Format("\n[NTT TB3D] Không tìm thấy Block nào khớp từ khóa '{0}'.\n", kw));
                return;
            }

            int showMax = Math.Min(20, matches.Count);
            ed.WriteMessage(string.Format("\n--- Tìm thấy {0} Block NTT-3D (hiển thị {1} đầu tiên) ---", matches.Count, showMax));
            for (int i = 0; i < showMax; i++)
            {
                ed.WriteMessage(string.Format("\n  [{0}] {1}  —  {2}", i + 1, matches[i].BlockName, matches[i].Description));
            }
            ed.WriteMessage("\n");

            int pickIdx = 0;
            if (showMax > 1)
            {
                PromptIntegerOptions pio = new PromptIntegerOptions(string.Format("\nChọn số thứ tự Block cần chèn (1..{0}) <1>: ", showMax));
                pio.DefaultValue = 1;
                pio.LowerLimit = 1;
                pio.UpperLimit = showMax;
                PromptIntegerResult pir = ed.GetInteger(pio);
                if (pir.Status == PromptStatus.Cancel) return;
                pickIdx = (pir.Status == PromptStatus.OK ? pir.Value : 1) - 1;
            }

            Duct3DBlockSpec chosen = matches[pickIdx];

            PromptDoubleOptions pdoBop = new PromptDoubleOptions(string.Format("\nNhập cao độ đáy BOP (mm) <{0:0}>: ", DuctDrawingService.ActiveConfig.BopElevationMm));
            pdoBop.DefaultValue = DuctDrawingService.ActiveConfig.BopElevationMm;
            PromptDoubleResult pdrBop = ed.GetDouble(pdoBop);
            if (pdrBop.Status == PromptStatus.Cancel) return;
            double bopMm = pdrBop.Status == PromptStatus.OK ? pdrBop.Value : DuctDrawingService.ActiveConfig.BopElevationMm;

            // Đảm bảo file DWG tồn tại & Preload TRƯỚC Transaction
            string dwgPath = Duct3DBlockLibraryService.EnsureSingleSpecDwg(chosen);
            ObjectId btrId = DuctBlockLibraryService.EnsureBlockLoaded(db, dwgPath, chosen.BlockName);
            if (btrId.IsNull)
            {
                ed.WriteMessage("\n[LỖI TB3D] Không thể nạp Block từ file DWG thư viện.\n");
                return;
            }

            PromptPointOptions ppo = new PromptPointOptions(string.Format("\nChọn điểm chèn Block Hybrid 2D+3D '{0}': ", chosen.BlockName));
            PromptPointResult ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) return;
            Point3d insPt = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);

            PromptAngleOptions pao = new PromptAngleOptions("\nChọn góc xoay <0>: ");
            pao.UseBasePoint = true;
            pao.BasePoint = ppr.Value;
            pao.DefaultValue = 0.0;
            pao.AllowNone = true;
            PromptDoubleResult par = ed.GetAngle(pao);
            if (par.Status == PromptStatus.Cancel) return;
            double rot = par.Status == PromptStatus.OK ? par.Value : 0.0;

            using (DocumentLock dl = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    BlockReference br = new BlockReference(new Point3d(insPt.X, insPt.Y, bopMm), btrId);
                    br.Rotation = rot;
                    br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    br.Layer = SmacnaStandards.GetSystemLayerName(DuctDrawingService.ActiveConfig.SystemType);
                    ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);

                    DuctMetadata meta = new DuctMetadata
                    {
                        PartType = chosen.Kind,
                        SystemCode = SmacnaStandards.GetSystemCode(DuctDrawingService.ActiveConfig.SystemType),
                        Shape = "RECT",
                        W1 = chosen.W,
                        H1 = chosen.H,
                        LengthMm = chosen.L,
                        BopMm = bopMm
                    };
                    DuctMetadata.AttachToEntity(tr, db, br, meta);
                    tr.Commit();
                }
            }

            ed.WriteMessage(string.Format("\n[NTT TB3D] Đã chèn Block Hybrid 2D+3D '{0}' tại BOP +{1:0}mm.\n", chosen.BlockName, bopMm));
        }

        #endregion

        private static void EnsureRegApp(Transaction tr, Database db, string appName)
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

        private static void AttachSyncXData(Entity ent, string sourceHandle)
        {
            ent.XData = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegApp3DMirror),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, sourceHandle ?? ""));
        }

        private static short GetColorFromSysCode(string sysCode)
        {
            DuctSystemType parsed;
            if (Enum.TryParse<DuctSystemType>(sysCode ?? "SA", true, out parsed))
            {
                return SmacnaStandards.GetSystemColorIndex(parsed);
            }
            return 4;
        }
    }
}
