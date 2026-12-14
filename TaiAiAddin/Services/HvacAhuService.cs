using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace TaiAiAddin.Services
{
    public class AhuSpecModel
    {
        public string Code { get; set; }
        public string FileName { get; set; }
        public double LengthMm { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public double WeightKg { get; set; }
        public string AirflowLabel { get; set; }
    }

    public static class HvacAhuService
    {
        public const string RegAppAhuData = "NTT_AHU_DATA";
        public const string LayerHvacAhu = "MEP_HVAC_AHU";
        public const string LayerHvacAhuDetail = "MEP_HVAC_AHU_DETAIL";
        public const string LayerHvacAhuClearance = "MEP_HVAC_AHU_CLEARANCE";
        public const string LayerHvacAhuText = "MEP_HVAC_AHU_TEXT";

        public static readonly AhuSpecModel[] StandardModels = new AhuSpecModel[]
        {
            new AhuSpecModel { Code = "AHU-3900", FileName = "NTT-AHU-3900x2600x1500-800kg.dwg", LengthMm = 3900, WidthMm = 2600, HeightMm = 1500, WeightKg = 800, AirflowLabel = "12,000 CMH" },
            new AhuSpecModel { Code = "AHU-4100", FileName = "NTT-AHU-4100x2300x2000-900kg.dwg", LengthMm = 4100, WidthMm = 2300, HeightMm = 2000, WeightKg = 900, AirflowLabel = "16,000 CMH" },
            new AhuSpecModel { Code = "AHU-4200", FileName = "NTT-AHU-4200x2300x2300-1000kg.dwg", LengthMm = 4200, WidthMm = 2300, HeightMm = 2300, WeightKg = 1000, AirflowLabel = "20,000 CMH" },
            new AhuSpecModel { Code = "AHU-2800", FileName = "NTT-AHU-5000CMH-2800x1200x1600.dwg", LengthMm = 2800, WidthMm = 1200, HeightMm = 1600, WeightKg = 480, AirflowLabel = "5,000 CMH" },
            new AhuSpecModel { Code = "AHU-5600", FileName = "NTT-AHU-30000CMH-5600x2400x2600.dwg", LengthMm = 5600, WidthMm = 2400, HeightMm = 2600, WeightKg = 1450, AirflowLabel = "30,000 CMH" }
        };

        public static string GetAhuLibraryFolder()
        {
            string[] roots = new string[]
            {
                @"C:\Users\User\.gemini\antigravity\worktrees\00.BAI 1_TOOLS\sync_github_data\Thư Viện\DHKK\Thiết bị\AHU",
                @"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\Thư Viện\DHKK\Thiết bị\AHU",
                @"G:\Other computers\My Laptop\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\Thư Viện\DHKK\Thiết bị\AHU"
            };
            for (int i = 0; i < roots.Length; i++)
            {
                string parent = Path.GetDirectoryName(roots[i]);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                {
                    if (!Directory.Exists(roots[i])) Directory.CreateDirectory(roots[i]);
                    return roots[i];
                }
            }
            if (!Directory.Exists(roots[0])) Directory.CreateDirectory(roots[0]);
            return roots[0];
        }

        public static int GenerateAllStandardAhuLibraryDwgs(bool overwrite = true)
        {
            string folder = GetAhuLibraryFolder();
            int count = 0;
            for (int i = 0; i < StandardModels.Length; i++)
            {
                AhuSpecModel m = StandardModels[i];
                string fullPath = Path.Combine(folder, m.FileName);
                if (!overwrite && File.Exists(fullPath))
                {
                    count++;
                    continue;
                }
                string err;
                if (CreateSingleAhuDwgFile(fullPath, m, out err))
                    count++;
            }
            return count;
        }

        private static void EnsureLayer(Database db, Transaction tr, string name, short aciColor, string linetype = null)
        {
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (!lt.Has(name))
            {
                lt.UpgradeOpen();
                LayerTableRecord ltr = new LayerTableRecord();
                ltr.Name = name;
                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, aciColor);
                if (!string.IsNullOrEmpty(linetype))
                {
                    LinetypeTable ltt = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
                    if (ltt.Has(linetype)) ltr.LinetypeObjectId = ltt[linetype];
                }
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
        }

        private static Polyline CreateRect(double x0, double y0, double x1, double y1, string layer, short aci = 256)
        {
            Polyline pl = new Polyline(4);
            pl.AddVertexAt(0, new Point2d(x0, y0), 0, 0, 0);
            pl.AddVertexAt(1, new Point2d(x1, y0), 0, 0, 0);
            pl.AddVertexAt(2, new Point2d(x1, y1), 0, 0, 0);
            pl.AddVertexAt(3, new Point2d(x0, y1), 0, 0, 0);
            pl.Closed = true;
            pl.Layer = layer;
            pl.Color = aci == 256 ? Color.FromColorIndex(ColorMethod.ByLayer, 256) : Color.FromColorIndex(ColorMethod.ByAci, aci);
            return pl;
        }

        private static void AddLine(BlockTableRecord btr, Transaction tr, double x0, double y0, double x1, double y1, string layer, short aci = 256)
        {
            Line l = new Line(new Point3d(x0, y0, 0), new Point3d(x1, y1, 0));
            l.Layer = layer;
            l.Color = aci == 256 ? Color.FromColorIndex(ColorMethod.ByLayer, 256) : Color.FromColorIndex(ColorMethod.ByAci, aci);
            btr.AppendEntity(l);
            tr.AddNewlyCreatedDBObject(l, true);
        }

        private static bool CreateSingleAhuDwgFile(string fullPath, AhuSpecModel m, out string errorMsg)
        {
            errorMsg = "";
            try
            {
                string dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                using (Database sideDb = new Database(true, true))
                {
                    sideDb.Insunits = UnitsValue.Millimeters;
                    using (Transaction tr = sideDb.TransactionManager.StartTransaction())
                    {
                        EnsureLayer(sideDb, tr, LayerHvacAhu, 5); // Blue
                        EnsureLayer(sideDb, tr, LayerHvacAhuDetail, 7); // White/Silver
                        EnsureLayer(sideDb, tr, LayerHvacAhuClearance, 8); // Gray
                        EnsureLayer(sideDb, tr, LayerHvacAhuText, 4); // Cyan

                        BlockTable bt = (BlockTable)tr.GetObject(sideDb.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                        double L = m.LengthMm;
                        double W = m.WidthMm;
                        double hL = L * 0.5;
                        double hW = W * 0.5;
                        double frame = 60.0;

                        // 1. Khung bao ngoài AHU & viền khung nhôm trong 60mm
                        Polyline outerBox = CreateRect(-hL, -hW, hL, hW, LayerHvacAhu);
                        outerBox.ConstantWidth = 12.0;
                        ms.AppendEntity(outerBox);
                        tr.AddNewlyCreatedDBObject(outerBox, true);

                        Polyline innerBox = CreateRect(-hL + frame, -hW + frame, hL - frame, hW - frame, LayerHvacAhuDetail);
                        ms.AppendEntity(innerBox);
                        tr.AddNewlyCreatedDBObject(innerBox, true);

                        // 2. Phân chia 5 khoang chuẩn Modular (Trộn 14% | Lọc 14% | Coil CHW 22% | Quạt 24% | Cấp gió 26%)
                        double[] splits = new double[] { -hL + L * 0.14, -hL + L * 0.28, -hL + L * 0.50, -hL + L * 0.74 };
                        for (int s = 0; s < splits.Length; s++)
                        {
                            AddLine(ms, tr, splits[s], -hW, splits[s], hW, LayerHvacAhu);
                        }

                        // 3. Khoang tầng trên (Upper Module — nét đứt trên khoang Lọc + Coil)
                        Polyline upperTier = CreateRect(splits[0], -hW + frame * 0.5, splits[2], hW - frame * 0.5, LayerHvacAhuClearance, 3);
                        ms.AppendEntity(upperTier);
                        tr.AddNewlyCreatedDBObject(upperTier, true);

                        // 4. Ký hiệu Phin lọc chữ V (khoang 2: splits[0]..splits[1])
                        double fx0 = splits[0] + 40, fx1 = splits[1] - 40;
                        int vCount = 4;
                        double vStep = (W - 2 * frame) / vCount;
                        for (int v = 0; v < vCount; v++)
                        {
                            double yA = -hW + frame + v * vStep;
                            double yM = yA + vStep * 0.5;
                            double yB = yA + vStep;
                            AddLine(ms, tr, fx0, yA, fx1, yM, LayerHvacAhuDetail, 30);
                            AddLine(ms, tr, fx1, yM, fx0, yB, LayerHvacAhuDetail, 30);
                        }

                        // 5. Ký hiệu Dàn lạnh CHW Coil (khoang 3: splits[1]..splits[2]) + 2 đầu ống cấp/hồi nước lạnh bên hông -Y
                        double cxMid = (splits[1] + splits[2]) * 0.5;
                        Polyline coilBox = CreateRect(cxMid - 120, -hW + frame + 40, cxMid + 120, hW - frame - 40, LayerHvacAhuDetail, 4);
                        ms.AppendEntity(coilBox);
                        tr.AddNewlyCreatedDBObject(coilBox, true);
                        AddLine(ms, tr, cxMid - 120, -hW + frame + 40, cxMid + 120, hW - frame - 40, LayerHvacAhuDetail, 4);
                        AddLine(ms, tr, cxMid + 120, -hW + frame + 40, cxMid - 120, hW - frame - 40, LayerHvacAhuDetail, 4);
                        // Ống CHW Supply/Return & Condensate Drain nhô ra phía -Y (mặt vận hành)
                        AddLine(ms, tr, cxMid - 70, -hW, cxMid - 70, -hW - 180, LayerHvacAhuDetail, 4);
                        AddLine(ms, tr, cxMid + 70, -hW, cxMid + 70, -hW - 180, LayerHvacAhuDetail, 5);
                        AddLine(ms, tr, cxMid, -hW, cxMid, -hW - 140, LayerHvacAhuDetail, 3);

                        // 6. Ký hiệu Quạt ly tâm (khoang 4: splits[2]..splits[3])
                        double fanCx = (splits[2] + splits[3]) * 0.5;
                        double fanR = Math.Min((splits[3] - splits[2]) * 0.36, hW * 0.55);
                        Circle fanCircle = new Circle(new Point3d(fanCx, 0, 0), Vector3d.ZAxis, fanR);
                        fanCircle.Layer = LayerHvacAhuDetail;
                        fanCircle.Color = Color.FromColorIndex(ColorMethod.ByAci, 7);
                        ms.AppendEntity(fanCircle);
                        tr.AddNewlyCreatedDBObject(fanCircle, true);
                        AddLine(ms, tr, fanCx - fanR, 0, fanCx + fanR, 0, LayerHvacAhuDetail, 7);
                        AddLine(ms, tr, fanCx, -fanR, fanCx, fanR, LayerHvacAhuDetail, 7);

                        // 7. Mũi tên hướng gió cấp (+X) tại khoang 5
                        double ax0 = splits[3] + 100, ax1 = hL - 120;
                        AddLine(ms, tr, ax0, 0, ax1, 0, LayerHvacAhuText, 4);
                        AddLine(ms, tr, ax1, 0, ax1 - 120, 80, LayerHvacAhuText, 4);
                        AddLine(ms, tr, ax1, 0, ax1 - 120, -80, LayerHvacAhuText, 4);

                        // 8. Cổ mặt bích ống gió Cấp (+X) & Gió Hồi (-X)
                        double ductW = W * 0.48;
                        Polyline supplyFlange = CreateRect(hL, -ductW * 0.5, hL + 130, ductW * 0.5, LayerHvacAhuDetail, 4);
                        ms.AppendEntity(supplyFlange);
                        tr.AddNewlyCreatedDBObject(supplyFlange, true);
                        Polyline returnFlange = CreateRect(-hL - 130, -ductW * 0.5, -hL, ductW * 0.5, LayerHvacAhuDetail, 3);
                        ms.AppendEntity(returnFlange);
                        tr.AddNewlyCreatedDBObject(returnFlange, true);

                        // 9. Tủ điện điều khiển gắn hông (+X, -Y)
                        Polyline ctrlBox = CreateRect(hL - 360, -hW - 95, hL - 80, -hW, LayerHvacAhuDetail, 1);
                        ms.AppendEntity(ctrlBox);
                        tr.AddNewlyCreatedDBObject(ctrlBox, true);

                        // 10. Vùng mở cửa bảo trì phía trước (-Y, 800mm nét đứt)
                        Polyline maintZone = CreateRect(-hL, -hW - 800, hL, -hW, LayerHvacAhuClearance, 8);
                        ms.AppendEntity(maintZone);
                        tr.AddNewlyCreatedDBObject(maintZone, true);

                        // 11. Nhãn kỹ thuật MText (an toàn 100% trên Side Database)
                        MText mtTag = new MText();
                        mtTag.SetDatabaseDefaults(sideDb);
                        mtTag.Location = new Point3d(0, 120, 0);
                        mtTag.TextHeight = 160;
                        mtTag.Layer = LayerHvacAhuText;
                        mtTag.Attachment = AttachmentPoint.MiddleCenter;
                        mtTag.Contents = m.Code;
                        ms.AppendEntity(mtTag);
                        tr.AddNewlyCreatedDBObject(mtTag, true);

                        MText mtSize = new MText();
                        mtSize.SetDatabaseDefaults(sideDb);
                        mtSize.Location = new Point3d(0, -120, 0);
                        mtSize.TextHeight = 110;
                        mtSize.Layer = LayerHvacAhuText;
                        mtSize.Attachment = AttachmentPoint.MiddleCenter;
                        mtSize.Contents = string.Format(CultureInfo.InvariantCulture, "{0:0}x{1:0}x{2:0}mm ({3:0}kg)", L, W, m.HeightMm, m.WeightKg);
                        ms.AppendEntity(mtSize);
                        tr.AddNewlyCreatedDBObject(mtSize, true);

                        tr.Commit();
                    }

                    sideDb.SaveAs(fullPath, DwgVersion.Current);
                }
                return File.Exists(fullPath);
            }
            catch (Exception ex)
            {
                errorMsg = ex.Message;
                return false;
            }
        }

        public static void StampAhuXData(Database db, Transaction tr, Entity ent, AhuSpecModel m, double elevMm, bool twoTier = true)
        {
            if (db == null || tr == null || ent == null || m == null) return;
            try
            {
                RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
                if (!rat.Has(RegAppAhuData))
                {
                    rat.UpgradeOpen();
                    RegAppTableRecord ratr = new RegAppTableRecord { Name = RegAppAhuData };
                    rat.Add(ratr);
                    tr.AddNewlyCreatedDBObject(ratr, true);
                }
                string payload = string.Format(CultureInfo.InvariantCulture,
                    "AHU|{0}|{1:0.###}|{2:0.###}|{3:0.###}|{4:0.###}|{5:0.###}|{6}",
                    m.Code ?? "AHU",
                    m.LengthMm,
                    m.WidthMm,
                    m.HeightMm,
                    m.WeightKg,
                    elevMm,
                    twoTier ? "1" : "0");
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppAhuData),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    ent.XData = rb;
                }
            }
            catch { }
        }

        public static bool TryReadAhuXData(Entity ent, out double lengthMm, out double widthMm, out double heightMm, out double weightKg, out double elevMm, out bool twoTier)
        {
            lengthMm = 4200; widthMm = 2300; heightMm = 2300; weightKg = 1000; elevMm = 0; twoTier = true;
            if (ent == null) return false;
            try
            {
                ResultBuffer rb = ent.GetXDataForApplication(RegAppAhuData);
                if (rb == null) return false;
                using (rb)
                {
                    foreach (TypedValue tv in rb.AsArray())
                    {
                        if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                        {
                            string s = tv.Value.ToString();
                            if (s.StartsWith("AHU|"))
                            {
                                string[] parts = s.Split('|');
                                if (parts.Length >= 7)
                                {
                                    double.TryParse(parts[2], NumberStyles.Any, CultureInfo.InvariantCulture, out lengthMm);
                                    double.TryParse(parts[3], NumberStyles.Any, CultureInfo.InvariantCulture, out widthMm);
                                    double.TryParse(parts[4], NumberStyles.Any, CultureInfo.InvariantCulture, out heightMm);
                                    double.TryParse(parts[5], NumberStyles.Any, CultureInfo.InvariantCulture, out weightKg);
                                    double.TryParse(parts[6], NumberStyles.Any, CultureInfo.InvariantCulture, out elevMm);
                                    if (parts.Length >= 8) twoTier = parts[7] != "0";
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

        public static bool TryParseDimensionsFromBlockName(string blockName, out double lengthMm, out double widthMm, out double heightMm)
        {
            lengthMm = 4200; widthMm = 2300; heightMm = 2300;
            if (string.IsNullOrEmpty(blockName)) return false;
            Match m = Regex.Match(blockName, @"(\d{3,4})[xX](\d{3,4})[xX](\d{3,4})");
            if (m.Success)
            {
                double l, w, h;
                if (double.TryParse(m.Groups[1].Value, out l) &&
                    double.TryParse(m.Groups[2].Value, out w) &&
                    double.TryParse(m.Groups[3].Value, out h))
                {
                    lengthMm = l; widthMm = w; heightMm = h;
                    return true;
                }
            }
            return false;
        }

        public static ObjectId InsertAhuInteractive(Document doc)
        {
            if (doc == null) return ObjectId.Null;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            GenerateAllStandardAhuLibraryDwgs(false);

            PromptKeywordOptions pko = new PromptKeywordOptions(
                "\n[NTT AHU LOD 500] Chọn model AHU [1-3900x2600x1500/2-4100x2300x2000/3-4200x2300x2300/4-2800x1200x1600/5-5600x2400x2600/Custom] <3-4200x2300x2300>: ");
            pko.Keywords.Add("1-3900x2600x1500");
            pko.Keywords.Add("2-4100x2300x2000");
            pko.Keywords.Add("3-4200x2300x2300");
            pko.Keywords.Add("4-2800x1200x1600");
            pko.Keywords.Add("5-5600x2400x2600");
            pko.Keywords.Add("Custom");
            pko.Keywords.Default = "3-4200x2300x2300";
            pko.AllowNone = true;

            PromptResult pr = ed.GetKeywords(pko);
            if (pr.Status == PromptStatus.Cancel) return ObjectId.Null;

            AhuSpecModel chosen = StandardModels[2]; // default 4200x2300x2300
            string kw = pr.StringResult ?? "3-4200x2300x2300";
            bool isCustom = false;
            if (kw.StartsWith("1")) chosen = StandardModels[0];
            else if (kw.StartsWith("2")) chosen = StandardModels[1];
            else if (kw.StartsWith("3")) chosen = StandardModels[2];
            else if (kw.StartsWith("4")) chosen = StandardModels[3];
            else if (kw.StartsWith("5")) chosen = StandardModels[4];
            else if (kw.Equals("Custom", StringComparison.OrdinalIgnoreCase))
            {
                isCustom = true;
                PromptDoubleOptions pdoL = new PromptDoubleOptions("\n[NTT AHU] Nhập chiều dài L (mm) <4200>: ") { DefaultValue = 4200, UseDefaultValue = true, AllowNegative = false, AllowZero = false };
                PromptDoubleResult rL = ed.GetDouble(pdoL); if (rL.Status != PromptStatus.OK) return ObjectId.Null;
                PromptDoubleOptions pdoW = new PromptDoubleOptions("\n[NTT AHU] Nhập chiều rộng W (mm) <2300>: ") { DefaultValue = 2300, UseDefaultValue = true, AllowNegative = false, AllowZero = false };
                PromptDoubleResult rW = ed.GetDouble(pdoW); if (rW.Status != PromptStatus.OK) return ObjectId.Null;
                PromptDoubleOptions pdoH = new PromptDoubleOptions("\n[NTT AHU] Nhập chiều cao H (mm) <2300>: ") { DefaultValue = 2300, UseDefaultValue = true, AllowNegative = false, AllowZero = false };
                PromptDoubleResult rH = ed.GetDouble(pdoH); if (rH.Status != PromptStatus.OK) return ObjectId.Null;

                chosen = new AhuSpecModel
                {
                    Code = string.Format("AHU-{0:0}x{1:0}x{2:0}", rL.Value, rW.Value, rH.Value),
                    FileName = string.Format("NTT-AHU-{0:0}x{1:0}x{2:0}-CUSTOM.dwg", rL.Value, rW.Value, rH.Value),
                    LengthMm = rL.Value,
                    WidthMm = rW.Value,
                    HeightMm = rH.Value,
                    WeightKg = Math.Round((rL.Value * rW.Value * rH.Value) / 22000000.0) * 100.0
                };
            }

            PromptDoubleOptions pdoEl = new PromptDoubleOptions("\n[NTT AHU] Nhập cao độ sàn chân đế EL (mm) <0>: ") { DefaultValue = 0.0, UseDefaultValue = true };
            PromptDoubleResult rEl = ed.GetDouble(pdoEl);
            if (rEl.Status == PromptStatus.Cancel) return ObjectId.Null;
            double elevMm = rEl.Status == PromptStatus.OK ? rEl.Value : 0.0;

            PromptPointOptions ppo = new PromptPointOptions("\n[NTT AHU] Chọn điểm đặt tâm AHU trên mặt bằng: ");
            PromptPointResult ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) return ObjectId.Null;
            Point3d insertWcs = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);

            PromptAngleOptions pao = new PromptAngleOptions("\n[NTT AHU] Chọn góc xoay (độ) <0>: ");
            pao.BasePoint = ppr.Value;
            pao.UseBasePoint = true;
            pao.DefaultValue = 0.0;
            pao.UseDefaultValue = true;
            PromptDoubleResult par = ed.GetAngle(pao);
            if (par.Status == PromptStatus.Cancel) return ObjectId.Null;
            double rotRad = par.Status == PromptStatus.OK ? par.Value : 0.0;

            string folder = GetAhuLibraryFolder();
            string dwgPath = Path.Combine(folder, chosen.FileName);
            string genErr = "";
            if (isCustom || !File.Exists(dwgPath))
            {
                CreateSingleAhuDwgFile(dwgPath, chosen, out genErr);
            }

            if (!File.Exists(dwgPath))
            {
                ed.WriteMessage(string.Format("\n[NTT AHU LỖI] Không tạo/tìm thấy file DWG tại: {0} ({1})\n", dwgPath, genErr));
                return ObjectId.Null;
            }

            string blockName = Path.GetFileNameWithoutExtension(chosen.FileName);
            try
            {
            using (DocumentLock docLock = doc.LockDocument())
            {
                ObjectId btrId = ObjectId.Null;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    if (bt.Has(blockName)) btrId = bt[blockName];
                    tr.Commit();
                }

                if (btrId.IsNull)
                {
                    using (Database srcDb = new Database(false, true))
                    {
                        srcDb.ReadDwgFile(dwgPath, FileOpenMode.OpenForReadAndAllShare, true, "");
                        btrId = db.Insert(blockName, srcDb, true);
                    }
                }

                if (btrId.IsNull) return ObjectId.Null;

                ObjectId createdId = ObjectId.Null;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    EnsureLayer(db, tr, LayerHvacAhu, 5);
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    BlockReference br = new BlockReference(new Point3d(insertWcs.X, insertWcs.Y, 0.0), btrId);
                    br.Layer = LayerHvacAhu;
                    br.Rotation = rotRad;
                    br.ScaleFactors = new Scale3d(1.0, 1.0, 1.0);
                    ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);
                    createdId = br.ObjectId;

                    // Khởi tạo AttributeReferences từ BlockTableRecord
                    BlockTableRecord defBtr = (BlockTableRecord)tr.GetObject(btrId, OpenMode.ForRead);
                    foreach (ObjectId id in defBtr)
                    {
                        AttributeDefinition attDef = tr.GetObject(id, OpenMode.ForRead) as AttributeDefinition;
                        if (attDef != null && !attDef.Constant)
                        {
                            AttributeReference attRef = new AttributeReference();
                            attRef.SetAttributeFromBlock(attDef, br.BlockTransform);
                            br.AttributeCollection.AppendAttribute(attRef);
                            tr.AddNewlyCreatedDBObject(attRef, true);
                        }
                    }

                    StampAhuXData(db, tr, br, chosen, elevMm, true);
                    tr.Commit();
                }

                ed.WriteMessage(string.Format(
                    "\n[NTT AHU LOD 500] Đã chèn {0} ({1:0}x{2:0}x{3:0}mm, {4:0}kg, EL+{5:0}mm) — sẵn sàng đồng bộ BIM 3D LOD 500!\n",
                    blockName, chosen.LengthMm, chosen.WidthMm, chosen.HeightMm, chosen.WeightKg, elevMm));
                return createdId;
            }
            }
            catch (Exception ex)
            {
                ed.WriteMessage(string.Format("\n[NTT AHU LỖI] Không thể chèn Block AHU: {0}\n", ex.Message));
                return ObjectId.Null;
            }
        }
    }
}
