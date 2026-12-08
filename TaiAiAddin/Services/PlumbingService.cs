using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Gdi = System.Drawing;
using Gdi2D = System.Drawing.Drawing2D;
using GdiImg = System.Drawing.Imaging;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using TaiAiAddin.Models;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;
using Polyline = Autodesk.AutoCAD.DatabaseServices.Polyline;

namespace TaiAiAddin.Services
{
    public enum PlumbingSystemType
    {
        CW = 0, // Cấp nước lạnh PPR PN10
        HW = 1, // Cấp nước nóng PPR PN20
        WP = 2, // Thoát nước thải sinh hoạt uPVC
        SP = 3, // Thoát phân uPVC
        RW = 4, // Thoát nước mưa uPVC
        VP = 5  // Thông hơi uPVC
    }

    public enum PlumbingPipeMaterial
    {
        PPR = 0,     // Nhựa hàn nhiệt PPR (PN10/PN20 — cây 4.0m)
        uPVC = 1,    // Nhựa uPVC Tiền Phong (cây 4.0m)
        HDPE = 2,    // Nhựa HDPE Tiền Phong PN10/PN16 (cây 6.0m)
        GI = 3,      // Thép mạ kẽm GI BS1387/Sch40 (cây 6.0m)
        Inox304 = 4  // Ống Inox 304 / SS304 (cây 6.0m)
    }

    public enum PlumbingDrawMode
    {
        DoubleLineLod400 = 0, // Ống 2 nét Block Hybrid 2D+3D LOD 400 (chia cây 4m/6m)
        SingleLine = 1        // Ống đơn nét mặt bằng 1:100 (LWPOLYLINE + bo cung R=1.5D)
    }

    public class PlumbingPipeConfig
    {
        public PlumbingSystemType SystemType { get; set; }
        public PlumbingPipeMaterial Material { get; set; }
        public PlumbingDrawMode DrawMode { get; set; }
        public double DiameterMm { get; set; }
        public double ElevationMm { get; set; }
        public double SlopePercent { get; set; }
        public bool ReverseSlope { get; set; }
        public bool AutoLabel { get; set; }
        public double TextHeightMm { get; set; }

        public PlumbingPipeConfig()
        {
            SystemType = PlumbingSystemType.CW;
            Material = PlumbingPipeMaterial.PPR;
            DrawMode = PlumbingDrawMode.DoubleLineLod400;
            DiameterMm = 32.0;
            ElevationMm = 2800.0;
            SlopePercent = 0.0;
            ReverseSlope = false;
            AutoLabel = true;
            TextHeightMm = 100.0;
        }

        public PlumbingPipeConfig Clone()
        {
            return new PlumbingPipeConfig
            {
                SystemType = this.SystemType,
                Material = this.Material,
                DrawMode = this.DrawMode,
                DiameterMm = this.DiameterMm,
                ElevationMm = this.ElevationMm,
                SlopePercent = this.SlopePercent,
                ReverseSlope = this.ReverseSlope,
                AutoLabel = this.AutoLabel,
                TextHeightMm = this.TextHeightMm
            };
        }
    }

    public class PlumbingPipeXDataInfo
    {
        public PlumbingSystemType SystemType { get; set; }
        public string Material { get; set; }
        public double DiameterMm { get; set; }
        public double SlopePercent { get; set; }
        public double ElStartMm { get; set; }
        public double ElEndMm { get; set; }
        public PlumbingDrawMode DrawMode { get; set; }
        public double LengthMm { get; set; }
        public bool IsRiser { get; set; }
    }

    public class PlumbingLod400BlockSpec
    {
        public string BlockName { get; set; }
        public string SubFolder { get; set; }
        public string SubCategory { get; set; }
        public string Kind { get; set; }
        public double D1 { get; set; }
        public double D2 { get; set; }
        public double L { get; set; }
        public int NominalDn { get; set; }
        public string DefaultLayer { get; set; }
        public string Description { get; set; }
        public string Keywords { get; set; }

        public string GetFullDwgPath(string ctnRoot)
        {
            return Path.Combine(ctnRoot, SubFolder, BlockName + ".dwg");
        }
    }

    public class PlumbingBlockItem
    {
        public string Name { get; set; }
        public string FileName { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
    }

    public class PlumbingWaterSupplyInput
    {
        public string BuildingType { get; set; }    // Nhà ở / Căn hộ, Tòa nhà công cộng / Khách sạn
        public int CountWc { get; set; }            // Bàn cầu (WSFU=3.0)
        public int CountLavabo { get; set; }        // Chậu rửa mặt (WSFU=1.0)
        public int CountKitchenSink { get; set; }   // Chậu rửa bát (WSFU=2.0)
        public int CountShower { get; set; }        // Sen tắm (WSFU=2.0)
        public int CountUrinal { get; set; }        // Tiểu nam (WSFU=2.0)
        public int CountWashingMachine { get; set; }// Máy giặt (WSFU=2.0)
        public int ResidentCount { get; set; }      // Số người dùng nước (vd: 30 người)
        public double FloorCount { get; set; }      // Số tầng cao (vd: 5 tầng)
    }

    public class PlumbingWaterSupplyResult
    {
        public double TotalWsfu { get; set; }
        public double DesignFlowLs { get; set; }
        public double DesignFlowM3h { get; set; }
        public double DailyDemandM3 { get; set; }
        public string SuggestedPipeName { get; set; }
        public double PipeInternalDiaMm { get; set; }
        public double VelocityMs { get; set; }
        public double UndergroundTankM3 { get; set; }
        public double RoofTankM3 { get; set; }
        public double BoosterHeadM { get; set; }
        public double BoosterPowerKw { get; set; }
    }

    public class PlumbingDrainageInput
    {
        public int CountWc { get; set; }            // Bàn cầu (DFU=4.0)
        public int CountLavabo { get; set; }        // Lavabo (DFU=1.0)
        public int CountKitchenSink { get; set; }   // Chậu rửa bát (DFU=2.0)
        public int CountFloorDrain { get; set; }    // Thoát sàn (DFU=2.0)
        public int CountShower { get; set; }        // Sen tắm (DFU=2.0)
        public double DesignSlopePercent { get; set; } // Độ dốc % (1% - 2%)
        public int ResidentCount { get; set; }      // Số người tính bể tự hoại
    }

    public class PlumbingDrainageResult
    {
        public double TotalDfu { get; set; }
        public string SoilStackDia { get; set; }
        public string WasteStackDia { get; set; }
        public string HorizontalBranchDia { get; set; }
        public string MainVentDia { get; set; }
        public double RecommendedSlopePercent { get; set; }
        public double SepticTankVolumeM3 { get; set; }
        public string SepticTankDimensions { get; set; }
    }

    public class PlumbingService
    {
        public const string LayerWaterSupply = "MEP_CTN_CAP_NUOC";
        public const string LayerDrainage = "MEP_CTN_THOAT_NUOC";
        public const string LayerPlumbingEquipment = "MEP_CTN_THIET_BI";
        public const string LayerPlumbingTable = "MEP_CTN_BANG_TINH";

        public static string GetPrimaryLibraryPath()
        {
            string primary = @"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\Thư Viện\CTN";
            if (Directory.Exists(primary)) return primary;

            string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thư Viện\CTN");
            if (Directory.Exists(appData)) return appData;

            string localBundle = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"Thư Viện\CTN");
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
                if (ed != null) ed.WriteMessage(string.Format("\n[LỖI] Không thể mở thư mục thư viện CTN: {0}", ex.Message));
            }
        }

        public static List<PlumbingBlockItem> GetCatalog()
        {
            return new List<PlumbingBlockItem>
            {
                new PlumbingBlockItem { Name = "Bàn cầu kết hợp két nước", FileName = "Ban_Cau_Ket_Hop.dwg", Category = "Thiết Bị Vệ Sinh", Description = "Bàn cầu xả nhấn tiết kiệm nước 700x400" },
                new PlumbingBlockItem { Name = "Chậu rửa mặt Lavabo", FileName = "Chau_Rua_Lavabo.dwg", Category = "Thiết Bị Vệ Sinh", Description = "Lavabo đặt bàn / treo tường có xi-phông 550x450" },
                new PlumbingBlockItem { Name = "Chậu rửa bát đôi nhà bếp", FileName = "Chau_Rua_Bat_KitchenSink.dwg", Category = "Thiết Bị Vệ Sinh", Description = "Chậu bếp Inox 2 hộc kèm vòi cổ ngỗng 800x450" },
                new PlumbingBlockItem { Name = "Cây sen tắm đứng nóng lạnh", FileName = "Sen_Tam_Dung.dwg", Category = "Thiết Bị Vệ Sinh", Description = "Cây sen tắm đứng D200mm kèm củ sen điều chỉnh" },
                new PlumbingBlockItem { Name = "Bồn tiểu nam treo tường", FileName = "Tieu_Nam_Treo_Tuong.dwg", Category = "Thiết Bị Vệ Sinh", Description = "Tiểu nam cảm ứng xả tự động 350x300" },
                new PlumbingBlockItem { Name = "Phễu thu sàn ngăn mùi (FD)", FileName = "Pheu_Thu_San_FloorDrain.dwg", Category = "Thoát Nước", Description = "Thoát sàn Inox 304 bẫy nước chống hôi D60/D90" },
                new PlumbingBlockItem { Name = "Hố ga bê tông thu nước thải", FileName = "Ho_Ga_Thu_Nuoc_Thai.dwg", Category = "Thoát Nước", Description = "Hố ga lắng cặn đáy sâu 600x600x800" },
                new PlumbingBlockItem { Name = "Cụm đồng hồ đo nước D15", FileName = "Dong_Ho_Do_Nuoc_D15.dwg", Category = "Cấp Nước", Description = "Cụm đồng hồ ren D15 kèm van khóa 2 đầu" },
                new PlumbingBlockItem { Name = "Cụm bơm cấp nước Booster biến tần", FileName = "Cum_Bom_Cap_Nuoc_Booster.dwg", Category = "Cấp Nước", Description = "Cụm 2 bơm biến tần điều áp bình tích áp 100L" },
                new PlumbingBlockItem { Name = "Van cổng ren khóa đường ống nước", FileName = "Van_Cong_Khoa_Nuoc.dwg", Category = "Cấp Nước", Description = "Gate Valve đồng ren DN25 - DN50" },
                new PlumbingBlockItem { Name = "Van một chiều chống chảy ngược", FileName = "Van_Mot_Chieu_CheckValve.dwg", Category = "Cấp Nước", Description = "Check Valve lá lật / lò xo đường ống cấp" },
                new PlumbingBlockItem { Name = "Bể tự hoại 3 ngăn xử lý nước thải", FileName = "Be_Tu_Hoai_SepticTank.dwg", Category = "Thoát Nước", Description = "Bể tự hoại 3 ngăn (Chứa - Lắng - Lọc) composite" }
            };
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

            string libraryDir = GetPrimaryLibraryPath();
            string filePath = Path.Combine(libraryDir, dwgFileName);
            if (!File.Exists(filePath))
            {
                // Kiểm tra trong kho 473 Block CTN Hybrid 2D+3D LOD 400 (tự sinh tức thì nếu chưa có trên đĩa)
                PlumbingLod400BlockSpec lodSpec = FindLod400SpecByName(blockName);
                if (lodSpec != null)
                {
                    filePath = EnsureSingleLod400SpecDwg(lodSpec);
                }
                else
                {
                    string[] foundInSub = Directory.Exists(libraryDir)
                        ? Directory.GetFiles(libraryDir, Path.GetFileName(dwgFileName), SearchOption.AllDirectories)
                        : new string[0];
                    if (foundInSub.Length > 0)
                    {
                        filePath = foundInSub[0];
                    }
                    else
                    {
                        string altDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                            @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thư Viện\CTN");
                        string altPath = Path.Combine(altDir, dwgFileName);
                        if (File.Exists(altPath)) filePath = altPath;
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
                        sourceDb.CloseInput(true);

                        ObjectId existingSrcBtr = ObjectId.Null;
                        using (Transaction trSrc = sourceDb.TransactionManager.StartTransaction())
                        {
                            BlockTable btSrc = (BlockTable)trSrc.GetObject(sourceDb.BlockTableId, OpenMode.ForRead);
                            if (btSrc.Has(blockName)) existingSrcBtr = btSrc[blockName];
                            trSrc.Commit();
                        }

                        if (!existingSrcBtr.IsNull)
                        {
                            ObjectIdCollection ids = new ObjectIdCollection();
                            ids.Add(existingSrcBtr);
                            IdMapping idMap = new IdMapping();
                            sourceDb.WblockCloneObjects(ids, targetDb.BlockTableId, idMap, DuplicateRecordCloning.Ignore, false);
                            using (Transaction trDest = targetDb.TransactionManager.StartTransaction())
                            {
                                BlockTable btDest = (BlockTable)trDest.GetObject(targetDb.BlockTableId, OpenMode.ForRead);
                                ObjectId resId = btDest.Has(blockName) ? btDest[blockName] : ObjectId.Null;
                                trDest.Commit();
                                return resId;
                            }
                        }

                        return targetDb.Insert(blockName, sourceDb, true);
                    }
                }
                catch (Exception ex)
                {
                    Editor edErr = Application.DocumentManager.MdiActiveDocument != null ? Application.DocumentManager.MdiActiveDocument.Editor : null;
                    if (edErr != null) edErr.WriteMessage(string.Format("\n[CTN LỖI NẠP BLOCK] {0}: {1}", filePath, ex.Message));
                }
            }

            Editor edMiss = Application.DocumentManager.MdiActiveDocument != null ? Application.DocumentManager.MdiActiveDocument.Editor : null;
            if (edMiss != null) edMiss.WriteMessage(string.Format("\n[CTN THIẾU THƯ VIỆN] Không tìm thấy file Block DWG tại: {0}", filePath));
            return ObjectId.Null;
        }

        public static void InsertSingleBlockWithPrompt(Document doc, string blockName, string dwgFileName)
        {
            if (doc == null) return;
            Editor ed = doc.Editor;

            PromptPointOptions ppo = new PromptPointOptions(string.Format("\n[CTN] Chọn vị trí đặt thiết bị {0}: ", blockName));
            PromptPointResult ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) return;

            Point3d ucsPt = ppr.Value;
            Point3d wcsPt = ucsPt.TransformBy(ed.CurrentUserCoordinateSystem);

            using (DocumentLock docLock = doc.LockDocument())
            {
                Database db = doc.Database;
                ObjectId blockId = EnsureBlockImported(db, blockName, dwgFileName);
                if (blockId.IsNull)
                {
                    ed.WriteMessage("\n[LỖI] Không thể nạp block " + blockName);
                    return;
                }

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerPlumbingEquipment, 5);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    BlockReference bref = new BlockReference(wcsPt, blockId);
                    bref.Layer = LayerPlumbingEquipment;
                    bref.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);

                    btr.AppendEntity(bref);
                    tr.AddNewlyCreatedDBObject(bref, true);
                    tr.Commit();
                }
            }

            ed.WriteMessage(string.Format("\n[CTN] Đã chèn {0} vào tọa độ ({1:F0}, {2:F0}).", blockName, wcsPt.X, wcsPt.Y));
        }

        // --- TÍNH TOÁN LƯU LƯỢNG NƯỚC CẤP THEO WSFU (TCVN 4513 / HUNTER) ---
        public static PlumbingWaterSupplyResult CalculateWaterSupply(PlumbingWaterSupplyInput input)
        {
            if (input == null) throw new ArgumentNullException("input");

            // Tính tổng WSFU theo đương lượng
            double wsfuWc = input.CountWc * 3.0;
            double wsfuLav = input.CountLavabo * 1.0;
            double wsfuSink = input.CountKitchenSink * 2.0;
            double wsfuShower = input.CountShower * 2.0;
            double wsfuUrinal = input.CountUrinal * 2.0;
            double wsfuWm = input.CountWashingMachine * 2.0;

            double totalWsfu = wsfuWc + wsfuLav + wsfuSink + wsfuShower + wsfuUrinal + wsfuWm;
            if (totalWsfu < 1.0) totalWsfu = 1.0;

            // Tính lưu lượng Q theo đường cong Hunter / TCVN 4513
            // q = 0.2 * alpha * sqrt(N) với alpha = 2.0 cho nhà ở / khách sạn
            double alpha = 2.0;
            if (input.BuildingType != null && input.BuildingType.Contains("công cộng")) alpha = 2.5;

            double flowLs = 0.2 * alpha * Math.Sqrt(totalWsfu);
            if (flowLs < 0.2) flowLs = 0.2;
            double flowM3h = flowLs * 3.6;

            // Nhu cầu nước ngày đêm Q_ngay: 200 lít/người/ngày
            int residents = input.ResidentCount > 0 ? input.ResidentCount : 15;
            double qDayM3 = (residents * 200.0) / 1000.0;

            // Dung tích bể ngầm (70% Q_ngay + dự phòng chữa cháy nhỏ) và bể mái (30% Q_ngay)
            double tankUndergroundM3 = Math.Max(2.0, Math.Ceiling(qDayM3 * 0.75));
            double tankRoofM3 = Math.Max(1.0, Math.Ceiling(qDayM3 * 0.35));

            // Chọn cỡ ống cấp PPR theo vận tốc v <= 1.8 m/s
            string pipeName = "DN25 (PPR D25x3.5)";
            double internalDia = 18.0;

            if (flowLs <= 0.35) { pipeName = "DN20 (PPR D20x2.8)"; internalDia = 14.4; }
            else if (flowLs <= 0.70) { pipeName = "DN25 (PPR D25x3.5)"; internalDia = 18.0; }
            else if (flowLs <= 1.30) { pipeName = "DN32 (PPR D32x4.4)"; internalDia = 23.2; }
            else if (flowLs <= 2.20) { pipeName = "DN40 (PPR D40x5.5)"; internalDia = 29.0; }
            else if (flowLs <= 3.80) { pipeName = "DN50 (PPR D50x6.9)"; internalDia = 36.2; }
            else if (flowLs <= 6.50) { pipeName = "DN65 (PPR D63x8.6)"; internalDia = 45.8; }
            else { pipeName = "DN80 (PPR D75x10.3)"; internalDia = 54.4; }

            double dM = internalDia / 1000.0;
            double areaPipe = Math.PI * Math.Pow(dM / 2.0, 2);
            double velocity = (flowLs / 1000.0) / areaPipe;

            // Tính cột áp bơm cấp Booster: H = Hhh + Hms + Hcb + Htd
            double floors = input.FloorCount > 0 ? input.FloorCount : 5.0;
            double hhh = floors * 3.3; // Chiều cao hình học
            double hLoss = 0.08 * (floors * 15.0); // Tổn thất ma sát dọc ống
            double hResidual = 12.0; // Áp lực tự do đầu ra 1.2 bar
            double boosterHead = hhh + hLoss + hResidual;

            // Công suất bơm P = (rho * g * Q * H) / (1000 * eta) * 1.2
            double boosterKw = (1000.0 * 9.81 * (flowLs / 1000.0) * boosterHead) / (1000.0 * 0.65) * 1.2;

            return new PlumbingWaterSupplyResult
            {
                TotalWsfu = totalWsfu,
                DesignFlowLs = flowLs,
                DesignFlowM3h = flowM3h,
                DailyDemandM3 = qDayM3,
                SuggestedPipeName = pipeName,
                PipeInternalDiaMm = internalDia,
                VelocityMs = velocity,
                UndergroundTankM3 = tankUndergroundM3,
                RoofTankM3 = tankRoofM3,
                BoosterHeadM = boosterHead,
                BoosterPowerKw = boosterKw
            };
        }

        // --- TÍNH TOÁN & CHỌN CỠ ỐNG THOÁT NƯỚC THEO DFU (TCVN 4474 / UPC) ---
        public static PlumbingDrainageResult CalculateDrainage(PlumbingDrainageInput input)
        {
            if (input == null) throw new ArgumentNullException("input");

            // Tính tổng DFU theo tải thoát nước
            double dfuWc = input.CountWc * 4.0;
            double dfuLav = input.CountLavabo * 1.0;
            double dfuSink = input.CountKitchenSink * 2.0;
            double dfuFd = input.CountFloorDrain * 2.0;
            double dfuShower = input.CountShower * 2.0;

            double totalDfu = dfuWc + dfuLav + dfuSink + dfuFd + dfuShower;
            if (totalDfu < 1.0) totalDfu = 1.0;

            // Chọn trục thoát phân (Soil Stack)
            string soilStack = "DN100 (uPVC D114x3.2)";
            if (dfuWc > 24.0 || totalDfu > 60.0)
            {
                soilStack = "DN150 (uPVC D168x4.5)";
            }

            // Chọn trục thoát nước thải sinh hoạt (Waste Stack)
            string wasteStack = "DN90 (uPVC D90x3.0)";
            if (totalDfu - dfuWc > 30.0)
            {
                wasteStack = "DN100 (uPVC D114x3.2)";
            }

            // Chọn ống nhánh thu gom (Horizontal Branch)
            string branch = "DN90 (uPVC D90x3.0)";
            if (totalDfu <= 6.0) branch = "DN60 (uPVC D60x2.0)";
            else if (totalDfu > 25.0) branch = "DN100 (uPVC D114x3.2)";

            // Ống thông hơi (Vent Pipe)
            string vent = "DN60 (uPVC D60x2.0) trục chính";
            if (totalDfu > 50.0) vent = "DN75 (uPVC D75x2.5) trục chính";

            // Độ dốc thiết kế
            double slope = input.DesignSlopePercent > 0.5 ? input.DesignSlopePercent : 2.0;

            // Bể tự hoại 3 ngăn (Chứa - Lắng - Lọc)
            int residents = input.ResidentCount > 0 ? input.ResidentCount : 15;
            double septicM3 = Math.Max(2.5, Math.Ceiling(residents * 0.08 * 3.0)); // Chu kỳ lưu 3 ngày
            string septicDim = string.Format("Dài {0:F1}m x Rộng {1:F1}m x Sâu {2:F1}m",
                Math.Sqrt(septicM3 / 1.5) * 1.5, Math.Sqrt(septicM3 / 1.5), 1.5);

            return new PlumbingDrainageResult
            {
                TotalDfu = totalDfu,
                SoilStackDia = soilStack,
                WasteStackDia = wasteStack,
                HorizontalBranchDia = branch,
                MainVentDia = vent,
                RecommendedSlopePercent = slope,
                SepticTankVolumeM3 = septicM3,
                SepticTankDimensions = septicDim
            };
        }

        // --- XUẤT BẢNG TÍNH LƯU LƯỢNG NƯỚC CẤP VÀO CAD ---
        public static void DrawWaterSupplyTableInCad(Document doc, PlumbingWaterSupplyResult res, PlumbingWaterSupplyInput inp)
        {
            if (doc == null || res == null) return;
            Editor ed = doc.Editor;

            PromptPointOptions ppo = new PromptPointOptions("\n[CTN] Chọn điểm đặt bảng tính toán nước cấp trên CAD: ");
            PromptPointResult ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) return;

            Point3d ucsPt = ppr.Value;
            Point3d wcsPt = ucsPt.TransformBy(ed.CurrentUserCoordinateSystem);

            using (DocumentLock docLock = doc.LockDocument())
            {
                Database db = doc.Database;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerPlumbingTable, 5);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    Table table = new Table();
                    table.TableStyle = db.Tablestyle;
                    table.Position = wcsPt;
                    table.Layer = LayerPlumbingTable;

                    int rows = 12;
                    int cols = 3;
                    table.SetSize(rows, cols);
                    table.SetRowHeight(12.0);
                    table.Columns[0].Width = 160.0;
                    table.Columns[1].Width = 110.0;
                    table.Columns[2].Width = 180.0;

                    // Header
                    table.Cells[0, 0].TextString = "BẢNG TÍNH TOÁN LƯU LƯỢNG NƯỚC CẤP & BỂ CHỨA (TCVN 4513 / HUNTER)";
                    table.Cells[0, 0].TextHeight = 5.0;

                    // Subheaders
                    table.Cells[1, 0].TextString = "THÔNG SỐ THIẾT KẾ";
                    table.Cells[1, 1].TextString = "GIÁ TRỊ TÍNH";
                    table.Cells[1, 2].TextString = "QUY CHUẨN KỸ THUẬT ÁP DỤNG";

                    string[,] data = new string[,]
                    {
                        { "1. Tổng đương lượng thiết bị (WSFU)", string.Format("{0:F1} Đương lượng", res.TotalWsfu), "Quy đổi theo TCVN 4513 / IPC" },
                        { "2. Lưu lượng nước tính toán (q_c)", string.Format("{0:F2} l/s", res.DesignFlowLs), "Công thức q = 0.2 x α x √N" },
                        { "3. TỔNG LƯU LƯỢNG GIỜ CAO ĐIỂM (Q)", string.Format("{0:F2} m³/h", res.DesignFlowM3h), "Lưu lượng chọn bơm cấp nước sinh hoạt" },
                        { "4. Nhu cầu dùng nước ngày đêm", string.Format("{0:F1} m³/ngày", res.DailyDemandM3), "Định mức 200 lít/người/ngày" },
                        { "5. CỠ ỐNG CẤP TRỤC CHÍNH ĐỀ XUẤT", res.SuggestedPipeName, string.Format("Vận tốc v = {0:F2} m/s <= 2.0 m/s (Chuẩn)", res.VelocityMs) },
                        { "6. Dung tích bể nước ngầm tối thiểu", string.Format("{0:F1} m³", res.UndergroundTankM3), "Dự trữ 75% lượng nước ngày đêm" },
                        { "7. Dung tích bể nước mái (Téc nước)", string.Format("{0:F1} m³", res.RoofTankM3), "Dự trữ 35% lượng nước ngày đêm" },
                        { "8. Cột áp cụm bơm cấp Booster", string.Format("{0:F1} m ({1:F1} bar)", res.BoosterHeadM, res.BoosterHeadM / 10.0), "Bao gồm chiều cao hình học & áp lực tự do" },
                        { "9. CÔNG SUẤT CỤM BƠM BOOSTER", string.Format("{0:F1} kW", res.BoosterPowerKw), "Cụm 02 bơm luân phiên biến tần Inverter" },
                        { "10. Đồng hồ đo lưu lượng tổng", "Đồng hồ DN25/DN32 cấp B", "Kiểm định đo lường cấp nước sạch" },
                        { "11. Vật liệu đường ống cấp nước", "Ống PPR chịu nhiệt PN10/PN16", "Hàn nhiệt tiêu chuẩn DIN 8077/8078" }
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
            }

            ed.WriteMessage("\n[CTN] Đã chèn Bảng Tính Nước Cấp thành công vào CAD!");
        }

        // --- XUẤT BẢNG TÍNH THOÁT NƯỚC & BỂ TỰ HOẠI VÀO CAD ---
        public static void DrawDrainageTableInCad(Document doc, PlumbingDrainageResult res, PlumbingDrainageInput inp)
        {
            if (doc == null || res == null) return;
            Editor ed = doc.Editor;

            PromptPointOptions ppo = new PromptPointOptions("\n[CTN] Chọn điểm đặt bảng tính toán thoát nước trên CAD: ");
            PromptPointResult ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) return;

            Point3d ucsPt = ppr.Value;
            Point3d wcsPt = ucsPt.TransformBy(ed.CurrentUserCoordinateSystem);

            using (DocumentLock docLock = doc.LockDocument())
            {
                Database db = doc.Database;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerPlumbingTable, 5);

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    Table table = new Table();
                    table.TableStyle = db.Tablestyle;
                    table.Position = wcsPt;
                    table.Layer = LayerPlumbingTable;

                    int rows = 10;
                    int cols = 3;
                    table.SetSize(rows, cols);
                    table.SetRowHeight(12.0);
                    table.Columns[0].Width = 160.0;
                    table.Columns[1].Width = 110.0;
                    table.Columns[2].Width = 180.0;

                    // Header
                    table.Cells[0, 0].TextString = "BẢNG CHỌN CỠ ỐNG THOÁT NƯỚC & BỂ TỰ HOẠI (TCVN 4474 / UPC)";
                    table.Cells[0, 0].TextHeight = 5.0;

                    // Subheaders
                    table.Cells[1, 0].TextString = "HỆ THỐNG THOÁT NƯỚC";
                    table.Cells[1, 1].TextString = "QUY CÁCH / CỠ ỐNG";
                    table.Cells[1, 2].TextString = "TIÊU CHUẨN THI CÔNG & VẬN HÀNH";

                    string[,] data = new string[,]
                    {
                        { "1. Tổng đương lượng thoát nước (DFU)", string.Format("{0:F1} DFU", res.TotalDfu), "Bảng tra DFU chuẩn TCVN 4474" },
                        { "2. Ống trục đứng thoát phân (Soil Stack)", res.SoilStackDia, "Đảm bảo độ dốc và không gây tắc nghẽn" },
                        { "3. Ống trục thoát nước thải sinh hoạt", res.WasteStackDia, "Thu gom lavabo, thoát sàn, chậu bếp" },
                        { "4. Ống nhánh ngang thu gom vệ sinh", res.HorizontalBranchDia, string.Format("Độ dốc thi công khuyến nghị i = {0:F1}%", res.RecommendedSlopePercent) },
                        { "5. Trục thông hơi đứng thoát khí (Vent)", res.MainVentDia, "Đưa lên mái qua phễu chụp chống ngập" },
                        { "6. THỂ TÍCH BỂ TỰ HOẠI 3 NGĂN (V)", string.Format("{0:F1} m³", res.SepticTankVolumeM3), "Chu kỳ phân hủy 3 ngày (Chứa - Lắng - Lọc)" },
                        { "7. Kích thước bể tự hoại kiến tạo", res.SepticTankDimensions, "Xây gạch đặc hoặc composite đúc sẵn" },
                        { "8. Phụ kiện ngăn mùi (Trap / P-Trap)", "Xi-phông bẫy nước h >= 50mm", "Chống xộc mùi hôi ngược vào phòng" },
                        { "9. Vật liệu đường ống thoát nước", "uPVC Class 1/2 dán keo", "Tiêu chuẩn BS 3505 / TCVN 8491" }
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
            }

            ed.WriteMessage("\n[CTN] Đã chèn Bảng Chọn Cỡ Ống Thoát Nước thành công vào CAD!");
        }

        // =========================================================================================
        // KHO 473 BLOCK CTN HYBRID 2D + 3D BIM FABRICATION LOD 400 (uPVC TIỀN PHONG / PPR / VAN)
        // =========================================================================================
        public const string Layer3DLod400 = "NTT_3D_LOD300";
        private static List<PlumbingLod400BlockSpec> _cachedLod400Catalog = null;
        private static Dictionary<string, PlumbingLod400BlockSpec> _cachedLod400Map = null;

        public static List<PlumbingLod400BlockSpec> GetLod400Catalog()
        {
            if (_cachedLod400Catalog != null) return _cachedLod400Catalog;

            List<PlumbingLod400BlockSpec> list = new List<PlumbingLod400BlockSpec>(480);

            // -------------------------------------------------------------------------------------
            // NHÓM 01: 01_uPVC_TienPhong (212 Block LOD 400 - TCVN 8491 / ISO 1452 & Hệ Inch BS)
            // -------------------------------------------------------------------------------------
            string fUpvc = "01_uPVC_TienPhong";
            string cUpvc = "Ống & PK uPVC Tiền Phong";
            int[] upvc15 = new int[] { 21, 27, 34, 42, 48, 60, 75, 90, 110, 114, 125, 140, 160, 168, 200 };

            for (int i = 0; i < upvc15.Length; i++)
            {
                int d = upvc15[i];
                AddLodSpec(list, string.Format("NTT-3D-UPVC-PIPE-D{0}", d), fUpvc, cUpvc, "UPVC_PIPE", d, d, 1000, d, LayerDrainage,
                    string.Format("Ống nhựa uPVC Tiền Phong nong 1 đầu Ø{0} L=1000 (LOD 400)", d), "ong nhua pvc upvc tien phong nong dau thoat nuoc");
                AddLodSpec(list, string.Format("NTT-3D-UPVC-ELBOW90-D{0}", d), fUpvc, cUpvc, "UPVC_ELBOW90", d, d, 0, d, LayerDrainage,
                    string.Format("Cút (Co) 90° uPVC Tiền Phong Ø{0} (LOD 400)", d), "cut co 90 pvc upvc tien phong goc vuong");
                AddLodSpec(list, string.Format("NTT-3D-UPVC-ELBOW45-D{0}", d), fUpvc, cUpvc, "UPVC_ELBOW45", d, d, 0, d, LayerDrainage,
                    string.Format("Chếch (Lơi) 45° uPVC Tiền Phong Ø{0} (LOD 400)", d), "chech loi co 45 pvc upvc tien phong");
                AddLodSpec(list, string.Format("NTT-3D-UPVC-TEE-D{0}", d), fUpvc, cUpvc, "UPVC_TEE", d, d, 0, d, LayerDrainage,
                    string.Format("Tê đều 90° uPVC Tiền Phong Ø{0} (LOD 400)", d), "te deu nga ba 90 pvc upvc tien phong");
                AddLodSpec(list, string.Format("NTT-3D-UPVC-WYE45-D{0}", d), fUpvc, cUpvc, "UPVC_WYE45", d, d, 0, d, LayerDrainage,
                    string.Format("Chữ Y (Tê nghiêng 45°) thoát nước uPVC Tiền Phong Ø{0} (LOD 400)", d), "chu y te 45 y deu thoat nuoc pvc upvc tien phong");
                AddLodSpec(list, string.Format("NTT-3D-UPVC-COUPLING-D{0}", d), fUpvc, cUpvc, "UPVC_COUPLING", d, d, 0, d, LayerDrainage,
                    string.Format("Măng sông nối thẳng uPVC Tiền Phong Ø{0} (LOD 400)", d), "mang song noi thang pvc upvc tien phong");
                AddLodSpec(list, string.Format("NTT-3D-UPVC-ENDCAP-D{0}", d), fUpvc, cUpvc, "UPVC_ENDCAP", d, d, 0, d, LayerDrainage,
                    string.Format("Nắp bịt đầu ống uPVC Tiền Phong Ø{0} (LOD 400)", d), "nap bit dau bit pvc upvc tien phong");
            }

            int[] cleanout12 = new int[] { 42, 48, 60, 75, 90, 110, 114, 125, 140, 160, 168, 200 };
            for (int i = 0; i < cleanout12.Length; i++)
            {
                int d = cleanout12[i];
                AddLodSpec(list, string.Format("NTT-3D-UPVC-CLEANOUT-D{0}", d), fUpvc, cUpvc, "UPVC_CLEANOUT", d, d, 0, d, LayerDrainage,
                    string.Format("Thông tắc (Cleanout) nắp vặn có gioăng O-ring uPVC Ø{0} (LOD 400)", d), "thong tac nap kiem tra cleanout co pvc upvc tien phong");
            }

            int[] ptrap7 = new int[] { 42, 48, 60, 75, 90, 110, 114 };
            for (int i = 0; i < ptrap7.Length; i++)
            {
                int d = ptrap7[i];
                AddLodSpec(list, string.Format("NTT-3D-UPVC-PTRAP-D{0}", d), fUpvc, cUpvc, "UPVC_PTRAP", d, d, 0, d, LayerDrainage,
                    string.Format("Xi-phông P-Trap ngăn mùi có rắc co & nút xả đáy uPVC Ø{0} (LOD 400)", d), "xi phong con tho bay nuoc ptrap ngan mui pvc upvc");
            }

            int[,] upvcRed22 = new int[,]
            {
                {27,21},{34,21},{34,27},{42,27},{42,34},{48,34},{48,42},{60,34},{60,42},{60,48},
                {75,60},{90,60},{90,75},{110,60},{110,75},{110,90},{114,60},{114,90},
                {140,110},{160,110},{168,114},{200,160}
            };
            for (int i = 0; i < upvcRed22.GetLength(0); i++)
            {
                int d1 = upvcRed22[i, 0];
                int d2 = upvcRed22[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-UPVC-RED-CON-D{0}x{1}", d1, d2), fUpvc, cUpvc, "UPVC_RED_CON", d1, d2, 0, d1, LayerDrainage,
                    string.Format("Côn thu đồng tâm uPVC Tiền Phong Ø{0}/Ø{1} (LOD 400)", d1, d2), "con thu giam dong tam noi giam pvc upvc tien phong");
                AddLodSpec(list, string.Format("NTT-3D-UPVC-RED-ECC-D{0}x{1}", d1, d2), fUpvc, cUpvc, "UPVC_RED_ECC", d1, d2, 0, d1, LayerDrainage,
                    string.Format("Côn thu lệch tâm thoát nước uPVC Tiền Phong Ø{0}/Ø{1} (LOD 400)", d1, d2), "con thu lech tam bau giam lech pvc upvc tien phong");
                AddLodSpec(list, string.Format("NTT-3D-UPVC-RED-TEE-D{0}x{1}", d1, d2), fUpvc, cUpvc, "UPVC_RED_TEE", d1, d2, 0, d1, LayerDrainage,
                    string.Format("Tê thu (Tê giảm) 90° uPVC Tiền Phong Ø{0}/Ø{1} (LOD 400)", d1, d2), "te thu te giam 90 pvc upvc tien phong");
                AddLodSpec(list, string.Format("NTT-3D-UPVC-RED-WYE45-D{0}x{1}", d1, d2), fUpvc, cUpvc, "UPVC_RED_WYE45", d1, d2, 0, d1, LayerDrainage,
                    string.Format("Chữ Y thu (Tê 45° giảm) uPVC Tiền Phong Ø{0}/Ø{1} (LOD 400)", d1, d2), "chu y thu y giam te 45 thu pvc upvc tien phong");
            }

            // -------------------------------------------------------------------------------------
            // NHÓM 02: 02_PPR_TienPhong (116 Block LOD 400 - DIN 8077 / 8078 PN10 & PN20)
            // -------------------------------------------------------------------------------------
            string fPpr = "02_PPR_TienPhong";
            string cPpr = "Ống & PK PPR Tiền Phong";
            int[] ppr9 = new int[] { 20, 25, 32, 40, 50, 63, 75, 90, 110 };

            for (int i = 0; i < ppr9.Length; i++)
            {
                int d = ppr9[i];
                AddLodSpec(list, string.Format("NTT-3D-PPR-PIPE-PN10-D{0}", d), fPpr, cPpr, "PPR_PIPE_PN10", d, d, 1000, d, LayerWaterSupply,
                    string.Format("Ống PPR Tiền Phong cấp lạnh PN10 (SDR11 chỉ xanh) Ø{0} L=1000 (LOD 400)", d), "ong ppr lanh pn10 chi xanh cap nuoc tien phong");
                AddLodSpec(list, string.Format("NTT-3D-PPR-PIPE-PN20-D{0}", d), fPpr, cPpr, "PPR_PIPE_PN20", d, d, 1000, d, LayerWaterSupply,
                    string.Format("Ống PPR Tiền Phong cấp nóng PN20 (SDR6 chỉ đỏ) Ø{0} L=1000 (LOD 400)", d), "ong ppr nong pn20 chi do chiu nhiet tien phong");
                AddLodSpec(list, string.Format("NTT-3D-PPR-ELBOW90-D{0}", d), fPpr, cPpr, "PPR_ELBOW90", d, d, 0, d, LayerWaterSupply,
                    string.Format("Cút hàn nhiệt 90° PPR Tiền Phong 4 gân đúc Ø{0} (LOD 400)", d), "cut co 90 han nhiet ppr tien phong");
                AddLodSpec(list, string.Format("NTT-3D-PPR-ELBOW45-D{0}", d), fPpr, cPpr, "PPR_ELBOW45", d, d, 0, d, LayerWaterSupply,
                    string.Format("Chếch hàn nhiệt 45° PPR Tiền Phong 4 gân đúc Ø{0} (LOD 400)", d), "chech loi 45 han nhiet ppr tien phong");
                AddLodSpec(list, string.Format("NTT-3D-PPR-TEE-D{0}", d), fPpr, cPpr, "PPR_TEE", d, d, 0, d, LayerWaterSupply,
                    string.Format("Tê đều hàn nhiệt 90° PPR Tiền Phong Ø{0} (LOD 400)", d), "te deu han nhiet ppr tien phong");
                AddLodSpec(list, string.Format("NTT-3D-PPR-COUPLING-D{0}", d), fPpr, cPpr, "PPR_COUPLING", d, d, 0, d, LayerWaterSupply,
                    string.Format("Măng sông hàn thẳng PPR Tiền Phong Ø{0} (LOD 400)", d), "mang song han thang noi ppr tien phong");
                AddLodSpec(list, string.Format("NTT-3D-PPR-UNION-D{0}", d), fPpr, cPpr, "PPR_UNION", d, d, 0, d, LayerWaterSupply,
                    string.Format("Rắc co nhựa PPR Tiền Phong đai ốc 8 cạnh + đệm EPDM Ø{0} (LOD 400)", d), "rac co union thao lap ppr tien phong");
            }

            int[] pprCross4 = new int[] { 20, 25, 32, 40 };
            for (int i = 0; i < pprCross4.Length; i++)
            {
                int d = pprCross4[i];
                AddLodSpec(list, string.Format("NTT-3D-PPR-CROSSOVER-D{0}", d), fPpr, cPpr, "PPR_CROSSOVER", d, d, 0, d, LayerWaterSupply,
                    string.Format("Ống vòng tránh cầu Ω PPR Tiền Phong Ø{0} âm tường (LOD 400)", d), "ong vong tranh cau vuot cheo omega ppr");
            }

            int[,] pprBrass7 = new int[,] { {20,15},{25,15},{25,20},{32,25},{40,32},{50,40},{63,50} };
            string[] brassInch7 = new string[] { "1/2\"", "1/2\"", "3/4\"", "1\"", "1.1/4\"", "1.1/2\"", "2\"" };
            for (int i = 0; i < pprBrass7.GetLength(0); i++)
            {
                int dp = pprBrass7[i, 0];
                int dn = pprBrass7[i, 1];
                string inch = brassInch7[i];
                AddLodSpec(list, string.Format("NTT-3D-PPR-ELBOW90-FT-D{0}xDN{1}", dp, dn), fPpr, cPpr, "PPR_ELBOW90_FT", dp, dn, 0, dn, LayerWaterSupply,
                    string.Format("Cút ren trong đồng PPR đế tai bắt vít Ø{0}x{1} (DN{2} - LOD 400)", dp, inch, dn), "cut ren trong dong tai bat vit ppr dau voi sen lavabo");
                AddLodSpec(list, string.Format("NTT-3D-PPR-SOCKET-FT-D{0}xDN{1}", dp, dn), fPpr, cPpr, "PPR_SOCKET_FT", dp, dn, 0, dn, LayerWaterSupply,
                    string.Format("Măng sông ren trong đồng PPR đai inox Ø{0}x{1} (DN{2} - LOD 400)", dp, inch, dn), "mang song noi thang ren trong dong ppr");
                AddLodSpec(list, string.Format("NTT-3D-PPR-SOCKET-MT-D{0}xDN{1}", dp, dn), fPpr, cPpr, "PPR_SOCKET_MT", dp, dn, 0, dn, LayerWaterSupply,
                    string.Format("Măng sông ren ngoài đồng côn BSPT lục giác Ø{0}x{1} (DN{2} - LOD 400)", dp, inch, dn), "mang song noi thang ren ngoai dong luc giac ppr");
            }

            int[,] pprRed14 = new int[,]
            {
                {25,20},{32,20},{32,25},{40,25},{40,32},{50,32},{50,40},
                {63,40},{63,50},{75,50},{75,63},{90,63},{90,75},{110,90}
            };
            for (int i = 0; i < pprRed14.GetLength(0); i++)
            {
                int d1 = pprRed14[i, 0];
                int d2 = pprRed14[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-PPR-RED-D{0}x{1}", d1, d2), fPpr, cPpr, "PPR_RED", d1, d2, 0, d1, LayerWaterSupply,
                    string.Format("Côn thu hàn lồng PPR Tiền Phong Ø{0}/Ø{1} (LOD 400)", d1, d2), "con thu giam han long ppr tien phong");
                AddLodSpec(list, string.Format("NTT-3D-PPR-RED-TEE-D{0}x{1}", d1, d2), fPpr, cPpr, "PPR_RED_TEE", d1, d2, 0, d1, LayerWaterSupply,
                    string.Format("Tê thu hàn nhiệt PPR Tiền Phong Ø{0}/Ø{1} (LOD 400)", d1, d2), "te thu te giam han nhiet ppr tien phong");
            }

            // -------------------------------------------------------------------------------------
            // NHÓM 03: 03_Van_NoiMem_PhuKienTram (145 Block LOD 400 - Ren BSPT & Bích JIS/BS10K)
            // -------------------------------------------------------------------------------------
            string fVal = "03_Van_NoiMem_PhuKienTram";
            string cVal = "Van, Nối mềm & PK Trạm";
            int[,] dnTh6 = new int[,] { {15,21},{20,27},{25,34},{32,42},{40,48},{50,60} };
            int[,] dnFl7 = new int[,] { {50,60},{65,76},{80,89},{100,114},{125,140},{150,168},{200,219} };
            int[] pprVal6 = new int[] { 20, 25, 32, 40, 50, 63 };

            for (int i = 0; i < dnTh6.GetLength(0); i++)
            {
                int dn = dnTh6[i, 0], od = dnTh6[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-VALVE-BALL-TH-DN{0}", dn), fVal, cVal, "VALVE_BALL_TH", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Van bi đồng tay gạt nối ren DN{0} (Ø{1} - LOD 400)", dn, od), "van bi tay gat dong ren ball valve khoa nuoc");
                AddLodSpec(list, string.Format("NTT-3D-VALVE-CHECK-SWING-TH-DN{0}", dn), fVal, cVal, "CHECK_SWING_TH", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Van 1 chiều lá lật đồng nối ren DN{0} (Ø{1} - LOD 400)", dn, od), "van 1 chieu mot chieu la lat dong ren swing check valve");
                AddLodSpec(list, string.Format("NTT-3D-VALVE-CHECK-SPRING-TH-DN{0}", dn), fVal, cVal, "CHECK_SPRING_TH", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Van 1 chiều lò xo đồng nối ren DN{0} (Ø{1} - LOD 400)", dn, od), "van 1 chieu mot chieu lo xo dong ren spring check valve");
                AddLodSpec(list, string.Format("NTT-3D-FLEX-INOX-TH-DN{0}", dn), fVal, cVal, "FLEX_INOX_TH", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Dây/Ống nối mềm Inox 304 rắc co ren DN{0} (Ø{1} - LOD 400)", dn, od), "noi mem day cap mem inox 304 rac co ren chong rung");
                AddLodSpec(list, string.Format("NTT-3D-STRAINER-Y-TH-DN{0}", dn), fVal, cVal, "STRAINER_Y_TH", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Y lọc rác đồng nối ren + ốc xả cặn DN{0} (Ø{1} - LOD 400)", dn, od), "y loc rac loc can dong ren y strainer");
                AddLodSpec(list, string.Format("NTT-3D-VALVE-GATE-TH-DN{0}", dn), fVal, cVal, "VALVE_GATE_TH", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Van cổng (Van cửa) đồng ty chìm nối ren DN{0} (Ø{1} - LOD 400)", dn, od), "van cong van cua dong ty chim tay quay ren gate valve");
                AddLodSpec(list, string.Format("NTT-3D-METER-WATER-TH-DN{0}", dn), fVal, cVal, "METER_WATER_TH", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Đồng hồ đo nước nối ren nắp lật bảo vệ DN{0} (Ø{1} - LOD 400)", dn, od), "dong ho nuoc do luu luong ren water meter");
            }

            for (int i = 0; i < pprVal6.Length; i++)
            {
                int d = pprVal6[i];
                AddLodSpec(list, string.Format("NTT-3D-VALVE-BALL-PPR-D{0}", d), fVal, cVal, "VALVE_BALL_PPR", d, d, 0, d, LayerWaterSupply,
                    string.Format("Van bi nhựa PPR 2 đầu rắc co hàn nhiệt Ø{0} (LOD 400)", d), "van bi nhua ppr rac co khoa nuoc");
            }

            int[] upvcVal9 = new int[] { 21, 27, 34, 42, 48, 60, 75, 90, 110 };
            for (int i = 0; i < upvcVal9.Length; i++)
            {
                int d = upvcVal9[i];
                AddLodSpec(list, string.Format("NTT-3D-VALVE-BALL-UPVC-D{0}", d), fVal, cVal, "VALVE_BALL_UPVC", d, d, 0, d, LayerWaterSupply,
                    string.Format("Van cầu (Van bi) nhựa uPVC Bình Minh tay vặn xanh Ø{0} (LOD 400)", d), "van cau van bi nhua upvc binh minh tay van xanh khoa nuoc");
            }

            for (int i = 0; i < dnFl7.GetLength(0); i++)
            {
                int dn = dnFl7[i, 0], od = dnFl7[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-VALVE-BALL-FL-DN{0}", dn), fVal, cVal, "VALVE_BALL_FL", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Van bi gang/thép tay gạt mặt bích 10K DN{0} (LOD 400)", dn), "van bi tay gat mat bich 10k ball valve");
                AddLodSpec(list, string.Format("NTT-3D-VALVE-CHECK-SWING-FL-DN{0}", dn), fVal, cVal, "CHECK_SWING_FL", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Van 1 chiều lá lật gang mặt bích ca-pô bulông DN{0} (LOD 400)", dn), "van 1 chieu mot chieu la lat mat bich swing check");
                AddLodSpec(list, string.Format("NTT-3D-VALVE-CHECK-WAFER-DN{0}", dn), fVal, cVal, "CHECK_WAFER", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Van 1 chiều cánh bướm kẹp bích Wafer DN{0} (LOD 400)", dn), "van 1 chieu mot chieu canh buom wafer kep bich");
                AddLodSpec(list, string.Format("NTT-3D-FLEX-INOX-FL-DN{0}", dn), fVal, cVal, "FLEX_INOX_FL", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Khớp nối mềm Inox 304 chống rung mặt bích 10K DN{0} (LOD 400)", dn), "khop noi mem inox chong rung mat bich");
                AddLodSpec(list, string.Format("NTT-3D-STRAINER-Y-FL-DN{0}", dn), fVal, cVal, "STRAINER_Y_FL", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Y lọc rác gang mặt bích 10K + ốc xả cặn DN{0} (LOD 400)", dn), "y loc rac gang mat bich y strainer");
                AddLodSpec(list, string.Format("NTT-3D-VALVE-GATE-FL-DN{0}", dn), fVal, cVal, "VALVE_GATE_FL", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Van cổng gang ty chìm mặt bích 10K tay quay vô-lăng DN{0} (LOD 400)", dn), "van cong ty chim gang mat bich gate valve");
                AddLodSpec(list, string.Format("NTT-3D-VALVE-BUTTERFLY-DN{0}", dn), fVal, cVal, "VALVE_BUTTERFLY", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Van bướm tay gạt kẹp bích Wafer DN{0} (LOD 400)", dn), "van buom tay gat kep bich butterfly valve");
                AddLodSpec(list, string.Format("NTT-3D-METER-WATER-FL-DN{0}", dn), fVal, cVal, "METER_WATER_FL", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Đồng hồ đo lưu lượng nước mặt bích 10K nắp lật DN{0} (LOD 400)", dn), "dong ho nuoc tong mat bich water meter");
            }

            int[,] dnFlex8 = new int[,] { {40,48},{50,60},{65,76},{80,89},{100,114},{125,140},{150,168},{200,219} };
            for (int i = 0; i < dnFlex8.GetLength(0); i++)
            {
                int dn = dnFlex8[i, 0], od = dnFlex8[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-FLEX-RUBBER-FL-DN{0}", dn), fVal, cVal, "FLEX_RUBBER_FL", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Khớp nối mềm cao su cầu đôi EPDM mặt bích + ty giằng DN{0} (LOD 400)", dn), "khop noi mem cao su cau doi chong rung bom mat bich");
                AddLodSpec(list, string.Format("NTT-3D-FOOTVALVE-DN{0}", dn), fVal, cVal, "FOOTVALVE", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Rọ bơm (Chõ hút đáy bể) mặt bích kèm lưới lọc inox DN{0} (LOD 400)", dn), "ro bom cho hut luoi loc day be foot valve");
            }

            int[,] dnPrv8 = new int[,] { {25,34},{32,42},{40,48},{50,60},{65,76},{80,89},{100,114},{150,168} };
            for (int i = 0; i < dnPrv8.GetLength(0); i++)
            {
                int dn = dnPrv8[i, 0], od = dnPrv8[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-VALVE-PRV-DN{0}", dn), fVal, cVal, "VALVE_PRV", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Van giảm áp thủy lực kèm đồng hồ đo áp DN{0} (LOD 400)", dn), "van giam ap dieu ap prv dong ho ap");
            }

            int[,] dnFloat8 = new int[,] { {20,27},{25,34},{32,42},{40,48},{50,60},{65,76},{80,89},{100,114} };
            for (int i = 0; i < dnFloat8.GetLength(0); i++)
            {
                int dn = dnFloat8[i, 0], od = dnFloat8[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-VALVE-FLOAT-DN{0}", dn), fVal, cVal, "VALVE_FLOAT", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Van phao cơ bể nước kèm quả phao cầu inox DN{0} (LOD 400)", dn), "van phao co bong phao inox be nuoc float valve");
            }

            int[,] dnAir5 = new int[,] { {15,21},{20,27},{25,34},{32,42},{50,60} };
            for (int i = 0; i < dnAir5.GetLength(0); i++)
            {
                int dn = dnAir5[i, 0], od = dnAir5[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-VALVE-AIR-DN{0}", dn), fVal, cVal, "VALVE_AIR", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Van xả khí tự động bầu đứng DN{0} (LOD 400)", dn), "van xa khi tu dong bau dung air release valve");
            }

            int[,] dnFlAdp4 = new int[,] { {50,63},{65,75},{80,90},{100,110} };
            for (int i = 0; i < dnFlAdp4.GetLength(0); i++)
            {
                int dn = dnFlAdp4[i, 0], od = dnFlAdp4[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-FLANGE-ADAPTER-DN{0}", dn), fVal, cVal, "FLANGE_ADAPTER", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Bộ bích nối ống nhựa/thép 10K kèm bulông lục giác DN{0} (Ø{1} - LOD 400)", dn, od), "bich nhua mat bich bu long dau noi ong ppr upvc");
            }

            // -------------------------------------------------------------------------------------
            // NHÓM 04: 04_HDPE_TienPhong (117 Block LOD 400 - TCVN 7305 / ISO 4427 PN10/PN16)
            // -------------------------------------------------------------------------------------
            string fHdpe = "04_HDPE_TienPhong";
            string cHdpe = "Ống & PK HDPE Tiền Phong";
            int[] hdpe13 = new int[] { 25, 32, 40, 50, 63, 75, 90, 110, 125, 140, 160, 200, 250 };
            for (int i = 0; i < hdpe13.Length; i++)
            {
                int d = hdpe13[i];
                AddLodSpec(list, string.Format("NTT-3D-HDPE-PIPE-D{0}", d), fHdpe, cHdpe, "HDPE_PIPE", d, d, 1000, d, LayerWaterSupply,
                    string.Format("Ống HDPE Tiền Phong đen 4 sọc xanh PN10/PN16 Ø{0} L=1000 (LOD 400)", d), "ong hdpe den soc xanh cap nuoc ngoai nha tien phong");
                AddLodSpec(list, string.Format("NTT-3D-HDPE-ELBOW90-D{0}", d), fHdpe, cHdpe, "HDPE_ELBOW90", d, d, 0, d, LayerWaterSupply,
                    string.Format("Cút 90° HDPE Tiền Phong {1} Ø{0} (LOD 400)", d, d <= 63 ? "ren siết đai xanh" : "hàn đối đầu"), "cut co 90 hdpe ren siet han doi dau tien phong");
                AddLodSpec(list, string.Format("NTT-3D-HDPE-ELBOW45-D{0}", d), fHdpe, cHdpe, "HDPE_ELBOW45", d, d, 0, d, LayerWaterSupply,
                    string.Format("Chếch 45° HDPE Tiền Phong Ø{0} (LOD 400)", d), "chech loi 45 hdpe han doi dau tien phong");
                AddLodSpec(list, string.Format("NTT-3D-HDPE-TEE-D{0}", d), fHdpe, cHdpe, "HDPE_TEE", d, d, 0, d, LayerWaterSupply,
                    string.Format("Tê đều 90° HDPE Tiền Phong Ø{0} (LOD 400)", d), "te deu 90 hdpe tien phong");
                AddLodSpec(list, string.Format("NTT-3D-HDPE-COUPLING-D{0}", d), fHdpe, cHdpe, "HDPE_COUPLING", d, d, 0, d, LayerWaterSupply,
                    string.Format("Măng sông nối thẳng HDPE {1} Ø{0} (LOD 400)", d, d <= 63 ? "ren siết" : "hàn điện trở"), "mang song noi thang hdpe ren siet han dien tro");
                AddLodSpec(list, string.Format("NTT-3D-HDPE-ENDCAP-D{0}", d), fHdpe, cHdpe, "HDPE_ENDCAP", d, d, 0, d, LayerWaterSupply,
                    string.Format("Nút bịt đầu ống HDPE Ø{0} (LOD 400)", d), "nut bit nap bit dau ong hdpe");
                if (d >= 63)
                {
                    AddLodSpec(list, string.Format("NTT-3D-HDPE-FLANGE-D{0}", d), fHdpe, cHdpe, "HDPE_FLANGE", d, d, 0, d, LayerWaterSupply,
                        string.Format("Bích cổ hàn Stub-End HDPE kèm vòng bích thép 10K Ø{0} (LOD 400)", d), "bich co han stub end mat bich thep hdpe");
                }
            }
            int[,] hdpeRed15 = new int[,]
            {
                {32,25},{40,25},{40,32},{50,32},{50,40},{63,40},{63,50},{75,50},
                {75,63},{90,63},{90,75},{110,75},{110,90},{160,110},{200,160}
            };
            for (int i = 0; i < hdpeRed15.GetLength(0); i++)
            {
                int d1 = hdpeRed15[i, 0], d2 = hdpeRed15[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-HDPE-RED-D{0}x{1}", d1, d2), fHdpe, cHdpe, "HDPE_RED", d1, d2, 0, d1, LayerWaterSupply,
                    string.Format("Côn thu đồng tâm HDPE Tiền Phong Ø{0}/Ø{1} (LOD 400)", d1, d2), "con thu giam dong tam hdpe tien phong");
                AddLodSpec(list, string.Format("NTT-3D-HDPE-RED-TEE-D{0}x{1}", d1, d2), fHdpe, cHdpe, "HDPE_RED_TEE", d1, d2, 0, d1, LayerWaterSupply,
                    string.Format("Tê thu 90° HDPE Tiền Phong Ø{0}/Ø{1} (LOD 400)", d1, d2), "te thu te giam hdpe tien phong");
            }

            // -------------------------------------------------------------------------------------
            // NHÓM 05: 05_ThepMaKem_GI (110 Block LOD 400 - BS1387 / ASTM A53 Sch40 Ren & Bích 10K)
            // -------------------------------------------------------------------------------------
            string fGi = "05_ThepMaKem_GI";
            string cGi = "Ống & PK Thép Mạ Kẽm GI";
            int[,] gi12 = new int[,]
            {
                {15,21},{20,27},{25,34},{32,42},{40,48},{50,60},
                {65,76},{80,89},{100,114},{125,140},{150,168},{200,219}
            };
            for (int i = 0; i < gi12.GetLength(0); i++)
            {
                int dn = gi12[i, 0], od = gi12[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-GI-PIPE-DN{0}", dn), fGi, cGi, "GI_PIPE", od, od, 1000, dn, LayerWaterSupply,
                    string.Format("Ống thép mạ kẽm GI Sch40 DN{0} (Ø{1}) L=1000 (LOD 400)", dn, od), "ong thep ma kem gi cap nuoc truc dung phong bom");
                AddLodSpec(list, string.Format("NTT-3D-GI-ELBOW90-DN{0}", dn), fGi, cGi, "GI_ELBOW90", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Cút 90° thép mạ kẽm GI {1} DN{0} (LOD 400)", dn, dn <= 50 ? "nối ren" : "mặt bích 10K"), "cut co 90 thep ma kem gi ren bich");
                AddLodSpec(list, string.Format("NTT-3D-GI-ELBOW45-DN{0}", dn), fGi, cGi, "GI_ELBOW45", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Chếch 45° thép mạ kẽm GI DN{0} (LOD 400)", dn), "chech loi 45 thep ma kem gi");
                AddLodSpec(list, string.Format("NTT-3D-GI-TEE-DN{0}", dn), fGi, cGi, "GI_TEE", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Tê đều 90° thép mạ kẽm GI DN{0} (LOD 400)", dn), "te deu 90 thep ma kem gi");
                AddLodSpec(list, string.Format("NTT-3D-GI-COUPLING-DN{0}", dn), fGi, cGi, "GI_COUPLING", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Măng sông / Bích nối thép mạ kẽm GI DN{0} (LOD 400)", dn), "mang song noi thang thep ma kem gi");
                AddLodSpec(list, string.Format("NTT-3D-GI-ENDCAP-DN{0}", dn), fGi, cGi, "GI_ENDCAP", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Nút bịt ren / Bích mù thép mạ kẽm GI DN{0} (LOD 400)", dn), "nut bit ren bich mu thep ma kem gi");
                if (dn <= 50)
                {
                    AddLodSpec(list, string.Format("NTT-3D-GI-UNION-DN{0}", dn), fGi, cGi, "GI_UNION", od, od, 0, dn, LayerWaterSupply,
                        string.Format("Rắc co ren thép mạ kẽm GI DN{0} (LOD 400)", dn), "rac co union thep ma kem gi");
                }
                if (dn >= 50)
                {
                    AddLodSpec(list, string.Format("NTT-3D-GI-FLANGE-DN{0}", dn), fGi, cGi, "GI_FLANGE", od, od, 0, dn, LayerWaterSupply,
                        string.Format("Bộ mặt bích thép mạ kẽm 10K + gioăng EPDM + bulông DN{0} (LOD 400)", dn), "mat bich thep 10k bu long gi");
                }
            }
            int[,] giRed13 = new int[,]
            {
                {20,15},{25,20},{32,25},{40,32},{50,32},{50,40},{65,50},
                {80,50},{80,65},{100,65},{100,80},{150,100},{200,150}
            };
            int[,] giRedOd13 = new int[,]
            {
                {27,21},{34,27},{42,34},{48,42},{60,42},{60,48},{76,60},
                {89,60},{89,76},{114,76},{114,89},{168,114},{219,168}
            };
            for (int i = 0; i < giRed13.GetLength(0); i++)
            {
                int dn1 = giRed13[i, 0], dn2 = giRed13[i, 1];
                int od1 = giRedOd13[i, 0], od2 = giRedOd13[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-GI-RED-DN{0}x{1}", dn1, dn2), fGi, cGi, "GI_RED", od1, od2, 0, dn1, LayerWaterSupply,
                    string.Format("Côn thu đồng tâm thép mạ kẽm GI DN{0}/DN{1} (LOD 400)", dn1, dn2), "con thu giam thep ma kem gi");
                if (i < 12)
                {
                    AddLodSpec(list, string.Format("NTT-3D-GI-RED-TEE-DN{0}x{1}", dn1, dn2), fGi, cGi, "GI_RED_TEE", od1, od2, 0, dn1, LayerWaterSupply,
                        string.Format("Tê thu 90° thép mạ kẽm GI DN{0}/DN{1} (LOD 400)", dn1, dn2), "te thu te giam thep ma kem gi");
                }
            }

            // -------------------------------------------------------------------------------------
            // NHÓM 06: 06_Inox304 (110 Block LOD 400 - SUS304 Press-Fit & JIS 10K Flanged)
            // -------------------------------------------------------------------------------------
            string fInox = "06_Inox304";
            string cInox = "Ống & PK Inox 304 (SS304)";
            for (int i = 0; i < gi12.GetLength(0); i++)
            {
                int dn = gi12[i, 0], od = gi12[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-INOX-PIPE-DN{0}", dn), fInox, cInox, "INOX_PIPE", od, od, 1000, dn, LayerWaterSupply,
                    string.Format("Ống Inox 304 (SS304) cấp nước sạch DN{0} (Ø{1}) L=1000 (LOD 400)", dn, od), "ong inox 304 ss304 sus304 cap nuoc sach");
                AddLodSpec(list, string.Format("NTT-3D-INOX-ELBOW90-DN{0}", dn), fInox, cInox, "INOX_ELBOW90", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Cút 90° Inox 304 {1} DN{0} (LOD 400)", dn, dn <= 50 ? "ép Press-fit" : "hàn/bích 10K"), "cut co 90 inox 304 press fit");
                AddLodSpec(list, string.Format("NTT-3D-INOX-ELBOW45-DN{0}", dn), fInox, cInox, "INOX_ELBOW45", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Chếch 45° Inox 304 DN{0} (LOD 400)", dn), "chech loi 45 inox 304");
                AddLodSpec(list, string.Format("NTT-3D-INOX-TEE-DN{0}", dn), fInox, cInox, "INOX_TEE", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Tê đều 90° Inox 304 DN{0} (LOD 400)", dn), "te deu 90 inox 304");
                AddLodSpec(list, string.Format("NTT-3D-INOX-COUPLING-DN{0}", dn), fInox, cInox, "INOX_COUPLING", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Măng sông ép Press-fit Inox 304 DN{0} (LOD 400)", dn), "mang song noi thang ep press fit inox 304");
                AddLodSpec(list, string.Format("NTT-3D-INOX-ENDCAP-DN{0}", dn), fInox, cInox, "INOX_ENDCAP", od, od, 0, dn, LayerWaterSupply,
                    string.Format("Nút bịt đầu ống Inox 304 DN{0} (LOD 400)", dn), "nut bit dau ong inox 304");
                if (dn <= 50)
                {
                    AddLodSpec(list, string.Format("NTT-3D-INOX-UNION-DN{0}", dn), fInox, cInox, "INOX_UNION", od, od, 0, dn, LayerWaterSupply,
                        string.Format("Rắc co Inox 304 DN{0} (LOD 400)", dn), "rac co union inox 304");
                }
                if (dn >= 50)
                {
                    AddLodSpec(list, string.Format("NTT-3D-INOX-FLANGE-DN{0}", dn), fInox, cInox, "INOX_FLANGE", od, od, 0, dn, LayerWaterSupply,
                        string.Format("Bộ mặt bích Inox 304 10K + gioăng EPDM + bulông Inox DN{0} (LOD 400)", dn), "mat bich inox 304 10k bu long");
                }
            }
            for (int i = 0; i < giRed13.GetLength(0); i++)
            {
                int dn1 = giRed13[i, 0], dn2 = giRed13[i, 1];
                int od1 = giRedOd13[i, 0], od2 = giRedOd13[i, 1];
                AddLodSpec(list, string.Format("NTT-3D-INOX-RED-DN{0}x{1}", dn1, dn2), fInox, cInox, "INOX_RED", od1, od2, 0, dn1, LayerWaterSupply,
                    string.Format("Côn thu đồng tâm Inox 304 DN{0}/DN{1} (LOD 400)", dn1, dn2), "con thu giam inox 304");
                if (i < 12)
                {
                    AddLodSpec(list, string.Format("NTT-3D-INOX-RED-TEE-DN{0}x{1}", dn1, dn2), fInox, cInox, "INOX_RED_TEE", od1, od2, 0, dn1, LayerWaterSupply,
                        string.Format("Tê thu 90° Inox 304 DN{0}/DN{1} (LOD 400)", dn1, dn2), "te thu te giam inox 304");
                }
            }

            _cachedLod400Catalog = list;
            _cachedLod400Map = new Dictionary<string, PlumbingLod400BlockSpec>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < list.Count; i++)
            {
                _cachedLod400Map[list[i].BlockName] = list[i];
            }
            return _cachedLod400Catalog;
        }

        private static void AddLodSpec(List<PlumbingLod400BlockSpec> list, string name, string subFolder, string subCat,
            string kind, double d1, double d2, double len, int dn, string defLayer, string desc, string kw)
        {
            list.Add(new PlumbingLod400BlockSpec
            {
                BlockName = name,
                SubFolder = subFolder,
                SubCategory = subCat,
                Kind = kind,
                D1 = d1,
                D2 = d2,
                L = len,
                NominalDn = dn,
                DefaultLayer = defLayer,
                Description = desc,
                Keywords = kw
            });
        }

        public static PlumbingLod400BlockSpec FindLod400SpecByName(string blockName)
        {
            if (string.IsNullOrEmpty(blockName)) return null;
            if (_cachedLod400Map == null) GetLod400Catalog();
            PlumbingLod400BlockSpec sp;
            if (_cachedLod400Map != null && _cachedLod400Map.TryGetValue(blockName.Trim(), out sp))
                return sp;
            return null;
        }

        public static string EnsureSingleLod400SpecDwg(PlumbingLod400BlockSpec spec)
        {
            if (spec == null) return "";
            string root = GetPrimaryLibraryPath();
            string folder = Path.Combine(root, spec.SubFolder);
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, spec.BlockName + ".dwg");
            if (!File.Exists(path))
            {
                BuildHybridLod400DwgFile(spec, path);
            }
            return path;
        }

        public static int GenerateAllLod400Blocks(bool forceRegenerate, Action<int, int, string> progressCallback)
        {
            List<PlumbingLod400BlockSpec> catalog = GetLod400Catalog();
            string root = GetPrimaryLibraryPath();
            if (!Directory.Exists(root)) Directory.CreateDirectory(root);

            int created = 0;
            for (int i = 0; i < catalog.Count; i++)
            {
                PlumbingLod400BlockSpec spec = catalog[i];
                string folder = Path.Combine(root, spec.SubFolder);
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                string outPath = Path.Combine(folder, spec.BlockName + ".dwg");

                if (forceRegenerate || !File.Exists(outPath))
                {
                    try
                    {
                        BuildHybridLod400DwgFile(spec, outPath);
                        created++;
                    }
                    catch (Exception ex)
                    {
                        Editor edErr = Application.DocumentManager.MdiActiveDocument != null
                            ? Application.DocumentManager.MdiActiveDocument.Editor : null;
                        if (edErr != null)
                            edErr.WriteMessage(string.Format("\n[LỖI TẠO BLOCK {0}] {1}", spec.BlockName, ex.Message));
                    }
                }

                if (progressCallback != null && (i % 45 == 0 || i == catalog.Count - 1))
                {
                    progressCallback(i + 1, catalog.Count, spec.BlockName);
                }
            }

            EmbedThumbnailsForRootCtnDwgs(root);
            WriteLod400FriendlyJson(root, catalog);
            QuickBlockLibraryService.ClearThumbnailCache();
            QuickBlockLibraryService.GetLibraryBlocks(true);
            return created;
        }

        public static void ExecuteGenerateFullLod400LibraryCommand()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            List<PlumbingLod400BlockSpec> cat = GetLod400Catalog();
            PromptKeywordOptions pko = new PromptKeywordOptions(string.Format(
                "\n[NTT TAOKHOCTN] Tạo kho {0} Block CTN Hybrid 2D+3D LOD 400 (uPVC Tiền Phong, PPR, Van bi, Van 1 chiều, Nối mềm) [M-Chỉ tạo file thiếu/G-Ghi đè làm mới toàn bộ] <M>: ",
                cat.Count));
            pko.Keywords.Add("M", "M", "M-Chỉ tạo file thiếu");
            pko.Keywords.Add("G", "G", "G-Ghi đè làm mới toàn bộ");
            pko.Keywords.Default = "M";
            pko.AllowNone = true;

            PromptResult pr = ed.GetKeywords(pko);
            if (pr.Status == PromptStatus.Cancel) return;
            bool force = pr.Status == PromptStatus.OK && string.Equals(pr.StringResult, "G", StringComparison.OrdinalIgnoreCase);

            Stopwatch sw = Stopwatch.StartNew();
            ed.WriteMessage(string.Format("\n[NTT TAOKHOCTN] Đang khởi tạo {0} Block CTN BIM Fabrication LOD 400 tại {1}...\n",
                cat.Count, GetPrimaryLibraryPath()));

            int created = GenerateAllLod400Blocks(force, delegate(int done, int total, string name)
            {
                ed.WriteMessage(string.Format("\n  -> Tiến độ {0}/{1}: {2}", done, total, name));
            });

            sw.Stop();
            ed.WriteMessage(string.Format(
                "\n[NTT TAOKHOCTN] HOÀN TẤT! Tổng kho mới: {0} Block LOD 400 (vừa tạo/cập nhật: {1} file .dwg) trong {2:0.0} giây.\n" +
                "[NTT TAOKHOCTN] Đã đồng bộ chỉ mục tiếng Việt không dấu vào Tìm & Chèn Nhanh Block CTN!\n",
                cat.Count, created, sw.Elapsed.TotalSeconds));
        }

        private static void WriteLod400FriendlyJson(string root, List<PlumbingLod400BlockSpec> catalog)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("[");
                for (int i = 0; i < catalog.Count; i++)
                {
                    PlumbingLod400BlockSpec s = catalog[i];
                    string safeDesc = (s.Description ?? "").Replace("\"", "\\\"");
                    sb.AppendFormat(CultureInfo.InvariantCulture,
                        "  {{\"AutoCADBlockName\": \"{0}\", \"Name\": \"{1}\", \"Category\": \"Cấp thoát nước\", \"Subcategory\": \"{2}\", \"Version\": \"LOD400\"}}{3}\n",
                        s.BlockName, safeDesc, s.SubCategory, i < catalog.Count - 1 ? "," : "");
                }
                sb.AppendLine("]");
                File.WriteAllText(Path.Combine(root, "NTT_Library_CTN_LOD400.json"), sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        // =========================================================================================
        // BỘ MÁY DỰNG FILE DWG HYBRID 2D (Layer 0) + 3D SOLID3D HOLLOW LOD 400 (Layer NTT_3D_LOD300)
        // =========================================================================================
        private static void BuildHybridLod400DwgFile(PlumbingLod400BlockSpec spec, string outPath)
        {
            Database prevDb = HostApplicationServices.WorkingDatabase;
            using (Database db = new Database(true, true))
            {
                try
                {
                    HostApplicationServices.WorkingDatabase = db;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                        if (!lt.Has(Layer3DLod400))
                        {
                            lt.UpgradeOpen();
                            LayerTableRecord ltr = new LayerTableRecord();
                            ltr.Name = Layer3DLod400;
                            ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, 7);
                            lt.Add(ltr);
                            tr.AddNewlyCreatedDBObject(ltr, true);
                        }

                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                        BuildLod400Geometry(tr, ms, spec);
                        tr.Commit();
                    }
                    try
                    {
                        using (Gdi.Bitmap thumbBmp = RenderDatabase2DThumbnailBitmap(db, spec != null ? spec.SubFolder : ""))
                        {
                            if (thumbBmp != null) db.ThumbnailBitmap = thumbBmp;
                            db.SaveAs(outPath, DwgVersion.Current);
                        }
                    }
                    catch
                    {
                        db.SaveAs(outPath, DwgVersion.Current);
                    }
                }
                finally
                {
                    HostApplicationServices.WorkingDatabase = prevDb;
                }
            }
        }

        private static void BuildLod400Geometry(Transaction tr, BlockTableRecord ms, PlumbingLod400BlockSpec s)
        {
            double d1 = Math.Max(15.0, s.D1);
            double d2 = s.D2 > 0 ? s.D2 : d1;
            double r1 = d1 * 0.5;
            double r2 = d2 * 0.5;
            string k = (s.Kind ?? "").ToUpperInvariant();

            // -----------------------------------------------------------------
            // 1. NHÓM uPVC NHỰA TIỀN PHONG LOD 400
            // -----------------------------------------------------------------
            if (k == "UPVC_PIPE")
            {
                // Ống thẳng uPVC dán keo chuẩn Tiền Phong: thân trơn 2 nét gọn sạch (KHÔNG có đầu nong loe để ScaleX không bao giờ làm giãn cổ khi nối vào Cút/Tê!)
                double L = s.L > 50 ? s.L : 1000.0;
                double e = Math.Max(1.8, d1 * 0.045);

                // 2D Shopdrawing gọn sạch (Layer 0)
                Ctn2DRect(tr, ms, 0, -r1, L, 2.0 * r1, 0);
                Ctn2DLine(tr, ms, 0, -(r1 - e), L, -(r1 - e), 8);
                Ctn2DLine(tr, ms, 0, r1 - e, L, r1 - e, 8);

                // 3D Hollow Solid3d LOD 400
                AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(L, 0, 0), r1, r1, e, 0);
            }
            else if (k == "UPVC_ELBOW90" || k == "UPVC_ELBOW45")
            {
                // NỐI GÓC 90° / 45° PHUN uPVC: Đúc ép phun trơn liền 1 khối (đường kính ngoài đồng nhất rFit, KHÔNG cổ bậc lồi!)
                bool is90 = (k == "UPVC_ELBOW90");
                double angRad = (is90 ? 90.0 : 45.0) * Math.PI / 180.0;
                double e = Math.Max(2.2, d1 * 0.065);
                double rFit = r1 * 1.13 + 1.4;
                double Ls = Math.Max(18.0, d1 * 0.45 + 8.0);
                double R = Math.Max(r1 * 1.45, d1 * 0.78);
                double ex = Ls + R * Math.Sin(angRad);
                double ey = R - R * Math.Cos(angRad);
                double tx = Math.Cos(angRad), ty = Math.Sin(angRad);
                double nx = -ty, ny = tx;
                double ox = ex + tx * Ls, oy = ey + ty * Ls;

                // 2D Shopdrawing trơn liền 1 khối (Layer 0)
                Ctn2DLine(tr, ms, 0, -rFit, 0, rFit, 0);
                Ctn2DLine(tr, ms, 0, -rFit, Ls, -rFit, 0);
                Ctn2DLine(tr, ms, 0, rFit, Ls, rFit, 0);
                Ctn2DArc(tr, ms, new Point3d(Ls, R, 0), Math.Max(2.0, R - rFit), -Math.PI * 0.5, -Math.PI * 0.5 + angRad, 0);
                Ctn2DArc(tr, ms, new Point3d(Ls, R, 0), R + rFit, -Math.PI * 0.5, -Math.PI * 0.5 + angRad, 0);
                Ctn2DLine(tr, ms, ex - nx * rFit, ey - ny * rFit, ox - nx * rFit, oy - ny * rFit, 0);
                Ctn2DLine(tr, ms, ex + nx * rFit, ey + ny * rFit, ox + nx * rFit, oy + ny * rFit, 0);
                Ctn2DLine(tr, ms, ox - nx * rFit, oy - ny * rFit, ox + nx * rFit, oy + ny * rFit, 0);

                // 3D Hollow Solid3d xám ghi (ACI 8) trơn liền 1 khối
                AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(Ls, 0, 0), rFit, rFit, e, 8);
                AddSegmentedHollowBendXY3D(tr, ms, new Point3d(Ls, R, 0), R, rFit, e, -Math.PI * 0.5, -Math.PI * 0.5 + angRad, 8, false);
                AddHollowFrustum3D(tr, ms, new Point3d(ex, ey, 0), new Point3d(ox, oy, 0), rFit, rFit, e, 8);
            }
            else if (k == "UPVC_TEE" || k == "UPVC_RED_TEE")
            {
                // BA CHẠC 90° PHUN uPVC: Chữ T ép phun trơn liền 1 khối, KHÔNG cổ bậc lồi!
                double e1 = Math.Max(2.2, d1 * 0.065);
                double e2 = Math.Max(2.0, d2 * 0.065);
                double rFit1 = r1 * 1.13 + 1.4;
                double rFit2 = r2 * 1.13 + 1.3;
                double Ls1 = Math.Max(18.0, d1 * 0.44 + 8.0);
                double Ls2 = Math.Max(18.0, d2 * 0.44 + 8.0);
                double Ltot = 2.0 * Ls1 + 2.0 * rFit2 + Math.Max(10.0, d1 * 0.16);
                double xm = Ltot * 0.5;
                double yTop = rFit1 + Ls2;

                // 2D Shopdrawing chữ T trơn liền 1 khối
                Ctn2DLine(tr, ms, 0, -rFit1, Ltot, -rFit1, 0);
                Ctn2DLine(tr, ms, 0, -rFit1, 0, rFit1, 0);
                Ctn2DLine(tr, ms, Ltot, -rFit1, Ltot, rFit1, 0);
                Ctn2DLine(tr, ms, 0, rFit1, xm - rFit2, rFit1, 0);
                Ctn2DLine(tr, ms, xm + rFit2, rFit1, Ltot, rFit1, 0);
                Ctn2DLine(tr, ms, xm - rFit2, rFit1, xm - rFit2, yTop, 0);
                Ctn2DLine(tr, ms, xm + rFit2, rFit1, xm + rFit2, yTop, 0);
                Ctn2DLine(tr, ms, xm - rFit2, yTop, xm + rFit2, yTop, 0);

                // 3D Hollow Solid3d xám ghi trơn liền 1 khối
                AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(Ltot, 0, 0), rFit1, rFit1, e1, 8);
                AddHollowFrustum3D(tr, ms, new Point3d(xm, 0, 0), new Point3d(xm, yTop, 0), rFit2, rFit2, e2, 8);
            }
            else if (k == "UPVC_WYE45" || k == "UPVC_RED_WYE45")
            {
                // BA CHẠC 45° PHUN uPVC: Trơn liền 1 khối đúng ảnh mẫu (bỏ 3 cổ bậc lồi to!)
                double e1 = Math.Max(2.2, d1 * 0.065);
                double e2 = Math.Max(2.0, d2 * 0.065);
                double rFit1 = r1 * 1.13 + 1.4;
                double rFit2 = r2 * 1.13 + 1.3;
                double Ls1 = Math.Max(22.0, d1 * 0.48 + 10.0);
                double Ls2 = Math.Max(22.0, d2 * 0.48 + 10.0);
                double bodyL = d1 * 1.60 + d2 * 0.65;
                double Ltot = 2.0 * Ls1 + bodyL;
                double xb = Ls1 + bodyL * 0.24;
                double ang = Math.PI * 0.25;
                double tx = Math.Cos(ang), ty = Math.Sin(ang);
                double nx = -ty, ny = tx;
                double branchLen = d1 * 1.15 + Ls2 * 1.35;
                double bEndX = xb + tx * branchLen, bEndY = ty * branchLen;

                // 2D Shopdrawing trơn gọn (Layer 0)
                Ctn2DLine(tr, ms, 0, -rFit1, Ltot, -rFit1, 0);
                Ctn2DLine(tr, ms, 0, -rFit1, 0, rFit1, 0);
                Ctn2DLine(tr, ms, Ltot, -rFit1, Ltot, rFit1, 0);
                double xLeftCut = Math.Max(0.0, (bEndX + nx * rFit2) - ((bEndY + ny * rFit2) - rFit1) * (tx / ty));
                double xRightCut = Math.Min(Ltot, (bEndX - nx * rFit2) - ((bEndY - ny * rFit2) - rFit1) * (tx / ty));
                Ctn2DLine(tr, ms, 0, rFit1, xLeftCut, rFit1, 0);
                Ctn2DLine(tr, ms, xRightCut, rFit1, Ltot, rFit1, 0);
                Ctn2DLine(tr, ms, xLeftCut, rFit1, bEndX + nx * rFit2, bEndY + ny * rFit2, 0);
                Ctn2DLine(tr, ms, xRightCut, rFit1, bEndX - nx * rFit2, bEndY - ny * rFit2, 0);
                Ctn2DLine(tr, ms, bEndX + nx * rFit2, bEndY + ny * rFit2, bEndX - nx * rFit2, bEndY - ny * rFit2, 0);

                // 3D Hollow Solid3d xám ghi (ACI 8) trơn liền 1 khối
                AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(Ltot, 0, 0), rFit1, rFit1, e1, 8);
                AddHollowFrustum3D(tr, ms, new Point3d(xb, 0, 0), new Point3d(bEndX, bEndY, 0), rFit2, rFit2, e2, 8);
            }
            else if (k == "UPVC_COUPLING")
            {
                // ĐẦU NỐI THẲNG PHUN uPVC: 1 trụ trơn nhẵn duy nhất chuẩn ảnh mẫu!
                double e = Math.Max(2.2, d1 * 0.065);
                double rFit = r1 * 1.13 + 1.4;
                double Ltot = 2.0 * Math.Max(18.0, d1 * 0.45 + 8.0) + Math.Max(4.0, d1 * 0.08);
                Ctn2DRect(tr, ms, 0, -rFit, Ltot, 2.0 * rFit, 0);
                Ctn2DLine(tr, ms, Ltot * 0.5, -rFit, Ltot * 0.5, rFit, 8);
                AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(Ltot, 0, 0), rFit, rFit, e, 8);
            }
            else if (k == "UPVC_RED_CON" || k == "UPVC_RED_ECC")
            {
                // ĐẦU NỐI CB PHUN uPVC: 2 đoạn trụ trơn nối côn vát mượt, không gờ lồi!
                bool isEcc = (k == "UPVC_RED_ECC");
                double e1 = Math.Max(2.2, d1 * 0.065);
                double e2 = Math.Max(2.0, d2 * 0.065);
                double rFit1 = r1 * 1.13 + 1.4;
                double rFit2 = r2 * 1.13 + 1.3;
                double Ls1 = Math.Max(18.0, d1 * 0.44 + 8.0);
                double Ls2 = Math.Max(16.0, d2 * 0.44 + 6.0);
                double Lt = Math.Max(18.0, (d1 - d2) * 0.72 + 12.0);
                double off = isEcc ? -(rFit1 - rFit2) : 0.0;

                Ctn2DLine(tr, ms, 0, -rFit1, 0, rFit1, 0);
                Ctn2DLine(tr, ms, 0, -rFit1, Ls1, -rFit1, 0);
                Ctn2DLine(tr, ms, 0, rFit1, Ls1, rFit1, 0);
                Ctn2DLine(tr, ms, Ls1, -rFit1, Ls1 + Lt, off - rFit2, 0);
                Ctn2DLine(tr, ms, Ls1, rFit1, Ls1 + Lt, off + rFit2, 0);
                Ctn2DLine(tr, ms, Ls1 + Lt, off - rFit2, Ls1 + Lt + Ls2, off - rFit2, 0);
                Ctn2DLine(tr, ms, Ls1 + Lt, off + rFit2, Ls1 + Lt + Ls2, off + rFit2, 0);
                Ctn2DLine(tr, ms, Ls1 + Lt + Ls2, off - rFit2, Ls1 + Lt + Ls2, off + rFit2, 0);

                AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(Ls1, 0, 0), rFit1, rFit1, e1, 8);
                int steps = isEcc ? 6 : 1;
                for (int si = 0; si < steps; si++)
                {
                    double t0 = si / (double)steps;
                    double t1 = (si + 1) / (double)steps;
                    AddHollowFrustum3D(tr, ms,
                        new Point3d(Ls1 + Lt * t0, 0, off * t0),
                        new Point3d(Ls1 + Lt * t1, 0, off * t1),
                        rFit1 + (rFit2 - rFit1) * t0, rFit1 + (rFit2 - rFit1) * t1, (e1 + e2) * 0.5, 8);
                }
                AddHollowFrustum3D(tr, ms, new Point3d(Ls1 + Lt, 0, off), new Point3d(Ls1 + Lt + Ls2, 0, off), rFit2, rFit2, e2, 8);
            }
            else if (k == "UPVC_CLEANOUT" || k == "UPVC_ENDCAP")
            {
                double e = Math.Max(2.0, d1 * 0.052);
                double rb = r1 * 1.15 + 2.0;
                double Ls = Math.Max(22.0, d1 * 0.45 + 10.0);
                if (k == "UPVC_ENDCAP")
                {
                    AddUpvcSocket2D(tr, ms, new Point2d(0, 0), new Vector2d(1, 0), r1, rb, Ls, 0);
                    Ctn2DArc(tr, ms, new Point3d(Ls, 0, 0), rb, -Math.PI * 0.5, Math.PI * 0.5, 0);
                    AddUpvcSocket3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r1, rb, Ls, 0.5, e);
                    AddSolidFrustum3D(tr, ms, new Point3d(Ls, 0, 0), new Point3d(Ls + r1 * 0.28 + 6, 0, 0), rb, rb * 0.65, 0);
                }
                else
                {
                    double spigL = Math.Max(26.0, d1 * 0.42);
                    double bodyL = Math.Max(22.0, d1 * 0.30);
                    double capL = Math.Max(10.0, d1 * 0.14);
                    double lugL = Math.Max(14.0, d1 * 0.20);
                    double lugW = Math.Max(18.0, d1 * 0.42);
                    Ctn2DRect(tr, ms, 0, -r1, spigL, 2.0 * r1, 0);
                    Ctn2DLine(tr, ms, 0, -(r1 - e), spigL, -(r1 - e), 8);
                    Ctn2DLine(tr, ms, 0, r1 - e, spigL, r1 - e, 8);
                    Ctn2DRect(tr, ms, spigL, -rb, bodyL, 2.0 * rb, 0);
                    Ctn2DRect(tr, ms, spigL + bodyL, -rb - 1.5, 4.0, 2.0 * (rb + 1.5), 1);
                    Ctn2DRect(tr, ms, spigL + bodyL + 4.0, -rb - 4.0, capL, 2.0 * (rb + 4.0), 0);
                    double xLug = spigL + bodyL + 4.0 + capL;
                    Ctn2DRect(tr, ms, xLug, -lugW * 0.5, lugL, lugW, 40);
                    Ctn2DLine(tr, ms, xLug, -lugW * 0.5, xLug + lugL, lugW * 0.5, 40);
                    Ctn2DLine(tr, ms, xLug, lugW * 0.5, xLug + lugL, -lugW * 0.5, 40);

                    AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(spigL, 0, 0), r1, r1, e, 0);
                    AddHollowFrustum3D(tr, ms, new Point3d(spigL, 0, 0), new Point3d(spigL + bodyL, 0, 0), rb, rb, e + 1.5, 0);
                    AddSolidFrustum3D(tr, ms, new Point3d(spigL + bodyL, 0, 0), new Point3d(spigL + bodyL + 4.0, 0, 0), rb + 1.5, rb + 1.5, 250);
                    AddPolygonPrism3D(tr, ms, new Point3d(spigL + bodyL + 4.0, 0, 0), new Point3d(xLug, 0, 0), rb + 4.5, 8, 0.0, 8);
                    AddBox3D(tr, ms, lugL, lugW, lugW, new Point3d(xLug + lugL * 0.5, 0, 0), 40);
                }
            }
            else if (k == "UPVC_PTRAP")
            {
                double e = Math.Max(2.0, d1 * 0.05);
                double rb = r1 * 1.16 + 1.8;
                double Ls = Math.Max(22.0, d1 * 0.42 + 8.0);
                double R = Math.Max(42.0, d1 * 0.85);

                // 2D clean shopdrawing + union nut + bottom drain plug
                AddUpvcSocket2D(tr, ms, new Point2d(0, 0), new Vector2d(1, 0), r1, rb, Ls, 0);
                Ctn2DRect(tr, ms, Ls - 6, -rb - 4.5, 10, 2.0 * (rb + 4.5), 40);
                Ctn2DArc(tr, ms, new Point3d(Ls, -R, 0), Math.Max(3.0, R - r1), Math.PI * 0.5, Math.PI * 2.0, 0);
                Ctn2DArc(tr, ms, new Point3d(Ls, -R, 0), R + r1, Math.PI * 0.5, Math.PI * 2.0, 0);
                Ctn2DArc(tr, ms, new Point3d(Ls + 2.0 * R, -R, 0), Math.Max(3.0, R - r1), Math.PI * 0.5, Math.PI, 0);
                Ctn2DArc(tr, ms, new Point3d(Ls + 2.0 * R, -R, 0), R + r1, Math.PI * 0.5, Math.PI, 0);
                AddUpvcSocket2D(tr, ms, new Point2d(Ls + 2.0 * R + Ls, 0), new Vector2d(-1, 0), r1, rb, Ls, 0);
                Ctn2DRect(tr, ms, Ls - r1 * 0.45, -2.0 * R - r1 - 12, r1 * 0.9, 12, 40);

                // 3D U-bend P-Trap dipping in -Z + Octagon Union Nut + Bottom Drain Plug with O-ring
                AddUpvcSocket3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r1, rb, Ls, 0.5, e);
                AddPolygonPrism3D(tr, ms, new Point3d(Ls - 6, 0, 0), new Point3d(Ls + 4, 0, 0), rb + 5.0, 8, r1 - e, 0);
                AddSegmentedHollowBendXZ3D(tr, ms, new Point3d(Ls, 0, -R), R, r1, e, Math.PI * 0.5, Math.PI * 2.0, 0);
                AddSegmentedHollowBendXZ3D(tr, ms, new Point3d(Ls + 2.0 * R, 0, -R), R, r1, e, Math.PI, Math.PI * 0.5, 0);
                AddUpvcSocket3D(tr, ms, new Point3d(Ls + 2.0 * R + Ls, 0, 0), new Vector3d(-1, 0, 0), r1, rb, Ls, 0.5, e);
                double zBot = -2.0 * R - r1;
                AddSolidFrustum3D(tr, ms, new Point3d(Ls, 0, zBot + 4), new Point3d(Ls, 0, zBot - 4), r1 * 0.52, r1 * 0.52, 0);
                AddSolidFrustum3D(tr, ms, new Point3d(Ls, 0, zBot - 4), new Point3d(Ls, 0, zBot - 6.5), r1 * 0.56, r1 * 0.56, 250);
                AddPolygonPrism3D(tr, ms, new Point3d(Ls, 0, zBot - 6.5), new Point3d(Ls, 0, zBot - 14), r1 * 0.48, 6, 0.0, 40);
            }

            // -----------------------------------------------------------------
            // 2. NHÓM PPR HÀN NHIỆT TIỀN PHONG LOD 400 (DIN 8077 / 8078)
            // -----------------------------------------------------------------
            else if (k == "PPR_PIPE_PN10" || k == "PPR_PIPE_PN20")
            {
                bool isHot = (k == "PPR_PIPE_PN20");
                double L = s.L > 50 ? s.L : 1000.0;
                double e = isHot ? Math.Max(2.8, d1 / 6.0) : Math.Max(1.9, d1 / 11.0);
                short stripeAci = isHot ? (short)1 : (short)4;

                Ctn2DRect(tr, ms, 0, -r1, L, 2.0 * r1, 0);
                Ctn2DLine(tr, ms, 0, -(r1 - e), L, -(r1 - e), 8);
                Ctn2DLine(tr, ms, 0, r1 - e, L, r1 - e, 8);
                Ctn2DLine(tr, ms, 0, 0, L, 0, stripeAci);

                AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(L, 0, 0), r1, r1, e, 3);
                AddBox3D(tr, ms, L - 2.0, Math.Max(2.0, d1 * 0.08), 1.8, new Point3d(L * 0.5, 0, r1), stripeAci);
            }
            else if (k == "PPR_ELBOW90" || k == "PPR_ELBOW45")
            {
                bool is90 = (k == "PPR_ELBOW90");
                double angRad = (is90 ? 90.0 : 45.0) * Math.PI / 180.0;
                double e = Math.Max(2.8, d1 / 6.5);
                double rh = r1 * 1.34 + 1.2;
                double Ls = Math.Max(16.0, d1 * 0.55 + 6.0);
                double R = Math.Max(r1 * 1.35, d1 * 0.72);

                AddPprHub2D(tr, ms, new Point2d(0, 0), new Vector2d(1, 0), r1, rh, Ls);
                AddPprHub3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r1, rh, Ls, e);

                Ctn2DArc(tr, ms, new Point3d(Ls, R, 0), Math.Max(2.0, R - rh * 0.86), -Math.PI * 0.5, -Math.PI * 0.5 + angRad, 0);
                Ctn2DArc(tr, ms, new Point3d(Ls, R, 0), R + rh * 0.86, -Math.PI * 0.5, -Math.PI * 0.5 + angRad, 0);
                AddSegmentedHollowBendXY3D(tr, ms, new Point3d(Ls, R, 0), R, rh * 0.86, e, -Math.PI * 0.5, -Math.PI * 0.5 + angRad, 3, true);

                double ex = Ls + R * Math.Sin(angRad);
                double ey = R - R * Math.Cos(angRad);
                double tx = Math.Cos(angRad), ty = Math.Sin(angRad);
                Point2d outM = new Point2d(ex + tx * Ls, ey + ty * Ls);
                AddPprHub2D(tr, ms, outM, new Vector2d(-tx, -ty), r1, rh, Ls);
                AddPprHub3D(tr, ms, new Point3d(outM.X, outM.Y, 0), new Vector3d(-tx, -ty, 0), r1, rh, Ls, e);
            }
            else if (k == "PPR_TEE" || k == "PPR_RED_TEE")
            {
                double e1 = Math.Max(2.8, d1 / 6.5);
                double e2 = Math.Max(2.5, d2 / 6.5);
                double rh1 = r1 * 1.34 + 1.2;
                double rh2 = r2 * 1.34 + 1.2;
                double Ls1 = Math.Max(16.0, d1 * 0.52 + 6.0);
                double Ls2 = Math.Max(15.0, d2 * 0.52 + 6.0);
                double bodyL = rh2 * 2.0 + Math.Max(10.0, d1 * 0.18);
                double Ltot = 2.0 * Ls1 + bodyL;
                double xm = Ltot * 0.5;
                double rBody = r1 * 1.18;

                AddPprHub2D(tr, ms, new Point2d(0, 0), new Vector2d(1, 0), r1, rh1, Ls1);
                AddPprHub2D(tr, ms, new Point2d(Ltot, 0), new Vector2d(-1, 0), r1, rh1, Ls1);
                Ctn2DLine(tr, ms, Ls1, -rBody, Ltot - Ls1, -rBody, 0);
                Ctn2DLine(tr, ms, Ls1, rBody, xm - rh2, rBody, 0);
                Ctn2DLine(tr, ms, xm + rh2, rBody, Ltot - Ls1, rBody, 0);
                AddPprHub2D(tr, ms, new Point2d(xm, rBody + Ls2), new Vector2d(0, -1), r2, rh2, Ls2);

                AddPprHub3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r1, rh1, Ls1, e1);
                AddHollowFrustum3D(tr, ms, new Point3d(Ls1 - 1, 0, 0), new Point3d(Ltot - Ls1 + 1, 0, 0), rBody, rBody, e1, 3);
                AddPprHub3D(tr, ms, new Point3d(Ltot, 0, 0), new Vector3d(-1, 0, 0), r1, rh1, Ls1, e1);
                AddHollowFrustum3D(tr, ms, new Point3d(xm, 0, 0), new Point3d(xm, rBody + 2, 0), r2 * 1.18, r2 * 1.18, e2, 3);
                AddPprHub3D(tr, ms, new Point3d(xm, rBody + Ls2, 0), new Vector3d(0, -1, 0), r2, rh2, Ls2, e2);
            }
            else if (k == "PPR_COUPLING" || k == "PPR_RED")
            {
                double e1 = Math.Max(2.8, d1 / 6.5);
                double e2 = Math.Max(2.5, d2 / 6.5);
                double rh1 = r1 * 1.34 + 1.2;
                double rh2 = r2 * 1.34 + 1.2;
                double Ls1 = Math.Max(16.0, d1 * 0.52 + 6.0);
                double Ls2 = Math.Max(15.0, d2 * 0.52 + 6.0);
                double Lt = (k == "PPR_COUPLING") ? Math.Max(6.0, d1 * 0.14) : Math.Max(14.0, (d1 - d2) * 0.65 + 10.0);

                AddPprHub2D(tr, ms, new Point2d(0, 0), new Vector2d(1, 0), r1, rh1, Ls1);
                Ctn2DLine(tr, ms, Ls1, -rh1 * 0.90, Ls1 + Lt, -rh2 * 0.94, 0);
                Ctn2DLine(tr, ms, Ls1, rh1 * 0.90, Ls1 + Lt, rh2 * 0.94, 0);
                AddPprHub2D(tr, ms, new Point2d(Ls1 + Lt + Ls2, 0), new Vector2d(-1, 0), r2, rh2, Ls2);

                AddPprHub3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r1, rh1, Ls1, e1);
                AddHollowFrustum3D(tr, ms, new Point3d(Ls1 - 1, 0, 0), new Point3d(Ls1 + Lt + 1, 0, 0), rh1 * 0.90, rh2 * 0.94, (e1 + e2) * 0.5, 3);
                AddPprHub3D(tr, ms, new Point3d(Ls1 + Lt + Ls2, 0, 0), new Vector3d(-1, 0, 0), r2, rh2, Ls2, e2);
            }
            else if (k == "PPR_UNION")
            {
                double e = Math.Max(2.8, d1 / 6.5);
                double rh = r1 * 1.34 + 1.2;
                double rn = rh * 1.52 + 4.0;
                double Ls = Math.Max(16.0, d1 * 0.50 + 6.0);
                double nutL = Math.Max(18.0, d1 * 0.55 + 8.0);
                double Ltot = 2.0 * Ls + nutL + 8.0;

                AddPprHub2D(tr, ms, new Point2d(0, 0), new Vector2d(1, 0), r1, rh, Ls);
                Ctn2DRect(tr, ms, Ls, -rn * 0.84, 4.0, 2.0 * rn * 0.84, 250);
                Ctn2DRect(tr, ms, Ls + 4.0, -rn, nutL, 2.0 * rn, 0);
                Ctn2DRect(tr, ms, Ls + 4.0 + nutL, -rn * 0.84, 4.0, 2.0 * rn * 0.84, 0);
                AddPprHub2D(tr, ms, new Point2d(Ltot, 0), new Vector2d(-1, 0), r1, rh, Ls);

                AddPprHub3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r1, rh, Ls, e);
                AddHollowFrustum3D(tr, ms, new Point3d(Ls, 0, 0), new Point3d(Ls + 4.0, 0, 0), rn * 0.84, rn * 0.84, e + 2, 250);
                AddPolygonPrism3D(tr, ms, new Point3d(Ls + 4.0, 0, 0), new Point3d(Ls + 4.0 + nutL, 0, 0), rn, 8, r1 - e * 0.7, 3);
                AddHollowFrustum3D(tr, ms, new Point3d(Ls + 4.0 + nutL, 0, 0), new Point3d(Ls + 8.0 + nutL, 0, 0), rn * 0.84, rn * 0.84, e + 2, 3);
                AddPprHub3D(tr, ms, new Point3d(Ltot, 0, 0), new Vector3d(-1, 0, 0), r1, rh, Ls, e);
            }
            else if (k == "PPR_ELBOW90_FT" || k == "PPR_SOCKET_FT" || k == "PPR_SOCKET_MT")
            {
                double e = Math.Max(2.8, d1 / 6.5);
                double rh = r1 * 1.34 + 1.2;
                double Ls = Math.Max(16.0, d1 * 0.52 + 6.0);
                double rTh = Math.Max(10.5, (s.NominalDn > 0 ? s.NominalDn * 0.65 + 4.0 : r1 * 0.85));

                if (k == "PPR_ELBOW90_FT")
                {
                    double R = Math.Max(r1 * 1.30, 24.0);
                    double bossL = Math.Max(22.0, d1 * 0.85);
                    AddPprHub2D(tr, ms, new Point2d(0, 0), new Vector2d(1, 0), r1, rh, Ls);
                    Ctn2DArc(tr, ms, new Point3d(Ls, R, 0), Math.Max(3.0, R - rh * 0.85), -Math.PI * 0.5, 0, 0);
                    Ctn2DArc(tr, ms, new Point3d(Ls, R, 0), R + rh * 0.85, -Math.PI * 0.5, 0, 0);
                    Ctn2DRect(tr, ms, Ls + R - rh * 1.65, R + 3.0, 2.0 * rh * 1.65, 5.0, 0);
                    Ctn2DRect(tr, ms, Ls + R - rh * 1.12, R, 2.0 * rh * 1.12, bossL, 0);
                    Ctn2DRect(tr, ms, Ls + R - rh * 1.16, R + bossL - 5.5, 2.0 * rh * 1.16, 5.5, 8);
                    Ctn2DRect(tr, ms, Ls + R - rTh, R + bossL * 0.35, 2.0 * rTh, bossL * 0.65, 40);

                    AddPprHub3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r1, rh, Ls, e);
                    AddSegmentedHollowBendXY3D(tr, ms, new Point3d(Ls, R, 0), R, rh * 0.85, e, -Math.PI * 0.5, 0, 3, false);
                    AddBox3D(tr, ms, rh * 3.2, 6.0, 5.0, new Point3d(Ls + R, R + 5.5, -rh * 0.82), 3);
                    AddHollowFrustum3D(tr, ms, new Point3d(Ls + R, R, 0), new Point3d(Ls + R, R + bossL - 5.0, 0), rh * 1.12, rh * 1.12, e + 2.0, 3);
                    AddHollowFrustum3D(tr, ms, new Point3d(Ls + R, R + bossL - 5.5, 0), new Point3d(Ls + R, R + bossL, 0), rh * 1.17, rh * 1.17, 3.0, 8);
                    AddPolygonPrism3D(tr, ms, new Point3d(Ls + R, R + bossL * 0.40, 0), new Point3d(Ls + R, R + bossL + 0.5, 0), rTh * 1.05, 8, rTh * 0.72, 40);
                }
                else if (k == "PPR_SOCKET_FT")
                {
                    double bossL = Math.Max(20.0, d1 * 0.75);
                    AddPprHub2D(tr, ms, new Point2d(0, 0), new Vector2d(1, 0), r1, rh, Ls);
                    Ctn2DRect(tr, ms, Ls, -rh * 1.12, bossL, 2.0 * rh * 1.12, 0);
                    Ctn2DRect(tr, ms, Ls + bossL - 5.5, -rh * 1.16, 5.5, 2.0 * rh * 1.16, 8);
                    Ctn2DRect(tr, ms, Ls + bossL * 0.30, -rTh, bossL * 0.70, 2.0 * rTh, 40);

                    AddPprHub3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r1, rh, Ls, e);
                    AddHollowFrustum3D(tr, ms, new Point3d(Ls, 0, 0), new Point3d(Ls + bossL - 5.0, 0, 0), rh * 1.12, rh * 1.12, e + 2.0, 3);
                    AddHollowFrustum3D(tr, ms, new Point3d(Ls + bossL - 5.5, 0, 0), new Point3d(Ls + bossL, 0, 0), rh * 1.17, rh * 1.17, 3.0, 8);
                    AddPolygonPrism3D(tr, ms, new Point3d(Ls + bossL * 0.35, 0, 0), new Point3d(Ls + bossL + 0.5, 0, 0), rTh * 1.05, 8, rTh * 0.72, 40);
                }
                else // PPR_SOCKET_MT (Ren ngoài đồng côn BSPT + cổ lục giác)
                {
                    double hexL = Math.Max(10.0, d1 * 0.38);
                    double thL = Math.Max(18.0, d1 * 0.68);
                    AddPprHub2D(tr, ms, new Point2d(0, 0), new Vector2d(1, 0), r1, rh, Ls);
                    Ctn2DRect(tr, ms, Ls, -rh * 1.12, hexL, 2.0 * rh * 1.12, 40);
                    Ctn2DLine(tr, ms, Ls + hexL, -rTh, Ls + hexL + thL, -rTh * 0.93, 40);
                    Ctn2DLine(tr, ms, Ls + hexL, rTh, Ls + hexL + thL, rTh * 0.93, 40);
                    Ctn2DLine(tr, ms, Ls + hexL + thL, -rTh * 0.93, Ls + hexL + thL, rTh * 0.93, 40);
                    for (int ri = 1; ri <= 6; ri++)
                    {
                        double tx = Ls + hexL + thL * (ri / 7.0);
                        Ctn2DLine(tr, ms, tx, -rTh * 0.95, tx, rTh * 0.95, 2);
                    }

                    AddPprHub3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r1, rh, Ls, e);
                    AddPolygonPrism3D(tr, ms, new Point3d(Ls, 0, 0), new Point3d(Ls + hexL, 0, 0), rh * 1.14, 6, rTh * 0.68, 40);
                    int nRings = 7;
                    double stepT = thL / nRings;
                    for (int ri = 0; ri < nRings; ri++)
                    {
                        double x0 = Ls + hexL + ri * stepT;
                        double rt = rTh * (1.0 - 0.01 * ri);
                        AddHollowFrustum3D(tr, ms, new Point3d(x0, 0, 0), new Point3d(x0 + stepT * 0.52, 0, 0), rt * 0.92, rt, rt * 0.32, 40);
                        AddHollowFrustum3D(tr, ms, new Point3d(x0 + stepT * 0.52, 0, 0), new Point3d(x0 + stepT, 0, 0), rt, rt * 0.92, rt * 0.32, 42);
                    }
                }
            }
            else if (k == "PPR_CROSSOVER")
            {
                double e = Math.Max(2.5, d1 / 6.5);
                double rh = r1 * 1.34 + 1.2;
                double Ls = Math.Max(16.0, d1 * 0.55 + 6.0);
                double span = Math.Max(130.0, d1 * 5.2);
                double hArch = Math.Max(38.0, d1 * 1.65);

                AddPprHub2D(tr, ms, new Point2d(0, 0), new Vector2d(1, 0), r1, rh, Ls);
                AddPprHub2D(tr, ms, new Point2d(2.0 * Ls + span, 0), new Vector2d(-1, 0), r1, rh, Ls);
                int nSeg = 14;
                for (int i = 0; i < nSeg; i++)
                {
                    double t0 = i / (double)nSeg, t1 = (i + 1) / (double)nSeg;
                    double x0 = Ls + span * t0, x1 = Ls + span * t1;
                    double z0 = hArch * Math.Sin(Math.PI * t0);
                    double z1 = hArch * Math.Sin(Math.PI * t1);
                    Ctn2DLine(tr, ms, x0, z0 + r1, x1, z1 + r1, 0);
                    Ctn2DLine(tr, ms, x0, z0 - r1, x1, z1 - r1, 0);
                    AddHollowFrustum3D(tr, ms, new Point3d(x0, 0, z0), new Point3d(x1, 0, z1), r1, r1, e, 3);
                }
                AddPprHub3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r1, rh, Ls, e);
                AddPprHub3D(tr, ms, new Point3d(2.0 * Ls + span, 0, 0), new Vector3d(-1, 0, 0), r1, rh, Ls, e);
            }

            // -----------------------------------------------------------------
            // 3. NHÓM VAN BI, VAN 1 CHIỀU, NỐI MỀM & PHỤ KIỆN TRẠM LOD 400
            // -----------------------------------------------------------------
            else
            {
                BuildValveAndStationLod400(tr, ms, s, k, d1, r1);
            }
        }

        private static void BuildValveAndStationLod400(Transaction tr, BlockTableRecord ms, PlumbingLod400BlockSpec s, string k, double d, double r)
        {
            bool isFlanged = k.EndsWith("_FL") || k == "CHECK_WAFER" || k == "VALVE_BUTTERFLY" ||
                             k == "FOOTVALVE" || k == "FLANGE_ADAPTER" || (k == "VALVE_PRV" && s.NominalDn >= 50);
            double rf = r * 1.72 + 18.0;
            double tf = Math.Max(9.0, r * 0.24 + 5.0);
            double hexL = Math.Max(13.0, r * 0.65 + 4.0);
            double eWall = Math.Max(2.5, r * 0.18);

            if (k == "VALVE_BALL_TH" || k == "VALVE_BALL_PPR" || k == "VALVE_BALL_FL")
            {
                double L = isFlanged ? Math.Max(115.0, d * 1.65 + 45.0) : Math.Max(68.0, d * 2.15 + 16.0);
                double xm = L * 0.5;
                if (isFlanged)
                {
                    AddFlangeLod400_2D(tr, ms, 0, r, rf, tf, 1);
                    AddFlangeLod400_2D(tr, ms, L, r, rf, tf, -1);
                    AddFlangeLod400_3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, false, 5);
                    AddFlangeLod400_3D(tr, ms, new Point3d(L, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, true, 5);
                    AddFlangeLod400_3D(tr, ms, new Point3d(L * 0.44, 0, 0), new Vector3d(1, 0, 0), r * 1.12, r * 1.56, 6.0, false, 5);
                }
                else if (k == "VALVE_BALL_PPR")
                {
                    Ctn2DRect(tr, ms, 0, -r * 1.48, hexL, 2.0 * r * 1.48, 0);
                    Ctn2DRect(tr, ms, L - hexL, -r * 1.48, hexL, 2.0 * r * 1.48, 0);
                    AddPolygonPrism3D(tr, ms, new Point3d(0, 0, 0), new Point3d(hexL, 0, 0), r * 1.50, 8, r * 0.72, 3);
                    AddPolygonPrism3D(tr, ms, new Point3d(L - hexL, 0, 0), new Point3d(L, 0, 0), r * 1.50, 8, r * 0.72, 3);
                }
                else
                {
                    Ctn2DRect(tr, ms, 0, -r * 1.18, hexL, 2.0 * r * 1.18, 40);
                    Ctn2DRect(tr, ms, L - hexL, -r * 1.18, hexL, 2.0 * r * 1.18, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(0, 0, 0), new Point3d(hexL, 0, 0), r * 1.22, 6, r * 0.76, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(L - hexL, 0, 0), new Point3d(L, 0, 0), r * 1.22, 6, r * 0.76, 40);
                }

                double xIn = isFlanged ? tf : hexL;
                // 2D ISO Ball Valve triangles + ball + gland + cranked lever
                Ctn2DLine(tr, ms, xIn, -r * 1.15, xm - r * 0.45, 0, 0);
                Ctn2DLine(tr, ms, xIn, r * 1.15, xm - r * 0.45, 0, 0);
                Ctn2DLine(tr, ms, xIn, -r * 1.15, xIn, r * 1.15, 0);
                Ctn2DLine(tr, ms, L - xIn, -r * 1.15, xm + r * 0.45, 0, 0);
                Ctn2DLine(tr, ms, L - xIn, r * 1.15, xm + r * 0.45, 0, 0);
                Ctn2DLine(tr, ms, L - xIn, -r * 1.15, L - xIn, r * 1.15, 0);
                Ctn2DCircle(tr, ms, new Point3d(xm, 0, 0), r * 0.48, 0);
                Ctn2DRect(tr, ms, xm - r * 0.28, r * 0.48, r * 0.56, r * 0.42, 8);
                Ctn2DRect(tr, ms, xm - r * 0.15, r * 0.90 + r * 0.45, L * 0.52, Math.Max(4.0, r * 0.22), 1);
                Ctn2DLine(tr, ms, xm, r * 0.90, xm + r * 0.25, r * 1.35, 1);

                short bodyAci = isFlanged ? (short)5 : (k == "VALVE_BALL_PPR" ? (short)3 : (short)40);
                AddHollowFrustum3D(tr, ms, new Point3d(xIn, 0, 0), new Point3d(L - xIn, 0, 0), r * 1.04, r * 1.04, eWall, bodyAci);
                AddSphere3D(tr, ms, new Point3d(xm, 0, 0), r * 1.42, bodyAci);
                AddSphere3D(tr, ms, new Point3d(xm, 0, 0), r * 0.78, 8); // Bi inox sáng trong lòng van
                AddBox3D(tr, ms, r * 0.9, r * 0.9, r * 0.3, new Point3d(xm, 0, r * 1.38), bodyAci);
                AddPolygonPrism3D(tr, ms, new Point3d(xm, 0, r * 1.48), new Point3d(xm, 0, r * 1.85), r * 0.42, 6, 0.0, 40);
                AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, r * 1.85), new Point3d(xm, 0, r * 2.30), r * 0.26, r * 0.26, 8);
                AddBox3D(tr, ms, r * 0.65, r * 0.45, r * 0.45, new Point3d(xm + r * 0.45, 0, r * 2.42), 8);
                double levL = Math.Max(46.0, L * 0.55);
                AddBox3D(tr, ms, levL, Math.Max(6.0, r * 0.48), Math.Max(3.5, r * 0.22), new Point3d(xm + r * 0.45 + levL * 0.46, 0, r * 2.62), 1);
            }
            else if (k == "VALVE_BALL_UPVC")
            {
                // VAN CẦU (VAN BI) NHỰA uPVC BÌNH MINH: 2 đầu dán keo bát giác xám ghi + thân bầu tròn + tay vặn chữ T xanh dương
                double L = Math.Max(78.0, d * 2.35 + 18.0);
                double xm = L * 0.5;
                double sockL = Math.Max(20.0, L * 0.27);
                double rOct = r * 1.32 + 2.0;
                double rBody = r * 1.66 + 3.0;
                double handleL = Math.Max(58.0, L * 0.88);
                double handleW = Math.Max(11.0, r * 0.65);

                // 2D CAD Mặt bằng chuẩn van nhựa uPVC + tay chữ T xanh dương (ACI 5)
                Ctn2DRect(tr, ms, 0, -rOct, sockL, 2.0 * rOct, 0);
                Ctn2DRect(tr, ms, L - sockL, -rOct, sockL, 2.0 * rOct, 0);
                Ctn2DLine(tr, ms, 0, -rOct * 0.55, sockL, -rOct * 0.55, 8);
                Ctn2DLine(tr, ms, 0, rOct * 0.55, sockL, rOct * 0.55, 8);
                Ctn2DLine(tr, ms, L - sockL, -rOct * 0.55, L, -rOct * 0.55, 8);
                Ctn2DLine(tr, ms, L - sockL, rOct * 0.55, L, rOct * 0.55, 8);
                Ctn2DRect(tr, ms, sockL, -rBody, L - 2.0 * sockL, 2.0 * rBody, 0);
                Ctn2DRect(tr, ms, xm - handleL * 0.5, -handleW * 0.5, handleL, handleW, 5);
                Ctn2DCircle(tr, ms, new Point3d(xm, 0, 0), Math.Max(5.5, r * 0.45), 5);

                // 3D Hollow Solid3d LOD 400 (thân xám ghi ACI 8 + tay vặn chữ T xanh dương ACI 5)
                AddPolygonPrism3D(tr, ms, new Point3d(0, 0, 0), new Point3d(sockL, 0, 0), rOct, 8, r * 0.90, 8);
                AddPolygonPrism3D(tr, ms, new Point3d(L - sockL, 0, 0), new Point3d(L, 0, 0), rOct, 8, r * 0.90, 8);
                AddHollowFrustum3D(tr, ms, new Point3d(sockL - 1.5, 0, 0), new Point3d(sockL + 5.0, 0, 0), rOct, rBody, rOct - r * 0.85, 8);
                AddHollowFrustum3D(tr, ms, new Point3d(sockL + 5.0, 0, 0), new Point3d(L - sockL - 5.0, 0, 0), rBody, rBody, rBody - r * 0.85, 8);
                AddHollowFrustum3D(tr, ms, new Point3d(L - sockL - 5.0, 0, 0), new Point3d(L - sockL + 1.5, 0, 0), rBody, rOct, rOct - r * 0.85, 8);
                AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, rBody * 0.85), new Point3d(xm, 0, rBody + r * 0.45 + 6.0), r * 0.62, r * 0.58, 8);
                AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, rBody + r * 0.45 + 6.0), new Point3d(xm, 0, rBody + r * 0.95 + 10.0), r * 0.52, r * 0.52, 5);
                AddBox3D(tr, ms, handleL, handleW, Math.Max(8.0, r * 0.48), new Point3d(xm, 0, rBody + r * 1.15 + 12.0), 5);
            }
            else if (k == "CHECK_SWING_TH" || k == "CHECK_SWING_FL")
            {
                double L = isFlanged ? Math.Max(130.0, d * 1.85 + 50.0) : Math.Max(72.0, d * 2.25 + 16.0);
                double xm = L * 0.5;
                double xIn = isFlanged ? tf : hexL;
                short bodyAci = isFlanged ? (short)5 : (short)40;

                if (isFlanged)
                {
                    AddFlangeLod400_2D(tr, ms, 0, r, rf, tf, 1);
                    AddFlangeLod400_2D(tr, ms, L, r, rf, tf, -1);
                    AddFlangeLod400_3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, false, 5);
                    AddFlangeLod400_3D(tr, ms, new Point3d(L, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, true, 5);
                }
                else
                {
                    Ctn2DRect(tr, ms, 0, -r * 1.18, hexL, 2.0 * r * 1.18, 40);
                    Ctn2DRect(tr, ms, L - hexL, -r * 1.18, hexL, 2.0 * r * 1.18, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(0, 0, 0), new Point3d(hexL, 0, 0), r * 1.22, 6, r * 0.76, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(L - hexL, 0, 0), new Point3d(L, 0, 0), r * 1.22, 6, r * 0.76, 40);
                }

                // 2D Swing check body + bolted bonnet + hinge dot + flapper + directional arrow (+X)
                Ctn2DRect(tr, ms, xIn, -r * 1.14, L - 2.0 * xIn, 2.0 * r * 1.14, 0);
                Ctn2DRect(tr, ms, xm - r * 0.95, r * 1.14, 2.0 * r * 0.95, r * 0.45, 0);
                Ctn2DRect(tr, ms, xm - r * 1.20, r * 1.59, 2.0 * r * 1.20, r * 0.32, 0);
                Ctn2DCircle(tr, ms, new Point3d(xIn + (L - 2 * xIn) * 0.22, r * 1.0, 0), Math.Max(2.0, r * 0.16), 40);
                Ctn2DLine(tr, ms, xIn + (L - 2 * xIn) * 0.22, r * 1.0, L - xIn - (L - 2 * xIn) * 0.20, -r * 1.0, 40);
                DrawFlowArrow2D(tr, ms, xm - L * 0.18, xm + L * 0.20, 0, Math.Max(4.0, r * 0.32));

                // 3D Bulbous body + 6-bolt bonnet + hinge boss + 3D embossed arrow
                AddHollowFrustum3D(tr, ms, new Point3d(xIn, 0, 0), new Point3d(L - xIn, 0, 0), r * 1.04, r * 1.04, eWall, bodyAci);
                AddSphere3D(tr, ms, new Point3d(xm, 0, r * 0.15), r * 1.46, bodyAci);
                AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, r * 1.10), new Point3d(xm, 0, r * 1.85), r * 0.96, r * 0.96, bodyAci);
                if (isFlanged)
                {
                    AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, r * 1.85), new Point3d(xm, 0, r * 2.16), r * 1.28, r * 1.28, 5);
                    for (int bi = 0; bi < 6; bi++)
                    {
                        double th = 2.0 * Math.PI * bi / 6.0;
                        double bx = xm + r * 1.02 * Math.Cos(th), by = r * 1.02 * Math.Sin(th);
                        AddPolygonPrism3D(tr, ms, new Point3d(bx, by, r * 2.16), new Point3d(bx, by, r * 2.38), Math.Max(2.2, r * 0.14), 6, 0.0, 8);
                    }
                }
                else
                {
                    AddPolygonPrism3D(tr, ms, new Point3d(xm, 0, r * 1.85), new Point3d(xm, 0, r * 2.22), r * 1.15, 6, 0.0, 40);
                }
                AddSolidFrustum3D(tr, ms, new Point3d(L * 0.36, -r * 1.45, r * 0.72), new Point3d(L * 0.36, r * 1.45, r * 0.72), Math.Max(3.0, r * 0.28), Math.Max(3.0, r * 0.28), 40);
                AddEmbossedArrow3D(tr, ms, xm, -r * 1.48, 0, Math.Max(18.0, L * 0.24));
            }
            else if (k == "CHECK_SPRING_TH" || k == "CHECK_WAFER")
            {
                double L = (k == "CHECK_WAFER") ? Math.Max(42.0, d * 0.55 + 16.0) : Math.Max(64.0, d * 2.0 + 14.0);
                double xm = L * 0.5;
                if (k == "CHECK_WAFER")
                {
                    double rBody = r * 1.38 + 8.0;
                    Ctn2DRect(tr, ms, 0, -rBody, L, 2.0 * rBody, 0);
                    Ctn2DRect(tr, ms, L * 0.3, rBody, L * 0.4, 14.0, 8);
                    DrawFlowArrow2D(tr, ms, L * 0.18, L * 0.82, 0, Math.Max(4.0, r * 0.28));

                    AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(L, 0, 0), rBody, rBody, rBody - r * 0.84, 5);
                    AddBox3D(tr, ms, L * 0.45, 16.0, 18.0, new Point3d(xm, 0, rBody + 8.0), 8);
                    AddEmbossedArrow3D(tr, ms, xm, -rBody - 1.0, 0, Math.Max(14.0, L * 0.55));
                }
                else
                {
                    Ctn2DRect(tr, ms, 0, -r * 1.15, hexL, 2.0 * r * 1.15, 40);
                    Ctn2DRect(tr, ms, hexL, -r * 1.35, L - 2.0 * hexL, 2.0 * r * 1.35, 0);
                    Ctn2DLine(tr, ms, L * 0.48, -r * 1.35, L * 0.48, r * 1.35, 40);
                    Ctn2DRect(tr, ms, L - hexL, -r * 1.15, hexL, 2.0 * r * 1.15, 40);
                    Ctn2DLine(tr, ms, hexL + 6, -r * 0.9, hexL + 6, r * 0.9, 0);
                    DrawFlowArrow2D(tr, ms, hexL + 8, L - hexL - 4, 0, Math.Max(3.5, r * 0.28));

                    AddPolygonPrism3D(tr, ms, new Point3d(0, 0, 0), new Point3d(hexL, 0, 0), r * 1.18, 6, r * 0.76, 40);
                    AddHollowFrustum3D(tr, ms, new Point3d(hexL, 0, 0), new Point3d(L * 0.46, 0, 0), r * 1.35, r * 1.38, eWall + 2.0, 40);
                    AddHollowFrustum3D(tr, ms, new Point3d(L * 0.46, 0, 0), new Point3d(L * 0.52, 0, 0), r * 1.44, r * 1.44, eWall + 2.5, 42);
                    AddHollowFrustum3D(tr, ms, new Point3d(L * 0.52, 0, 0), new Point3d(L - hexL, 0, 0), r * 1.38, r * 1.35, eWall + 2.0, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(L - hexL, 0, 0), new Point3d(L, 0, 0), r * 1.18, 6, r * 0.76, 40);
                    AddEmbossedArrow3D(tr, ms, xm, -r * 1.40, 0, Math.Max(14.0, L * 0.28));
                }
            }
            else if (k == "FLEX_RUBBER_FL")
            {
                double L = Math.Max(115.0, d * 1.25 + 65.0);
                double xm = L * 0.5;
                AddFlangeLod400_2D(tr, ms, 0, r, rf, tf, 1);
                AddFlangeLod400_2D(tr, ms, L, r, rf, tf, -1);

                // 2D Twin-sphere EPDM curves + center root ring + 2 control tie-rods
                double spanB = (L - 2.0 * tf) * 0.5;
                Ctn2DArc(tr, ms, new Point3d(tf + spanB * 0.5, r * 0.85, 0), spanB * 0.54, 0.15, Math.PI - 0.15, 0);
                Ctn2DArc(tr, ms, new Point3d(tf + spanB * 1.5, r * 0.85, 0), spanB * 0.54, 0.15, Math.PI - 0.15, 0);
                Ctn2DArc(tr, ms, new Point3d(tf + spanB * 0.5, -r * 0.85, 0), spanB * 0.54, Math.PI + 0.15, 2.0 * Math.PI - 0.15, 0);
                Ctn2DArc(tr, ms, new Point3d(tf + spanB * 1.5, -r * 0.85, 0), spanB * 0.54, Math.PI + 0.15, 2.0 * Math.PI - 0.15, 0);
                Ctn2DRect(tr, ms, xm - 3.0, -r * 1.12, 6.0, 2.0 * r * 1.12, 1);
                Ctn2DLine(tr, ms, -6.0, rf + 5.0, L + 6.0, rf + 5.0, 8);
                Ctn2DLine(tr, ms, -6.0, -(rf + 5.0), L + 6.0, -(rf + 5.0), 8);

                AddFlangeLod400_3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, false, 8);
                AddHollowFrustum3D(tr, ms, new Point3d(tf, 0, 0), new Point3d(tf + 6.0, 0, 0), r * 1.24, r * 1.24, eWall + 1.5, 8);
                AddSphere3D(tr, ms, new Point3d(tf + spanB * 0.52, 0, 0), r * 1.45, 250);
                AddHollowFrustum3D(tr, ms, new Point3d(xm - 5.0, 0, 0), new Point3d(xm + 5.0, 0, 0), r * 1.16, r * 1.16, eWall + 1.5, 1);
                AddSphere3D(tr, ms, new Point3d(L - tf - spanB * 0.52, 0, 0), r * 1.45, 250);
                AddHollowFrustum3D(tr, ms, new Point3d(L - tf - 6.0, 0, 0), new Point3d(L - tf, 0, 0), r * 1.24, r * 1.24, eWall + 1.5, 8);
                AddFlangeLod400_3D(tr, ms, new Point3d(L, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, true, 8);

                // 2 Anti-pullout control tie-rods + end brackets + hex nuts
                for (int sgn = -1; sgn <= 1; sgn += 2)
                {
                    double zEar = sgn * (rf + 4.0);
                    AddBox3D(tr, ms, tf, 14.0, 12.0, new Point3d(tf * 0.5, 0, zEar - sgn * 3.0), 8);
                    AddBox3D(tr, ms, tf, 14.0, 12.0, new Point3d(L - tf * 0.5, 0, zEar - sgn * 3.0), 8);
                    AddSolidFrustum3D(tr, ms, new Point3d(-7.0, 0, zEar), new Point3d(L + 7.0, 0, zEar), 2.8, 2.8, 9);
                    AddPolygonPrism3D(tr, ms, new Point3d(-5.5, 0, zEar), new Point3d(-1.0, 0, zEar), 5.2, 6, 0.0, 8);
                    AddPolygonPrism3D(tr, ms, new Point3d(L + 1.0, 0, zEar), new Point3d(L + 5.5, 0, zEar), 5.2, 6, 0.0, 8);
                }
            }
            else if (k == "FLEX_INOX_TH" || k == "FLEX_INOX_FL")
            {
                double L = isFlanged ? Math.Max(170.0, d * 2.1 + 70.0) : Math.Max(160.0, d * 4.2 + 40.0);
                double xEnd = isFlanged ? tf : hexL;
                double ferrL = Math.Max(10.0, r * 0.65);

                if (isFlanged)
                {
                    AddFlangeLod400_2D(tr, ms, 0, r, rf, tf, 1);
                    AddFlangeLod400_2D(tr, ms, L, r, rf, tf, -1);
                    AddFlangeLod400_3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, false, 8);
                    AddFlangeLod400_3D(tr, ms, new Point3d(L, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, true, 8);
                }
                else
                {
                    Ctn2DRect(tr, ms, 0, -r * 1.42, hexL, 2.0 * r * 1.42, 40);
                    Ctn2DRect(tr, ms, L - hexL, -r * 1.42, hexL, 2.0 * r * 1.42, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(0, 0, 0), new Point3d(hexL, 0, 0), r * 1.45, 6, r * 0.76, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(L - hexL, 0, 0), new Point3d(L, 0, 0), r * 1.45, 6, r * 0.76, 40);
                }

                // Double-crimped ferrules + braided bellows
                Ctn2DRect(tr, ms, xEnd, -r * 1.18, ferrL, 2.0 * r * 1.18, 8);
                Ctn2DRect(tr, ms, L - xEnd - ferrL, -r * 1.18, ferrL, 2.0 * r * 1.18, 8);
                double xB0 = xEnd + ferrL, xB1 = L - xEnd - ferrL;
                Ctn2DRect(tr, ms, xB0, -r, xB1 - xB0, 2.0 * r, 0);
                int nCross = Math.Max(5, (int)((xB1 - xB0) / Math.Max(10.0, r * 0.85)));
                double dxC = (xB1 - xB0) / nCross;
                for (int ci = 0; ci < nCross; ci++)
                {
                    double xc = xB0 + ci * dxC;
                    Ctn2DLine(tr, ms, xc, -r, xc + dxC, r, 8);
                    Ctn2DLine(tr, ms, xc, r, xc + dxC, -r, 8);
                }

                AddHollowFrustum3D(tr, ms, new Point3d(xEnd, 0, 0), new Point3d(xB0, 0, 0), r * 1.20, r * 1.20, eWall, 9);
                AddHollowFrustum3D(tr, ms, new Point3d(xB1, 0, 0), new Point3d(L - xEnd, 0, 0), r * 1.20, r * 1.20, eWall, 9);
                int nWaves = Math.Max(8, Math.Min(18, nCross * 2));
                double wStep = (xB1 - xB0) / nWaves;
                for (int wi = 0; wi < nWaves; wi++)
                {
                    double wx = xB0 + wi * wStep;
                    AddHollowFrustum3D(tr, ms, new Point3d(wx, 0, 0), new Point3d(wx + wStep * 0.5, 0, 0), r * 1.06, r * 0.92, eWall * 0.7, 8);
                    AddHollowFrustum3D(tr, ms, new Point3d(wx + wStep * 0.5, 0, 0), new Point3d(wx + wStep, 0, 0), r * 0.92, r * 1.06, eWall * 0.7, 9);
                }
            }
            else if (k == "STRAINER_Y_TH" || k == "STRAINER_Y_FL")
            {
                double L = isFlanged ? Math.Max(150.0, d * 2.1 + 55.0) : Math.Max(82.0, d * 2.4 + 20.0);
                double xIn = isFlanged ? tf : hexL;
                short bodyAci = isFlanged ? (short)5 : (short)40;

                if (isFlanged)
                {
                    AddFlangeLod400_2D(tr, ms, 0, r, rf, tf, 1);
                    AddFlangeLod400_2D(tr, ms, L, r, rf, tf, -1);
                    AddFlangeLod400_3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, false, 5);
                    AddFlangeLod400_3D(tr, ms, new Point3d(L, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, true, 5);
                }
                else
                {
                    Ctn2DRect(tr, ms, 0, -r * 1.18, hexL, 2.0 * r * 1.18, 40);
                    Ctn2DRect(tr, ms, L - hexL, -r * 1.18, hexL, 2.0 * r * 1.18, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(0, 0, 0), new Point3d(hexL, 0, 0), r * 1.22, 6, r * 0.76, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(L - hexL, 0, 0), new Point3d(L, 0, 0), r * 1.22, 6, r * 0.76, 40);
                }

                // Clean trimmed 2D 45-deg Y-Strainer pocket + bolted cap + blow-off hex plug
                double ang = -Math.PI * 0.25;
                double tx = Math.Cos(ang), ty = Math.Sin(ang);
                double nx = -ty, ny = tx;
                double xp = L * 0.36;
                double pLen = Math.Max(36.0, L * 0.46);
                double rp = r * 0.90;
                double p1x = xp + tx * pLen, p1y = ty * pLen;
                double xl = Math.Max(xIn, (xp - nx * rp) + ((-r) - (-ny * rp)) * (tx / ty));
                double xr = Math.Min(L - xIn, (xp + nx * rp) + ((-r) - (ny * rp)) * (tx / ty));

                Ctn2DLine(tr, ms, xIn, r, L - xIn, r, 0);
                Ctn2DLine(tr, ms, xIn, -r, xl, -r, 0);
                Ctn2DLine(tr, ms, xr, -r, L - xIn, -r, 0);
                Ctn2DLine(tr, ms, xl, -r, p1x - nx * rp, p1y - ny * rp, 0);
                Ctn2DLine(tr, ms, xr, -r, p1x + nx * rp, p1y + ny * rp, 0);
                Ctn2DLine(tr, ms, p1x - nx * rp * 1.35, p1y - ny * rp * 1.35, p1x + nx * rp * 1.35, p1y + ny * rp * 1.35, 0);
                DrawFlowArrow2D(tr, ms, L * 0.56, L * 0.80, r * 0.35, Math.Max(3.5, r * 0.24));

                // 3D Main body + 45-deg downward pocket + bolted cover + brass blow-off drain plug
                AddHollowFrustum3D(tr, ms, new Point3d(xIn, 0, 0), new Point3d(L - xIn, 0, 0), r * 1.05, r * 1.05, eWall, bodyAci);
                Vector3d pDir = new Vector3d(Math.Cos(Math.PI * 0.25), 0, -Math.Sin(Math.PI * 0.25));
                Point3d pStart = new Point3d(xp, 0, 0);
                Point3d pEnd = pStart + pDir * pLen;
                AddHollowFrustum3D(tr, ms, pStart, pEnd, rp, rp, eWall, bodyAci);
                if (isFlanged)
                {
                    AddFlangeLod400_3D(tr, ms, pEnd, pDir, rp * 0.6, rp * 1.48, tf * 0.85, false, 5);
                    AddSolidFrustum3D(tr, ms, pEnd + pDir * (tf * 0.85), pEnd + pDir * (tf * 1.35), rp * 1.48, rp * 1.48, 5);
                    AddPolygonPrism3D(tr, ms, pEnd + pDir * (tf * 1.35), pEnd + pDir * (tf * 1.35 + Math.Max(8.0, r * 0.35)), Math.Max(5.0, r * 0.34), 6, 0.0, 40);
                }
                else
                {
                    AddPolygonPrism3D(tr, ms, pEnd, pEnd + pDir * Math.Max(9.0, r * 0.55), rp * 1.25, 6, 0.0, 40);
                    AddPolygonPrism3D(tr, ms, pEnd + pDir * Math.Max(9.0, r * 0.55), pEnd + pDir * Math.Max(15.0, r * 0.85), rp * 0.55, 6, 0.0, 42);
                }
                AddEmbossedArrow3D(tr, ms, L * 0.65, -r * 1.08, 0, Math.Max(14.0, L * 0.20));
            }
            else if (k == "VALVE_GATE_TH" || k == "VALVE_GATE_FL")
            {
                double L = isFlanged ? Math.Max(115.0, d * 1.35 + 55.0) : Math.Max(64.0, d * 1.9 + 16.0);
                double xm = L * 0.5;
                double xIn = isFlanged ? tf : hexL;
                short bodyAci = isFlanged ? (short)5 : (short)40;

                if (isFlanged)
                {
                    AddFlangeLod400_2D(tr, ms, 0, r, rf, tf, 1);
                    AddFlangeLod400_2D(tr, ms, L, r, rf, tf, -1);
                    AddFlangeLod400_3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, false, 5);
                    AddFlangeLod400_3D(tr, ms, new Point3d(L, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, true, 5);
                }
                else
                {
                    Ctn2DRect(tr, ms, 0, -r * 1.18, hexL, 2.0 * r * 1.18, 40);
                    Ctn2DRect(tr, ms, L - hexL, -r * 1.18, hexL, 2.0 * r * 1.18, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(0, 0, 0), new Point3d(hexL, 0, 0), r * 1.22, 6, r * 0.76, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(L - hexL, 0, 0), new Point3d(L, 0, 0), r * 1.22, 6, r * 0.76, 40);
                }

                double rWheel = Math.Max(22.0, r * 1.25 + 8.0);
                Ctn2DLine(tr, ms, xIn, -r * 1.18, xm, 0, 0);
                Ctn2DLine(tr, ms, xIn, r * 1.18, xm, 0, 0);
                Ctn2DLine(tr, ms, xIn, -r * 1.18, xIn, r * 1.18, 0);
                Ctn2DLine(tr, ms, L - xIn, -r * 1.18, xm, 0, 0);
                Ctn2DLine(tr, ms, L - xIn, r * 1.18, xm, 0, 0);
                Ctn2DLine(tr, ms, L - xIn, -r * 1.18, L - xIn, r * 1.18, 0);
                Ctn2DLine(tr, ms, xm, 0, xm, r * 1.9, 8);
                Ctn2DRect(tr, ms, xm - rWheel, r * 1.9, 2.0 * rWheel, Math.Max(4.0, r * 0.22), 1);

                AddHollowFrustum3D(tr, ms, new Point3d(xIn, 0, 0), new Point3d(L - xIn, 0, 0), r * 1.02, r * 1.02, eWall, bodyAci);
                AddBox3D(tr, ms, Math.Max(18.0, L * 0.34), r * 2.25, r * 2.55, new Point3d(xm, 0, r * 0.48), bodyAci);
                AddBox3D(tr, ms, Math.Max(24.0, L * 0.42), r * 2.48, 7.0, new Point3d(xm, 0, r * 1.82), bodyAci);
                AddPolygonPrism3D(tr, ms, new Point3d(xm, 0, r * 1.85), new Point3d(xm, 0, r * 2.45), Math.Max(6.0, r * 0.48), 6, 0.0, 40);
                AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, r * 2.45), new Point3d(xm, 0, r * 3.10), Math.Max(3.5, r * 0.22), Math.Max(3.5, r * 0.22), 8);
                // Spoked Red Handwheel + Top Brass Locknut
                AddSegmentedHollowBendXY3D(tr, ms, new Point3d(xm, 0, r * 3.10), rWheel, Math.Max(2.8, r * 0.16), 0.0, 0, 2.0 * Math.PI, 1, false);
                AddBox3D(tr, ms, 2.0 * rWheel, 4.5, 4.0, new Point3d(xm, 0, r * 3.10), 1);
                AddBox3D(tr, ms, 4.5, 2.0 * rWheel, 4.0, new Point3d(xm, 0, r * 3.10), 1);
                AddPolygonPrism3D(tr, ms, new Point3d(xm, 0, r * 3.10), new Point3d(xm, 0, r * 3.35), Math.Max(4.5, r * 0.28), 6, 0.0, 40);
            }
            else if (k == "VALVE_BUTTERFLY")
            {
                double L = Math.Max(44.0, d * 0.42 + 22.0);
                double xm = L * 0.5;
                double rBody = r * 1.36 + 10.0;

                Ctn2DRect(tr, ms, 0, -rBody, L, 2.0 * rBody, 0);
                Ctn2DLine(tr, ms, 0, -r * 0.9, L, r * 0.9, 40);
                Ctn2DCircle(tr, ms, new Point3d(xm, 0, 0), Math.Max(4.0, L * 0.22), 40);
                Ctn2DRect(tr, ms, xm - 4.0, rBody, Math.Max(70.0, r * 1.6), 6.0, 1);

                AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(L, 0, 0), rBody, rBody, rBody - r * 0.88, 5);
                // Internal butterfly disc slightly open at 20 deg + 4 alignment lugs
                Solid3d disc = new Solid3d();
                disc.CreateFrustum(4.5, r * 0.86, r * 0.86, r * 0.86);
                disc.TransformBy(Matrix3d.Rotation(Math.PI * 0.38, Vector3d.YAxis, Point3d.Origin));
                disc.TransformBy(Matrix3d.Displacement(new Vector3d(xm, 0, 0)));
                AppendLod400Solid(tr, ms, disc, 40);
                for (int li = 0; li < 4; li++)
                {
                    double th = Math.PI * 0.25 + li * Math.PI * 0.5;
                    AddHollowFrustum3D(tr, ms,
                        new Point3d(0, (rBody + 7.0) * Math.Cos(th), (rBody + 7.0) * Math.Sin(th)),
                        new Point3d(L, (rBody + 7.0) * Math.Cos(th), (rBody + 7.0) * Math.Sin(th)), 8.5, 8.5, 4.0, 5);
                }
                AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, rBody - 2), new Point3d(xm, 0, rBody + r * 0.95 + 24), Math.Max(8.0, r * 0.28), Math.Max(8.0, r * 0.28), 5);
                AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, rBody + r * 0.95 + 24), new Point3d(xm, 0, rBody + r * 0.95 + 29), Math.Max(22.0, r * 0.65), Math.Max(22.0, r * 0.65), 8);
                double levL = Math.Max(75.0, r * 1.8);
                AddBox3D(tr, ms, levL, 12.0, 6.5, new Point3d(xm + levL * 0.42, 0, rBody + r * 0.95 + 34), 1);
            }
            else if (k == "METER_WATER_TH" || k == "METER_WATER_FL")
            {
                double L = isFlanged ? Math.Max(155.0, d * 1.9 + 65.0) : Math.Max(115.0, d * 3.1 + 35.0);
                double xm = L * 0.5;
                double xIn = isFlanged ? tf : hexL;
                double rDial = Math.Max(26.0, r * 0.85 + 14.0);

                if (isFlanged)
                {
                    AddFlangeLod400_2D(tr, ms, 0, r, rf, tf, 1);
                    AddFlangeLod400_2D(tr, ms, L, r, rf, tf, -1);
                    AddFlangeLod400_3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, false, 5);
                    AddFlangeLod400_3D(tr, ms, new Point3d(L, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, true, 5);
                }
                else
                {
                    Ctn2DRect(tr, ms, 0, -r * 1.32, hexL, 2.0 * r * 1.32, 40);
                    Ctn2DRect(tr, ms, L - hexL, -r * 1.32, hexL, 2.0 * r * 1.32, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(0, 0, 0), new Point3d(hexL, 0, 0), r * 1.35, 6, r * 0.76, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(L - hexL, 0, 0), new Point3d(L, 0, 0), r * 1.35, 6, r * 0.76, 40);
                }

                Ctn2DRect(tr, ms, xIn, -r * 0.95, L - 2.0 * xIn, 2.0 * r * 0.95, 0);
                Ctn2DCircle(tr, ms, new Point3d(xm, 0, 0), rDial, 0);
                Ctn2DCircle(tr, ms, new Point3d(xm, 0, 0), rDial * 0.78, 40);
                Ctn2DRect(tr, ms, xm - rDial * 0.45, rDial * 0.15, rDial * 0.90, rDial * 0.26, 8);

                AddHollowFrustum3D(tr, ms, new Point3d(xIn, 0, 0), new Point3d(L - xIn, 0, 0), r, r, eWall, 5);
                AddSphere3D(tr, ms, new Point3d(xm, 0, 0), r * 1.28, 5);
                AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, r * 0.5), new Point3d(xm, 0, r * 1.55 + 14), rDial * 0.88, rDial * 0.94, 5);
                AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, r * 1.55 + 14), new Point3d(xm, 0, r * 1.55 + 22), rDial, rDial, 40);
                AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, r * 1.55 + 22), new Point3d(xm, 0, r * 1.55 + 24.5), rDial * 0.84, rDial * 0.84, 7);
                AddBox3D(tr, ms, rDial * 0.85, rDial * 0.28, 2.0, new Point3d(xm, rDial * 0.16, r * 1.55 + 25.2), 250);
                // 65-deg tilted protective flip-lid
                Point3d lidHinge = new Point3d(xm, rDial * 0.95, r * 1.55 + 22);
                Vector3d lidNormal = new Vector3d(0, 0.90, -0.42);
                Point3d lidCtr = lidHinge + new Vector3d(0, rDial * 0.42, rDial * 0.90);
                AddBox3D(tr, ms, 12.0, 8.0, 6.0, lidHinge, 40);
                AddSolidFrustum3D(tr, ms, lidCtr, lidCtr + lidNormal * 3.5, rDial * 0.96, rDial * 0.96, 5);
            }
            else if (k == "VALVE_PRV")
            {
                double L = Math.Max(125.0, d * 1.9 + 50.0);
                double xm = L * 0.5;
                double xIn = isFlanged ? tf : hexL;
                if (isFlanged)
                {
                    AddFlangeLod400_2D(tr, ms, 0, r, rf, tf, 1);
                    AddFlangeLod400_2D(tr, ms, L, r, rf, tf, -1);
                    AddFlangeLod400_3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, false, 5);
                    AddFlangeLod400_3D(tr, ms, new Point3d(L, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, true, 5);
                }
                else
                {
                    Ctn2DRect(tr, ms, 0, -r * 1.22, hexL, 2.0 * r * 1.22, 40);
                    Ctn2DRect(tr, ms, L - hexL, -r * 1.22, hexL, 2.0 * r * 1.22, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(0, 0, 0), new Point3d(hexL, 0, 0), r * 1.25, 6, r * 0.76, 40);
                    AddPolygonPrism3D(tr, ms, new Point3d(L - hexL, 0, 0), new Point3d(L, 0, 0), r * 1.25, 6, r * 0.76, 40);
                }
                Ctn2DLine(tr, ms, xIn, -r * 1.15, xm, 0, 0);
                Ctn2DLine(tr, ms, xIn, r * 1.15, xm, 0, 0);
                Ctn2DLine(tr, ms, L - xIn, -r * 1.15, xm, 0, 0);
                Ctn2DLine(tr, ms, L - xIn, r * 1.15, xm, 0, 0);
                Ctn2DCircle(tr, ms, new Point3d(xm, r * 1.45 + 16, 0), 15.0, 1);

                AddHollowFrustum3D(tr, ms, new Point3d(xIn, 0, 0), new Point3d(L - xIn, 0, 0), r * 1.05, r * 1.05, eWall, 5);
                AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, r * 0.4), new Point3d(xm, 0, r * 1.4 + 10), r * 1.55 + 8, r * 1.55 + 8, 5);
                AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, r * 1.4 + 10), new Point3d(xm, 0, r * 2.2 + 32), r * 1.1, r * 0.65, 5);
                AddPolygonPrism3D(tr, ms, new Point3d(xm, 0, r * 2.2 + 32), new Point3d(xm, 0, r * 2.2 + 46), 8.5, 6, 0.0, 40);
                // Side Pressure Gauge
                AddSolidFrustum3D(tr, ms, new Point3d(xm, 0, r * 0.7), new Point3d(xm, -(r * 1.55 + 16), r * 0.7), 4.5, 4.5, 40);
                AddSolidFrustum3D(tr, ms, new Point3d(xm, -(r * 1.55 + 18), r * 0.7 - 4), new Point3d(xm, -(r * 1.55 + 26), r * 0.7 - 4), 22.0, 22.0, 7);
            }
            else if (k == "VALVE_FLOAT")
            {
                double bodyL = Math.Max(55.0, d * 1.65 + 20.0);
                double armL = Math.Max(140.0, d * 3.4 + 65.0);
                double rBall = Math.Max(38.0, d * 0.95 + 18.0);

                Ctn2DRect(tr, ms, 0, -r * 1.25, hexL, 2.0 * r * 1.25, 40);
                Ctn2DRect(tr, ms, hexL, -r, bodyL - hexL, 2.0 * r, 0);
                Ctn2DLine(tr, ms, bodyL, 0, bodyL + armL, -rBall * 0.45, 8);
                Ctn2DCircle(tr, ms, new Point3d(bodyL + armL + rBall * 0.85, -rBall * 0.5, 0), rBall, 0);

                AddPolygonPrism3D(tr, ms, new Point3d(0, 0, 0), new Point3d(hexL, 0, 0), r * 1.28, 6, r * 0.76, 40);
                AddHollowFrustum3D(tr, ms, new Point3d(hexL, 0, 0), new Point3d(bodyL, 0, 0), r * 1.08, r * 1.08, eWall, 40);
                AddHollowFrustum3D(tr, ms, new Point3d(bodyL * 0.72, 0, 0), new Point3d(bodyL * 0.72, 0, -r * 1.9), r * 0.95, r * 0.95, eWall, 40);
                Point3d pPivot = new Point3d(bodyL, 0, r * 0.75);
                Point3d pBall = new Point3d(bodyL + armL, 0, -rBall * 0.45);
                AddSolidFrustum3D(tr, ms, pPivot, pBall, Math.Max(3.0, r * 0.14), Math.Max(3.0, r * 0.14), 8);
                AddSphere3D(tr, ms, pBall + new Vector3d(rBall * 0.78, 0, 0), rBall, 8);
            }
            else if (k == "VALVE_AIR")
            {
                double rChamber = Math.Max(32.0, r * 1.85 + 14.0);
                double hChamber = Math.Max(85.0, d * 2.4 + 45.0);
                Ctn2DCircle(tr, ms, new Point3d(0, 0, 0), rChamber, 0);
                Ctn2DCircle(tr, ms, new Point3d(0, 0, 0), r, 40);

                AddPolygonPrism3D(tr, ms, new Point3d(0, 0, 0), new Point3d(0, 0, hexL), r * 1.25, 6, r * 0.76, 40);
                AddSolidFrustum3D(tr, ms, new Point3d(0, 0, hexL), new Point3d(0, 0, hexL + hChamber), rChamber * 0.85, rChamber, 5);
                AddSolidFrustum3D(tr, ms, new Point3d(0, 0, hexL + hChamber), new Point3d(0, 0, hexL + hChamber + 9.0), rChamber * 1.15, rChamber * 1.15, 5);
                AddPolygonPrism3D(tr, ms, new Point3d(0, 0, hexL + hChamber + 9.0), new Point3d(0, 0, hexL + hChamber + 22.0), r * 0.85 + 6, 6, 0.0, 40);
            }
            else if (k == "FOOTVALVE")
            {
                double L = Math.Max(135.0, d * 1.85 + 55.0);
                double basketL = L * 0.48;
                AddFlangeLod400_2D(tr, ms, 0, r, rf, tf, 1);
                Ctn2DRect(tr, ms, tf, -r * 1.32, L - tf - basketL, 2.0 * r * 1.32, 0);
                Ctn2DRect(tr, ms, L - basketL, -r * 1.22, basketL, 2.0 * r * 1.12, 8);

                AddFlangeLod400_3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, false, 5);
                AddHollowFrustum3D(tr, ms, new Point3d(tf, 0, 0), new Point3d(L - basketL, 0, 0), r * 1.32, r * 1.36, eWall + 2.0, 5);
                int nRings = 6;
                double rStep = basketL / nRings;
                for (int ri = 0; ri < nRings; ri++)
                {
                    double rx = L - basketL + ri * rStep;
                    AddHollowFrustum3D(tr, ms, new Point3d(rx, 0, 0), new Point3d(rx + rStep * 0.65, 0, 0), r * 1.22, r * 1.16, 3.0, 8);
                }
                AddSolidFrustum3D(tr, ms, new Point3d(L - 5.0, 0, 0), new Point3d(L, 0, 0), r * 1.12, r * 0.95, 8);
            }
            else if (k == "FLANGE_ADAPTER")
            {
                double L = Math.Max(55.0, d * 0.72 + 24.0);
                AddFlangeLod400_2D(tr, ms, 0, r, rf, tf, 1);
                Ctn2DRect(tr, ms, tf, -r * 1.16, L - tf, 2.0 * r * 1.16, 0);

                AddFlangeLod400_3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, false, 5);
                AddHollowFrustum3D(tr, ms, new Point3d(tf, 0, 0), new Point3d(L, 0, 0), r * 1.18, r * 1.15, Math.Max(3.5, d / 9.0), 3);
            }
            else if (k.StartsWith("HDPE_") || k.StartsWith("GI_") || k.StartsWith("INOX_"))
            {
                bool isHdpe = k.StartsWith("HDPE_");
                bool isGi = k.StartsWith("GI_");
                bool isInox = k.StartsWith("INOX_");
                bool useFlange = (isGi || isInox) && s.NominalDn >= 65;
                short bodyAci = (short)(isHdpe ? 250 : (isGi ? 8 : 9));
                short hubAci = (short)(isHdpe ? (d <= 63 ? 5 : 251) : (isGi ? 9 : 7));
                double e = Math.Max(2.5, isHdpe ? d / 11.0 : (isGi ? Math.Max(3.0, d / 18.0) : Math.Max(2.0, d / 24.0)));
                double r2 = (s.D2 > 0 ? s.D2 : d) * 0.5;
                double rh = r * (isHdpe ? 1.28 : 1.24) + 1.5;
                double Ls = useFlange ? tf : Math.Max(18.0, d * 0.48 + 8.0);
                double R = Math.Max(r * 1.45, d * 0.80);

                if (k.EndsWith("_PIPE"))
                {
                    double L = s.L > 10.0 ? s.L : 1000.0;
                    Ctn2DRect(tr, ms, 0, -r, L, 2.0 * r, 0);
                    Ctn2DLine(tr, ms, -15, 0, L + 15, 0, 8);
                    if (isHdpe)
                    {
                        Ctn2DLine(tr, ms, 0, -r * 0.55, L, -r * 0.55, 5);
                        Ctn2DLine(tr, ms, 0, r * 0.55, L, r * 0.55, 5);
                    }
                    AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(L, 0, 0), r, r, e, bodyAci);
                }
                else if (k.EndsWith("_ELBOW90") || k.EndsWith("_ELBOW45"))
                {
                    bool is90 = k.EndsWith("_ELBOW90");
                    double ang = (is90 ? 90.0 : 45.0) * Math.PI / 180.0;
                    double ex = Ls + R * Math.Sin(ang), ey = R - R * Math.Cos(ang);
                    double tx = Math.Cos(ang), ty = Math.Sin(ang);
                    Ctn2DArc(tr, ms, new Point3d(Ls, R, 0), Math.Max(3.0, R - r), -Math.PI * 0.5, -Math.PI * 0.5 + ang, 0);
                    Ctn2DArc(tr, ms, new Point3d(Ls, R, 0), R + r, -Math.PI * 0.5, -Math.PI * 0.5 + ang, 0);
                    if (useFlange)
                    {
                        AddFlangeLod400_2D(tr, ms, 0, r, rf, tf, 1);
                        AddFlangeLod400_3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, false, hubAci);
                        AddFlangeLod400_3D(tr, ms, new Point3d(ex + tx * tf, ey + ty * tf, 0), new Vector3d(-tx, -ty, 0), r, rf, tf, false, hubAci);
                    }
                    else
                    {
                        Ctn2DRect(tr, ms, 0, -rh, Ls, 2.0 * rh, 0);
                        AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(Ls, 0, 0), rh, rh, e + 1.5, hubAci);
                        AddHollowFrustum3D(tr, ms, new Point3d(ex, ey, 0), new Point3d(ex + tx * Ls, ey + ty * Ls, 0), rh, rh, e + 1.5, hubAci);
                    }
                    AddSegmentedHollowBendXY3D(tr, ms, new Point3d(Ls, R, 0), R, r, e, -Math.PI * 0.5, -Math.PI * 0.5 + ang, bodyAci, false);
                }
                else if (k.EndsWith("_TEE") || k.EndsWith("_RED_TEE"))
                {
                    double Ltot = 2.0 * Ls + r2 * 2.4 + Math.Max(14.0, d * 0.22);
                    double xm = Ltot * 0.5;
                    double bH = r * 1.15 + Ls;
                    Ctn2DRect(tr, ms, 0, -r, Ltot, 2.0 * r, 0);
                    Ctn2DRect(tr, ms, xm - r2, r, 2.0 * r2, bH - r, 0);
                    Ctn2DLine(tr, ms, -12, 0, Ltot + 12, 0, 8);
                    Ctn2DLine(tr, ms, xm, -r - 8, xm, bH + 12, 8);
                    AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(Ltot, 0, 0), r, r, e, bodyAci);
                    AddHollowFrustum3D(tr, ms, new Point3d(xm, 0, 0), new Point3d(xm, bH, 0), r2, r2, e, bodyAci);
                    if (useFlange)
                    {
                        AddFlangeLod400_3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, false, hubAci);
                        AddFlangeLod400_3D(tr, ms, new Point3d(Ltot, 0, 0), new Vector3d(-1, 0, 0), r, rf, tf, false, hubAci);
                        AddFlangeLod400_3D(tr, ms, new Point3d(xm, bH, 0), new Vector3d(0, -1, 0), r2, r2 * 1.5 + 14.0, tf, false, hubAci);
                    }
                    else
                    {
                        AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(Ls, 0, 0), rh, rh, e + 1.5, hubAci);
                        AddHollowFrustum3D(tr, ms, new Point3d(Ltot - Ls, 0, 0), new Point3d(Ltot, 0, 0), rh, rh, e + 1.5, hubAci);
                        AddHollowFrustum3D(tr, ms, new Point3d(xm, bH - Ls, 0), new Point3d(xm, bH, 0), r2 * 1.26 + 1.5, r2 * 1.26 + 1.5, e + 1.5, hubAci);
                    }
                }
                else if (k.EndsWith("_RED"))
                {
                    double Lt = Math.Max(26.0, (d - (s.D2 > 0 ? s.D2 : d * 0.7)) * 1.1 + 18.0);
                    double Ltot = 2.0 * Ls + Lt;
                    Ctn2DRect(tr, ms, 0, -rh, Ls, 2.0 * rh, 0);
                    Ctn2DLine(tr, ms, Ls, -r, Ls + Lt, -r2, 0);
                    Ctn2DLine(tr, ms, Ls, r, Ls + Lt, r2, 0);
                    Ctn2DRect(tr, ms, Ls + Lt, -r2 * 1.24, Ls, 2.0 * r2 * 1.24, 0);
                    AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(Ls, 0, 0), rh, rh, e + 1.5, hubAci);
                    AddHollowFrustum3D(tr, ms, new Point3d(Ls, 0, 0), new Point3d(Ls + Lt, 0, 0), r, r2, e, bodyAci);
                    AddHollowFrustum3D(tr, ms, new Point3d(Ls + Lt, 0, 0), new Point3d(Ltot, 0, 0), r2 * 1.24 + 1.2, r2 * 1.24 + 1.2, e + 1.2, hubAci);
                }
                else if (k.EndsWith("_FLANGE"))
                {
                    double L = Math.Max(60.0, d * 0.75 + 26.0);
                    AddFlangeLod400_2D(tr, ms, 0, r, rf, tf, 1);
                    AddFlangeLod400_2D(tr, ms, tf + 4.0, r, rf, tf, 1);
                    Ctn2DRect(tr, ms, 2.0 * tf + 4.0, -r, L - 2.0 * tf - 4.0, 2.0 * r, 0);
                    AddFlangeLod400_3D(tr, ms, new Point3d(0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, false, hubAci);
                    AddFlangeLod400_3D(tr, ms, new Point3d(tf + 4.0, 0, 0), new Vector3d(1, 0, 0), r, rf, tf, true, hubAci);
                    AddHollowFrustum3D(tr, ms, new Point3d(2.0 * tf + 4.0, 0, 0), new Point3d(L, 0, 0), r, r, e, bodyAci);
                }
                else if (k.EndsWith("_UNION") || k.EndsWith("_COUPLING"))
                {
                    double Ltot = 2.0 * Ls + Math.Max(14.0, d * 0.35);
                    Ctn2DRect(tr, ms, 0, -rh, Ltot, 2.0 * rh, 0);
                    Ctn2DLine(tr, ms, -10, 0, Ltot + 10, 0, 8);
                    AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(Ls, 0, 0), rh, rh, e + 1.5, hubAci);
                    AddHollowFrustum3D(tr, ms, new Point3d(Ls, 0, 0), new Point3d(Ltot - Ls, 0, 0), rh * (k.EndsWith("_UNION") ? 1.18 : 0.96), rh * (k.EndsWith("_UNION") ? 1.18 : 0.96), e + 1.5, bodyAci);
                    AddHollowFrustum3D(tr, ms, new Point3d(Ltot - Ls, 0, 0), new Point3d(Ltot, 0, 0), rh, rh, e + 1.5, hubAci);
                }
                else // ENDCAP
                {
                    double Ltot = Ls + Math.Max(12.0, d * 0.25);
                    Ctn2DRect(tr, ms, 0, -rh, Ls, 2.0 * rh, 0);
                    Ctn2DRect(tr, ms, Ls, -r, Ltot - Ls, 2.0 * r, 0);
                    AddHollowFrustum3D(tr, ms, new Point3d(0, 0, 0), new Point3d(Ls, 0, 0), rh, rh, e + 1.5, hubAci);
                    AddSolidFrustum3D(tr, ms, new Point3d(Ls, 0, 0), new Point3d(Ltot, 0, 0), r, r * 0.72, bodyAci);
                }
            }
        }

        // =========================================================================================
        // PRIMITIVES 2D SHOPDRAWING (Layer "0") & 3D SOLID3D HOLLOW LOD 400 (Layer "NTT_3D_LOD300")
        // =========================================================================================
        private static void AddUpvcSocket2D(Transaction tr, BlockTableRecord ms, Point2d mouth, Vector2d inwardDir, double rPipe, double rBell, double lBell, double lTaper)
        {
            // Cổ dán keo 1 bậc trơn gọn sạch chuẩn phụ kiện uPVC Tiền Phong (bỏ gờ bead/bulge rườm rà)
            Vector2d a = inwardDir.GetNormal();
            Vector2d n = new Vector2d(-a.Y, a.X);
            double rCollar = Math.Min(rBell, rPipe * 1.13 + 1.4);

            DrawOrientedRect2D(tr, ms, mouth, a, n, lBell, rCollar, 0);

            if (lTaper > 0.5)
            {
                Point2d pB = mouth + a * lBell;
                Point2d pT = mouth + a * (lBell + lTaper);
                Ctn2DLine(tr, ms, pB.X - n.X * rCollar, pB.Y - n.Y * rCollar, pT.X - n.X * rPipe, pT.Y - n.Y * rPipe, 0);
                Ctn2DLine(tr, ms, pB.X + n.X * rCollar, pB.Y + n.Y * rCollar, pT.X + n.X * rPipe, pT.Y + n.Y * rPipe, 0);
            }
        }

        private static void AddUpvcSocket3D(Transaction tr, BlockTableRecord ms, Point3d mouth, Vector3d inwardDir, double rPipe, double rBell, double lBell, double lTaper, double eWall)
        {
            Vector3d a = inwardDir.GetNormal();
            double rCollar = Math.Min(rBell, rPipe * 1.13 + 1.4);
            double sockWall = Math.Max(eWall, rCollar - rPipe);

            AddHollowFrustum3D(tr, ms, mouth, mouth + a * lBell, rCollar, rCollar, sockWall, 0);
            if (lTaper > 0.4)
            {
                AddHollowFrustum3D(tr, ms, mouth + a * lBell, mouth + a * (lBell + lTaper), rCollar, rPipe + 0.6, eWall + 0.5, 0);
            }
        }

        private static void AddPprHub2D(Transaction tr, BlockTableRecord ms, Point2d mouth, Vector2d inwardDir, double rPipe, double rHub, double lHub)
        {
            Vector2d a = inwardDir.GetNormal();
            Vector2d n = new Vector2d(-a.Y, a.X);
            double lipL = Math.Min(5.5, lHub * 0.24);
            DrawOrientedRect2D(tr, ms, mouth, a, n, lipL, rHub + 2.0, 0);
            DrawOrientedRect2D(tr, ms, mouth + a * lipL, a, n, Math.Max(2.0, lHub - lipL), rHub, 0);
            // Center rib & weld depth stop line
            DrawOrientedRect2D(tr, ms, mouth + a * lipL, a, n, Math.Max(2.0, lHub - lipL - 3.0), Math.Max(1.8, rHub * 0.12), 8);
            Point2d pStop = mouth + a * (lHub - 3.5);
            Ctn2DLine(tr, ms, pStop.X - n.X * rPipe, pStop.Y - n.Y * rPipe, pStop.X + n.X * rPipe, pStop.Y + n.Y * rPipe, 8);
        }

        private static void AddPprHub3D(Transaction tr, BlockTableRecord ms, Point3d mouth, Vector3d inwardDir, double rPipe, double rHub, double lHub, double eWall)
        {
            Vector3d a = inwardDir.GetNormal();
            double lipL = Math.Min(5.5, lHub * 0.24);
            double hubWall = Math.Max(eWall, rHub - rPipe * 0.88);
            AddHollowFrustum3D(tr, ms, mouth, mouth + a * lipL, rHub + 2.0, rHub + 2.0, hubWall + 2.0, 3);
            AddHollowFrustum3D(tr, ms, mouth + a * lipL, mouth + a * lHub, rHub, rHub, hubWall, 3);

            // 4 longitudinal stiffening ribs at 0, 90, 180, 270 deg around PPR weld hub!
            Vector3d refUp = Math.Abs(a.Z) < 0.9 ? Vector3d.ZAxis : Vector3d.YAxis;
            Vector3d u = refUp.CrossProduct(a).GetNormal();
            Vector3d v = a.CrossProduct(u).GetNormal();
            double ribLen = Math.Max(4.0, lHub - lipL - 2.5);
            double ribR = Math.Max(1.4, rHub * 0.10);
            for (int ri = 0; ri < 4; ri++)
            {
                double ang = ri * Math.PI * 0.5;
                Vector3d rad = u * Math.Cos(ang) + v * Math.Sin(ang);
                Point3d rp0 = mouth + a * (lipL + 1.0) + rad * rHub;
                Point3d rp1 = rp0 + a * ribLen;
                AddSolidFrustum3D(tr, ms, rp0, rp1, ribR, ribR, 3);
            }
        }

        private static void AddFlangeLod400_2D(Transaction tr, BlockTableRecord ms, double xFace, double rPipe, double rFlange, double thk, int dirSign)
        {
            double x0 = dirSign > 0 ? xFace : (xFace - thk);
            Ctn2DRect(tr, ms, x0, -rFlange, thk, 2.0 * rFlange, 0);
            double rRf = rPipe + (rFlange - rPipe) * 0.34;
            double xRf = dirSign > 0 ? (x0 - 2.0) : (x0 + thk);
            Ctn2DRect(tr, ms, xRf, -rRf, 2.0, 2.0 * rRf, 0);
            double rBc = rPipe + (rFlange - rPipe) * 0.64;
            for (int sgn = -1; sgn <= 1; sgn += 2)
            {
                double yb = sgn * rBc;
                Ctn2DLine(tr, ms, x0 - 4.0, yb, x0 + thk + 4.0, yb, 8);
                Ctn2DRect(tr, ms, x0 - 2.8, yb - 2.8, 2.8, 5.6, 8);
                Ctn2DRect(tr, ms, x0 + thk, yb - 2.8, 2.8, 5.6, 8);
            }
        }

        private static void AddFlangeLod400_3D(Transaction tr, BlockTableRecord ms, Point3d pFace, Vector3d normalDir, double rPipe, double rFlange, double thk, bool outwardAtEnd, short flangeAci)
        {
            Vector3d a = normalDir.GetNormal();
            Point3d pBack = pFace + a * thk;
            double rBore = Math.Max(4.0, rPipe * 0.80);
            double rRf = rPipe + (rFlange - rPipe) * 0.34;

            AddHollowFrustum3D(tr, ms, pFace, pBack, rFlange, rFlange, rFlange - rBore, flangeAci);
            if (outwardAtEnd)
            {
                AddHollowFrustum3D(tr, ms, pBack, pBack + a * 2.0, rRf, rRf, rRf - rBore, flangeAci);
                AddHollowFrustum3D(tr, ms, pBack + a * 2.0, pBack + a * 3.0, rRf * 0.98, rRf * 0.98, rRf * 0.98 - rBore, 250);
            }
            else
            {
                AddHollowFrustum3D(tr, ms, pFace - a * 2.0, pFace, rRf, rRf, rRf - rBore, flangeAci);
                AddHollowFrustum3D(tr, ms, pFace - a * 3.0, pFace - a * 2.0, rRf * 0.98, rRf * 0.98, rRf * 0.98 - rBore, 250);
            }

            Vector3d refUp = Math.Abs(a.Z) < 0.9 ? Vector3d.ZAxis : Vector3d.YAxis;
            Vector3d u = refUp.CrossProduct(a).GetNormal();
            Vector3d v = a.CrossProduct(u).GetNormal();
            int nBolts = rFlange >= 85.0 ? 8 : 4;
            double rBc = rPipe + (rFlange - rPipe) * 0.64;
            double rB = Math.Max(2.2, (rFlange - rPipe) * 0.14);

            for (int bi = 0; bi < nBolts; bi++)
            {
                double th = 2.0 * Math.PI * bi / nBolts + Math.PI / nBolts;
                Point3d bc = pFace + (u * Math.Cos(th) + v * Math.Sin(th)) * rBc;
                Point3d bcBack = bc + a * thk;
                AddSolidFrustum3D(tr, ms, bc - a * 0.8, bc, rB * 1.25, rB * 1.25, 9);
                AddPolygonPrism3D(tr, ms, bc - a * 3.6, bc - a * 0.8, rB, 6, 0.0, 8);
                AddSolidFrustum3D(tr, ms, bcBack, bcBack + a * 0.8, rB * 1.25, rB * 1.25, 9);
                AddPolygonPrism3D(tr, ms, bcBack + a * 0.8, bcBack + a * 3.6, rB, 6, 0.0, 8);
                AddSolidFrustum3D(tr, ms, bcBack + a * 3.6, bcBack + a * 5.2, rB * 0.60, rB * 0.60, 9);
            }
        }

        private static void DrawOrientedRect2D(Transaction tr, BlockTableRecord ms, Point2d pStart, Vector2d axisDir, Vector2d normDir, double len, double halfW, short aci)
        {
            Point2d p0 = pStart - normDir * halfW;
            Point2d p1 = pStart + normDir * halfW;
            Point2d p2 = p1 + axisDir * len;
            Point2d p3 = p0 + axisDir * len;
            Polyline pl = new Polyline(4);
            pl.AddVertexAt(0, p0, 0, 0, 0);
            pl.AddVertexAt(1, p1, 0, 0, 0);
            pl.AddVertexAt(2, p2, 0, 0, 0);
            pl.AddVertexAt(3, p3, 0, 0, 0);
            pl.Closed = true;
            Append2DEntity(tr, ms, pl, aci);
        }

        private static void DrawFlowArrow2D(Transaction tr, BlockTableRecord ms, double x0, double x1, double y, double headSize)
        {
            Ctn2DLine(tr, ms, x0, y, x1, y, 3);
            Ctn2DLine(tr, ms, x1, y, x1 - headSize, y + headSize * 0.65, 3);
            Ctn2DLine(tr, ms, x1, y, x1 - headSize, y - headSize * 0.65, 3);
            Ctn2DLine(tr, ms, x1 - headSize, y + headSize * 0.65, x1 - headSize, y - headSize * 0.65, 3);
        }

        private static void AddEmbossedArrow3D(Transaction tr, BlockTableRecord ms, double cx, double ySide, double z, double totalLen)
        {
            double shaftL = totalLen * 0.62;
            double headL = totalLen * 0.38;
            AddBox3D(tr, ms, shaftL, 2.8, Math.Max(3.5, totalLen * 0.18), new Point3d(cx - headL * 0.5, ySide, z), 2);
            AddPolygonPrism3D(tr, ms,
                new Point3d(cx + shaftL * 0.5 - headL * 0.5, ySide, z),
                new Point3d(cx + totalLen * 0.5, ySide, z),
                Math.Max(4.5, totalLen * 0.28), 3, 0.0, 2);
        }

        private static void AddSegmentedHollowBendXY3D(Transaction tr, BlockTableRecord ms, Point3d ctr, double rBend, double rOut, double wallThk, double a0, double a1, short aci, bool addSpineRib)
        {
            int segs = Math.Max(6, (int)Math.Round(Math.Abs(a1 - a0) / (Math.PI / 14.0)));
            double da = (a1 - a0) / segs;
            for (int i = 0; i < segs; i++)
            {
                double t0 = a0 + i * da - Math.Sign(da) * 0.03;
                double t1 = a0 + (i + 1) * da + Math.Sign(da) * 0.03;
                Point3d p0 = new Point3d(ctr.X + rBend * Math.Cos(t0), ctr.Y + rBend * Math.Sin(t0), ctr.Z);
                Point3d p1 = new Point3d(ctr.X + rBend * Math.Cos(t1), ctr.Y + rBend * Math.Sin(t1), ctr.Z);
                AddHollowFrustum3D(tr, ms, p0, p1, rOut, rOut, wallThk, aci);
                if (addSpineRib)
                {
                    double rSpine = rBend + rOut;
                    Point3d sp0 = new Point3d(ctr.X + rSpine * Math.Cos(t0), ctr.Y + rSpine * Math.Sin(t0), ctr.Z);
                    Point3d sp1 = new Point3d(ctr.X + rSpine * Math.Cos(t1), ctr.Y + rSpine * Math.Sin(t1), ctr.Z);
                    AddSolidFrustum3D(tr, ms, sp0, sp1, Math.Max(1.4, rOut * 0.08), Math.Max(1.4, rOut * 0.08), aci);
                }
            }
        }

        private static void AddSegmentedHollowBendXZ3D(Transaction tr, BlockTableRecord ms, Point3d ctr, double rBend, double rOut, double wallThk, double a0, double a1, short aci)
        {
            int segs = Math.Max(8, (int)Math.Round(Math.Abs(a1 - a0) / (Math.PI / 12.0)));
            double da = (a1 - a0) / segs;
            for (int i = 0; i < segs; i++)
            {
                double t0 = a0 + i * da - Math.Sign(da) * 0.03;
                double t1 = a0 + (i + 1) * da + Math.Sign(da) * 0.03;
                Point3d p0 = new Point3d(ctr.X + rBend * Math.Cos(t0), ctr.Y, ctr.Z + rBend * Math.Sin(t0));
                Point3d p1 = new Point3d(ctr.X + rBend * Math.Cos(t1), ctr.Y, ctr.Z + rBend * Math.Sin(t1));
                AddHollowFrustum3D(tr, ms, p0, p1, rOut, rOut, wallThk, aci);
            }
        }

        private static void AddHollowFrustum3D(Transaction tr, BlockTableRecord ms, Point3d p0, Point3d p1, double rOut0, double rOut1, double wallThk, short aci)
        {
            Vector3d vec = p1 - p0;
            double len = vec.Length;
            if (len < 0.5 || rOut0 < 0.8 || rOut1 < 0.8) return;

            Solid3d outer = new Solid3d();
            outer.CreateFrustum(len, rOut0, rOut0, rOut1);

            if (wallThk > 0.4 && (rOut0 - wallThk) >= 1.2 && (rOut1 - wallThk) >= 1.2)
            {
                Solid3d inner = new Solid3d();
                try
                {
                    inner.CreateFrustum(len + 2.0, rOut0 - wallThk, rOut0 - wallThk, rOut1 - wallThk);
                    outer.BooleanOperation(BooleanOperationType.BoolSubtract, inner);
                }
                catch { }
                finally
                {
                    inner.Dispose();
                }
            }

            OrientFromZAndAppend3D(tr, ms, outer, p0, p1, aci);
        }

        private static void AddSolidFrustum3D(Transaction tr, BlockTableRecord ms, Point3d p0, Point3d p1, double r0, double r1, short aci)
        {
            Vector3d vec = p1 - p0;
            double len = vec.Length;
            if (len < 0.5 || r0 < 0.6 || r1 < 0.6) return;

            Solid3d s = new Solid3d();
            s.CreateFrustum(len, r0, r0, r1);
            OrientFromZAndAppend3D(tr, ms, s, p0, p1, aci);
        }

        private static void AddPolygonPrism3D(Transaction tr, BlockTableRecord ms, Point3d p0, Point3d p1, double circumRadius, int numSides, double hollowRadius, short aci)
        {
            Vector3d vec = p1 - p0;
            double len = vec.Length;
            if (len < 0.5 || circumRadius < 1.0 || numSides < 3) return;

            using (Polyline pl = new Polyline(numSides))
            {
                double phase = numSides == 6 ? (Math.PI / 6.0) : (numSides == 8 ? (Math.PI / 8.0) : 0.0);
                for (int i = 0; i < numSides; i++)
                {
                    double th = phase + 2.0 * Math.PI * i / numSides;
                    pl.AddVertexAt(i, new Point2d(circumRadius * Math.Cos(th), circumRadius * Math.Sin(th)), 0, 0, 0);
                }
                pl.Closed = true;

                DBObjectCollection curves = new DBObjectCollection();
                curves.Add(pl);
                DBObjectCollection regs = null;
                try { regs = Region.CreateFromCurves(curves); } catch { regs = null; }
                if (regs != null && regs.Count > 0)
                {
                    Region reg = regs[0] as Region;
                    if (reg != null)
                    {
                        using (reg)
                        {
                            Solid3d prism = new Solid3d();
                            prism.Extrude(reg, len, 0.0);
                            prism.TransformBy(Matrix3d.Displacement(new Vector3d(0, 0, -len * 0.5)));

                            if (hollowRadius >= 1.2 && hollowRadius < circumRadius * 0.86)
                            {
                                Solid3d bore = new Solid3d();
                                try
                                {
                                    bore.CreateFrustum(len + 2.0, hollowRadius, hollowRadius, hollowRadius);
                                    prism.BooleanOperation(BooleanOperationType.BoolSubtract, bore);
                                }
                                catch { }
                                finally
                                {
                                    bore.Dispose();
                                }
                            }
                            OrientFromZAndAppend3D(tr, ms, prism, p0, p1, aci);
                        }
                    }
                    for (int k = 1; k < regs.Count; k++)
                    {
                        if (regs[k] != null) regs[k].Dispose();
                    }
                }
            }
        }

        private static void AddBox3D(Transaction tr, BlockTableRecord ms, double sx, double sy, double sz, Point3d center, short aci)
        {
            if (sx < 0.6 || sy < 0.6 || sz < 0.6) return;
            Solid3d s = new Solid3d();
            s.CreateBox(sx, sy, sz);
            s.TransformBy(Matrix3d.Displacement(center - Point3d.Origin));
            AppendLod400Solid(tr, ms, s, aci);
        }

        private static void AddSphere3D(Transaction tr, BlockTableRecord ms, Point3d center, double radius, short aci)
        {
            if (radius < 0.8) return;
            Solid3d s = new Solid3d();
            s.CreateSphere(radius);
            s.TransformBy(Matrix3d.Displacement(center - Point3d.Origin));
            AppendLod400Solid(tr, ms, s, aci);
        }

        private static void OrientFromZAndAppend3D(Transaction tr, BlockTableRecord ms, Solid3d s, Point3d p0, Point3d p1, short aci)
        {
            Vector3d vec = p1 - p0;
            Vector3d dir = vec.GetNormal();
            double dot = Vector3d.ZAxis.DotProduct(dir);
            if (dot < -0.9999)
            {
                s.TransformBy(Matrix3d.Rotation(Math.PI, Vector3d.XAxis, Point3d.Origin));
            }
            else if (dot < 0.9999)
            {
                Vector3d rotAxis = Vector3d.ZAxis.CrossProduct(dir).GetNormal();
                double rotAng = Math.Acos(Math.Max(-1.0, Math.Min(1.0, dot)));
                s.TransformBy(Matrix3d.Rotation(rotAng, rotAxis, Point3d.Origin));
            }
            Point3d mid = p0 + vec * 0.5;
            s.TransformBy(Matrix3d.Displacement(mid - Point3d.Origin));
            AppendLod400Solid(tr, ms, s, aci);
        }

        private static void AppendLod400Solid(Transaction tr, BlockTableRecord ms, Solid3d s, short aci)
        {
            ms.AppendEntity(s);
            tr.AddNewlyCreatedDBObject(s, true);
            s.Layer = Layer3DLod400;
            s.Color = aci <= 0
                ? Color.FromColorIndex(ColorMethod.ByBlock, 0)
                : Color.FromColorIndex(ColorMethod.ByAci, aci);
        }

        private static void Append2DEntity(Transaction tr, BlockTableRecord ms, Entity ent, short aci)
        {
            ms.AppendEntity(ent);
            tr.AddNewlyCreatedDBObject(ent, true);
            ent.Layer = "0";
            ent.Color = aci <= 0
                ? Color.FromColorIndex(ColorMethod.ByBlock, 0)
                : Color.FromColorIndex(ColorMethod.ByAci, aci);
        }

        private static void Ctn2DLine(Transaction tr, BlockTableRecord ms, double x1, double y1, double x2, double y2, short aci)
        {
            if (Math.Abs(x2 - x1) < 1e-4 && Math.Abs(y2 - y1) < 1e-4) return;
            Line ln = new Line(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0));
            Append2DEntity(tr, ms, ln, aci);
        }

        private static void Ctn2DRect(Transaction tr, BlockTableRecord ms, double x, double y, double dx, double dy, short aci)
        {
            if (Math.Abs(dx) < 0.2 || Math.Abs(dy) < 0.2) return;
            Polyline pl = new Polyline(4);
            pl.AddVertexAt(0, new Point2d(x, y), 0, 0, 0);
            pl.AddVertexAt(1, new Point2d(x + dx, y), 0, 0, 0);
            pl.AddVertexAt(2, new Point2d(x + dx, y + dy), 0, 0, 0);
            pl.AddVertexAt(3, new Point2d(x, y + dy), 0, 0, 0);
            pl.Closed = true;
            Append2DEntity(tr, ms, pl, aci);
        }

        private static void Ctn2DCircle(Transaction tr, BlockTableRecord ms, Point3d ctr, double r, short aci)
        {
            if (r < 0.2) return;
            Circle c = new Circle(ctr, Vector3d.ZAxis, r);
            Append2DEntity(tr, ms, c, aci);
        }

        private static void Ctn2DArc(Transaction tr, BlockTableRecord ms, Point3d ctr, double r, double a0, double a1, short aci)
        {
            if (r < 0.2) return;
            Arc arc = new Arc(ctr, r, a0, a1);
            Append2DEntity(tr, ms, arc, aci);
        }

        // =========================================================================================
        // KHỞI TẠO HÌNH ẢNH 2D (EMBEDDED DWG THUMBNAIL) & MÔ HÌNH 3D XOAY 360° (VIEWPORT3D / STUDIO)
        // =========================================================================================
        public static void EmbedThumbnailsForRootCtnDwgs(string ctnRoot)
        {
            if (string.IsNullOrEmpty(ctnRoot) || !Directory.Exists(ctnRoot)) return;
            string[] rootDwgs = Directory.GetFiles(ctnRoot, "*.dwg", SearchOption.TopDirectoryOnly);
            Database prevDb = HostApplicationServices.WorkingDatabase;
            for (int i = 0; i < rootDwgs.Length; i++)
            {
                string fp = rootDwgs[i];
                try
                {
                    using (Database db = new Database(false, true))
                    {
                        db.ReadDwgFile(fp, FileOpenMode.OpenForReadAndWriteNoShare, true, "");
                        db.CloseInput(true);
                        HostApplicationServices.WorkingDatabase = db;
                        using (Gdi.Bitmap bmp = RenderDatabase2DThumbnailBitmap(db, "TBVS"))
                        {
                            if (bmp != null)
                            {
                                db.ThumbnailBitmap = bmp;
                                string tmp = fp + ".tmp_thumb.dwg";
                                db.SaveAs(tmp, DwgVersion.Current);
                                HostApplicationServices.WorkingDatabase = prevDb;
                            }
                        }
                    }
                    string tmpDone = fp + ".tmp_thumb.dwg";
                    if (File.Exists(tmpDone))
                    {
                        File.Copy(tmpDone, fp, true);
                        File.Delete(tmpDone);
                    }
                }
                catch { }
                finally
                {
                    HostApplicationServices.WorkingDatabase = prevDb;
                }
            }
        }

        public static Gdi.Bitmap RenderDatabase2DThumbnailBitmap(Database db, string subFolderHint)
        {
            if (db == null) return null;
            List<double[]> segs = new List<double[]>();
            List<double[]> circles = new List<double[]>();
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;

            short defaultPrimaryAci = 4; // Cyan
            if (!string.IsNullOrEmpty(subFolderHint))
            {
                string low = subFolderHint.ToLowerInvariant();
                if (low.Contains("ppr")) defaultPrimaryAci = 3; // Xanh lá PPR
                else if (low.Contains("upvc")) defaultPrimaryAci = 4; // Xanh Cyan uPVC
            }

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                int count = 0;
                foreach (ObjectId id in ms)
                {
                    if (++count > 1200) break;
                    Entity ent = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                    if (ent == null || ent.IsErased) continue;
                    if (string.Equals(ent.Layer, Layer3DLod400, StringComparison.OrdinalIgnoreCase)) continue;
                    if (ent is Solid3d) continue;

                    short aci = (short)ent.ColorIndex;
                    if (aci <= 0 || aci >= 256) aci = defaultPrimaryAci;

                    Line ln = ent as Line;
                    if (ln != null)
                    {
                        segs.Add(new double[] { ln.StartPoint.X, ln.StartPoint.Y, ln.EndPoint.X, ln.EndPoint.Y, aci });
                        ThumbTrackPt(ln.StartPoint.X, ln.StartPoint.Y, ref minX, ref minY, ref maxX, ref maxY);
                        ThumbTrackPt(ln.EndPoint.X, ln.EndPoint.Y, ref minX, ref minY, ref maxX, ref maxY);
                        continue;
                    }

                    Polyline pl = ent as Polyline;
                    if (pl != null && pl.NumberOfVertices >= 2)
                    {
                        int nv = pl.NumberOfVertices;
                        int scnt = pl.Closed ? nv : (nv - 1);
                        for (int k = 0; k < scnt; k++)
                        {
                            Point2d p1 = pl.GetPoint2dAt(k);
                            Point2d p2 = pl.GetPoint2dAt((k + 1) % nv);
                            segs.Add(new double[] { p1.X, p1.Y, p2.X, p2.Y, aci });
                            ThumbTrackPt(p1.X, p1.Y, ref minX, ref minY, ref maxX, ref maxY);
                            ThumbTrackPt(p2.X, p2.Y, ref minX, ref minY, ref maxX, ref maxY);
                        }
                        continue;
                    }

                    Circle cir = ent as Circle;
                    if (cir != null && cir.Radius > 1e-3)
                    {
                        circles.Add(new double[] { cir.Center.X, cir.Center.Y, cir.Radius, aci });
                        ThumbTrackPt(cir.Center.X - cir.Radius, cir.Center.Y - cir.Radius, ref minX, ref minY, ref maxX, ref maxY);
                        ThumbTrackPt(cir.Center.X + cir.Radius, cir.Center.Y + cir.Radius, ref minX, ref minY, ref maxX, ref maxY);
                        continue;
                    }

                    Arc arc = ent as Arc;
                    if (arc != null && arc.Radius > 1e-3)
                    {
                        double a0 = arc.StartAngle;
                        double a1 = arc.EndAngle;
                        if (a1 < a0) a1 += 2.0 * Math.PI;
                        int nChord = 20;
                        double da = (a1 - a0) / nChord;
                        for (int k = 0; k < nChord; k++)
                        {
                            double t0 = a0 + k * da;
                            double t1 = a0 + (k + 1) * da;
                            double x0 = arc.Center.X + arc.Radius * Math.Cos(t0);
                            double y0 = arc.Center.Y + arc.Radius * Math.Sin(t0);
                            double x1 = arc.Center.X + arc.Radius * Math.Cos(t1);
                            double y1 = arc.Center.Y + arc.Radius * Math.Sin(t1);
                            segs.Add(new double[] { x0, y0, x1, y1, aci });
                            ThumbTrackPt(x0, y0, ref minX, ref minY, ref maxX, ref maxY);
                            ThumbTrackPt(x1, y1, ref minX, ref minY, ref maxX, ref maxY);
                        }
                        continue;
                    }
                }
                tr.Commit();
            }

            if (minX >= maxX && minY >= maxY) return null;
            if (maxX - minX < 1.0) { minX -= 10; maxX += 10; }
            if (maxY - minY < 1.0) { minY -= 10; maxY += 10; }

            int w = 320, h = 220;
            double pad = 24.0;
            double spanX = Math.Max(1.0, maxX - minX);
            double spanY = Math.Max(1.0, maxY - minY);
            double sc = Math.Min((w - 2.0 * pad) / spanX, (h - 2.0 * pad) / spanY);
            double offX = (w - spanX * sc) * 0.5 - minX * sc;
            double offY = (h - spanY * sc) * 0.5 + maxY * sc;

            Gdi.Bitmap bmp = new Gdi.Bitmap(w, h, GdiImg.PixelFormat.Format24bppRgb);
            using (Gdi.Graphics g = Gdi.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = Gdi2D.SmoothingMode.AntiAlias;
                g.Clear(Gdi.Color.FromArgb(13, 18, 26));

                // Lưới kỹ thuật mảnh nền Dark Mode
                using (Gdi.Pen gridPen = new Gdi.Pen(Gdi.Color.FromArgb(22, 31, 46), 1.0f))
                {
                    for (int gx = 40; gx < w; gx += 40) g.DrawLine(gridPen, gx, 0, gx, h);
                    for (int gy = 36; gy < h; gy += 36) g.DrawLine(gridPen, 0, gy, w, gy);
                }

                for (int i = 0; i < segs.Count; i++)
                {
                    double[] s = segs[i];
                    short aci = (short)s[4];
                    float lw = (aci == 8 || aci == 250) ? 1.0f : 1.75f;
                    using (Gdi.Pen p = new Gdi.Pen(ThumbAciToGdiColor(aci), lw))
                    {
                        g.DrawLine(p,
                            (float)(s[0] * sc + offX), (float)(offY - s[1] * sc),
                            (float)(s[2] * sc + offX), (float)(offY - s[3] * sc));
                    }
                }

                for (int i = 0; i < circles.Count; i++)
                {
                    double[] c = circles[i];
                    short aci = (short)c[3];
                    float rad = (float)Math.Max(1.2, c[2] * sc);
                    float cx = (float)(c[0] * sc + offX);
                    float cy = (float)(offY - c[1] * sc);
                    using (Gdi.Pen p = new Gdi.Pen(ThumbAciToGdiColor(aci), 1.75f))
                    {
                        g.DrawEllipse(p, cx - rad, cy - rad, rad * 2.0f, rad * 2.0f);
                    }
                }

                // Dấu tâm chèn BasePoint (0,0) màu Amber
                float bx = (float)offX;
                float by = (float)offY;
                if (bx >= 4 && bx <= w - 4 && by >= 4 && by <= h - 4)
                {
                    using (Gdi.Pen bpPen = new Gdi.Pen(Gdi.Color.FromArgb(255, 145, 0), 1.3f))
                    {
                        g.DrawLine(bpPen, bx - 5, by, bx + 5, by);
                        g.DrawLine(bpPen, bx, by - 5, bx, by + 5);
                    }
                }
            }
            return bmp;
        }

        private static void ThumbTrackPt(double x, double y, ref double minX, ref double minY, ref double maxX, ref double maxY)
        {
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }

        private static Gdi.Color ThumbAciToGdiColor(short aci)
        {
            switch (aci)
            {
                case 1: return Gdi.Color.FromArgb(239, 68, 68);
                case 2: return Gdi.Color.FromArgb(250, 204, 21);
                case 3: return Gdi.Color.FromArgb(16, 185, 129);
                case 4: return Gdi.Color.FromArgb(0, 229, 255);
                case 5: return Gdi.Color.FromArgb(56, 189, 248);
                case 7: return Gdi.Color.FromArgb(241, 245, 249);
                case 8:
                case 9: return Gdi.Color.FromArgb(148, 163, 184);
                case 30:
                case 40:
                case 42: return Gdi.Color.FromArgb(245, 158, 11);
                case 250: return Gdi.Color.FromArgb(100, 116, 139);
                default: return Gdi.Color.FromArgb(56, 189, 248);
            }
        }

        // =========================================================================================
        // BỘ DỰNG MESH 3D ĐA VẬT LIỆU LOD 400 CHO TOÀN BỘ 485 BLOCK CTN (VIEWPORT3D & 3D STUDIO)
        // =========================================================================================
        public static List<Lod300Part> BuildLod400PreviewPartsByBlockName(string blockName)
        {
            if (string.IsNullOrEmpty(blockName)) return null;
            PlumbingLod400BlockSpec spec = FindLod400SpecByName(blockName);
            if (spec != null) return BuildLod400MeshParts(spec);
            return BuildLegacyTbvsMeshParts(blockName);
        }

        public static List<Lod300Part> BuildLod400MeshParts(PlumbingLod400BlockSpec s)
        {
            if (s == null) return null;
            List<Lod300Part> parts = new List<Lod300Part>();

            const string ColUpvc = "#64748B";
            const string ColUpvcHub = "#788596";
            const string ColPpr = "#10B981";
            const string ColPprHub = "#34D399";
            const string ColBrass = "#F59E0B";
            const string ColBrassDark = "#D97706";
            const string ColCastBlue = "#2563EB";
            const string ColFlange = "#3B82F6";
            const string ColInox = "#CBD5E1";
            const string ColInoxDark = "#94A3B8";
            const string ColRed = "#EF4444";
            const string ColRubber = "#334155";
            const string ColBore = "#0B111B";
            const string ColYellow = "#FACC15";
            const string ColWhite = "#F8FAFC";

            double d1 = Math.Max(0.015, s.D1 / 1000.0);
            double d2 = (s.D2 > 0 ? s.D2 : s.D1) / 1000.0;
            double r1 = d1 * 0.5;
            double r2 = d2 * 0.5;
            string k = (s.Kind ?? "").ToUpperInvariant();

            if (k == "UPVC_PIPE")
            {
                double L = Math.Min(0.42, (s.L > 50 ? s.L : 1000.0) / 1000.0);
                MeshCyl(parts, 0, 0, 0, L, 0, 0, r1, ColUpvc, 22);
                MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1 * 0.88, ColBore);
                MeshHollowCap(parts, L, 0, 0, 1, 0, 0, r1 * 0.88, ColBore);
            }
            else if (k == "UPVC_ELBOW90" || k == "UPVC_ELBOW45")
            {
                double angRad = (k == "UPVC_ELBOW90" ? 90.0 : 45.0) * Math.PI / 180.0;
                double rFit = r1 * 1.13 + 0.0014;
                double Ls = Math.Max(0.018, d1 * 0.45 + 0.008);
                double R = Math.Max(r1 * 1.45, d1 * 0.78);
                double ex = Ls + R * Math.Sin(angRad), ey = R - R * Math.Cos(angRad);
                double tx = Math.Cos(angRad), ty = Math.Sin(angRad);
                MeshCyl(parts, 0, 0, 0, Ls, 0, 0, rFit, ColUpvc, 22);
                MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1, ColBore);
                MeshBendXY(parts, Ls, R, 0, R, rFit, -Math.PI * 0.5, -Math.PI * 0.5 + angRad, ColUpvc, false, ColUpvcHub);
                MeshCyl(parts, ex, ey, 0, ex + tx * Ls, ey + ty * Ls, 0, rFit, ColUpvc, 22);
                MeshHollowCap(parts, ex + tx * Ls, ey + ty * Ls, 0, tx, ty, 0, r1, ColBore);
            }
            else if (k == "UPVC_TEE" || k == "UPVC_RED_TEE")
            {
                double rFit1 = r1 * 1.13 + 0.0014, rFit2 = r2 * 1.13 + 0.0013;
                double Ls1 = Math.Max(0.018, d1 * 0.44 + 0.008), Ls2 = Math.Max(0.018, d2 * 0.44 + 0.008);
                double Ltot = 2.0 * Ls1 + 2.0 * rFit2 + Math.Max(0.010, d1 * 0.16);
                double xm = Ltot * 0.5;
                double yTop = rFit1 + Ls2;
                MeshCyl(parts, 0, 0, 0, Ltot, 0, 0, rFit1, ColUpvc, 22);
                MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1, ColBore);
                MeshHollowCap(parts, Ltot, 0, 0, 1, 0, 0, r1, ColBore);
                MeshCyl(parts, xm, 0, 0, xm, yTop, 0, rFit2, ColUpvc, 20);
                MeshHollowCap(parts, xm, yTop, 0, 0, 1, 0, r2, ColBore);
            }
            else if (k == "UPVC_WYE45" || k == "UPVC_RED_WYE45")
            {
                double rFit1 = r1 * 1.13 + 0.0014, rFit2 = r2 * 1.13 + 0.0013;
                double Ls1 = Math.Max(0.022, d1 * 0.48 + 0.010), Ls2 = Math.Max(0.022, d2 * 0.48 + 0.010);
                double bodyL = d1 * 1.60 + d2 * 0.65;
                double Ltot = 2.0 * Ls1 + bodyL;
                double xb = Ls1 + bodyL * 0.24;
                double tx = Math.Cos(Math.PI * 0.25), ty = Math.Sin(Math.PI * 0.25);
                double branchLen = d1 * 1.15 + Ls2 * 1.35;
                MeshCyl(parts, 0, 0, 0, Ltot, 0, 0, rFit1, ColUpvc, 22);
                MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1, ColBore);
                MeshHollowCap(parts, Ltot, 0, 0, 1, 0, 0, r1, ColBore);
                MeshCyl(parts, xb, 0, 0, xb + tx * branchLen, ty * branchLen, 0, rFit2, ColUpvc, 20);
                MeshHollowCap(parts, xb + tx * branchLen, ty * branchLen, 0, tx, ty, 0, r2, ColBore);
            }
            else if (k == "UPVC_COUPLING" || k == "UPVC_RED_CON" || k == "UPVC_RED_ECC")
            {
                bool isEcc = (k == "UPVC_RED_ECC");
                double rFit1 = r1 * 1.13 + 0.0014, rFit2 = r2 * 1.13 + 0.0013;
                double Ls1 = Math.Max(0.018, d1 * 0.44 + 0.008), Ls2 = Math.Max(0.016, d2 * 0.44 + 0.006);
                double Lt = (k == "UPVC_COUPLING") ? Math.Max(0.004, d1 * 0.08) : Math.Max(0.018, (d1 - d2) * 0.72 + 0.012);
                double offZ = isEcc ? -(rFit1 - rFit2) : 0.0;
                if (k == "UPVC_COUPLING")
                {
                    double Ltot = Ls1 + Lt + Ls1;
                    MeshCyl(parts, 0, 0, 0, Ltot, 0, 0, rFit1, ColUpvc, 22);
                    MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1, ColBore);
                    MeshHollowCap(parts, Ltot, 0, 0, 1, 0, 0, r1, ColBore);
                }
                else
                {
                    MeshCyl(parts, 0, 0, 0, Ls1, 0, 0, rFit1, ColUpvc, 22);
                    MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1, ColBore);
                    int steps = 5;
                    for (int i = 0; i < steps; i++)
                    {
                        double t0 = i / (double)steps, t1 = (i + 1) / (double)steps;
                        double rm = rFit1 + (rFit2 - rFit1) * (0.5 * (t0 + t1));
                        MeshCyl(parts, Ls1 + Lt * t0, 0, offZ * t0, Ls1 + Lt * t1, 0, offZ * t1, rm, ColUpvc, 20);
                    }
                    MeshCyl(parts, Ls1 + Lt, 0, offZ, Ls1 + Lt + Ls2, 0, offZ, rFit2, ColUpvc, 20);
                    MeshHollowCap(parts, Ls1 + Lt + Ls2, 0, offZ, 1, 0, 0, r2, ColBore);
                }
            }
            else if (k == "UPVC_CLEANOUT" || k == "UPVC_ENDCAP")
            {
                double rb = r1 * 1.16 + 0.002;
                double Ls = Math.Max(0.024, d1 * 0.45 + 0.010);
                if (k == "UPVC_ENDCAP")
                {
                    MeshUpvcSocket(parts, 0, 0, 0, 1, 0, 0, r1, rb, Ls, ColUpvcHub, ColBore);
                    MeshCyl(parts, Ls, 0, 0, Ls + r1 * 0.25 + 0.006, 0, 0, rb * 0.92, ColUpvc, 20);
                }
                else
                {
                    MeshCyl(parts, 0, 0, 0, Ls, 0, 0, r1, ColUpvc, 20);
                    MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1 * 0.86, ColBore);
                    MeshCyl(parts, Ls, 0, 0, Ls * 1.75, 0, 0, rb, ColUpvcHub, 20);
                    MeshCyl(parts, Ls * 1.75, 0, 0, Ls * 1.75 + 0.004, 0, 0, rb + 0.0015, ColRubber, 20);
                    MeshCyl(parts, Ls * 1.75 + 0.004, 0, 0, Ls * 2.08, 0, 0, rb + 0.0045, ColInox, 8);
                    double lug = Math.Max(0.018, d1 * 0.42);
                    MeshBox(parts, Ls * 2.08 + 0.009, 0, 0, 0.018, lug, lug, ColBrass);
                }
            }
            else if (k == "UPVC_PTRAP")
            {
                double rb = r1 * 1.16 + 0.0018;
                double Ls = Math.Max(0.022, d1 * 0.42 + 0.008);
                double R = Math.Max(0.042, d1 * 0.85);
                MeshUpvcSocket(parts, 0, 0, 0, 1, 0, 0, r1, rb, Ls, ColUpvcHub, ColBore);
                MeshCyl(parts, Ls - 0.006, 0, 0, Ls + 0.004, 0, 0, rb + 0.005, "#BAE6FD", 8);
                MeshBendXZ(parts, Ls, 0, -R, R, r1, Math.PI * 0.5, Math.PI * 2.0, ColUpvc);
                MeshBendXZ(parts, Ls + 2.0 * R, 0, -R, R, r1, Math.PI, Math.PI * 0.5, ColUpvc);
                MeshUpvcSocket(parts, Ls + 2.0 * R + Ls, 0, 0, -1, 0, 0, r1, rb, Ls, ColUpvcHub, ColBore);
                double zb = -2.0 * R - r1;
                MeshCyl(parts, Ls, 0, zb + 0.004, Ls, 0, zb - 0.005, r1 * 0.52, ColUpvcHub, 14);
                MeshCyl(parts, Ls, 0, zb - 0.005, Ls, 0, zb - 0.007, r1 * 0.56, ColRubber, 14);
                MeshCyl(parts, Ls, 0, zb - 0.007, Ls, 0, zb - 0.015, r1 * 0.48, ColBrass, 6);
            }
            else if (k == "PPR_PIPE_PN10" || k == "PPR_PIPE_PN20")
            {
                bool isHot = (k == "PPR_PIPE_PN20");
                double L = 0.28;
                double rIn = isHot ? (r1 * 0.667) : (r1 * 0.818);
                MeshCyl(parts, 0, 0, 0, L, 0, 0, r1, ColPpr, 22);
                MeshBox(parts, L * 0.5, 0, r1, L - 0.002, Math.Max(0.003, d1 * 0.09), 0.0025, isHot ? ColRed : "#00E5FF");
                MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, rIn, ColBore);
                MeshHollowCap(parts, L, 0, 0, 1, 0, 0, rIn, ColBore);
            }
            else if (k == "PPR_ELBOW90" || k == "PPR_ELBOW45")
            {
                double angRad = (k == "PPR_ELBOW90" ? 90.0 : 45.0) * Math.PI / 180.0;
                double rh = r1 * 1.34 + 0.0012;
                double Ls = Math.Max(0.016, d1 * 0.55 + 0.006);
                double R = Math.Max(r1 * 1.35, d1 * 0.72);
                MeshPprHub(parts, 0, 0, 0, 1, 0, 0, r1, rh, Ls, ColPpr, ColPprHub, ColBore);
                MeshBendXY(parts, Ls, R, 0, R, rh * 0.86, -Math.PI * 0.5, -Math.PI * 0.5 + angRad, ColPpr, true, ColPprHub);
                double ex = Ls + R * Math.Sin(angRad), ey = R - R * Math.Cos(angRad);
                double tx = Math.Cos(angRad), ty = Math.Sin(angRad);
                MeshPprHub(parts, ex + tx * Ls, ey + ty * Ls, 0, -tx, -ty, 0, r1, rh, Ls, ColPpr, ColPprHub, ColBore);
            }
            else if (k == "PPR_TEE" || k == "PPR_RED_TEE")
            {
                double rh1 = r1 * 1.34 + 0.0012, rh2 = r2 * 1.34 + 0.0012;
                double Ls1 = Math.Max(0.016, d1 * 0.52 + 0.006), Ls2 = Math.Max(0.015, d2 * 0.52 + 0.006);
                double Ltot = 2.0 * Ls1 + rh2 * 2.0 + Math.Max(0.010, d1 * 0.18);
                double xm = Ltot * 0.5;
                MeshPprHub(parts, 0, 0, 0, 1, 0, 0, r1, rh1, Ls1, ColPpr, ColPprHub, ColBore);
                MeshCyl(parts, Ls1 * 0.9, 0, 0, Ltot - Ls1 * 0.9, 0, 0, r1 * 1.18, ColPpr, 20);
                MeshPprHub(parts, Ltot, 0, 0, -1, 0, 0, r1, rh1, Ls1, ColPpr, ColPprHub, ColBore);
                MeshCyl(parts, xm, 0, 0, xm, r1 * 1.20, 0, r2 * 1.18, ColPpr, 18);
                MeshPprHub(parts, xm, r1 * 1.18 + Ls2, 0, 0, -1, 0, r2, rh2, Ls2, ColPpr, ColPprHub, ColBore);
            }
            else if (k == "PPR_COUPLING" || k == "PPR_RED")
            {
                double rh1 = r1 * 1.34 + 0.0012, rh2 = r2 * 1.34 + 0.0012;
                double Ls1 = Math.Max(0.016, d1 * 0.52 + 0.006), Ls2 = Math.Max(0.015, d2 * 0.52 + 0.006);
                double Lt = (k == "PPR_COUPLING") ? Math.Max(0.006, d1 * 0.14) : Math.Max(0.014, (d1 - d2) * 0.65 + 0.010);
                MeshPprHub(parts, 0, 0, 0, 1, 0, 0, r1, rh1, Ls1, ColPpr, ColPprHub, ColBore);
                MeshCyl(parts, Ls1, 0, 0, Ls1 + Lt, 0, 0, 0.5 * (rh1 + rh2) * 0.92, ColPpr, 18);
                MeshPprHub(parts, Ls1 + Lt + Ls2, 0, 0, -1, 0, 0, r2, rh2, Ls2, ColPpr, ColPprHub, ColBore);
            }
            else if (k == "PPR_UNION")
            {
                double rh = r1 * 1.34 + 0.0012, rn = rh * 1.52 + 0.004;
                double Ls = Math.Max(0.016, d1 * 0.50 + 0.006), nutL = Math.Max(0.018, d1 * 0.55 + 0.008);
                double Ltot = 2.0 * Ls + nutL + 0.008;
                MeshPprHub(parts, 0, 0, 0, 1, 0, 0, r1, rh, Ls, ColPpr, ColPprHub, ColBore);
                MeshCyl(parts, Ls, 0, 0, Ls + 0.004, 0, 0, rn * 0.84, ColRubber, 18);
                MeshCyl(parts, Ls + 0.004, 0, 0, Ls + 0.004 + nutL, 0, 0, rn, ColPprHub, 8);
                MeshCyl(parts, Ls + 0.004 + nutL, 0, 0, Ls + 0.008 + nutL, 0, 0, rn * 0.84, ColPpr, 18);
                MeshPprHub(parts, Ltot, 0, 0, -1, 0, 0, r1, rh, Ls, ColPpr, ColPprHub, ColBore);
            }
            else if (k == "PPR_ELBOW90_FT" || k == "PPR_SOCKET_FT" || k == "PPR_SOCKET_MT")
            {
                double rh = r1 * 1.34 + 0.0012;
                double Ls = Math.Max(0.016, d1 * 0.52 + 0.006);
                double rTh = Math.Max(0.0105, (s.NominalDn > 0 ? (s.NominalDn * 0.65 + 4.0) / 1000.0 : r1 * 0.85));
                if (k == "PPR_ELBOW90_FT")
                {
                    double R = Math.Max(r1 * 1.30, 0.024), bossL = Math.Max(0.022, d1 * 0.85);
                    MeshPprHub(parts, 0, 0, 0, 1, 0, 0, r1, rh, Ls, ColPpr, ColPprHub, ColBore);
                    MeshBendXY(parts, Ls, R, 0, R, rh * 0.85, -Math.PI * 0.5, 0, ColPpr, false, ColPprHub);
                    MeshBox(parts, Ls + R, R + 0.0055, -rh * 0.82, rh * 3.2, 0.006, 0.005, ColPprHub);
                    MeshCyl(parts, Ls + R, R, 0, Ls + R, R + bossL - 0.005, 0, rh * 1.12, ColPpr, 20);
                    MeshCyl(parts, Ls + R, R + bossL - 0.0055, 0, Ls + R, R + bossL, 0, rh * 1.17, ColInox, 20);
                    MeshCyl(parts, Ls + R, R + bossL * 0.4, 0, Ls + R, R + bossL + 0.001, 0, rTh * 1.04, ColBrass, 8);
                    MeshHollowCap(parts, Ls + R, R + bossL + 0.001, 0, 0, 1, 0, rTh * 0.72, ColBore);
                }
                else if (k == "PPR_SOCKET_FT")
                {
                    double bossL = Math.Max(0.020, d1 * 0.75);
                    MeshPprHub(parts, 0, 0, 0, 1, 0, 0, r1, rh, Ls, ColPpr, ColPprHub, ColBore);
                    MeshCyl(parts, Ls, 0, 0, Ls + bossL - 0.005, 0, 0, rh * 1.12, ColPpr, 20);
                    MeshCyl(parts, Ls + bossL - 0.0055, 0, 0, Ls + bossL, 0, 0, rh * 1.17, ColInox, 20);
                    MeshCyl(parts, Ls + bossL * 0.4, 0, 0, Ls + bossL + 0.001, 0, 0, rTh * 1.04, ColBrass, 8);
                    MeshHollowCap(parts, Ls + bossL + 0.001, 0, 0, 1, 0, 0, rTh * 0.72, ColBore);
                }
                else
                {
                    double hexL = Math.Max(0.010, d1 * 0.38), thL = Math.Max(0.018, d1 * 0.68);
                    MeshPprHub(parts, 0, 0, 0, 1, 0, 0, r1, rh, Ls, ColPpr, ColPprHub, ColBore);
                    MeshCyl(parts, Ls, 0, 0, Ls + hexL, 0, 0, rh * 1.15, ColBrass, 6);
                    int nR = 6;
                    double st = thL / nR;
                    for (int i = 0; i < nR; i++)
                    {
                        double x0 = Ls + hexL + i * st;
                        double rt = rTh * (1.0 - 0.012 * i);
                        MeshCyl(parts, x0, 0, 0, x0 + st * 0.55, 0, 0, rt, ColBrass, 18);
                        MeshCyl(parts, x0 + st * 0.55, 0, 0, x0 + st, 0, 0, rt * 0.92, ColBrassDark, 18);
                    }
                    MeshHollowCap(parts, Ls + hexL + thL, 0, 0, 1, 0, 0, rTh * 0.68, ColBore);
                }
            }
            else if (k == "PPR_CROSSOVER")
            {
                double rh = r1 * 1.34 + 0.0012, Ls = Math.Max(0.016, d1 * 0.55 + 0.006);
                double span = Math.Max(0.130, d1 * 5.2), hArch = Math.Max(0.038, d1 * 1.65);
                MeshPprHub(parts, 0, 0, 0, 1, 0, 0, r1, rh, Ls, ColPpr, ColPprHub, ColBore);
                int nS = 12;
                for (int i = 0; i < nS; i++)
                {
                    double t0 = i / (double)nS, t1 = (i + 1) / (double)nS;
                    MeshCyl(parts, Ls + span * t0, 0, hArch * Math.Sin(Math.PI * t0),
                                   Ls + span * t1, 0, hArch * Math.Sin(Math.PI * t1), r1, ColPpr, 16);
                }
                MeshPprHub(parts, 2.0 * Ls + span, 0, 0, -1, 0, 0, r1, rh, Ls, ColPpr, ColPprHub, ColBore);
            }
            else
            {
                // NHÓM 03: VAN BI, VAN 1 CHIỀU, KHỚP NỐI MỀM & PHỤ KIỆN TRẠM LOD 400
                bool isFlanged = k.EndsWith("_FL") || k == "CHECK_WAFER" || k == "VALVE_BUTTERFLY" ||
                                 k == "FOOTVALVE" || k == "FLANGE_ADAPTER" || (k == "VALVE_PRV" && s.NominalDn >= 50);
                double rf = r1 * 1.72 + 0.018;
                double tf = Math.Max(0.009, r1 * 0.24 + 0.005);
                double hexL = Math.Max(0.013, r1 * 0.65 + 0.004);

                if (k == "VALVE_BALL_TH" || k == "VALVE_BALL_PPR" || k == "VALVE_BALL_FL")
                {
                    double L = isFlanged ? Math.Max(0.115, d1 * 1.65 + 0.045) : Math.Max(0.068, d1 * 2.15 + 0.016);
                    double xm = L * 0.5;
                    string bCol = isFlanged ? ColCastBlue : (k == "VALVE_BALL_PPR" ? ColPpr : ColBrass);
                    if (isFlanged)
                    {
                        MeshFlangeLod400(parts, 0, 0, 0, 1, 0, 0, r1, rf, tf, false, ColFlange, ColInox, ColBore);
                        MeshFlangeLod400(parts, L, 0, 0, 1, 0, 0, r1, rf, tf, true, ColFlange, ColInox, ColBore);
                        MeshFlangeLod400(parts, L * 0.43, 0, 0, 1, 0, 0, r1 * 1.08, r1 * 1.56, 0.006, false, ColFlange, ColInox, "");
                    }
                    else
                    {
                        int sd = (k == "VALVE_BALL_PPR") ? 8 : 6;
                        double rEnd = (k == "VALVE_BALL_PPR") ? r1 * 1.50 : r1 * 1.22;
                        MeshCyl(parts, 0, 0, 0, hexL, 0, 0, rEnd, bCol, sd);
                        MeshCyl(parts, L - hexL, 0, 0, L, 0, 0, rEnd, bCol, sd);
                        MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1 * 0.76, ColBore);
                        MeshHollowCap(parts, L, 0, 0, 1, 0, 0, r1 * 0.76, ColBore);
                    }
                    double xIn = isFlanged ? tf : hexL;
                    MeshCyl(parts, xIn, 0, 0, L - xIn, 0, 0, r1 * 1.05, bCol, 20);
                    MeshCyl(parts, xm - r1 * 0.65, 0, 0, xm + r1 * 0.65, 0, 0, r1 * 1.42, bCol, 22);
                    MeshBox(parts, xm, 0, r1 * 1.38, r1 * 0.9, r1 * 0.9, r1 * 0.3, bCol);
                    MeshCyl(parts, xm, 0, r1 * 1.48, xm, 0, r1 * 1.86, r1 * 0.42, ColBrass, 6);
                    MeshCyl(parts, xm, 0, r1 * 1.86, xm, 0, r1 * 2.30, r1 * 0.26, ColInox, 14);
                    MeshBox(parts, xm + r1 * 0.42, 0, r1 * 2.42, r1 * 0.65, r1 * 0.45, r1 * 0.42, ColInox);
                    double levL = Math.Max(0.048, L * 0.56);
                    MeshBox(parts, xm + r1 * 0.45 + levL * 0.46, 0, r1 * 2.62, levL, Math.Max(0.007, r1 * 0.50), Math.Max(0.004, r1 * 0.22), ColRed);
                }
                else if (k == "VALVE_BALL_UPVC")
                {
                    double L = Math.Max(0.078, d1 * 2.35 + 0.018), xm = L * 0.5;
                    double sockL = Math.Max(0.020, L * 0.27);
                    double rOct = r1 * 1.32 + 0.002;
                    double rBody = r1 * 1.66 + 0.003;
                    double handleL = Math.Max(0.058, L * 0.88);
                    double handleW = Math.Max(0.011, r1 * 0.65);
                    double handleH = Math.Max(0.008, r1 * 0.48);

                    MeshCyl(parts, 0, 0, 0, sockL, 0, 0, rOct, ColUpvc, 8);
                    MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1 * 0.90, ColBore);
                    MeshCyl(parts, L - sockL, 0, 0, L, 0, 0, rOct, ColUpvc, 8);
                    MeshHollowCap(parts, L, 0, 0, 1, 0, 0, r1 * 0.90, ColBore);
                    MeshCyl(parts, sockL, 0, 0, sockL + 0.005, 0, 0, (rOct + rBody) * 0.5, "#475569", 22);
                    MeshCyl(parts, sockL + 0.005, 0, 0, L - sockL - 0.005, 0, 0, rBody, ColUpvc, 24);
                    MeshCyl(parts, L - sockL - 0.005, 0, 0, L - sockL, 0, 0, (rOct + rBody) * 0.5, "#475569", 22);
                    MeshCyl(parts, xm, 0, rBody * 0.85, xm, 0, rBody + r1 * 0.45 + 0.006, r1 * 0.60, "#475569", 20);
                    MeshCyl(parts, xm, 0, rBody + r1 * 0.45 + 0.006, xm, 0, rBody + r1 * 0.95 + 0.010, r1 * 0.52, "#1D4ED8", 20);
                    MeshBox(parts, xm, 0, rBody + r1 * 1.15 + 0.012, handleL, handleW, handleH, "#1D4ED8");
                    MeshBox(parts, xm, 0, rBody + r1 * 1.15 + 0.012 + handleH * 0.55, handleL * 0.92, handleW * 0.72, 0.0025, "#3B82F6");
                }
                else if (k == "CHECK_SWING_TH" || k == "CHECK_SWING_FL")
                {
                    double L = isFlanged ? Math.Max(0.130, d1 * 1.85 + 0.050) : Math.Max(0.072, d1 * 2.25 + 0.016);
                    double xm = L * 0.5, xIn = isFlanged ? tf : hexL;
                    string bCol = isFlanged ? ColCastBlue : ColBrass;
                    if (isFlanged)
                    {
                        MeshFlangeLod400(parts, 0, 0, 0, 1, 0, 0, r1, rf, tf, false, ColFlange, ColInox, ColBore);
                        MeshFlangeLod400(parts, L, 0, 0, 1, 0, 0, r1, rf, tf, true, ColFlange, ColInox, ColBore);
                    }
                    else
                    {
                        MeshCyl(parts, 0, 0, 0, hexL, 0, 0, r1 * 1.22, ColBrass, 6);
                        MeshCyl(parts, L - hexL, 0, 0, L, 0, 0, r1 * 1.22, ColBrass, 6);
                        MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1 * 0.76, ColBore);
                        MeshHollowCap(parts, L, 0, 0, 1, 0, 0, r1 * 0.76, ColBore);
                    }
                    MeshCyl(parts, xIn, 0, 0, L - xIn, 0, 0, r1 * 1.06, bCol, 20);
                    MeshCyl(parts, xm - r1 * 0.75, 0, r1 * 0.12, xm + r1 * 0.75, 0, r1 * 0.12, r1 * 1.44, bCol, 22);
                    MeshCyl(parts, xm, 0, r1 * 1.10, xm, 0, r1 * 1.88, r1 * 0.96, bCol, 20);
                    MeshCyl(parts, xm, 0, r1 * 1.88, xm, 0, r1 * 2.18, r1 * 1.28, isFlanged ? ColFlange : ColBrass, isFlanged ? 22 : 6);
                    if (isFlanged)
                    {
                        for (int bi = 0; bi < 6; bi++)
                        {
                            double th = 2.0 * Math.PI * bi / 6.0;
                            MeshCyl(parts, xm + r1 * Math.Cos(th), r1 * Math.Sin(th), r1 * 2.18,
                                           xm + r1 * Math.Cos(th), r1 * Math.Sin(th), r1 * 2.40, Math.Max(0.0025, r1 * 0.14), ColInox, 6);
                        }
                    }
                    MeshCyl(parts, L * 0.36, -r1 * 1.50, r1 * 0.72, L * 0.36, r1 * 1.50, r1 * 0.72, Math.Max(0.0035, r1 * 0.28), ColBrass, 6);
                    MeshBox(parts, xm, -r1 * 1.46, 0, L * 0.24, 0.004, Math.Max(0.005, r1 * 0.26), ColYellow);
                }
                else if (k == "CHECK_SPRING_TH" || k == "CHECK_WAFER")
                {
                    double L = (k == "CHECK_WAFER") ? Math.Max(0.042, d1 * 0.55 + 0.016) : Math.Max(0.064, d1 * 2.0 + 0.014);
                    if (k == "CHECK_WAFER")
                    {
                        double rb = r1 * 1.38 + 0.008;
                        MeshCyl(parts, 0, 0, 0, L, 0, 0, rb, ColCastBlue, 24);
                        MeshBox(parts, L * 0.5, 0, rb + 0.008, L * 0.5, 0.016, 0.018, ColInox);
                        MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1 * 0.84, ColBore);
                        MeshHollowCap(parts, L, 0, 0, 1, 0, 0, r1 * 0.84, ColBore);
                    }
                    else
                    {
                        MeshCyl(parts, 0, 0, 0, hexL, 0, 0, r1 * 1.18, ColBrass, 6);
                        MeshCyl(parts, hexL, 0, 0, L - hexL, 0, 0, r1 * 1.36, ColBrassDark, 20);
                        MeshCyl(parts, L * 0.46, 0, 0, L * 0.52, 0, 0, r1 * 1.44, ColBrass, 20);
                        MeshCyl(parts, L - hexL, 0, 0, L, 0, 0, r1 * 1.18, ColBrass, 6);
                        MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1 * 0.76, ColBore);
                        MeshHollowCap(parts, L, 0, 0, 1, 0, 0, r1 * 0.76, ColBore);
                    }
                }
                else if (k == "FLEX_RUBBER_FL")
                {
                    double L = Math.Max(0.115, d1 * 1.25 + 0.065), xm = L * 0.5;
                    double sp = (L - 2.0 * tf) * 0.5;
                    MeshFlangeLod400(parts, 0, 0, 0, 1, 0, 0, r1, rf, tf, false, ColInox, "#E2E8F0", ColBore);
                    MeshCyl(parts, tf, 0, 0, tf + sp * 0.88, 0, 0, r1 * 1.44, ColRubber, 22);
                    MeshCyl(parts, xm - 0.005, 0, 0, xm + 0.005, 0, 0, r1 * 1.18, ColRed, 22);
                    MeshCyl(parts, xm + 0.005, 0, 0, L - tf, 0, 0, r1 * 1.44, ColRubber, 22);
                    MeshFlangeLod400(parts, L, 0, 0, 1, 0, 0, r1, rf, tf, true, ColInox, "#E2E8F0", ColBore);
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                    {
                        double ze = sgn * (rf + 0.004);
                        MeshBox(parts, tf * 0.5, 0, ze - sgn * 0.003, tf, 0.014, 0.012, ColInoxDark);
                        MeshBox(parts, L - tf * 0.5, 0, ze - sgn * 0.003, tf, 0.014, 0.012, ColInoxDark);
                        MeshCyl(parts, -0.007, 0, ze, L + 0.007, 0, ze, 0.003, "#E2E8F0", 10);
                    }
                }
                else if (k == "FLEX_INOX_TH" || k == "FLEX_INOX_FL")
                {
                    double L = isFlanged ? Math.Max(0.170, d1 * 2.1 + 0.070) : Math.Max(0.160, d1 * 4.2 + 0.040);
                    double xEnd = isFlanged ? tf : hexL;
                    double ferr = Math.Max(0.010, r1 * 0.65);
                    if (isFlanged)
                    {
                        MeshFlangeLod400(parts, 0, 0, 0, 1, 0, 0, r1, rf, tf, false, ColInox, "#E2E8F0", ColBore);
                        MeshFlangeLod400(parts, L, 0, 0, 1, 0, 0, r1, rf, tf, true, ColInox, "#E2E8F0", ColBore);
                    }
                    else
                    {
                        MeshCyl(parts, 0, 0, 0, hexL, 0, 0, r1 * 1.45, ColBrass, 6);
                        MeshCyl(parts, L - hexL, 0, 0, L, 0, 0, r1 * 1.45, ColBrass, 6);
                        MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1 * 0.78, ColBore);
                        MeshHollowCap(parts, L, 0, 0, 1, 0, 0, r1 * 0.78, ColBore);
                    }
                    MeshCyl(parts, xEnd, 0, 0, xEnd + ferr, 0, 0, r1 * 1.22, "#E2E8F0", 18);
                    MeshCyl(parts, L - xEnd - ferr, 0, 0, L - xEnd, 0, 0, r1 * 1.22, "#E2E8F0", 18);
                    double xb0 = xEnd + ferr, xb1 = L - xEnd - ferr;
                    int nw = 10;
                    double ws = (xb1 - xb0) / nw;
                    for (int i = 0; i < nw; i++)
                    {
                        double wx = xb0 + i * ws;
                        MeshCyl(parts, wx, 0, 0, wx + ws * 0.5, 0, 0, r1 * 1.05, ColInox, 18);
                        MeshCyl(parts, wx + ws * 0.5, 0, 0, wx + ws, 0, 0, r1 * 0.93, ColInoxDark, 18);
                    }
                }
                else if (k == "STRAINER_Y_TH" || k == "STRAINER_Y_FL")
                {
                    double L = isFlanged ? Math.Max(0.150, d1 * 2.1 + 0.055) : Math.Max(0.082, d1 * 2.4 + 0.020);
                    double xIn = isFlanged ? tf : hexL;
                    string bCol = isFlanged ? ColCastBlue : ColBrass;
                    if (isFlanged)
                    {
                        MeshFlangeLod400(parts, 0, 0, 0, 1, 0, 0, r1, rf, tf, false, ColFlange, ColInox, ColBore);
                        MeshFlangeLod400(parts, L, 0, 0, 1, 0, 0, r1, rf, tf, true, ColFlange, ColInox, ColBore);
                    }
                    else
                    {
                        MeshCyl(parts, 0, 0, 0, hexL, 0, 0, r1 * 1.22, ColBrass, 6);
                        MeshCyl(parts, L - hexL, 0, 0, L, 0, 0, r1 * 1.22, ColBrass, 6);
                        MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1 * 0.76, ColBore);
                        MeshHollowCap(parts, L, 0, 0, 1, 0, 0, r1 * 0.76, ColBore);
                    }
                    MeshCyl(parts, xIn, 0, 0, L - xIn, 0, 0, r1 * 1.06, bCol, 20);
                    double xp = L * 0.36, pLen = Math.Max(0.036, L * 0.46), c45 = Math.Cos(Math.PI * 0.25);
                    double ex = xp + c45 * pLen, ez = -c45 * pLen;
                    MeshCyl(parts, xp, 0, 0, ex, 0, ez, r1 * 0.92, bCol, 18);
                    MeshCyl(parts, ex, 0, ez, ex + c45 * 0.010, 0, ez - c45 * 0.010, r1 * 1.38, isFlanged ? ColFlange : ColBrass, isFlanged ? 20 : 6);
                    MeshCyl(parts, ex + c45 * 0.010, 0, ez - c45 * 0.010, ex + c45 * 0.020, 0, ez - c45 * 0.020, Math.Max(0.005, r1 * 0.38), ColBrass, 6);
                }
                else if (k == "VALVE_GATE_TH" || k == "VALVE_GATE_FL")
                {
                    double L = isFlanged ? Math.Max(0.115, d1 * 1.35 + 0.055) : Math.Max(0.064, d1 * 1.9 + 0.016);
                    double xm = L * 0.5, xIn = isFlanged ? tf : hexL;
                    string bCol = isFlanged ? ColCastBlue : ColBrass;
                    if (isFlanged)
                    {
                        MeshFlangeLod400(parts, 0, 0, 0, 1, 0, 0, r1, rf, tf, false, ColFlange, ColInox, ColBore);
                        MeshFlangeLod400(parts, L, 0, 0, 1, 0, 0, r1, rf, tf, true, ColFlange, ColInox, ColBore);
                    }
                    else
                    {
                        MeshCyl(parts, 0, 0, 0, hexL, 0, 0, r1 * 1.22, ColBrass, 6);
                        MeshCyl(parts, L - hexL, 0, 0, L, 0, 0, r1 * 1.22, ColBrass, 6);
                        MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1 * 0.76, ColBore);
                        MeshHollowCap(parts, L, 0, 0, 1, 0, 0, r1 * 0.76, ColBore);
                    }
                    MeshCyl(parts, xIn, 0, 0, L - xIn, 0, 0, r1 * 1.04, bCol, 20);
                    MeshBox(parts, xm, 0, r1 * 0.52, Math.Max(0.020, L * 0.34), r1 * 2.25, r1 * 2.55, bCol);
                    MeshBox(parts, xm, 0, r1 * 1.85, Math.Max(0.026, L * 0.42), r1 * 2.48, 0.008, isFlanged ? ColFlange : ColBrass);
                    MeshCyl(parts, xm, 0, r1 * 1.88, xm, 0, r1 * 2.45, Math.Max(0.006, r1 * 0.48), ColBrass, 6);
                    MeshCyl(parts, xm, 0, r1 * 2.45, xm, 0, r1 * 3.12, Math.Max(0.004, r1 * 0.22), ColInox, 12);
                    double rw = Math.Max(0.024, r1 * 1.28 + 0.008);
                    MeshBendXY(parts, xm, 0, r1 * 3.10, rw, Math.Max(0.0035, r1 * 0.16), 0, 2.0 * Math.PI, ColRed, false, "");
                    MeshBox(parts, xm, 0, r1 * 3.10, 2.0 * rw, 0.005, 0.004, ColRed);
                    MeshBox(parts, xm, 0, r1 * 3.10, 0.005, 2.0 * rw, 0.004, ColRed);
                    MeshCyl(parts, xm, 0, r1 * 3.10, xm, 0, r1 * 3.32, Math.Max(0.005, r1 * 0.28), ColBrass, 6);
                }
                else if (k == "VALVE_BUTTERFLY")
                {
                    double L = Math.Max(0.044, d1 * 0.42 + 0.022), xm = L * 0.5, rb = r1 * 1.36 + 0.010;
                    MeshCyl(parts, 0, 0, 0, L, 0, 0, rb, ColCastBlue, 24);
                    MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1 * 0.86, ColBore);
                    MeshHollowCap(parts, L, 0, 0, 1, 0, 0, r1 * 0.86, ColBore);
                    MeshCyl(parts, xm, 0, rb - 0.002, xm, 0, rb + r1 * 0.95 + 0.024, Math.Max(0.008, r1 * 0.28), ColCastBlue, 16);
                    MeshCyl(parts, xm, 0, rb + r1 * 0.95 + 0.024, xm, 0, rb + r1 * 0.95 + 0.029, Math.Max(0.022, r1 * 0.65), ColInox, 18);
                    double levL = Math.Max(0.075, r1 * 1.8);
                    MeshBox(parts, xm + levL * 0.42, 0, rb + r1 * 0.95 + 0.034, levL, 0.012, 0.007, ColRed);
                }
                else if (k == "METER_WATER_TH" || k == "METER_WATER_FL")
                {
                    double L = isFlanged ? Math.Max(0.155, d1 * 1.9 + 0.065) : Math.Max(0.115, d1 * 3.1 + 0.035);
                    double xm = L * 0.5, xIn = isFlanged ? tf : hexL;
                    double rDial = Math.Max(0.026, r1 * 0.85 + 0.014);
                    if (isFlanged)
                    {
                        MeshFlangeLod400(parts, 0, 0, 0, 1, 0, 0, r1, rf, tf, false, ColFlange, ColInox, ColBore);
                        MeshFlangeLod400(parts, L, 0, 0, 1, 0, 0, r1, rf, tf, true, ColFlange, ColInox, ColBore);
                    }
                    else
                    {
                        MeshCyl(parts, 0, 0, 0, hexL, 0, 0, r1 * 1.35, ColBrass, 6);
                        MeshCyl(parts, L - hexL, 0, 0, L, 0, 0, r1 * 1.35, ColBrass, 6);
                        MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1 * 0.76, ColBore);
                        MeshHollowCap(parts, L, 0, 0, 1, 0, 0, r1 * 0.76, ColBore);
                    }
                    MeshCyl(parts, xIn, 0, 0, L - xIn, 0, 0, r1 * 1.04, ColCastBlue, 20);
                    MeshCyl(parts, xm, 0, r1 * 0.4, xm, 0, r1 * 1.55 + 0.014, rDial * 0.92, ColCastBlue, 22);
                    MeshCyl(parts, xm, 0, r1 * 1.55 + 0.014, xm, 0, r1 * 1.55 + 0.022, rDial, ColBrass, 22);
                    MeshCyl(parts, xm, 0, r1 * 1.55 + 0.022, xm, 0, r1 * 1.55 + 0.025, rDial * 0.84, ColWhite, 22);
                    MeshBox(parts, xm, rDial * 0.16, r1 * 1.55 + 0.026, rDial * 0.82, rDial * 0.28, 0.002, ColBore);
                    // Nắp lật bảo vệ mở 65°
                    MeshCyl(parts, xm, rDial * 1.35, r1 * 1.55 + 0.022 + rDial * 0.88,
                                   xm, rDial * 1.35 + 0.004, r1 * 1.55 + 0.020 + rDial * 0.88, rDial * 0.96, ColFlange, 22);
                }
                else if (k == "VALVE_PRV")
                {
                    double L = Math.Max(0.125, d1 * 1.9 + 0.050), xm = L * 0.5, xIn = isFlanged ? tf : hexL;
                    if (isFlanged)
                    {
                        MeshFlangeLod400(parts, 0, 0, 0, 1, 0, 0, r1, rf, tf, false, ColFlange, ColInox, ColBore);
                        MeshFlangeLod400(parts, L, 0, 0, 1, 0, 0, r1, rf, tf, true, ColFlange, ColInox, ColBore);
                    }
                    else
                    {
                        MeshCyl(parts, 0, 0, 0, hexL, 0, 0, r1 * 1.25, ColBrass, 6);
                        MeshCyl(parts, L - hexL, 0, 0, L, 0, 0, r1 * 1.25, ColBrass, 6);
                    }
                    MeshCyl(parts, xIn, 0, 0, L - xIn, 0, 0, r1 * 1.06, ColCastBlue, 20);
                    MeshCyl(parts, xm, 0, r1 * 0.4, xm, 0, r1 * 1.4 + 0.012, r1 * 1.55 + 0.008, ColCastBlue, 22);
                    MeshCyl(parts, xm, 0, r1 * 1.4 + 0.012, xm, 0, r1 * 2.2 + 0.032, r1 * 0.92, ColCastBlue, 18);
                    MeshCyl(parts, xm, 0, r1 * 2.2 + 0.032, xm, 0, r1 * 2.2 + 0.046, 0.009, ColBrass, 6);
                    MeshCyl(parts, xm, -(r1 * 1.55 + 0.016), r1 * 0.7, xm, -(r1 * 1.55 + 0.024), r1 * 0.7, 0.022, ColWhite, 20);
                }
                else if (k == "VALVE_FLOAT")
                {
                    double bodyL = Math.Max(0.055, d1 * 1.65 + 0.020), armL = Math.Max(0.140, d1 * 3.4 + 0.065), rBall = Math.Max(0.038, d1 * 0.95 + 0.018);
                    MeshCyl(parts, 0, 0, 0, hexL, 0, 0, r1 * 1.28, ColBrass, 6);
                    MeshCyl(parts, hexL, 0, 0, bodyL, 0, 0, r1 * 1.08, ColBrass, 18);
                    MeshCyl(parts, bodyL * 0.72, 0, 0, bodyL * 0.72, 0, -r1 * 1.9, r1 * 0.95, ColBrass, 18);
                    MeshCyl(parts, bodyL, 0, r1 * 0.75, bodyL + armL, 0, -rBall * 0.45, Math.Max(0.004, r1 * 0.14), ColInox, 10);
                    MeshCyl(parts, bodyL + armL + rBall * 0.15, 0, -rBall * 0.45, bodyL + armL + rBall * 1.55, 0, -rBall * 0.45, rBall, ColInox, 22);
                }
                else if (k == "VALVE_AIR")
                {
                    double rCh = Math.Max(0.032, r1 * 1.85 + 0.014), hCh = Math.Max(0.085, d1 * 2.4 + 0.045);
                    MeshCyl(parts, 0, 0, 0, 0, 0, hexL, r1 * 1.25, ColBrass, 6);
                    MeshCyl(parts, 0, 0, hexL, 0, 0, hexL + hCh, rCh, ColCastBlue, 22);
                    MeshCyl(parts, 0, 0, hexL + hCh, 0, 0, hexL + hCh + 0.010, rCh * 1.15, ColFlange, 22);
                    MeshCyl(parts, 0, 0, hexL + hCh + 0.010, 0, 0, hexL + hCh + 0.022, r1 * 0.85 + 0.006, ColBrass, 6);
                }
                else if (k == "FOOTVALVE")
                {
                    double L = Math.Max(0.135, d1 * 1.85 + 0.055), bL = L * 0.48;
                    MeshFlangeLod400(parts, 0, 0, 0, 1, 0, 0, r1, rf, tf, false, ColFlange, ColInox, ColBore);
                    MeshCyl(parts, tf, 0, 0, L - bL, 0, 0, r1 * 1.34, ColCastBlue, 22);
                    MeshCyl(parts, L - bL, 0, 0, L, 0, 0, r1 * 1.16, ColInox, 18);
                }
                else if (k == "FLANGE_ADAPTER")
                {
                    double L = Math.Max(0.055, d1 * 0.72 + 0.024);
                    MeshFlangeLod400(parts, 0, 0, 0, 1, 0, 0, r1, rf, tf, false, ColFlange, ColInox, ColBore);
                    MeshCyl(parts, tf, 0, 0, L, 0, 0, r1 * 1.16, ColPpr, 22);
                    MeshHollowCap(parts, L, 0, 0, 1, 0, 0, r1 * 0.82, ColBore);
                }
            }
            if (k.StartsWith("HDPE_") || k.StartsWith("GI_") || k.StartsWith("INOX_"))
            {
                bool isHdpe = k.StartsWith("HDPE_");
                bool isGi = k.StartsWith("GI_");
                bool isInox = k.StartsWith("INOX_");
                bool useFlange = (isGi || isInox) && s.NominalDn >= 65;

                string cBody = isHdpe ? "#262C38" : (isGi ? "#94A3B8" : "#E2E8F0");
                string cHub = isHdpe ? (s.D1 <= 63 ? "#2596EB" : "#334155") : (isGi ? "#64748B" : "#CBD5E1");
                string cBolt = isInox ? "#F8FAFC" : "#CBD5E1";
                double rh = r1 * (isHdpe ? 1.28 : 1.24) + 0.0015;
                double rf = r1 * 1.56 + 0.016;
                double tf = Math.Max(0.012, d1 * 0.14 + 0.006);
                double Ls = useFlange ? tf : Math.Max(0.018, d1 * 0.48 + 0.008);
                double R = Math.Max(r1 * 1.45, d1 * 0.80);

                if (k.EndsWith("_PIPE"))
                {
                    double L = Math.Min(0.45, (s.L > 50 ? s.L : 1000.0) / 1000.0);
                    MeshCyl(parts, 0, 0, 0, L, 0, 0, r1, cBody, 22);
                    MeshHollowCap(parts, 0, 0, 0, -1, 0, 0, r1 * 0.84, ColBore);
                    MeshHollowCap(parts, L, 0, 0, 1, 0, 0, r1 * 0.84, ColBore);
                    if (isHdpe)
                    {
                        MeshCyl(parts, 0.002, r1 * 0.99, 0, L - 0.002, r1 * 0.99, 0, Math.Max(0.0018, r1 * 0.08), "#2596EB", 8);
                        MeshCyl(parts, 0.002, -r1 * 0.99, 0, L - 0.002, -r1 * 0.99, 0, Math.Max(0.0018, r1 * 0.08), "#2596EB", 8);
                    }
                }
                else if (k.EndsWith("_ELBOW90") || k.EndsWith("_ELBOW45"))
                {
                    double angRad = (k.EndsWith("_ELBOW90") ? 90.0 : 45.0) * Math.PI / 180.0;
                    double ex = Ls + R * Math.Sin(angRad), ey = R - R * Math.Cos(angRad);
                    double tx = Math.Cos(angRad), ty = Math.Sin(angRad);
                    if (useFlange)
                    {
                        MeshFlangeLod400(parts, 0, 0, 0, 1, 0, 0, r1, rf, tf, false, cHub, cBolt, ColBore);
                        MeshFlangeLod400(parts, ex + tx * tf, ey + ty * tf, 0, -tx, -ty, 0, r1, rf, tf, false, cHub, cBolt, ColBore);
                    }
                    else
                    {
                        MeshCyl(parts, 0, 0, 0, Ls, 0, 0, rh, cHub, 20);
                        MeshCyl(parts, ex, ey, 0, ex + tx * Ls, ey + ty * Ls, 0, rh, cHub, 20);
                        if (isInox)
                        {
                            MeshCyl(parts, Ls * 0.55, 0, 0, Ls * 0.72, 0, 0, rh * 1.06, ColRubber, 18);
                            MeshCyl(parts, ex + tx * Ls * 0.28, ey + ty * Ls * 0.28, 0, ex + tx * Ls * 0.45, ey + ty * Ls * 0.45, 0, rh * 1.06, ColRubber, 18);
                        }
                    }
                    MeshBendXY(parts, Ls, R, 0, R, r1, -Math.PI * 0.5, -Math.PI * 0.5 + angRad, cBody, false, cHub);
                }
                else if (k.EndsWith("_TEE") || k.EndsWith("_RED_TEE"))
                {
                    double Ltot = 2.0 * Ls + r2 * 2.4 + Math.Max(0.014, d1 * 0.22);
                    double xm = Ltot * 0.5;
                    double bH = r1 * 1.15 + Ls;
                    MeshCyl(parts, 0, 0, 0, Ltot, 0, 0, r1, cBody, 20);
                    MeshCyl(parts, xm, 0, 0, xm, bH, 0, r2, cBody, 18);
                    if (useFlange)
                    {
                        MeshFlangeLod400(parts, 0, 0, 0, 1, 0, 0, r1, rf, tf, false, cHub, cBolt, ColBore);
                        MeshFlangeLod400(parts, Ltot, 0, 0, -1, 0, 0, r1, rf, tf, false, cHub, cBolt, ColBore);
                        MeshFlangeLod400(parts, xm, bH, 0, 0, -1, 0, r2, r2 * 1.56 + 0.014, tf, false, cHub, cBolt, ColBore);
                    }
                    else
                    {
                        MeshCyl(parts, 0, 0, 0, Ls, 0, 0, rh, cHub, 20);
                        MeshCyl(parts, Ltot - Ls, 0, 0, Ltot, 0, 0, rh, cHub, 20);
                        MeshCyl(parts, xm, bH - Ls, 0, xm, bH, 0, r2 * 1.26 + 0.0015, cHub, 18);
                    }
                }
                else if (k.EndsWith("_RED"))
                {
                    double Lt = Math.Max(0.026, Math.Abs(d1 - d2) * 1.1 + 0.018);
                    double Ltot = 2.0 * Ls + Lt;
                    MeshCyl(parts, 0, 0, 0, Ls, 0, 0, rh, cHub, 20);
                    MeshCyl(parts, Ls, 0, 0, Ls + Lt, 0, 0, 0.5 * (r1 + r2), cBody, 20);
                    MeshCyl(parts, Ls + Lt, 0, 0, Ltot, 0, 0, r2 * 1.24 + 0.0012, cHub, 18);
                }
                else if (k.EndsWith("_FLANGE"))
                {
                    double L = Math.Max(0.060, d1 * 0.75 + 0.026);
                    MeshFlangeLod400(parts, 0, 0, 0, 1, 0, 0, r1, rf, tf, false, cHub, cBolt, ColBore);
                    MeshFlangeLod400(parts, tf + 0.004, 0, 0, 1, 0, 0, r1, rf, tf, true, cHub, cBolt, ColBore);
                    MeshCyl(parts, 2.0 * tf + 0.004, 0, 0, L, 0, 0, r1, cBody, 20);
                }
                else if (k.EndsWith("_UNION") || k.EndsWith("_COUPLING"))
                {
                    double Ltot = 2.0 * Ls + Math.Max(0.014, d1 * 0.35);
                    MeshCyl(parts, 0, 0, 0, Ls, 0, 0, rh, cHub, 20);
                    MeshCyl(parts, Ls, 0, 0, Ltot - Ls, 0, 0, rh * (k.EndsWith("_UNION") ? 1.18 : 0.96), cBody, 20);
                    MeshCyl(parts, Ltot - Ls, 0, 0, Ltot, 0, 0, rh, cHub, 20);
                }
                else // ENDCAP
                {
                    double Ltot = Ls + Math.Max(0.012, d1 * 0.25);
                    MeshCyl(parts, 0, 0, 0, Ls, 0, 0, rh, cHub, 20);
                    MeshCyl(parts, Ls, 0, 0, Ltot, 0, 0, r1, cBody, 20);
                }
            }

            return parts;
        }

        private static List<Lod300Part> BuildLegacyTbvsMeshParts(string blockName)
        {
            string u = (blockName ?? "").ToUpperInvariant();
            List<Lod300Part> parts = new List<Lod300Part>();
            if (u.Contains("BAN_CAU") || u.Contains("TOILET") || u.Contains("WC"))
            {
                MeshCyl(parts, 0, -0.08, 0, 0, -0.08, 0.39, 0.17, "#F8FAFC", 20);
                MeshCyl(parts, 0, 0.06, 0.16, 0, 0.06, 0.41, 0.19, "#F8FAFC", 22);
                MeshBox(parts, 0, -0.23, 0.58, 0.38, 0.17, 0.36, "#F8FAFC");
                MeshBox(parts, 0, -0.23, 0.77, 0.40, 0.19, 0.03, "#E2E8F0");
                MeshCyl(parts, 0, -0.23, 0.78, 0, -0.23, 0.80, 0.025, "#CBD5E1", 14);
                return parts;
            }
            if (u.Contains("LAVABO"))
            {
                MeshBox(parts, 0, 0, 0.76, 0.55, 0.45, 0.16, "#F8FAFC");
                MeshBox(parts, 0, 0.03, 0.845, 0.44, 0.32, 0.015, "#CBD5E1");
                MeshCyl(parts, 0, -0.15, 0.84, 0, -0.15, 0.98, 0.022, "#E2E8F0", 14);
                MeshCyl(parts, 0, -0.15, 0.96, 0, -0.03, 0.96, 0.015, "#E2E8F0", 12);
                MeshCyl(parts, 0, 0, 0.48, 0, 0, 0.68, 0.025, "#94A3B8", 14);
                return parts;
            }
            if (u.Contains("RUA_BAT") || u.Contains("KITCHENSINK"))
            {
                MeshBox(parts, 0, 0, 0.80, 0.82, 0.46, 0.04, "#CBD5E1");
                MeshBox(parts, -0.19, 0, 0.70, 0.36, 0.38, 0.20, "#94A3B8");
                MeshBox(parts, 0.19, 0, 0.70, 0.36, 0.38, 0.20, "#94A3B8");
                MeshCyl(parts, 0, -0.18, 0.82, 0, -0.18, 1.08, 0.018, "#E2E8F0", 14);
                MeshCyl(parts, 0, -0.18, 1.07, 0, -0.02, 1.04, 0.014, "#E2E8F0", 12);
                return parts;
            }
            if (u.Contains("SEN_TAM") || u.Contains("SHOWER"))
            {
                MeshBox(parts, 0, 0, 1.0, 0.18, 0.08, 0.06, "#E2E8F0");
                MeshCyl(parts, 0, 0, 1.0, 0, 0, 2.05, 0.014, "#E2E8F0", 14);
                MeshCyl(parts, 0, 0, 2.05, 0, 0.32, 2.05, 0.014, "#E2E8F0", 14);
                MeshCyl(parts, 0, 0.32, 1.99, 0, 0.32, 2.03, 0.11, "#CBD5E1", 22);
                return parts;
            }
            if (u.Contains("TIEU_NAM") || u.Contains("URINAL"))
            {
                MeshCyl(parts, 0, 0, 0.45, 0, 0, 0.98, 0.16, "#F8FAFC", 20);
                MeshCyl(parts, 0, 0, 0.98, 0, 0, 1.15, 0.016, "#E2E8F0", 14);
                return parts;
            }
            if (u.Contains("PHEU_THU") || u.Contains("FLOORDRAIN"))
            {
                MeshBox(parts, 0, 0, 0.008, 0.15, 0.15, 0.016, "#CBD5E1");
                MeshCyl(parts, 0, 0, -0.09, 0, 0, 0.010, 0.045, "#94A3B8", 18);
                return parts;
            }
            if (u.Contains("HO_GA"))
            {
                MeshBox(parts, 0, 0, 0.40, 0.60, 0.60, 0.80, "#64748B");
                MeshBox(parts, 0, 0, 0.82, 0.64, 0.64, 0.05, "#334155");
                return parts;
            }
            if (u.Contains("BE_TU_HOAI") || u.Contains("SEPTIC"))
            {
                MeshCyl(parts, -0.9, 0, 0.65, 0.9, 0, 0.65, 0.65, "#0284C7", 24);
                MeshCyl(parts, -0.5, 0, 1.30, -0.5, 0, 1.45, 0.22, "#334155", 18);
                MeshCyl(parts, 0.5, 0, 1.30, 0.5, 0, 1.45, 0.22, "#334155", 18);
                return parts;
            }
            if (u.Contains("CUM_BOM") || u.Contains("BOOSTER"))
            {
                MeshBox(parts, 0, 0, 0.06, 1.10, 0.70, 0.12, "#334155");
                MeshCyl(parts, -0.28, 0, 0.12, -0.28, 0, 0.68, 0.11, "#2563EB", 20);
                MeshCyl(parts, 0.08, 0, 0.12, 0.08, 0, 0.68, 0.11, "#2563EB", 20);
                MeshCyl(parts, 0.40, 0, 0.12, 0.40, 0, 0.88, 0.18, "#EF4444", 22);
                return parts;
            }
            if (u.Contains("DONG_HO_DO_NUOC"))
            {
                return BuildLod400PreviewPartsByBlockName("NTT-3D-METER-WATER-TH-DN15");
            }
            if (u.Contains("VAN_CONG"))
            {
                return BuildLod400PreviewPartsByBlockName("NTT-3D-VALVE-GATE-TH-DN25");
            }
            if (u.Contains("VAN_MOT_CHIEU") || u.Contains("CHECKVALVE"))
            {
                return BuildLod400PreviewPartsByBlockName("NTT-3D-VALVE-CHECK-SWING-TH-DN25");
            }
            return null;
        }

        private static void MeshUpvcSocket(List<Lod300Part> parts, double mx, double my, double mz, double dx, double dy, double dz, double rPipe, double rBell, double lBell, string colHub, string colBore)
        {
            double bead = Math.Min(0.006, lBell * 0.22);
            double bulge = Math.Min(0.009, lBell * 0.32);
            MeshCyl(parts, mx, my, mz, mx + dx * bead, my + dy * bead, mz + dz * bead, rBell + 0.0022, "#BAE6FD", 20);
            MeshCyl(parts, mx + dx * bead, my + dy * bead, mz + dz * bead,
                           mx + dx * (bead + bulge), my + dy * (bead + bulge), mz + dz * (bead + bulge), rBell + 0.0038, colHub, 20);
            MeshCyl(parts, mx + dx * (bead + bulge), my + dy * (bead + bulge), mz + dz * (bead + bulge),
                           mx + dx * lBell, my + dy * lBell, mz + dz * lBell, rBell, colHub, 20);
            MeshHollowCap(parts, mx, my, mz, -dx, -dy, -dz, rPipe, colBore);
        }

        private static void MeshPprHub(List<Lod300Part> parts, double mx, double my, double mz, double dx, double dy, double dz, double rPipe, double rHub, double lHub, string colBody, string colRib, string colBore)
        {
            double lip = Math.Min(0.0055, lHub * 0.24);
            MeshCyl(parts, mx, my, mz, mx + dx * lip, my + dy * lip, mz + dz * lip, rHub + 0.002, colRib, 20);
            MeshCyl(parts, mx + dx * lip, my + dy * lip, mz + dz * lip, mx + dx * lHub, my + dy * lHub, mz + dz * lHub, rHub, colBody, 20);
            // 4 gân sườn gia cường 90° chuẩn LOD 400
            double ux = -dy, uy = dx, uz = 0;
            if (Math.Abs(dx) < 1e-4 && Math.Abs(dy) < 1e-4) { ux = 1; uy = 0; }
            double vx = dy * uz - dz * uy, vy = dz * ux - dx * uz, vz = dx * uy - dy * ux;
            double ribR = Math.Max(0.0016, rHub * 0.11);
            for (int ri = 0; ri < 4; ri++)
            {
                double ang = ri * Math.PI * 0.5;
                double rx = ux * Math.Cos(ang) + vx * Math.Sin(ang);
                double ry = uy * Math.Cos(ang) + vy * Math.Sin(ang);
                double rz = uz * Math.Cos(ang) + vz * Math.Sin(ang);
                MeshCyl(parts, mx + dx * lip + rx * rHub, my + dy * lip + ry * rHub, mz + dz * lip + rz * rHub,
                               mx + dx * (lHub - 0.002) + rx * rHub, my + dy * (lHub - 0.002) + ry * rHub, mz + dz * (lHub - 0.002) + rz * rHub, ribR, colRib, 8);
            }
            MeshHollowCap(parts, mx, my, mz, -dx, -dy, -dz, rPipe * 0.76, colBore);
        }

        private static void MeshFlangeLod400(List<Lod300Part> parts, double fx, double fy, double fz, double dx, double dy, double dz, double rPipe, double rFlange, double thk, bool outwardAtEnd, string colFlange, string colBolt, string colBore)
        {
            MeshCyl(parts, fx, fy, fz, fx + dx * thk, fy + dy * thk, fz + dz * thk, rFlange, colFlange, 24);
            double rRf = rPipe + (rFlange - rPipe) * 0.34;
            if (outwardAtEnd)
            {
                MeshCyl(parts, fx + dx * thk, fy + dy * thk, fz + dz * thk, fx + dx * (thk + 0.002), fy + dy * (thk + 0.002), fz + dz * (thk + 0.002), rRf, "#60A5FA", 20);
                MeshCyl(parts, fx + dx * (thk + 0.002), fy + dy * (thk + 0.002), fz + dz * (thk + 0.002), fx + dx * (thk + 0.003), fy + dy * (thk + 0.003), fz + dz * (thk + 0.003), rRf * 0.98, "#1E293B", 20);
                if (!string.IsNullOrEmpty(colBore)) MeshHollowCap(parts, fx + dx * (thk + 0.003), fy + dy * (thk + 0.003), fz + dz * (thk + 0.003), dx, dy, dz, rPipe * 0.80, colBore);
            }
            else
            {
                MeshCyl(parts, fx - dx * 0.002, fy - dy * 0.002, fz - dz * 0.002, fx, fy, fz, rRf, "#60A5FA", 20);
                MeshCyl(parts, fx - dx * 0.003, fy - dy * 0.003, fz - dz * 0.003, fx - dx * 0.002, fy - dy * 0.002, fz - dz * 0.002, rRf * 0.98, "#1E293B", 20);
                if (!string.IsNullOrEmpty(colBore)) MeshHollowCap(parts, fx - dx * 0.003, fy - dy * 0.003, fz - dz * 0.003, -dx, -dy, -dz, rPipe * 0.80, colBore);
            }

            int nB = rFlange >= 0.085 ? 8 : 4;
            double rBc = rPipe + (rFlange - rPipe) * 0.64;
            double rB = Math.Max(0.0022, (rFlange - rPipe) * 0.14);
            for (int i = 0; i < nB; i++)
            {
                double th = 2.0 * Math.PI * i / nB + Math.PI / nB;
                double by = rBc * Math.Cos(th), bz = rBc * Math.Sin(th);
                MeshCyl(parts, fx - dx * 0.0036, fy + by, fz + bz, fx + dx * (thk + 0.0036), fy + by, fz + bz, rB, colBolt, 6);
            }
        }

        private static void MeshHollowCap(List<Lod300Part> parts, double x, double y, double z, double ox, double oy, double oz, double rBore, string colBore)
        {
            MeshCyl(parts, x - ox * 0.0005, y - oy * 0.0005, z - oz * 0.0005,
                           x + ox * 0.0012, y + oy * 0.0012, z + oz * 0.0012, Math.Max(0.002, rBore), colBore, 18);
        }

        private static void MeshBendXY(List<Lod300Part> parts, double cx, double cy, double cz, double rBend, double rTube, double a0, double a1, string col, bool addRib, string colRib)
        {
            // Cung Torus 3D mượt tuyệt đối (1 khối liền mạch duy nhất, KHÔNG ghép trụ răng cưa!)
            double start = Math.Min(a0, a1);
            double sweep = Math.Abs(a1 - a0);
            if (sweep < 0.01) return;
            parts.Add(new Lod300Part
            {
                Type = Lod300PrimType.TorusXY,
                LocalX = cx,
                LocalY = cy,
                LocalZ = cz,
                SizeX = rBend,
                SizeY = start,
                SizeZ = sweep,
                Radius = Math.Max(0.002, rTube),
                Sides = 24,
                ColorHex = col
            });
            if (addRib && !string.IsNullOrEmpty(colRib))
            {
                parts.Add(new Lod300Part
                {
                    Type = Lod300PrimType.TorusXY,
                    LocalX = cx,
                    LocalY = cy,
                    LocalZ = cz,
                    SizeX = rBend + rTube,
                    SizeY = start,
                    SizeZ = sweep,
                    Radius = Math.Max(0.0015, rTube * 0.09),
                    Sides = 12,
                    ColorHex = colRib
                });
            }
        }

        private static void MeshBendXZ(List<Lod300Part> parts, double cx, double cy, double cz, double rBend, double rTube, double a0, double a1, string col)
        {
            int segs = 10;
            double da = (a1 - a0) / segs;
            for (int i = 0; i < segs; i++)
            {
                double t0 = a0 + i * da - Math.Sign(da) * 0.03;
                double t1 = a0 + (i + 1) * da + Math.Sign(da) * 0.03;
                MeshCyl(parts, cx + rBend * Math.Cos(t0), cy, cz + rBend * Math.Sin(t0),
                               cx + rBend * Math.Cos(t1), cy, cz + rBend * Math.Sin(t1), rTube, col, 16);
            }
        }

        private static void MeshBox(List<Lod300Part> parts, double x, double y, double z, double sx, double sy, double sz, string col)
        {
            parts.Add(new Lod300Part
            {
                Type = Lod300PrimType.Box,
                LocalX = x,
                LocalY = y,
                LocalZ = z,
                SizeX = Math.Max(0.002, sx),
                SizeY = Math.Max(0.002, sy),
                SizeZ = Math.Max(0.002, sz),
                ColorHex = col
            });
        }

        private static void MeshCyl(List<Lod300Part> parts, double x0, double y0, double z0, double x1, double y1, double z1, double r, string col, int sides)
        {
            parts.Add(new Lod300Part
            {
                Type = Lod300PrimType.Cylinder,
                LocalX = x0,
                LocalY = y0,
                LocalZ = z0,
                EndX = x1,
                EndY = y1,
                EndZ = z1,
                Radius = Math.Max(0.0015, r),
                Sides = sides,
                ColorHex = col
            });
        }

        // =========================================================================================
        // PHÂN HỆ VẼ ỐNG NƯỚC CTN LIVE JIG 60 FPS (VCTN, VCTNPL, VCTNVAN, BOQCTN)
        // =========================================================================================
        public const string RegAppPlumbingPipe = "NTT_CTN_PIPE";
        public const double CommercialPipeLengthMm = 4000.0;
        public static PlumbingPipeConfig ActivePipeConfig = new PlumbingPipeConfig();

        public static string GetPipeSystemCode(PlumbingSystemType sys)
        {
            switch (sys)
            {
                case PlumbingSystemType.HW: return "HW";
                case PlumbingSystemType.WP: return "WP";
                case PlumbingSystemType.SP: return "SP";
                case PlumbingSystemType.RW: return "RW";
                case PlumbingSystemType.VP: return "VP";
                default: return "CW";
            }
        }

        public static string GetPipeSystemNameVi(PlumbingSystemType sys)
        {
            switch (sys)
            {
                case PlumbingSystemType.HW: return "Cấp nước nóng (HW)";
                case PlumbingSystemType.WP: return "Thoát nước thải SH (WP)";
                case PlumbingSystemType.SP: return "Thoát phân (SP)";
                case PlumbingSystemType.RW: return "Thoát nước mưa (RW)";
                case PlumbingSystemType.VP: return "Thông hơi (VP)";
                default: return "Cấp nước lạnh (CW)";
            }
        }

        public static string GetPipeSystemLayer(PlumbingSystemType sys)
        {
            return "MEP_CTN_" + GetPipeSystemCode(sys);
        }

        public static short GetPipeSystemAci(PlumbingSystemType sys)
        {
            switch (sys)
            {
                case PlumbingSystemType.HW: return 1;  // Đỏ
                case PlumbingSystemType.WP: return 3;  // Xanh lá
                case PlumbingSystemType.SP: return 30; // Cam/Nâu
                case PlumbingSystemType.RW: return 6;  // Tím
                case PlumbingSystemType.VP: return 4;  // Cyan
                default: return 5;                     // Xanh dương
            }
        }

        public static string GetPipeSystemColorHex(PlumbingSystemType sys)
        {
            switch (sys)
            {
                case PlumbingSystemType.HW: return "#EF4444";
                case PlumbingSystemType.WP: return "#10B981";
                case PlumbingSystemType.SP: return "#FF9100";
                case PlumbingSystemType.RW: return "#D946EF";
                case PlumbingSystemType.VP: return "#00E5FF";
                default: return "#2563EB";
            }
        }

        public static string GetPipeSystemMaterial(PlumbingSystemType sys)
        {
            if (sys == PlumbingSystemType.CW) return "PPR PN10";
            if (sys == PlumbingSystemType.HW) return "PPR PN20";
            return "uPVC";
        }

        public static PlumbingPipeMaterial GetDefaultMaterialForSystem(PlumbingSystemType sys)
        {
            return IsPprSystem(sys) ? PlumbingPipeMaterial.PPR : PlumbingPipeMaterial.uPVC;
        }

        public static PlumbingPipeMaterial[] GetAllowedMaterialsForSystem(PlumbingSystemType sys)
        {
            if (sys == PlumbingSystemType.CW)
                return new PlumbingPipeMaterial[] { PlumbingPipeMaterial.PPR, PlumbingPipeMaterial.uPVC, PlumbingPipeMaterial.HDPE, PlumbingPipeMaterial.GI, PlumbingPipeMaterial.Inox304 };
            if (sys == PlumbingSystemType.HW)
                return new PlumbingPipeMaterial[] { PlumbingPipeMaterial.PPR, PlumbingPipeMaterial.GI, PlumbingPipeMaterial.Inox304 };
            return new PlumbingPipeMaterial[] { PlumbingPipeMaterial.uPVC, PlumbingPipeMaterial.HDPE };
        }

        public static PlumbingPipeMaterial EnsureValidMaterialForSystem(PlumbingSystemType sys, PlumbingPipeMaterial mat)
        {
            PlumbingPipeMaterial[] allowed = GetAllowedMaterialsForSystem(sys);
            for (int i = 0; i < allowed.Length; i++)
                if (allowed[i] == mat) return mat;
            return allowed[0];
        }

        public static string GetPipeMaterialLabel(PlumbingSystemType sys, PlumbingPipeMaterial mat)
        {
            switch (mat)
            {
                case PlumbingPipeMaterial.uPVC: return sys == PlumbingSystemType.CW ? "uPVC PN10" : "uPVC";
                case PlumbingPipeMaterial.HDPE: return "HDPE PN16";
                case PlumbingPipeMaterial.GI: return "GI Sch40";
                case PlumbingPipeMaterial.Inox304: return "INOX304";
                default: return sys == PlumbingSystemType.HW ? "PPR PN20" : "PPR PN10";
            }
        }

        public static string GetPipeMaterialShortCode(PlumbingPipeMaterial mat)
        {
            switch (mat)
            {
                case PlumbingPipeMaterial.uPVC: return "uPVC";
                case PlumbingPipeMaterial.HDPE: return "HDPE";
                case PlumbingPipeMaterial.GI: return "GI";
                case PlumbingPipeMaterial.Inox304: return "SS304";
                default: return "PPR";
            }
        }

        public static PlumbingPipeMaterial ParseMaterialFromString(string matText, PlumbingSystemType fallbackSys)
        {
            string u = (matText ?? "").Trim().ToUpperInvariant();
            if (u.Contains("HDPE")) return PlumbingPipeMaterial.HDPE;
            if (u.Contains("INOX") || u.Contains("SS304") || u.Contains("SUS")) return PlumbingPipeMaterial.Inox304;
            if (u == "GI" || u.StartsWith("GI ") || u.Contains("THEP") || u.Contains("STEEL")) return PlumbingPipeMaterial.GI;
            if (u.Contains("UPVC") || u.Contains("PVC")) return PlumbingPipeMaterial.uPVC;
            if (u.Contains("PPR")) return PlumbingPipeMaterial.PPR;
            return GetDefaultMaterialForSystem(fallbackSys);
        }

        public static double GetCommercialStickLengthMm(PlumbingPipeMaterial mat)
        {
            if (mat == PlumbingPipeMaterial.HDPE || mat == PlumbingPipeMaterial.GI || mat == PlumbingPipeMaterial.Inox304)
                return 6000.0;
            return CommercialPipeLengthMm;
        }

        public static bool IsDnNominalMaterial(PlumbingPipeMaterial mat)
        {
            return mat == PlumbingPipeMaterial.GI || mat == PlumbingPipeMaterial.Inox304;
        }

        public static string FormatDiameterTag(PlumbingPipeMaterial mat, double dia)
        {
            return IsDnNominalMaterial(mat)
                ? string.Format("DN{0:0}", dia)
                : string.Format("Ø{0:0}", dia);
        }

        public static double GetPipeOuterDiameterMm(PlumbingPipeMaterial mat, double nomDia)
        {
            if (!IsDnNominalMaterial(mat)) return nomDia;
            int dn = (int)Math.Round(nomDia);
            if (dn <= 15) return 21.0;
            if (dn <= 20) return 27.0;
            if (dn <= 25) return 34.0;
            if (dn <= 32) return 42.0;
            if (dn <= 40) return 48.0;
            if (dn <= 50) return 60.0;
            if (dn <= 65) return 76.0;
            if (dn <= 80) return 89.0;
            if (dn <= 100) return 114.0;
            if (dn <= 125) return 140.0;
            if (dn <= 150) return 168.0;
            return 219.0;
        }

        public static bool IsPprSystem(PlumbingSystemType sys)
        {
            return sys == PlumbingSystemType.CW || sys == PlumbingSystemType.HW;
        }

        public static bool IsDrainageSlopedSystem(PlumbingSystemType sys)
        {
            return sys == PlumbingSystemType.WP || sys == PlumbingSystemType.SP || sys == PlumbingSystemType.RW;
        }

        public static double GetDefaultSlopeForSystem(PlumbingSystemType sys)
        {
            if (sys == PlumbingSystemType.WP || sys == PlumbingSystemType.SP) return 2.0;
            if (sys == PlumbingSystemType.RW) return 1.0;
            return 0.0;
        }

        public static double[] GetStandardDiameters(PlumbingSystemType sys)
        {
            return GetStandardDiameters(sys, GetDefaultMaterialForSystem(sys));
        }

        public static double[] GetStandardDiameters(PlumbingSystemType sys, PlumbingPipeMaterial mat)
        {
            if (mat == PlumbingPipeMaterial.PPR)
                return new double[] { 20, 25, 32, 40, 50, 63, 75, 90, 110 };
            if (mat == PlumbingPipeMaterial.HDPE)
                return new double[] { 25, 32, 40, 50, 63, 75, 90, 110, 125, 140, 160, 200, 250 };
            if (mat == PlumbingPipeMaterial.GI || mat == PlumbingPipeMaterial.Inox304)
                return new double[] { 15, 20, 25, 32, 40, 50, 65, 80, 100, 125, 150, 200 };
            if (sys == PlumbingSystemType.SP)
                return new double[] { 90, 110, 114, 125, 140, 160, 168, 200 };
            return new double[] { 21, 27, 34, 42, 48, 60, 75, 90, 110, 114, 125, 140, 160, 168, 200 };
        }

        public static int SnapDiameterToCatalog(PlumbingSystemType sys, double reqDia)
        {
            return SnapDiameterToCatalog(sys, GetDefaultMaterialForSystem(sys), reqDia);
        }

        public static int SnapDiameterToCatalog(PlumbingSystemType sys, PlumbingPipeMaterial mat, double reqDia)
        {
            double[] arr = GetStandardDiameters(sys, mat);
            double best = arr[0];
            double bestDiff = Math.Abs(reqDia - best);
            for (int i = 1; i < arr.Length; i++)
            {
                double diff = Math.Abs(reqDia - arr[i]);
                if (diff < bestDiff) { bestDiff = diff; best = arr[i]; }
            }
            return (int)Math.Round(best);
        }

        public static void EnsureAllPlumbingPipeLayers(Database db)
        {
            if (db == null) return;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                EnsureLayer(db, tr, LayerWaterSupply, 5);
                EnsureLayer(db, tr, LayerDrainage, 3);
                EnsureLayer(db, tr, LayerPlumbingEquipment, 5);
                EnsureLayer(db, tr, LayerPlumbingTable, 5);
                EnsureLayer(db, tr, Layer3DLod400, 7);
                LayerTable lt3d = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                if (lt3d.Has(Layer3DLod400))
                {
                    ObjectId lay3dId = lt3d[Layer3DLod400];
                    LayerTableRecord ltr3d = (LayerTableRecord)tr.GetObject(lay3dId, OpenMode.ForWrite);
                    // ĐÓNG BĂNG (IsFrozen) + Tắt lớp khối đặc 3D ACIS khi vẽ 2D để AutoCAD loại khỏi Regen/OSNAP -> hết lag 100%!
                    if (!ltr3d.IsOff) ltr3d.IsOff = true;
                    if (lay3dId != db.Clayer && !ltr3d.IsFrozen) ltr3d.IsFrozen = true;
                }
                PlumbingSystemType[] allSys = new PlumbingSystemType[]
                {
                    PlumbingSystemType.CW, PlumbingSystemType.HW, PlumbingSystemType.WP,
                    PlumbingSystemType.SP, PlumbingSystemType.RW, PlumbingSystemType.VP
                };
                for (int i = 0; i < allSys.Length; i++)
                {
                    EnsureLayer(db, tr, GetPipeSystemLayer(allSys[i]), GetPipeSystemAci(allSys[i]));
                }
                RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
                if (!rat.Has(RegAppPlumbingPipe))
                {
                    rat.UpgradeOpen();
                    RegAppTableRecord rec = new RegAppTableRecord();
                    rec.Name = RegAppPlumbingPipe;
                    rat.Add(rec);
                    tr.AddNewlyCreatedDBObject(rec, true);
                }
                tr.Commit();
            }
        }

        public static void AttachPipeXData(Transaction tr, Entity ent, PlumbingSystemType sys, double diaMm,
            double slopePct, double el1Mm, double el2Mm, PlumbingDrawMode mode, double lenMm, bool isRiser)
        {
            AttachPipeXData(tr, ent, sys, GetDefaultMaterialForSystem(sys), diaMm, slopePct, el1Mm, el2Mm, mode, lenMm, isRiser);
        }

        public static void AttachPipeXData(Transaction tr, Entity ent, PlumbingSystemType sys, PlumbingPipeMaterial mat, double diaMm,
            double slopePct, double el1Mm, double el2Mm, PlumbingDrawMode mode, double lenMm, bool isRiser)
        {
            if (ent == null || tr == null) return;
            Database db = ent.Database ?? HostApplicationServices.WorkingDatabase;
            if (db != null)
            {
                RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
                if (!rat.Has(RegAppPlumbingPipe))
                {
                    rat.UpgradeOpen();
                    RegAppTableRecord rec = new RegAppTableRecord();
                    rec.Name = RegAppPlumbingPipe;
                    rat.Add(rec);
                    tr.AddNewlyCreatedDBObject(rec, true);
                }
            }
            string payload = string.Format(CultureInfo.InvariantCulture,
                "{0}|{1}|{2:0.#}|{3:0.##}|{4:0.#}|{5:0.#}|{6}|{7:0.#}|{8}",
                GetPipeSystemCode(sys),
                GetPipeMaterialLabel(sys, mat),
                diaMm,
                slopePct,
                el1Mm,
                el2Mm,
                mode == PlumbingDrawMode.DoubleLineLod400 ? "LOD400" : "SINGLE",
                lenMm,
                isRiser ? "1" : "0");
            using (ResultBuffer rb = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppPlumbingPipe),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
            {
                ent.XData = rb;
            }
        }

        public static bool TryReadPipeXData(Entity ent, out PlumbingPipeXDataInfo info)
        {
            info = null;
            if (ent == null) return false;
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppPlumbingPipe);
                if (rb == null) return false;
                using (rb)
                {
                    TypedValue[] vals = rb.AsArray();
                    if (vals.Length < 2 || vals[1].Value == null) return false;
                    string[] p = vals[1].Value.ToString().Split('|');
                    if (p.Length < 8) return false;

                    PlumbingSystemType sys = PlumbingSystemType.CW;
                    string code = p[0].Trim().ToUpperInvariant();
                    if (code == "HW") sys = PlumbingSystemType.HW;
                    else if (code == "WP") sys = PlumbingSystemType.WP;
                    else if (code == "SP") sys = PlumbingSystemType.SP;
                    else if (code == "RW") sys = PlumbingSystemType.RW;
                    else if (code == "VP") sys = PlumbingSystemType.VP;

                    double d, sl, e1, e2, ln;
                    double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out d);
                    double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out sl);
                    double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out e1);
                    double.TryParse(p[5], NumberStyles.Float, CultureInfo.InvariantCulture, out e2);
                    double.TryParse(p[7], NumberStyles.Float, CultureInfo.InvariantCulture, out ln);
                    bool isRiser = (p.Length >= 9 && p[8].Trim() == "1");

                    info = new PlumbingPipeXDataInfo
                    {
                        SystemType = sys,
                        Material = p[1],
                        DiameterMm = d > 10.0 ? d : 32.0,
                        SlopePercent = sl,
                        ElStartMm = e1,
                        ElEndMm = e2,
                        DrawMode = string.Equals(p[6], "SINGLE", StringComparison.OrdinalIgnoreCase)
                            ? PlumbingDrawMode.SingleLine : PlumbingDrawMode.DoubleLineLod400,
                        LengthMm = ln,
                        IsRiser = isRiser
                    };
                    return true;
                }
            }
            catch { return false; }
        }

        private class PlacedPipeRecord
        {
            public Point3d StartPt;
            public Point3d TrimmedStartPt;
            public Point3d EndPt;
            public Vector3d Dir;
            public double ElStartMm;
            public double ElEndMm;
            public PlumbingPipeConfig ConfigSnapshot;
            public List<ObjectId> FittingIds;
            public List<ObjectId> PipeIds;
            public List<ObjectId> LabelIds;
        }

        private class MainPipeSnapHit
        {
            public ObjectId LineId;
            public Point3d SnapPt;
            public Vector3d MainDir;
            public PlumbingPipeXDataInfo PipeInfo;
            public double InterpElMm;
        }

        private class PlumbingPipeLiveJig : DrawJig
        {
            private readonly Point3d _startPt;
            private readonly PlumbingPipeConfig _cfg;
            private readonly JigPromptPointOptions _opts;
            private Point3d _curPt;
            public string LastKeyword;

            public Point3d PickedPoint { get { return _curPt; } }

            public PlumbingPipeLiveJig(Point3d startPt, PlumbingPipeConfig cfg, Vector3d? prevDir)
            {
                _startPt = startPt;
                _cfg = cfg;
                _curPt = startPt + new Vector3d(500.0, 0, 0);
                LastKeyword = null;

                // Chuỗi nhắc lệnh siêu gọn 1 dòng duy nhất + tắt AppendKeywordsToMessage để Command Line ĐỨNG IM 100%, không nhảy loạn xạ!
                string modeTag = _cfg.DrawMode == PlumbingDrawMode.DoubleLineLod400 ? "2N" : "ĐN";
                string msg = string.Format("\n[VCTN {0}-{1} {2} {3}] Điểm tiếp (D/V/S/M/Z/I/F/L/U): ",
                    GetPipeSystemCode(_cfg.SystemType), GetPipeMaterialShortCode(_cfg.Material),
                    FormatDiameterTag(_cfg.Material, _cfg.DiameterMm), modeTag);

                _opts = new JigPromptPointOptions(msg);
                _opts.BasePoint = _startPt;
                _opts.UseBasePoint = true;
                _opts.AppendKeywordsToMessage = false;
                _opts.UserInputControls = UserInputControls.Accept3dCoordinates | UserInputControls.NullResponseAccepted;
                _opts.Keywords.Add("D");
                _opts.Keywords.Add("V");
                _opts.Keywords.Add("S");
                _opts.Keywords.Add("M");
                _opts.Keywords.Add("Z");
                _opts.Keywords.Add("I");
                _opts.Keywords.Add("F");
                _opts.Keywords.Add("L");
                _opts.Keywords.Add("U");
            }

            protected override SamplerStatus Sampler(JigPrompts prompts)
            {
                PromptPointResult ppr = prompts.AcquirePoint(_opts);
                if (ppr.Status == PromptStatus.Keyword)
                {
                    LastKeyword = ppr.StringResult;
                    return SamplerStatus.OK;
                }
                if (ppr.Status == PromptStatus.Cancel || ppr.Status == PromptStatus.None)
                    return SamplerStatus.Cancel;

                Point3d pt = new Point3d(ppr.Value.X, ppr.Value.Y, 0.0);
                if (pt.DistanceTo(_curPt) < 1.5) return SamplerStatus.NoChange;
                _curPt = pt;
                return SamplerStatus.OK;
            }

            protected override bool WorldDraw(WorldDraw draw)
            {
                Vector3d vec = _curPt - _startPt;
                double len = vec.Length;
                if (len < 5.0) return true;
                Vector3d u = vec / len;
                Vector3d n = new Vector3d(-u.Y, u.X, 0.0);
                double r = _cfg.DiameterMm * 0.5;

                short aci = GetPipeSystemAci(_cfg.SystemType);
                draw.SubEntityTraits.Color = aci;

                if (_cfg.DrawMode == PlumbingDrawMode.DoubleLineLod400)
                {
                    draw.Geometry.WorldLine(_startPt + n * r, _curPt + n * r);
                    draw.Geometry.WorldLine(_startPt - n * r, _curPt - n * r);
                    draw.Geometry.WorldLine(_startPt - n * r, _startPt + n * r);
                    draw.Geometry.WorldLine(_curPt - n * r, _curPt + n * r);
                    // Giới hạn tối đa 20 vạch chia 4m khi zoom xa chống treo vòng lặp
                    int maxTicks = Math.Min(20, (int)((len - 100.0) / CommercialPipeLengthMm));
                    for (int ti = 1; ti <= maxTicks; ti++)
                    {
                        Point3d pm = _startPt + u * (ti * CommercialPipeLengthMm);
                        draw.Geometry.WorldLine(pm - n * (r * 1.25), pm + n * (r * 1.25));
                    }
                }

                // Đường tim & mũi tên chỉ chiều chảy
                draw.SubEntityTraits.Color = 2;
                draw.Geometry.WorldLine(_startPt, _curPt);
                if (len > 180.0)
                {
                    Point3d pMid = _startPt + u * (len * 0.5);
                    Vector3d flowU = _cfg.ReverseSlope ? -u : u;
                    double ah = Math.Max(35.0, Math.Min(90.0, _cfg.DiameterMm * 0.85));
                    Point3d tip = pMid + flowU * (ah * 0.6);
                    draw.Geometry.WorldLine(tip, tip - flowU * ah + n * (ah * 0.45));
                    draw.Geometry.WorldLine(tip, tip - flowU * ah - n * (ah * 0.45));
                }
                return true;
            }
        }

        // -----------------------------------------------------------------------------------------
        // 1. LỆNH VCTN — VẼ ỐNG NƯỚC LIÊN TỤC LIVE JIG 60 FPS (CHIA CÂY 4M + CÚT/TÊ/Y/CÔN/TRỤC ĐỨNG)
        // -----------------------------------------------------------------------------------------
        public static void ExecuteLivePipeDrawing()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            EnsureAllPlumbingPipeLayers(db);
            PlumbingPipeConfig cfg = ActivePipeConfig.Clone();
            List<PlacedPipeRecord> history = new List<PlacedPipeRecord>();

            cfg.Material = EnsureValidMaterialForSystem(cfg.SystemType, cfg.Material);
            cfg.DiameterMm = SnapDiameterToCatalog(cfg.SystemType, cfg.Material, cfg.DiameterMm);

            ed.WriteMessage(string.Format(
                "\n[NTT VCTN] Hệ: {0} ({1}) | {2} | {3} | EL {4:+0;-0;0}mm | i={5:0.#}% | Chữ {6:0.#}mm\n" +
                "[PHÍM TẮT] D:Cỡ ống | V:Vật liệu | S:Hệ | M:2Nét/ĐơnNét | Z:Trục đứng EL | I:Độ dốc | F:Đảo chiều | L:Nhãn | U:Undo\n",
                GetPipeSystemCode(cfg.SystemType), GetPipeMaterialLabel(cfg.SystemType, cfg.Material),
                FormatDiameterTag(cfg.Material, cfg.DiameterMm),
                cfg.DrawMode == PlumbingDrawMode.DoubleLineLod400
                    ? string.Format("2 Nét LOD 400 (Cây {0:0}m)", GetCommercialStickLengthMm(cfg.Material) / 1000.0)
                    : "Đơn Nét 1:100",
                cfg.ElevationMm, cfg.SlopePercent, cfg.TextHeightMm));

            Point3d currentPt;
            MainPipeSnapHit startSnap = null;
            PromptPointOptions ppo = new PromptPointOptions("\n[VCTN] Điểm bắt đầu (D/V/S/M/Z/I/F/L): ");
            ppo.AppendKeywordsToMessage = false;
            ppo.Keywords.Add("D");
            ppo.Keywords.Add("V");
            ppo.Keywords.Add("S");
            ppo.Keywords.Add("M");
            ppo.Keywords.Add("Z");
            ppo.Keywords.Add("I");
            ppo.Keywords.Add("F");
            ppo.Keywords.Add("L");
            ppo.AllowNone = true;

            while (true)
            {
                PromptPointResult ppr = ed.GetPoint(ppo);
                if (ppr.Status == PromptStatus.Keyword)
                {
                    HandlePipeConfigKeyword(ed, cfg, ppr.StringResult, false);
                    ActivePipeConfig = cfg.Clone();
                    continue;
                }
                if (ppr.Status != PromptStatus.OK) return;
                Point3d wcsStart = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                currentPt = new Point3d(wcsStart.X, wcsStart.Y, 0.0);
                break;
            }

            // Tự động dò ống chính gần điểm bắt đầu để khóa hệ & chèn Tê 90° (PPR) / Chữ Y 45° (uPVC)
            startSnap = TryFindNearbyMainPipe(db, currentPt, Math.Max(120.0, cfg.DiameterMm * 1.6));
            if (startSnap != null && startSnap.PipeInfo != null)
            {
                currentPt = startSnap.SnapPt;
                cfg.SystemType = startSnap.PipeInfo.SystemType;
                cfg.Material = EnsureValidMaterialForSystem(cfg.SystemType,
                    ParseMaterialFromString(startSnap.PipeInfo.Material, cfg.SystemType));
                cfg.ElevationMm = startSnap.InterpElMm;
                cfg.SlopePercent = GetDefaultSlopeForSystem(cfg.SystemType);
                if (cfg.DiameterMm > startSnap.PipeInfo.DiameterMm)
                    cfg.DiameterMm = startSnap.PipeInfo.DiameterMm;
                ed.WriteMessage(string.Format(
                    "\n  [BẮT NHÁNH] Khóa vào ống chính {0}-{1} {2} tại EL={3:+0;-0;0}mm (tự chọn Tê 90° / Chữ Y 45° theo góc kéo nhánh)!\n",
                    GetPipeSystemCode(cfg.SystemType), GetPipeMaterialShortCode(cfg.Material),
                    FormatDiameterTag(cfg.Material, startSnap.PipeInfo.DiameterMm), cfg.ElevationMm));
            }

            bool pendingBranchFitting = (startSnap != null);
            double pendingReducerFromDia = 0.0;

            while (true)
            {
                Vector3d? prevDir = history.Count > 0 ? (Vector3d?)history[history.Count - 1].Dir : null;
                PlumbingPipeLiveJig jig = new PlumbingPipeLiveJig(currentPt, cfg, prevDir);
                PromptResult pr = ed.Drag(jig);

                if (pr.Status == PromptStatus.Keyword || !string.IsNullOrEmpty(jig.LastKeyword))
                {
                    string kw = !string.IsNullOrEmpty(jig.LastKeyword) ? jig.LastKeyword : pr.StringResult;
                    if (string.Equals(kw, "U", StringComparison.OrdinalIgnoreCase))
                    {
                        if (history.Count > 0)
                        {
                            PlacedPipeRecord last = history[history.Count - 1];
                            EraseEntityIds(doc, last.PipeIds);
                            EraseEntityIds(doc, last.FittingIds);
                            EraseEntityIds(doc, last.LabelIds);
                            currentPt = last.StartPt;
                            cfg.ElevationMm = last.ElStartMm;
                            history.RemoveAt(history.Count - 1);
                            ed.WriteMessage("\n  [UNDO] Đã hoàn tác đoạn ống vừa vẽ.");
                        }
                        continue;
                    }
                    if (string.Equals(kw, "Z", StringComparison.OrdinalIgnoreCase))
                    {
                        double oldEl = cfg.ElevationMm;
                        PromptDoubleOptions pdoEl = new PromptDoubleOptions(string.Format("\nNhập cao độ EL mới để bẻ Trục đứng (mm) <{0:0}>: ", oldEl));
                        pdoEl.DefaultValue = oldEl;
                        PromptDoubleResult pdrEl = ed.GetDouble(pdoEl);
                        if (pdrEl.Status == PromptStatus.OK && Math.Abs(pdrEl.Value - oldEl) >= 10.0)
                        {
                            double newEl = pdrEl.Value;
                            List<ObjectId> riserIds = InsertVerticalRiserSymbol(doc, currentPt, cfg, oldEl, newEl);
                            history.Add(new PlacedPipeRecord
                            {
                                StartPt = currentPt,
                                EndPt = currentPt,
                                Dir = prevDir.HasValue ? prevDir.Value : Vector3d.XAxis,
                                ElStartMm = oldEl,
                                ElEndMm = newEl,
                                ConfigSnapshot = cfg.Clone(),
                                FittingIds = new List<ObjectId>(),
                                PipeIds = riserIds,
                                LabelIds = new List<ObjectId>()
                            });
                            cfg.ElevationMm = newEl;
                            ActivePipeConfig = cfg.Clone();
                            ed.WriteMessage(string.Format("\n  [TRỤC ĐỨNG] Đã bẻ ống {0} từ EL={1:+0;-0;0} sang EL={2:+0;-0;0}mm (L={3:0}mm + 2 Cút đứng).\n",
                                newEl > oldEl ? "LÊN ↑" : "XUỐNG ↓", oldEl, newEl, Math.Abs(newEl - oldEl)));
                        }
                        continue;
                    }
                    double prevDia = cfg.DiameterMm;
                    HandlePipeConfigKeyword(ed, cfg, kw, true);
                    if (history.Count > 0 && Math.Abs(cfg.DiameterMm - prevDia) > 0.5)
                    {
                        pendingReducerFromDia = prevDia;
                    }
                    ActivePipeConfig = cfg.Clone();
                    continue;
                }

                if (pr.Status != PromptStatus.OK) break;

                Point3d nextPt = new Point3d(jig.PickedPoint.X, jig.PickedPoint.Y, 0.0);
                double segLen = currentPt.DistanceTo(nextPt);
                if (segLen < 20.0) continue;

                Vector3d curDir = (nextPt - currentPt).GetNormal();
                double elStart = cfg.ElevationMm;
                double elSign = cfg.ReverseSlope ? 1.0 : -1.0;
                double elEnd = elStart + elSign * segLen * (cfg.SlopePercent / 100.0);

                PlacedPipeRecord rec = new PlacedPipeRecord
                {
                    StartPt = currentPt,
                    EndPt = nextPt,
                    Dir = curDir,
                    ElStartMm = elStart,
                    ElEndMm = elEnd,
                    ConfigSnapshot = cfg.Clone(),
                    FittingIds = new List<ObjectId>(),
                    PipeIds = new List<ObjectId>(),
                    LabelIds = new List<ObjectId>()
                };

                double trimStart = 0.0;

                // 1) Rẽ nhánh từ ống chính (Tê 90° hoặc Chữ Y 45°)
                if (pendingBranchFitting && startSnap != null)
                {
                    ObjectId brId = InsertBranchTeeOrWyeFitting(doc, startSnap, cfg, curDir, out trimStart);
                    if (!brId.IsNull) rec.FittingIds.Add(brId);
                    pendingBranchFitting = false;
                }

                // 2) Chèn Côn thu tự động nếu vừa đổi cỡ ống [D] giữa tuyến
                if (pendingReducerFromDia > 0.5 && history.Count > 0)
                {
                    double redLen;
                    ObjectId redId = InsertPipeReducerFitting(doc, currentPt, curDir, cfg, pendingReducerFromDia, cfg.DiameterMm, out redLen);
                    if (!redId.IsNull)
                    {
                        rec.FittingIds.Add(redId);
                        trimStart = Math.Max(trimStart, redLen);
                    }
                    pendingReducerFromDia = 0.0;
                }

                // 3) Chèn Cút 90° / Chếch 45° tại góc bẻ giữa đoạn trước và đoạn hiện tại (CẤM ScaleY < 0!)
                if (history.Count > 0)
                {
                    PlacedPipeRecord prevRec = history[history.Count - 1];
                    if (prevRec.StartPt.DistanceTo(prevRec.EndPt) > 20.0)
                    {
                        double dot = Math.Max(-1.0, Math.Min(1.0, prevRec.Dir.DotProduct(curDir)));
                        double turnDeg = Math.Acos(dot) * 180.0 / Math.PI;
                        if (turnDeg >= 22.0 && turnDeg <= 125.0)
                        {
                            double sb;
                            ObjectId elbId = InsertPipeCornerFitting(doc, currentPt, prevRec.Dir, curDir, turnDeg, cfg, out sb);
                            if (!elbId.IsNull)
                            {
                                rec.FittingIds.Add(elbId);
                                trimStart = Math.Max(trimStart, sb);
                                // Cắt ngắn đoạn thẳng trước (dùng TrimmedStartPt để GIỮ NGUYÊN phần cắt đầu nối vào Cút trước đó!)
                                if (prevRec.ConfigSnapshot.DrawMode == PlumbingDrawMode.DoubleLineLod400 && prevRec.PipeIds.Count > 0)
                                {
                                    Point3d prevNewEnd = prevRec.EndPt - prevRec.Dir * sb;
                                    if (prevRec.TrimmedStartPt.DistanceTo(prevNewEnd) > 25.0)
                                    {
                                        EraseEntityIds(doc, prevRec.PipeIds);
                                        prevRec.PipeIds = DrawPipeStraightRun(doc, prevRec.TrimmedStartPt, prevNewEnd, prevRec.ConfigSnapshot, prevRec.ElStartMm, prevRec.ElEndMm);
                                    }
                                }
                            }
                        }
                    }
                }

                // 4) Vẽ đoạn ống thẳng (chia cây 4m/6m ở LOD 400, hoặc LWPOLYLINE ở Đơn nét)
                Point3d runStart = currentPt + curDir * Math.Min(trimStart, segLen * 0.45);
                rec.TrimmedStartPt = runStart;
                rec.PipeIds = DrawPipeStraightRun(doc, runStart, nextPt, cfg, elStart, elEnd);

                // 5) Ghi nhãn kích thước + mũi tên chiều chảy
                if (cfg.AutoLabel && segLen >= 250.0)
                {
                    rec.LabelIds = DrawPipeLabelAndArrow(doc, currentPt, nextPt, cfg, elStart, elEnd);
                }

                history.Add(rec);
                currentPt = nextPt;
                cfg.ElevationMm = elEnd;
                ActivePipeConfig = cfg.Clone();
            }

            ed.WriteMessage(string.Format("\n[NTT VCTN] Hoàn tất tuyến ống {0} ({1} đoạn).\n",
                GetPipeSystemCode(cfg.SystemType), history.Count));
        }

        private static void HandlePipeConfigKeyword(Editor ed, PlumbingPipeConfig cfg, string kw, bool allowSlopeOnly)
        {
            if (string.IsNullOrEmpty(kw)) return;
            string k = kw.Trim().ToUpperInvariant();
            if (k == "D")
            {
                double[] std = GetStandardDiameters(cfg.SystemType, cfg.Material);
                string listTxt = string.Join("/", Array.ConvertAll(std, delegate(double v) { return ((int)v).ToString(); }));
                string unitTag = IsDnNominalMaterial(cfg.Material) ? "DN" : "Ø";
                PromptDoubleOptions pdo = new PromptDoubleOptions(string.Format("\nNhập cỡ ống {0} ({1}) <{2:0}>: ", unitTag, listTxt, cfg.DiameterMm));
                pdo.DefaultValue = cfg.DiameterMm;
                pdo.AllowNegative = false;
                pdo.AllowZero = false;
                PromptDoubleResult pdr = ed.GetDouble(pdo);
                if (pdr.Status == PromptStatus.OK)
                    cfg.DiameterMm = SnapDiameterToCatalog(cfg.SystemType, cfg.Material, pdr.Value);
            }
            else if (k == "V")
            {
                PlumbingPipeMaterial[] allowed = GetAllowedMaterialsForSystem(cfg.SystemType);
                string optsText = string.Join("/", Array.ConvertAll(allowed, delegate(PlumbingPipeMaterial m) { return GetPipeMaterialShortCode(m); }));
                PromptKeywordOptions pko = new PromptKeywordOptions(string.Format("\nChọn Vật liệu ống cho hệ {0} [{1}]: ", GetPipeSystemCode(cfg.SystemType), optsText));
                for (int i = 0; i < allowed.Length; i++)
                    pko.Keywords.Add(GetPipeMaterialShortCode(allowed[i]));
                PromptResult pr = ed.GetKeywords(pko);
                if (pr.Status == PromptStatus.OK)
                {
                    cfg.Material = EnsureValidMaterialForSystem(cfg.SystemType, ParseMaterialFromString(pr.StringResult, cfg.SystemType));
                    cfg.DiameterMm = SnapDiameterToCatalog(cfg.SystemType, cfg.Material, cfg.DiameterMm);
                    ed.WriteMessage(string.Format("\n  -> Đã đổi vật liệu: {0} ({1}, cây {2:0}m)\n",
                        GetPipeMaterialLabel(cfg.SystemType, cfg.Material),
                        FormatDiameterTag(cfg.Material, cfg.DiameterMm),
                        GetCommercialStickLengthMm(cfg.Material) / 1000.0));
                }
            }
            else if (k == "S")
            {
                PromptKeywordOptions pko = new PromptKeywordOptions("\nChọn Hệ CTN [CW-Cấp lạnh/HW-Cấp nóng/WP-Thoát thải/SP-Thoát phân/RW-Thoát mưa/VP-Thông hơi]: ");
                pko.Keywords.Add("CW"); pko.Keywords.Add("HW"); pko.Keywords.Add("WP");
                pko.Keywords.Add("SP"); pko.Keywords.Add("RW"); pko.Keywords.Add("VP");
                PromptResult pr = ed.GetKeywords(pko);
                if (pr.Status == PromptStatus.OK)
                {
                    string s = pr.StringResult.ToUpperInvariant();
                    if (s == "HW") cfg.SystemType = PlumbingSystemType.HW;
                    else if (s == "WP") cfg.SystemType = PlumbingSystemType.WP;
                    else if (s == "SP") cfg.SystemType = PlumbingSystemType.SP;
                    else if (s == "RW") cfg.SystemType = PlumbingSystemType.RW;
                    else if (s == "VP") cfg.SystemType = PlumbingSystemType.VP;
                    else cfg.SystemType = PlumbingSystemType.CW;
                    cfg.Material = EnsureValidMaterialForSystem(cfg.SystemType, cfg.Material);
                    cfg.SlopePercent = GetDefaultSlopeForSystem(cfg.SystemType);
                    cfg.DiameterMm = SnapDiameterToCatalog(cfg.SystemType, cfg.Material, cfg.DiameterMm);
                }
            }
            else if (k == "M")
            {
                cfg.DrawMode = (cfg.DrawMode == PlumbingDrawMode.DoubleLineLod400)
                    ? PlumbingDrawMode.SingleLine : PlumbingDrawMode.DoubleLineLod400;
                ed.WriteMessage(string.Format("\n  -> Đã chuyển chế độ vẽ: {0}\n",
                    cfg.DrawMode == PlumbingDrawMode.DoubleLineLod400 ? "2 Nét Block Hybrid LOD 400" : "Đơn Nét Mặt Bằng 1:100"));
            }
            else if (k == "Z" && !allowSlopeOnly)
            {
                PromptDoubleOptions pdo = new PromptDoubleOptions(string.Format("\nNhập cao độ ống bắt đầu EL (mm) <{0:0}>: ", cfg.ElevationMm));
                pdo.DefaultValue = cfg.ElevationMm;
                PromptDoubleResult pdr = ed.GetDouble(pdo);
                if (pdr.Status == PromptStatus.OK) cfg.ElevationMm = pdr.Value;
            }
            else if (k == "I")
            {
                PromptDoubleOptions pdo = new PromptDoubleOptions(string.Format("\nNhập độ dốc ống thoát i (%) <{0:0.#}>: ", cfg.SlopePercent));
                pdo.DefaultValue = cfg.SlopePercent;
                pdo.AllowNegative = false;
                PromptDoubleResult pdr = ed.GetDouble(pdo);
                if (pdr.Status == PromptStatus.OK) cfg.SlopePercent = pdr.Value;
            }
            else if (k == "F")
            {
                cfg.ReverseSlope = !cfg.ReverseSlope;
                ed.WriteMessage(string.Format("\n  -> Chiều tính dốc: {0}\n",
                    cfg.ReverseSlope ? "NGƯỢC từ trục đứng ra thiết bị (EL tăng +L*i%)" : "XUÔI chiều dòng chảy (EL giảm -L*i%)"));
            }
            else if (k == "L")
            {
                cfg.AutoLabel = !cfg.AutoLabel;
                ed.WriteMessage(string.Format("\n  -> Tự động ghi nhãn kích thước: {0}\n", cfg.AutoLabel ? "BẬT" : "TẮT"));
            }
        }

        private static List<ObjectId> DrawPipeStraightRun(Document doc, Point3d p0, Point3d p1, PlumbingPipeConfig cfg, double elStart, double elEnd)
        {
            List<ObjectId> ids = new List<ObjectId>();
            double totalLen = p0.DistanceTo(p1);
            if (totalLen < 10.0) return ids;

            Vector3d dir = (p1 - p0).GetNormal();
            double rot = Math.Atan2(dir.Y, dir.X);
            string layer = GetPipeSystemLayer(cfg.SystemType);
            PlumbingPipeMaterial mat = EnsureValidMaterialForSystem(cfg.SystemType, cfg.Material);
            int dCat = SnapDiameterToCatalog(cfg.SystemType, mat, cfg.DiameterMm);
            double stickLen = GetCommercialStickLengthMm(mat);

            string pipeBlkName;
            string coupBlkName;
            bool needCoupling = true;
            if (mat == PlumbingPipeMaterial.PPR)
            {
                pipeBlkName = cfg.SystemType == PlumbingSystemType.HW
                    ? string.Format("NTT-3D-PPR-PIPE-PN20-D{0}", dCat)
                    : string.Format("NTT-3D-PPR-PIPE-PN10-D{0}", dCat);
                coupBlkName = string.Format("NTT-3D-PPR-COUPLING-D{0}", dCat);
            }
            else if (mat == PlumbingPipeMaterial.HDPE)
            {
                pipeBlkName = string.Format("NTT-3D-HDPE-PIPE-D{0}", dCat);
                coupBlkName = string.Format("NTT-3D-HDPE-COUPLING-D{0}", dCat);
            }
            else if (mat == PlumbingPipeMaterial.GI)
            {
                pipeBlkName = string.Format("NTT-3D-GI-PIPE-DN{0}", dCat);
                coupBlkName = dCat >= 65
                    ? string.Format("NTT-3D-GI-FLANGE-DN{0}", dCat)
                    : string.Format("NTT-3D-GI-COUPLING-DN{0}", dCat);
            }
            else if (mat == PlumbingPipeMaterial.Inox304)
            {
                pipeBlkName = string.Format("NTT-3D-INOX-PIPE-DN{0}", dCat);
                coupBlkName = dCat >= 65
                    ? string.Format("NTT-3D-INOX-FLANGE-DN{0}", dCat)
                    : string.Format("NTT-3D-INOX-COUPLING-DN{0}", dCat);
            }
            else
            {
                pipeBlkName = string.Format("NTT-3D-UPVC-PIPE-D{0}", dCat);
                coupBlkName = string.Format("NTT-3D-UPVC-COUPLING-D{0}", dCat);
            }

            using (DocumentLock dl = doc.LockDocument())
            {
                Database db = doc.Database;
                ObjectId pipeBtrId = ObjectId.Null;
                ObjectId coupBtrId = ObjectId.Null;
                if (cfg.DrawMode == PlumbingDrawMode.DoubleLineLod400)
                {
                    pipeBtrId = EnsureBlockImported(db, pipeBlkName, pipeBlkName + ".dwg");
                    if (totalLen > stickLen + 20.0 && needCoupling)
                    {
                        coupBtrId = EnsureBlockImported(db, coupBlkName, coupBlkName + ".dwg");
                    }
                }

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    if (cfg.DrawMode == PlumbingDrawMode.DoubleLineLod400 && !pipeBtrId.IsNull)
                    {
                        double offset = 0.0;
                        while (offset < totalLen - 5.0)
                        {
                            double segL = Math.Min(stickLen, totalLen - offset);
                            Point3d insPt = p0 + dir * offset;
                            BlockReference br = new BlockReference(insPt, pipeBtrId);
                            br.Layer = layer;
                            br.Rotation = rot;
                            br.ScaleFactors = new Scale3d(Math.Max(0.02, segL / 1000.0), 1.0, 1.0);
                            ObjectId brId = ms.AppendEntity(br);
                            tr.AddNewlyCreatedDBObject(br, true);
                            ids.Add(brId);

                            offset += segL;
                            // Tự chèn Măng sông / Bích nối tại mỗi mốc cây (4.0m PPR / 6.0m HDPE-GI-Inox; uPVC đã có đầu nong tích hợp)
                            if (offset < totalLen - 20.0 && needCoupling && !coupBtrId.IsNull)
                            {
                                double coupEl = elStart + (elEnd - elStart) * (offset / totalLen);
                                BlockReference cb = new BlockReference(p0 + dir * (offset - GetPipeOuterDiameterMm(mat, dCat) * 0.5), coupBtrId);
                                cb.Layer = layer;
                                cb.Rotation = rot;
                                cb.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                                ObjectId cbId = ms.AppendEntity(cb);
                                tr.AddNewlyCreatedDBObject(cb, true);
                                AttachPipeXData(tr, cb, cfg.SystemType, mat, dCat, cfg.SlopePercent, coupEl, coupEl, cfg.DrawMode, 0.0, false);
                                ids.Add(cbId);
                            }
                        }

                        // Thêm 1 đoạn tim mảnh mang XData NTT_CTN_PIPE để bắt nhánh, VCTNVAN, BOQCTN & BIM 3D đọc chính xác độ dốc!
                        Line cl = new Line(p0, p1);
                        cl.Layer = layer;
                        cl.Color = Color.FromColorIndex(ColorMethod.ByAci, 8);
                        ObjectId clId = ms.AppendEntity(cl);
                        tr.AddNewlyCreatedDBObject(cl, true);
                        AttachPipeXData(tr, cl, cfg.SystemType, mat, dCat, cfg.SlopePercent, elStart, elEnd, cfg.DrawMode, totalLen, false);
                        ids.Add(clId);
                    }
                    else
                    {
                        // Chế độ Đơn Nét 1:100: LWPOLYLINE liền mạch có bề rộng nét tỷ lệ theo cỡ ống
                        double odMm = GetPipeOuterDiameterMm(mat, dCat);
                        Polyline pl = new Polyline(2);
                        pl.AddVertexAt(0, new Point2d(p0.X, p0.Y), 0, 0, 0);
                        pl.AddVertexAt(1, new Point2d(p1.X, p1.Y), 0, 0, 0);
                        pl.ConstantWidth = Math.Max(4.0, Math.Min(30.0, odMm * 0.22));
                        pl.Layer = layer;
                        ObjectId plId = ms.AppendEntity(pl);
                        tr.AddNewlyCreatedDBObject(pl, true);
                        AttachPipeXData(tr, pl, cfg.SystemType, mat, dCat, cfg.SlopePercent, elStart, elEnd, cfg.DrawMode, totalLen, false);
                        ids.Add(plId);
                    }

                    tr.Commit();
                }
            }
            return ids;
        }

        private static ObjectId InsertPipeCornerFitting(Document doc, Point3d vertex, Vector3d uIn, Vector3d uOut,
            double turnDeg, PlumbingPipeConfig cfg, out double setback)
        {
            setback = 0.0;
            int dCat = SnapDiameterToCatalog(cfg.SystemType, cfg.DiameterMm);
            string layer = GetPipeSystemLayer(cfg.SystemType);
            bool is45 = (turnDeg < 68.0);

            if (cfg.DrawMode == PlumbingDrawMode.SingleLine)
            {
                // Chế độ Đơn Nét: vẽ cung bo tròn mềm R = 1.5D tại góc rẽ
                double rFillet = Math.Max(30.0, dCat * 1.5);
                double halfTurnRad = (turnDeg * Math.PI / 180.0) * 0.5;
                setback = rFillet * Math.Tan(halfTurnRad);
                double crossZ = uIn.X * uOut.Y - uIn.Y * uOut.X;
                Vector3d nLeft = new Vector3d(-uIn.Y, uIn.X, 0.0);
                Vector3d nSide = (crossZ >= 0) ? nLeft : -nLeft;
                Point3d t1 = vertex - uIn * setback;
                Point3d t2 = vertex + uOut * setback;
                Point3d arcCtr = t1 + nSide * rFillet;
                double a1 = Math.Atan2(t1.Y - arcCtr.Y, t1.X - arcCtr.X);
                double a2 = Math.Atan2(t2.Y - arcCtr.Y, t2.X - arcCtr.X);
                double sa = (crossZ >= 0) ? a1 : a2;
                double ea = (crossZ >= 0) ? a2 : a1;

                using (DocumentLock dl = doc.LockDocument())
                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    Arc arc = new Arc(arcCtr, rFillet, sa, ea);
                    arc.Layer = layer;
                    ObjectId id = ms.AppendEntity(arc);
                    tr.AddNewlyCreatedDBObject(arc, true);
                    tr.Commit();
                    return id;
                }
            }

            // Chế độ 2 Nét Block LOD 400: CẤM ScaleY < 0! Luôn dùng phép xoay thuần (+1, +1, +1)
            PlumbingPipeMaterial mat = EnsureValidMaterialForSystem(cfg.SystemType, cfg.Material);
            dCat = SnapDiameterToCatalog(cfg.SystemType, mat, cfg.DiameterMm);
            double odMm = GetPipeOuterDiameterMm(mat, dCat);
            string angTag = is45 ? "45" : "90";
            string blkName;
            double ls, rBend, lt;
            if (mat == PlumbingPipeMaterial.PPR)
            {
                blkName = string.Format("NTT-3D-PPR-ELBOW{0}-D{1}", angTag, dCat);
                ls = Math.Max(16.0, odMm * 0.55 + 6.0);
                rBend = Math.Max(odMm * 0.68, odMm * 0.72);
                lt = 0.0;
            }
            else if (mat == PlumbingPipeMaterial.HDPE)
            {
                blkName = string.Format("NTT-3D-HDPE-ELBOW{0}-D{1}", angTag, dCat);
                ls = Math.Max(18.0, odMm * 0.48 + 8.0);
                rBend = Math.Max(odMm * 0.725, odMm * 0.80);
                lt = 0.0;
            }
            else if (mat == PlumbingPipeMaterial.GI)
            {
                blkName = string.Format("NTT-3D-GI-ELBOW{0}-DN{1}", angTag, dCat);
                ls = dCat >= 65 ? Math.Max(12.0, odMm * 0.14 + 6.0) : Math.Max(18.0, odMm * 0.48 + 8.0);
                rBend = Math.Max(odMm * 0.725, odMm * 0.80);
                lt = 0.0;
            }
            else if (mat == PlumbingPipeMaterial.Inox304)
            {
                blkName = string.Format("NTT-3D-INOX-ELBOW{0}-DN{1}", angTag, dCat);
                ls = dCat >= 65 ? Math.Max(12.0, odMm * 0.14 + 6.0) : Math.Max(18.0, odMm * 0.48 + 8.0);
                rBend = Math.Max(odMm * 0.725, odMm * 0.80);
                lt = 0.0;
            }
            else
            {
                blkName = string.Format("NTT-3D-UPVC-ELBOW{0}-D{1}", angTag, dCat);
                ls = Math.Max(18.0, odMm * 0.45 + 8.0);
                rBend = Math.Max(odMm * 0.725, odMm * 0.78);
                lt = 0.0;
            }
            setback = is45 ? (ls + lt + rBend * Math.Tan(Math.PI / 8.0)) : (ls + lt + rBend);

            double cross = uIn.X * uOut.Y - uIn.Y * uOut.X;
            Point3d insPt;
            double rot;
            if (cross >= 0)
            {
                insPt = vertex - uIn * setback;
                rot = Math.Atan2(uIn.Y, uIn.X);
            }
            else
            {
                insPt = vertex + uOut * setback;
                rot = Math.Atan2(-uOut.Y, -uOut.X);
            }

            using (DocumentLock dl = doc.LockDocument())
            {
                ObjectId btrId = EnsureBlockImported(doc.Database, blkName, blkName + ".dwg");
                if (btrId.IsNull) return ObjectId.Null;
                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    BlockReference br = new BlockReference(insPt, btrId);
                    br.Layer = layer;
                    br.Rotation = rot;
                    br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    ObjectId id = ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);
                    AttachPipeXData(tr, br, cfg.SystemType, mat, dCat, cfg.SlopePercent, cfg.ElevationMm, cfg.ElevationMm, cfg.DrawMode, 0.0, false);
                    tr.Commit();
                    return id;
                }
            }
        }

        private static ObjectId InsertPipeReducerFitting(Document doc, Point3d pt, Vector3d dir, PlumbingPipeConfig cfg,
            double fromDia, double toDia, out double redLen)
        {
            redLen = 0.0;
            PlumbingPipeMaterial mat = EnsureValidMaterialForSystem(cfg.SystemType, cfg.Material);
            int dBig = SnapDiameterToCatalog(cfg.SystemType, mat, Math.Max(fromDia, toDia));
            int dSmall = SnapDiameterToCatalog(cfg.SystemType, mat, Math.Min(fromDia, toDia));
            if (dBig == dSmall) return ObjectId.Null;

            string prefix;
            if (mat == PlumbingPipeMaterial.PPR) prefix = "NTT-3D-PPR-RED-D";
            else if (mat == PlumbingPipeMaterial.HDPE) prefix = "NTT-3D-HDPE-RED-D";
            else if (mat == PlumbingPipeMaterial.GI) prefix = "NTT-3D-GI-RED-DN";
            else if (mat == PlumbingPipeMaterial.Inox304) prefix = "NTT-3D-INOX-RED-DN";
            else prefix = IsDrainageSlopedSystem(cfg.SystemType) ? "NTT-3D-UPVC-RED-ECC-D" : "NTT-3D-UPVC-RED-CON-D";
            string blkName = string.Format("{0}{1}x{2}", prefix, dBig, dSmall);
            if (FindLod400SpecByName(blkName) == null) return ObjectId.Null;

            redLen = Math.Max(45.0, (dBig - dSmall) * 0.85 + dBig * 0.85);
            double rot = (fromDia >= toDia) ? Math.Atan2(dir.Y, dir.X) : Math.Atan2(-dir.Y, -dir.X);
            Point3d insPt = (fromDia >= toDia) ? pt : (pt + dir * redLen);

            using (DocumentLock dl = doc.LockDocument())
            {
                ObjectId btrId = EnsureBlockImported(doc.Database, blkName, blkName + ".dwg");
                if (btrId.IsNull) return ObjectId.Null;
                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    BlockReference br = new BlockReference(insPt, btrId);
                    br.Layer = GetPipeSystemLayer(cfg.SystemType);
                    br.Rotation = rot;
                    br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    ObjectId id = ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);
                    AttachPipeXData(tr, br, cfg.SystemType, cfg.DiameterMm, cfg.SlopePercent, cfg.ElevationMm, cfg.ElevationMm, cfg.DrawMode, 0.0, false);
                    tr.Commit();
                    return id;
                }
            }
        }

        private static ObjectId InsertBranchTeeOrWyeFitting(Document doc, MainPipeSnapHit snap, PlumbingPipeConfig cfg,
            Vector3d branchDir, out double branchTrim)
        {
            branchTrim = 0.0;
            string layer = GetPipeSystemLayer(cfg.SystemType);
            int dMain = SnapDiameterToCatalog(cfg.SystemType, snap.PipeInfo.DiameterMm);
            int dBr = SnapDiameterToCatalog(cfg.SystemType, cfg.DiameterMm);

            if (cfg.DrawMode == PlumbingDrawMode.SingleLine)
            {
                // Chế độ Đơn nét: chèn vòng tròn dấu nhánh Tê / Y chuẩn 1:100
                using (DocumentLock dl = doc.LockDocument())
                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    Circle dot = new Circle(snap.SnapPt, Vector3d.ZAxis, Math.Max(14.0, dBr * 0.35));
                    dot.Layer = layer;
                    ObjectId id = ms.AppendEntity(dot);
                    tr.AddNewlyCreatedDBObject(dot, true);
                    tr.Commit();
                    return id;
                }
            }

            PlumbingPipeMaterial mat = EnsureValidMaterialForSystem(cfg.SystemType, cfg.Material);
            double absDot = Math.Abs(snap.MainDir.DotProduct(branchDir));
            double acuteDeg = Math.Acos(Math.Min(1.0, absDot)) * 180.0 / Math.PI;
            bool isAngled45 = (acuteDeg >= 15.0 && acuteDeg < 68.0);
            bool useWye = (mat == PlumbingPipeMaterial.uPVC) && (isAngled45 || IsDrainageSlopedSystem(cfg.SystemType));

            dMain = SnapDiameterToCatalog(cfg.SystemType, mat, snap.PipeInfo.DiameterMm);
            dBr = SnapDiameterToCatalog(cfg.SystemType, mat, cfg.DiameterMm);
            string blkName;
            if (mat == PlumbingPipeMaterial.PPR)
            {
                blkName = (dMain == dBr) ? string.Format("NTT-3D-PPR-TEE-D{0}", dMain) : string.Format("NTT-3D-PPR-RED-TEE-D{0}x{1}", dMain, dBr);
                if (FindLod400SpecByName(blkName) == null) blkName = string.Format("NTT-3D-PPR-TEE-D{0}", dMain);
            }
            else if (mat == PlumbingPipeMaterial.HDPE)
            {
                blkName = (dMain == dBr) ? string.Format("NTT-3D-HDPE-TEE-D{0}", dMain) : string.Format("NTT-3D-HDPE-RED-TEE-D{0}x{1}", dMain, dBr);
                if (FindLod400SpecByName(blkName) == null) blkName = string.Format("NTT-3D-HDPE-TEE-D{0}", dMain);
            }
            else if (mat == PlumbingPipeMaterial.GI)
            {
                blkName = (dMain == dBr) ? string.Format("NTT-3D-GI-TEE-DN{0}", dMain) : string.Format("NTT-3D-GI-RED-TEE-DN{0}x{1}", dMain, dBr);
                if (FindLod400SpecByName(blkName) == null) blkName = string.Format("NTT-3D-GI-TEE-DN{0}", dMain);
            }
            else if (mat == PlumbingPipeMaterial.Inox304)
            {
                blkName = (dMain == dBr) ? string.Format("NTT-3D-INOX-TEE-DN{0}", dMain) : string.Format("NTT-3D-INOX-RED-TEE-DN{0}x{1}", dMain, dBr);
                if (FindLod400SpecByName(blkName) == null) blkName = string.Format("NTT-3D-INOX-TEE-DN{0}", dMain);
            }
            else if (useWye)
            {
                blkName = (dMain == dBr) ? string.Format("NTT-3D-UPVC-WYE45-D{0}", dMain) : string.Format("NTT-3D-UPVC-RED-WYE45-D{0}x{1}", dMain, dBr);
                if (FindLod400SpecByName(blkName) == null) blkName = string.Format("NTT-3D-UPVC-WYE45-D{0}", dMain);
            }
            else
            {
                blkName = (dMain == dBr) ? string.Format("NTT-3D-UPVC-TEE-D{0}", dMain) : string.Format("NTT-3D-UPVC-RED-TEE-D{0}x{1}", dMain, dBr);
                if (FindLod400SpecByName(blkName) == null) blkName = string.Format("NTT-3D-UPVC-TEE-D{0}", dMain);
            }

            Vector3d mDir = snap.MainDir;
            double rot;
            double scaleY = 1.0;
            Point3d insPt;
            if (useWye)
            {
                // Chữ Y 45° (chỉ gồm Line + Solid3d, KHÔNG có Arc): hướng +X khớp chiều tiến của nhánh 45°, lật Y khi rẽ phải -> khớp đủ 4 góc phần tư!
                if (mDir.DotProduct(branchDir) < 0) mDir = -mDir;
                double crossW = mDir.X * branchDir.Y - mDir.Y * branchDir.X;
                if (crossW < 0) scaleY = -1.0;
                rot = Math.Atan2(mDir.Y, mDir.X);

                double Ls1 = Math.Max(22.0, dMain * 0.48 + 10.0);
                double Ls2 = Math.Max(22.0, dBr * 0.48 + 10.0);
                double bodyL = dMain * 1.60 + dBr * 0.65;
                double xb = Ls1 + bodyL * 0.24;
                double branchLen = dMain * 1.15 + Ls2 * 1.35;
                insPt = snap.SnapPt - mDir * xb;
                branchTrim = branchLen * 0.72; // Ống nhánh cắm sâu 28% vào cổ dán keo Chữ Y chuẩn thực tế -> khít tuyệt đối 2D & 3D!
            }
            else
            {
                double cross = mDir.X * branchDir.Y - mDir.Y * branchDir.X;
                if (cross < 0) mDir = -mDir; // Xoay 180° để nhánh +Y của Block luôn khớp phía kéo nhánh (CẤM ScaleY < 0!)
                rot = Math.Atan2(mDir.Y, mDir.X);
                double od1 = GetPipeOuterDiameterMm(mat, dMain);
                double od2 = GetPipeOuterDiameterMm(mat, dBr);
                double halfBody = Math.Max(36.0, od1 * 0.44 + 8.0 + od2 * 0.58 + Math.Max(5.0, od1 * 0.08));
                insPt = snap.SnapPt - mDir * halfBody;
                branchTrim = Math.Max(28.0, od1 * 0.56 + Math.Max(18.0, od2 * 0.44 + 8.0));
            }

            using (DocumentLock dl = doc.LockDocument())
            {
                ObjectId btrId = EnsureBlockImported(doc.Database, blkName, blkName + ".dwg");
                if (btrId.IsNull) return ObjectId.Null;
                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    BlockReference br = new BlockReference(insPt, btrId);
                    br.Layer = layer;
                    br.Rotation = rot;
                    br.ScaleFactors = new Scale3d(1.0, scaleY, 1.0);
                    ObjectId id = ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);
                    AttachPipeXData(tr, br, cfg.SystemType, mat, dBr, cfg.SlopePercent, cfg.ElevationMm, cfg.ElevationMm, cfg.DrawMode, 0.0, false);
                    tr.Commit();
                    return id;
                }
            }
        }

        private static List<ObjectId> InsertVerticalRiserSymbol(Document doc, Point3d pt, PlumbingPipeConfig cfg, double elFrom, double elTo)
        {
            List<ObjectId> ids = new List<ObjectId>();
            string layer = GetPipeSystemLayer(cfg.SystemType);
            double r = Math.Max(22.0, cfg.DiameterMm * 0.55);
            bool goingUp = (elTo > elFrom);

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                Circle outer = new Circle(pt, Vector3d.ZAxis, r);
                outer.Layer = layer;
                ObjectId outerId = ms.AppendEntity(outer);
                tr.AddNewlyCreatedDBObject(outer, true);
                AttachPipeXData(tr, outer, cfg.SystemType, cfg.DiameterMm, 0.0, elFrom, elTo, cfg.DrawMode, Math.Abs(elTo - elFrom), true);
                ids.Add(outerId);

                if (goingUp)
                {
                    // Ký hiệu TCVN ống đi LÊN: chấm tâm + chữ thập mảnh
                    Circle dot = new Circle(pt, Vector3d.ZAxis, Math.Max(5.0, r * 0.28));
                    dot.Layer = layer;
                    ids.Add(ms.AppendEntity(dot));
                    tr.AddNewlyCreatedDBObject(dot, true);
                }
                else
                {
                    // Ký hiệu TCVN ống đi XUỐNG: 2 nét chéo góc phần tư
                    Line l1 = new Line(new Point3d(pt.X - r, pt.Y, 0), new Point3d(pt.X + r, pt.Y, 0));
                    l1.Layer = layer;
                    ids.Add(ms.AppendEntity(l1));
                    tr.AddNewlyCreatedDBObject(l1, true);
                    Line l2 = new Line(new Point3d(pt.X, pt.Y - r, 0), new Point3d(pt.X, pt.Y + r, 0));
                    l2.Layer = layer;
                    ids.Add(ms.AppendEntity(l2));
                    tr.AddNewlyCreatedDBObject(l2, true);
                }

                MText mt = new MText();
                mt.Layer = layer;
                mt.TextHeight = 45.0;
                mt.Attachment = AttachmentPoint.MiddleLeft;
                mt.Location = new Point3d(pt.X + r + 25.0, pt.Y, 0.0);
                mt.Contents = string.Format("{0} {1}-Ø{2:0} (EL{3:+0;-0;0}→{4:+0;-0;0})",
                    goingUp ? "↑" : "↓", GetPipeSystemCode(cfg.SystemType), cfg.DiameterMm, elFrom, elTo);
                ids.Add(ms.AppendEntity(mt));
                tr.AddNewlyCreatedDBObject(mt, true);

                tr.Commit();
            }
            return ids;
        }

        private static List<ObjectId> DrawPipeLabelAndArrow(Document doc, Point3d p0, Point3d p1, PlumbingPipeConfig cfg, double el1, double el2)
        {
            List<ObjectId> ids = new List<ObjectId>();
            Vector3d vec = p1 - p0;
            double len = vec.Length;
            if (len < 150.0) return ids;
            Vector3d u = vec / len;
            Vector3d n = new Vector3d(-u.Y, u.X, 0.0);
            double ang = Math.Atan2(u.Y, u.X);
            if (ang > Math.PI * 0.5 || ang <= -Math.PI * 0.5)
            {
                ang += Math.PI;
                n = -n;
            }
            string layer = GetPipeSystemLayer(cfg.SystemType);
            Point3d mid = p0 + vec * 0.5;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                EnsureLayer(doc.Database, tr, "MEP_CTN_TEXT", 7);
                Color sysColor = Color.FromColorIndex(ColorMethod.ByAci, GetPipeSystemAci(cfg.SystemType));
                BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                double txtH = cfg.TextHeightMm > 1.0 ? cfg.TextHeightMm : 100.0;
                double odMm = GetPipeOuterDiameterMm(cfg.Material, cfg.DiameterMm);
                MText mt = new MText();
                mt.Layer = "MEP_CTN_TEXT";
                mt.Color = sysColor;
                mt.TextHeight = txtH;
                mt.Attachment = AttachmentPoint.BottomCenter;
                mt.Rotation = ang;
                mt.Location = mid + n * (odMm * 0.5 + Math.Max(35.0, txtH * 0.45));
                string slopeStr = cfg.SlopePercent > 0.01 ? string.Format(" i={0:0.#}%", cfg.SlopePercent) : "";
                mt.Contents = string.Format("{0}-{1} {2}{3} EL{4:+0;-0;0}",
                    GetPipeSystemCode(cfg.SystemType), GetPipeMaterialLabel(cfg.SystemType, cfg.Material),
                    FormatDiameterTag(cfg.Material, cfg.DiameterMm), slopeStr, el1);
                ids.Add(ms.AppendEntity(mt));
                tr.AddNewlyCreatedDBObject(mt, true);

                // Mũi tên chỉ chiều chảy thực (đặt trên lớp MEP_CTN_TEXT để không bị nhận nhầm thành ống 3D)
                Vector3d flowU = cfg.ReverseSlope ? -u : u;
                Vector3d flowN = new Vector3d(-flowU.Y, flowU.X, 0.0);
                double ah = Math.Max(28.0, Math.Min(180.0, txtH * 0.65));
                Point3d arrCtr = p0 + vec * 0.25 + n * (odMm * 0.5 + Math.Max(24.0, txtH * 0.35));
                Polyline arr = new Polyline(3);
                arr.AddVertexAt(0, new Point2d(arrCtr.X - flowU.X * ah + flowN.X * ah * 0.4, arrCtr.Y - flowU.Y * ah + flowN.Y * ah * 0.4), 0, 0, 0);
                arr.AddVertexAt(1, new Point2d(arrCtr.X + flowU.X * ah * 0.4, arrCtr.Y + flowU.Y * ah * 0.4), 0, 0, 0);
                arr.AddVertexAt(2, new Point2d(arrCtr.X - flowU.X * ah - flowN.X * ah * 0.4, arrCtr.Y - flowU.Y * ah - flowN.Y * ah * 0.4), 0, 0, 0);
                arr.Layer = "MEP_CTN_TEXT";
                arr.Color = sysColor;
                ids.Add(ms.AppendEntity(arr));
                tr.AddNewlyCreatedDBObject(arr, true);

                tr.Commit();
            }
            return ids;
        }

        private static MainPipeSnapHit TryFindNearbyMainPipe(Database db, Point3d pt, double tolMm)
        {
            MainPipeSnapHit best = null;
            double bestDist = tolMm;
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return null;
            Editor ed = doc.Editor;

            // Dùng SelectCrossingWindow + SelectionFilter theo XData NTT_CTN_PIPE (< 0.5ms ngay cả trên bản vẽ 200.000 đối tượng!)
            ObjectId[] candIds = null;
            try
            {
                Point3d pMin = new Point3d(pt.X - tolMm, pt.Y - tolMm, 0.0);
                Point3d pMax = new Point3d(pt.X + tolMm, pt.Y + tolMm, 0.0);
                TypedValue[] filt = new TypedValue[]
                {
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppPlumbingPipe)
                };
                PromptSelectionResult psr = ed.SelectCrossingWindow(pMin, pMax, new SelectionFilter(filt));
                if (psr.Status == PromptStatus.OK && psr.Value != null)
                {
                    candIds = psr.Value.GetObjectIds();
                }
            }
            catch { candIds = null; }

            if (candIds == null || candIds.Length == 0) return null;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                for (int i = 0; i < candIds.Length; i++)
                {
                    Entity ent = tr.GetObject(candIds[i], OpenMode.ForRead, false) as Entity;
                    Curve cv = ent as Curve;
                    if (cv == null || cv is Circle) continue;
                    PlumbingPipeXDataInfo xInfo;
                    if (!TryReadPipeXData(cv, out xInfo) || xInfo.IsRiser) continue;
                    try
                    {
                        Point3d cp = cv.GetClosestPointTo(pt, false);
                        double dist = cp.DistanceTo(pt);
                        if (dist < bestDist)
                        {
                            double param = cv.GetParameterAtPoint(cp);
                            Vector3d tan = cv.GetFirstDerivative(param);
                            if (tan.Length < 1e-4) continue;
                            double dStart = cv.GetDistanceAtParameter(param);
                            double dTotal = cv.GetDistanceAtParameter(cv.EndParam);
                            double frac = dTotal > 1.0 ? (dStart / dTotal) : 0.0;
                            bestDist = dist;
                            best = new MainPipeSnapHit
                            {
                                LineId = candIds[i],
                                SnapPt = new Point3d(cp.X, cp.Y, 0.0),
                                MainDir = new Vector3d(tan.X, tan.Y, 0.0).GetNormal(),
                                PipeInfo = xInfo,
                                InterpElMm = xInfo.ElStartMm + (xInfo.ElEndMm - xInfo.ElStartMm) * frac
                            };
                        }
                    }
                    catch { }
                }
                tr.Commit();
            }
            return best;
        }

        private static void EraseEntityIds(Document doc, List<ObjectId> ids)
        {
            if (doc == null || ids == null || ids.Count == 0) return;
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                for (int i = 0; i < ids.Count; i++)
                {
                    if (ids[i].IsNull || ids[i].IsErased) continue;
                    Entity ent = tr.GetObject(ids[i], OpenMode.ForWrite, false) as Entity;
                    if (ent != null) ent.Erase();
                }
                tr.Commit();
            }
        }

        // -----------------------------------------------------------------------------------------
        // 2. LỆNH VCTNPL — CHUYỂN POLYLINE / LINE CÓ SẴN THÀNH TUYẾN ỐNG CTN LOD 400 / ĐƠN NÉT
        // -----------------------------------------------------------------------------------------
        public static void ExecuteConvertPolylineToPipes()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            EnsureAllPlumbingPipeLayers(db);

            PlumbingPipeConfig cfg = ActivePipeConfig.Clone();
            PromptSelectionOptions pso = new PromptSelectionOptions();
            pso.MessageForAdding = string.Format("\n[NTT VCTNPL] Chọn Polyline / Line để chuyển thành tuyến ống {0} Ø{1:0}: ",
                GetPipeSystemCode(cfg.SystemType), cfg.DiameterMm);
            TypedValue[] filt = new TypedValue[] { new TypedValue((int)DxfCode.Start, "LWPOLYLINE,LINE") };
            PromptSelectionResult psr = ed.GetSelection(pso, new SelectionFilter(filt));
            if (psr.Status != PromptStatus.OK) return;

            PromptKeywordOptions pkoDel = new PromptKeywordOptions("\nXóa nét Polyline gốc sau khi chuyển đổi? [C-Có xóa/K-Giữ lại] <C>: ");
            pkoDel.Keywords.Add("C"); pkoDel.Keywords.Add("K");
            pkoDel.Keywords.Default = "C";
            pkoDel.AllowNone = true;
            PromptResult prDel = ed.GetKeywords(pkoDel);
            if (prDel.Status == PromptStatus.Cancel) return;
            bool delSource = !(prDel.Status == PromptStatus.OK && string.Equals(prDel.StringResult, "K", StringComparison.OrdinalIgnoreCase));

            List<List<Point3d>> paths = new List<List<Point3d>>();
            List<ObjectId> srcIds = new List<ObjectId>();
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (SelectedObject so in psr.Value)
                {
                    if (so == null) continue;
                    Entity ent = tr.GetObject(so.ObjectId, OpenMode.ForRead, false) as Entity;
                    if (ent is Line)
                    {
                        Line l = (Line)ent;
                        paths.Add(new List<Point3d> { new Point3d(l.StartPoint.X, l.StartPoint.Y, 0), new Point3d(l.EndPoint.X, l.EndPoint.Y, 0) });
                        srcIds.Add(so.ObjectId);
                    }
                    else if (ent is Polyline)
                    {
                        Polyline pl = (Polyline)ent;
                        if (pl.NumberOfVertices < 2) continue;
                        List<Point3d> pts = new List<Point3d>();
                        for (int v = 0; v < pl.NumberOfVertices; v++)
                        {
                            Point2d p2 = pl.GetPoint2dAt(v);
                            pts.Add(new Point3d(p2.X, p2.Y, 0));
                        }
                        if (pl.Closed) pts.Add(pts[0]);
                        paths.Add(pts);
                        srcIds.Add(so.ObjectId);
                    }
                }
                tr.Commit();
            }

            int segTotal = 0;
            for (int pi = 0; pi < paths.Count; pi++)
            {
                List<Point3d> pts = paths[pi];
                double curEl = cfg.ElevationMm;
                double elSign = cfg.ReverseSlope ? 1.0 : -1.0;
                double prevSetbackEnd = 0.0;

                for (int si = 0; si < pts.Count - 1; si++)
                {
                    Point3d a = pts[si], b = pts[si + 1];
                    double len = a.DistanceTo(b);
                    if (len < 20.0) continue;
                    Vector3d u = (b - a).GetNormal();
                    double sbEnd = 0.0;
                    if (si + 2 < pts.Count)
                    {
                        Point3d c = pts[si + 2];
                        if (b.DistanceTo(c) >= 20.0)
                        {
                            Vector3d uNext = (c - b).GetNormal();
                            double dot = Math.Max(-1.0, Math.Min(1.0, u.DotProduct(uNext)));
                            double turnDeg = Math.Acos(dot) * 180.0 / Math.PI;
                            if (turnDeg >= 22.0 && turnDeg <= 125.0)
                            {
                                InsertPipeCornerFitting(doc, b, u, uNext, turnDeg, cfg, out sbEnd);
                            }
                        }
                    }
                    Point3d pStart = a + u * Math.Min(prevSetbackEnd, len * 0.4);
                    Point3d pEnd = b - u * Math.Min(sbEnd, len * 0.4);
                    double nextEl = curEl + elSign * len * (cfg.SlopePercent / 100.0);
                    DrawPipeStraightRun(doc, pStart, pEnd, cfg, curEl, nextEl);
                    if (cfg.AutoLabel && len >= 250.0)
                        DrawPipeLabelAndArrow(doc, a, b, cfg, curEl, nextEl);
                    curEl = nextEl;
                    prevSetbackEnd = sbEnd;
                    segTotal++;
                }
            }

            if (delSource) EraseEntityIds(doc, srcIds);
            ed.WriteMessage(string.Format("\n[NTT VCTNPL] Đã chuyển đổi {0} đoạn thành tuyến ống {1} Ø{2:0} thành công!\n",
                segTotal, GetPipeSystemCode(cfg.SystemType), cfg.DiameterMm));
        }

        // -----------------------------------------------------------------------------------------
        // 3. LỆNH VCTNVAN — CHÈN NHANH VAN BI / VAN 1 CHIỀU / NỐI MỀM / Y LỌC CẮT THẲNG VÀO ỐNG
        // -----------------------------------------------------------------------------------------
        public static void ExecuteInsertValveOnPipe()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            EnsureAllPlumbingPipeLayers(db);

            PromptKeywordOptions pko = new PromptKeywordOptions(
                "\n[NTT VCTNVAN] Chọn loại Van/Phụ kiện [1-Van Bi/2-Van 1 Chiều Lá Lật/3-Van 1 Chiều Lò Xo/4-Nối Mềm Cao Su/5-Nối Mềm Inox/6-Y Lọc/7-Van Cổng/8-Đồng Hồ Nước] <1>: ");
            pko.Keywords.Add("1"); pko.Keywords.Add("2"); pko.Keywords.Add("3"); pko.Keywords.Add("4");
            pko.Keywords.Add("5"); pko.Keywords.Add("6"); pko.Keywords.Add("7"); pko.Keywords.Add("8");
            pko.Keywords.Default = "1";
            pko.AllowNone = true;
            PromptResult pr = ed.GetKeywords(pko);
            if (pr.Status == PromptStatus.Cancel) return;
            string choice = (pr.Status == PromptStatus.OK) ? pr.StringResult : "1";

            PromptPointOptions ppo = new PromptPointOptions("\nClick vị trí trên đoạn ống CTN cần cắt & chèn Van/Phụ kiện: ");
            PromptPointResult ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) return;
            Point3d pickWcs = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            Point3d pick2d = new Point3d(pickWcs.X, pickWcs.Y, 0.0);

            MainPipeSnapHit hit = TryFindNearbyMainPipe(db, pick2d, 250.0);
            double dia = (hit != null && hit.PipeInfo != null) ? hit.PipeInfo.DiameterMm : ActivePipeConfig.DiameterMm;
            PlumbingSystemType sys = (hit != null && hit.PipeInfo != null) ? hit.PipeInfo.SystemType : ActivePipeConfig.SystemType;
            PlumbingPipeMaterial pipeMat = (hit != null && hit.PipeInfo != null)
                ? ParseMaterialFromString(hit.PipeInfo.Material, sys)
                : ActivePipeConfig.Material;
            Vector3d dir = (hit != null) ? hit.MainDir : Vector3d.XAxis;
            Point3d insMid = (hit != null) ? hit.SnapPt : pick2d;

            int dn = MapPipeOdToNominalDn(dia);
            bool useFlange = (dn >= 65) && (pipeMat != PlumbingPipeMaterial.uPVC);
            string blkName = ResolveValveBlockName(choice, dn, dia, useFlange, pipeMat);
            double valveLen = EstimateValveLengthMm(choice, dia, useFlange, blkName);

            Point3d insStart = insMid - dir * (valveLen * 0.5);
            double rot = Math.Atan2(dir.Y, dir.X);
            string layer = GetPipeSystemLayer(sys);

            using (DocumentLock dl = doc.LockDocument())
            {
                ObjectId btrId = EnsureBlockImported(db, blkName, blkName + ".dwg");
                if (btrId.IsNull)
                {
                    ed.WriteMessage(string.Format("\n[LỖI VCTNVAN] Không nạp được block {0}.\n", blkName));
                    return;
                }

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    // Tự động cắt đôi đoạn ống đơn nét (hoặc tim ống) tại vị trí đặt Van chừa đúng khoảng L_van
                    if (hit != null && !hit.LineId.IsNull)
                    {
                        Entity hitEnt = tr.GetObject(hit.LineId, OpenMode.ForWrite, false) as Entity;
                        if (hitEnt is Line)
                        {
                            Line ln = (Line)hitEnt;
                            Point3d cutA = insMid - dir * (valveLen * 0.5);
                            Point3d cutB = insMid + dir * (valveLen * 0.5);
                            Point3d origEnd = ln.EndPoint;
                            if (ln.StartPoint.DistanceTo(cutA) > 15.0 && origEnd.DistanceTo(cutB) > 15.0)
                            {
                                ln.EndPoint = cutA;
                                Line ln2 = new Line(cutB, origEnd);
                                ln2.Layer = ln.Layer;
                                ln2.Color = ln.Color;
                                ms.AppendEntity(ln2);
                                tr.AddNewlyCreatedDBObject(ln2, true);
                                AttachPipeXData(tr, ln2, sys, dia, hit.PipeInfo.SlopePercent, hit.InterpElMm, hit.PipeInfo.ElEndMm,
                                    hit.PipeInfo.DrawMode, cutB.DistanceTo(origEnd), false);
                            }
                        }
                        else if (hitEnt is Polyline)
                        {
                            Polyline pl = (Polyline)hitEnt;
                            if (pl.NumberOfVertices == 2)
                            {
                                Point3d pA = new Point3d(pl.GetPoint2dAt(0).X, pl.GetPoint2dAt(0).Y, 0);
                                Point3d pB = new Point3d(pl.GetPoint2dAt(1).X, pl.GetPoint2dAt(1).Y, 0);
                                Point3d cutA = insMid - dir * (valveLen * 0.5);
                                Point3d cutB = insMid + dir * (valveLen * 0.5);
                                if (pA.DistanceTo(cutA) > 15.0 && pB.DistanceTo(cutB) > 15.0)
                                {
                                    pl.SetPointAt(1, new Point2d(cutA.X, cutA.Y));
                                    Polyline pl2 = new Polyline(2);
                                    pl2.AddVertexAt(0, new Point2d(cutB.X, cutB.Y), 0, 0, 0);
                                    pl2.AddVertexAt(1, new Point2d(pB.X, pB.Y), 0, 0, 0);
                                    pl2.ConstantWidth = pl.ConstantWidth;
                                    pl2.Layer = pl.Layer;
                                    ms.AppendEntity(pl2);
                                    tr.AddNewlyCreatedDBObject(pl2, true);
                                    AttachPipeXData(tr, pl2, sys, dia, hit.PipeInfo.SlopePercent, hit.InterpElMm, hit.PipeInfo.ElEndMm,
                                        hit.PipeInfo.DrawMode, cutB.DistanceTo(pB), false);
                                }
                            }
                        }
                    }

                    BlockReference br = new BlockReference(insStart, btrId);
                    br.Layer = layer;
                    br.Rotation = rot;
                    br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);
                    double valEl = (hit != null) ? hit.InterpElMm : ActivePipeConfig.ElevationMm;
                    AttachPipeXData(tr, br, sys, pipeMat, dia, 0.0, valEl, valEl, ActivePipeConfig.DrawMode, 0.0, false);
                    tr.Commit();
                }
            }
            ed.WriteMessage(string.Format("\n[NTT VCTNVAN] Đã cắt ống & chèn {0} thành công!\n", blkName));
        }

        private static int MapPipeOdToNominalDn(double odMm)
        {
            if (odMm <= 22.0) return 15;
            if (odMm <= 28.0) return 20;
            if (odMm <= 36.0) return 25;
            if (odMm <= 44.0) return 32;
            if (odMm <= 52.0) return 40;
            if (odMm <= 65.0) return 50;
            if (odMm <= 78.0) return 65;
            if (odMm <= 95.0) return 80;
            if (odMm <= 118.0) return 100;
            if (odMm <= 145.0) return 125;
            if (odMm <= 175.0) return 150;
            return 200;
        }

        private static string ResolveValveBlockName(string choice, int dn, double odMm, bool useFlange, PlumbingPipeMaterial pipeMat)
        {
            if (choice == "1")
            {
                if (pipeMat == PlumbingPipeMaterial.uPVC && odMm <= 114.0)
                {
                    int[] upvcSizes = new int[] { 21, 27, 34, 42, 48, 60, 75, 90, 110 };
                    int bestD = upvcSizes[0];
                    double bestDiff = Math.Abs(odMm - bestD);
                    for (int i = 1; i < upvcSizes.Length; i++)
                    {
                        double df = Math.Abs(odMm - upvcSizes[i]);
                        if (df < bestDiff) { bestDiff = df; bestD = upvcSizes[i]; }
                    }
                    string uName = string.Format("NTT-3D-VALVE-BALL-UPVC-D{0}", bestD);
                    if (FindLod400SpecByName(uName) != null) return uName;
                }
                if (pipeMat == PlumbingPipeMaterial.PPR && odMm <= 63.0)
                {
                    int dPpr = SnapDiameterToCatalog(PlumbingSystemType.CW, PlumbingPipeMaterial.PPR, odMm);
                    string pName = string.Format("NTT-3D-VALVE-BALL-PPR-D{0}", dPpr);
                    if (FindLod400SpecByName(pName) != null) return pName;
                }
                return useFlange ? string.Format("NTT-3D-VALVE-BALL-FL-DN{0}", dn) : string.Format("NTT-3D-VALVE-BALL-TH-DN{0}", dn);
            }
            if (choice == "2")
                return useFlange ? string.Format("NTT-3D-VALVE-CHECK-SWING-FL-DN{0}", dn) : string.Format("NTT-3D-VALVE-CHECK-SWING-TH-DN{0}", dn);
            if (choice == "3")
                return useFlange ? string.Format("NTT-3D-VALVE-CHECK-WAFER-DN{0}", dn) : string.Format("NTT-3D-VALVE-CHECK-SPRING-TH-DN{0}", dn);
            if (choice == "4")
                return string.Format("NTT-3D-FLEX-RUBBER-FL-DN{0}", Math.Max(40, dn));
            if (choice == "5")
                return useFlange ? string.Format("NTT-3D-FLEX-INOX-FL-DN{0}", dn) : string.Format("NTT-3D-FLEX-INOX-TH-DN{0}", dn);
            if (choice == "6")
                return useFlange ? string.Format("NTT-3D-STRAINER-Y-FL-DN{0}", dn) : string.Format("NTT-3D-STRAINER-Y-TH-DN{0}", dn);
            if (choice == "7")
                return useFlange ? string.Format("NTT-3D-VALVE-GATE-FL-DN{0}", dn) : string.Format("NTT-3D-VALVE-GATE-TH-DN{0}", dn);
            return useFlange ? string.Format("NTT-3D-METER-WATER-FL-DN{0}", dn) : string.Format("NTT-3D-METER-WATER-TH-DN{0}", dn);
        }

        private static double EstimateValveLengthMm(string choice, double d, bool useFlange, string blkName)
        {
            if (!string.IsNullOrEmpty(blkName) && blkName.IndexOf("VALVE-BALL-UPVC", StringComparison.OrdinalIgnoreCase) >= 0)
                return Math.Max(78.0, d * 2.35 + 18.0);
            if (choice == "4") return Math.Max(115.0, d * 1.25 + 65.0);
            if (choice == "5") return useFlange ? Math.Max(170.0, d * 2.1 + 70.0) : Math.Max(160.0, d * 4.2 + 40.0);
            if (choice == "6") return useFlange ? Math.Max(150.0, d * 2.1 + 55.0) : Math.Max(82.0, d * 2.4 + 20.0);
            if (choice == "8") return useFlange ? Math.Max(155.0, d * 1.9 + 65.0) : Math.Max(115.0, d * 3.1 + 35.0);
            return useFlange ? Math.Max(115.0, d * 1.65 + 45.0) : Math.Max(68.0, d * 2.15 + 16.0);
        }

        // -----------------------------------------------------------------------------------------
        // 4. LỆNH BOQCTN — BÓC TÁCH KHỐI LƯỢNG ỐNG (MÉT + CÂY 4M + 5% HAO HỤT) & PHỤ KIỆN/VAN
        // -----------------------------------------------------------------------------------------
        public static void ExecutePlumbingBoqTable()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;
            EnsureAllPlumbingPipeLayers(db);

            PromptKeywordOptions pkoScope = new PromptKeywordOptions("\n[NTT BOQCTN] Phạm vi bóc tách khối lượng CTN [T-Toàn bản vẽ/C-Chọn vùng] <T>: ");
            pkoScope.Keywords.Add("T"); pkoScope.Keywords.Add("C");
            pkoScope.Keywords.Default = "T";
            pkoScope.AllowNone = true;
            PromptResult prScope = ed.GetKeywords(pkoScope);
            if (prScope.Status == PromptStatus.Cancel) return;
            bool selectArea = (prScope.Status == PromptStatus.OK && string.Equals(prScope.StringResult, "C", StringComparison.OrdinalIgnoreCase));

            List<ObjectId> targetIds = new List<ObjectId>();
            if (selectArea)
            {
                PromptSelectionResult psr = ed.GetSelection();
                if (psr.Status != PromptStatus.OK) return;
                foreach (SelectedObject so in psr.Value)
                    if (so != null) targetIds.Add(so.ObjectId);
            }
            else
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    foreach (ObjectId id in ms) targetIds.Add(id);
                    tr.Commit();
                }
            }

            Dictionary<string, double> pipeLenMap = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> fitCountMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                for (int i = 0; i < targetIds.Count; i++)
                {
                    Entity ent = tr.GetObject(targetIds[i], OpenMode.ForRead, false) as Entity;
                    if (ent == null || ent.IsErased) continue;

                    PlumbingPipeXDataInfo xInfo;
                    if (TryReadPipeXData(ent, out xInfo))
                    {
                        string key = string.Format("{0} | Ống {1} Ø{2:0}", GetPipeSystemCode(xInfo.SystemType), xInfo.Material, xInfo.DiameterMm);
                        double cur;
                        pipeLenMap.TryGetValue(key, out cur);
                        pipeLenMap[key] = cur + (xInfo.LengthMm / 1000.0);

                        if (xInfo.IsRiser)
                        {
                            string rElb = string.Format("{0} | Cút đứng 90° {1} Ø{2:0}", GetPipeSystemCode(xInfo.SystemType), xInfo.Material, xInfo.DiameterMm);
                            int ec;
                            fitCountMap.TryGetValue(rElb, out ec);
                            fitCountMap[rElb] = ec + 2;
                        }
                        continue;
                    }

                    BlockReference br = ent as BlockReference;
                    if (br != null)
                    {
                        string bn = br.Name;
                        if (br.IsDynamicBlock)
                        {
                            BlockTableRecord dynBtr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                            if (dynBtr != null) bn = dynBtr.Name;
                        }
                        if (string.IsNullOrEmpty(bn)) continue;
                        string up = bn.ToUpperInvariant();
                        if (up.StartsWith("NTT-3D-UPVC-PIPE-") || up.StartsWith("NTT-3D-PPR-PIPE-") ||
                            up.StartsWith("NTT-3D-HDPE-PIPE-") || up.StartsWith("NTT-3D-GI-PIPE-") ||
                            up.StartsWith("NTT-3D-INOX-PIPE-")) continue; // Đã tính theo tim XData
                        PlumbingLod400BlockSpec sp = FindLod400SpecByName(bn);
                        if (sp != null)
                        {
                            string fKey = sp.Description.Replace(" (LOD 400)", "");
                            int fc;
                            fitCountMap.TryGetValue(fKey, out fc);
                            fitCountMap[fKey] = fc + 1;
                        }
                    }
                }
                tr.Commit();
            }

            if (pipeLenMap.Count == 0 && fitCountMap.Count == 0)
            {
                ed.WriteMessage("\n[NTT BOQCTN] Không tìm thấy đối tượng ống hoặc phụ kiện CTN nào trong phạm vi chọn.\n");
                return;
            }

            List<string[]> rows = new List<string[]>();
            int stt = 1;
            List<string> pipeKeys = new List<string>(pipeLenMap.Keys);
            pipeKeys.Sort(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < pipeKeys.Count; i++)
            {
                double mRaw = pipeLenMap[pipeKeys[i]];
                double mWithWaste = mRaw * 1.05;
                string pkUp = pipeKeys[i].ToUpperInvariant();
                double stickM = (pkUp.Contains("HDPE") || pkUp.Contains("GI") || pkUp.Contains("INOX") || pkUp.Contains("SS304")) ? 6.0 : 4.0;
                int sticks = (int)Math.Ceiling(mWithWaste / stickM);
                rows.Add(new string[]
                {
                    (stt++).ToString(),
                    pipeKeys[i],
                    string.Format("m (cây {0:0}m)", stickM),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.00} m", mRaw),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.00} m ({1} cây)", mWithWaste, sticks)
                });
            }

            List<string> fitKeys = new List<string>(fitCountMap.Keys);
            fitKeys.Sort(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < fitKeys.Count; i++)
            {
                int cnt = fitCountMap[fitKeys[i]];
                rows.Add(new string[]
                {
                    (stt++).ToString(),
                    fitKeys[i],
                    "Cái",
                    cnt.ToString(),
                    cnt.ToString()
                });
            }

            PromptPointOptions ppoPt = new PromptPointOptions("\nChọn điểm đặt Bảng Bóc Tách Khối Lượng CTN (BOQCTN) trên bản vẽ: ");
            PromptPointResult pprPt = ed.GetPoint(ppoPt);
            if (pprPt.Status == PromptStatus.OK)
            {
                Point3d wcsPt = pprPt.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                using (DocumentLock dl = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    Table tbl = new Table();
                    tbl.TableStyle = db.Tablestyle;
                    tbl.Position = wcsPt;
                    tbl.Layer = LayerPlumbingTable;
                    tbl.SetSize(rows.Count + 2, 5);
                    tbl.SetRowHeight(14.0);
                    tbl.Columns[0].Width = 35.0;
                    tbl.Columns[1].Width = 220.0;
                    tbl.Columns[2].Width = 65.0;
                    tbl.Columns[3].Width = 85.0;
                    tbl.Columns[4].Width = 115.0;

                    tbl.Cells[0, 0].TextString = "BẢNG TỔNG HỢP KHỐI LƯỢNG ỐNG & PHỤ KIỆN CẤP THOÁT NƯỚC (BOQCTN — +5% HAO HỤT)";
                    tbl.Cells[0, 0].TextHeight = 5.5;
                    tbl.Cells[1, 0].TextString = "STT";
                    tbl.Cells[1, 1].TextString = "CHỦNG LOẠI VẬT TƯ / PHỤ KIỆN CTN";
                    tbl.Cells[1, 2].TextString = "ĐVT";
                    tbl.Cells[1, 3].TextString = "KL THỰC";
                    tbl.Cells[1, 4].TextString = "KL DỰ TOÁN (+5%)";
                    for (int c = 0; c < 5; c++) tbl.Cells[1, c].TextHeight = 4.0;

                    for (int r = 0; r < rows.Count; r++)
                    {
                        for (int c = 0; c < 5; c++)
                        {
                            tbl.Cells[r + 2, c].TextString = rows[r][c];
                            tbl.Cells[r + 2, c].TextHeight = 3.5;
                        }
                    }

                    ms.AppendEntity(tbl);
                    tr.AddNewlyCreatedDBObject(tbl, true);
                    tr.Commit();
                }
                ed.WriteMessage(string.Format("\n[NTT BOQCTN] Đã xuất Bảng BOQ ({0} dòng vật tư) vào bản vẽ!\n", rows.Count));
            }

            PromptKeywordOptions pkoCsv = new PromptKeywordOptions("\nXuất thêm file CSV mở thẳng bằng Excel? [E-Xuất CSV/K-Không] <E>: ");
            pkoCsv.Keywords.Add("E"); pkoCsv.Keywords.Add("K");
            pkoCsv.Keywords.Default = "E";
            pkoCsv.AllowNone = true;
            PromptResult prCsv = ed.GetKeywords(pkoCsv);
            if (prCsv.Status != PromptStatus.Cancel && !(prCsv.Status == PromptStatus.OK && string.Equals(prCsv.StringResult, "K", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    string baseDir = !string.IsNullOrEmpty(doc.Name) && File.Exists(doc.Name)
                        ? Path.GetDirectoryName(doc.Name)
                        : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    string csvPath = Path.Combine(baseDir, string.Format("BOQ_CTN_{0}.csv", DateTime.Now.ToString("yyyyMMdd_HHmmss")));
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("STT,Chủng loại vật tư / Phụ kiện CTN,ĐVT,Khối lượng thực,Khối lượng dự toán (+5%)");
                    for (int r = 0; r < rows.Count; r++)
                    {
                        sb.AppendFormat("\"{0}\",\"{1}\",\"{2}\",\"{3}\",\"{4}\"\r\n",
                            rows[r][0], rows[r][1].Replace("\"", "\"\""), rows[r][2], rows[r][3], rows[r][4]);
                    }
                    File.WriteAllText(csvPath, sb.ToString(), new UTF8Encoding(true));
                    ed.WriteMessage(string.Format("\n[NTT BOQCTN] Đã xuất file CSV mở Excel tại: {0}\n", csvPath));
                }
                catch (Exception ex)
                {
                    ed.WriteMessage(string.Format("\n[LỖI XUẤT CSV] {0}\n", ex.Message));
                }
            }
        }

        // -----------------------------------------------------------------------------------------
        // 5. LỆNH CCCTN — ĐỔI CỠ CHỮ GHI CHÚ ỐNG NƯỚC CTN HÀNG LOẠT (GIỐNG LỆNH CCOD ỐNG ĐIỆN)
        // -----------------------------------------------------------------------------------------
        public static void ExecuteApplyPlumbingTextScale()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            double targetH = ActivePipeConfig != null && ActivePipeConfig.TextHeightMm > 1.0
                ? ActivePipeConfig.TextHeightMm : 100.0;

            PromptSelectionOptions pso = new PromptSelectionOptions();
            pso.MessageForAdding = string.Format("\n[CCCTN] Quét chọn nhãn ống nước cần đổi cỡ chữ -> {0:0.#}mm (hoặc Enter đổi toàn bộ nhãn CTN): ", targetH);
            PromptSelectionResult psr = ed.GetSelection(pso);
            if (psr.Status == PromptStatus.Cancel) return;

            int changed = 0;
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                List<ObjectId> ids = new List<ObjectId>();
                if (psr.Status == PromptStatus.OK && psr.Value != null && psr.Value.Count > 0)
                {
                    ObjectId[] selIds = psr.Value.GetObjectIds();
                    for (int i = 0; i < selIds.Length; i++) ids.Add(selIds[i]);
                }
                else
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    foreach (ObjectId oid in ms)
                    {
                        Entity ent = tr.GetObject(oid, OpenMode.ForRead, false) as Entity;
                        if (ent == null || ent.IsErased) continue;
                        if (!(ent is MText) && !(ent is DBText)) continue;
                        string layUp = (ent.Layer ?? "").ToUpperInvariant();
                        if (layUp.StartsWith("MEP_CTN_")) ids.Add(oid);
                    }
                }

                for (int i = 0; i < ids.Count; i++)
                {
                    Entity ent = tr.GetObject(ids[i], OpenMode.ForWrite, false) as Entity;
                    if (ent == null || ent.IsErased) continue;
                    if (ent is MText)
                    {
                        MText mt = (MText)ent;
                        mt.TextHeight = targetH;
                        changed++;
                    }
                    else if (ent is DBText)
                    {
                        DBText dt = (DBText)ent;
                        dt.Height = targetH;
                        changed++;
                    }
                }
                tr.Commit();
            }

            ed.WriteMessage(string.Format("\n[NTT CCCTN] Đã cập nhật cỡ chữ = {0:0.#}mm cho {1} nhãn ống nước CTN!\n", targetH, changed));
        }
    }
}
