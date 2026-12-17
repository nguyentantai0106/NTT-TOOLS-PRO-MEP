using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace TaiAiAddin.Services
{
    public class SolarBlockSpec
    {
        public string Name;
        public string SubFolder;
        public string Kind; // PV, INV, RACK, CAB
        public double W;    // X (mm)
        public double D;    // Y (mm)
        public double H;    // Z (mm)
        public double TiltDeg;
        public string Label;
    }

    /// <summary>
    /// Thư viện 28 Block Hệ Solar Hybrid 2D + 3D LOD 450 (NTT-3D-SOLAR-*.dwg)
    /// Lưu tại: Thư Viện\Điện\Solar\{01_TamPin_PV, 02_Inverter, 03_KhungGiaDo_PhuKien, 04_TuDien_LuuTru}
    /// Layer tách biệt: MEP_ELEC_SOLAR_2D (mặt bằng chuẩn) + MEP_ELEC_SOLAR_3D (Solid3d LOD 450 thật).
    /// </summary>
    public static class SolarBlockLibraryService
    {
        public const string Layer2D = "MEP_ELEC_SOLAR_2D";
        public const string Layer3D = "MEP_ELEC_SOLAR_3D";

        public static string GetSolarLibraryRoot()
        {
            List<string> roots = new List<string>();
            try
            {
                string asmLoc = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(asmLoc))
                {
                    DirectoryInfo di = new DirectoryInfo(Path.GetDirectoryName(asmLoc));
                    for (int i = 0; i < 6 && di != null; i++)
                    {
                        roots.Add(Path.Combine(di.FullName, "Thư Viện"));
                        di = di.Parent;
                    }
                }
            }
            catch { }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            roots.Add(Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thư Viện"));
            roots.Add(@"C:\Users\User\.gemini\antigravity\worktrees\00.BAI 1_TOOLS\sync_github_data\Thư Viện");

            foreach (string r in roots)
            {
                if (Directory.Exists(r))
                    return Path.Combine(r, @"Điện\Solar");
            }

            string fallback = Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thư Viện\Điện\Solar");
            return fallback;
        }

        public static List<SolarBlockSpec> GetCatalog()
        {
            List<SolarBlockSpec> list = new List<SolarBlockSpec>();

            // 1. TẤM PIN PV MODULE (12 Block: 450W / 550W / 585W / 660W × 0° / 10° / 15°)
            double[][] pvSpecs = new double[][]
            {
                new double[] { 450, 1134, 1762, 30 },
                new double[] { 550, 1134, 2278, 35 },
                new double[] { 585, 1134, 2278, 30 },
                new double[] { 660, 1303, 2384, 35 }
            };
            double[] tilts = new double[] { 0.0, 10.0, 15.0 };
            foreach (double[] pv in pvSpecs)
            {
                foreach (double tilt in tilts)
                {
                    list.Add(new SolarBlockSpec
                    {
                        Name = string.Format("NTT-3D-SOLAR-PV-{0:0}W-{1:0}DEG", pv[0], tilt),
                        SubFolder = "01_TamPin_PV",
                        Kind = "PV",
                        W = pv[1],
                        D = pv[2],
                        H = pv[3],
                        TiltDeg = tilt,
                        Label = string.Format("PV {0:0}W ({1:0}°)", pv[0], tilt)
                    });
                }
            }

            // 2. INVERTER HÒA LƯỚI & HYBRID (5 Block)
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-INV-5KW-1P", SubFolder = "02_Inverter", Kind = "INV", W = 420, D = 155, H = 370, Label = "INV 5kW 1P" });
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-INV-10KW-HYBRID", SubFolder = "02_Inverter", Kind = "INV", W = 520, D = 205, H = 470, Label = "INV 10kW HYBRID" });
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-INV-20KW-3P", SubFolder = "02_Inverter", Kind = "INV", W = 580, D = 220, H = 490, Label = "INV 20kW 3P" });
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-INV-50KW-3P", SubFolder = "02_Inverter", Kind = "INV", W = 720, D = 275, H = 620, Label = "INV 50kW 3P" });
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-INV-110KW-3P", SubFolder = "02_Inverter", Kind = "INV", W = 1035, D = 365, H = 700, Label = "INV 110kW 3P" });

            // 3. HỆ KHUNG GIÁ ĐỠ & PHỤ KIỆN LẮP MÁI (6 Block)
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-RAIL-40x40-L2200", SubFolder = "03_KhungGiaDo_PhuKien", Kind = "RACK_RAIL", W = 2200, D = 40, H = 40, Label = "RAIL 40x40" });
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-CLAMP-MID", SubFolder = "03_KhungGiaDo_PhuKien", Kind = "RACK_MID", W = 50, D = 40, H = 38, Label = "MID-CLAMP" });
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-CLAMP-END", SubFolder = "03_KhungGiaDo_PhuKien", Kind = "RACK_END", W = 50, D = 40, H = 38, Label = "END-CLAMP" });
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-LFOOT", SubFolder = "03_KhungGiaDo_PhuKien", Kind = "RACK_LFOOT", W = 80, D = 45, H = 85, Label = "L-FOOT" });
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-KLIPLOK", SubFolder = "03_KhungGiaDo_PhuKien", Kind = "RACK_KLIP", W = 70, D = 60, H = 65, Label = "KLIPLOK" });
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-BALLAST-15DEG", SubFolder = "03_KhungGiaDo_PhuKien", Kind = "RACK_BALLAST", W = 1150, D = 1900, H = 560, TiltDeg = 15.0, Label = "BALLAST 15°" });

            // 4. TỦ ĐIỆN SOLAR, PIN LƯU TRỮ BESS & CẦU DAO DC (5 Block)
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-COMBINER-DC-8IN", SubFolder = "04_TuDien_LuuTru", Kind = "CAB_COMB", W = 400, D = 200, H = 500, Label = "DC COMBINER 8-IN" });
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-CABINET-AC-100KW", SubFolder = "04_TuDien_LuuTru", Kind = "CAB_AC", W = 800, D = 350, H = 1200, Label = "AC SOLAR 100kW" });
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-BESS-WALL-10KWH", SubFolder = "04_TuDien_LuuTru", Kind = "CAB_BESS_W", W = 520, D = 185, H = 680, Label = "BESS 10kWh" });
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-BESS-RACK-50KWH", SubFolder = "04_TuDien_LuuTru", Kind = "CAB_BESS_R", W = 600, D = 600, H = 1800, Label = "BESS RACK 50kWh" });
            list.Add(new SolarBlockSpec { Name = "NTT-3D-SOLAR-ISOLATOR-DC-1000V", SubFolder = "04_TuDien_LuuTru", Kind = "CAB_ISO", W = 100, D = 95, H = 165, Label = "DC ISOLATOR" });

            return list;
        }

        public static void ExecuteGenerateSolarLibrary()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            PromptKeywordOptions pko = new PromptKeywordOptions(
                "\n[NTT TAOKHOSOLAR] Tạo bộ 28 Block Hệ Solar Hybrid 2D+3D LOD 450 [M-Chỉ tạo file thiếu/G-Ghi đè toàn bộ 28 file] <G>: ");
            pko.Keywords.Add("M", "M", "M-Chỉ tạo file thiếu");
            pko.Keywords.Add("G", "G", "G-Ghi đè toàn bộ");
            pko.Keywords.Default = "G";
            pko.AllowNone = true;
            PromptResult pr = ed.GetKeywords(pko);
            if (pr.Status == PromptStatus.Cancel) return;
            bool force = !(pr.Status == PromptStatus.OK && pr.StringResult.Equals("M", StringComparison.OrdinalIgnoreCase));

            Stopwatch sw = Stopwatch.StartNew();
            string root = GetSolarLibraryRoot();
            ed.WriteMessage(string.Format("\n[NTT TAOKHOSOLAR] Đang tạo bộ 28 Block Hệ Solar Hybrid 2D+3D LOD 450 tại:\n  {0}\n", root));

            int created = GenerateAllSolarBlocks(force, delegate(int done, int total, string name)
            {
                ed.WriteMessage(string.Format("\n  -> [{0}/{1}] {2}.dwg", done, total, name));
            });

            sw.Stop();
            ed.WriteMessage(string.Format(
                "\n[NTT TAOKHOSOLAR] HOÀN TẤT! Đã tạo/cập nhật {0}/{1} Block Hybrid 2D+3D LOD 450 trong {2:0.0} giây.\n" +
                "  • Mở Tìm Nhanh Block (NTTBLOCK) gõ 'SOLAR' để chèn tức thì.\n" +
                "  • Mở BIM 3D Studio để xem mô hình 3D LOD 450 đồng bộ 100%.\n",
                created, GetCatalog().Count, sw.Elapsed.TotalSeconds));
        }

        public static int GenerateAllSolarBlocks(bool forceOverwrite, Action<int, int, string> onProgress)
        {
            string root = GetSolarLibraryRoot();
            List<SolarBlockSpec> catalog = GetCatalog();
            int count = 0;
            for (int i = 0; i < catalog.Count; i++)
            {
                SolarBlockSpec spec = catalog[i];
                string dir = Path.Combine(root, spec.SubFolder);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string filePath = Path.Combine(dir, spec.Name + ".dwg");

                if (!forceOverwrite && File.Exists(filePath))
                    continue;

                CreateSingleSolarDwg(spec, filePath);
                count++;
                if (onProgress != null) onProgress(i + 1, catalog.Count, spec.Name);
            }
            return count;
        }

        private static void CreateSingleSolarDwg(SolarBlockSpec spec, string filePath)
        {
            Database prevDb = HostApplicationServices.WorkingDatabase;
            using (Database sideDb = new Database(true, true))
            {
                HostApplicationServices.WorkingDatabase = sideDb;
                try
                {
                    sideDb.Insunits = UnitsValue.Millimeters;
                    using (Transaction tr = sideDb.TransactionManager.StartTransaction())
                    {
                        EnsureLayerInSideDb(sideDb, tr, Layer2D, Color.FromRgb(0, 180, 255));
                        EnsureLayerInSideDb(sideDb, tr, Layer3D, Color.FromRgb(180, 195, 215));

                        BlockTable bt = (BlockTable)tr.GetObject(sideDb.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                        if (spec.Kind == "PV") BuildPvModule(ms, tr, spec);
                        else if (spec.Kind == "INV") BuildInverter(ms, tr, spec);
                        else if (spec.Kind.StartsWith("RACK_")) BuildRackAccessory(ms, tr, spec);
                        else BuildSolarCabinet(ms, tr, spec);

                        tr.Commit();
                    }
                    sideDb.SaveAs(filePath, DwgVersion.AC1027);
                }
                finally
                {
                    HostApplicationServices.WorkingDatabase = prevDb;
                }
            }
        }

        private static void EnsureLayerInSideDb(Database db, Transaction tr, string layerName, Color col)
        {
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (!lt.Has(layerName))
            {
                lt.UpgradeOpen();
                LayerTableRecord ltr = new LayerTableRecord();
                ltr.Name = layerName;
                ltr.Color = col;
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
        }

        private static void Append2D(BlockTableRecord ms, Transaction tr, Entity ent, Color col)
        {
            ms.AppendEntity(ent);
            tr.AddNewlyCreatedDBObject(ent, true);
            ent.Layer = Layer2D;
            if (col != null) ent.Color = col;
        }

        private static void Append3D(BlockTableRecord ms, Transaction tr, Entity ent, Color col, Matrix3d xform)
        {
            if (xform != Matrix3d.Identity) ent.TransformBy(xform);
            ms.AppendEntity(ent);
            tr.AddNewlyCreatedDBObject(ent, true);
            ent.Layer = Layer3D;
            if (col != null) ent.Color = col;
        }

        private static Solid3d MakeBox(double cx, double cy, double cz, double sx, double sy, double sz)
        {
            Solid3d s = new Solid3d();
            s.CreateBox(Math.Max(1.0, sx), Math.Max(1.0, sy), Math.Max(1.0, sz));
            s.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, cz)));
            return s;
        }

        private static Solid3d MakeCylZ(double cx, double cy, double cz, double radius, double height)
        {
            Solid3d s = new Solid3d();
            s.CreateFrustum(Math.Max(1.0, height), Math.Max(0.5, radius), Math.Max(0.5, radius), Math.Max(0.5, radius));
            s.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, cz)));
            return s;
        }

        private static Polyline MakeRect2D(double x0, double y0, double x1, double y1)
        {
            Polyline pl = new Polyline(4);
            pl.AddVertexAt(0, new Point2d(x0, y0), 0, 0, 0);
            pl.AddVertexAt(1, new Point2d(x1, y0), 0, 0, 0);
            pl.AddVertexAt(2, new Point2d(x1, y1), 0, 0, 0);
            pl.AddVertexAt(3, new Point2d(x0, y1), 0, 0, 0);
            pl.Closed = true;
            return pl;
        }

        private static void AddText2D(BlockTableRecord ms, Transaction tr, string txt, double cx, double cy, double h, Color col)
        {
            DBText t = new DBText();
            t.TextString = txt;
            t.Height = h;
            t.Position = new Point3d(cx, cy, 0);
            t.HorizontalMode = TextHorizontalMode.TextCenter;
            t.VerticalMode = TextVerticalMode.TextVerticalMid;
            t.AlignmentPoint = new Point3d(cx, cy, 0);
            Append2D(ms, tr, t, col);
        }

        private static void BuildPvModule(BlockTableRecord ms, Transaction tr, SolarBlockSpec s)
        {
            double hw = s.W * 0.5;
            double hd = s.D * 0.5;
            double rad = s.TiltDeg * Math.PI / 180.0;
            double projD = s.D * Math.Cos(rad);
            double projHd = projD * 0.5;

            Color cFrame = Color.FromRgb(208, 218, 230);
            Color cGlass = Color.FromRgb(18, 44, 92);
            Color cCell = Color.FromRgb(65, 130, 210);
            Color cBack = Color.FromRgb(235, 240, 245);
            Color cJbox = Color.FromRgb(32, 36, 44);
            Color cLabel = Color.FromRgb(255, 168, 48);

            // --- 2D PLAN VIEW (projected footprint centered at 0,0) ---
            Append2D(ms, tr, MakeRect2D(-hw, -projHd, hw, projHd), cFrame);
            Append2D(ms, tr, MakeRect2D(-hw + 22, -projHd + 22, hw - 22, projHd - 22), cCell);
            // 6x12 half-cell grid lines
            for (int ix = 1; ix < 6; ix++)
            {
                double x = -hw + 22 + (s.W - 44) * ix / 6.0;
                Append2D(ms, tr, new Line(new Point3d(x, -projHd + 22, 0), new Point3d(x, projHd - 22, 0)), cCell);
            }
            for (int iy = 1; iy < 12; iy++)
            {
                double y = -projHd + 22 + (projD - 44) * iy / 12.0;
                Append2D(ms, tr, new Line(new Point3d(-hw + 22, y, 0), new Point3d(hw - 22, y, 0)), iy == 6 ? cFrame : cCell);
            }
            AddText2D(ms, tr, s.Label, 0, 0, Math.Min(90.0, s.W * 0.08), cLabel);

            // --- 3D LOD 450 SOLID3D (Tilted around bottom edge Y=-projHd, Z=0) ---
            Matrix3d tiltM = Matrix3d.Identity;
            if (s.TiltDeg > 0.1)
            {
                // Rotate around X-axis so -Y edge is low (Z=0) and +Y edge rises to Z=D*sin(tilt)
                Matrix3d toPivot = Matrix3d.Displacement(new Vector3d(0, hd, 0));
                Matrix3d rotX = Matrix3d.Rotation(rad, Vector3d.XAxis, Point3d.Origin);
                Matrix3d backCenter = Matrix3d.Displacement(new Vector3d(0, -projHd, 0));
                tiltM = backCenter * rotX * toPivot;
            }

            double frW = 28.0;
            // 4 Aluminum Anodized Frame Rails
            Append3D(ms, tr, MakeBox(-hw + frW * 0.5, 0, s.H * 0.5, frW, s.D, s.H), cFrame, tiltM);
            Append3D(ms, tr, MakeBox(hw - frW * 0.5, 0, s.H * 0.5, frW, s.D, s.H), cFrame, tiltM);
            Append3D(ms, tr, MakeBox(0, -hd + frW * 0.5, s.H * 0.5, s.W - frW * 2, frW, s.H), cFrame, tiltM);
            Append3D(ms, tr, MakeBox(0, hd - frW * 0.5, s.H * 0.5, s.W - frW * 2, frW, s.H), cFrame, tiltM);

            // Tempered Solar Glass (top) + White Backsheet (bottom)
            Append3D(ms, tr, MakeBox(0, 0, s.H - 4.0, s.W - frW * 2 + 4, s.D - frW * 2 + 4, 6.0), cGlass, tiltM);
            Append3D(ms, tr, MakeBox(0, 0, s.H - 9.0, s.W - frW * 2 + 4, s.D - frW * 2 + 4, 4.0), cBack, tiltM);

            // Center half-cut silver busbar on glass surface
            Append3D(ms, tr, MakeBox(0, 0, s.H - 0.5, s.W - frW * 2, 14.0, 1.5), cFrame, tiltM);

            // 3 × IP68 Junction Boxes + 2 MC4 cables on underside
            double jbY = hd * 0.35;
            double[] jbXs = new double[] { -140.0, 0.0, 140.0 };
            foreach (double jx in jbXs)
                Append3D(ms, tr, MakeBox(jx, jbY, s.H - 21.0, 62.0, 48.0, 22.0), cJbox, tiltM);
            Append3D(ms, tr, MakeCylZ(-165.0, jbY - 40.0, s.H - 22.0, 8.0, 32.0), cJbox, tiltM);
            Append3D(ms, tr, MakeCylZ(165.0, jbY - 40.0, s.H - 22.0, 8.0, 32.0), cJbox, tiltM);
        }

        private static void BuildInverter(BlockTableRecord ms, Transaction tr, SolarBlockSpec s)
        {
            double hw = s.W * 0.5, hd = s.D * 0.5;
            Color cBody = Color.FromRgb(230, 236, 244);
            Color cAmber = Color.FromRgb(255, 145, 0);
            Color cFin = Color.FromRgb(155, 166, 180);
            Color cScreen = Color.FromRgb(14, 28, 44);
            Color cRed = Color.FromRgb(220, 40, 40);
            Color cDark = Color.FromRgb(38, 44, 54);

            // 2D IEC Inverter Symbol (Rectangle + diagonal + DC / AC)
            Append2D(ms, tr, MakeRect2D(-hw, -hd, hw, hd), cAmber);
            Append2D(ms, tr, new Line(new Point3d(-hw, -hd, 0), new Point3d(hw, hd, 0)), cAmber);
            AddText2D(ms, tr, s.Label, 0, -hd - 60, 48, cAmber);

            // 3D LOD 450 Inverter
            double finD = Math.Min(45.0, s.D * 0.22);
            double bodyD = s.D - finD;
            // Main chassis
            Append3D(ms, tr, MakeBox(0, finD * 0.5, s.H * 0.5, s.W, bodyD, s.H), cBody, Matrix3d.Identity);
            // Orange brand header stripe on front (-Y or +Y; front = -Y)
            Append3D(ms, tr, MakeBox(0, -hd + finD - 2.0, s.H * 0.84, s.W + 2, 8.0, s.H * 0.14), cAmber, Matrix3d.Identity);
            // OLED screen on front
            Append3D(ms, tr, MakeBox(0, -hd + finD - 3.0, s.H * 0.56, s.W * 0.34, 6.0, s.H * 0.18), cScreen, Matrix3d.Identity);
            // Red DC switch rotary knob
            Append3D(ms, tr, MakeBox(-hw * 0.62, -hd + finD - 14.0, s.H * 0.22, 48.0, 24.0, 48.0), cRed, Matrix3d.Identity);
            // Rear heatsink fins (+Y side)
            int nFins = Math.Max(6, (int)(s.W / 55.0));
            for (int i = 0; i < nFins; i++)
            {
                double fx = -hw + 22.0 + (s.W - 44.0) * i / Math.Max(1, nFins - 1);
                Append3D(ms, tr, MakeBox(fx, hd - finD * 0.5, s.H * 0.5, 10.0, finD, s.H * 0.92), cFin, Matrix3d.Identity);
            }
            // Bottom MC4 connectors + AC gland
            int nMc4 = Math.Max(4, (int)(s.W / 95.0));
            for (int m = 0; m < nMc4; m++)
            {
                double mx = -hw * 0.65 + (s.W * 0.65) * m / Math.Max(1, nMc4 - 1);
                Append3D(ms, tr, MakeCylZ(mx, 0, -18.0, 10.0, 36.0), cDark, Matrix3d.Identity);
            }
            Append3D(ms, tr, MakeCylZ(hw * 0.65, 0, -22.0, 20.0, 44.0), cFin, Matrix3d.Identity);
        }

        private static void BuildRackAccessory(BlockTableRecord ms, Transaction tr, SolarBlockSpec s)
        {
            double hw = s.W * 0.5, hd = s.D * 0.5;
            Color cAlu = Color.FromRgb(205, 215, 228);
            Color cSlot = Color.FromRgb(90, 102, 118);
            Color cEpdm = Color.FromRgb(35, 40, 48);
            Color cConc = Color.FromRgb(152, 160, 170);

            Append2D(ms, tr, MakeRect2D(-hw, -hd, hw, hd), cAlu);
            AddText2D(ms, tr, s.Label, 0, 0, Math.Max(12.0, Math.Min(55.0, s.D * 0.35)), cAlu);

            if (s.Kind == "RACK_RAIL")
            {
                Append3D(ms, tr, MakeBox(0, 0, 20, s.W, 40, 40), cAlu, Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(0, 0, 38, s.W + 1, 14, 8), cSlot, Matrix3d.Identity);
            }
            else if (s.Kind == "RACK_MID" || s.Kind == "RACK_END")
            {
                Append3D(ms, tr, MakeBox(0, 0, 14, s.W, s.D, 28), cAlu, Matrix3d.Identity);
                Append3D(ms, tr, MakeCylZ(0, 0, 34, 6.0, 24.0), cSlot, Matrix3d.Identity);
            }
            else if (s.Kind == "RACK_LFOOT")
            {
                Append3D(ms, tr, MakeBox(0, 0, 3, s.W, s.D, 6), cEpdm, Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(0, 0, 10, s.W, s.D, 8), cAlu, Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(-hw + 6, 0, 48, 10, s.D, 76), cAlu, Matrix3d.Identity);
            }
            else if (s.Kind == "RACK_KLIP")
            {
                Append3D(ms, tr, MakeBox(0, 0, 32, s.W, s.D, 64), cAlu, Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(0, 0, 66, s.W + 10, 20, 8), cSlot, Matrix3d.Identity);
            }
            else if (s.Kind == "RACK_BALLAST")
            {
                // 2 Concrete ballast blocks + front/rear legs
                Append3D(ms, tr, MakeBox(-hw * 0.72, 0, 50, 220, s.D * 0.85, 100), cConc, Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(hw * 0.72, 0, 50, 220, s.D * 0.85, 100), cConc, Matrix3d.Identity);
                // Rear tall legs (+Y) & Front short legs (-Y)
                double[] xs = new double[] { -hw * 0.72, hw * 0.72 };
                foreach (double lx in xs)
                {
                    Append3D(ms, tr, MakeBox(lx, hd * 0.72, 330, 45, 45, 460), cAlu, Matrix3d.Identity);
                    Append3D(ms, tr, MakeBox(lx, -hd * 0.72, 150, 45, 45, 100), cAlu, Matrix3d.Identity);
                }
            }
        }

        private static void BuildSolarCabinet(BlockTableRecord ms, Transaction tr, SolarBlockSpec s)
        {
            double hw = s.W * 0.5, hd = s.D * 0.5;
            Color cSteel = Color.FromRgb(198, 206, 218);
            Color cRack = Color.FromRgb(42, 50, 64);
            Color cGreen = Color.FromRgb(0, 220, 120);
            Color cYellow = Color.FromRgb(255, 214, 0);
            Color cRed = Color.FromRgb(225, 42, 42);
            Color cBlue = Color.FromRgb(0, 180, 255);
            Color cDark = Color.FromRgb(32, 38, 48);

            Append2D(ms, tr, MakeRect2D(-hw, -hd, hw, hd), cSteel);
            AddText2D(ms, tr, s.Label, 0, -hd - 55, Math.Max(24.0, Math.Min(55.0, s.W * 0.09)), cBlue);

            if (s.Kind == "CAB_COMB")
            {
                Append3D(ms, tr, MakeBox(0, 0, s.H * 0.5, s.W, s.D, s.H), cSteel, Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(0, -hd - 2, s.H * 0.62, 110, 4, 100), cYellow, Matrix3d.Identity);
                for (int i = 0; i < 8; i++)
                {
                    double gx = -hw * 0.75 + (s.W * 0.75 * 2.0) * i / 7.0;
                    Append3D(ms, tr, MakeCylZ(gx, 0, -15, 8, 30), cDark, Matrix3d.Identity);
                }
            }
            else if (s.Kind == "CAB_AC")
            {
                Append3D(ms, tr, MakeBox(0, 0, 50, s.W, s.D, 100), cDark, Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(0, 0, 100 + (s.H - 100) * 0.5, s.W, s.D, s.H - 100), cSteel, Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(-120, -hd - 6, s.H - 160, 36, 12, 36), cRed, Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(0, -hd - 6, s.H - 160, 36, 12, 36), cYellow, Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(120, -hd - 6, s.H - 160, 36, 12, 36), cBlue, Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(hw - 70, -hd - 12, s.H * 0.5, 22, 24, 120), cDark, Matrix3d.Identity);
            }
            else if (s.Kind == "CAB_BESS_W")
            {
                Append3D(ms, tr, MakeBox(0, 0, s.H * 0.5, s.W, s.D, s.H), Color.FromRgb(235, 240, 246), Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(0, -hd - 3, s.H * 0.75, s.W * 0.65, 6, 22), cGreen, Matrix3d.Identity);
            }
            else if (s.Kind == "CAB_BESS_R")
            {
                Append3D(ms, tr, MakeBox(0, 0, s.H * 0.5, s.W, s.D, s.H), cRack, Matrix3d.Identity);
                for (int u = 0; u < 5; u++)
                {
                    double uz = 220 + u * 280;
                    Append3D(ms, tr, MakeBox(0, -hd - 4, uz, s.W - 60, 8, 200), Color.FromRgb(58, 70, 88), Matrix3d.Identity);
                    Append3D(ms, tr, MakeBox(-hw + 90, -hd - 9, uz, 120, 6, 16), cGreen, Matrix3d.Identity);
                }
            }
            else // CAB_ISO
            {
                Append3D(ms, tr, MakeBox(0, 0, s.H * 0.5, s.W, s.D, s.H), cSteel, Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(0, -hd - 5, s.H * 0.5, 58, 10, 58), cYellow, Matrix3d.Identity);
                Append3D(ms, tr, MakeBox(0, -hd - 18, s.H * 0.5, 18, 22, 46), cRed, Matrix3d.Identity);
            }
        }

        /// <summary>
        /// Dựng danh sách khối LOD 450 (đơn vị mét, Z hướng lên) cho khung xem trước 3D xoay 360° trong QuickBlockSearchDialog (NTTBLOCK).
        /// </summary>
        public static List<Lod300Part> BuildLod450PreviewPartsByBlockName(string blockName)
        {
            if (string.IsNullOrEmpty(blockName)) return null;
            string up = blockName.Trim().ToUpperInvariant();
            if (!up.StartsWith("NTT-3D-SOLAR-")) return null;

            SolarBlockSpec spec = null;
            List<SolarBlockSpec> cat = GetCatalog();
            for (int i = 0; i < cat.Count; i++)
            {
                if (string.Equals(cat[i].Name, blockName.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    spec = cat[i];
                    break;
                }
            }
            if (spec == null) return null;

            List<Lod300Part> parts = new List<Lod300Part>();
            double w = spec.W * 0.001;
            double d = spec.D * 0.001;
            double h = spec.H * 0.001;
            double hw = w * 0.5, hd = d * 0.5;

            Action<double, double, double, double, double, double, string, bool> addBox =
                delegate(double cx, double cy, double cz, double sx, double sy, double sz, string hex, bool em)
                {
                    parts.Add(new Lod300Part
                    {
                        Type = Lod300PrimType.Box,
                        LocalX = cx, LocalY = cy, LocalZ = cz,
                        SizeX = Math.Max(0.003, sx), SizeY = Math.Max(0.003, sy), SizeZ = Math.Max(0.003, sz),
                        ColorHex = hex, IsEmissive = em
                    });
                };

            Action<double, double, double, double, double, double, double, string> addCyl =
                delegate(double x1, double y1, double z1, double x2, double y2, double z2, double r, string hex)
                {
                    parts.Add(new Lod300Part
                    {
                        Type = Lod300PrimType.Cylinder,
                        LocalX = x1, LocalY = y1, LocalZ = z1,
                        EndX = x2, EndY = y2, EndZ = z2,
                        Radius = Math.Max(0.002, r), Sides = 12,
                        ColorHex = hex
                    });
                };

            if (spec.Kind == "PV")
            {
                double fw = 0.028;
                // 4 khung nhôm + kính xanh đen + backsheet + busbar giữa + 6x12 lưới cell + 3 Junction Box
                addBox(-hw + fw * 0.5, 0, h * 0.5, fw, d, h, "#D0DAE6", false);
                addBox(hw - fw * 0.5, 0, h * 0.5, fw, d, h, "#D0DAE6", false);
                addBox(0, -hd + fw * 0.5, h * 0.5, w - fw * 2, fw, h, "#D0DAE6", false);
                addBox(0, hd - fw * 0.5, h * 0.5, w - fw * 2, fw, h, "#D0DAE6", false);
                addBox(0, 0, h - 0.004, w - fw * 1.9, d - fw * 1.9, 0.006, "#122C5C", false);
                addBox(0, 0, h - 0.010, w - fw * 1.9, d - fw * 1.9, 0.004, "#EBF0F5", false);
                addBox(0, 0, h + 0.001, w - fw * 2, 0.016, 0.002, "#E2E8F0", false);
                for (int ix = 1; ix < 6; ix++)
                {
                    double gx = -hw + fw + (w - fw * 2) * ix / 6.0;
                    addBox(gx, 0, h + 0.0005, 0.006, d - fw * 2, 0.002, "#4B8CE0", false);
                }
                for (int iy = 1; iy < 12; iy++)
                {
                    if (iy == 6) continue;
                    double gy = -hd + fw + (d - fw * 2) * iy / 12.0;
                    addBox(0, gy, h + 0.0005, w - fw * 2, 0.006, 0.002, "#4B8CE0", false);
                }
                double[] jbXs = new double[] { -0.14, 0.0, 0.14 };
                foreach (double jx in jbXs) addBox(jx, hd * 0.35, h - 0.022, 0.062, 0.048, 0.022, "#20242C", false);
                addCyl(-0.165, hd * 0.35, h - 0.024, -0.165, hd * 0.35 - 0.045, h - 0.024, 0.008, "#20242C");
                addCyl(0.165, hd * 0.35, h - 0.024, 0.165, hd * 0.35 - 0.045, h - 0.024, 0.008, "#20242C");
            }
            else if (spec.Kind == "INV")
            {
                double finD = Math.Min(0.045, d * 0.22);
                double bodyD = d - finD;
                addBox(0, finD * 0.5, h * 0.5, w, bodyD, h, "#E6ECF4", false);
                addBox(0, -hd + finD - 0.002, h * 0.84, w + 0.004, 0.008, h * 0.14, "#FF9100", false);
                addBox(0, -hd + finD - 0.003, h * 0.56, w * 0.34, 0.006, h * 0.18, "#00E5FF", true);
                addBox(-hw * 0.62, -hd + finD - 0.014, h * 0.22, 0.048, 0.024, 0.048, "#DC2828", false);
                int nFins = Math.Max(6, (int)(w / 0.055));
                for (int i = 0; i < nFins; i++)
                {
                    double fx = -hw + 0.022 + (w - 0.044) * i / Math.Max(1, nFins - 1);
                    addBox(fx, hd - finD * 0.5, h * 0.5, 0.010, finD, h * 0.92, "#9BA6B4", false);
                }
                int nMc4 = Math.Max(4, (int)(w / 0.095));
                for (int m = 0; m < nMc4; m++)
                {
                    double mx = -hw * 0.65 + (w * 0.65) * m / Math.Max(1, nMc4 - 1);
                    addCyl(mx, 0, 0, mx, 0, -0.036, 0.010, "#262C36");
                }
                addCyl(hw * 0.65, 0, 0, hw * 0.65, 0, -0.044, 0.020, "#9BA6B4");
            }
            else if (spec.Kind == "RACK_RAIL")
            {
                addBox(0, 0, 0.020, w, 0.040, 0.040, "#CDD7E4", false);
                addBox(0, 0, 0.038, w + 0.002, 0.014, 0.008, "#5A6676", false);
            }
            else if (spec.Kind == "RACK_MID" || spec.Kind == "RACK_END")
            {
                addBox(0, 0, 0.014, w, d, 0.028, "#CDD7E4", false);
                addCyl(0, 0, 0.028, 0, 0, 0.048, 0.006, "#5A6676");
            }
            else if (spec.Kind == "RACK_LFOOT")
            {
                addBox(0, 0, 0.003, w, d, 0.006, "#232830", false);
                addBox(0, 0, 0.010, w, d, 0.008, "#CDD7E4", false);
                addBox(-hw + 0.006, 0, 0.048, 0.010, d, 0.076, "#CDD7E4", false);
            }
            else if (spec.Kind == "RACK_KLIP")
            {
                addBox(0, 0, 0.032, w, d, 0.064, "#CDD7E4", false);
                addBox(0, 0, 0.066, w + 0.010, 0.020, 0.008, "#5A6676", false);
            }
            else if (spec.Kind == "RACK_BALLAST")
            {
                addBox(-hw * 0.72, 0, 0.050, 0.220, d * 0.85, 0.100, "#98A0AA", false);
                addBox(hw * 0.72, 0, 0.050, 0.220, d * 0.85, 0.100, "#98A0AA", false);
                double[] xs = new double[] { -hw * 0.72, hw * 0.72 };
                foreach (double lx in xs)
                {
                    addBox(lx, hd * 0.72, 0.330, 0.045, 0.045, 0.460, "#CDD7E4", false);
                    addBox(lx, -hd * 0.72, 0.150, 0.045, 0.045, 0.100, "#CDD7E4", false);
                }
            }
            else if (spec.Kind == "CAB_COMB")
            {
                addBox(0, 0, h * 0.5, w, d, h, "#C6CEDA", false);
                addBox(0, -hd - 0.003, h * 0.62, 0.110, 0.006, 0.100, "#FFD600", false);
                for (int i = 0; i < 8; i++)
                {
                    double gx = -hw * 0.75 + (w * 1.5) * i / 7.0;
                    addCyl(gx, 0, 0, gx, 0, -0.030, 0.008, "#202630");
                }
            }
            else if (spec.Kind == "CAB_AC")
            {
                addBox(0, 0, 0.050, w, d, 0.100, "#202630", false);
                addBox(0, 0, 0.100 + (h - 0.100) * 0.5, w, d, h - 0.100, "#C6CEDA", false);
                addBox(-0.120, -hd - 0.006, h - 0.160, 0.036, 0.012, 0.036, "#E12A2A", true);
                addBox(0, -hd - 0.006, h - 0.160, 0.036, 0.012, 0.036, "#FFD600", true);
                addBox(0.120, -hd - 0.006, h - 0.160, 0.036, 0.012, 0.036, "#00B4FF", true);
                addBox(hw - 0.070, -hd - 0.012, h * 0.5, 0.022, 0.024, 0.120, "#202630", false);
            }
            else if (spec.Kind == "CAB_BESS_W")
            {
                addBox(0, 0, h * 0.5, w, d, h, "#EBF0F6", false);
                addBox(0, -hd - 0.004, h * 0.75, w * 0.65, 0.008, 0.024, "#00DC78", true);
                addBox(hw + 0.008, 0, h * 0.5, 0.016, 0.045, 0.080, "#202630", false);
            }
            else if (spec.Kind == "CAB_BESS_R")
            {
                addBox(0, 0, h * 0.5, w, d, h, "#2A3240", false);
                for (int u = 0; u < 5; u++)
                {
                    double uz = 0.220 + u * 0.280;
                    addBox(0, -hd - 0.004, uz, w - 0.060, 0.008, 0.200, "#3A4658", false);
                    addBox(-hw + 0.090, -hd - 0.009, uz, 0.120, 0.006, 0.016, "#00DC78", true);
                }
            }
            else // CAB_ISO
            {
                addBox(0, 0, h * 0.5, w, d, h, "#C6CEDA", false);
                addBox(0, -hd - 0.005, h * 0.5, 0.058, 0.010, 0.058, "#FFD600", false);
                addBox(0, -hd - 0.018, h * 0.5, 0.018, 0.022, 0.046, "#E12A2A", false);
            }

            return parts;
        }
    }
}
