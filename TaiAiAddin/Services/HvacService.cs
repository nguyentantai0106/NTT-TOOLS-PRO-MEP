using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace TaiAiAddin.Services
{
    public class HvacBlockItem
    {
        public string Name { get; set; }
        public string FileName { get; set; }
        public string FullPath { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
    }

    public class HvacDuctCalcInput
    {
        public double AirFlowCmh { get; set; }     // m3/h (vd: 1200)
        public double VelocityMs { get; set; }      // m/s (vd: 5.5)
        public double DuctHeightMm { get; set; }    // mm (vd: 250 hoặc 300)
        public double DuctLengthM { get; set; }     // m (vd: 15.0)
        public string DuctType { get; set; }        // Vuông hoặc Tròn
    }

    public class HvacDuctCalcResult
    {
        public double AirFlowCmh { get; set; }
        public double AirFlowCfm { get; set; }
        public double VelocityMs { get; set; }
        public double CrossAreaM2 { get; set; }
        public double RoundDiameterMm { get; set; }
        public double RoundStandardMm { get; set; }
        public double RectWidthMm { get; set; }
        public double RectHeightMm { get; set; }
        public double RectAspectRatio { get; set; }
        public double HydraulicDiaMm { get; set; }
        public double ActualVelocityMs { get; set; }
        public double UnitFrictionLossPam { get; set; } // Pa/m
        public double TotalFrictionLossPa { get; set; } // Pa
        public double SheetThicknessMm { get; set; }   // mm (0.58, 0.75, 0.95...)
        public double SheetMetalAreaM2 { get; set; }   // m2
        public double SheetMetalWeightKg { get; set; } // kg
    }

    public class HvacCoolingCalcInput
    {
        public string SpaceType { get; set; }       // Văn phòng, Phòng ngủ, Phòng khách, TTTM, Nhà hàng...
        public double RoomAreaM2 { get; set; }      // m2 (vd: 45.0)
        public double CeilingHeightM { get; set; }  // m (vd: 3.2)
        public double CoolingIndexWPerM2 { get; set; } // W/m2 (vd: 200)
        public double SafetyMarginPercent { get; set; } // % (vd: 10%)
    }

    public class HvacCoolingCalcResult
    {
        public double RoomAreaM2 { get; set; }
        public double RoomVolumeM3 { get; set; }
        public double SpecificLoadWPerM2 { get; set; }
        public double TotalLoadKw { get; set; }
        public double TotalLoadBtu { get; set; }
        public double TotalLoadHp { get; set; }
        public double TotalLoadRt { get; set; }
        public double RequiredAirFlowCmh { get; set; }
        public string SuggestedFcuModel { get; set; }
        public int FcuQuantity { get; set; }
        public string SuggestedVrvOutdoor { get; set; }
    }

    public class DuctRoutingParams
    {
        public string SystemType { get; set; }      // Gió cấp, Gió hồi, Gió tươi, Gió thải
        public double InitialAirFlowCmh { get; set; } // m3/h (vd: 3000)
        public double VelocityMs { get; set; }       // m/s (vd: 6.0)
        public double FixedHeightMm { get; set; }    // mm (vd: 300)
        public double StepDownPercent { get; set; }  // % giảm qua mỗi phân đoạn (vd: 20)
        public bool DrawDoubleLine { get; set; }     // Vẽ 2 nét biên ống gió
        public bool DrawElbows { get; set; }         // Tự động vẽ Co tại góc cua
        public bool DrawCenterline { get; set; }     // Vẽ đường tim
        public bool AddAnnotations { get; set; }     // Ghi nhãn kích thước WxH & Q
    }

    public class DaikinRefnetSpec
    {
        public string ModelName { get; set; }
        public string DwgFileName { get; set; }
        public double MaxKw { get; set; }
        public double GasDiaMm { get; set; }
        public double LiqDiaMm { get; set; }
        public string GasPipeStr { get; set; }
        public string LiqPipeStr { get; set; }
        public string Description { get; set; }
    }

    public class RefrigerantRoutingParams
    {
        public double TotalCoolingKw { get; set; }    // kW (vd: 28 kW ~ 10 HP)
        public double PipeSpacingMm { get; set; }     // mm cách nhau giữa 2 ống gas & lỏng (vd: 60)
        public bool InsertRefnetJoints { get; set; }  // Tự động chèn bộ chia gas Daikin
        public bool DrawCombinedDrain { get; set; }   // Vẽ kèm ống nước ngưng
        public double DrainSlopePercent { get; set; } // Độ dốc nước ngưng (% vd: 1.0)
        public bool AddAnnotations { get; set; }      // Ghi nhãn cỡ ống
        public double TextHeight { get; set; }        // Cỡ chữ ghi nhãn theo tỷ lệ bản vẽ (vd: 200mm cho 1/100)
    }

    public class DrainRoutingParams
    {
        public double TotalCoolingKw { get; set; }    // kW để tính cỡ ống
        public double SlopePercent { get; set; }      // % (vd: 1.0 hoặc 2.0)
        public double StartElevationM { get; set; }   // m (vd: 2.8m)
        public bool AddSlopeArrow { get; set; }       // Vẽ mũi tên dốc
        public bool AddAnnotations { get; set; }      // Ghi nhãn độ dốc
    }

    public class HvacService
    {
        public const string LayerHvacDuct = "MEP_HVAC_ONG_GIO";
        public const string LayerHvacDuctSupply = "MEP_HVAC_ONG_CAP";
        public const string LayerHvacDuctReturn = "MEP_HVAC_ONG_HOI";
        public const string LayerHvacDuctFresh = "MEP_HVAC_ONG_TUOI";
        public const string LayerHvacDuctExhaust = "MEP_HVAC_ONG_THAI";
        public const string LayerHvacCenterline = "MEP_HVAC_DUONG_TIM";
        public const string LayerHvacDiffuser = "MEP_HVAC_MIENG_GIO";
        public const string LayerHvacEquipment = "MEP_HVAC_THIET_BI";
        public const string LayerHvacTable = "MEP_HVAC_BANG_TINH";
        public const string LayerHvacGasPipe = "MEP_HVAC_ONG_DONG_GAS";
        public const string LayerHvacLiqPipe = "MEP_HVAC_ONG_DONG_LONG";
        public const string LayerHvacRefnet = "MEP_HVAC_BO_CHIA_GAS";
        public const double MinRefnetToRefnetGapMm = 1000.0;
        public const double MinRefnetToElbowGapMm = 500.0;

        private static bool IsPointNearAnyRefnet(Transaction tr, BlockTableRecord btr, Point3d pt)
        {
            const double blockLen = 452.671;
            Point3d p2d = new Point3d(pt.X, pt.Y, 0.0);
            foreach (ObjectId id in btr)
            {
                if (id.ObjectClass.DxfName != "INSERT") continue;
                BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                if (br == null || br.IsErased) continue;
                if (!string.Equals(br.Layer, LayerHvacRefnet, StringComparison.OrdinalIgnoreCase) &&
                    (br.Name == null || br.Name.IndexOf("BOCHIAGA", StringComparison.OrdinalIgnoreCase) < 0))
                    continue;
                Vector3d rDir = new Vector3d(Math.Cos(br.Rotation), Math.Sin(br.Rotation), 0.0).GetNormal();
                Point3d rIns = new Point3d(br.Position.X, br.Position.Y, 0.0);
                Point3d rProj = rIns + rDir * blockLen;
                if (p2d.DistanceTo(rIns) <= 80.0 || p2d.DistanceTo(rProj) <= 80.0) return true;
            }
            return false;
        }
        public const string LayerHvacDrain = "MEP_HVAC_ONG_NUOC_NGUNG";
        public const string LayerHvacAiRiser = "MEP_HVAC_AI_TRUC_DUNG";

        private static readonly short[] ClusterPipeColors = new short[] { 1, 3, 30, 6, 4, 5, 2, 140 };

        public static string GetClusterGasLayer(int clusterIndex, out short colorIndex)
        {
            int idx = Math.Max(1, clusterIndex);
            colorIndex = ClusterPipeColors[(idx - 1) % ClusterPipeColors.Length];
            return string.Format("{0}_CUM{1}", LayerHvacGasPipe, idx);
        }

        public static bool IsGasPipeLayer(string layerName)
        {
            return !string.IsNullOrEmpty(layerName) &&
                   layerName.StartsWith(LayerHvacGasPipe, StringComparison.OrdinalIgnoreCase);
        }

        public static string GetPrimaryLibraryPath()
        {
            string primary = @"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\Thư Viện\DHKK";
            if (Directory.Exists(primary)) return primary;

            string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thu Viện\DHKK");
            if (Directory.Exists(appData)) return appData;

            string localBundle = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"Thu Viện\DHKK");
            if (Directory.Exists(localBundle)) return localBundle;

            return primary;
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
                if (ed != null) ed.WriteMessage(string.Format("\n[LỖI] Không thể mở thư mục thư viện ĐHKK: {0}", ex.Message));
            }
        }

        public static List<HvacBlockItem> GetCatalog()
        {
            var list = new List<HvacBlockItem>();
            string dir = GetPrimaryLibraryPath();

            if (Directory.Exists(dir))
            {
                try
                {
                    string[] files = Directory.GetFiles(dir, "*.dwg", SearchOption.AllDirectories);
                    Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                    string rootTrim = dir.TrimEnd('\\', '/');
                    foreach (string f in files)
                    {
                        string fileName = Path.GetFileName(f);
                        string dirName = Path.GetDirectoryName(f);
                        string relDir = "";
                        if (!string.IsNullOrEmpty(dirName) && dirName.Length > rootTrim.Length &&
                            dirName.StartsWith(rootTrim, StringComparison.OrdinalIgnoreCase))
                        {
                            relDir = dirName.Substring(rootTrim.Length).TrimStart('\\', '/');
                        }

                        string category = "ĐHKK";
                        if (!string.IsNullOrEmpty(relDir))
                        {
                            category = relDir;
                        }
                        else
                        {
                            if (fileName.IndexOf("Bo_Chia_Gas", StringComparison.OrdinalIgnoreCase) >= 0 || fileName.IndexOf("BOCHIAGA", StringComparison.OrdinalIgnoreCase) >= 0) category = "Bộ Chia Gas Daikin";
                            else if (fileName.IndexOf("Dan_Lanh", StringComparison.OrdinalIgnoreCase) >= 0 || fileName.IndexOf("Dan_Nong", StringComparison.OrdinalIgnoreCase) >= 0) category = "Thiết Bị Lạnh";
                            else if (fileName.IndexOf("Mieng_Gio", StringComparison.OrdinalIgnoreCase) >= 0 || fileName.IndexOf("Mieng gio", StringComparison.OrdinalIgnoreCase) >= 0) category = "Miệng Gió";
                            else if (fileName.IndexOf("Van_", StringComparison.OrdinalIgnoreCase) >= 0 || fileName.IndexOf("Van ", StringComparison.OrdinalIgnoreCase) >= 0) category = "Van Gió";
                            else if (fileName.IndexOf("Quat_", StringComparison.OrdinalIgnoreCase) >= 0) category = "Thông Gió";
                            else category = "Phụ Kiện";
                        }

                        list.Add(new HvacBlockItem
                        {
                            Name = Path.GetFileNameWithoutExtension(fileName),
                            FileName = fileName,
                            FullPath = f,
                            Category = category,
                            Description = string.Format("[{0}] {1}", category, fileName)
                        });
                    }
                }
                catch { }
            }

            if (list.Count == 0)
            {
                list.AddRange(new[]
                {
                    new HvacBlockItem { Name = "Mieng_Gio_Khuech_Tan_Vuong", FileName = "Mieng_Gio_Khuech_Tan_Vuong.dwg", Category = "Miệng Gió", Description = "Miệng cấp 600x600 nan khuếch tán 4 hướng" },
                    new HvacBlockItem { Name = "Mieng_Gio_Hoi_Khe_Slot", FileName = "Mieng_Gio_Hoi_Khe_Slot.dwg", Category = "Miệng Gió", Description = "Miệng gió hồi nan tuyến tính dài 1000x150" },
                    new HvacBlockItem { Name = "Mieng_Gio_Nan_Louver", FileName = "Mieng_Gio_Nan_Louver.dwg", Category = "Miệng Gió", Description = "Louver lấy gió tươi / thải gió chắn mưa 800x400" },
                    new HvacBlockItem { Name = "Dan_Lanh_FCU_Giau_Tran", FileName = "Dan_Lanh_FCU_Giau_Tran.dwg", Category = "Thiết Bị Lạnh", Description = "Ducted FCU 1000x500 kèm bầu cấp/hồi gió" },
                    new HvacBlockItem { Name = "Dan_Nong_VRV_VRF", FileName = "Dan_Nong_VRV_VRF.dwg", Category = "Thiết Bị Lạnh", Description = "Cụm dàn nóng 1200x800 giải nhiệt gió ngoài trời" },
                    new HvacBlockItem { Name = "Quat_Thong_Gio_Gan_Tran", FileName = "Quat_Thong_Gio_Gan_Tran.dwg", Category = "Thông Gió", Description = "Quạt hút âm trần D300/D150 nối ống gió" },
                    new HvacBlockItem { Name = "Van_Gio_Tron_VCD", FileName = "Van_Gio_Tron_VCD.dwg", Category = "Van Gió", Description = "Volume Control Damper ống tròn tay gạt" },
                    new HvacBlockItem { Name = "Van_Gio_Vuong_VCD", FileName = "Van_Gio_Vuong_VCD.dwg", Category = "Van Gió", Description = "Volume Control Damper ống vuông nhiều cánh" },
                    new HvacBlockItem { Name = "Van_Dap_Lua_FD", FileName = "Van_Dap_Lua_FD.dwg", Category = "Van Gió", Description = "Cầu chì nóng chảy 70°C tự ngắt khi có cháy" },
                    new HvacBlockItem { Name = "Ong_Mem_Cach_Nhiet", FileName = "Ong_Mem_Cach_Nhiet.dwg", Category = "Phụ Kiện", Description = "Flexible duct bọc bông thủy tinh cách nhiệt D200" },
                    new HvacBlockItem { Name = "Cua_Tham_Ong_Gio", FileName = "Cua_Tham_Ong_Gio.dwg", Category = "Phụ Kiện", Description = "Access door 400x400 lắp trên thân ống gió" },
                    new HvacBlockItem { Name = "Bo_Chia_Gas_Daikin_KHRQ22M20T", FileName = "Bo_Chia_Gas_Daikin_KHRQ22M20T.dwg", Category = "Bộ Chia Gas Daikin", Description = "Refnet Y-Joint nhánh hơi D15.9, lỏng D9.5" },
                    new HvacBlockItem { Name = "Bo_Chia_Gas_Daikin_KHRQ22M29T", FileName = "Bo_Chia_Gas_Daikin_KHRQ22M29T.dwg", Category = "Bộ Chia Gas Daikin", Description = "Refnet Y-Joint nhánh hơi D22.2, lỏng D9.5" },
                    new HvacBlockItem { Name = "Bo_Chia_Gas_Daikin_KHRQ22M64T", FileName = "Bo_Chia_Gas_Daikin_KHRQ22M64T.dwg", Category = "Bộ Chia Gas Daikin", Description = "Refnet Y-Joint nhánh hơi D28.6, lỏng D12.7" },
                    new HvacBlockItem { Name = "Bo_Chia_Gas_Daikin_KHRQ22M75T", FileName = "Bo_Chia_Gas_Daikin_KHRQ22M75T.dwg", Category = "Bộ Chia Gas Daikin", Description = "Refnet Y-Joint nhánh hơi D34.9, lỏng D15.9" },
                    new HvacBlockItem { Name = "Bo_Chia_Gas_Daikin_Header_8Nga", FileName = "Bo_Chia_Gas_Daikin_Header_8Nga.dwg", Category = "Bộ Chia Gas Daikin", Description = "Refnet Header 8 ngã chia đồng thời các dàn lạnh" }
                });
            }

            return list;
        }

        public static void EnsureLayer(Database db, Transaction tr, string layerName, short colorIndex)
        {
            if (db == null || tr == null || string.IsNullOrEmpty(layerName)) return;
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

        public static ObjectId EnsureBlockImported(Database targetDb, string blockName, string dwgFileName)
        {
            if (targetDb == null || string.IsNullOrEmpty(blockName)) return ObjectId.Null;

            using (Transaction tr = targetDb.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(targetDb.BlockTableId, OpenMode.ForRead);
                if (bt.Has(blockName))
                {
                    return bt[blockName];
                }
                tr.Commit();
            }

            string filePath = dwgFileName;
            if (!File.Exists(filePath))
            {
                string libraryDir = GetPrimaryLibraryPath();
                filePath = Path.Combine(libraryDir, dwgFileName);
                if (!File.Exists(filePath) && Directory.Exists(libraryDir))
                {
                    try
                    {
                        string onlyFileName = Path.GetFileName(dwgFileName);
                        string[] found = Directory.GetFiles(libraryDir, onlyFileName, SearchOption.AllDirectories);
                        if (found.Length > 0) filePath = found[0];
                    }
                    catch { }
                }

                if (!File.Exists(filePath))
                {
                    string altDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thu Viện\DHKK");
                    if (Directory.Exists(altDir))
                    {
                        try
                        {
                            string onlyFileName = Path.GetFileName(dwgFileName);
                            string[] found = Directory.GetFiles(altDir, onlyFileName, SearchOption.AllDirectories);
                            if (found.Length > 0) filePath = found[0];
                        }
                        catch { }
                    }
                }
            }

            if (File.Exists(filePath))
            {
                try
                {
                    using (Database sourceDb = new Database(false, true))
                    {
                        sourceDb.ReadDwgFile(filePath, FileOpenMode.OpenForReadAndAllShare, true, "");
                        return targetDb.Insert(blockName, sourceDb, true);
                    }
                }
                catch { }
            }

            // Fallback nếu không tìm thấy file dwg
            using (Transaction tr = targetDb.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(targetDb.BlockTableId, OpenMode.ForRead);
                if (bt.Has(blockName)) return bt[blockName];

                bt.UpgradeOpen();
                BlockTableRecord btr = new BlockTableRecord();
                btr.Name = blockName;

                Polyline pl = new Polyline();
                pl.AddVertexAt(0, new Point2d(-300, -300), 0, 0, 0);
                pl.AddVertexAt(1, new Point2d(300, -300), 0, 0, 0);
                pl.AddVertexAt(2, new Point2d(300, 300), 0, 0, 0);
                pl.AddVertexAt(3, new Point2d(-300, 300), 0, 0, 0);
                pl.Closed = true;
                pl.Color = Color.FromColorIndex(ColorMethod.ByAci, 4);
                btr.AppendEntity(pl);

                Line l1 = new Line(new Point3d(-300, -300, 0), new Point3d(300, 300, 0));
                l1.Color = Color.FromColorIndex(ColorMethod.ByAci, 4);
                btr.AppendEntity(l1);

                Line l2 = new Line(new Point3d(-300, 300, 0), new Point3d(300, -300, 0));
                l2.Color = Color.FromColorIndex(ColorMethod.ByAci, 4);
                btr.AppendEntity(l2);

                ObjectId btrId = bt.Add(btr);
                tr.AddNewlyCreatedDBObject(btr, true);
                tr.Commit();
                return btrId;
            }
        }

        public static void InsertSingleBlockWithPrompt(Document doc, string blockName, string dwgFileName)
        {
            if (doc == null) return;
            Editor ed = doc.Editor;

            using (DocumentLock docLock = doc.LockDocument())
            {
                PromptPointOptions ppo = new PromptPointOptions(string.Format("\n[ĐHKK] Chọn vị trí đặt Block {0}: ", blockName));
                PromptPointResult ppr = ed.GetPoint(ppo);
                if (ppr.Status != PromptStatus.OK) return;

                Point3d ucsPt = ppr.Value;
                Point3d wcsPt = ucsPt.TransformBy(ed.CurrentUserCoordinateSystem);

                Database db = doc.Database;
                ObjectId blockId = EnsureBlockImported(db, blockName, dwgFileName);
                if (blockId.IsNull)
                {
                    ed.WriteMessage("\n[LỖI] Không thể nạp block " + blockName);
                    return;
                }

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerHvacEquipment, 4);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    BlockReference bref = new BlockReference(wcsPt, blockId);
                    bref.Layer = LayerHvacEquipment;
                    bref.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);

                    btr.AppendEntity(bref);
                    tr.AddNewlyCreatedDBObject(bref, true);
                    tr.Commit();
                }

                ed.WriteMessage(string.Format("\n[ĐHKK] Đã chèn {0} vào tọa độ ({1:F0}, {2:F0}).", blockName, wcsPt.X, wcsPt.Y));
            }
        }

        // --- TÍNH TOÁN KÍCH THƯỚC ỐNG GIÓ ---
        public static HvacDuctCalcResult CalculateDuctSize(HvacDuctCalcInput input)
        {
            if (input == null) throw new ArgumentNullException("input");

            double qCmh = Math.Max(10.0, input.AirFlowCmh);
            double vMs = Math.Max(1.0, input.VelocityMs);
            double lengthM = Math.Max(1.0, input.DuctLengthM);

            double qCfm = qCmh / 1.699;
            double areaM2 = (qCmh / 3600.0) / vMs;

            // Đường kính ống tròn tương đương
            double dCalcMm = Math.Sqrt((4.0 * areaM2) / Math.PI) * 1000.0;
            double dStandardMm = RoundToStandardDuctDia(dCalcMm);

            // Kích thước ống chữ nhật W x H
            double heightMm = input.DuctHeightMm > 50.0 ? input.DuctHeightMm : 250.0;
            double widthCalcMm = (areaM2 / (heightMm / 1000.0)) * 1000.0;
            double widthStandardMm = Math.Ceiling(widthCalcMm / 50.0) * 50.0;
            if (widthStandardMm < 100.0) widthStandardMm = 100.0;

            double aspectRatio = Math.Max(widthStandardMm, heightMm) / Math.Min(widthStandardMm, heightMm);
            double actualAreaM2 = (widthStandardMm * heightMm) / 1000000.0;
            double actualVelocity = (qCmh / 3600.0) / actualAreaM2;

            // Đường kính thủy lực Dh = 2 * W * H / (W + H)
            double dhM = (2.0 * (widthStandardMm / 1000.0) * (heightMm / 1000.0)) / ((widthStandardMm + heightMm) / 1000.0);
            double dhMm = dhM * 1000.0;

            // Tổn thất ma sát đơn vị: Colebrook / ASHRAE (Pa/m)
            double unitLossPam = 0.0242 * Math.Pow(actualVelocity, 1.852) / Math.Pow(dhM, 1.269);
            if (unitLossPam < 0.05) unitLossPam = 0.05;
            double totalFrictionLossPa = unitLossPam * lengthM;

            // Tra chiều dày tôn mạ kẽm theo SMACNA / TCVN
            double maxSideMm = Math.Max(widthStandardMm, heightMm);
            double thicknessMm = 0.58;
            if (maxSideMm <= 300.0) thicknessMm = 0.58;
            else if (maxSideMm <= 750.0) thicknessMm = 0.75;
            else if (maxSideMm <= 1000.0) thicknessMm = 0.95;
            else if (maxSideMm <= 1500.0) thicknessMm = 1.15;
            else thicknessMm = 1.20;

            // Diện tích tôn và khối lượng (bao gồm 20% phụ kiện, bích ghép)
            double sheetAreaM2 = 2.0 * ((widthStandardMm + heightMm) / 1000.0) * lengthM;
            double sheetWeightKg = sheetAreaM2 * thicknessMm * 7.85 * 1.20;

            return new HvacDuctCalcResult
            {
                AirFlowCmh = qCmh,
                AirFlowCfm = qCfm,
                VelocityMs = vMs,
                CrossAreaM2 = areaM2,
                RoundDiameterMm = dCalcMm,
                RoundStandardMm = dStandardMm,
                RectWidthMm = widthStandardMm,
                RectHeightMm = heightMm,
                RectAspectRatio = aspectRatio,
                HydraulicDiaMm = dhMm,
                ActualVelocityMs = actualVelocity,
                UnitFrictionLossPam = unitLossPam,
                TotalFrictionLossPa = totalFrictionLossPa,
                SheetThicknessMm = thicknessMm,
                SheetMetalAreaM2 = sheetAreaM2,
                SheetMetalWeightKg = sheetWeightKg
            };
        }

        private static double RoundToStandardDuctDia(double dMm)
        {
            double[] std = new double[] { 100, 125, 150, 200, 250, 300, 350, 400, 450, 500, 550, 600, 650, 700, 800, 900, 1000, 1100, 1200 };
            foreach (double s in std)
            {
                if (s >= dMm) return s;
            }
            return Math.Ceiling(dMm / 50.0) * 50.0;
        }

        // --- TÍNH TOÁN CÔNG SUẤT LẠNH FCU / VRV ---
        public static HvacCoolingCalcResult CalculateCoolingLoad(HvacCoolingCalcInput input)
        {
            if (input == null) throw new ArgumentNullException("input");

            double area = Math.Max(5.0, input.RoomAreaM2);
            double height = Math.Max(2.4, input.CeilingHeightM);
            double volume = area * height;

            double specificLoad = input.CoolingIndexWPerM2 > 50.0 ? input.CoolingIndexWPerM2 : 200.0;
            double margin = 1.0 + (Math.Max(0.0, input.SafetyMarginPercent) / 100.0);

            double totalWatt = area * specificLoad * margin;
            double totalKw = totalWatt / 1000.0;
            double totalBtu = totalWatt * 3.41214;
            double totalHp = totalBtu / 9000.0;
            double totalRt = totalBtu / 12000.0;

            double airFlowCmh = (totalWatt / (1.204 * 1.005 * 9.0)) * 3.6;

            int qtyFcu = 1;
            string fcuModel = "";
            if (totalKw <= 3.6)
            {
                qtyFcu = 1;
                fcuModel = "01 x FCU 12.000 BTU/h (3.5 kW / 1.5 HP) - Lưu lượng ~600 CMH";
            }
            else if (totalKw <= 5.4)
            {
                qtyFcu = 1;
                fcuModel = "01 x FCU 18.000 BTU/h (5.3 kW / 2.0 HP) - Lưu lượng ~850 CMH";
            }
            else if (totalKw <= 7.2)
            {
                qtyFcu = 1;
                fcuModel = "01 x FCU 24.000 BTU/h (7.1 kW / 2.5 HP) - Lưu lượng ~1150 CMH";
            }
            else if (totalKw <= 10.5)
            {
                qtyFcu = 1;
                fcuModel = "01 x FCU 36.000 BTU/h (10.5 kW / 4.0 HP) - Lưu lượng ~1700 CMH";
            }
            else
            {
                qtyFcu = (int)Math.Ceiling(totalKw / 7.1);
                fcuModel = string.Format("{0:D2} x FCU 24.000 BTU/h (7.1 kW / 2.5 HP) - Lưu lượng ~{1:F0} CMH/máy", qtyFcu, airFlowCmh / qtyFcu);
            }

            double vrvHpRequired = totalHp / 1.20;
            string vrvOutdoor = "";
            if (vrvHpRequired <= 8.0) vrvOutdoor = "Dàn nóng VRV 8 HP (Công suất lạnh 22.4 kW)";
            else if (vrvHpRequired <= 10.0) vrvOutdoor = "Dàn nóng VRV 10 HP (Công suất lạnh 28.0 kW)";
            else if (vrvHpRequired <= 12.0) vrvOutdoor = "Dàn nóng VRV 12 HP (Công suất lạnh 33.5 kW)";
            else if (vrvHpRequired <= 14.0) vrvOutdoor = "Dàn nóng VRV 14 HP (Công suất lạnh 40.0 kW)";
            else if (vrvHpRequired <= 16.0) vrvOutdoor = "Dàn nóng VRV 16 HP (Công suất lạnh 45.0 kW)";
            else if (vrvHpRequired <= 20.0) vrvOutdoor = "Dàn nóng VRV 20 HP (Công suất lạnh 56.0 kW)";
            else
            {
                int mod = (int)Math.Ceiling(vrvHpRequired / 16.0);
                vrvOutdoor = string.Format("Cụm {0} Modul VRV {1:F0} HP (Tổng công suất ~{2:F1} kW)", mod, mod * 16.0, mod * 45.0);
            }

            return new HvacCoolingCalcResult
            {
                RoomAreaM2 = area,
                RoomVolumeM3 = volume,
                SpecificLoadWPerM2 = specificLoad,
                TotalLoadKw = totalKw,
                TotalLoadBtu = totalBtu,
                TotalLoadHp = totalHp,
                TotalLoadRt = totalRt,
                RequiredAirFlowCmh = airFlowCmh,
                SuggestedFcuModel = fcuModel,
                FcuQuantity = qtyFcu,
                SuggestedVrvOutdoor = vrvOutdoor
            };
        }

        // --- TIÊU CHUẨN BỘ CHIA GAS & ỐNG ĐỒNG DAIKIN VRV (8 CẤP) ---
        public static DaikinRefnetSpec GetDaikinRefnetByCapacity(double capacityKw)
        {
            if (capacityKw <= 5.6)
            {
                return new DaikinRefnetSpec
                {
                    ModelName = "Bo_Chia_Gas_Daikin_KHRQ22M20T",
                    DwgFileName = "Bo_Chia_Gas_Daikin_KHRQ22M20T.dwg",
                    MaxKw = 5.6,
                    GasDiaMm = 12.7,
                    LiqDiaMm = 6.4,
                    GasPipeStr = "Ø12.7",
                    LiqPipeStr = "Ø6.4",
                    Description = "Nhánh dàn lạnh <= 5.6 kW (<= 2 HP)"
                };
            }
            else if (capacityKw <= 16.0)
            {
                return new DaikinRefnetSpec
                {
                    ModelName = "Bo_Chia_Gas_Daikin_KHRQ22M20T",
                    DwgFileName = "Bo_Chia_Gas_Daikin_KHRQ22M20T.dwg",
                    MaxKw = 16.0,
                    GasDiaMm = 15.9,
                    LiqDiaMm = 9.5,
                    GasPipeStr = "Ø15.9",
                    LiqPipeStr = "Ø9.5",
                    Description = "Bộ chia gas Daikin KHRQ22M20T (5.6 - 16 kW / 2.5 - 6 HP)"
                };
            }
            else if (capacityKw <= 22.4)
            {
                return new DaikinRefnetSpec
                {
                    ModelName = "Bo_Chia_Gas_Daikin_KHRQ22M20T",
                    DwgFileName = "Bo_Chia_Gas_Daikin_KHRQ22M20T.dwg",
                    MaxKw = 22.4,
                    GasDiaMm = 19.1,
                    LiqDiaMm = 9.5,
                    GasPipeStr = "Ø19.1",
                    LiqPipeStr = "Ø9.5",
                    Description = "Bộ chia gas Daikin KHRQ22M20T (16 - 22.4 kW / 6 - 8 HP)"
                };
            }
            else if (capacityKw <= 33.0)
            {
                return new DaikinRefnetSpec
                {
                    ModelName = "Bo_Chia_Gas_Daikin_KHRQ22M29T",
                    DwgFileName = "Bo_Chia_Gas_Daikin_KHRQ22M29T.dwg",
                    MaxKw = 33.0,
                    GasDiaMm = 22.2,
                    LiqDiaMm = 9.5,
                    GasPipeStr = "Ø22.2",
                    LiqPipeStr = "Ø9.5",
                    Description = "Bộ chia gas Daikin KHRQ22M29T (22.4 - 33 kW / 8 - 12 HP)"
                };
            }
            else if (capacityKw <= 47.0)
            {
                return new DaikinRefnetSpec
                {
                    ModelName = "Bo_Chia_Gas_Daikin_KHRQ22M64T",
                    DwgFileName = "Bo_Chia_Gas_Daikin_KHRQ22M64T.dwg",
                    MaxKw = 47.0,
                    GasDiaMm = 28.6,
                    LiqDiaMm = 12.7,
                    GasPipeStr = "Ø28.6",
                    LiqPipeStr = "Ø12.7",
                    Description = "Bộ chia gas Daikin KHRQ22M64T (33 - 47 kW / 12 - 16 HP)"
                };
            }
            else if (capacityKw <= 67.0)
            {
                return new DaikinRefnetSpec
                {
                    ModelName = "Bo_Chia_Gas_Daikin_KHRQ22M64T",
                    DwgFileName = "Bo_Chia_Gas_Daikin_KHRQ22M64T.dwg",
                    MaxKw = 67.0,
                    GasDiaMm = 28.6,
                    LiqDiaMm = 15.9,
                    GasPipeStr = "Ø28.6",
                    LiqPipeStr = "Ø15.9",
                    Description = "Bộ chia gas Daikin KHRQ22M64T (47 - 67 kW / 18 - 24 HP)"
                };
            }
            else if (capacityKw <= 95.0)
            {
                return new DaikinRefnetSpec
                {
                    ModelName = "Bo_Chia_Gas_Daikin_KHRQ22M75T",
                    DwgFileName = "Bo_Chia_Gas_Daikin_KHRQ22M75T.dwg",
                    MaxKw = 95.0,
                    GasDiaMm = 34.9,
                    LiqDiaMm = 19.1,
                    GasPipeStr = "Ø34.9",
                    LiqPipeStr = "Ø19.1",
                    Description = "Bộ chia gas Daikin KHRQ22M75T (67 - 95 kW / 26 - 34 HP)"
                };
            }
            else
            {
                return new DaikinRefnetSpec
                {
                    ModelName = "Bo_Chia_Gas_Daikin_KHRQ22M75T",
                    DwgFileName = "Bo_Chia_Gas_Daikin_KHRQ22M75T.dwg",
                    MaxKw = 120.0,
                    GasDiaMm = 41.3,
                    LiqDiaMm = 19.1,
                    GasPipeStr = "Ø41.3",
                    LiqPipeStr = "Ø19.1",
                    Description = "Bộ chia gas Daikin KHRQ22M75T (> 95 kW / > 34 HP)"
                };
            }
        }

        public static string FormatCompactPipeLabel(double capacityKw)
        {
            DaikinRefnetSpec spec = GetDaikinRefnetByCapacity(capacityKw);
            return string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "Ø{0:0.##}/Ø{1:0.##}",
                spec.GasDiaMm,
                spec.LiqDiaMm);
        }

        // --- TIÊU CHUẨN ỐNG NƯỚC NGƯNG uPVC ---
        public static string GetCondensateDrainSize(double coolingKw, out double outerDiaMm)
        {
            if (coolingKw <= 5.0)
            {
                outerDiaMm = 27.0;
                return "uPVC D27 (DN20)";
            }
            else if (coolingKw <= 15.0)
            {
                outerDiaMm = 34.0;
                return "uPVC D34 (DN25)";
            }
            else if (coolingKw <= 30.0)
            {
                outerDiaMm = 42.0;
                return "uPVC D42 (DN32)";
            }
            else
            {
                outerDiaMm = 49.0;
                return "uPVC D49 (DN40)";
            }
        }

        private static List<Point3d> ExtractPointsFromEntity(Transaction tr, Entity ent)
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
                Polyline2d p2d = ent as Polyline2d;
                if (p2d != null)
                {
                    foreach (ObjectId vId in p2d)
                    {
                        Vertex2d v = tr.GetObject(vId, OpenMode.ForRead) as Vertex2d;
                        if (v != null) rawPts.Add(v.Position);
                    }
                }
                else
                {
                    Polyline3d p3d = ent as Polyline3d;
                    if (p3d != null)
                    {
                        foreach (ObjectId vId in p3d)
                        {
                            PolylineVertex3d v = tr.GetObject(vId, OpenMode.ForRead) as PolylineVertex3d;
                            if (v != null) rawPts.Add(v.Position);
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
                }
            }

            // Lọc bỏ các điểm trùng nhau liên tiếp (khoảng cách < 1.0mm) để tránh lỗi chia 0 vector
            List<Point3d> cleanPts = new List<Point3d>();
            for (int i = 0; i < rawPts.Count; i++)
            {
                if (cleanPts.Count == 0 || cleanPts[cleanPts.Count - 1].DistanceTo(rawPts[i]) >= 1.0)
                {
                    cleanPts.Add(rawPts[i]);
                }
            }
            return cleanPts;
        }

        // --- TÌM BLOCK MIỆNG GIÓ GẦN NHẤT (< 1200mm) ---
        private static Point3d? FindNearbyDiffuser(Database db, Transaction tr, Point3d targetPt, double maxRadius)
        {
            if (db == null || tr == null) return null;
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
            Point3d? nearest = null;
            double minDist = maxRadius;

            foreach (ObjectId id in btr)
            {
                if (id.ObjectClass.DxfName == "INSERT")
                {
                    BlockReference bref = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (bref != null)
                    {
                        string bName = bref.Name.ToLowerInvariant();
                        if (bName.Contains("mieng") || bName.Contains("khuyech") || bName.Contains("louver") || 
                            bName.Contains("slot") || bName.Contains("diffuser") || bName.Contains("fcu"))
                        {
                            double d = targetPt.DistanceTo(bref.Position);
                            if (d < minDist)
                            {
                                minDist = d;
                                nearest = bref.Position;
                            }
                        }
                    }
                }
            }
            return nearest;
        }

        // --- VẼ ỐNG GIÓ TỰ ĐỘNG THEO POLYLINE ĐỊNH TUYẾN & TĂNG GIẢM SIZE ---
        public static bool RouteDuctAlongPolyline(Document doc, ObjectId plId, DuctRoutingParams p)
        {
            if (doc == null || plId.IsNull || p == null) return false;
            return RouteDuctAlongPolylines(doc, new List<ObjectId> { plId }, p);
        }

        // --- VẼ ỐNG GIÓ TỰ ĐỘNG THEO CHÙM POLYLINE (TRỤC CHÍNH + NHÁNH RẼ, GÓT GIÀY, CO & ĐẤU NỐI MIỆNG GIÓ 300MM) ---
        public static bool RouteDuctAlongPolylines(Document doc, List<ObjectId> plIds, DuctRoutingParams p)
        {
            if (doc == null || plIds == null || plIds.Count == 0 || p == null) return false;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId knmBlockId = EnsureBlockImported(db, "NTT_Khop noi mem vuong", "NTT_Khop noi mem vuong.dwg");

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    string ductLayer = LayerHvacDuctSupply;
                    short ductColor = 4; // Cyan cho gió cấp
                    string sysName = p.SystemType ?? "Gió cấp";
                    if (sysName.Contains("hồi") || sysName.Contains("Hồi"))
                    {
                        ductLayer = LayerHvacDuctReturn;
                        ductColor = 2; // Yellow
                    }
                    else if (sysName.Contains("tươi") || sysName.Contains("Tươi"))
                    {
                        ductLayer = LayerHvacDuctFresh;
                        ductColor = 3; // Green
                    }
                    else if (sysName.Contains("thải") || sysName.Contains("Thải") || sysName.Contains("khói"))
                    {
                        ductLayer = LayerHvacDuctExhaust;
                        ductColor = 1; // Red
                    }

                    EnsureLayer(db, tr, ductLayer, ductColor);
                    EnsureLayer(db, tr, LayerHvacCenterline, 8); // Gray
                    EnsureLayer(db, tr, LayerHvacEquipment, 6);  // Magenta cho khớp nối mềm

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    double q0 = Math.Max(200.0, p.InitialAirFlowCmh);
                    double vMs = Math.Max(2.0, p.VelocityMs);
                    double hMm = Math.Max(150.0, p.FixedHeightMm);
                    double stepDown = Math.Max(0.0, p.StepDownPercent);

                    int totalDuctSegments = 0;

                    for (int plIdx = 0; plIdx < plIds.Count; plIdx++)
                    {
                        ObjectId plId = plIds[plIdx];
                        Entity ent = tr.GetObject(plId, OpenMode.ForRead) as Entity;
                        if (ent == null) continue;

                        List<Point3d> pts = ExtractPointsFromEntity(tr, ent);
                        if (pts.Count < 2) continue;

                        int segCount = pts.Count - 1;
                        List<double> segWidths = new List<double>();
                        List<double> segFlows = new List<double>();

                        double plStartFlow = (plIdx == 0) ? q0 : Math.Max(200.0, q0 * 0.4);
                        for (int i = 0; i < segCount; i++)
                        {
                            double qSeg = Math.Max(150.0, plStartFlow * (1.0 - (stepDown / 100.0) * i));
                            double areaReq = (qSeg / 3600.0) / vMs;
                            double wCalc = (areaReq / (hMm / 1000.0)) * 1000.0;
                            double wSeg = Math.Max(150.0, Math.Ceiling(wCalc / 50.0) * 50.0);
                            segWidths.Add(wSeg);
                            segFlows.Add(qSeg);
                        }

                        for (int i = 0; i < segCount; i++)
                        {
                            Point3d pA = pts[i];
                            Point3d pB = pts[i + 1];
                            double dist = pA.DistanceTo(pB);
                            if (dist < 10.0) continue;

                            Vector3d dir = (pB - pA).GetNormal();
                            Vector3d normal = new Vector3d(-dir.Y, dir.X, 0);

                            double w = segWidths[i];
                            double halfW = w / 2.0;

                            bool isLastSeg = (i == segCount - 1);
                            Point3d actualEnd = pB;

                            if (isLastSeg)
                            {
                                Point3d? diffPos = FindNearbyDiffuser(db, tr, pB, 1200.0);
                                if (diffPos.HasValue)
                                {
                                    Point3d dPt = diffPos.Value;
                                    Vector3d toDiff = (dPt - pA).GetNormal();
                                    double distToDiff = pA.DistanceTo(dPt);
                                    if (distToDiff > 350.0)
                                    {
                                        actualEnd = dPt - toDiff * 300.0;

                                        if (!knmBlockId.IsNull)
                                        {
                                            BlockReference brefKnm = new BlockReference(actualEnd, knmBlockId);
                                            brefKnm.Layer = LayerHvacEquipment;
                                            brefKnm.Rotation = Math.Atan2(toDiff.Y, toDiff.X);
                                            double scaleW = Math.Max(0.4, w / 400.0);
                                            brefKnm.ScaleFactors = new Scale3d(1.0, scaleW, 1.0);
                                            btr.AppendEntity(brefKnm);
                                            tr.AddNewlyCreatedDBObject(brefKnm, true);
                                        }

                                        Point3d flexStart = actualEnd + toDiff * 200.0;
                                        Line flexLineL = new Line(flexStart + normal * (halfW * 0.7), dPt + normal * (halfW * 0.7));
                                        Line flexLineR = new Line(flexStart - normal * (halfW * 0.7), dPt - normal * (halfW * 0.7));
                                        flexLineL.Layer = ductLayer; flexLineL.Color = Color.FromColorIndex(ColorMethod.ByAci, 6);
                                        flexLineR.Layer = ductLayer; flexLineR.Color = Color.FromColorIndex(ColorMethod.ByAci, 6);
                                        btr.AppendEntity(flexLineL); tr.AddNewlyCreatedDBObject(flexLineL, true);
                                        btr.AppendEntity(flexLineR); tr.AddNewlyCreatedDBObject(flexLineR, true);
                                    }
                                }
                            }

                            Point3d leftA = pA + normal * halfW;
                            Point3d leftB = actualEnd + normal * halfW;
                            Point3d rightA = pA - normal * halfW;
                            Point3d rightB = actualEnd - normal * halfW;

                            if (p.DrawDoubleLine)
                            {
                                if (plIdx > 0 && i == 0)
                                {
                                    Point3d heelPt = leftA - dir * 150.0 + normal * 40.0;
                                    Line shoeLine1 = new Line(heelPt, leftA);
                                    shoeLine1.Layer = ductLayer; shoeLine1.Color = Color.FromColorIndex(ColorMethod.ByAci, ductColor);
                                    btr.AppendEntity(shoeLine1); tr.AddNewlyCreatedDBObject(shoeLine1, true);

                                    Line shoeLine2 = new Line(heelPt, rightA);
                                    shoeLine2.Layer = ductLayer; shoeLine2.Color = Color.FromColorIndex(ColorMethod.ByAci, ductColor);
                                    btr.AppendEntity(shoeLine2); tr.AddNewlyCreatedDBObject(shoeLine2, true);
                                }
                                else if (i == 0)
                                {
                                    Line capStart = new Line(leftA, rightA);
                                    capStart.Layer = ductLayer; capStart.Color = Color.FromColorIndex(ColorMethod.ByAci, ductColor);
                                    btr.AppendEntity(capStart); tr.AddNewlyCreatedDBObject(capStart, true);
                                }

                                Line lineL = new Line(leftA, leftB);
                                lineL.Layer = ductLayer; lineL.Color = Color.FromColorIndex(ColorMethod.ByAci, ductColor);
                                btr.AppendEntity(lineL); tr.AddNewlyCreatedDBObject(lineL, true);

                                Line lineR = new Line(rightA, rightB);
                                lineR.Layer = ductLayer; lineR.Color = Color.FromColorIndex(ColorMethod.ByAci, ductColor);
                                btr.AppendEntity(lineR); tr.AddNewlyCreatedDBObject(lineR, true);

                                Line capEnd = new Line(leftB, rightB);
                                capEnd.Layer = ductLayer; capEnd.Color = Color.FromColorIndex(ColorMethod.ByAci, ductColor);
                                btr.AppendEntity(capEnd); tr.AddNewlyCreatedDBObject(capEnd, true);

                                if (i < segCount - 1 && p.DrawElbows)
                                {
                                    Point3d pNext = pts[i + 2];
                                    Vector3d nextDir = (pNext - pB).GetNormal();
                                    Vector3d nextNorm = new Vector3d(-nextDir.Y, nextDir.X, 0);
                                    double nextW = segWidths[i + 1];

                                    Point3d nextLeftA = pB + nextNorm * (nextW / 2.0);
                                    Point3d nextRightA = pB - nextNorm * (nextW / 2.0);

                                    Line elbowL = new Line(leftB, nextLeftA);
                                    elbowL.Layer = ductLayer; elbowL.Color = Color.FromColorIndex(ColorMethod.ByAci, ductColor);
                                    btr.AppendEntity(elbowL); tr.AddNewlyCreatedDBObject(elbowL, true);

                                    Line elbowR = new Line(rightB, nextRightA);
                                    elbowR.Layer = ductLayer; elbowR.Color = Color.FromColorIndex(ColorMethod.ByAci, ductColor);
                                    btr.AppendEntity(elbowR); tr.AddNewlyCreatedDBObject(elbowR, true);
                                }
                            }

                            if (p.DrawCenterline)
                            {
                                Line cLine = new Line(pA, actualEnd);
                                cLine.Layer = LayerHvacCenterline; cLine.Color = Color.FromColorIndex(ColorMethod.ByAci, 8);
                                btr.AppendEntity(cLine); tr.AddNewlyCreatedDBObject(cLine, true);
                            }

                            double segLength = pA.DistanceTo(actualEnd);
                            if (p.AddAnnotations && segLength > 150.0)
                            {
                                Point3d midPt = pA + dir * (segLength / 2.0);
                                MText mtext = new MText();
                                mtext.Location = midPt + normal * (halfW + 35.0);
                                mtext.TextHeight = Math.Max(45.0, Math.Min(120.0, segLength / 25.0));
                                mtext.Layer = ductLayer;
                                mtext.Color = Color.FromColorIndex(ColorMethod.ByAci, ductColor);

                                double angle = Math.Atan2(dir.Y, dir.X);
                                if (angle > Math.PI / 2.0) angle -= Math.PI;
                                else if (angle < -Math.PI / 2.0) angle += Math.PI;
                                mtext.Rotation = angle;
                                mtext.Attachment = AttachmentPoint.MiddleCenter;
                                mtext.Contents = string.Format("{0:F0}x{1:F0}\\P(Q={2:F0} CMH)", w, hMm, segFlows[i]);
                                btr.AppendEntity(mtext);
                                tr.AddNewlyCreatedDBObject(mtext, true);
                            }

                            totalDuctSegments++;
                        }
                    }

                    tr.Commit();
                    ed.WriteMessage(string.Format("\n[ĐHKK] Đã vẽ thành công {0} đoạn ống gió hệ {1} (Co, Gót giày & Khớp nối mềm 300mm)!", totalDuctSegments, sysName));
                    return true;
                }
            }
        }

        public const string AppNameHvacPipe = "NTT_HVAC_PIPE";

        private static void EnsureRegApp(Database db, Transaction tr, string appName)
        {
            if (db == null || tr == null || string.IsNullOrEmpty(appName)) return;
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

        private static void SetPipeKwXData(Database db, Transaction tr, Entity ent, double kw)
        {
            if (db == null || tr == null || ent == null) return;
            EnsureRegApp(db, tr, AppNameHvacPipe);
            if (!ent.IsWriteEnabled) ent.UpgradeOpen();
            ent.XData = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, AppNameHvacPipe),
                new TypedValue((int)DxfCode.ExtendedDataReal, kw)
            );
        }

        private static double GetPipeKwXData(Entity ent)
        {
            if (ent == null || ent.XData == null) return -1.0;
            TypedValue[] tvs = ent.XData.AsArray();
            for (int i = 0; i < tvs.Length - 1; i++)
            {
                if (tvs[i].TypeCode == (int)DxfCode.ExtendedDataRegAppName &&
                    string.Equals(tvs[i].Value as string, AppNameHvacPipe, StringComparison.OrdinalIgnoreCase))
                {
                    if (tvs[i + 1].Value is double) return (double)tvs[i + 1].Value;
                }
            }
            return -1.0;
        }

        private static double InferKwFromLabel(string text, double fallbackKw)
        {
            if (string.IsNullOrEmpty(text)) return fallbackKw;
            if (text.Contains("12.7") && text.Contains("6.4")) return 5.6;
            if (text.Contains("15.9") && text.Contains("9.5")) return 14.0;
            if (text.Contains("19.1") && text.Contains("9.5")) return 20.0;
            if (text.Contains("22.2") && text.Contains("9.5")) return 28.0;
            if (text.Contains("28.6") && text.Contains("15.9")) return 56.0;
            if (text.Contains("28.6")) return 40.0;
            if (text.Contains("34.9")) return 80.0;
            if (text.Contains("41.3")) return 110.0;
            return fallbackKw;
        }

        private static MText FindGasLabelNearSegment(Database db, Transaction tr, Point3d pStart, Point3d pEnd)
        {
            Vector3d v = pEnd - pStart;
            double segLen = v.Length;
            if (segLen < 1.0) return null;
            Vector3d u = v / segLen;

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

            MText best = null;
            double bestDist = 550.0;
            foreach (ObjectId id in btr)
            {
                if (id.ObjectClass.DxfName == "MTEXT")
                {
                    MText mt = tr.GetObject(id, OpenMode.ForRead) as MText;
                    if (mt == null || mt.IsErased) continue;
                    if (!IsGasPipeLayer(mt.Layer)) continue;
                    if (string.IsNullOrEmpty(mt.Contents) || !mt.Contents.Contains("Ø")) continue;

                    double t = (mt.Location - pStart).DotProduct(u);
                    if (t >= -20.0 && t <= segLen + 20.0)
                    {
                        Point3d proj = pStart + u * t;
                        double d = mt.Location.DistanceTo(proj);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            best = mt;
                        }
                    }
                }
            }
            return best;
        }

        private static bool GetLongestStraightSegment(Entity ent, out Point3d bestA, out Point3d bestB)
        {
            bestA = Point3d.Origin;
            bestB = Point3d.Origin;
            if (ent == null) return false;

            if (ent is Line)
            {
                Line l = (Line)ent;
                bestA = l.StartPoint;
                bestB = l.EndPoint;
                return bestA.DistanceTo(bestB) > 1.0;
            }
            if (ent is Polyline)
            {
                Polyline pl = (Polyline)ent;
                double bestLen = -1.0;
                int segCount = pl.Closed ? pl.NumberOfVertices : pl.NumberOfVertices - 1;
                for (int i = 0; i < segCount; i++)
                {
                    if (pl.GetSegmentType(i) == SegmentType.Line)
                    {
                        LineSegment3d seg = pl.GetLineSegmentAt(i);
                        double len = seg.Length;
                        if (len > bestLen)
                        {
                            bestLen = len;
                            bestA = seg.StartPoint;
                            bestB = seg.EndPoint;
                        }
                    }
                }
                if (bestLen > 1.0) return true;
                if (pl.NumberOfVertices >= 2)
                {
                    bestA = pl.StartPoint;
                    bestB = pl.EndPoint;
                    return bestA.DistanceTo(bestB) > 1.0;
                }
            }
            return false;
        }

        private static MText FindGasLabelNearEntity(Database db, Transaction tr, Entity ent)
        {
            if (ent == null) return null;
            Point3d pA, pB;
            if (GetLongestStraightSegment(ent, out pA, out pB))
            {
                MText mt = FindGasLabelNearSegment(db, tr, pA, pB);
                if (mt != null) return mt;
            }
            if (ent is Polyline)
            {
                Polyline pl = (Polyline)ent;
                int segCount = pl.Closed ? pl.NumberOfVertices : pl.NumberOfVertices - 1;
                for (int i = 0; i < segCount; i++)
                {
                    if (pl.GetSegmentType(i) == SegmentType.Line)
                    {
                        LineSegment3d seg = pl.GetLineSegmentAt(i);
                        if (seg.Length >= 50.0)
                        {
                            MText mt = FindGasLabelNearSegment(db, tr, seg.StartPoint, seg.EndPoint);
                            if (mt != null) return mt;
                        }
                    }
                }
            }
            return null;
        }

        private static void ComputeReadableGasLabelPose(Point3d pStart, Point3d pEnd, double textHeight, out Point3d location, out double rotation)
        {
            double dist = pStart.DistanceTo(pEnd);
            double h = textHeight > 0 ? textHeight : 200.0;
            double offset = (dist < 3.0 * h) ? (h * 1.15 + 40.0) : (h * 0.6 + 15.0);

            Vector3d dir = (pEnd - pStart).GetNormal();
            double angle = Math.Atan2(dir.Y, dir.X);
            if (angle > Math.PI / 2.0 + 1e-4) angle -= Math.PI;
            else if (angle <= -Math.PI / 2.0 + 1e-4) angle += Math.PI;

            Vector3d uRead = new Vector3d(Math.Cos(angle), Math.Sin(angle), 0);
            Vector3d nRead = new Vector3d(-uRead.Y, uRead.X, 0);

            location = pStart + (pEnd - pStart) * 0.5 + nRead * offset;
            rotation = angle;
        }

        private static void CreateGasLabelForSegment(BlockTableRecord btr, Transaction tr, Point3d pStart, Point3d pEnd, string compactLabel, double textHeight)
        {
            CreateGasLabelForSegment(btr, tr, pStart, pEnd, compactLabel, textHeight, LayerHvacGasPipe, 1);
        }

        private static void CreateGasLabelForSegment(BlockTableRecord btr, Transaction tr, Point3d pStart, Point3d pEnd, string compactLabel, double textHeight, string layerName, short colorIndex)
        {
            double dist = pStart.DistanceTo(pEnd);
            if (dist < 50.0) return;

            double h = textHeight > 0 ? textHeight : 200.0;
            Point3d midPt;
            double angle;
            ComputeReadableGasLabelPose(pStart, pEnd, h, out midPt, out angle);

            MText mtext = new MText();
            mtext.Location = midPt;
            mtext.TextHeight = h;
            mtext.Layer = string.IsNullOrEmpty(layerName) ? LayerHvacGasPipe : layerName;
            mtext.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
            mtext.Rotation = angle;
            mtext.Attachment = AttachmentPoint.MiddleCenter;
            mtext.Contents = compactLabel;
            btr.AppendEntity(mtext);
            tr.AddNewlyCreatedDBObject(mtext, true);
        }

        private static ObjectId AddGasPipeSegmentAndLabel(
            Database db, BlockTableRecord btr, Transaction tr,
            Point3d pStart, Point3d pEnd,
            double kw, bool addAnnotations, double textHeight)
        {
            return AddGasPipeSegmentAndLabel(db, btr, tr, pStart, pEnd, kw, addAnnotations, textHeight, LayerHvacGasPipe, 1);
        }

        private static ObjectId AddGasPipeSegmentAndLabel(
            Database db, BlockTableRecord btr, Transaction tr,
            Point3d pStart, Point3d pEnd,
            double kw, bool addAnnotations, double textHeight,
            string layerName, short colorIndex)
        {
            double dist = pStart.DistanceTo(pEnd);
            if (dist <= 2.0) return ObjectId.Null;

            string targetLayer = string.IsNullOrEmpty(layerName) ? LayerHvacGasPipe : layerName;
            Polyline pl = new Polyline();
            pl.AddVertexAt(0, new Point2d(pStart.X, pStart.Y), 0.0, 0.0, 0.0);
            pl.AddVertexAt(1, new Point2d(pEnd.X, pEnd.Y), 0.0, 0.0, 0.0);
            pl.Layer = targetLayer;
            pl.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
            btr.AppendEntity(pl);
            tr.AddNewlyCreatedDBObject(pl, true);
            SetPipeKwXData(db, tr, pl, kw);

            if (addAnnotations && dist >= 50.0)
            {
                CreateGasLabelForSegment(btr, tr, pStart, pEnd, FormatCompactPipeLabel(kw), textHeight, targetLayer, colorIndex);
            }
            return pl.ObjectId;
        }

        private static ObjectId AddGasPolylineWithLeadArcAndFillets(
            Database db, BlockTableRecord btr, Transaction tr,
            bool hasLeadArc, Point3d leadArcStart, double leadArcBulge,
            List<Point3d> rawPts, double kw, bool addAnnotations, double textHeight,
            string layerName, short colorIndex, double cornerRadius)
        {
            if (rawPts == null || rawPts.Count < 1) return ObjectId.Null;

            // Lọc các điểm trùng hoặc thẳng hàng
            List<Point3d> pts = new List<Point3d>();
            for (int i = 0; i < rawPts.Count; i++)
            {
                if (pts.Count == 0 || pts[pts.Count - 1].DistanceTo(rawPts[i]) >= 2.0)
                    pts.Add(rawPts[i]);
            }
            if (!hasLeadArc && pts.Count < 2) return ObjectId.Null;

            // Loại bỏ điểm trung gian thẳng hàng (giữ đầu & cuối)
            if (pts.Count >= 3)
            {
                List<Point3d> cleaned = new List<Point3d>();
                cleaned.Add(pts[0]);
                for (int i = 1; i < pts.Count - 1; i++)
                {
                    Vector3d v1 = (pts[i] - cleaned[cleaned.Count - 1]).GetNormal();
                    Vector3d v2 = (pts[i + 1] - pts[i]).GetNormal();
                    if (v1.GetAngleTo(v2) > 0.02)
                        cleaned.Add(pts[i]);
                }
                cleaned.Add(pts[pts.Count - 1]);
                pts = cleaned;
            }

            Polyline pl = new Polyline();
            int vIdx = 0;

            if (hasLeadArc)
            {
                pl.AddVertexAt(vIdx++, new Point2d(leadArcStart.X, leadArcStart.Y), leadArcBulge, 0.0, 0.0);
            }

            if (pts.Count == 1)
            {
                pl.AddVertexAt(vIdx++, new Point2d(pts[0].X, pts[0].Y), 0.0, 0.0, 0.0);
            }
            else
            {
                pl.AddVertexAt(vIdx++, new Point2d(pts[0].X, pts[0].Y), 0.0, 0.0, 0.0);

                for (int v = 1; v < pts.Count - 1; v++)
                {
                    Point3d pPrev = pts[v - 1];
                    Point3d pCurr = pts[v];
                    Point3d pNext = pts[v + 1];

                    double lenIn = pPrev.DistanceTo(pCurr);
                    double lenOut = pCurr.DistanceTo(pNext);
                    Vector3d vIn = (pCurr - pPrev).GetNormal();
                    Vector3d vOut = (pNext - pCurr).GetNormal();
                    double turnAngle = vIn.GetAngleTo(vOut);

                    if (turnAngle > 0.05 && turnAngle < Math.PI - 0.05)
                    {
                        double halfTan = Math.Tan(turnAngle / 2.0);
                        double maxR = Math.Min(lenIn, lenOut) * 0.45 / Math.Max(0.01, halfTan);
                        double rCorner = Math.Min(cornerRadius > 0 ? cornerRadius : 100.0, maxR);
                        if (rCorner >= 15.0)
                        {
                            double dTan = rCorner * halfTan;
                            Point3d pT1 = pCurr - vIn * dTan;
                            Point3d pT2 = pCurr + vOut * dTan;

                            double crossZ = vIn.X * vOut.Y - vIn.Y * vOut.X;
                            double sign = crossZ >= 0 ? 1.0 : -1.0;
                            double bulge = sign * Math.Tan(turnAngle / 4.0);

                            if (pl.GetPoint2dAt(vIdx - 1).GetDistanceTo(new Point2d(pT1.X, pT1.Y)) >= 1.0)
                            {
                                pl.AddVertexAt(vIdx++, new Point2d(pT1.X, pT1.Y), bulge, 0.0, 0.0);
                            }
                            else
                            {
                                pl.SetBulgeAt(vIdx - 1, bulge);
                            }
                            pl.AddVertexAt(vIdx++, new Point2d(pT2.X, pT2.Y), 0.0, 0.0, 0.0);
                            continue;
                        }
                    }

                    pl.AddVertexAt(vIdx++, new Point2d(pCurr.X, pCurr.Y), 0.0, 0.0, 0.0);
                }

                Point3d pEnd = pts[pts.Count - 1];
                if (pl.GetPoint2dAt(vIdx - 1).GetDistanceTo(new Point2d(pEnd.X, pEnd.Y)) >= 1.0)
                {
                    pl.AddVertexAt(vIdx++, new Point2d(pEnd.X, pEnd.Y), 0.0, 0.0, 0.0);
                }
            }

            if (pl.NumberOfVertices < 2) return ObjectId.Null;

            string targetLayer = string.IsNullOrEmpty(layerName) ? LayerHvacGasPipe : layerName;
            pl.Layer = targetLayer;
            pl.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
            btr.AppendEntity(pl);
            tr.AddNewlyCreatedDBObject(pl, true);
            SetPipeKwXData(db, tr, pl, kw);

            if (addAnnotations)
            {
                Point3d segA, segB;
                if (GetLongestStraightSegment(pl, out segA, out segB))
                {
                    CreateGasLabelForSegment(btr, tr, segA, segB, FormatCompactPipeLabel(kw), textHeight, targetLayer, colorIndex);
                }
            }

            return pl.ObjectId;
        }

        private static void UpdateExistingGasLineSize(
            Database db, BlockTableRecord btr, Transaction tr,
            Entity pipeEnt, double newKw, bool addAnnotations, double textHeight)
        {
            if (pipeEnt == null || pipeEnt.IsErased) return;
            SetPipeKwXData(db, tr, pipeEnt, newKw);

            double h = textHeight > 0 ? textHeight : 200.0;
            Point3d segA, segB;
            if (!GetLongestStraightSegment(pipeEnt, out segA, out segB)) return;

            MText mt = FindGasLabelNearEntity(db, tr, pipeEnt);
            string newLabel = FormatCompactPipeLabel(newKw);
            if (mt != null)
            {
                Point3d midPt;
                double angle;
                ComputeReadableGasLabelPose(segA, segB, h, out midPt, out angle);

                mt.UpgradeOpen();
                mt.Contents = newLabel;
                mt.TextHeight = h;
                mt.Location = midPt;
                mt.Rotation = angle;
            }
            else if (addAnnotations && segA.DistanceTo(segB) >= 50.0)
            {
                short col = pipeEnt.Color != null && pipeEnt.Color.ColorIndex > 0 ? pipeEnt.Color.ColorIndex : (short)1;
                CreateGasLabelForSegment(btr, tr, segA, segB, newLabel, h, pipeEnt.Layer, col);
            }
        }

        public static int UpdateAllGasLabelsTextHeight(Document doc, double newTextHeight)
        {
            if (doc == null || newTextHeight <= 0) return 0;
            Database db = doc.Database;
            int count = 0;

            using (DocumentLock docLock = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                    HashSet<ObjectId> updatedLabels = new HashSet<ObjectId>();

                    foreach (ObjectId id in btr)
                    {
                        string dxf = id.ObjectClass.DxfName;
                        if (dxf == "LINE" || dxf == "LWPOLYLINE")
                        {
                            Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                            if (ent == null || ent.IsErased || !IsGasPipeLayer(ent.Layer)) continue;
                            Point3d segA, segB;
                            if (!GetLongestStraightSegment(ent, out segA, out segB)) continue;
                            MText mt = FindGasLabelNearEntity(db, tr, ent);
                            if (mt != null && !updatedLabels.Contains(mt.ObjectId))
                            {
                                Point3d midPt;
                                double angle;
                                ComputeReadableGasLabelPose(segA, segB, newTextHeight, out midPt, out angle);

                                mt.UpgradeOpen();
                                mt.TextHeight = newTextHeight;
                                mt.Location = midPt;
                                mt.Rotation = angle;
                                updatedLabels.Add(mt.ObjectId);
                                count++;
                            }
                        }
                    }

                    foreach (ObjectId id in btr)
                    {
                        if (id.ObjectClass.DxfName == "MTEXT" && !updatedLabels.Contains(id))
                        {
                            MText mt = tr.GetObject(id, OpenMode.ForRead) as MText;
                            if (mt != null && !mt.IsErased &&
                                IsGasPipeLayer(mt.Layer) &&
                                !string.IsNullOrEmpty(mt.Contents) && mt.Contents.Contains("Ø"))
                            {
                                mt.UpgradeOpen();
                                mt.TextHeight = newTextHeight;
                                updatedLabels.Add(id);
                                count++;
                            }
                        }
                    }

                    tr.Commit();
                }
            }
            if (count > 0) doc.Editor.Regen();
            return count;
        }

        private static void PropagateLoadUpstream(
            Database db, BlockTableRecord btr, Transaction tr,
            Point3d startSearchPt, double addKw, double fallbackKw, bool addAnnotations, double textHeight,
            HashSet<ObjectId> visitedIds)
        {
            Queue<Point3d> queue = new Queue<Point3d>();
            queue.Enqueue(startSearchPt);
            double tol = 35.0;

            List<Line> allLines = new List<Line>();
            List<Polyline> allPolylines = new List<Polyline>();
            List<Arc> allArcs = new List<Arc>();
            List<BlockReference> allRefnets = new List<BlockReference>();

            foreach (ObjectId id in btr)
            {
                if (visitedIds.Contains(id)) continue;
                string dxf = id.ObjectClass.DxfName;
                if (dxf == "LINE")
                {
                    Line l = tr.GetObject(id, OpenMode.ForRead) as Line;
                    if (l != null && !l.IsErased && IsGasPipeLayer(l.Layer))
                        allLines.Add(l);
                }
                else if (dxf == "LWPOLYLINE")
                {
                    Polyline pl = tr.GetObject(id, OpenMode.ForRead) as Polyline;
                    if (pl != null && !pl.IsErased && IsGasPipeLayer(pl.Layer))
                        allPolylines.Add(pl);
                }
                else if (dxf == "ARC")
                {
                    Arc a = tr.GetObject(id, OpenMode.ForRead) as Arc;
                    if (a != null && !a.IsErased && IsGasPipeLayer(a.Layer))
                        allArcs.Add(a);
                }
                else if (dxf == "INSERT")
                {
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br != null && !br.IsErased &&
                        (string.Equals(br.Layer, LayerHvacRefnet, StringComparison.OrdinalIgnoreCase) ||
                         br.Name.IndexOf("BOCHIAGA", StringComparison.OrdinalIgnoreCase) >= 0))
                        allRefnets.Add(br);
                }
            }

            while (queue.Count > 0)
            {
                Point3d pt = queue.Dequeue();

                // 1a. Nối tiếp ngược dòng qua các đoạn LWPOLYLINE có EndPoint chạm vào pt
                for (int i = 0; i < allPolylines.Count; i++)
                {
                    Polyline pl = allPolylines[i];
                    if (visitedIds.Contains(pl.ObjectId)) continue;
                    if (pl.EndPoint.DistanceTo(pt) <= tol)
                    {
                        visitedIds.Add(pl.ObjectId);
                        double oldKw = GetPipeKwXData(pl);
                        if (oldKw < 0)
                        {
                            MText mt = FindGasLabelNearEntity(db, tr, pl);
                            oldKw = (mt != null) ? InferKwFromLabel(mt.Contents, fallbackKw) : fallbackKw;
                        }
                        double newKw = oldKw + addKw;
                        UpdateExistingGasLineSize(db, btr, tr, pl, newKw, addAnnotations, textHeight);
                        queue.Enqueue(pl.StartPoint);
                    }
                }

                // 1b. Nối tiếp ngược dòng qua các đoạn Line cũ có EndPoint chạm vào pt
                for (int i = 0; i < allLines.Count; i++)
                {
                    Line l = allLines[i];
                    if (visitedIds.Contains(l.ObjectId)) continue;
                    if (l.EndPoint.DistanceTo(pt) <= tol)
                    {
                        visitedIds.Add(l.ObjectId);
                        double oldKw = GetPipeKwXData(l);
                        if (oldKw < 0)
                        {
                            MText mt = FindGasLabelNearSegment(db, tr, l.StartPoint, l.EndPoint);
                            oldKw = (mt != null) ? InferKwFromLabel(mt.Contents, fallbackKw) : fallbackKw;
                        }
                        double newKw = oldKw + addKw;
                        UpdateExistingGasLineSize(db, btr, tr, l, newKw, addAnnotations, textHeight);
                        queue.Enqueue(l.StartPoint);
                    }
                }

                // 2. Nối tiếp ngược dòng qua các cung bo Arc cũ (tương thích ngược)
                for (int i = 0; i < allArcs.Count; i++)
                {
                    Arc a = allArcs[i];
                    if (visitedIds.Contains(a.ObjectId)) continue;
                    bool hitStart = a.StartPoint.DistanceTo(pt) <= tol;
                    bool hitEnd = a.EndPoint.DistanceTo(pt) <= tol;
                    if (hitStart || hitEnd)
                    {
                        visitedIds.Add(a.ObjectId);
                        double oldKw = GetPipeKwXData(a);
                        if (oldKw >= 0) SetPipeKwXData(db, tr, a, oldKw + addKw);
                        queue.Enqueue(hitStart ? a.EndPoint : a.StartPoint);
                    }
                }

                // 3. Đi qua Bộ chia gas NTT-BOCHIAGA từ cổng ra thẳng hoặc cổng nhánh về cổng vào (Inlet)
                for (int i = 0; i < allRefnets.Count; i++)
                {
                    BlockReference br = allRefnets[i];
                    if (visitedIds.Contains(br.ObjectId)) continue;

                    double rot = br.Rotation;
                    Vector3d bDir = new Vector3d(Math.Cos(rot), Math.Sin(rot), 0);
                    Vector3d bNorm = new Vector3d(-bDir.Y, bDir.X, 0);
                    double sign = br.ScaleFactors.Y >= 0 ? 1.0 : -1.0;

                    Point3d straightOut = br.Position + bDir * 452.671;
                    Point3d branchOut = br.Position + bDir * 452.671 + bNorm * (sign * 122.834);

                    if (pt.DistanceTo(straightOut) <= tol || pt.DistanceTo(branchOut) <= tol)
                    {
                        visitedIds.Add(br.ObjectId);
                        queue.Enqueue(br.Position);
                    }
                }
            }
        }

        private static bool FindExistingHostGasPipe(
            Database db, Transaction tr, Point3d pt, HashSet<ObjectId> excludeIds,
            out Entity hostEnt, out int hostSegIdx, out Point3d segA, out Point3d segB, out Point3d projPt, out double hitT)
        {
            hostEnt = null;
            hostSegIdx = -1;
            segA = Point3d.Origin;
            segB = Point3d.Origin;
            projPt = pt;
            hitT = 0.0;

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

            double bestDist = 80.0;
            foreach (ObjectId id in btr)
            {
                if (excludeIds.Contains(id)) continue;
                string dxf = id.ObjectClass.DxfName;
                if (dxf != "LINE" && dxf != "LWPOLYLINE") continue;

                Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (ent == null || ent.IsErased) continue;
                if (!IsGasPipeLayer(ent.Layer)) continue;

                if (ent is Line)
                {
                    Line l = (Line)ent;
                    Vector3d v = l.EndPoint - l.StartPoint;
                    double len = v.Length;
                    if (len < 10.0) continue;

                    Vector3d u = v / len;
                    double t = (pt - l.StartPoint).DotProduct(u);
                    if (t >= 10.0 && t <= len - 10.0)
                    {
                        Point3d proj = l.StartPoint + u * t;
                        double d = pt.DistanceTo(proj);
                        if (d <= bestDist)
                        {
                            bestDist = d;
                            hostEnt = l;
                            hostSegIdx = 0;
                            segA = l.StartPoint;
                            segB = l.EndPoint;
                            projPt = proj;
                            hitT = t;
                        }
                    }
                }
                else if (ent is Polyline)
                {
                    Polyline pl = (Polyline)ent;
                    int segCount = pl.Closed ? pl.NumberOfVertices : pl.NumberOfVertices - 1;
                    for (int s = 0; s < segCount; s++)
                    {
                        if (pl.GetSegmentType(s) != SegmentType.Line) continue;
                        LineSegment3d ls = pl.GetLineSegmentAt(s);
                        double len = ls.Length;
                        if (len < 10.0) continue;

                        Vector3d u = (ls.EndPoint - ls.StartPoint) / len;
                        double t = (pt - ls.StartPoint).DotProduct(u);
                        if (t >= 10.0 && t <= len - 10.0)
                        {
                            Point3d proj = ls.StartPoint + u * t;
                            double d = pt.DistanceTo(proj);
                            if (d <= bestDist)
                            {
                                bestDist = d;
                                hostEnt = pl;
                                hostSegIdx = s;
                                segA = ls.StartPoint;
                                segB = ls.EndPoint;
                                projPt = proj;
                                hitT = t;
                            }
                        }
                    }
                }
            }
            return hostEnt != null;
        }

        private static ObjectId SplitHostPolylinePart(
            Database db, BlockTableRecord btr, Transaction tr,
            Polyline srcPl, int splitSegIdx, Point3d cutPt, bool isUpstream,
            double kw, bool addAnnotations, double textHeight)
        {
            Polyline part = new Polyline();
            int vIdx = 0;
            if (isUpstream)
            {
                for (int i = 0; i <= splitSegIdx; i++)
                {
                    double b = (i < splitSegIdx) ? srcPl.GetBulgeAt(i) : 0.0;
                    part.AddVertexAt(vIdx++, srcPl.GetPoint2dAt(i), b, 0.0, 0.0);
                }
                Point2d cut2d = new Point2d(cutPt.X, cutPt.Y);
                if (part.GetPoint2dAt(vIdx - 1).GetDistanceTo(cut2d) > 2.0)
                    part.AddVertexAt(vIdx++, cut2d, 0.0, 0.0, 0.0);
            }
            else
            {
                Point2d cut2d = new Point2d(cutPt.X, cutPt.Y);
                part.AddVertexAt(vIdx++, cut2d, 0.0, 0.0, 0.0);
                for (int i = splitSegIdx + 1; i < srcPl.NumberOfVertices; i++)
                {
                    Point2d p2 = srcPl.GetPoint2dAt(i);
                    if (vIdx == 1 && part.GetPoint2dAt(0).GetDistanceTo(p2) <= 2.0) continue;
                    double b = (i < srcPl.NumberOfVertices - 1) ? srcPl.GetBulgeAt(i) : 0.0;
                    part.AddVertexAt(vIdx++, p2, b, 0.0, 0.0);
                }
            }

            if (part.NumberOfVertices < 2) return ObjectId.Null;

            short col = srcPl.Color != null && srcPl.Color.ColorIndex > 0 ? srcPl.Color.ColorIndex : (short)1;
            part.Layer = srcPl.Layer;
            part.Color = Color.FromColorIndex(ColorMethod.ByAci, col);
            btr.AppendEntity(part);
            tr.AddNewlyCreatedDBObject(part, true);
            SetPipeKwXData(db, tr, part, kw);

            if (addAnnotations)
            {
                Point3d a, b;
                if (GetLongestStraightSegment(part, out a, out b))
                {
                    CreateGasLabelForSegment(btr, tr, a, b, FormatCompactPipeLabel(kw), textHeight, part.Layer, col);
                }
            }
            return part.ObjectId;
        }

        private static void NormalizeRoutesToRiserOrigin(Database db, Transaction tr, List<List<Point3d>> routes)
        {
            if (db == null || tr == null || routes == null || routes.Count == 0) return;

            List<Point3d> riserBlockPts = new List<Point3d>();
            List<Circle> riserCircles = new List<Circle>();
            List<Extents3d> donutBoxes = new List<Extents3d>();
            List<Point3d> riserTextPts = new List<Point3d>();
            List<Point3d> fcuPts = new List<Point3d>();
            List<Extents3d> fcuBoxes = new List<Extents3d>();

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

            foreach (ObjectId id in ms)
            {
                string dxf = id.ObjectClass.DxfName;
                if (dxf == "INSERT")
                {
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null || br.IsErased) continue;
                    string eff = GetEffectiveBlockName(tr, br);
                    string up = (eff ?? "").ToUpperInvariant();

                    if (up.Contains("BOCHIAGA")) continue;

                    if (up.Contains("TRUCONGDONG") || up.Contains("DANNONG") ||
                        up.Contains("DN-") || up.Contains("ODU") || up.Contains("CDU") ||
                        up.Contains("RXY") || up.Contains("RXQ") || up.Contains("REYQ") ||
                        up.Contains("RXMQ") || up.Contains("RXUQ"))
                    {
                        riserBlockPts.Add(new Point3d(br.Position.X, br.Position.Y, 0.0));
                    }
                    else
                    {
                        Point3d portPt;
                        Vector3d portDir;
                        GetIndoorUnitGasPort(tr, br, out portPt, out portDir);
                        fcuPts.Add(new Point3d(br.Position.X, br.Position.Y, 0.0));
                        fcuPts.Add(new Point3d(portPt.X, portPt.Y, 0.0));
                        try
                        {
                            fcuBoxes.Add(br.GeometricExtents);
                        }
                        catch { }
                    }
                }
                else if (dxf == "CIRCLE")
                {
                    Circle c = tr.GetObject(id, OpenMode.ForRead) as Circle;
                    if (c == null || c.IsErased) continue;
                    if (c.Radius >= 15.0 && c.Radius <= 650.0)
                    {
                        riserCircles.Add(c);
                    }
                }
                else if (dxf == "LWPOLYLINE")
                {
                    Polyline pl = tr.GetObject(id, OpenMode.ForRead) as Polyline;
                    if (pl == null || pl.IsErased || !pl.Closed || IsGasPipeLayer(pl.Layer)) continue;
                    if (!string.IsNullOrEmpty(pl.Layer) && pl.Layer.StartsWith(LayerHvacGasGuidePrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        Extents3d ext = pl.GeometricExtents;
                        double w = ext.MaxPoint.X - ext.MinPoint.X;
                        double h = ext.MaxPoint.Y - ext.MinPoint.Y;
                        if (w >= 25.0 && w <= 700.0 && h >= 25.0 && h <= 700.0)
                        {
                            bool hasArcOrCircleLike = (pl.NumberOfVertices >= 6);
                            if (!hasArcOrCircleLike)
                            {
                                for (int v = 0; v < pl.NumberOfVertices; v++)
                                {
                                    if (Math.Abs(pl.GetBulgeAt(v)) > 0.2)
                                    {
                                        hasArcOrCircleLike = true;
                                        break;
                                    }
                                }
                            }
                            if (hasArcOrCircleLike) donutBoxes.Add(ext);
                        }
                    }
                    catch { }
                }
                else if (dxf == "MTEXT" || dxf == "TEXT")
                {
                    string txt = "";
                    Point3d tLoc = Point3d.Origin;
                    if (dxf == "MTEXT")
                    {
                        MText mt = tr.GetObject(id, OpenMode.ForRead) as MText;
                        if (mt == null || mt.IsErased || IsGasPipeLayer(mt.Layer)) continue;
                        txt = mt.Text ?? mt.Contents ?? "";
                        tLoc = mt.Location;
                    }
                    else
                    {
                        DBText dt = tr.GetObject(id, OpenMode.ForRead) as DBText;
                        if (dt == null || dt.IsErased || IsGasPipeLayer(dt.Layer)) continue;
                        txt = dt.TextString ?? "";
                        tLoc = dt.Position;
                    }
                    string upTxt = txt.ToUpperInvariant();
                    if (upTxt.Contains("TRỤC") || upTxt.Contains("TRUC") || upTxt.Contains("DÀN NÓNG") || upTxt.Contains("DAN NONG") || upTxt.Contains("ODU"))
                    {
                        riserTextPts.Add(new Point3d(tLoc.X, tLoc.Y, 0.0));
                    }
                }
            }

            for (int rIdx = 0; rIdx < routes.Count; rIdx++)
            {
                List<Point3d> pts = routes[rIdx];
                if (pts == null || pts.Count < 2) continue;

                // Chỉ đảo chiều cho tuyến gốc (tuyến không bắt đầu/kết thúc trên thân tuyến khác)
                int hm, hs;
                double ht;
                Point3d hp;
                Vector3d hd;
                bool startHitsOther = TryFindSegmentHit(pts[0], routes, rIdx, out hm, out hs, out ht, out hp, out hd);
                bool endHitsOther = TryFindSegmentHit(pts[pts.Count - 1], routes, rIdx, out hm, out hs, out ht, out hp, out hd);
                if (startHitsOther || endHitsOther) continue;

                double scoreStart = ScoreRiserEndpoint(pts[0], riserBlockPts, riserCircles, donutBoxes, riserTextPts, fcuPts, fcuBoxes);
                double scoreEnd = ScoreRiserEndpoint(pts[pts.Count - 1], riserBlockPts, riserCircles, donutBoxes, riserTextPts, fcuPts, fcuBoxes);

                if (scoreEnd > scoreStart + 1e-3)
                {
                    pts.Reverse();
                }
            }
        }

        private static double ScoreRiserEndpoint(
            Point3d pt,
            List<Point3d> riserBlockPts,
            List<Circle> riserCircles,
            List<Extents3d> donutBoxes,
            List<Point3d> riserTextPts,
            List<Point3d> fcuPts,
            List<Extents3d> fcuBoxes)
        {
            double score = 0.0;
            Point3d p2 = new Point3d(pt.X, pt.Y, 0.0);

            for (int i = 0; i < riserBlockPts.Count; i++)
            {
                if (p2.DistanceTo(riserBlockPts[i]) <= 400.0)
                {
                    score += 120.0;
                    break;
                }
            }

            for (int i = 0; i < riserCircles.Count; i++)
            {
                Circle c = riserCircles[i];
                Point3d cen = new Point3d(c.Center.X, c.Center.Y, 0.0);
                double limit = Math.Max(300.0, c.Radius + 200.0);
                if (p2.DistanceTo(cen) <= limit)
                {
                    score += 80.0;
                    break;
                }
            }

            for (int i = 0; i < donutBoxes.Count; i++)
            {
                Extents3d ext = donutBoxes[i];
                if (p2.X >= ext.MinPoint.X - 250.0 && p2.X <= ext.MaxPoint.X + 250.0 &&
                    p2.Y >= ext.MinPoint.Y - 250.0 && p2.Y <= ext.MaxPoint.Y + 250.0)
                {
                    score += 60.0;
                    break;
                }
            }

            for (int i = 0; i < riserTextPts.Count; i++)
            {
                if (p2.DistanceTo(riserTextPts[i]) <= 1000.0)
                {
                    score += 40.0;
                    break;
                }
            }

            bool nearFcu = false;
            for (int i = 0; i < fcuPts.Count; i++)
            {
                if (p2.DistanceTo(fcuPts[i]) <= 500.0)
                {
                    nearFcu = true;
                    break;
                }
            }
            if (!nearFcu)
            {
                for (int i = 0; i < fcuBoxes.Count; i++)
                {
                    Extents3d ext = fcuBoxes[i];
                    if (p2.X >= ext.MinPoint.X - 250.0 && p2.X <= ext.MaxPoint.X + 250.0 &&
                        p2.Y >= ext.MinPoint.Y - 250.0 && p2.Y <= ext.MaxPoint.Y + 250.0)
                    {
                        nearFcu = true;
                        break;
                    }
                }
            }
            if (nearFcu) score -= 60.0;

            return score;
        }

        // --- VẼ ĐƯỜNG ỐNG ĐỒNG & CHÈN BỘ CHIA GAS DAIKIN THEO LƯU LƯỢNG MÔI CHẤT ---
        public static bool RouteRefrigerantAlongPolyline(Document doc, ObjectId plId, RefrigerantRoutingParams p)
        {
            if (doc == null || plId.IsNull || p == null) return false;
            return RouteRefrigerantAlongPolylines(doc, new List<ObjectId> { plId }, p);
        }

        private class RefnetBranchInfo
        {
            public int MainRouteIdx;
            public int MainSegIdx;
            public int BranchRouteIdx;
            public double DistAlongSeg;
            public Point3d ProjPt;
            public Vector3d MainDir;
            public Vector3d BranchDir;
            public double BranchKw;
        }

        private static bool TryFindSegmentHit(
            Point3d pt, List<List<Point3d>> allRoutes, int excludeIdx,
            out int hitRouteIdx, out int hitSegIdx, out double hitT, out Point3d hitProj, out Vector3d hitMainDir)
        {
            hitRouteIdx = -1;
            hitSegIdx = -1;
            hitT = 0.0;
            hitProj = pt;
            hitMainDir = Vector3d.XAxis;

            double bestDist = 80.0;
            for (int mIdx = 0; mIdx < allRoutes.Count; mIdx++)
            {
                if (mIdx == excludeIdx) continue;
                List<Point3d> mainPts = allRoutes[mIdx];
                for (int seg = 0; seg < mainPts.Count - 1; seg++)
                {
                    Point3d p1 = mainPts[seg];
                    Point3d p2 = mainPts[seg + 1];
                    Vector3d vMain = p2 - p1;
                    double segLen = vMain.Length;
                    if (segLen < 1.0) continue;

                    Vector3d uMain = vMain / segLen;
                    double t = (pt - p1).DotProduct(uMain);
                    if (t >= 10.0 && t <= segLen - 10.0)
                    {
                        Point3d projPt = p1 + uMain * t;
                        double d = pt.DistanceTo(projPt);
                        if (d <= bestDist)
                        {
                            bestDist = d;
                            hitRouteIdx = mIdx;
                            hitSegIdx = seg;
                            hitT = t;
                            hitProj = projPt;
                            hitMainDir = uMain;
                        }
                    }
                }
            }
            return hitRouteIdx >= 0;
        }

        private static void DrawBranchFromArcToEndAndFillet(
            Database db, BlockTableRecord btr, Transaction tr,
            List<Point3d> pts, double branchKw, bool addAnnotations, double textHeight, HashSet<ObjectId> createdIds)
        {
            int segCount = pts.Count - 1;
            if (segCount < 1) return;

            double[] startTrims = new double[segCount];
            double[] endTrims = new double[segCount];

            for (int v = 1; v < pts.Count - 1; v++)
            {
                Vector3d vIn = (pts[v] - pts[v - 1]).GetNormal();
                Vector3d vOut = (pts[v + 1] - pts[v]).GetNormal();
                double lenIn = pts[v - 1].DistanceTo(pts[v]);
                double lenOut = pts[v].DistanceTo(pts[v + 1]);
                double turnAngle = vIn.GetAngleTo(vOut);

                if (turnAngle > 0.05 && turnAngle < Math.PI - 0.05)
                {
                    double rCorner = 100.0;
                    double dTan = rCorner * Math.Tan(turnAngle / 2.0);
                    if (lenIn > dTan + 15.0 && lenOut > dTan + 15.0)
                    {
                        endTrims[v - 1] = dTan;
                        startTrims[v] = dTan;

                        Point3d pT1 = pts[v] - vIn * dTan;
                        double crossZ = vIn.X * vOut.Y - vIn.Y * vOut.X;
                        double sign = crossZ >= 0 ? 1.0 : -1.0;
                        Vector3d nIn = new Vector3d(-vIn.Y, vIn.X, 0) * sign;
                        Point3d arcCenter = pT1 + nIn * rCorner;

                        double sAng = Math.Atan2((pT1 - arcCenter).Y, (pT1 - arcCenter).X);
                        double eAng = (sign > 0) ? sAng + turnAngle : sAng - turnAngle;

                        Arc arcCorner = (sign > 0)
                            ? new Arc(arcCenter, rCorner, sAng, eAng)
                            : new Arc(arcCenter, rCorner, eAng, sAng);
                        arcCorner.Layer = LayerHvacGasPipe;
                        arcCorner.Color = Color.FromColorIndex(ColorMethod.ByAci, 1);
                        btr.AppendEntity(arcCorner);
                        tr.AddNewlyCreatedDBObject(arcCorner, true);
                        SetPipeKwXData(db, tr, arcCorner, branchKw);
                        if (createdIds != null) createdIds.Add(arcCorner.ObjectId);
                    }
                }
            }

            for (int i = 0; i < segCount; i++)
            {
                double rawLen = pts[i].DistanceTo(pts[i + 1]);
                if (rawLen <= startTrims[i] + endTrims[i] + 2.0) continue;

                Vector3d uSeg = (pts[i + 1] - pts[i]).GetNormal();
                Point3d segStart = pts[i] + uSeg * startTrims[i];
                Point3d segEnd = pts[i + 1] - uSeg * endTrims[i];

                ObjectId lid = AddGasPipeSegmentAndLabel(db, btr, tr, segStart, segEnd, branchKw, addAnnotations, textHeight);
                if (!lid.IsNull && createdIds != null) createdIds.Add(lid);
            }
        }

        // --- LÕI XỬ LÝ VẼ ỐNG GAS VRV CHUNG (DÙNG CHO CẢ ĐƯỜNG MỒI VÀ VẼ TRỰC TIẾP) ---
        public const string LayerHvacGasGuidePrefix = "MEP_HVAC_PL_MOI_";

        public static string SanitizeClusterName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return "CUM1";
            string s = rawName.Trim().ToUpperInvariant().Replace(' ', '_');
            char[] bad = new char[] { '<', '>', '/', '\\', '"', ':', ';', '?', '*', '|', '=', '`' };
            for (int i = 0; i < bad.Length; i++) s = s.Replace(bad[i].ToString(), "");
            return string.IsNullOrEmpty(s) ? "CUM1" : s;
        }

        public static short GetClusterColorByIndexOrName(string clusterName, int fallbackIdx)
        {
            string s = SanitizeClusterName(clusterName);
            int tailStart = s.Length;
            while (tailStart > 0 && char.IsDigit(s[tailStart - 1])) tailStart--;
            if (tailStart < s.Length)
            {
                int num;
                if (int.TryParse(s.Substring(tailStart), out num) && num >= 1)
                {
                    return ClusterPipeColors[(num - 1) % ClusterPipeColors.Length];
                }
            }
            int hash = 0;
            for (int i = 0; i < s.Length; i++) hash = (hash * 31) + s[i];
            int idx = Math.Abs(hash + fallbackIdx) % ClusterPipeColors.Length;
            return ClusterPipeColors[idx];
        }

        public static List<KeyValuePair<string, int>> GetExistingGuideClusters(Database db)
        {
            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (db == null) return new List<KeyValuePair<string, int>>();

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                foreach (ObjectId id in btr)
                {
                    string dxf = id.ObjectClass.DxfName;
                    if (dxf != "LWPOLYLINE" && dxf != "LINE" && dxf != "POLYLINE") continue;
                    Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null || ent.IsErased || string.IsNullOrEmpty(ent.Layer)) continue;
                    if (ent.Layer.StartsWith(LayerHvacGasGuidePrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        string cname = ent.Layer.Substring(LayerHvacGasGuidePrefix.Length);
                        if (string.IsNullOrEmpty(cname)) cname = "CUM1";
                        if (counts.ContainsKey(cname)) counts[cname]++;
                        else counts[cname] = 1;
                    }
                }
                tr.Commit();
            }

            List<KeyValuePair<string, int>> result = new List<KeyValuePair<string, int>>(counts);
            result.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        private static double DetectLeafKwNearPoint(Database db, Transaction tr, Point3d tipPt, double defaultLeafKw)
        {
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

            BlockReference bestBr = null;
            double bestDist = 500.0;

            foreach (ObjectId id in btr)
            {
                if (id.ObjectClass.DxfName != "INSERT") continue;
                BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                if (br == null || br.IsErased) continue;

                string effName = GetEffectiveBlockName(tr, br);
                if (effName.IndexOf("BOCHIAGA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    effName.IndexOf("TrucOngDong", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                Point3d portPt;
                Vector3d portDir;
                GetIndoorUnitGasPort(tr, br, out portPt, out portDir);

                double dPort = tipPt.DistanceTo(portPt);
                double dPos = tipPt.DistanceTo(br.Position);
                double d = Math.Min(dPort, dPos);

                if (d > bestDist)
                {
                    try
                    {
                        Extents3d ext = br.GeometricExtents;
                        if (tipPt.X >= ext.MinPoint.X - 250.0 && tipPt.X <= ext.MaxPoint.X + 250.0 &&
                            tipPt.Y >= ext.MinPoint.Y - 250.0 && tipPt.Y <= ext.MaxPoint.Y + 250.0)
                        {
                            d = Math.Min(d, 250.0);
                        }
                    }
                    catch { }
                }

                if (d < bestDist)
                {
                    bestDist = d;
                    bestBr = br;
                }
            }

            if (bestBr != null)
            {
                return DetectIndoorUnitCapacityKw(db, tr, bestBr, defaultLeafKw);
            }
            return defaultLeafKw;
        }

        private static bool ExecuteRefrigerantFromPointLists(
            Document doc,
            List<List<Point3d>> rawRoutes,
            List<ObjectId> eraseAfterIds,
            RefrigerantRoutingParams p,
            HashSet<ObjectId> selectedSet)
        {
            return ExecuteRefrigerantFromPointLists(doc, rawRoutes, eraseAfterIds, p, selectedSet, LayerHvacGasPipe, 1, false);
        }

        private static bool ExecuteRefrigerantFromPointLists(
            Document doc,
            List<List<Point3d>> rawRoutes,
            List<ObjectId> eraseAfterIds,
            RefrigerantRoutingParams p,
            HashSet<ObjectId> selectedSet,
            string targetGasLayer,
            short targetGasColor,
            bool autoDetectLeafKw)
        {
            if (doc == null || rawRoutes == null || rawRoutes.Count == 0 || p == null) return false;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            string pipeLayer = string.IsNullOrEmpty(targetGasLayer) ? LayerHvacGasPipe : targetGasLayer;
            short pipeColor = targetGasColor > 0 ? targetGasColor : (short)1;

            double totalKw = Math.Max(1.0, p.TotalCoolingKw);
            double textHeight = p.TextHeight > 0 ? p.TextHeight : 200.0;
            DaikinRefnetSpec defaultRefnet = GetDaikinRefnetByCapacity(totalKw);

            ObjectId refnetBlockId = EnsureBlockImported(db, "NTT-BOCHIAGA", "NTT-BOCHIAGA.dwg");
            if (refnetBlockId.IsNull)
            {
                refnetBlockId = EnsureBlockImported(db, defaultRefnet.ModelName, defaultRefnet.DwgFileName);
            }

            if (selectedSet == null) selectedSet = new HashSet<ObjectId>();

            bool hasHostTap = false;
            using (Transaction preTr = db.TransactionManager.StartTransaction())
            {
                for (int i = 0; i < rawRoutes.Count; i++)
                {
                    List<Point3d> pts = rawRoutes[i];
                    if (pts == null || pts.Count < 2) continue;

                    Entity hostEnt;
                    int hostSegIdx;
                    Point3d segA, segB, projPt;
                    double hitT;
                    if (FindExistingHostGasPipe(db, preTr, pts[0], selectedSet, out hostEnt, out hostSegIdx, out segA, out segB, out projPt, out hitT) ||
                        FindExistingHostGasPipe(db, preTr, pts[pts.Count - 1], selectedSet, out hostEnt, out hostSegIdx, out segA, out segB, out projPt, out hitT))
                    {
                        hasHostTap = true;
                        break;
                    }
                }
                preTr.Commit();
            }

            double newBranchTapKw = 7.1;
            if (hasHostTap)
            {
                PromptDoubleOptions pdo = new PromptDoubleOptions("\n[ĐHKK] Nhập công suất lạnh của nhánh mới đấu nối (kW): ");
                pdo.DefaultValue = 7.1;
                pdo.UseDefaultValue = true;
                pdo.AllowNegative = false;
                pdo.AllowZero = false;
                PromptDoubleResult pdr = ed.GetDouble(pdo);
                if (pdr.Status != PromptStatus.OK) return false;
                newBranchTapKw = pdr.Value;
            }

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                EnsureLayer(db, tr, pipeLayer, pipeColor);
                EnsureLayer(db, tr, LayerHvacRefnet, 2);  // Yellow
                if (p.DrawCombinedDrain) EnsureLayer(db, tr, LayerHvacDrain, 140);

                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                double blockLen = 452.671;
                int totalRefSegments = 0;

                List<List<Point3d>> freshRoutes = new List<List<Point3d>>();
                List<ObjectId> freshEntIds = new List<ObjectId>();
                List<ObjectId> tappedEntIds = new List<ObjectId>();

                for (int gIdx = 0; gIdx < rawRoutes.Count; gIdx++)
                {
                    List<Point3d> pts = rawRoutes[gIdx];
                    if (pts == null || pts.Count < 2) continue;

                    Entity hostEnt;
                    int hostSegIdx;
                    Point3d hostSegA, hostSegB, projPt;
                    double hitT;
                    bool hitStart = FindExistingHostGasPipe(db, tr, pts[0], selectedSet, out hostEnt, out hostSegIdx, out hostSegA, out hostSegB, out projPt, out hitT);
                    bool hitEnd = false;
                    if (!hitStart)
                    {
                        hitEnd = FindExistingHostGasPipe(db, tr, pts[pts.Count - 1], selectedSet, out hostEnt, out hostSegIdx, out hostSegA, out hostSegB, out projPt, out hitT);
                        if (hitEnd) pts.Reverse();
                    }

                    if (hitStart || hitEnd)
                    {
                        // --- TRƯỜNG HỢP A: ĐẤU NỐI VÀO ỐNG GAS HIỆN HỮU (LINE HOẶC LWPOLYLINE) ---
                        string hostLayer = hostEnt.Layer;
                        short hostColor = (hostEnt.Color != null && hostEnt.Color.ColorIndex > 0) ? hostEnt.Color.ColorIndex : (short)1;
                        double hostKw = GetPipeKwXData(hostEnt);
                        MText oldMt = FindGasLabelNearEntity(db, tr, hostEnt);
                        if (hostKw < 0)
                        {
                            hostKw = (oldMt != null) ? InferKwFromLabel(oldMt.Contents, totalKw) : totalKw;
                        }

                        Point3d hostStartPt = (hostEnt is Polyline) ? ((Polyline)hostEnt).StartPoint : ((Line)hostEnt).StartPoint;
                        Vector3d uMain = (hostSegB - hostSegA).GetNormal();
                        Vector3d normal = new Vector3d(-uMain.Y, uMain.X, 0);
                        Vector3d branchDir = (pts[1] - pts[0]).GetNormal();

                        double crossZ = uMain.X * branchDir.Y - uMain.Y * branchDir.X;
                        double sign = crossZ >= 0 ? 1.0 : -1.0;

                        if (oldMt != null && !oldMt.IsErased)
                        {
                            oldMt.UpgradeOpen();
                            oldMt.Erase();
                        }

                        HashSet<ObjectId> visitedIds = new HashSet<ObjectId>();
                        double refnetShift = 500.0;
                        double segLen = (hostSegB - hostSegA).DotProduct(uMain);
                        double sProj = (projPt - hostSegA).DotProduct(uMain);
                        double sOut = sProj - refnetShift;

                        // Rule cứng toàn hệ thống: giữa 2 bộ chia >= 1000mm, tới góc cua / Trục đứng >= 500mm
                        double minHeadGap = IsPointNearAnyRefnet(tr, btr, hostSegA) ? MinRefnetToRefnetGapMm : MinRefnetToElbowGapMm;
                        double minTailGap = IsPointNearAnyRefnet(tr, btr, hostSegB) ? MinRefnetToRefnetGapMm : MinRefnetToElbowGapMm;
                        double minAllowedOut = minHeadGap + blockLen;
                        double maxAllowedOut = segLen - minTailGap;
                        if (maxAllowedOut >= minAllowedOut)
                        {
                            if (sOut < minAllowedOut) sOut = minAllowedOut;
                            if (sOut > maxAllowedOut) sOut = maxAllowedOut;
                        }
                        else
                        {
                            // Nếu đoạn trục ngắn hơn tổng giới hạn, ưu tiên giữ biên đầu nguồn minAllowedOut
                            sOut = Math.Max(minAllowedOut, Math.Min(sOut, segLen - 50.0));
                        }

                        Point3d refnetOutPt = hostSegA + uMain * sOut;
                        Point3d pIns = refnetOutPt - uMain * blockLen;

                        if (p.InsertRefnetJoints && !refnetBlockId.IsNull)
                        {
                            BlockReference bref = new BlockReference(pIns, refnetBlockId);
                            bref.Layer = LayerHvacRefnet;
                            bref.Rotation = Math.Atan2(uMain.Y, uMain.X);
                            bref.ScaleFactors = new Scale3d(1.0, sign, 1.0);
                            btr.AppendEntity(bref);
                            tr.AddNewlyCreatedDBObject(bref, true);
                            visitedIds.Add(bref.ObjectId);

                            // Khóa chết đường PL nhánh gốc: lùi bộ chia 500mm, kéo thẳng 300mm + bo R=200 vào đúng tim nhánh gốc
                            Point3d branchOutPt = refnetOutPt + normal * (sign * 122.834);
                            Point3d pCorner = projPt + normal * (sign * 122.834);
                            pts[0] = pCorner;
                            pts.Insert(0, branchOutPt);
                        }

                        double upstreamKw = hostKw + newBranchTapKw;
                        if (hostEnt is Polyline)
                        {
                            Polyline hostPl = (Polyline)hostEnt;
                            ObjectId upId = SplitHostPolylinePart(db, btr, tr, hostPl, hostSegIdx, pIns, true, upstreamKw, p.AddAnnotations, textHeight);
                            if (!upId.IsNull) visitedIds.Add(upId);
                            ObjectId downId = SplitHostPolylinePart(db, btr, tr, hostPl, hostSegIdx, refnetOutPt, false, hostKw, p.AddAnnotations, textHeight);
                            if (!downId.IsNull) visitedIds.Add(downId);
                        }
                        else
                        {
                            if ((pIns - hostSegA).DotProduct(uMain) > 2.0)
                            {
                                ObjectId upId = AddGasPipeSegmentAndLabel(db, btr, tr, hostSegA, pIns, upstreamKw, p.AddAnnotations, textHeight, hostLayer, hostColor);
                                if (!upId.IsNull) visitedIds.Add(upId);
                            }
                            if ((hostSegB - refnetOutPt).DotProduct(uMain) > 2.0)
                            {
                                ObjectId downId = AddGasPipeSegmentAndLabel(db, btr, tr, refnetOutPt, hostSegB, hostKw, p.AddAnnotations, textHeight, hostLayer, hostColor);
                                if (!downId.IsNull) visitedIds.Add(downId);
                            }
                        }

                        hostEnt.UpgradeOpen();
                        hostEnt.Erase();

                        ObjectId brPlId = AddGasPolylineWithLeadArcAndFillets(
                            db, btr, tr, false, Point3d.Origin, 0.0,
                            pts, newBranchTapKw, p.AddAnnotations, textHeight, hostLayer, hostColor, 200.0);
                        if (!brPlId.IsNull) visitedIds.Add(brPlId);

                        PropagateLoadUpstream(db, btr, tr, hostStartPt, newBranchTapKw, totalKw, p.AddAnnotations, textHeight, visitedIds);

                        if (eraseAfterIds != null && gIdx < eraseAfterIds.Count) tappedEntIds.Add(eraseAfterIds[gIdx]);
                        totalRefSegments += pts.Count - 1;
                    }
                    else
                    {
                        freshRoutes.Add(pts);
                        if (eraseAfterIds != null && gIdx < eraseAfterIds.Count) freshEntIds.Add(eraseAfterIds[gIdx]);
                    }
                }

                for (int idx = 0; idx < tappedEntIds.Count; idx++)
                {
                    Entity oldEnt = tr.GetObject(tappedEntIds[idx], OpenMode.ForWrite, false) as Entity;
                    if (oldEnt != null && !oldEnt.IsErased) oldEnt.Erase();
                }

                // --- TRƯỜNG HỢP B: VẼ CÂY ỐNG MỚI HOÀN TOÀN (1 LWPOLYLINE LIỀN MẠCH + 1 TEXT / ĐOẠN) ---
                if (freshRoutes.Count > 0)
                {
                    NormalizeRoutesToRiserOrigin(db, tr, freshRoutes);

                    List<RefnetBranchInfo> junctions = new List<RefnetBranchInfo>();
                    HashSet<int> branchRouteIndices = new HashSet<int>();

                    for (int bIdx = 0; bIdx < freshRoutes.Count; bIdx++)
                    {
                        int mIdx, mSeg;
                        double t;
                        Point3d projPt;
                        Vector3d uMain;

                        bool hit = TryFindSegmentHit(freshRoutes[bIdx][0], freshRoutes, bIdx, out mIdx, out mSeg, out t, out projPt, out uMain);
                        if (!hit)
                        {
                            int lastIdx = freshRoutes[bIdx].Count - 1;
                            if (TryFindSegmentHit(freshRoutes[bIdx][lastIdx], freshRoutes, bIdx, out mIdx, out mSeg, out t, out projPt, out uMain))
                            {
                                freshRoutes[bIdx].Reverse();
                                hit = true;
                            }
                        }

                        if (hit)
                        {
                            branchRouteIndices.Add(bIdx);
                            Vector3d branchDir = (freshRoutes[bIdx][1] - freshRoutes[bIdx][0]).GetNormal();
                            junctions.Add(new RefnetBranchInfo
                            {
                                MainRouteIdx = mIdx,
                                MainSegIdx = mSeg,
                                BranchRouteIdx = bIdx,
                                DistAlongSeg = t,
                                ProjPt = projPt,
                                MainDir = uMain,
                                BranchDir = branchDir,
                                BranchKw = totalKw / (1.0 + freshRoutes.Count - 1.0)
                            });
                        }
                    }

                    int terminalCount = 1 + junctions.Count;
                    double leafKw = autoDetectLeafKw ? 7.1 : (totalKw / terminalCount);
                    double[] routeStartKw = new double[freshRoutes.Count];
                    bool[] routeHasLeadArc = new bool[freshRoutes.Count];
                    Point3d[] routeLeadStart = new Point3d[freshRoutes.Count];
                    double[] routeLeadBulge = new double[freshRoutes.Count];

                    for (int r = 0; r < freshRoutes.Count; r++)
                    {
                        if (autoDetectLeafKw)
                        {
                            Point3d tipPt = freshRoutes[r][freshRoutes[r].Count - 1];
                            routeStartKw[r] = DetectLeafKwNearPoint(db, tr, tipPt, 7.1);
                        }
                        else
                        {
                            routeStartKw[r] = leafKw;
                        }
                    }

                    // Cộng dồn tải từ các nhánh lá ngược về gốc theo cây liên kết (hỗ trợ mọi thứ tự vẽ PL)
                    for (int pass = 0; pass < freshRoutes.Count; pass++)
                    {
                        bool changed = false;
                        for (int r = 0; r < freshRoutes.Count; r++)
                        {
                            double tipKw = autoDetectLeafKw ? DetectLeafKwNearPoint(db, tr, freshRoutes[r][freshRoutes[r].Count - 1], 7.1) : leafKw;
                            double sumChild = 0.0;
                            for (int jIdx = 0; jIdx < junctions.Count; jIdx++)
                            {
                                if (junctions[jIdx].MainRouteIdx == r)
                                {
                                    sumChild += routeStartKw[junctions[jIdx].BranchRouteIdx];
                                }
                            }
                            double calc = tipKw + sumChild;
                            if (Math.Abs(calc - routeStartKw[r]) > 0.01)
                            {
                                routeStartKw[r] = calc;
                                changed = true;
                            }
                        }
                        if (!changed) break;
                    }
                    for (int jIdx = 0; jIdx < junctions.Count; jIdx++)
                    {
                        junctions[jIdx].BranchKw = routeStartKw[junctions[jIdx].BranchRouteIdx];
                    }

                    if (p.InsertRefnetJoints && !refnetBlockId.IsNull && junctions.Count > 0)
                    {
                        Queue<int> queue = new Queue<int>();
                        for (int rIdx = 0; rIdx < freshRoutes.Count; rIdx++)
                        {
                            if (!branchRouteIndices.Contains(rIdx)) queue.Enqueue(rIdx);
                        }
                        if (queue.Count == 0) queue.Enqueue(0);

                        HashSet<int> processedJunctions = new HashSet<int>();
                        while (queue.Count > 0)
                        {
                            int currMainIdx = queue.Dequeue();
                            for (int jIdx = 0; jIdx < junctions.Count; jIdx++)
                            {
                                if (processedJunctions.Contains(jIdx)) continue;
                                RefnetBranchInfo junc = junctions[jIdx];
                                if (junc.MainRouteIdx != currMainIdx) continue;

                                processedJunctions.Add(jIdx);
                                int bIdx = junc.BranchRouteIdx;
                                Point3d projPt = junc.ProjPt;
                                Vector3d uMain = junc.MainDir;
                                Vector3d branchDir = junc.BranchDir;
                                Vector3d normal = new Vector3d(-uMain.Y, uMain.X, 0);

                                double crossZ = uMain.X * branchDir.Y - uMain.Y * branchDir.X;
                                double sign = crossZ >= 0 ? 1.0 : -1.0;

                                // Khóa chết đường PL nhánh gốc: chỉ dời bộ chia gas lùi 500mm dọc ống chính, bo R=200 vào đúng tim nhánh gốc
                                double refnetShift = 500.0;
                                Point3d refnetOutPt = projPt - uMain * refnetShift;
                                junc.ProjPt = refnetOutPt;
                                junc.DistAlongSeg = junc.DistAlongSeg - refnetShift;

                                Point3d pIns = refnetOutPt - uMain * blockLen;
                                BlockReference bref = new BlockReference(pIns, refnetBlockId);
                                bref.Layer = LayerHvacRefnet;
                                bref.Rotation = Math.Atan2(uMain.Y, uMain.X);
                                bref.ScaleFactors = new Scale3d(1.0, sign, 1.0);
                                btr.AppendEntity(bref);
                                tr.AddNewlyCreatedDBObject(bref, true);

                                Point3d branchOutPt = refnetOutPt + normal * (sign * 122.834);
                                Point3d pCorner = projPt + normal * (sign * 122.834);

                                List<Point3d> bPts = freshRoutes[bIdx];
                                bPts[0] = pCorner;
                                bPts.Insert(0, branchOutPt);

                                // Cập nhật chỉ số đoạn cho các nhánh con (nếu có) trên tuyến bIdx vì đã thêm 1 đỉnh ở đầu
                                for (int cIdx = 0; cIdx < junctions.Count; cIdx++)
                                {
                                    if (junctions[cIdx].MainRouteIdx == bIdx)
                                    {
                                        if (junctions[cIdx].MainSegIdx == 0)
                                            junctions[cIdx].DistAlongSeg = Math.Max(0.0, junctions[cIdx].DistAlongSeg - 122.834);
                                        junctions[cIdx].MainSegIdx = junctions[cIdx].MainSegIdx + 1;
                                    }
                                }

                                queue.Enqueue(bIdx);
                            }
                        }
                    }

                    for (int rIdx = 0; rIdx < freshRoutes.Count; rIdx++)
                    {
                        List<Point3d> pts = freshRoutes[rIdx];
                        int segCount = pts.Count - 1;
                        if (segCount < 1) continue;

                        double currRouteKw = routeStartKw[rIdx];
                        bool pendingLeadArc = routeHasLeadArc[rIdx];
                        Point3d pendingLeadStart = routeLeadStart[rIdx];
                        double pendingLeadBulge = routeLeadBulge[rIdx];

                        List<Point3d> currSpanPts = new List<Point3d>();
                        currSpanPts.Add(pts[0]);

                        for (int i = 0; i < segCount; i++)
                        {
                            Vector3d uSeg = (pts[i + 1] - pts[i]).GetNormal();
                            List<RefnetBranchInfo> segJuncs = new List<RefnetBranchInfo>();
                            if (p.InsertRefnetJoints && !refnetBlockId.IsNull)
                            {
                                for (int jIdx = 0; jIdx < junctions.Count; jIdx++)
                                {
                                    if (junctions[jIdx].MainRouteIdx == rIdx && junctions[jIdx].MainSegIdx == i)
                                        segJuncs.Add(junctions[jIdx]);
                                }
                                segJuncs.Sort((a, b) => a.DistAlongSeg.CompareTo(b.DistAlongSeg));
                            }

                            for (int j = 0; j < segJuncs.Count; j++)
                            {
                                Point3d pIns = segJuncs[j].ProjPt - uSeg * blockLen;
                                currSpanPts.Add(pIns);
                                AddGasPolylineWithLeadArcAndFillets(
                                    db, btr, tr, pendingLeadArc, pendingLeadStart, pendingLeadBulge,
                                    currSpanPts, currRouteKw, p.AddAnnotations, textHeight, pipeLayer, pipeColor, 200.0);
                                pendingLeadArc = false;

                                currRouteKw = Math.Max(1.0, currRouteKw - routeStartKw[segJuncs[j].BranchRouteIdx]);
                                currSpanPts = new List<Point3d>();
                                currSpanPts.Add(segJuncs[j].ProjPt);
                            }

                            currSpanPts.Add(pts[i + 1]);
                            totalRefSegments++;
                        }

                        if (currSpanPts.Count >= 2 || pendingLeadArc)
                        {
                            AddGasPolylineWithLeadArcAndFillets(
                                db, btr, tr, pendingLeadArc, pendingLeadStart, pendingLeadBulge,
                                currSpanPts, currRouteKw, p.AddAnnotations, textHeight, pipeLayer, pipeColor, 200.0);
                        }
                    }

                    for (int idx = 0; idx < freshEntIds.Count; idx++)
                    {
                        Entity oldEnt = tr.GetObject(freshEntIds[idx], OpenMode.ForWrite, false) as Entity;
                        if (oldEnt != null && !oldEnt.IsErased) oldEnt.Erase();
                    }
                }

                tr.Commit();
                ed.WriteMessage(string.Format("\n[ĐHKK] Đã vẽ & tự động tính lại size ống gas ({0} đoạn, Cỡ chữ {1:F0}mm, Cập nhật nhãn Ø/Ø thành công)!",
                    totalRefSegments, textHeight));
                return true;
            }
        }

        // --- VẼ TUYẾN ỐNG GAS VRV TỪ ĐƯỜNG MỒI CHỌN SẴN ---
        public static bool RouteRefrigerantAlongPolylines(Document doc, List<ObjectId> plIds, RefrigerantRoutingParams p)
        {
            if (doc == null || plIds == null || plIds.Count == 0 || p == null) return false;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            using (DocumentLock docLock = doc.LockDocument())
            {
                List<List<Point3d>> rawRoutes = new List<List<Point3d>>();
                List<ObjectId> guideIds = new List<ObjectId>();
                HashSet<ObjectId> selectedSet = new HashSet<ObjectId>(plIds);

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    for (int i = 0; i < plIds.Count; i++)
                    {
                        Entity ent = tr.GetObject(plIds[i], OpenMode.ForRead) as Entity;
                        if (ent == null || ent.IsErased) continue;
                        if (IsGasPipeLayer(ent.Layer)) continue;

                        List<Point3d> pts = ExtractPointsFromEntity(tr, ent);
                        if (pts.Count < 2) continue;

                        rawRoutes.Add(pts);
                        guideIds.Add(plIds[i]);
                    }
                    tr.Commit();
                }

                if (rawRoutes.Count == 0)
                {
                    ed.WriteMessage("\n[ĐHKK] Không tìm thấy đường mồi hợp lệ (khác layer ống gas hiện hữu)!");
                    return false;
                }

                return ExecuteRefrigerantFromPointLists(doc, rawRoutes, guideIds, p, selectedSet);
            }
        }

        // --- VẼ ĐƯỜNG PL MỒI PHÂN CỤM THEO LAYER (GÕ D ĐỂ ĐỔI CỤM, GÕ V ĐỂ VẼ TOÀN BỘ BẢN VẼ) ---
        public static bool DrawGasGuidePolylinesByCluster(
            Document doc,
            string initialClusterName,
            RefrigerantRoutingParams p,
            Func<string, string> pickClusterCallback,
            out int drawnGuides,
            out bool executedFullRoute,
            out int routedClusters,
            out int routedSegments)
        {
            drawnGuides = 0;
            executedFullRoute = false;
            routedClusters = 0;
            routedSegments = 0;
            if (doc == null || p == null) return false;

            Database db = doc.Database;
            Editor ed = doc.Editor;
            string currCluster = SanitizeClusterName(initialClusterName);
            Matrix3d ucsToWcs = ed.CurrentUserCoordinateSystem;

            using (DocumentLock docLock = doc.LockDocument())
            {
                while (true)
                {
                    string guideLayer = LayerHvacGasGuidePrefix + currCluster;
                    short guideColor = GetClusterColorByIndexOrName(currCluster, 0);

                    using (Transaction ltrTr = db.TransactionManager.StartTransaction())
                    {
                        EnsureLayer(db, ltrTr, guideLayer, guideColor);
                        ltrTr.Commit();
                    }

                    PromptPointOptions ppoStart = new PromptPointOptions(
                        string.Format("\n[ĐHKK - PL Mồi {0}] Click điểm bắt đầu đường PL mới hoặc ", currCluster));
                    ppoStart.Keywords.Add("DoiCum", "D", "Đổi cụm (D)");
                    ppoStart.Keywords.Add("VeToanBo", "V", "Vẽ toàn bộ theo PL mồi (V)");
                    ppoStart.Keywords.Add("Thoat", "T", "Thoát (T)");
                    ppoStart.AllowNone = true;

                    PromptPointResult pprStart = ed.GetPoint(ppoStart);
                    if (pprStart.Status == PromptStatus.Cancel || pprStart.Status == PromptStatus.None)
                    {
                        break;
                    }
                    if (pprStart.Status == PromptStatus.Keyword)
                    {
                        if (pprStart.StringResult == "VeToanBo")
                        {
                            executedFullRoute = RouteAllClusterGuidePolylines(doc, p, out routedClusters, out routedSegments);
                            return executedFullRoute || drawnGuides > 0;
                        }
                        if (pprStart.StringResult == "DoiCum")
                        {
                            string nextName = null;
                            if (pickClusterCallback != null)
                            {
                                nextName = pickClusterCallback(currCluster);
                            }
                            else
                            {
                                PromptStringOptions psoName = new PromptStringOptions("\n[ĐHKK] Nhập tên cụm mới (VD: CUM2, CUM3...): ");
                                psoName.AllowSpaces = false;
                                PromptResult prName = ed.GetString(psoName);
                                if (prName.Status == PromptStatus.OK) nextName = prName.StringResult;
                            }
                            if (!string.IsNullOrWhiteSpace(nextName))
                            {
                                currCluster = SanitizeClusterName(nextName);
                                ed.WriteMessage(string.Format("\n[ĐHKK] -> Đã chuyển sang vẽ PL mồi cho cụm [{0}] (Layer: {1}{0}).", currCluster, LayerHvacGasGuidePrefix));
                            }
                            continue;
                        }
                        if (pprStart.StringResult == "Thoat") break;
                        continue;
                    }
                    if (pprStart.Status != PromptStatus.OK) break;

                    Point3d firstWcs = pprStart.Value.TransformBy(ucsToWcs);
                    List<Point3d> pickedPts = new List<Point3d> { firstWcs };

                    while (true)
                    {
                        Point3d lastUcs = pickedPts[pickedPts.Count - 1].TransformBy(ucsToWcs.Inverse());
                        PromptPointOptions ppoNext = new PromptPointOptions(
                            string.Format("\n[ĐHKK - PL Mồi {0}] Chọn điểm tiếp theo (Enter xong đường PL này / ESC hủy): ", currCluster));
                        ppoNext.UseBasePoint = true;
                        ppoNext.BasePoint = lastUcs;
                        ppoNext.AllowNone = true;

                        PromptPointResult pprNext = ed.GetPoint(ppoNext);
                        if (pprNext.Status == PromptStatus.Cancel)
                        {
                            pickedPts.Clear();
                            ed.Regen();
                            break;
                        }
                        if (pprNext.Status == PromptStatus.None) break;

                        if (pprNext.Status == PromptStatus.OK)
                        {
                            Point3d nextWcs = pprNext.Value.TransformBy(ucsToWcs);
                            if (nextWcs.DistanceTo(pickedPts[pickedPts.Count - 1]) >= 10.0)
                            {
                                ed.DrawVector(pickedPts[pickedPts.Count - 1], nextWcs, guideColor, false);
                                pickedPts.Add(nextWcs);
                            }
                        }
                    }

                    if (pickedPts.Count >= 2)
                    {
                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            EnsureLayer(db, tr, guideLayer, guideColor);
                            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                            Polyline pl = new Polyline();
                            for (int i = 0; i < pickedPts.Count; i++)
                            {
                                pl.AddVertexAt(i, new Point2d(pickedPts[i].X, pickedPts[i].Y), 0.0, 0.0, 0.0);
                            }
                            pl.Layer = guideLayer;
                            pl.Color = Color.FromColorIndex(ColorMethod.ByAci, guideColor);
                            btr.AppendEntity(pl);
                            tr.AddNewlyCreatedDBObject(pl, true);
                            tr.Commit();
                        }
                        drawnGuides++;
                        ed.Regen();
                        ed.WriteMessage(string.Format("\n[ĐHKK] ✓ Đã vẽ PL mồi #{0} trên layer [{1}]. (Gõ D để đổi cụm, gõ V để vẽ ống gas toàn bản vẽ)", drawnGuides, guideLayer));
                    }
                }
            }
            return drawnGuides > 0 || executedFullRoute;
        }

        // --- KÍCH HOẠT LỆNH _.PLINE GỐC CỦA AUTOCAD TRÊN LAYER PL MỒI CỦA CỤM ---
        public static string StartNativeGuidePlineForCluster(Document doc, string clusterName)
        {
            if (doc == null) return "CUM1";
            Database db = doc.Database;
            Editor ed = doc.Editor;
            string cleanName = SanitizeClusterName(clusterName);
            string guideLayer = LayerHvacGasGuidePrefix + cleanName;
            short guideColor = GetClusterColorByIndexOrName(cleanName, 0);

            using (DocumentLock docLock = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, guideLayer, guideColor);
                    LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                    if (lt.Has(guideLayer))
                    {
                        db.Clayer = lt[guideLayer];
                    }
                    tr.Commit();
                }
            }

            ed.WriteMessage(string.Format(
                "\n[ĐHKK] ✓ Đã đặt Layer hiện hành [{0}] & gọi lệnh PLINE gốc. Vẽ xong gõ [VG] + Enter để tự động nối ống gas!",
                guideLayer));
            doc.SendStringToExecute("_.PLINE ", true, false, false);
            return cleanName;
        }

        // --- XỬ LÝ THÔNG MINH KHI QUÉT CHỌN SẴN (PICKFIRST) RỒI GÕ VG ---
        public static bool RouteSelectedGuidePolylinesSmart(Document doc, List<ObjectId> pickedIds, RefrigerantRoutingParams p, out int clusterCount, out int totalSegments)
        {
            clusterCount = 0;
            totalSegments = 0;
            if (doc == null || pickedIds == null || pickedIds.Count == 0 || p == null) return false;

            Database db = doc.Database;
            Editor ed = doc.Editor;

            using (DocumentLock docLock = doc.LockDocument())
            {
                Dictionary<string, List<ObjectId>> groupedGuides = new Dictionary<string, List<ObjectId>>(StringComparer.OrdinalIgnoreCase);

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    for (int i = 0; i < pickedIds.Count; i++)
                    {
                        ObjectId id = pickedIds[i];
                        if (id.IsNull) continue;
                        string dxf = id.ObjectClass.DxfName;
                        if (dxf != "LWPOLYLINE" && dxf != "LINE" && dxf != "POLYLINE") continue;

                        Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null || ent.IsErased) continue;
                        // Bỏ qua các ống gas đã vẽ sẵn (chúng đóng vai trò ống gốc để nhánh mới tự bắt điểm & chèn bộ chia)
                        if (IsGasPipeLayer(ent.Layer)) continue;

                        string key = "";
                        if (!string.IsNullOrEmpty(ent.Layer) && ent.Layer.StartsWith(LayerHvacGasGuidePrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            key = SanitizeClusterName(ent.Layer.Substring(LayerHvacGasGuidePrefix.Length));
                        }
                        if (!groupedGuides.ContainsKey(key)) groupedGuides[key] = new List<ObjectId>();
                        groupedGuides[key].Add(id);
                    }
                    tr.Commit();
                }

                if (groupedGuides.Count == 0)
                {
                    ed.WriteMessage("\n[ĐHKK] Tập đối tượng đang chọn không có đường PL mồi nào (chỉ có ống gas sẵn có)!");
                    return false;
                }

                List<string> keys = new List<string>(groupedGuides.Keys);
                keys.Sort(StringComparer.OrdinalIgnoreCase);

                for (int kIdx = 0; kIdx < keys.Count; kIdx++)
                {
                    string key = keys[kIdx];
                    List<ObjectId> plIds = groupedGuides[key];
                    List<List<Point3d>> rawRoutes = new List<List<Point3d>>();
                    List<ObjectId> guideIds = new List<ObjectId>();
                    HashSet<ObjectId> selectedSet = new HashSet<ObjectId>(plIds);

                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        for (int i = 0; i < plIds.Count; i++)
                        {
                            Entity ent = tr.GetObject(plIds[i], OpenMode.ForRead) as Entity;
                            if (ent == null || ent.IsErased) continue;
                            List<Point3d> pts = ExtractPointsFromEntity(tr, ent);
                            if (pts.Count < 2) continue;
                            rawRoutes.Add(pts);
                            guideIds.Add(plIds[i]);
                        }
                        tr.Commit();
                    }

                    if (rawRoutes.Count == 0) continue;

                    string targetGasLayer = string.IsNullOrEmpty(key) ? LayerHvacGasPipe : (LayerHvacGasPipe + "_" + key);
                    short targetGasColor = string.IsNullOrEmpty(key) ? (short)1 : GetClusterColorByIndexOrName(key, kIdx);

                    bool ok = ExecuteRefrigerantFromPointLists(
                        doc, rawRoutes, guideIds, p, selectedSet,
                        targetGasLayer, targetGasColor, true);

                    if (ok)
                    {
                        clusterCount++;
                        totalSegments += rawRoutes.Count;
                    }
                }

                ResetClayerIfOnGuideLayer(db);
                ed.Regen();
                ed.WriteMessage(string.Format(
                    "\n[ĐHKK - VG] ✓ Đã nối nhanh {0} cụm ({1} tuyến PL chọn sẵn) thành Ống Gas LWPOLYLINE (Lùi bộ chia 500mm, Bo R=200mm)!",
                    clusterCount, totalSegments));
                return clusterCount > 0;
            }
        }

        private static void ResetClayerIfOnGuideLayer(Database db)
        {
            if (db == null) return;
            try
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    LayerTableRecord curLtr = tr.GetObject(db.Clayer, OpenMode.ForRead) as LayerTableRecord;
                    if (curLtr != null && curLtr.Name.StartsWith(LayerHvacGasGuidePrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                        if (lt.Has("0")) db.Clayer = lt["0"];
                    }
                    tr.Commit();
                }
            }
            catch { }
        }

        // --- QUÉT TOÀN BỘ PL MỒI THEO CỤM (MEP_HVAC_PL_MOI_*) VÀ VẼ ỐNG GAS TOÀN BẢN VẼ ---
        public static bool RouteAllClusterGuidePolylines(Document doc, RefrigerantRoutingParams p, out int clusterCount, out int totalSegments)
        {
            clusterCount = 0;
            totalSegments = 0;
            if (doc == null || p == null) return false;

            Database db = doc.Database;
            Editor ed = doc.Editor;

            using (DocumentLock docLock = doc.LockDocument())
            {
                Dictionary<string, List<ObjectId>> clusterMap = new Dictionary<string, List<ObjectId>>(StringComparer.OrdinalIgnoreCase);

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                    foreach (ObjectId id in btr)
                    {
                        string dxf = id.ObjectClass.DxfName;
                        if (dxf != "LWPOLYLINE" && dxf != "LINE" && dxf != "POLYLINE") continue;
                        Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null || ent.IsErased || string.IsNullOrEmpty(ent.Layer)) continue;
                        if (!ent.Layer.StartsWith(LayerHvacGasGuidePrefix, StringComparison.OrdinalIgnoreCase)) continue;

                        string cname = SanitizeClusterName(ent.Layer.Substring(LayerHvacGasGuidePrefix.Length));
                        if (!clusterMap.ContainsKey(cname)) clusterMap[cname] = new List<ObjectId>();
                        clusterMap[cname].Add(id);
                    }
                    tr.Commit();
                }

                if (clusterMap.Count == 0)
                {
                    ed.WriteMessage("\n[ĐHKK] Không tìm thấy đường PL mồi nào trên các layer MEP_HVAC_PL_MOI_*!");
                    return false;
                }

                List<string> clusterNames = new List<string>(clusterMap.Keys);
                clusterNames.Sort(StringComparer.OrdinalIgnoreCase);

                for (int cIdx = 0; cIdx < clusterNames.Count; cIdx++)
                {
                    string cname = clusterNames[cIdx];
                    List<ObjectId> plIds = clusterMap[cname];
                    if (plIds.Count == 0) continue;

                    List<List<Point3d>> rawRoutes = new List<List<Point3d>>();
                    List<ObjectId> guideIds = new List<ObjectId>();
                    HashSet<ObjectId> selectedSet = new HashSet<ObjectId>(plIds);

                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        for (int i = 0; i < plIds.Count; i++)
                        {
                            Entity ent = tr.GetObject(plIds[i], OpenMode.ForRead) as Entity;
                            if (ent == null || ent.IsErased) continue;
                            List<Point3d> pts = ExtractPointsFromEntity(tr, ent);
                            if (pts.Count < 2) continue;
                            rawRoutes.Add(pts);
                            guideIds.Add(plIds[i]);
                        }
                        tr.Commit();
                    }

                    if (rawRoutes.Count == 0) continue;

                    string targetGasLayer = LayerHvacGasPipe + "_" + cname;
                    short targetGasColor = GetClusterColorByIndexOrName(cname, cIdx);

                    bool ok = ExecuteRefrigerantFromPointLists(
                        doc, rawRoutes, guideIds, p, selectedSet,
                        targetGasLayer, targetGasColor, true);

                    if (ok)
                    {
                        clusterCount++;
                        totalSegments += rawRoutes.Count;
                    }
                }

                ResetClayerIfOnGuideLayer(db);
                ed.Regen();
                ed.WriteMessage(string.Format(
                    "\n[ĐHKK - VG] ✓ Đã chuyển đổi toàn bộ {0} cụm PL mồi ({1} tuyến) sang Ống Gas LWPOLYLINE + Bộ chia gas & xóa sạch PL mồi!",
                    clusterCount, totalSegments));
                return clusterCount > 0;
            }
        }

        // --- VẼ ỐNG GAS TRỰC TIẾP BẰNG CLICK ĐIỂM (KHÔNG CẦN ĐƯỜNG MỒI, TỰ NỐI & TỰ CHIA) ---
        public static bool DrawRefrigerantInteractive(Document doc, RefrigerantRoutingParams p)
        {
            if (doc == null || p == null) return false;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            using (DocumentLock docLock = doc.LockDocument())
            {
                PromptPointOptions ppo1 = new PromptPointOptions("\n[ĐHKK] Click điểm BẮT ĐẦU (Chạm vào ống đỏ để tách nhánh hoặc chọn vùng trống để vẽ mới): ");
                PromptPointResult ppr1 = ed.GetPoint(ppo1);
                if (ppr1.Status != PromptStatus.OK) return false;

                Matrix3d ucsToWcs = ed.CurrentUserCoordinateSystem;
                Point3d firstWcs = ppr1.Value.TransformBy(ucsToWcs);

                // Kiểm tra ngay xem điểm đầu có chạm vào ống gas hiện hữu không để thông báo cho kỹ sư
                using (Transaction checkTr = db.TransactionManager.StartTransaction())
                {
                    Entity hostEnt;
                    int hostSegIdx;
                    Point3d segA, segB, projPt;
                    double hitT;
                    if (FindExistingHostGasPipe(db, checkTr, firstWcs, new HashSet<ObjectId>(), out hostEnt, out hostSegIdx, out segA, out segB, out projPt, out hitT))
                    {
                        ed.WriteMessage("\n[ĐHKK] -> Đã bắt điểm vào ống gas hiện hữu! Vẽ tiếp để tự động chèn Bộ chia gas & Bo R=100.");
                    }
                    checkTr.Commit();
                }

                List<Point3d> pickedPts = new List<Point3d> { firstWcs };
                while (true)
                {
                    Point3d lastUcs = pickedPts[pickedPts.Count - 1].TransformBy(ucsToWcs.Inverse());
                    PromptPointOptions ppoNext = new PromptPointOptions("\n[ĐHKK] Chọn điểm tiếp theo (Enter / Chuột phải để hoàn tất): ");
                    ppoNext.UseBasePoint = true;
                    ppoNext.BasePoint = lastUcs;
                    ppoNext.AllowNone = true;

                    PromptPointResult pprNext = ed.GetPoint(ppoNext);
                    if (pprNext.Status == PromptStatus.Cancel)
                    {
                        ed.Regen();
                        return false;
                    }
                    if (pprNext.Status == PromptStatus.None) break;

                    if (pprNext.Status == PromptStatus.OK)
                    {
                        Point3d nextWcs = pprNext.Value.TransformBy(ucsToWcs);
                        if (nextWcs.DistanceTo(pickedPts[pickedPts.Count - 1]) >= 10.0)
                        {
                            ed.DrawVector(pickedPts[pickedPts.Count - 1], nextWcs, 1, false);
                            pickedPts.Add(nextWcs);
                        }
                    }
                }

                if (pickedPts.Count < 2)
                {
                    ed.Regen();
                    ed.WriteMessage("\n[ĐHKK] Cần ít nhất 2 điểm tọa độ để vẽ ống gas!");
                    return false;
                }

                bool ok = ExecuteRefrigerantFromPointLists(doc, new List<List<Point3d>> { pickedPts }, null, p, null);
                ed.Regen();
                return ok;
            }
        }

        // --- TÍNH LẠI SIZE TOÀN MẠNG CÂY ỐNG GAS VRV TỪ NGỌN VỀ GỐC (TREE AUTO-SIZER) ---
        public static bool RecalculateRefrigerantNetwork(Document doc, double defaultLeafKw, out double totalNetworkKw, out int updatedCount)
        {
            return RecalculateRefrigerantNetwork(doc, defaultLeafKw, 200.0, out totalNetworkKw, out updatedCount);
        }

        public static bool RecalculateRefrigerantNetwork(Document doc, double defaultLeafKw, double textHeight, out double totalNetworkKw, out int updatedCount)
        {
            totalNetworkKw = 0.0;
            updatedCount = 0;
            if (doc == null) return false;

            Database db = doc.Database;
            Editor ed = doc.Editor;
            double h = textHeight > 0 ? textHeight : 200.0;

            using (DocumentLock docLock = doc.LockDocument())
            {
                PromptEntityOptions peo = new PromptEntityOptions("\n[ĐHKK] Chọn đoạn ống ĐẦU NGUỒN (gần Dàn nóng nhất) để quét & tính lại size toàn cây ống gas: ");
                peo.SetRejectMessage("\nVui lòng chọn một đoạn ống gas (LWPOLYLINE hoặc LINE)!");
                peo.AddAllowedClass(typeof(Polyline), false);
                peo.AddAllowedClass(typeof(Line), false);
                PromptEntityResult per = ed.GetEntity(peo);
                if (per.Status != PromptStatus.OK) return false;

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    bool ok = RecalculateRefrigerantNetworkFromRoot(db, tr, per.ObjectId, defaultLeafKw, h, out totalNetworkKw, out updatedCount, per.PickedPoint);
                    if (!ok) return false;
                    tr.Commit();

                    ed.WriteMessage(string.Format(
                        "\n[ĐHKK] Đã tính lại size toàn mạng ống gas thành công! Tổng công suất: {0:F1} kW (~{1:F1} HP), Cỡ chữ {2:F0}mm, Đã cập nhật {3} đoạn ống.",
                        totalNetworkKw, totalNetworkKw / 2.8, h, updatedCount));
                    return true;
                }
            }
        }

        /// <summary>
        /// Tính toán lại công suất & cập nhật cỡ ống (Ø.../Ø...) cho toàn bộ cây ống gas liên thông từ 1 đoạn ống đầu nguồn (không hỏi chọn).
        /// </summary>
        internal static bool RecalculateRefrigerantNetworkFromRoot(
            Database db,
            Transaction tr,
            ObjectId rootPipeId,
            double defaultLeafKw,
            double textHeight,
            out double totalNetworkKw,
            out int updatedCount,
            Point3d? pickedNearOrigin = null)
        {
            totalNetworkKw = 0.0;
            updatedCount = 0;
            if (db == null || tr == null || rootPipeId.IsNull) return false;
            double h = textHeight > 0 ? textHeight : 200.0;

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

            Entity rootEnt = tr.GetObject(rootPipeId, OpenMode.ForRead) as Entity;
            if (rootEnt == null || rootEnt.IsErased) return false;

                    Point3d rootStart, rootEnd;
                    if (rootEnt is Polyline)
                    {
                        Polyline rpl = (Polyline)rootEnt;
                        rootStart = rpl.StartPoint;
                        rootEnd = rpl.EndPoint;
                    }
                    else if (rootEnt is Line)
                    {
                        Line rl = (Line)rootEnt;
                        rootStart = rl.StartPoint;
                        rootEnd = rl.EndPoint;
                    }
                    else return false;

                    List<Polyline> polylines = new List<Polyline>();
                    List<Line> lines = new List<Line>();
                    List<Arc> arcs = new List<Arc>();
                    List<BlockReference> refnets = new List<BlockReference>();

                    foreach (ObjectId id in btr)
                    {
                        string dxf = id.ObjectClass.DxfName;
                        if (dxf == "LWPOLYLINE")
                        {
                            Polyline pl = tr.GetObject(id, OpenMode.ForRead) as Polyline;
                            if (pl != null && !pl.IsErased && IsGasPipeLayer(pl.Layer))
                                polylines.Add(pl);
                        }
                        else if (dxf == "LINE")
                        {
                            Line l = tr.GetObject(id, OpenMode.ForRead) as Line;
                            if (l != null && !l.IsErased && IsGasPipeLayer(l.Layer))
                                lines.Add(l);
                        }
                        else if (dxf == "ARC")
                        {
                            Arc a = tr.GetObject(id, OpenMode.ForRead) as Arc;
                            if (a != null && !a.IsErased && IsGasPipeLayer(a.Layer))
                                arcs.Add(a);
                        }
                        else if (dxf == "INSERT")
                        {
                            BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                            if (br != null && !br.IsErased &&
                                (string.Equals(br.Layer, LayerHvacRefnet, StringComparison.OrdinalIgnoreCase) ||
                                 br.Name.IndexOf("BOCHIAGA", StringComparison.OrdinalIgnoreCase) >= 0))
                                refnets.Add(br);
                        }
                    }

                    Point3d originPt;
                    if (pickedNearOrigin.HasValue)
                    {
                        originPt = (pickedNearOrigin.Value.DistanceTo(rootStart) <= pickedNearOrigin.Value.DistanceTo(rootEnd))
                            ? rootStart
                            : rootEnd;
                    }
                    else
                    {
                        // Tự xác định đầu nào nối vào đầu vào (Position) bộ chia -> đó là firstDownPt, đầu còn lại là originPt
                        bool startAtRefInlet = false;
                        bool endAtRefInlet = false;
                        for (int r = 0; r < refnets.Count; r++)
                        {
                            Point3d rp = new Point3d(refnets[r].Position.X, refnets[r].Position.Y, 0.0);
                            if (new Point3d(rootStart.X, rootStart.Y, 0.0).DistanceTo(rp) <= 60.0) startAtRefInlet = true;
                            if (new Point3d(rootEnd.X, rootEnd.Y, 0.0).DistanceTo(rp) <= 60.0) endAtRefInlet = true;
                        }
                        originPt = (startAtRefInlet && !endAtRefInlet) ? rootEnd : rootStart;
                    }
                    Point3d firstDownPt = (originPt == rootStart) ? rootEnd : rootStart;

                    double tol = 35.0;
                    HashSet<ObjectId> visited = new HashSet<ObjectId>();
                    Dictionary<ObjectId, List<ObjectId>> childrenMap = new Dictionary<ObjectId, List<ObjectId>>();
                    Dictionary<ObjectId, double> nodeKw = new Dictionary<ObjectId, double>();
                    List<ObjectId> postOrder = new List<ObjectId>();

                    Queue<KeyValuePair<ObjectId, Point3d>> bfs = new Queue<KeyValuePair<ObjectId, Point3d>>();
                    visited.Add(rootEnt.ObjectId);
                    childrenMap[rootEnt.ObjectId] = new List<ObjectId>();
                    bfs.Enqueue(new KeyValuePair<ObjectId, Point3d>(rootEnt.ObjectId, firstDownPt));

                    while (bfs.Count > 0)
                    {
                        var curr = bfs.Dequeue();
                        ObjectId parentId = curr.Key;
                        Point3d tip = curr.Value;
                        postOrder.Add(parentId);

                        for (int i = 0; i < polylines.Count; i++)
                        {
                            Polyline pl = polylines[i];
                            if (visited.Contains(pl.ObjectId)) continue;
                            bool hitA = pl.StartPoint.DistanceTo(tip) <= tol;
                            bool hitB = pl.EndPoint.DistanceTo(tip) <= tol;
                            if (hitA || hitB)
                            {
                                visited.Add(pl.ObjectId);
                                childrenMap[parentId].Add(pl.ObjectId);
                                childrenMap[pl.ObjectId] = new List<ObjectId>();
                                bfs.Enqueue(new KeyValuePair<ObjectId, Point3d>(pl.ObjectId, hitA ? pl.EndPoint : pl.StartPoint));
                            }
                        }

                        for (int i = 0; i < lines.Count; i++)
                        {
                            Line l = lines[i];
                            if (visited.Contains(l.ObjectId)) continue;
                            bool hitA = l.StartPoint.DistanceTo(tip) <= tol;
                            bool hitB = l.EndPoint.DistanceTo(tip) <= tol;
                            if (hitA || hitB)
                            {
                                visited.Add(l.ObjectId);
                                childrenMap[parentId].Add(l.ObjectId);
                                childrenMap[l.ObjectId] = new List<ObjectId>();
                                bfs.Enqueue(new KeyValuePair<ObjectId, Point3d>(l.ObjectId, hitA ? l.EndPoint : l.StartPoint));
                            }
                        }

                        for (int i = 0; i < arcs.Count; i++)
                        {
                            Arc a = arcs[i];
                            if (visited.Contains(a.ObjectId)) continue;
                            bool hitA = a.StartPoint.DistanceTo(tip) <= tol;
                            bool hitB = a.EndPoint.DistanceTo(tip) <= tol;
                            if (hitA || hitB)
                            {
                                visited.Add(a.ObjectId);
                                childrenMap[parentId].Add(a.ObjectId);
                                childrenMap[a.ObjectId] = new List<ObjectId>();
                                bfs.Enqueue(new KeyValuePair<ObjectId, Point3d>(a.ObjectId, hitA ? a.EndPoint : a.StartPoint));
                            }
                        }

                        for (int i = 0; i < refnets.Count; i++)
                        {
                            BlockReference br = refnets[i];
                            if (visited.Contains(br.ObjectId)) continue;
                            if (br.Position.DistanceTo(tip) <= tol)
                            {
                                visited.Add(br.ObjectId);
                                double rot = br.Rotation;
                                Vector3d bDir = new Vector3d(Math.Cos(rot), Math.Sin(rot), 0);
                                Vector3d bNorm = new Vector3d(-bDir.Y, bDir.X, 0);
                                double sign = br.ScaleFactors.Y >= 0 ? 1.0 : -1.0;

                                Point3d straightOut = br.Position + bDir * 452.671;
                                Point3d branchOut = br.Position + bDir * 452.671 + bNorm * (sign * 122.834);

                                childrenMap[parentId].Add(br.ObjectId);
                                childrenMap[br.ObjectId] = new List<ObjectId>();
                                postOrder.Add(br.ObjectId);

                                bfs.Enqueue(new KeyValuePair<ObjectId, Point3d>(br.ObjectId, straightOut));
                                bfs.Enqueue(new KeyValuePair<ObjectId, Point3d>(br.ObjectId, branchOut));
                            }
                        }
                    }

                    for (int idx = postOrder.Count - 1; idx >= 0; idx--)
                    {
                        ObjectId id = postOrder[idx];
                        List<ObjectId> ch = childrenMap[id];
                        if (ch.Count == 0)
                        {
                            Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                            double kw = GetPipeKwXData(ent);
                            if (kw < 0 && (ent is Polyline || ent is Line))
                            {
                                MText mt = FindGasLabelNearEntity(db, tr, ent);
                                kw = (mt != null) ? InferKwFromLabel(mt.Contents, defaultLeafKw) : defaultLeafKw;
                            }
                            if (kw <= 0) kw = defaultLeafKw;
                            nodeKw[id] = kw;
                        }
                        else
                        {
                            double sum = 0.0;
                            for (int c = 0; c < ch.Count; c++)
                            {
                                if (nodeKw.ContainsKey(ch[c])) sum += nodeKw[ch[c]];
                            }
                            nodeKw[id] = Math.Max(defaultLeafKw, sum);
                        }
                    }

                    foreach (var kvp in nodeKw)
                    {
                        Entity ent = tr.GetObject(kvp.Key, OpenMode.ForRead) as Entity;
                        if (ent is Polyline || ent is Line)
                        {
                            UpdateExistingGasLineSize(db, btr, tr, ent, kvp.Value, true, h);
                            updatedCount++;
                        }
                        else if (ent is Arc)
                        {
                            SetPipeKwXData(db, tr, ent, kvp.Value);
                        }
                    }

                    totalNetworkKw = nodeKw.ContainsKey(rootEnt.ObjectId) ? nodeKw[rootEnt.ObjectId] : 0.0;
                    return true;
        }

        // =========================================================================
        // --- TỰ ĐỘNG NỐI ỐNG GAS THEO CỤM (TRỤC ĐỨNG -> DÀN LẠNH, LAYER AI) ---
        // =========================================================================
        private class AutoFcuTarget
        {
            public ObjectId BlockId;
            public string BlockName;
            public Point3d Position;
            public Point3d PortPt;
            public Vector3d PortOutDir;
            public double MinX;
            public double MaxX;
            public double MinY;
            public double MaxY;
            public double Kw;
            public double SpineS;
            public double PerpOffset;
            public double BoxMinS;
            public double BoxMaxS;
            public double BoxMinPerp;
            public double BoxMaxPerp;
        }

        private static double MapDaikinIndexToKw(int idx)
        {
            if (idx <= 20) return 2.2;
            if (idx <= 25) return 2.8;
            if (idx <= 32) return 3.6;
            if (idx <= 40) return 4.5;
            if (idx <= 50) return 5.6;
            if (idx <= 63) return 7.1;
            if (idx <= 71) return 8.0;
            if (idx <= 80) return 9.0;
            if (idx <= 100) return 11.2;
            if (idx <= 125) return 14.0;
            if (idx <= 140) return 16.0;
            if (idx <= 200) return 22.4;
            if (idx <= 250) return 28.0;
            if (idx <= 400) return 45.0;
            return 7.1;
        }

        private static bool TryParseCoolingKwFromText(string rawText, out double kw)
        {
            kw = 0.0;
            if (string.IsNullOrWhiteSpace(rawText)) return false;

            // 1. Công suất trực tiếp theo kW (vd: 5.6kW, 7.1 kW)
            var mKw = System.Text.RegularExpressions.Regex.Match(rawText, @"(\d+(?:[\.,]\d+)?)\s*kw", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (mKw.Success)
            {
                double v;
                if (double.TryParse(mKw.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out v) && v > 0.5 && v < 200.0)
                {
                    kw = v;
                    return true;
                }
            }

            // 2. Công suất theo HP (vd: 2.0HP, 2.5 HP)
            var mHp = System.Text.RegularExpressions.Regex.Match(rawText, @"(\d+(?:[\.,]\d+)?)\s*hp", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (mHp.Success)
            {
                double v;
                if (double.TryParse(mHp.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out v) && v > 0.2 && v < 80.0)
                {
                    kw = v * 2.8;
                    return true;
                }
            }

            // 3. Công suất theo BTU (vd: 18000BTU, 24kBTU)
            var mBtu = System.Text.RegularExpressions.Regex.Match(rawText, @"(\d+(?:[\.,]\d+)?)\s*(k?)btu", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (mBtu.Success)
            {
                double v;
                if (double.TryParse(mBtu.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out v) && v > 0)
                {
                    bool isK = !string.IsNullOrEmpty(mBtu.Groups[2].Value) || v < 200.0;
                    kw = isK ? v * 0.293 : v / 3412.14;
                    if (kw > 0.5 && kw < 200.0) return true;
                }
            }

            // 4. Mã model Daikin VRV (vd: FXSQ50, FXSQ63-80, FXMQ100-140, FXAQ32)
            var mDkn = System.Text.RegularExpressions.Regex.Match(rawText, @"FX[A-Z]{2}\s*[-]?\s*(\d{2,3})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (mDkn.Success)
            {
                int idx;
                if (int.TryParse(mDkn.Groups[1].Value, out idx) && idx >= 15 && idx <= 500)
                {
                    kw = MapDaikinIndexToKw(idx);
                    return true;
                }
            }

            return false;
        }

        private static string GetEffectiveBlockName(Transaction tr, BlockReference bref)
        {
            if (bref == null) return "";
            try
            {
                if (bref.IsDynamicBlock && !bref.DynamicBlockTableRecord.IsNull)
                {
                    BlockTableRecord dynBtr = tr.GetObject(bref.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (dynBtr != null) return dynBtr.Name;
                }
            }
            catch { }
            return bref.Name ?? "";
        }

        internal static void GetIndoorUnitGasPort(Transaction tr, BlockReference bref, out Point3d portPt, out Vector3d portOutDir)
        {
            portPt = bref != null ? bref.Position : Point3d.Origin;
            portOutDir = new Vector3d(0, -1, 0);
            if (bref == null) return;

            try
            {
                BlockTableRecord btrDef = tr.GetObject(bref.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                if (btrDef != null)
                {
                    foreach (ObjectId entId in btrDef)
                    {
                        Entity e = tr.GetObject(entId, OpenMode.ForRead) as Entity;
                        if (e == null || e.IsErased) continue;
                        if (!string.Equals(e.Layer, "NODE_COPPER", StringComparison.OrdinalIgnoreCase)) continue;

                        if (e is Polyline)
                        {
                            Polyline pl = (Polyline)e;
                            if (pl.NumberOfVertices >= 2)
                            {
                                Point3d pLast = pl.GetPoint3dAt(pl.NumberOfVertices - 1).TransformBy(bref.BlockTransform);
                                Point3d pPrev = pl.GetPoint3dAt(pl.NumberOfVertices - 2).TransformBy(bref.BlockTransform);
                                portPt = new Point3d(pLast.X, pLast.Y, 0.0);
                                Vector3d v = new Vector3d(pLast.X - pPrev.X, pLast.Y - pPrev.Y, 0.0);
                                if (v.Length > 0.5) portOutDir = v.GetNormal();
                                return;
                            }
                        }
                        else if (e is Line)
                        {
                            Line ln = (Line)e;
                            Point3d pLast = ln.EndPoint.TransformBy(bref.BlockTransform);
                            Point3d pPrev = ln.StartPoint.TransformBy(bref.BlockTransform);
                            portPt = new Point3d(pLast.X, pLast.Y, 0.0);
                            Vector3d v = new Vector3d(pLast.X - pPrev.X, pLast.Y - pPrev.Y, 0.0);
                            if (v.Length > 0.5) portOutDir = v.GetNormal();
                            return;
                        }
                        else if (e is DBPoint)
                        {
                            Point3d pLast = ((DBPoint)e).Position.TransformBy(bref.BlockTransform);
                            portPt = new Point3d(pLast.X, pLast.Y, 0.0);
                            return;
                        }
                    }
                }
            }
            catch { }
        }

        private static double DetectIndoorUnitCapacityKw(Database db, Transaction tr, BlockReference bref, double defaultUnitKw)
        {
            if (bref == null) return defaultUnitKw;
            double kw;

            // Tầng 1: Đọc Attribute bên trong BlockReference
            if (bref.AttributeCollection != null && bref.AttributeCollection.Count > 0)
            {
                foreach (ObjectId attId in bref.AttributeCollection)
                {
                    AttributeReference att = tr.GetObject(attId, OpenMode.ForRead) as AttributeReference;
                    if (att == null || att.IsErased) continue;
                    string tag = (att.Tag ?? "").ToUpperInvariant();
                    string val = att.TextString ?? "";
                    if (TryParseCoolingKwFromText(val, out kw)) return kw;
                    if (tag.Contains("KW") || tag.Contains("CONG_SUAT") || tag.Contains("CAPACITY"))
                    {
                        double num;
                        if (double.TryParse(val.Replace(',', '.').Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out num) && num > 0.5 && num < 200.0)
                            return num;
                    }
                    if (tag.Contains("HP"))
                    {
                        double num;
                        if (double.TryParse(val.Replace(',', '.').Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out num) && num > 0.2 && num < 80.0)
                            return num * 2.8;
                    }
                }
            }

            // Tầng 2: Quét Text / MText gần Block nhất (< 1500mm)
            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
            double bestDist = 1500.0;
            double foundTextKw = -1.0;

            foreach (ObjectId id in ms)
            {
                string dxf = id.ObjectClass.DxfName;
                if (dxf == "MTEXT")
                {
                    MText mt = tr.GetObject(id, OpenMode.ForRead) as MText;
                    if (mt == null || mt.IsErased || IsGasPipeLayer(mt.Layer)) continue;
                    double d = mt.Location.DistanceTo(bref.Position);
                    if (d < bestDist && TryParseCoolingKwFromText(mt.Text ?? mt.Contents, out kw))
                    {
                        bestDist = d;
                        foundTextKw = kw;
                    }
                }
                else if (dxf == "TEXT")
                {
                    DBText dt = tr.GetObject(id, OpenMode.ForRead) as DBText;
                    if (dt == null || dt.IsErased || IsGasPipeLayer(dt.Layer)) continue;
                    double d = dt.Position.DistanceTo(bref.Position);
                    if (d < bestDist && TryParseCoolingKwFromText(dt.TextString, out kw))
                    {
                        bestDist = d;
                        foundTextKw = kw;
                    }
                }
            }
            if (foundTextKw > 0) return foundTextKw;

            // Tầng 3: Phân tích mã Daikin trong tên Block
            string effName = GetEffectiveBlockName(tr, bref);
            if (TryParseCoolingKwFromText(effName, out kw)) return kw;

            // Tầng 4: Công suất mặc định
            return defaultUnitKw;
        }

        private static int FindNextClusterIndex(Database db)
        {
            int maxIdx = 0;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                string prefix = LayerHvacGasPipe + "_CUM";
                foreach (ObjectId id in lt)
                {
                    LayerTableRecord ltr = tr.GetObject(id, OpenMode.ForRead) as LayerTableRecord;
                    if (ltr != null && ltr.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        int n;
                        if (int.TryParse(ltr.Name.Substring(prefix.Length), out n) && n > maxIdx)
                            maxIdx = n;
                    }
                }
                tr.Commit();
            }
            return maxIdx + 1;
        }

        private static void DrawGasPolylineWithCornerFillets(
            Database db, BlockTableRecord btr, Transaction tr,
            List<Point3d> rawPts, double kw, bool addAnnotations, double textHeight,
            string layerName, short colorIndex)
        {
            AddGasPolylineWithLeadArcAndFillets(
                db, btr, tr, false, Point3d.Origin, 0.0,
                rawPts, kw, addAnnotations, textHeight, layerName, colorIndex, 100.0);
        }

        private static bool IsSpineCoordClearOfFcus(double candCoord, bool isHorizontal, List<AutoFcuTarget> targets, double margin)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                double lo = (isHorizontal ? targets[i].MinY : targets[i].MinX) - margin;
                double hi = (isHorizontal ? targets[i].MaxY : targets[i].MaxX) + margin;
                if (candCoord >= lo && candCoord <= hi) return false;
            }
            return true;
        }

        /// <summary>
        /// Kiểm tra xem đoạn ống thẳng đứng tại tọa độ dọc testS (từ trục chính đến maxPerpDist theo phía sign)
        /// có cắt ngang khung bao của bất kỳ FCU nào khác không.
        /// </summary>
        private static bool HasBlockingFcuAtS(
            List<AutoFcuTarget> targets,
            AutoFcuTarget self,
            double testS,
            double sign,
            double maxPerpDist,
            double sideMargin,
            out double blockMinS,
            out double blockMaxS,
            out double blockFarPerp)
        {
            blockMinS = double.MaxValue;
            blockMaxS = double.MinValue;
            blockFarPerp = 0.0;
            bool hit = false;

            for (int i = 0; i < targets.Count; i++)
            {
                AutoFcuTarget other = targets[i];
                if (other == null || other == self) continue;

                double otherNearPerp = (sign > 0) ? other.BoxMinPerp : -other.BoxMaxPerp;
                double otherFarPerp = (sign > 0) ? other.BoxMaxPerp : -other.BoxMinPerp;

                // Chỉ xét các FCU nằm cùng phía và nằm giữa trục chính với cổng của self
                if (otherFarPerp <= 50.0) continue;
                if (otherNearPerp >= maxPerpDist - 50.0) continue;

                if (testS >= other.BoxMinS - sideMargin && testS <= other.BoxMaxS + sideMargin)
                {
                    hit = true;
                    if (other.BoxMinS < blockMinS) blockMinS = other.BoxMinS;
                    if (other.BoxMaxS > blockMaxS) blockMaxS = other.BoxMaxS;
                    if (otherFarPerp > blockFarPerp) blockFarPerp = otherFarPerp;
                }
            }
            return hit;
        }

        /// <summary>
        /// Tìm tọa độ dọc clearS an toàn né toàn bộ khung bao FCU chắn đường (cách mép vỏ máy sideMargin mm).
        /// Ưu tiên né thuận chiều trục chính (BoxMaxS + sideMargin) để tránh nhánh quay ngược đè trục chính.
        /// </summary>
        private static bool FindClearBranchRouteS(
            List<AutoFcuTarget> targets,
            AutoFcuTarget self,
            double preferredS,
            double minAllowedS,
            double sign,
            double maxPerpDist,
            double sideMargin,
            out double clearS,
            out double blockerTopPerp)
        {
            clearS = preferredS;
            blockerTopPerp = 0.0;

            double bMinS, bMaxS, bFarPerp;
            if (!HasBlockingFcuAtS(targets, self, preferredS, sign, maxPerpDist, sideMargin, out bMinS, out bMaxS, out bFarPerp))
            {
                return false;
            }

            blockerTopPerp = bFarPerp;

            // 1. Ứng viên thuận chiều trục chính (phía sau FCU chắn)
            double candFar = bMaxS + sideMargin;
            for (int step = 0; step < 6; step++)
            {
                double tMin, tMax, tFar;
                if (!HasBlockingFcuAtS(targets, self, candFar, sign, maxPerpDist, sideMargin, out tMin, out tMax, out tFar))
                    break;
                if (tFar > blockerTopPerp) blockerTopPerp = tFar;
                candFar = tMax + sideMargin;
            }

            // 2. Ứng viên phía trước FCU chắn (chỉ dùng nếu >= minAllowedS và gần hơn đáng kể)
            double candNear = bMinS - sideMargin;
            bool nearValid = (candNear >= minAllowedS);
            if (nearValid)
            {
                for (int step = 0; step < 6; step++)
                {
                    double tMin, tMax, tFar;
                    if (!HasBlockingFcuAtS(targets, self, candNear, sign, maxPerpDist, sideMargin, out tMin, out tMax, out tFar))
                        break;
                    if (tFar > blockerTopPerp) blockerTopPerp = tFar;
                    candNear = tMin - sideMargin;
                    if (candNear < minAllowedS)
                    {
                        nearValid = false;
                        break;
                    }
                }
            }

            if (nearValid && Math.Abs(candNear - preferredS) + 150.0 < Math.Abs(candFar - preferredS))
            {
                clearS = candNear;
            }
            else
            {
                clearS = Math.Max(minAllowedS, candFar);
            }
            return true;
        }

        private static double ChooseCorridorSpineCoord(double riserCoord, bool isHorizontal, List<AutoFcuTarget> targets)
        {
            double clearMargin = 250.0;
            if (IsSpineCoordClearOfFcus(riserCoord, isHorizontal, targets, clearMargin))
                return riserCoord;

            double sumCenter = 0.0;
            double allMin = double.MaxValue;
            double allMax = double.MinValue;
            List<double[]> intervals = new List<double[]>();

            for (int i = 0; i < targets.Count; i++)
            {
                double lo = isHorizontal ? targets[i].MinY : targets[i].MinX;
                double hi = isHorizontal ? targets[i].MaxY : targets[i].MaxX;
                sumCenter += (lo + hi) * 0.5;
                if (lo < allMin) allMin = lo;
                if (hi > allMax) allMax = hi;
                intervals.Add(new double[] { lo, hi });
            }

            double avgCenter = sumCenter / targets.Count;
            if (IsSpineCoordClearOfFcus(avgCenter, isHorizontal, targets, clearMargin))
                return avgCenter;

            // Gộp các khoảng thân dàn lạnh theo phương vuông góc để tìm hành lang trống ở giữa
            intervals.Sort((a, b) => a[0].CompareTo(b[0]));
            List<double[]> merged = new List<double[]>();
            for (int i = 0; i < intervals.Count; i++)
            {
                if (merged.Count == 0 || intervals[i][0] > merged[merged.Count - 1][1])
                    merged.Add(new double[] { intervals[i][0], intervals[i][1] });
                else if (intervals[i][1] > merged[merged.Count - 1][1])
                    merged[merged.Count - 1][1] = intervals[i][1];
            }

            double bestGapMid = double.NaN;
            double bestGapWidth = 450.0;
            for (int i = 0; i < merged.Count - 1; i++)
            {
                double gapW = merged[i + 1][0] - merged[i][1];
                if (gapW > bestGapWidth)
                {
                    bestGapWidth = gapW;
                    bestGapMid = (merged[i][1] + merged[i + 1][0]) * 0.5;
                }
            }
            if (!double.IsNaN(bestGapMid)) return bestGapMid;

            // Nếu toàn bộ dàn nằm cùng 1 hàng (không có hành lang giữa), đặt trục ra phía gần Trục Đứng hơn
            double outLow = allMin - 650.0;
            double outHigh = allMax + 650.0;
            return (Math.Abs(riserCoord - outLow) <= Math.Abs(riserCoord - outHigh)) ? outLow : outHigh;
        }

        private static void InsertRiserBlockAndAiNote(
            Database db, BlockTableRecord btr, Transaction tr,
            ObjectId riserBlockId, Point3d riserPt,
            int clusterNum, double totalClusterKw, double textHeight)
        {
            EnsureLayer(db, tr, LayerHvacAiRiser, 4); // Cyan nổi bật trên nền tối
            DaikinRefnetSpec rootSpec = GetDaikinRefnetByCapacity(totalClusterKw);

            if (!riserBlockId.IsNull)
            {
                BlockReference bref = new BlockReference(riserPt, riserBlockId);
                bref.Layer = LayerHvacAiRiser;
                bref.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                btr.AppendEntity(bref);
                tr.AddNewlyCreatedDBObject(bref, true);

                BlockTableRecord blkDef = tr.GetObject(riserBlockId, OpenMode.ForRead) as BlockTableRecord;
                if (blkDef != null)
                {
                    foreach (ObjectId attId in blkDef)
                    {
                        AttributeDefinition attDef = tr.GetObject(attId, OpenMode.ForRead) as AttributeDefinition;
                        if (attDef != null && !attDef.Constant)
                        {
                            AttributeReference attRef = new AttributeReference();
                            attRef.SetAttributeFromBlock(attDef, bref.BlockTransform);
                            attRef.Layer = LayerHvacAiRiser;
                            string tag = (attDef.Tag ?? "").ToUpperInvariant();
                            if (tag == "TEN_TRUC") attRef.TextString = string.Format("CUM-{0}", clusterNum);
                            else if (tag == "CONG_SUAT") attRef.TextString = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.#} kW", totalClusterKw);
                            else if (tag == "ONG_HOI") attRef.TextString = string.Format(System.Globalization.CultureInfo.InvariantCulture, "%%C{0:0.##}", rootSpec.GasDiaMm);
                            else if (tag == "ONG_LONG") attRef.TextString = string.Format(System.Globalization.CultureInfo.InvariantCulture, "%%C{0:0.##}", rootSpec.LiqDiaMm);
                            else if (tag == "TANG") attRef.TextString = string.Format("CUM {0}", clusterNum);

                            bref.AttributeCollection.AppendAttribute(attRef);
                            tr.AddNewlyCreatedDBObject(attRef, true);
                        }
                    }
                }
            }

            // Vẽ Leader + MText ghi chú Trục Đứng trên Layer AI (MEP_HVAC_AI_TRUC_DUNG)
            double h = textHeight > 0 ? textHeight : 200.0;
            Point3d pElbow = riserPt + new Vector3d(h * 1.8, h * 1.8, 0);
            Point3d pEnd = pElbow + new Vector3d(h * 2.5, 0, 0);

            Polyline leaderPl = new Polyline();
            leaderPl.AddVertexAt(0, new Point2d(riserPt.X, riserPt.Y), 0, 0, 0);
            leaderPl.AddVertexAt(1, new Point2d(pElbow.X, pElbow.Y), 0, 0, 0);
            leaderPl.AddVertexAt(2, new Point2d(pEnd.X, pEnd.Y), 0, 0, 0);
            leaderPl.Layer = LayerHvacAiRiser;
            leaderPl.Color = Color.FromColorIndex(ColorMethod.ByAci, 4);
            btr.AppendEntity(leaderPl);
            tr.AddNewlyCreatedDBObject(leaderPl, true);

            MText note = new MText();
            note.Location = pEnd + new Vector3d(h * 0.25, 0, 0);
            note.TextHeight = h;
            note.Layer = LayerHvacAiRiser;
            note.Color = Color.FromColorIndex(ColorMethod.ByAci, 4);
            note.Attachment = AttachmentPoint.MiddleLeft;
            note.Contents = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "TRỤC ĐỨNG GAS - CỤM {0}\\P({1:0.#} kW / {2:0.#} HP | Ø{3:0.##}/Ø{4:0.##})",
                clusterNum, totalClusterKw, totalClusterKw / 2.8, rootSpec.GasDiaMm, rootSpec.LiqDiaMm);
            btr.AppendEntity(note);
            tr.AddNewlyCreatedDBObject(note, true);
        }

        public static bool AutoRouteRefrigerantClusters(Document doc, RefrigerantRoutingParams p, out int totalClusters, out int totalUnits)
        {
            totalClusters = 0;
            totalUnits = 0;
            if (doc == null || p == null) return false;

            Database db = doc.Database;
            Editor ed = doc.Editor;
            double textHeight = p.TextHeight > 0 ? p.TextHeight : 200.0;
            double defaultUnitKw = 7.1;

            using (DocumentLock docLock = doc.LockDocument())
            {
                // Nạp sẵn 2 Block chuẩn từ Thư Viện\DHKK trước khi mở Transaction vẽ
                ObjectId refnetBlockId = EnsureBlockImported(db, "NTT-BOCHIAGA", "NTT-BOCHIAGA.dwg");
                ObjectId riserBlockId = EnsureBlockImported(db, "NTT-TrucOngDong", "NTT-TrucOngDong.dwg");

                int clusterNum = FindNextClusterIndex(db);
                Matrix3d ucsToWcs = ed.CurrentUserCoordinateSystem;

                while (true)
                {
                    PromptPointOptions ppoRiser = new PromptPointOptions(
                        string.Format("\n[ĐHKK - CỤM {0}] Click chọn vị trí TRỤC ĐỨNG / DÀN NÓNG (ESC để dừng): ", clusterNum));
                    PromptPointResult pprRiser = ed.GetPoint(ppoRiser);
                    if (pprRiser.Status != PromptStatus.OK) break;

                    Point3d riserPt = pprRiser.Value.TransformBy(ucsToWcs);

                    PromptSelectionOptions pso = new PromptSelectionOptions();
                    pso.MessageForAdding = string.Format("\n[ĐHKK - CỤM {0}] Quét chọn các Block Dàn Lạnh thuộc Cụm {0}: ", clusterNum);
                    SelectionFilter filter = new SelectionFilter(new TypedValue[] {
                        new TypedValue((int)DxfCode.Start, "INSERT")
                    });
                    PromptSelectionResult psr = ed.GetSelection(pso, filter);
                    if (psr.Status != PromptStatus.OK || psr.Value == null || psr.Value.Count == 0)
                    {
                        ed.WriteMessage(string.Format("\n[ĐHKK] Đã hủy Cụm {0} (không có block dàn lạnh nào được chọn).", clusterNum));
                        break;
                    }

                    double totalClusterKw = 0.0;
                    int clusterUnitCount = 0;

                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        short clusterColor;
                        string clusterLayer = GetClusterGasLayer(clusterNum, out clusterColor);
                        EnsureLayer(db, tr, clusterLayer, clusterColor);
                        EnsureLayer(db, tr, LayerHvacRefnet, 2);
                        EnsureLayer(db, tr, LayerHvacAiRiser, 4);

                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                        // 1. Trích xuất danh sách dàn lạnh + cổng NODE_COPPER + công suất đa tầng
                        List<AutoFcuTarget> targets = new List<AutoFcuTarget>();
                        foreach (SelectedObject so in psr.Value)
                        {
                            if (so == null || so.ObjectId.IsNull) continue;
                            BlockReference br = tr.GetObject(so.ObjectId, OpenMode.ForRead) as BlockReference;
                            if (br == null || br.IsErased) continue;

                            string effName = GetEffectiveBlockName(tr, br);
                            if (effName.IndexOf("BOCHIAGA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                effName.IndexOf("TrucOngDong", StringComparison.OrdinalIgnoreCase) >= 0)
                                continue;

                            Point3d portPt;
                            Vector3d portOutDir;
                            GetIndoorUnitGasPort(tr, br, out portPt, out portOutDir);
                            double kw = DetectIndoorUnitCapacityKw(db, tr, br, defaultUnitKw);

                            double bMinX = br.Position.X - 500.0;
                            double bMaxX = br.Position.X + 500.0;
                            double bMinY = br.Position.Y - 500.0;
                            double bMaxY = br.Position.Y + 500.0;
                            try
                            {
                                Extents3d ext = br.GeometricExtents;
                                bMinX = ext.MinPoint.X;
                                bMaxX = ext.MaxPoint.X;
                                bMinY = ext.MinPoint.Y;
                                bMaxY = ext.MaxPoint.Y;
                            }
                            catch { }

                            targets.Add(new AutoFcuTarget
                            {
                                BlockId = so.ObjectId,
                                BlockName = effName,
                                Position = br.Position,
                                PortPt = portPt,
                                PortOutDir = portOutDir,
                                MinX = bMinX,
                                MaxX = bMaxX,
                                MinY = bMinY,
                                MaxY = bMaxY,
                                Kw = kw
                            });
                            totalClusterKw += kw;
                        }

                        if (targets.Count == 0)
                        {
                            tr.Commit();
                            ed.WriteMessage(string.Format("\n[ĐHKK] Không tìm thấy block dàn lạnh hợp lệ cho Cụm {0}!", clusterNum));
                            break;
                        }

                        clusterUnitCount = targets.Count;

                        // 2. Chèn Block Trục đứng NTT-TrucOngDong + 5 Attribute + Leader trên Layer AI
                        InsertRiserBlockAndAiNote(db, btr, tr, riserBlockId, riserPt, clusterNum, totalClusterKw, textHeight);

                        // 3. Định tuyến Tuyến Xương Cá Vuông Góc (Orthogonal Corridor Spine + Né thân dàn lạnh + 1 LWPOLYLINE/đoạn)
                        if (targets.Count == 1)
                        {
                            Point3d pEnd = targets[0].PortPt;
                            Point3d corner = (Math.Abs(pEnd.X - riserPt.X) >= Math.Abs(pEnd.Y - riserPt.Y))
                                ? new Point3d(pEnd.X, riserPt.Y, 0)
                                : new Point3d(riserPt.X, pEnd.Y, 0);
                            DrawGasPolylineWithCornerFillets(
                                db, btr, tr,
                                new List<Point3d> { riserPt, corner, pEnd },
                                targets[0].Kw, p.AddAnnotations, textHeight, clusterLayer, clusterColor);
                        }
                        else
                        {
                            double minX = riserPt.X, maxX = riserPt.X, minY = riserPt.Y, maxY = riserPt.Y;
                            double sumX = 0, sumY = 0;

                            for (int i = 0; i < targets.Count; i++)
                            {
                                Point3d pt = targets[i].PortPt;
                                if (pt.X < minX) minX = pt.X;
                                if (pt.X > maxX) maxX = pt.X;
                                if (pt.Y < minY) minY = pt.Y;
                                if (pt.Y > maxY) maxY = pt.Y;
                                sumX += pt.X;
                                sumY += pt.Y;
                            }

                            bool isHorizontal = (maxX - minX) >= (maxY - minY);
                            double avgX = sumX / targets.Count;
                            double avgY = sumY / targets.Count;

                            Vector3d uMain;
                            double spineCoord;
                            if (isHorizontal)
                            {
                                double dirSign = (avgX >= riserPt.X) ? 1.0 : -1.0;
                                uMain = new Vector3d(dirSign, 0, 0);
                                spineCoord = ChooseCorridorSpineCoord(riserPt.Y, true, targets);
                            }
                            else
                            {
                                double dirSign = (avgY >= riserPt.Y) ? 1.0 : -1.0;
                                uMain = new Vector3d(0, dirSign, 0);
                                spineCoord = ChooseCorridorSpineCoord(riserPt.X, false, targets);
                            }

                            Vector3d normal = new Vector3d(-uMain.Y, uMain.X, 0);
                            Point3d spineOrigin = isHorizontal
                                ? new Point3d(riserPt.X, spineCoord, 0)
                                : new Point3d(spineCoord, riserPt.Y, 0);

                            // Chiếu cổng NODE_COPPER và 4 góc khung bao từng dàn lạnh lên hệ (uMain, normal)
                            for (int i = 0; i < targets.Count; i++)
                            {
                                AutoFcuTarget t = targets[i];
                                Vector3d rel = t.PortPt - spineOrigin;
                                t.SpineS = rel.DotProduct(uMain);
                                t.PerpOffset = rel.DotProduct(normal);

                                Point3d[] corners = new Point3d[]
                                {
                                    new Point3d(t.MinX, t.MinY, 0),
                                    new Point3d(t.MaxX, t.MinY, 0),
                                    new Point3d(t.MaxX, t.MaxY, 0),
                                    new Point3d(t.MinX, t.MaxY, 0)
                                };
                                double bMinS = double.MaxValue, bMaxS = double.MinValue;
                                double bMinP = double.MaxValue, bMaxP = double.MinValue;
                                for (int c = 0; c < 4; c++)
                                {
                                    Vector3d rc = corners[c] - spineOrigin;
                                    double cs = rc.DotProduct(uMain);
                                    double cp = rc.DotProduct(normal);
                                    if (cs < bMinS) bMinS = cs;
                                    if (cs > bMaxS) bMaxS = cs;
                                    if (cp < bMinP) bMinP = cp;
                                    if (cp > bMaxP) bMaxP = cp;
                                }
                                t.BoxMinS = bMinS;
                                t.BoxMaxS = bMaxS;
                                t.BoxMinPerp = bMinP;
                                t.BoxMaxPerp = bMaxP;
                            }
                            // Sort theo dọc trục chính; nếu 2 FCU xếp thẳng hàng dọc (|ΔS| <= 300mm) thì luôn xếp FCU gần trục trước, FCU xa trục sau
                            targets.Sort((a, b) =>
                            {
                                if (Math.Abs(a.SpineS - b.SpineS) <= 300.0)
                                {
                                    return Math.Abs(a.PerpOffset).CompareTo(Math.Abs(b.PerpOffset));
                                }
                                return a.SpineS.CompareTo(b.SpineS);
                            });

                            double blockLen = 452.671;
                            double branchArcR = 100.0;
                            double sideClear = 350.0;
                            double backClear = 400.0;
                            double obstacleMargin = 300.0;
                            double leadDist = riserPt.DistanceTo(spineOrigin);
                            // Rule cứng: bộ chia đầu tiên cách góc cua / Trục đứng >= 500mm
                            double minNextS = MinRefnetToElbowGapMm + blockLen;

                            Point3d currSpinePt = spineOrigin;
                            bool isFirstTrunk = true;
                            double remainingKw = totalClusterKw;

                            // Vẽ từng bộ chia NTT-BOCHIAGA + nhánh (1 LWPOLYLINE liền mạch có Bulge R=100 + 1 Text)
                            for (int k = 0; k < targets.Count - 1; k++)
                            {
                                AutoFcuTarget u = targets[k];
                                double sign = u.PerpOffset >= 0 ? 1.0 : -1.0;
                                Vector3d perpDir = normal * sign;
                                double portPerpDist = Math.Abs(u.PerpOffset);
                                double boxFarPerp = (sign > 0) ? u.BoxMaxPerp : -u.BoxMinPerp;
                                bool portFacesSpine = (u.PortOutDir.DotProduct(perpDir) < -0.25);

                                double desiredArcEndS;
                                bool hasBlocker = false;
                                double blockerTopPerp = 0.0;
                                if (portFacesSpine)
                                {
                                    // Kiểm tra né thân mọi FCU khác nằm chắn giữa trục chính và cổng u.PortPt (cách mép 300mm)
                                    hasBlocker = FindClearBranchRouteS(
                                        targets, u, u.SpineS, minNextS + branchArcR, sign, portPerpDist, obstacleMargin,
                                        out desiredArcEndS, out blockerTopPerp);
                                }
                                else
                                {
                                    // Cổng quay ngược trục chính (như dàn dưới): đặt lệch mép ngoài thân dàn 350mm để ôm vòng né máy
                                    double nearWrapS = u.BoxMinS - sideClear;
                                    double farWrapS = u.BoxMaxS + sideClear;
                                    desiredArcEndS = (nearWrapS - branchArcR >= minNextS) ? nearWrapS : farWrapS;
                                }

                                double projS = Math.Max(minNextS, desiredArcEndS - branchArcR);
                                double actualArcEndS = projS + branchArcR;

                                // Kiểm tra lại tại actualArcEndS phòng trường hợp bị minNextS đẩy đè vào 1 FCU chắn khác
                                if (portFacesSpine)
                                {
                                    double reClearS;
                                    double reTopPerp;
                                    if (FindClearBranchRouteS(targets, u, actualArcEndS, actualArcEndS, sign, portPerpDist, obstacleMargin, out reClearS, out reTopPerp))
                                    {
                                        hasBlocker = true;
                                        if (reTopPerp > blockerTopPerp) blockerTopPerp = reTopPerp;
                                        actualArcEndS = reClearS;
                                        projS = Math.Max(minNextS, actualArcEndS - branchArcR);
                                        actualArcEndS = projS + branchArcR;
                                    }
                                }

                                Point3d projPt = spineOrigin + uMain * projS;
                                Point3d pIns = projPt - uMain * blockLen;

                                // Đoạn trục chính dẫn tới đầu vào bộ chia (1 LWPOLYLINE nguyên khối, gộp cả đoạn dẫn từ Trục đứng nếu là đoạn đầu)
                                if (isFirstTrunk)
                                {
                                    List<Point3d> trunkPts = new List<Point3d>();
                                    trunkPts.Add(riserPt);
                                    if (leadDist > 15.0) trunkPts.Add(spineOrigin);
                                    trunkPts.Add(pIns);
                                    DrawGasPolylineWithCornerFillets(db, btr, tr, trunkPts, remainingKw, p.AddAnnotations, textHeight, clusterLayer, clusterColor);
                                    isFirstTrunk = false;
                                }
                                else if ((pIns - currSpinePt).DotProduct(uMain) > 2.0)
                                {
                                    AddGasPipeSegmentAndLabel(db, btr, tr, currSpinePt, pIns, remainingKw, p.AddAnnotations, textHeight, clusterLayer, clusterColor);
                                }

                                // Chèn bộ chia NTT-BOCHIAGA trên trục chính
                                if (!refnetBlockId.IsNull)
                                {
                                    BlockReference bref = new BlockReference(pIns, refnetBlockId);
                                    bref.Layer = LayerHvacRefnet;
                                    bref.Rotation = Math.Atan2(uMain.Y, uMain.X);
                                    bref.ScaleFactors = new Scale3d(1.0, sign, 1.0);
                                    btr.AppendEntity(bref);
                                    tr.AddNewlyCreatedDBObject(bref, true);
                                }

                                // Điểm bắt đầu cổng ra nhánh + cung bo R = 100 tích hợp thẳng vào LWPOLYLINE nhánh
                                Point3d branchOutPt = projPt + perpDir * 122.834;
                                Point3d arcEndPt = spineOrigin + uMain * actualArcEndS + perpDir * (122.834 + branchArcR);
                                double leadBulge = sign * Math.Tan(Math.PI / 8.0);

                                List<Point3d> branchPath = new List<Point3d>();
                                branchPath.Add(arcEndPt);

                                if (portFacesSpine)
                                {
                                    if (!hasBlocker && Math.Abs(u.SpineS - actualArcEndS) <= 15.0)
                                    {
                                        branchPath.Add(u.PortPt);
                                    }
                                    else
                                    {
                                        double midPerp;
                                        if (hasBlocker && blockerTopPerp > 0.0)
                                        {
                                            // Vượt qua nóc FCU chắn ít nhất 300mm (hoặc nằm giữa khoảng hở 2 hàng FCU)
                                            double clearOver = blockerTopPerp + obstacleMargin;
                                            if (clearOver > portPerpDist - 180.0 && portPerpDist > blockerTopPerp + 120.0)
                                            {
                                                clearOver = (blockerTopPerp + portPerpDist) * 0.5;
                                            }
                                            midPerp = Math.Max(122.834 + branchArcR + 200.0, clearOver);
                                        }
                                        else
                                        {
                                            midPerp = Math.Max(122.834 + branchArcR + 200.0, portPerpDist - 250.0);
                                            if (midPerp > portPerpDist - 120.0) midPerp = portPerpDist;
                                        }
                                        Point3d pJog1 = spineOrigin + uMain * actualArcEndS + perpDir * midPerp;
                                        Point3d pJog2 = spineOrigin + uMain * u.SpineS + perpDir * midPerp;
                                        branchPath.Add(pJog1);
                                        branchPath.Add(pJog2);
                                        branchPath.Add(u.PortPt);
                                    }
                                }
                                else
                                {
                                    // Chạy vòng né khung bao thân dàn lạnh (cách mép bên 350mm, cách đáy 400mm, bo R=100 mọi góc)
                                    double passPerp = Math.Max(portPerpDist, boxFarPerp) + backClear;
                                    Point3d pWrap1 = spineOrigin + uMain * actualArcEndS + perpDir * passPerp;
                                    Point3d pWrap2 = spineOrigin + uMain * u.SpineS + perpDir * passPerp;
                                    branchPath.Add(pWrap1);
                                    branchPath.Add(pWrap2);
                                    branchPath.Add(u.PortPt);
                                }

                                AddGasPolylineWithLeadArcAndFillets(
                                    db, btr, tr, true, branchOutPt, leadBulge,
                                    branchPath, u.Kw, p.AddAnnotations, textHeight, clusterLayer, clusterColor, 100.0);

                                remainingKw = Math.Max(1.0, remainingKw - u.Kw);
                                currSpinePt = projPt;
                                // Rule cứng bắt buộc: đoạn ống thẳng giữa 2 bộ chia liên tiếp LUÔN >= 1000mm
                                minNextS = projS + blockLen + MinRefnetToRefnetGapMm;
                            }

                            // Dàn lạnh cuối cùng: 1 LWPOLYLINE liền mạch từ trục chính (né mọi FCU chắn, cấm quay ngược đè bộ chia)
                            AutoFcuTarget lastU = targets[targets.Count - 1];
                            double lastSign = lastU.PerpOffset >= 0 ? 1.0 : -1.0;
                            Vector3d lastPerpDir = normal * lastSign;
                            double lastPortPerpDist = Math.Abs(lastU.PerpOffset);
                            double lastBoxFarPerp = (lastSign > 0) ? lastU.BoxMaxPerp : -lastU.BoxMinPerp;
                            bool lastPortFacesSpine = (lastU.PortOutDir.DotProduct(lastPerpDir) < -0.25);

                            double currS = (currSpinePt - spineOrigin).DotProduct(uMain);
                            List<Point3d> tailPath = new List<Point3d>();
                            if (isFirstTrunk)
                            {
                                tailPath.Add(riserPt);
                                if (leadDist > 15.0) tailPath.Add(spineOrigin);
                            }
                            else
                            {
                                tailPath.Add(currSpinePt);
                            }

                            if (lastPortFacesSpine)
                            {
                                // Luôn đi thuận chiều uMain vượt qua đầu ra bộ chia tối thiểu 180mm — cấm quay ngược đè trục chính
                                double minTailTurnS = currS + 180.0;
                                double prefTailS = Math.Max(minTailTurnS, lastU.SpineS);
                                double clearTailS;
                                double tailBlockerTop;
                                bool tailBlocked = FindClearBranchRouteS(
                                    targets, lastU, prefTailS, minTailTurnS, lastSign, lastPortPerpDist, obstacleMargin,
                                    out clearTailS, out tailBlockerTop);

                                double lastTurnS = Math.Max(minTailTurnS, clearTailS);
                                Point3d pLastTurn = spineOrigin + uMain * lastTurnS;
                                tailPath.Add(pLastTurn);

                                if (tailBlocked || Math.Abs(lastTurnS - lastU.SpineS) > 15.0)
                                {
                                    double midPerp;
                                    if (tailBlocked && tailBlockerTop > 0.0)
                                    {
                                        double clearOver = tailBlockerTop + obstacleMargin;
                                        if (clearOver > lastPortPerpDist - 180.0 && lastPortPerpDist > tailBlockerTop + 120.0)
                                        {
                                            clearOver = (tailBlockerTop + lastPortPerpDist) * 0.5;
                                        }
                                        midPerp = Math.Max(250.0, clearOver);
                                    }
                                    else
                                    {
                                        midPerp = Math.Max(250.0, lastPortPerpDist - 250.0);
                                    }
                                    tailPath.Add(spineOrigin + uMain * lastTurnS + lastPerpDir * midPerp);
                                    tailPath.Add(spineOrigin + uMain * lastU.SpineS + lastPerpDir * midPerp);
                                }
                                tailPath.Add(lastU.PortPt);
                            }
                            else
                            {
                                double nearWrapS = lastU.BoxMinS - sideClear;
                                double farWrapS = lastU.BoxMaxS + sideClear;
                                double wrapS = (nearWrapS >= currS + 180.0) ? nearWrapS : Math.Max(currS + 180.0, farWrapS);
                                double passPerp = Math.Max(lastPortPerpDist, lastBoxFarPerp) + backClear;

                                tailPath.Add(spineOrigin + uMain * wrapS);
                                tailPath.Add(spineOrigin + uMain * wrapS + lastPerpDir * passPerp);
                                tailPath.Add(spineOrigin + uMain * lastU.SpineS + lastPerpDir * passPerp);
                                tailPath.Add(lastU.PortPt);
                            }

                            DrawGasPolylineWithCornerFillets(db, btr, tr, tailPath, lastU.Kw, p.AddAnnotations, textHeight, clusterLayer, clusterColor);
                        }

                        tr.Commit();
                    }

                    totalClusters++;
                    totalUnits += clusterUnitCount;
                    ed.Regen();

                    ed.WriteMessage(string.Format(
                        "\n[ĐHKK] ✓ Đã hoàn tất CỤM {0}: {1} dàn lạnh | Tổng {2:0.#} kW (~{3:0.#} HP) | Layer: {4}_CUM{0} | Trục đứng: {5}",
                        clusterNum, clusterUnitCount, totalClusterKw, totalClusterKw / 2.8, LayerHvacGasPipe, LayerHvacAiRiser));

                    PromptKeywordOptions pko = new PromptKeywordOptions(
                        string.Format("\n[ĐHKK] Tiếp tục vẽ CỤM {0}? ", clusterNum + 1));
                    pko.Keywords.Add("Co", "Co", "Có");
                    pko.Keywords.Add("Khong", "Khong", "Không");
                    pko.Keywords.Default = "Co";
                    PromptResult pkr = ed.GetKeywords(pko);
                    if (pkr.Status != PromptStatus.OK || pkr.StringResult == "Khong") break;

                    clusterNum++;
                }

                return totalClusters > 0;
            }
        }

        // --- VẼ ĐƯỜNG ỐNG NƯỚC NGƯNG CÓ TÙY CHỌN ĐỘ DỐC & ĐÁNH ĐỘ DỐC TỰ ĐỘNG ---
        public static bool RouteCondensateDrainAlongPolyline(Document doc, ObjectId plId, DrainRoutingParams p)
        {
            if (doc == null || plId.IsNull || p == null) return false;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            using (DocumentLock docLock = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    Entity ent = tr.GetObject(plId, OpenMode.ForRead) as Entity;
                    if (ent == null) return false;

                    List<Point3d> pts = ExtractPointsFromEntity(tr, ent);
                    if (pts.Count < 2)
                    {
                        ed.WriteMessage("\n[ĐHKK] Tuyến Polyline phải có ít nhất 2 điểm tọa độ!");
                        return false;
                    }

                    EnsureLayer(db, tr, LayerHvacDrain, 140); // Blue-Cyan

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    double totalKw = Math.Max(3.0, p.TotalCoolingKw);
                    double outerDia;
                    string pipeName = GetCondensateDrainSize(totalKw, out outerDia);
                    double slope = Math.Max(0.5, p.SlopePercent);
                    double currentElev = p.StartElevationM > 0.5 ? p.StartElevationM : 2.8;

                    int segCount = pts.Count - 1;

                    for (int i = 0; i < segCount; i++)
                    {
                        Point3d pA = pts[i];
                        Point3d pB = pts[i + 1];
                        double dist = pA.DistanceTo(pB);
                        if (dist < 10.0) continue;

                        Vector3d dir = (pB - pA).GetNormal();
                        Vector3d normal = new Vector3d(-dir.Y, dir.X, 0);

                        Line line = new Line(pA, pB);
                        line.Layer = LayerHvacDrain;
                        line.Color = Color.FromColorIndex(ColorMethod.ByAci, 140);
                        btr.AppendEntity(line);
                        tr.AddNewlyCreatedDBObject(line, true);

                        // Tính sụt cao độ do độ dốc
                        double dropM = (dist / 1000.0) * (slope / 100.0);
                        double nextElev = currentElev - dropM;

                        if (p.AddSlopeArrow)
                        {
                            Point3d midPt = pA + dir * (dist / 2.0);
                            DrawSlopeAnnotation(btr, tr, midPt, dir, normal, slope, pipeName, currentElev, nextElev);
                        }

                        currentElev = nextElev;
                    }

                    tr.Commit();
                    ed.WriteMessage(string.Format("\n[ĐHKK] Đã vẽ tuyến Ống Nước Ngưng {0} có độ dốc i={1:F1}% thành công!", pipeName, slope));
                    return true;
                }
            }
        }

        private static void DrawSlopeAnnotation(BlockTableRecord btr, Transaction tr, Point3d pt, Vector3d dir, Vector3d normal, double slopePercent, string pipeName, double startElev = 0, double endElev = 0)
        {
            // Vẽ mũi tên chỉ hướng dốc dòng chảy
            double arrowLen = 100.0;
            Point3d arrowStart = pt - dir * (arrowLen / 2.0);
            Point3d arrowEnd = pt + dir * (arrowLen / 2.0);

            Polyline arrow = new Polyline();
            arrow.AddVertexAt(0, new Point2d(arrowStart.X, arrowStart.Y), 0, 4.0, 4.0);
            arrow.AddVertexAt(1, new Point2d(arrowEnd.X - dir.X * 30.0, arrowEnd.Y - dir.Y * 30.0), 0, 16.0, 0);
            arrow.AddVertexAt(2, new Point2d(arrowEnd.X, arrowEnd.Y), 0, 0, 0);
            arrow.Layer = LayerHvacDrain;
            arrow.Color = Color.FromColorIndex(ColorMethod.ByAci, 140);
            btr.AppendEntity(arrow);
            tr.AddNewlyCreatedDBObject(arrow, true);

            // MText ghi chú độ dốc
            MText mtext = new MText();
            mtext.Location = pt + normal * 40.0;
            mtext.TextHeight = 50.0;
            mtext.Layer = LayerHvacDrain;
            mtext.Color = Color.FromColorIndex(ColorMethod.ByAci, 140);

            double angle = Math.Atan2(dir.Y, dir.X);
            if (angle > Math.PI / 2.0) angle -= Math.PI;
            else if (angle < -Math.PI / 2.0) angle += Math.PI;
            mtext.Rotation = angle;
            mtext.Attachment = AttachmentPoint.BottomCenter;

            if (startElev > 0 && endElev > 0)
            {
                mtext.Contents = string.Format("{0} (i = {1:F1}%)\\PH: +{2:F2}m -> +{3:F2}m", pipeName, slopePercent, startElev, endElev);
            }
            else
            {
                mtext.Contents = string.Format("{0} (i = {1:F1}%)", pipeName, slopePercent);
            }

            btr.AppendEntity(mtext);
            tr.AddNewlyCreatedDBObject(mtext, true);
        }

        // --- XUẤT BẢNG TÍNH TOÁN ỐNG GIÓ VÀO CAD ---
        public static void DrawDuctSizingTableInCad(Document doc, HvacDuctCalcResult res, HvacDuctCalcInput inp)
        {
            if (doc == null || res == null) return;
            Editor ed = doc.Editor;

            using (DocumentLock docLock = doc.LockDocument())
            {
                PromptPointOptions ppo = new PromptPointOptions("\n[ĐHKK] Chọn điểm đặt bảng tính kích thước ống gió trên CAD: ");
                PromptPointResult ppr = ed.GetPoint(ppo);
                if (ppr.Status != PromptStatus.OK) return;

                Point3d ucsPt = ppr.Value;
                Point3d wcsPt = ucsPt.TransformBy(ed.CurrentUserCoordinateSystem);

                Database db = doc.Database;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerHvacTable, 4);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    Table table = new Table();
                    table.TableStyle = db.Tablestyle;
                    table.Position = wcsPt;
                    table.Layer = LayerHvacTable;

                    int rows = 12;
                    int cols = 3;
                    table.SetSize(rows, cols);
                    table.SetRowHeight(12.0);
                    table.Columns[0].Width = 160.0;
                    table.Columns[1].Width = 110.0;
                    table.Columns[2].Width = 180.0;

                    // Header
                    table.Cells[0, 0].TextString = "BẢNG TÍNH TOÁN KÍCH THƯỚC & THỦY LỰC ĐƯỜNG ỐNG GIÓ (TCVN 5687 / SMACNA)";
                    table.Cells[0, 0].TextHeight = 5.0;

                    // Subheaders
                    table.Cells[1, 0].TextString = "THÔNG SỐ KỸ THUẬT";
                    table.Cells[1, 1].TextString = "GIÁ TRỊ TÍNH";
                    table.Cells[1, 2].TextString = "TIÊU CHUẨN / QUY CÁCH ĐỀ XUẤT";

                    string[,] data = new string[,]
                    {
                        { "1. Lưu lượng gió thiết kế (Q)", string.Format("{0:F0} CMH", res.AirFlowCmh), string.Format("Tương đương {0:F0} CFM", res.AirFlowCfm) },
                        { "2. Vận tốc gió thiết kế (V)", string.Format("{0:F1} m/s", inp.VelocityMs), "Đạt chuẩn độ ồn đường ống cấp/hồi" },
                        { "3. Diện tích tiết diện yêu cầu", string.Format("{0:F3} m²", res.CrossAreaM2), "A = Q / (3600 x V)" },
                        { "4. KÍCH THƯỚC ỐNG CHỮ NHẬT (W x H)", string.Format("{0:F0} x {1:F0} mm", res.RectWidthMm, res.RectHeightMm), string.Format("Tỷ lệ cạnh W/H = {0:F1} <= 4:1 (Đạt)", res.RectAspectRatio) },
                        { "5. Đường kính ống tròn tương đương", string.Format("Ø{0:F0} mm", res.RoundStandardMm), string.Format("Đường kính tính toán Ø{0:F1} mm", res.RoundDiameterMm) },
                        { "6. Vận tốc gió thực tế (V thực)", string.Format("{0:F2} m/s", res.ActualVelocityMs), "Kiểm tra tiêu chuẩn âm học ASHRAE" },
                        { "7. Tổn thất ma sát đơn vị (ΔP/L)", string.Format("{0:F2} Pa/m", res.UnitFrictionLossPam), "Công thức thủy lực Colebrook-Altshul" },
                        { "8. Tổng tổn thất ma sát ống thẳng", string.Format("{0:F1} Pa", res.TotalFrictionLossPa), string.Format("Chiều dài tuyến ống L = {0:F1} m", inp.DuctLengthM) },
                        { "9. Độ dày tôn mạ kẽm (δ)", string.Format("{0:F2} mm", res.SheetThicknessMm), string.Format("TCVN 5687 cho cạnh max {0:F0} mm", Math.Max(res.RectWidthMm, res.RectHeightMm)) },
                        { "10. Diện tích tôn mạ kẽm bóc tách", string.Format("{0:F2} m²", res.SheetMetalAreaM2), "Diện tích xung quanh thân ống" },
                        { "11. TỔNG KHỐI LƯỢNG TÔN (Bao gồm bích)", string.Format("{0:F1} kg", res.SheetMetalWeightKg), "Đã cộng hệ số 1.20 bích ghép & phụ kiện" }
                    };

                    for (int r = 0; r < 11; r++)
                    {
                        table.Cells[r + 2, 0].TextString = data[r, 0];
                        table.Cells[r + 2, 1].TextString = data[r, 1];
                        table.Cells[r + 2, 2].TextString = data[r, 2];
                        table.Cells[r + 2, 0].TextHeight = 3.2;
                        table.Cells[r + 2, 1].TextHeight = 3.2;
                        table.Cells[r + 2, 2].TextHeight = 3.0;
                    }

                    btr.AppendEntity(table);
                    tr.AddNewlyCreatedDBObject(table, true);
                    tr.Commit();
                }

                ed.WriteMessage("\n[ĐHKK] Đã chèn Bảng Tính Kích Thước Ống Gió thành công vào CAD!");
            }
        }

        // --- XUẤT BẢNG TÍNH CÔNG SUẤT LẠNH VÀO CAD ---
        public static void DrawCoolingLoadTableInCad(Document doc, HvacCoolingCalcResult res, HvacCoolingCalcInput inp)
        {
            if (doc == null || res == null) return;
            Editor ed = doc.Editor;

            using (DocumentLock docLock = doc.LockDocument())
            {
                PromptPointOptions ppo = new PromptPointOptions("\n[ĐHKK] Chọn điểm đặt bảng tính phụ tải lạnh FCU / VRV trên CAD: ");
                PromptPointResult ppr = ed.GetPoint(ppo);
                if (ppr.Status != PromptStatus.OK) return;

                Point3d ucsPt = ppr.Value;
                Point3d wcsPt = ucsPt.TransformBy(ed.CurrentUserCoordinateSystem);

                Database db = doc.Database;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerHvacTable, 4);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    Table table = new Table();
                    table.TableStyle = db.Tablestyle;
                    table.Position = wcsPt;
                    table.Layer = LayerHvacTable;

                    int rows = 10;
                    int cols = 3;
                    table.SetSize(rows, cols);
                    table.SetRowHeight(12.0);
                    table.Columns[0].Width = 160.0;
                    table.Columns[1].Width = 120.0;
                    table.Columns[2].Width = 180.0;

                    // Header
                    table.Cells[0, 0].TextString = "BẢNG TÍNH CHỌN CÔNG SUẤT FCU & HỆ THỐNG VRV DAIKIN";
                    table.Cells[0, 0].TextHeight = 5.0;

                    // Subheaders
                    table.Cells[1, 0].TextString = "THÔNG SỐ PHÒNG / THIẾT KẾ";
                    table.Cells[1, 1].TextString = "GIÁ TRỊ TÍNH TOÁN";
                    table.Cells[1, 2].TextString = "MODEL ĐỀ XUẤT (DAIKIN VN)";

                    string[,] data = new string[,]
                    {
                        { "1. Loại không gian điều hòa", inp.SpaceType, "Hệ số suất lạnh theo tiêu chuẩn" },
                        { "2. Diện tích sàn phòng (F)", string.Format("{0:F1} m²", inp.RoomAreaM2), string.Format("Chiều cao trần H = {0:F1} m", inp.CeilingHeightM) },
                        { "3. Suất lạnh thiết kế (q)", string.Format("{0:F0} W/m²", inp.CoolingIndexWPerM2), "Tính theo khí hậu miền Nam/Bắc VN" },
                        { "4. Hệ số dự phòng an toàn", string.Format("+{0:F0}%", inp.SafetyMarginPercent), "Tính đến tổn thất nhiệt vỏ bao che" },
                        { "5. TỔNG PHỤ TẢI LẠNH YÊU CẦU", string.Format("{0:F2} kW", res.TotalLoadKw), string.Format("Tương đương {0:F0} BTU/h ({1:F1} RT)", res.TotalLoadBtu, res.TotalLoadRt) },
                        { "6. Thiết bị dàn lạnh FCU / Cassette", res.SuggestedFcuModel, "Dàn lạnh âm trần nối ống gió / Cassette" },
                        { "7. Cụm dàn nóng VRV tương thích", res.SuggestedVrvOutdoor, "Hệ Daikin VRV A/X Max hoặc SkyAir" },
                        { "8. Khối lượng gas nạp bổ sung dự kiến", string.Format("~{0:F1} kg R410A", res.TotalLoadKw * 0.18), "Dựa trên chiều dài tương đương ống gas" },
                        { "9. Tiêu chuẩn áp dụng", "TCVN 5687:2024", "ASHRAE Standard 62.1 & 90.1" }
                    };

                    for (int r = 0; r < 9; r++)
                    {
                        table.Cells[r + 2, 0].TextString = data[r, 0];
                        table.Cells[r + 2, 1].TextString = data[r, 1];
                        table.Cells[r + 2, 2].TextString = data[r, 2];
                        table.Cells[r + 2, 0].TextHeight = 3.2;
                        table.Cells[r + 2, 1].TextHeight = 3.2;
                        table.Cells[r + 2, 2].TextHeight = 3.0;
                    }

                    btr.AppendEntity(table);
                    tr.AddNewlyCreatedDBObject(table, true);
                    tr.Commit();
                }

                ed.WriteMessage("\n[ĐHKK] Đã chèn Bảng Tính Phụ Tải Lạnh thành công vào CAD!");
            }
        }
    }
}
