using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Quản lý kho Block DWG ống gió chuẩn SMACNA (Thư Viện\DHKK\Ong gio\)
    /// và nạp Block từ kho Van gió / Phụ kiện / Miệng gió có sẵn.
    /// 100% thực thể vẽ ra trên bản vẽ CAD là BlockReference có nguồn gốc file DWG rõ ràng.
    /// </summary>
    public static class DuctBlockLibraryService
    {
        public const string LayerCenter = "M-HVAC-CENTER";
        public const string LayerInsul = "M-HVAC-INSUL";
        public const string LayerText = "M-HVAC-TEXT";

        // Tên file DWG chuẩn SMACNA lưu tại Thư Viện\DHKK\Ong gio\
        public const string BlkRectStraightTdc = "NTT-DUCT-RECT-TDC";
        public const string BlkRectStraightC = "NTT-DUCT-RECT-C";
        public const string BlkRoundStraight = "NTT-DUCT-ROUND-SPIRAL";
        public const string BlkRectElbow90 = "NTT-DUCT-RECT-ELBOW90";
        public const string BlkRectElbow90Vane = "NTT-DUCT-RECT-ELBOW90-VANE";
        public const string BlkRectElbow45 = "NTT-DUCT-RECT-ELBOW45";
        public const string BlkRoundElbow90 = "NTT-DUCT-ROUND-ELBOW90";
        public const string BlkRoundElbow45 = "NTT-DUCT-ROUND-ELBOW45";
        public const string BlkRectReducerSym = "NTT-DUCT-RECT-REDUCER-SYM";
        public const string BlkRectReducerLeft = "NTT-DUCT-RECT-REDUCER-LEFT";
        public const string BlkRectReducerRight = "NTT-DUCT-RECT-REDUCER-RIGHT";
        public const string BlkRoundReducer = "NTT-DUCT-ROUND-REDUCER";
        public const string BlkRectShoeTap = "NTT-DUCT-RECT-SHOETAP";
        public const string BlkRectTee90 = "NTT-DUCT-RECT-TEE90";
        public const string BlkRectRadiusTee = "NTT-DUCT-RECT-RADTEE";
        public const string BlkRectWye45 = "NTT-DUCT-RECT-WYE45";
        public const string BlkRect2Round = "NTT-DUCT-RECT2ROUND";
        public const string BlkOffsetZ = "NTT-DUCT-OFFSET-Z";
        public const string BlkEndCap = "NTT-DUCT-ENDCAP";
        public const string BlkFlexDuct = "NTT-DUCT-FLEX";
        public const string BlkInsulBand = "NTT-DUCT-INSUL-BAND";
        public const string BlkRiserShaft = "NTT-DUCT-RISER";
        public const string BlkSlotDiffuser = "NTT-DUCT-SLOT-DIFFUSER";

        private static bool _libraryInitializedThisSession = false;

        public static string GetDhkkRootPath()
        {
            // 1. Ưu tiên thư mục dự án chuẩn
            string fixedProjectLib = @"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\Thư Viện\DHKK";
            if (Directory.Exists(fixedProjectLib)) return fixedProjectLib;

            // 2. Fallback qua Assembly.Location (an toàn với Hot-Reload Location == "")
            try
            {
                string asmLoc = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(asmLoc))
                {
                    string dir = Path.GetDirectoryName(asmLoc);
                    for (int i = 0; i < 4 && !string.IsNullOrEmpty(dir); i++)
                    {
                        string cand = Path.Combine(dir, "Thư Viện", "DHKK");
                        if (Directory.Exists(cand)) return cand;
                        dir = Path.GetDirectoryName(dir);
                    }
                }
            }
            catch { }

            // 3. Fallback qua AppData bundle
            string appDataLib = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Autodesk", "ApplicationPlugins", "TaiAiAddin.bundle", "Contents", "Thư Viện", "DHKK");
            if (Directory.Exists(appDataLib)) return appDataLib;

            Directory.CreateDirectory(fixedProjectLib);
            return fixedProjectLib;
        }

        public static string GetDuctLibraryFolder()
        {
            string folder = Path.Combine(GetDhkkRootPath(), "Ong gio");
            if (!Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
            }
            return folder;
        }

        public static string GetDuctDwgPath(string blockName)
        {
            return Path.Combine(GetDuctLibraryFolder(), blockName + ".dwg");
        }

        /// <summary>
        /// Tìm file phụ kiện/van có sẵn trong Thư Viện\DHKK\Van gió hoặc Phụ kiện hoặc Miệng gió.
        /// </summary>
        public static string ResolveAccessoryDwgPath(string fileName)
        {
            string root = GetDhkkRootPath();
            string[] subFolders = new string[] { "Van gió", "Phụ kiện", "Miệng gió", "Ong gio", "" };
            for (int i = 0; i < subFolders.Length; i++)
            {
                string path = string.IsNullOrEmpty(subFolders[i])
                    ? Path.Combine(root, fileName)
                    : Path.Combine(root, subFolders[i], fileName);
                if (File.Exists(path)) return path;
            }
            return null;
        }

        /// <summary>
        /// Đảm bảo toàn bộ 20 file Block DWG ống gió chuẩn SMACNA tồn tại trên đĩa tại Thư Viện\DHKK\Ong gio\.
        /// Chỉ tạo nếu file chưa tồn tại (Side Database, siêu nhanh < 0.25s).
        /// </summary>
        public static void EnsureStandardDwgLibraryExists(bool forceRegenerate = false)
        {
            if (_libraryInitializedThisSession && !forceRegenerate) return;

            string folder = GetDuctLibraryFolder();
            EnsureSingleDwg(folder, BlkRectStraightTdc, forceRegenerate, BuildRectStraightTdc);
            EnsureSingleDwg(folder, BlkRectStraightC, forceRegenerate, BuildRectStraightC);
            EnsureSingleDwg(folder, BlkRoundStraight, forceRegenerate, BuildRoundStraight);
            EnsureSingleDwg(folder, BlkRectElbow90, forceRegenerate, BuildRectElbow90);
            EnsureSingleDwg(folder, BlkRectElbow90Vane, forceRegenerate, BuildRectElbow90Vane);
            EnsureSingleDwg(folder, BlkRectElbow45, forceRegenerate, BuildRectElbow45);
            EnsureSingleDwg(folder, BlkRoundElbow90, forceRegenerate, BuildRoundElbow90);
            EnsureSingleDwg(folder, BlkRoundElbow45, forceRegenerate, BuildRoundElbow45);
            EnsureSingleDwg(folder, BlkRectReducerSym, forceRegenerate, BuildRectReducerSym);
            EnsureSingleDwg(folder, BlkRectReducerLeft, forceRegenerate, BuildRectReducerLeft);
            EnsureSingleDwg(folder, BlkRectReducerRight, forceRegenerate, BuildRectReducerRight);
            EnsureSingleDwg(folder, BlkRoundReducer, forceRegenerate, BuildRoundReducer);
            EnsureSingleDwg(folder, BlkRectShoeTap, forceRegenerate, BuildRectShoeTap);
            EnsureSingleDwg(folder, BlkRectTee90, forceRegenerate, BuildRectTee90);
            EnsureSingleDwg(folder, BlkRectRadiusTee, forceRegenerate, BuildRectRadiusTee);
            EnsureSingleDwg(folder, BlkRectWye45, forceRegenerate, BuildRectWye45);
            EnsureSingleDwg(folder, BlkRect2Round, forceRegenerate, BuildRect2Round);
            EnsureSingleDwg(folder, BlkOffsetZ, forceRegenerate, BuildOffsetZ);
            EnsureSingleDwg(folder, BlkEndCap, forceRegenerate, BuildEndCap);
            EnsureSingleDwg(folder, BlkFlexDuct, forceRegenerate, BuildFlexDuct);
            EnsureSingleDwg(folder, BlkInsulBand, forceRegenerate, BuildInsulBand);
            EnsureSingleDwg(folder, BlkRiserShaft, forceRegenerate, BuildRiserShaft);
            EnsureSingleDwg(folder, BlkSlotDiffuser, forceRegenerate, BuildSlotDiffuser);

            _libraryInitializedThisSession = true;
        }

        /// <summary>
        /// Tạo biến thể file DWG Côn thu đúng tỷ lệ W2/W1 thực tế (lưu cố định trong Thư Viện\DHKK\Ong gio\Fittings\)
        /// để đầu lớn & đầu nhỏ khớp tuyệt đối 100% không bị méo góc bích.
        /// </summary>
        public static string EnsureCustomReducerDwg(bool isRound, double w1Mm, double w2Mm, double lenMm, DuctJustification just, out string blockName)
        {
            string dir = Path.Combine(GetDuctLibraryFolder(), "Fittings");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            string justCode = just == DuctJustification.Left ? "L" : (just == DuctJustification.Right ? "R" : "C");
            string prefix = isRound ? "NTT-DUCT-RRED" : "NTT-DUCT-RED";
            blockName = string.Format("{0}-{1:0}x{2:0}-L{3:0}-{4}", prefix, w1Mm, w2Mm, lenMm, justCode);
            string path = Path.Combine(dir, blockName + ".dwg");

            if (!File.Exists(path))
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                using (Database db = new Database(true, true))
                {
                    try
                    {
                        HostApplicationServices.WorkingDatabase = db;
                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                            double y1Top = w1Mm * 0.5;
                            double y1Bot = -w1Mm * 0.5;
                            double y2Top = w2Mm * 0.5;
                            double y2Bot = -w2Mm * 0.5;
                            if (just == DuctJustification.Left)
                            {
                                // Giữ thẳng mép trên (+Y)
                                y2Top = y1Top;
                                y2Bot = y1Top - w2Mm;
                            }
                            else if (just == DuctJustification.Right)
                            {
                                // Giữ thẳng mép dưới (-Y)
                                y2Bot = y1Bot;
                                y2Top = y1Bot + w2Mm;
                            }

                            double collar = Math.Min(40.0, lenMm * 0.15);
                            double flangeExt = isRound ? 12.0 : 25.0;

                            // Cổ đầu vào + thân vát + cổ đầu ra (mép trên)
                            AddPoly(tr, ms, new Point2d[]
                            {
                                new Point2d(0.0, y1Top),
                                new Point2d(collar, y1Top),
                                new Point2d(lenMm - collar, y2Top),
                                new Point2d(lenMm, y2Top)
                            }, false);

                            // Mép dưới
                            AddPoly(tr, ms, new Point2d[]
                            {
                                new Point2d(0.0, y1Bot),
                                new Point2d(collar, y1Bot),
                                new Point2d(lenMm - collar, y2Bot),
                                new Point2d(lenMm, y2Bot)
                            }, false);

                            // Bích đầu vào & đầu ra
                            AddLine(tr, ms, new Point3d(0.0, y1Bot - flangeExt, 0.0), new Point3d(0.0, y1Top + flangeExt, 0.0));
                            AddLine(tr, ms, new Point3d(lenMm, y2Bot - flangeExt, 0.0), new Point3d(lenMm, y2Top + flangeExt, 0.0));
                            // Gờ gấp cổ bích (giữ đồ họa 2D sạch, không vẽ đường tim cắt ngang thân côn)
                            AddLine(tr, ms, new Point3d(collar, y1Bot, 0.0), new Point3d(collar, y1Top, 0.0), 8);
                            AddLine(tr, ms, new Point3d(lenMm - collar, y2Bot, 0.0), new Point3d(lenMm - collar, y2Top, 0.0), 8);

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

        /// <summary>
        /// Tạo file Block DWG Hybrid 2D+3D Khớp nối mềm Canvas (L=150mm, 2 bích TDC + gân vải bạt)
        /// lưu cố định tại Thư Viện\DHKK\Ong gio\Fittings\NTT-3D-CANVAS-{W}x{H}-L{L}.dwg.
        /// Gốc (0,0,0) tại tâm bích đầu vào (sát cổ FCU), hướng kéo ra +X.
        /// </summary>
        public static string EnsureFcuCanvasDwg(double wMm, double hMm, double lenMm, out string blockName)
        {
            string dir = Path.Combine(GetDuctLibraryFolder(), "Fittings");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            double w = Math.Max(150.0, Math.Round(wMm / 10.0) * 10.0);
            double h = Math.Max(100.0, Math.Round(hMm / 10.0) * 10.0);
            double len = Math.Max(100.0, Math.Round(lenMm / 10.0) * 10.0);

            blockName = string.Format("NTT-3D-CANVAS-{0:0}x{1:0}-L{2:0}", w, h, len);
            string path = Path.Combine(dir, blockName + ".dwg");

            if (!File.Exists(path))
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                using (Database db = new Database(true, true))
                {
                    try
                    {
                        HostApplicationServices.WorkingDatabase = db;
                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            EnsureSideLayer3D(db, tr);
                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                            double hw = w * 0.5;
                            double flExt = 25.0;
                            double flThk = 22.0;

                            // 1. Hình học 2D Shopdrawing (Layer "0")
                            AddPoly(tr, ms, new Point2d[]
                            {
                                new Point2d(0.0, -hw),
                                new Point2d(len, -hw),
                                new Point2d(len, hw),
                                new Point2d(0.0, hw)
                            }, true);
                            // 2 mặt bích TDC đầu vào & đầu ra + 2 đường viền vải bạt mảnh gọn (không zigzag rối mắt)
                            AddLine(tr, ms, new Point3d(0.0, -hw - flExt, 0.0), new Point3d(0.0, hw + flExt, 0.0));
                            AddLine(tr, ms, new Point3d(len, -hw - flExt, 0.0), new Point3d(len, hw + flExt, 0.0));
                            AddLine(tr, ms, new Point3d(flThk, -hw, 0.0), new Point3d(flThk, hw, 0.0), 8);
                            AddLine(tr, ms, new Point3d(len - flThk, -hw, 0.0), new Point3d(len - flThk, hw, 0.0), 8);
                            if (len >= 130.0)
                            {
                                AddLine(tr, ms, new Point3d(len * 0.5, -hw, 0.0), new Point3d(len * 0.5, hw, 0.0), 8);
                            }

                            // 2. Hình học 3D Solid3d LOD 300 (Layer NTT_3D_LOD300, Z = 0..h)
                            AppendSideBox3D(tr, ms, flThk * 0.5, 0.0, h * 0.5, flThk, w + flExt * 2.0, h + flExt * 2.0);
                            AppendSideBox3D(tr, ms, len - flThk * 0.5, 0.0, h * 0.5, flThk, w + flExt * 2.0, h + flExt * 2.0);
                            double midLen = Math.Max(20.0, len - flThk * 2.0);
                            AppendSideBox3D(tr, ms, len * 0.5, 0.0, h * 0.5, midLen, Math.Max(40.0, w - 16.0), Math.Max(40.0, h - 16.0));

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

        /// <summary>
        /// Tạo file Block DWG Hybrid 2D+3D Hộp gió cấp FCU (Supply Plenum Box sâu 320mm, khớp khít cổ FCU, có cổ ra nối thẳng ống chính SAD).
        /// Lưu cố định tại Thư Viện\DHKK\Ong gio\Fittings\NTT-3D-SPLENUM-{W}x{H}-D{D}-O{OW}x{OH}.dwg.
        /// Gốc (0,0,0) tại tâm bích đầu vào (sát sau Canvas), hướng thổi ra +X.
        /// </summary>
        public static string EnsureFcuSupplyPlenumDwg(double wMm, double hMm, double depthMm, double outWMm, double outHMm, out string blockName, DuctJustification just = DuctJustification.Center)
        {
            string dir = Path.Combine(GetDuctLibraryFolder(), "Fittings");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            double w = Math.Max(300.0, Math.Round(wMm / 10.0) * 10.0);
            double h = Math.Max(150.0, Math.Round(hMm / 10.0) * 10.0);
            double dep = Math.Max(200.0, Math.Round(depthMm / 10.0) * 10.0);
            double ow = Math.Max(150.0, Math.Min(w, Math.Round(outWMm / 10.0) * 10.0));
            double oh = Math.Max(120.0, Math.Round(outHMm / 10.0) * 10.0);
            double boxH = Math.Max(h, oh);
            string jCode = just == DuctJustification.Left ? "L" : (just == DuctJustification.Right ? "R" : "C");

            blockName = string.Format("NTT-3D-SPLENUM-{0:0}x{1:0}-D{2:0}-O{3:0}x{4:0}-{5}", w, boxH, dep, ow, oh, jCode);
            string path = Path.Combine(dir, blockName + ".dwg");

            if (!File.Exists(path))
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                using (Database db = new Database(true, true))
                {
                    try
                    {
                        HostApplicationServices.WorkingDatabase = db;
                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            EnsureSideLayer3D(db, tr);
                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                            double hw = w * 0.5;
                            double how = ow * 0.5;
                            double yShift = 0.0;
                            if (just == DuctJustification.Left) yShift = hw - how;
                            else if (just == DuctJustification.Right) yShift = -hw + how;

                            double flExt = 22.0;
                            double collarL = 45.0;
                            double bodyDep = Math.Max(150.0, dep - collarL);

                            // 1. Hình học 2D Shopdrawing siêu sạch (Layer "0")
                            AddPoly(tr, ms, new Point2d[]
                            {
                                new Point2d(0.0, -hw),
                                new Point2d(bodyDep, -hw),
                                new Point2d(bodyDep, hw),
                                new Point2d(0.0, hw)
                            }, true);
                            AddLine(tr, ms, new Point3d(0.0, -hw - flExt, 0.0), new Point3d(0.0, hw + flExt, 0.0));
                            AddPoly(tr, ms, new Point2d[]
                            {
                                new Point2d(bodyDep, yShift - how),
                                new Point2d(dep, yShift - how),
                                new Point2d(dep, yShift + how),
                                new Point2d(bodyDep, yShift + how)
                            }, true);
                            AddLine(tr, ms, new Point3d(dep, yShift - how - flExt, 0.0), new Point3d(dep, yShift + how + flExt, 0.0));

                            // 2. Hình học 3D Solid3d LOD 300 (Layer NTT_3D_LOD300, Z = 0..boxH)
                            AppendSideBox3D(tr, ms, bodyDep * 0.5, 0.0, boxH * 0.5, bodyDep, w, boxH);
                            AppendSideBox3D(tr, ms, 12.0, 0.0, boxH * 0.5, 24.0, w + flExt * 2.0, boxH + flExt * 2.0);
                            AppendSideBox3D(tr, ms, bodyDep + collarL * 0.5, yShift, boxH * 0.5, collarL, ow, oh);
                            AppendSideBox3D(tr, ms, dep - 11.0, yShift, boxH * 0.5, 22.0, ow + flExt * 2.0, oh + flExt * 2.0);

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

        /// <summary>
        /// Tạo file Block DWG Hybrid 2D+3D Hộp gió hồi FCU (Plenum Box sâu 300mm + cổ hồi sau/đáy + cổ gió tươi Ø150 bên +Y).
        /// Lưu cố định tại Thư Viện\DHKK\Ong gio\Fittings\NTT-3D-PLENUM-{W}x{H}-D{D}-FA{FA}.dwg.
        /// Gốc (0,0,0) tại tâm cổ hồi FCU, hướng kéo lùi ra sau là +X, cổ gió tươi bên +Y (= phía -X của FCU, né hộp điện).
        /// </summary>
        public static string EnsureFcuReturnPlenumDwg(double wMm, double hMm, double depthMm, double freshAirDiaMm, out string blockName, bool compactNoSpigot = false)
        {
            string dir = Path.Combine(GetDuctLibraryFolder(), "Fittings");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            double w = Math.Max(300.0, Math.Round(wMm / 10.0) * 10.0);
            double h = Math.Max(150.0, Math.Round(hMm / 10.0) * 10.0);
            double dep = Math.Max(180.0, Math.Round(depthMm / 10.0) * 10.0);
            double fa = (!compactNoSpigot && freshAirDiaMm > 10.0) ? Math.Round(freshAirDiaMm / 10.0) * 10.0 : 0.0;

            blockName = compactNoSpigot
                ? string.Format("NTT-3D-PLENUM-{0:0}x{1:0}-D{2:0}-COMPACT", w, h, dep)
                : string.Format("NTT-3D-PLENUM-{0:0}x{1:0}-D{2:0}-FA{3:0}", w, h, dep, fa);
            string path = Path.Combine(dir, blockName + ".dwg");

            if (!File.Exists(path))
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                using (Database db = new Database(true, true))
                {
                    try
                    {
                        HostApplicationServices.WorkingDatabase = db;
                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            EnsureSideLayer3D(db, tr);
                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                            double hw = w * 0.5;
                            double flExt = 20.0;
                            double rearCollarW = Math.Max(200.0, Math.Round((w * 0.55) / 50.0) * 50.0);
                            double rearCollarH = Math.Max(120.0, Math.Round((h * 0.78) / 10.0) * 10.0);
                            double rearCollarL = 60.0;

                            // 1. Hình học 2D Shopdrawing (Layer "0")
                            AddPoly(tr, ms, new Point2d[]
                            {
                                new Point2d(0.0, -hw),
                                new Point2d(dep, -hw),
                                new Point2d(dep, hw),
                                new Point2d(0.0, hw)
                            }, true);
                            AddLine(tr, ms, new Point3d(0.0, -hw - flExt, 0.0), new Point3d(0.0, hw + flExt, 0.0));
                            // Nét miệng hồi đáy gọn bên trong (hoặc 2 gạch góc nhẹ chuẩn mẫu)
                            double bx0 = Math.Min(35.0, dep * 0.16);
                            double bx1 = dep - bx0;
                            double bhw = hw * 0.80;
                            AddPoly(tr, ms, new Point2d[]
                            {
                                new Point2d(bx0, -bhw),
                                new Point2d(bx1, -bhw),
                                new Point2d(bx1, bhw),
                                new Point2d(bx0, bhw)
                            }, true, 8);

                            if (!compactNoSpigot)
                            {
                                double rchw = rearCollarW * 0.5;
                                AddPoly(tr, ms, new Point2d[]
                                {
                                    new Point2d(dep, -rchw),
                                    new Point2d(dep + rearCollarL, -rchw),
                                    new Point2d(dep + rearCollarL, rchw),
                                    new Point2d(dep, rchw)
                                }, true);
                                AddLine(tr, ms, new Point3d(dep + rearCollarL, -rchw - 18.0, 0.0), new Point3d(dep + rearCollarL, rchw + 18.0, 0.0));

                                if (fa > 10.0)
                                {
                                    double faR = fa * 0.5;
                                    double faCx = dep * 0.5;
                                    double faLen = 70.0;
                                    AddPoly(tr, ms, new Point2d[]
                                    {
                                        new Point2d(faCx - faR, hw),
                                        new Point2d(faCx + faR, hw),
                                        new Point2d(faCx + faR, hw + faLen),
                                        new Point2d(faCx - faR, hw + faLen)
                                    }, true);
                                    AddLine(tr, ms, new Point3d(faCx - faR - 10.0, hw + faLen, 0.0), new Point3d(faCx + faR + 10.0, hw + faLen, 0.0));
                                }
                            }

                            // 2. Hình học 3D Solid3d LOD 300 (Layer NTT_3D_LOD300, Z = 0..h)
                            AppendSideBox3D(tr, ms, dep * 0.5, 0.0, h * 0.5, dep, w, h);
                            AppendSideBox3D(tr, ms, 12.0, 0.0, h * 0.5, 24.0, w + flExt * 2.0, h + flExt * 2.0);
                            if (!compactNoSpigot)
                            {
                                AppendSideBox3D(tr, ms, dep + rearCollarL * 0.5, 0.0, h * 0.5, rearCollarL, rearCollarW, rearCollarH);
                                if (fa > 10.0)
                                {
                                    double faUse = Math.Min(fa, h - 20.0);
                                    double faLen = 70.0;
                                    Solid3d sp = new Solid3d();
                                    sp.CreateFrustum(faLen, faUse * 0.5, faUse * 0.5, faUse * 0.5);
                                    sp.TransformBy(Matrix3d.Rotation(-Math.PI * 0.5, Vector3d.XAxis, Point3d.Origin));
                                    sp.TransformBy(Matrix3d.Displacement(new Vector3d(dep * 0.5, hw + faLen * 0.5, h * 0.5)));
                                    ms.AppendEntity(sp);
                                    sp.Layer = Duct3DBlockLibraryService.Layer3D;
                                    sp.ColorIndex = 0;
                                    tr.AddNewlyCreatedDBObject(sp, true);
                                }
                            }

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

        private static void EnsureSideLayer3D(Database db, Transaction tr)
        {
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (!lt.Has(Duct3DBlockLibraryService.Layer3D))
            {
                lt.UpgradeOpen();
                LayerTableRecord ltr = new LayerTableRecord();
                ltr.Name = Duct3DBlockLibraryService.Layer3D;
                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, 7);
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
        }

        private static void AppendSideBox3D(Transaction tr, BlockTableRecord ms, double cx, double cy, double cz, double lx, double ly, double lz)
        {
            if (lx < 2.0 || ly < 2.0 || lz < 2.0) return;
            Solid3d s = new Solid3d();
            s.CreateBox(lx, ly, lz);
            s.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, cz)));
            ms.AppendEntity(s);
            s.Layer = Duct3DBlockLibraryService.Layer3D;
            s.ColorIndex = 0;
            tr.AddNewlyCreatedDBObject(s, true);
        }

        /// <summary>
        /// Tạo file Block DWG Co vuông 90° có lá hướng dòng (SMACNA RE3) đúng kích thước thực (L = L' = 100mm),
        /// lưu cố định tại Thư Viện\DHKK\Ong gio\Fittings\NTT-DUCT-RECT-ELBOW90-SQ-{W}.dwg.
        /// Hệ tọa độ cục bộ (1:1 mm):
        ///   - Tâm đầu vào tại (0, 0), hướng vào +X.
        ///   - Cổ thẳng đầu vào L = throatMm, cổ thẳng đầu ra L' = throatMm (setback S = L + W/2).
        ///   - Tâm đầu ra tại (L + W/2, L + W/2), hướng ra +Y.
        ///   - Đường chéo 45° từ góc trong (L, +W/2) đến góc ngoài (L + W, -W/2) bố trí 3..9 lá hướng dòng cong.
        /// </summary>
        public static string EnsureSquareElbow90Dwg(double wMm, double throatMm, out string blockName)
        {
            double w = Math.Max(100.0, Math.Round(wMm));
            double th = Math.Max(50.0, Math.Round(throatMm));
            blockName = string.Format(System.Globalization.CultureInfo.InvariantCulture, "NTT-DUCT-RECT-ELBOW90-SQ-{0:0}", w);

            string folder = Path.Combine(GetDuctLibraryFolder(), "Fittings");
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
                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                            double hw = w * 0.5;
                            double s = th + hw; // Setback = L + W/2

                            // 1. Thành trong (góc vuông sắc 90°) & thành ngoài (góc vuông sắc 90°)
                            AddPoly(tr, ms, new Point2d[]
                            {
                                new Point2d(0.0, hw),
                                new Point2d(th, hw),
                                new Point2d(th, s)
                            }, false);
                            AddPoly(tr, ms, new Point2d[]
                            {
                                new Point2d(0.0, -hw),
                                new Point2d(th + w, -hw),
                                new Point2d(th + w, s)
                            }, false);

                            // 2. Hai mặt bích TDC đầu vào & đầu ra (khớp khít ống thẳng)
                            AddLine(tr, ms, new Point3d(0.0, -hw, 0.0), new Point3d(0.0, hw, 0.0));
                            AddLine(tr, ms, new Point3d(th, s, 0.0), new Point3d(th + w, s, 0.0));
                            double flg = 22.0;
                            AddLine(tr, ms, new Point3d(0.0, -hw - flg, 0.0), new Point3d(0.0, hw + flg, 0.0));
                            AddLine(tr, ms, new Point3d(th - flg, s, 0.0), new Point3d(th + w + flg, s, 0.0));

                            // 3. Đường chéo 45° nét mảnh (Color 8) + Hàng cung tròn lá hướng dòng (3..9 lá, bước ~85-100mm)
                            AddLine(tr, ms, new Point3d(th, hw, 0.0), new Point3d(th + w, -hw, 0.0), 8);
                            int vaneCount = Math.Max(3, Math.Min(9, (int)Math.Round(w / 90.0)));
                            double rVane = Math.Max(32.0, Math.Min(72.0, (w / (vaneCount + 1.0)) * 0.92));
                            double invSqrt2 = 0.70710678;
                            for (int k = 1; k <= vaneCount; k++)
                            {
                                double tk = (double)k / (vaneCount + 1.0);
                                double mx = th + tk * w;
                                double my = hw - tk * w;
                                Point3d ctr = new Point3d(mx - rVane * invSqrt2, my + rVane * invSqrt2, 0.0);
                                AddArc(tr, ms, ctr, rVane, -Math.PI * 0.5, 0.0, 8);
                            }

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

        /// <summary>
        /// Tạo file Block DWG Ống mềm uốn cong chữ S (Cubic Bezier S-Curve) với các vòng gân xoắn đều tăm tắp
        /// vuông góc theo đường cong, lưu cố định tại Thư Viện\DHKK\Ong gio\Fittings\.
        /// Hệ tọa độ cục bộ: bắt đầu tại (0,0) đi theo hướng +X một đoạn cổ thẳng, uốn cong chữ S đến (dx, dy) và đi tiếp theo +X.
        /// </summary>
        public static string EnsureCurvedFlexDwg(double dxMm, double dyMm, double diaMm, out string blockName)
        {
            string dir = Path.Combine(GetDuctLibraryFolder(), "Fittings");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            double rDx = Math.Max(200.0, Math.Round(dxMm / 10.0) * 10.0);
            double rDy = Math.Round(dyMm / 10.0) * 10.0;
            double rDia = Math.Max(80.0, Math.Round(diaMm / 10.0) * 10.0);
            string dyTag = rDy >= 0.0 ? string.Format("P{0:0}", rDy) : string.Format("N{0:0}", Math.Abs(rDy));
            blockName = string.Format("NTT-DUCT-SFLEX-{0:0}-{1}-D{2:0}", rDx, dyTag, rDia);
            string path = Path.Combine(dir, blockName + ".dwg");

            if (!File.Exists(path))
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                using (Database db = new Database(true, true))
                {
                    try
                    {
                        HostApplicationServices.WorkingDatabase = db;
                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                            double halfD = rDia * 0.5;
                            double handle = rDx * 0.48;
                            Point2d p0 = new Point2d(0.0, 0.0);
                            Point2d p1 = new Point2d(handle, 0.0);
                            Point2d p2 = new Point2d(rDx - handle, rDy);
                            Point2d p3 = new Point2d(rDx, rDy);

                            // Ước lượng độ dài cung để chia số gân xoắn đều ~35-45mm/vòng (đẹp y hệt bản vẽ mẫu)
                            double approxLen = Math.Sqrt(rDx * rDx + rDy * rDy) * 1.15;
                            int steps = Math.Max(14, Math.Min(60, (int)Math.Round(approxLen / 40.0)));

                            Point2d[] topPts = new Point2d[steps + 1];
                            Point2d[] botPts = new Point2d[steps + 1];

                            for (int i = 0; i <= steps; i++)
                            {
                                double t = (double)i / steps;
                                double mt = 1.0 - t;
                                // Điểm trên đường cong Cubic Bezier
                                double x = mt * mt * mt * p0.X + 3.0 * mt * mt * t * p1.X + 3.0 * mt * t * t * p2.X + t * t * t * p3.X;
                                double y = mt * mt * mt * p0.Y + 3.0 * mt * mt * t * p1.Y + 3.0 * mt * t * t * p2.Y + t * t * t * p3.Y;
                                // Đạo hàm tiếp tuyến
                                double tx = 3.0 * mt * mt * (p1.X - p0.X) + 6.0 * mt * t * (p2.X - p1.X) + 3.0 * t * t * (p3.X - p2.X);
                                double ty = 3.0 * mt * mt * (p1.Y - p0.Y) + 6.0 * mt * t * (p2.Y - p1.Y) + 3.0 * t * t * (p3.Y - p2.Y);
                                double tLen = Math.Sqrt(tx * tx + ty * ty);
                                if (tLen < 1e-6) { tx = 1.0; ty = 0.0; tLen = 1.0; }
                                double nx = -ty / tLen;
                                double ny = tx / tLen;

                                double wave = (i == 0 || i == steps) ? 0.0 : ((i % 2 == 0) ? 8.0 : -6.0);
                                double rOut = halfD + wave;

                                topPts[i] = new Point2d(x + nx * rOut, y + ny * rOut);
                                botPts[i] = new Point2d(x - nx * rOut, y - ny * rOut);

                                // Vẽ gân xoắn ngang vuông góc với ống mềm
                                AddLine(tr, ms,
                                    new Point3d(botPts[i].X, botPts[i].Y, 0.0),
                                    new Point3d(topPts[i].X, topPts[i].Y, 0.0));
                            }

                            AddPoly(tr, ms, topPts, false);
                            AddPoly(tr, ms, botPts, false);

                            // Cổ trích tròn đầu vào (collar)
                            AddLine(tr, ms, new Point3d(0.0, -halfD - 15.0, 0.0), new Point3d(0.0, halfD + 15.0, 0.0));
                            AddLine(tr, ms, new Point3d(rDx, rDy - halfD - 10.0, 0.0), new Point3d(rDx, rDy + halfD + 10.0, 0.0));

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

        /// <summary>
        /// Tạo file Block DWG Ống gió mềm uốn lượn tự do 360° đi qua nhiều đỉnh/góc đã click (tự bo cong mượt tại mỗi góc),
        /// gốc tọa độ tại điểm đầu (0,0), lưu cố định tại Thư Viện\DHKK\Ong gio\Fittings\.
        /// </summary>
        public static string EnsurePolylineFlexDwg(List<Point2d> localPts, double diaMm, out string blockName, out double totalArcLengthMm)
        {
            string dir = Path.Combine(GetDuctLibraryFolder(), "Fittings");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            double rDia = Math.Max(80.0, Math.Round(diaMm / 10.0) * 10.0);
            List<Point2d> smooth = BuildSmoothFlexCenterline(localPts, rDia);
            List<Point2d> sampled = ResamplePolylineByStep(smooth, Math.Max(28.0, Math.Min(45.0, rDia * 0.22)), out totalArcLengthMm);

            // Tạo mã hash ngắn duy nhất theo hình dáng tuyến
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + (int)rDia;
                for (int i = 0; i < localPts.Count; i++)
                {
                    hash = hash * 31 + (int)Math.Round(localPts[i].X / 10.0);
                    hash = hash * 31 + (int)Math.Round(localPts[i].Y / 10.0);
                }
                blockName = string.Format("NTT-DUCT-PFLEX-D{0:0}-{1:X8}", rDia, hash & 0x7FFFFFFF);
            }
            string path = Path.Combine(dir, blockName + ".dwg");

            if (!File.Exists(path) && sampled.Count >= 2)
            {
                Database prevDb = HostApplicationServices.WorkingDatabase;
                using (Database db = new Database(true, true))
                {
                    try
                    {
                        HostApplicationServices.WorkingDatabase = db;
                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                            double halfD = rDia * 0.5;
                            int n = sampled.Count;
                            Point2d[] topPts = new Point2d[n];
                            Point2d[] botPts = new Point2d[n];

                            for (int i = 0; i < n; i++)
                            {
                                Vector2d tang;
                                if (i == 0) tang = sampled[1] - sampled[0];
                                else if (i == n - 1) tang = sampled[n - 1] - sampled[n - 2];
                                else tang = sampled[i + 1] - sampled[i - 1];

                                double tLen = tang.Length;
                                if (tLen < 1e-6) tang = new Vector2d(1.0, 0.0);
                                else tang = tang / tLen;

                                Vector2d norm = new Vector2d(-tang.Y, tang.X);
                                double wave = (i == 0 || i == n - 1) ? 0.0 : ((i % 2 == 0) ? 7.0 : -5.0);
                                double rOut = halfD + wave;

                                topPts[i] = sampled[i] + norm * rOut;
                                botPts[i] = sampled[i] - norm * rOut;

                                // Vạch gân xoắn vuông góc dọc thân ống mềm
                                AddLine(tr, ms,
                                    new Point3d(botPts[i].X, botPts[i].Y, 0.0),
                                    new Point3d(topPts[i].X, topPts[i].Y, 0.0));
                            }

                            AddPoly(tr, ms, topPts, false);
                            AddPoly(tr, ms, botPts, false);

                            // Cổ đai siết 2 đầu
                            Vector2d n0 = new Vector2d(-(sampled[1].Y - sampled[0].Y), sampled[1].X - sampled[0].X);
                            if (n0.Length > 1e-6) n0 = n0.GetNormal();
                            AddLine(tr, ms,
                                new Point3d(sampled[0].X - n0.X * (halfD + 12.0), sampled[0].Y - n0.Y * (halfD + 12.0), 0.0),
                                new Point3d(sampled[0].X + n0.X * (halfD + 12.0), sampled[0].Y + n0.Y * (halfD + 12.0), 0.0));

                            Vector2d nEnd = new Vector2d(-(sampled[n - 1].Y - sampled[n - 2].Y), sampled[n - 1].X - sampled[n - 2].X);
                            if (nEnd.Length > 1e-6) nEnd = nEnd.GetNormal();
                            AddLine(tr, ms,
                                new Point3d(sampled[n - 1].X - nEnd.X * (halfD + 12.0), sampled[n - 1].Y - nEnd.Y * (halfD + 12.0), 0.0),
                                new Point3d(sampled[n - 1].X + nEnd.X * (halfD + 12.0), sampled[n - 1].Y + nEnd.Y * (halfD + 12.0), 0.0));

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

        public static List<Point2d> BuildSmoothFlexCenterline(List<Point2d> rawPts, double diaMm)
        {
            List<Point2d> res = new List<Point2d>();
            if (rawPts == null || rawPts.Count < 2) return res;
            if (rawPts.Count == 2)
            {
                res.Add(rawPts[0]);
                res.Add(rawPts[1]);
                return res;
            }

            res.Add(rawPts[0]);
            for (int i = 1; i < rawPts.Count - 1; i++)
            {
                Point2d prev = rawPts[i - 1];
                Point2d curr = rawPts[i];
                Point2d next = rawPts[i + 1];

                Vector2d v1 = prev - curr;
                Vector2d v2 = next - curr;
                double l1 = v1.Length;
                double l2 = v2.Length;
                if (l1 < 5.0 || l2 < 5.0)
                {
                    res.Add(curr);
                    continue;
                }

                double filletDist = Math.Min(diaMm * 1.15, Math.Min(l1, l2) * 0.44);
                Point2d pA = curr + (v1 / l1) * filletDist;
                Point2d pB = curr + (v2 / l2) * filletDist;

                // Bo cong Quadratic Bezier 6 bước mượt qua góc
                int arcSteps = 6;
                for (int s = 0; s <= arcSteps; s++)
                {
                    double t = (double)s / arcSteps;
                    double mt = 1.0 - t;
                    double x = mt * mt * pA.X + 2.0 * mt * t * curr.X + t * t * pB.X;
                    double y = mt * mt * pA.Y + 2.0 * mt * t * curr.Y + t * t * pB.Y;
                    res.Add(new Point2d(x, y));
                }
            }
            res.Add(rawPts[rawPts.Count - 1]);
            return res;
        }

        public static List<Point2d> ResamplePolylineByStep(List<Point2d> pts, double stepMm, out double totalLen)
        {
            List<Point2d> outPts = new List<Point2d>();
            totalLen = 0.0;
            if (pts == null || pts.Count < 2) return outPts;

            for (int i = 0; i < pts.Count - 1; i++) totalLen += pts[i].GetDistanceTo(pts[i + 1]);
            if (totalLen < 10.0) return outPts;

            int segCount = Math.Max(4, Math.Min(180, (int)Math.Round(totalLen / stepMm)));
            double exactStep = totalLen / segCount;

            outPts.Add(pts[0]);
            double targetDist = exactStep;
            double accum = 0.0;

            for (int i = 0; i < pts.Count - 1; i++)
            {
                Point2d a = pts[i];
                Point2d b = pts[i + 1];
                double d = a.GetDistanceTo(b);
                if (d < 1e-6) continue;

                while (accum + d >= targetDist && outPts.Count < segCount)
                {
                    double f = (targetDist - accum) / d;
                    outPts.Add(new Point2d(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f));
                    targetDist += exactStep;
                }
                accum += d;
            }
            outPts.Add(pts[pts.Count - 1]);
            return outPts;
        }

        /// <summary>
        /// Tạo đủ các Layer ống gió chuẩn NTT MEP (M-HVAC-SA/RA/FA/EA/SEA, CENTER, INSUL, TEXT).
        /// </summary>
        public static void EnsureDuctLayers(Database db)
        {
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                LinetypeTable ltt = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);

                ObjectId centerLtId = EnsureLinetype(db, tr, ltt, "CENTER2", "acadiso.lin");
                ObjectId hiddenLtId = EnsureLinetype(db, tr, ltt, "HIDDEN2", "acadiso.lin");

                DuctSystemType[] systems = new DuctSystemType[]
                {
                    DuctSystemType.SA, DuctSystemType.RA, DuctSystemType.FA, DuctSystemType.EA, DuctSystemType.SEA
                };

                for (int i = 0; i < systems.Length; i++)
                {
                    EnsureLayer(tr, lt, SmacnaStandards.GetSystemLayerName(systems[i]),
                        SmacnaStandards.GetSystemColorIndex(systems[i]), ObjectId.Null, LineWeight.LineWeight030);
                }

                EnsureLayer(tr, lt, LayerCenter, 1, centerLtId, LineWeight.LineWeight013);
                EnsureLayer(tr, lt, LayerInsul, 8, hiddenLtId, LineWeight.LineWeight013);
                EnsureLayer(tr, lt, LayerText, 7, ObjectId.Null, LineWeight.LineWeight018);

                tr.Commit();
            }
        }

        /// <summary>
        /// Nạp Block từ file DWG thư viện vào bản vẽ hiện hành.
        /// Bắt buộc gọi TRƯỚC khi mở Transaction chính để tránh eWasOpenForRead / eSelfReference.
        /// </summary>
        public static ObjectId EnsureBlockLoaded(Database destDb, string fullDwgPath, string blockName)
        {
            if (string.IsNullOrEmpty(fullDwgPath) || !File.Exists(fullDwgPath))
            {
                return ObjectId.Null;
            }

            using (Transaction tr = destDb.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(destDb.BlockTableId, OpenMode.ForRead);
                if (bt.Has(blockName))
                {
                    ObjectId existing = bt[blockName];
                    tr.Commit();
                    return existing;
                }
                tr.Commit();
            }

            ObjectId importedId = ObjectId.Null;
            using (Database sourceDb = new Database(false, true))
            {
                sourceDb.ReadDwgFile(fullDwgPath, FileOpenMode.OpenForReadAndAllShare, true, "");
                sourceDb.CloseInput(true);
                ObjectId existingSrcId = ObjectId.Null;
                using (Transaction trSrc = sourceDb.TransactionManager.StartTransaction())
                {
                    BlockTable btSrc = (BlockTable)trSrc.GetObject(sourceDb.BlockTableId, OpenMode.ForRead);
                    if (btSrc.Has(blockName)) existingSrcId = btSrc[blockName];
                    trSrc.Commit();
                }

                if (existingSrcId != ObjectId.Null)
                {
                    ObjectIdCollection ids = new ObjectIdCollection();
                    ids.Add(existingSrcId);
                    IdMapping map = new IdMapping();
                    sourceDb.WblockCloneObjects(ids, destDb.BlockTableId, map, DuplicateRecordCloning.Ignore, false);
                    using (Transaction trDest = destDb.TransactionManager.StartTransaction())
                    {
                        BlockTable btDest = (BlockTable)trDest.GetObject(destDb.BlockTableId, OpenMode.ForRead);
                        if (btDest.Has(blockName)) importedId = btDest[blockName];
                        trDest.Commit();
                    }
                }
                else
                {
                    importedId = destDb.Insert(blockName, sourceDb, true);
                }
            }

            return importedId;
        }

        /// <summary>
        /// Nạp sẵn toàn bộ các Block ống gió chuẩn SMACNA vào Database trước khi chạy Jig / vẽ hàng loạt.
        /// </summary>
        public static void PreloadCoreDuctBlocks(Database destDb)
        {
            EnsureStandardDwgLibraryExists(false);
            string[] coreBlocks = new string[]
            {
                BlkRectStraightTdc, BlkRectStraightC, BlkRoundStraight,
                BlkRectElbow90, BlkRectElbow90Vane, BlkRectElbow45,
                BlkRoundElbow90, BlkRoundElbow45,
                BlkRectReducerSym, BlkRectReducerLeft, BlkRectReducerRight, BlkRoundReducer,
                BlkRectShoeTap, BlkRectTee90, BlkRectRadiusTee, BlkRectWye45,
                BlkRect2Round, BlkOffsetZ, BlkEndCap, BlkFlexDuct, BlkInsulBand,
                BlkRiserShaft, BlkSlotDiffuser
            };

            for (int i = 0; i < coreBlocks.Length; i++)
            {
                EnsureBlockLoaded(destDb, GetDuctDwgPath(coreBlocks[i]), coreBlocks[i]);
            }
        }

        #region Internal Side-Database DWG Generators (Unit = 1000mm Chuẩn SMACNA)

        private static void EnsureSingleDwg(string folder, string blockName, bool force, Action<Transaction, BlockTableRecord> builder)
        {
            string path = Path.Combine(folder, blockName + ".dwg");
            if (File.Exists(path) && !force) return;

            Database prevDb = HostApplicationServices.WorkingDatabase;
            using (Database db = new Database(true, true))
            {
                try
                {
                    HostApplicationServices.WorkingDatabase = db;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                        builder(tr, ms);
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

        private static void AddLine(Transaction tr, BlockTableRecord ms, Point3d p1, Point3d p2, short colorIndex = 0)
        {
            Line ln = new Line(p1, p2);
            ms.AppendEntity(ln);
            tr.AddNewlyCreatedDBObject(ln, true);
            ln.Layer = "0";
            ln.Color = colorIndex == 0 ? Color.FromColorIndex(ColorMethod.ByBlock, 0) : Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
        }

        private static void AddArc(Transaction tr, BlockTableRecord ms, Point3d center, double radius, double startAngle, double endAngle, short colorIndex = 0)
        {
            Arc arc = new Arc(center, radius, startAngle, endAngle);
            ms.AppendEntity(arc);
            tr.AddNewlyCreatedDBObject(arc, true);
            arc.Layer = "0";
            arc.Color = colorIndex == 0 ? Color.FromColorIndex(ColorMethod.ByBlock, 0) : Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
        }

        private static void AddPoly(Transaction tr, BlockTableRecord ms, Point2d[] pts, bool closed, short colorIndex = 0)
        {
            Polyline pl = new Polyline(pts.Length);
            for (int i = 0; i < pts.Length; i++)
            {
                pl.AddVertexAt(i, pts[i], 0.0, 0.0, 0.0);
            }
            pl.Closed = closed;
            ms.AppendEntity(pl);
            tr.AddNewlyCreatedDBObject(pl, true);
            pl.Layer = "0";
            pl.Color = colorIndex == 0 ? Color.FromColorIndex(ColorMethod.ByBlock, 0) : Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
        }

        // 1. Ống gió chữ nhật thẳng bích TDC (Unit: L=1000, W=1000, siêu sạch chuẩn bản vẽ mẫu)
        private static void BuildRectStraightTdc(Transaction tr, BlockTableRecord ms)
        {
            // 2 thành ống chính sắc nét
            AddLine(tr, ms, new Point3d(0, 500, 0), new Point3d(1000, 500, 0));
            AddLine(tr, ms, new Point3d(0, -500, 0), new Point3d(1000, -500, 0));
            // Vạch nối bích ngang gọn gàng bằng đúng mép ống (không lòi thô kệch)
            AddLine(tr, ms, new Point3d(0, -500, 0), new Point3d(0, 500, 0));
            AddLine(tr, ms, new Point3d(1000, -500, 0), new Point3d(1000, 500, 0));
        }

        // 2. Ống gió chữ nhật thẳng nẹp C (Unit: L=1000, W=1000)
        private static void BuildRectStraightC(Transaction tr, BlockTableRecord ms)
        {
            AddLine(tr, ms, new Point3d(0, 500, 0), new Point3d(1000, 500, 0));
            AddLine(tr, ms, new Point3d(0, -500, 0), new Point3d(1000, -500, 0));
            AddLine(tr, ms, new Point3d(0, -500, 0), new Point3d(0, 500, 0));
            AddLine(tr, ms, new Point3d(1000, -500, 0), new Point3d(1000, 500, 0));
        }

        // 3. Ống gió tròn xoắn Spiral (Unit: L=1000, D=1000)
        private static void BuildRoundStraight(Transaction tr, BlockTableRecord ms)
        {
            AddLine(tr, ms, new Point3d(0, 500, 0), new Point3d(1000, 500, 0));
            AddLine(tr, ms, new Point3d(0, -500, 0), new Point3d(1000, -500, 0));
            AddLine(tr, ms, new Point3d(0, -500, 0), new Point3d(0, 500, 0));
            AddLine(tr, ms, new Point3d(1000, -500, 0), new Point3d(1000, 500, 0));
            for (double x = 180.0; x < 880.0; x += 260.0)
            {
                AddLine(tr, ms, new Point3d(x, -500, 0), new Point3d(x + 80.0, 500, 0), 8);
            }
        }

        // 4. Co cong 90° chữ nhật SMACNA (Unit: W=1000, R_in=500, R_out=1500, bích bằng mép ống)
        private static void BuildRectElbow90(Transaction tr, BlockTableRecord ms)
        {
            Point3d ctr = new Point3d(0.0, 1000.0, 0.0);
            AddArc(tr, ms, ctr, 500.0, -Math.PI * 0.5, 0.0);
            AddArc(tr, ms, ctr, 1500.0, -Math.PI * 0.5, 0.0);
            AddLine(tr, ms, new Point3d(0.0, -500.0, 0.0), new Point3d(0.0, 500.0, 0.0));
            AddLine(tr, ms, new Point3d(500.0, 1000.0, 0.0), new Point3d(1500.0, 1000.0, 0.0));
        }

        // 5. Co vuông 90° có cánh hướng dòng (Turning Vanes)
        private static void BuildRectElbow90Vane(Transaction tr, BlockTableRecord ms)
        {
            AddPoly(tr, ms, new Point2d[]
            {
                new Point2d(0.0, -500.0),
                new Point2d(1500.0, -500.0),
                new Point2d(1500.0, 1000.0)
            }, false);
            AddPoly(tr, ms, new Point2d[]
            {
                new Point2d(0.0, 500.0),
                new Point2d(500.0, 500.0),
                new Point2d(500.0, 1000.0)
            }, false);
            AddLine(tr, ms, new Point3d(0.0, -500.0, 0.0), new Point3d(0.0, 500.0, 0.0));
            AddLine(tr, ms, new Point3d(500.0, 1000.0, 0.0), new Point3d(1500.0, 1000.0, 0.0));
            double[] fracs = new double[] { 0.25, 0.50, 0.75 };
            for (int i = 0; i < fracs.Length; i++)
            {
                double f = fracs[i];
                double cx = 500.0 + f * 1000.0 - 120.0;
                double cy = 500.0 - f * 1000.0 + 120.0;
                AddArc(tr, ms, new Point3d(cx, cy, 0.0), 170.0, -Math.PI * 0.5, 0.0, 8);
            }
        }

        // 6. Co cong 45° chữ nhật (bích bằng mép ống)
        private static void BuildRectElbow45(Transaction tr, BlockTableRecord ms)
        {
            Point3d ctr = new Point3d(0.0, 1000.0, 0.0);
            double a0 = -Math.PI * 0.5;
            double a1 = -Math.PI * 0.25;
            AddArc(tr, ms, ctr, 500.0, a0, a1);
            AddArc(tr, ms, ctr, 1500.0, a0, a1);
            AddLine(tr, ms, new Point3d(0.0, -500.0, 0.0), new Point3d(0.0, 500.0, 0.0));
            double cos45 = Math.Cos(a1);
            double sin45 = Math.Sin(a1);
            AddLine(tr, ms,
                new Point3d(ctr.X + 500.0 * cos45, ctr.Y + 500.0 * sin45, 0.0),
                new Point3d(ctr.X + 1500.0 * cos45, ctr.Y + 1500.0 * sin45, 0.0));
        }

        // 7. Co tròn 90° ghép múi SMACNA (Unit: D=1000)
        private static void BuildRoundElbow90(Transaction tr, BlockTableRecord ms)
        {
            BuildRectElbow90(tr, ms);
            Point3d ctr = new Point3d(0.0, 1000.0, 0.0);
            // 3 đường ghép múi góc 22.5°, 45°, 67.5°
            double[] angles = new double[] { -Math.PI * 0.375, -Math.PI * 0.25, -Math.PI * 0.125 };
            for (int i = 0; i < angles.Length; i++)
            {
                double c = Math.Cos(angles[i]);
                double s = Math.Sin(angles[i]);
                AddLine(tr, ms,
                    new Point3d(ctr.X + 500.0 * c, ctr.Y + 500.0 * s, 0.0),
                    new Point3d(ctr.X + 1500.0 * c, ctr.Y + 1500.0 * s, 0.0), 8);
            }
        }

        // 8. Co tròn 45° ghép múi
        private static void BuildRoundElbow45(Transaction tr, BlockTableRecord ms)
        {
            BuildRectElbow45(tr, ms);
            Point3d ctr = new Point3d(0.0, 1000.0, 0.0);
            double ang = -Math.PI * 0.375;
            AddLine(tr, ms,
                new Point3d(ctr.X + 500.0 * Math.Cos(ang), ctr.Y + 500.0 * Math.Sin(ang), 0.0),
                new Point3d(ctr.X + 1500.0 * Math.Cos(ang), ctr.Y + 1500.0 * Math.Sin(ang), 0.0), 8);
        }

        // 9. Côn thu đồng tâm chuẩn mẫu (Unit: L=1000, W1=1000 -> W2=700)
        private static void BuildRectReducerSym(Transaction tr, BlockTableRecord ms)
        {
            AddPoly(tr, ms, new Point2d[] { new Point2d(0, 500), new Point2d(100, 500), new Point2d(900, 350), new Point2d(1000, 350) }, false);
            AddPoly(tr, ms, new Point2d[] { new Point2d(0, -500), new Point2d(100, -500), new Point2d(900, -350), new Point2d(1000, -350) }, false);
            AddLine(tr, ms, new Point3d(0, -550, 0), new Point3d(0, 550, 0));
            AddLine(tr, ms, new Point3d(1000, -400, 0), new Point3d(1000, 400, 0));
        }

        // 10. Côn thu lệch trái (giữ thẳng mép +Y)
        private static void BuildRectReducerLeft(Transaction tr, BlockTableRecord ms)
        {
            AddLine(tr, ms, new Point3d(0, 500, 0), new Point3d(1000, 500, 0));
            AddPoly(tr, ms, new Point2d[] { new Point2d(0, -500), new Point2d(100, -500), new Point2d(900, -200), new Point2d(1000, -200) }, false);
            AddLine(tr, ms, new Point3d(0, -550, 0), new Point3d(0, 550, 0));
            AddLine(tr, ms, new Point3d(1000, -250, 0), new Point3d(1000, 550, 0));
        }

        // 11. Côn thu lệch phải (giữ thẳng mép -Y)
        private static void BuildRectReducerRight(Transaction tr, BlockTableRecord ms)
        {
            AddLine(tr, ms, new Point3d(0, -500, 0), new Point3d(1000, -500, 0));
            AddPoly(tr, ms, new Point2d[] { new Point2d(0, 500), new Point2d(100, 500), new Point2d(900, 200), new Point2d(1000, 200) }, false);
            AddLine(tr, ms, new Point3d(0, -550, 0), new Point3d(0, 550, 0));
            AddLine(tr, ms, new Point3d(1000, -550, 0), new Point3d(1000, 250, 0));
        }

        // 12. Côn thu tròn
        private static void BuildRoundReducer(Transaction tr, BlockTableRecord ms)
        {
            BuildRectReducerSym(tr, ms);
            AddLine(tr, ms, new Point3d(100, -500, 0), new Point3d(100, 500, 0), 8);
            AddLine(tr, ms, new Point3d(900, -350, 0), new Point3d(900, 350, 0), 8);
        }

        // 13. Gót giày rẽ nhánh 45° Shoe Tap (Unit: cổ nhánh W=1000, gốc tại giao điểm mép ống chính, hướng rẽ +Y, chiều gió chính +X)
        private static void BuildRectShoeTap(Transaction tr, BlockTableRecord ms)
        {
            // Mép vát 45° phía đón gió (-X) và mép thẳng phía xuôi gió (+X)
            AddPoly(tr, ms, new Point2d[]
            {
                new Point2d(-900.0, 0.0),
                new Point2d(-500.0, 400.0),
                new Point2d(-500.0, 700.0)
            }, false);
            AddLine(tr, ms, new Point3d(500.0, 0.0, 0.0), new Point3d(500.0, 700.0, 0.0));
            // Mép đáy bám thành ống chính + bích đầu nhánh
            AddLine(tr, ms, new Point3d(-950.0, 0.0, 0.0), new Point3d(550.0, 0.0, 0.0));
            AddLine(tr, ms, new Point3d(-550.0, 700.0, 0.0), new Point3d(550.0, 700.0, 0.0));
            // Mũi tên hướng dòng rẽ
            AddLine(tr, ms, new Point3d(0.0, 0.0, 0.0), new Point3d(0.0, 700.0, 0.0), 8);
        }

        // 14. Tê vuông 90° (Unit: cổ nhánh W=1000, cao cổ 600mm)
        private static void BuildRectTee90(Transaction tr, BlockTableRecord ms)
        {
            AddLine(tr, ms, new Point3d(-500.0, 0.0, 0.0), new Point3d(-500.0, 600.0, 0.0));
            AddLine(tr, ms, new Point3d(500.0, 0.0, 0.0), new Point3d(500.0, 600.0, 0.0));
            AddLine(tr, ms, new Point3d(-500.0, 0.0, 0.0), new Point3d(500.0, 0.0, 0.0));
            AddLine(tr, ms, new Point3d(-500.0, 600.0, 0.0), new Point3d(500.0, 600.0, 0.0));
        }

        // 14B. Tê bo cong 2 chiều (Radius Tee - chuẩn tuyến hành lang trên bản vẽ mẫu, Unit: cổ W=1000, cao 700mm)
        private static void BuildRectRadiusTee(Transaction tr, BlockTableRecord ms)
        {
            // Cung bo cong phía đón gió (-X) và phía xuôi gió (+X)
            AddArc(tr, ms, new Point3d(-1000.0, 500.0, 0.0), 500.0, -Math.PI * 0.5, 0.0);
            AddArc(tr, ms, new Point3d(1000.0, 500.0, 0.0), 500.0, Math.PI, Math.PI * 1.5);
            // Cổ thẳng ra bích
            AddLine(tr, ms, new Point3d(-500.0, 500.0, 0.0), new Point3d(-500.0, 700.0, 0.0));
            AddLine(tr, ms, new Point3d(500.0, 500.0, 0.0), new Point3d(500.0, 700.0, 0.0));
            AddLine(tr, ms, new Point3d(-500.0, 700.0, 0.0), new Point3d(500.0, 700.0, 0.0));
        }

        // 15. Chạc Y 45° (Unit: W=1000, rẽ 45° lên +Y/+X)
        private static void BuildRectWye45(Transaction tr, BlockTableRecord ms)
        {
            AddLine(tr, ms, new Point3d(-707.1, 0.0, 0.0), new Point3d(0.0, 707.1, 0.0));
            AddLine(tr, ms, new Point3d(707.1, 0.0, 0.0), new Point3d(1414.2, 707.1, 0.0));
            AddLine(tr, ms, new Point3d(-750.0, 0.0, 0.0), new Point3d(750.0, 0.0, 0.0));
            AddLine(tr, ms, new Point3d(-50.0, 757.1, 0.0), new Point3d(1464.2, 657.1, 0.0));
        }

        // 16. Chuyển vuông sang tròn (Unit: L=1000, W1=1000 -> D=700)
        private static void BuildRect2Round(Transaction tr, BlockTableRecord ms)
        {
            BuildRectReducerSym(tr, ms);
            // 4 đường gân gấp vuông-tròn đặc trưng
            AddLine(tr, ms, new Point3d(100, 500, 0), new Point3d(900, 0, 0), 8);
            AddLine(tr, ms, new Point3d(100, -500, 0), new Point3d(900, 0, 0), 8);
        }

        // 17. Co Z vượt dầm (Unit: L=1000, W=1000, offset ngang = 500mm)
        private static void BuildOffsetZ(Transaction tr, BlockTableRecord ms)
        {
            AddPoly(tr, ms, new Point2d[] { new Point2d(0, 500), new Point2d(200, 500), new Point2d(800, 1000), new Point2d(1000, 1000) }, false);
            AddPoly(tr, ms, new Point2d[] { new Point2d(0, -500), new Point2d(200, -500), new Point2d(800, 0), new Point2d(1000, 0) }, false);
            AddLine(tr, ms, new Point3d(0, -550, 0), new Point3d(0, 550, 0));
            AddLine(tr, ms, new Point3d(1000, -50, 0), new Point3d(1000, 1050, 0));
            // Đường gãy giật cấp
            AddLine(tr, ms, new Point3d(200, -500, 0), new Point3d(200, 500, 0), 8);
            AddLine(tr, ms, new Point3d(800, 0, 0), new Point3d(800, 1000, 0), 8);
        }

        // 18. Nắp bịt End Cap siêu gọn (nét đóng kín chuẩn bản vẽ mẫu)
        private static void BuildEndCap(Transaction tr, BlockTableRecord ms)
        {
            AddLine(tr, ms, new Point3d(0, -500, 0), new Point3d(0, 500, 0));
            AddLine(tr, ms, new Point3d(18, -500, 0), new Point3d(18, 500, 0));
            AddLine(tr, ms, new Point3d(0, 500, 0), new Point3d(18, 500, 0));
            AddLine(tr, ms, new Point3d(0, -500, 0), new Point3d(18, -500, 0));
        }

        // 19. Ống mềm cách nhiệt lượn sóng (Unit: L=1000, D=1000)
        private static void BuildFlexDuct(Transaction tr, BlockTableRecord ms)
        {
            int steps = 20;
            Point2d[] topPts = new Point2d[steps + 1];
            Point2d[] botPts = new Point2d[steps + 1];
            for (int i = 0; i <= steps; i++)
            {
                double x = 1000.0 * i / steps;
                double wave = (i % 2 == 0) ? 45.0 : -45.0;
                topPts[i] = new Point2d(x, 500.0 + wave);
                botPts[i] = new Point2d(x, -500.0 - wave);
                if (i > 0 && i < steps && i % 2 == 0)
                {
                    AddLine(tr, ms, new Point3d(x, -480.0, 0.0), new Point3d(x, 480.0, 0.0), 8);
                }
            }
            AddPoly(tr, ms, topPts, false);
            AddPoly(tr, ms, botPts, false);
            AddLine(tr, ms, new Point3d(0, -530, 0), new Point3d(0, 530, 0));
            AddLine(tr, ms, new Point3d(1000, -530, 0), new Point3d(1000, 530, 0));
        }

        // 20. Vỏ bọc bảo ôn ngoài thành ống (Unit: L=1000, W_outer=1000)
        private static void BuildInsulBand(Transaction tr, BlockTableRecord ms)
        {
            AddLine(tr, ms, new Point3d(0, 500, 0), new Point3d(1000, 500, 0));
            AddLine(tr, ms, new Point3d(0, -500, 0), new Point3d(1000, -500, 0));
        }

        // 21. Trục đứng xuyên sàn Riser Shaft (Unit: W=1000 x H=1000, nửa tam giác chéo chuẩn shopdrawing)
        private static void BuildRiserShaft(Transaction tr, BlockTableRecord ms)
        {
            AddPoly(tr, ms, new Point2d[]
            {
                new Point2d(-500, -500),
                new Point2d(500, -500),
                new Point2d(500, 500),
                new Point2d(-500, 500)
            }, true);
            AddLine(tr, ms, new Point3d(-500, -500, 0), new Point3d(500, 500, 0));
            // Nét gạch chéo nửa trên biểu thị trục ống đứng cấp/hút
            for (double d = -400.0; d <= 400.0; d += 120.0)
            {
                double x1 = -500.0;
                double y1 = d;
                double x2 = d;
                double y2 = 500.0;
                if (y1 < -500.0) y1 = -500.0;
                if (x2 > 500.0) x2 = 500.0;
                AddLine(tr, ms, new Point3d(x1, y1, 0), new Point3d(x2, y2, 0), 8);
            }
        }

        // 22. Miệng gió khe dài Slot Diffuser (Unit: L=1000 x W=1000, gốc tại tâm (0,0))
        private static void BuildSlotDiffuser(Transaction tr, BlockTableRecord ms)
        {
            AddPoly(tr, ms, new Point2d[]
            {
                new Point2d(-500, -500),
                new Point2d(500, -500),
                new Point2d(500, 500),
                new Point2d(-500, 500)
            }, true);
            // 2 khe gió dọc song song đặc trưng của Slot Diffuser
            AddLine(tr, ms, new Point3d(-500, 180, 0), new Point3d(500, 180, 0));
            AddLine(tr, ms, new Point3d(-500, -180, 0), new Point3d(500, -180, 0));
        }

        private static ObjectId EnsureLinetype(Database db, Transaction tr, LinetypeTable ltt, string ltName, string linFile)
        {
            if (ltt.Has(ltName)) return ltt[ltName];
            try
            {
                db.LoadLineTypeFile(ltName, linFile);
                if (ltt.Has(ltName)) return ltt[ltName];
            }
            catch { }
            return ObjectId.Null;
        }

        private static void EnsureLayer(Transaction tr, LayerTable lt, string layerName, short colorIdx, ObjectId linetypeId, LineWeight lw)
        {
            if (lt.Has(layerName))
            {
                // Đồng bộ lại màu chuẩn mẫu nếu Layer đã tồn tại từ bản vẽ trước
                LayerTableRecord existing = (LayerTableRecord)tr.GetObject(lt[layerName], OpenMode.ForWrite);
                existing.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIdx);
                return;
            }
            lt.UpgradeOpen();
            LayerTableRecord ltr = new LayerTableRecord();
            ltr.Name = layerName;
            ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIdx);
            if (!linetypeId.IsNull) ltr.LinetypeObjectId = linetypeId;
            ltr.LineWeight = lw;
            lt.Add(ltr);
            tr.AddNewlyCreatedDBObject(ltr, true);
        }

        #endregion
    }
}
