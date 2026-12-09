using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace TaiAiAddin.Services
{
    public class Duct3DBlockSpec
    {
        public string BlockName { get; set; }
        public string SubFolder { get; set; }
        public string Category { get; set; }
        public string Kind { get; set; }
        public double W { get; set; }
        public double H { get; set; }
        public double L { get; set; }
        public double W2 { get; set; }
        public double H2 { get; set; }
        public double Param { get; set; }
        public string Description { get; set; }

        public string GetFullDwgPath(string root3D)
        {
            return Path.Combine(root3D, SubFolder, BlockName + ".dwg");
        }
    }

    /// <summary>
    /// Quản lý & khởi tạo kho 464 Block Hybrid 2D + 3D LOD 300 chuẩn BIM HVAC (100% tiền tố NTT-3D-...).
    /// Mỗi file .dwg chứa đồng thời:
    /// - Lớp 2D Shopdrawing trên Layer "0" (Z = 0, Color ByBlock) -> sạch đẹp khi in mặt bằng 2D.
    /// - Lớp 3D Solid3d LOD 300 trên Layer "NTT_3D_LOD300" (Z = 0..H, Color ByBlock) -> bật/tắt 1-click qua NTT3DLAYER.
    /// </summary>
    public static class Duct3DBlockLibraryService
    {
        public const string Layer3D = "NTT_3D_LOD300";

        private static List<Duct3DBlockSpec> _cachedCatalog = null;

        public static string Get3DLibraryRoot()
        {
            string root = Path.Combine(DuctBlockLibraryService.GetDhkkRootPath(), "Ong gio 3D");
            if (!Directory.Exists(root)) Directory.CreateDirectory(root);
            return root;
        }

        public static List<Duct3DBlockSpec> GetCatalog()
        {
            if (_cachedCatalog != null) return _cachedCatalog;
            List<Duct3DBlockSpec> list = new List<Duct3DBlockSpec>(480);

            // =========================================================================
            // 1. 01_OngGio_Chuan (72 Block): 32 Rect + 18 Round + 16 Riser + 6 Core
            // =========================================================================
            int[,] rectSizes32 = new int[,]
            {
                {150,100},{150,150},{200,150},{200,200},{250,150},{250,200},{300,150},{300,200},
                {300,250},{350,200},{350,250},{400,200},{400,250},{400,300},{450,250},{450,300},
                {500,250},{500,300},{550,300},{600,300},{600,350},{650,350},{700,350},{750,350},
                {800,400},{900,400},{1000,400},{1000,500},{1200,500},{1400,600},{1600,600},{2000,800}
            };
            for (int i = 0; i < rectSizes32.GetLength(0); i++)
            {
                int w = rectSizes32[i, 0];
                int h = rectSizes32[i, 1];
                string fl = Math.Max(w, h) <= 400 ? "C" : "TDC";
                AddSpec(list, string.Format("NTT-3D-DUCT-{0}x{1}-{2}", w, h, fl), "01_OngGio_Chuan", "Ống gió chuẩn",
                    fl == "C" ? "RECT_C" : "RECT_TDC", w, h, 1180, w, h, 0,
                    string.Format("Ống gió chữ nhật {0}x{1} L=1180 bích {2}", w, h, fl));
            }

            int[] roundDias18 = new int[] { 100, 125, 150, 160, 180, 200, 225, 250, 280, 300, 315, 350, 400, 450, 500, 600, 800, 1000 };
            for (int i = 0; i < roundDias18.Length; i++)
            {
                int d = roundDias18[i];
                AddSpec(list, string.Format("NTT-3D-RDUCT-D{0}", d), "01_OngGio_Chuan", "Ống gió chuẩn",
                    "ROUND_SPIRAL", d, d, 1180, d, d, 0,
                    string.Format("Ống gió tròn xoắn Spiral Ø{0} L=1180", d));
            }

            int[,] riserSizes16 = new int[,]
            {
                {200,200},{250,200},{300,200},{300,250},{400,250},{400,300},{500,300},{600,300},
                {600,400},{700,400},{800,400},{800,500},{1000,500},{1000,600},{1200,600},{1500,600}
            };
            for (int i = 0; i < riserSizes16.GetLength(0); i++)
            {
                int w = riserSizes16[i, 0];
                int h = riserSizes16[i, 1];
                AddSpec(list, string.Format("NTT-3D-RISER-{0}x{1}", w, h), "01_OngGio_Chuan", "Ống gió chuẩn",
                    "RISER", w, h, 3200, w, h, 0,
                    string.Format("Ống trục đứng xuyên tầng Riser {0}x{1} H=3200", w, h));
            }

            // 6 Block lõi tham số (Unit 1000mm để OG3D scale linh hoạt mọi kích thước tùy biến)
            AddSpec(list, "NTT-3D-CORE-RECT-TDC", "01_OngGio_Chuan", "Ống gió chuẩn", "RECT_TDC", 1000, 1000, 1000, 1000, 1000, 0, "Block lõi Ống chữ nhật TDC (Unit 1000)");
            AddSpec(list, "NTT-3D-CORE-RECT-C", "01_OngGio_Chuan", "Ống gió chuẩn", "RECT_C", 1000, 1000, 1000, 1000, 1000, 0, "Block lõi Ống chữ nhật Nẹp C (Unit 1000)");
            AddSpec(list, "NTT-3D-CORE-ROUND", "01_OngGio_Chuan", "Ống gió chuẩn", "ROUND_SPIRAL", 1000, 1000, 1000, 1000, 1000, 0, "Block lõi Ống tròn Spiral (Unit 1000)");
            AddSpec(list, "NTT-3D-CORE-ELBOW90", "01_OngGio_Chuan", "Ống gió chuẩn", "ELBOW90_RECT", 1000, 1000, 1000, 1000, 1000, 90, "Block lõi Co 90° ngang (Unit 1000)");
            AddSpec(list, "NTT-3D-CORE-ELBOW45", "01_OngGio_Chuan", "Ống gió chuẩn", "ELBOW45_RECT", 1000, 1000, 1000, 1000, 1000, 45, "Block lõi Co 45° ngang (Unit 1000)");
            AddSpec(list, "NTT-3D-CORE-ENDCAP", "01_OngGio_Chuan", "Ống gió chuẩn", "ENDCAP", 1000, 1000, 40, 1000, 1000, 0, "Block lõi Nắp bịt End Cap (Unit 1000)");

            // =========================================================================
            // 2. 02_Co_Cut_ReNhanh (112 Block)
            // =========================================================================
            int[,] elbow20 = new int[,]
            {
                {150,150},{200,150},{200,200},{250,200},{300,200},{300,250},{350,250},{400,200},
                {400,250},{400,300},{500,250},{500,300},{600,300},{600,350},{700,350},{800,400},
                {900,400},{1000,400},{1200,500},{1500,600}
            };
            for (int i = 0; i < elbow20.GetLength(0); i++)
            {
                int w = elbow20[i, 0], h = elbow20[i, 1];
                AddSpec(list, string.Format("NTT-3D-ELBOW90-{0}x{1}", w, h), "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh",
                    "ELBOW90_RECT", w, h, w, w, h, 90, string.Format("Co cong 90° ngang {0}x{1}", w, h));
            }
            for (int i = 0; i < 10; i++)
            {
                int w = elbow20[i * 2, 0], h = elbow20[i * 2, 1];
                AddSpec(list, string.Format("NTT-3D-ELBOW90V-{0}x{1}", w, h), "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh",
                    "ELBOW90_VANE", w, h, w, w, h, 90, string.Format("Co vuông 90° cánh hướng dòng {0}x{1}", w, h));
            }
            for (int i = 0; i < 12; i++)
            {
                int w = elbow20[i, 0], h = elbow20[i, 1];
                double ang = (i % 3 == 0) ? 45.0 : ((i % 3 == 1) ? 30.0 : 60.0);
                AddSpec(list, string.Format("NTT-3D-ELBOW{0:0}-{1}x{2}", ang, w, h), "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh",
                    "ELBOW45_RECT", w, h, w, w, h, ang, string.Format("Co cong {0:0}° ngang {1}x{2}", ang, w, h));
            }
            for (int i = 0; i < 12; i++)
            {
                int w = elbow20[i, 0], h = elbow20[i, 1];
                AddSpec(list, string.Format("NTT-3D-ELBOWUP-{0}x{1}", w, h), "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh",
                    "ELBOW_UP", w, h, h, w, h, 90, string.Format("Co đứng hướng lên 90° {0}x{1}", w, h));
                AddSpec(list, string.Format("NTT-3D-ELBOWDN-{0}x{1}", w, h), "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh",
                    "ELBOW_DOWN", w, h, h, w, h, 90, string.Format("Co đứng hướng xuống 90° {0}x{1}", w, h));
            }
            int[] rElb8 = new int[] { 150, 200, 250, 300, 350, 400, 500, 600 };
            for (int i = 0; i < rElb8.Length; i++)
            {
                int d = rElb8[i];
                AddSpec(list, string.Format("NTT-3D-RELBOW90-D{0}", d), "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh",
                    "ELBOW90_ROUND", d, d, d, d, d, 90, string.Format("Co tròn 90° Ø{0}", d));
                AddSpec(list, string.Format("NTT-3D-RELBOW45-D{0}", d), "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh",
                    "ELBOW45_ROUND", d, d, d, d, d, 45, string.Format("Co tròn 45° Ø{0}", d));
            }
            for (int i = 0; i < 10; i++)
            {
                int w = elbow20[i + 2, 0], h = elbow20[i + 2, 1];
                AddSpec(list, string.Format("NTT-3D-RADTEE-{0}x{1}", w, h), "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh",
                    "RADTEE", w, h, w * 0.7, w, h, 90, string.Format("Tê bo cong rẽ nhánh {0}x{1}", w, h));
            }
            for (int i = 0; i < 8; i++)
            {
                int w = elbow20[i + 2, 0], h = elbow20[i + 2, 1];
                AddSpec(list, string.Format("NTT-3D-SHOETAP-{0}x{1}", w, h), "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh",
                    "SHOETAP", w, h, w * 0.7, w, h, 45, string.Format("Gót giày rẽ nhánh ShoeTap 45° {0}x{1}", w, h));
            }
            for (int i = 0; i < 6; i++)
            {
                int w = elbow20[i + 4, 0], h = elbow20[i + 4, 1];
                AddSpec(list, string.Format("NTT-3D-WYE45-{0}x{1}", w, h), "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh",
                    "WYE45", w, h, w, w, h, 45, string.Format("Chạc Y 45° {0}x{1}", w, h));
            }
            // 6 Block Tê thập Cross / Co Z / Nắp bịt
            AddSpec(list, "NTT-3D-CROSS-400x250", "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh", "CROSS", 400, 250, 900, 400, 250, 0, "Tê thập 4 ngã Cross 400x250");
            AddSpec(list, "NTT-3D-CROSS-600x300", "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh", "CROSS", 600, 300, 1100, 600, 300, 0, "Tê thập 4 ngã Cross 600x300");
            AddSpec(list, "NTT-3D-OFFSETZ-400x250", "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh", "OFFSET_Z", 400, 250, 800, 400, 250, 300, "Co Z vượt dầm 400x250 (giật 300)");
            AddSpec(list, "NTT-3D-OFFSETZ-600x300", "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh", "OFFSET_Z", 600, 300, 1000, 600, 300, 350, "Co Z vượt dầm 600x300 (giật 350)");
            AddSpec(list, "NTT-3D-ENDCAP-500x250", "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh", "ENDCAP", 500, 250, 30, 500, 250, 0, "Nắp bịt đầu ống 500x250");
            AddSpec(list, "NTT-3D-ENDCAP-600x300", "02_Co_Cut_ReNhanh", "Co cút & Rẽ nhánh", "ENDCAP", 600, 300, 30, 600, 300, 0, "Nắp bịt đầu ống 600x300");

            // =========================================================================
            // 3. 03_ConThu_ChuyenTiep (56 Block)
            // =========================================================================
            int[,] redPairs18 = new int[,]
            {
                {200,150,150,100},{250,200,200,150},{300,200,200,150},{300,200,250,200},{350,250,300,200},{400,250,300,200},
                {400,250,300,250},{400,300,300,250},{500,250,400,250},{500,300,400,250},{600,300,500,250},{600,300,500,300},
                {700,350,600,300},{800,400,600,300},{800,400,700,350},{1000,400,800,400},{1200,500,1000,400},{1500,600,1200,500}
            };
            for (int i = 0; i < redPairs18.GetLength(0); i++)
            {
                int w1 = redPairs18[i, 0], h1 = redPairs18[i, 1], w2 = redPairs18[i, 2], h2 = redPairs18[i, 3];
                double len = Math.Max(300.0, Math.Ceiling(Math.Max(Math.Abs(w1 - w2), Math.Abs(h1 - h2)) * 1.15 / 50.0) * 50.0);
                AddSpec(list, string.Format("NTT-3D-RED-{0}x{1}-{2}x{3}", w1, h1, w2, h2), "03_ConThu_ChuyenTiep", "Côn thu & Chuyển tiếp",
                    "REDUCER_SYM", w1, h1, len, w2, h2, 0, string.Format("Côn thu đồng tâm {0}x{1}->{2}x{3}", w1, h1, w2, h2));
            }
            for (int i = 0; i < 12; i++)
            {
                int w1 = redPairs18[i, 0], h1 = redPairs18[i, 1], w2 = redPairs18[i, 2], h2 = redPairs18[i, 3];
                double len = Math.Max(300.0, Math.Ceiling(Math.Max(Math.Abs(w1 - w2), Math.Abs(h1 - h2)) * 1.15 / 50.0) * 50.0);
                AddSpec(list, string.Format("NTT-3D-REDL-{0}x{1}-{2}x{3}", w1, h1, w2, h2), "03_ConThu_ChuyenTiep", "Côn thu & Chuyển tiếp",
                    "REDUCER_LEFT", w1, h1, len, w2, h2, 0, string.Format("Côn thu lệch trái {0}x{1}->{2}x{3}", w1, h1, w2, h2));
                AddSpec(list, string.Format("NTT-3D-REDR-{0}x{1}-{2}x{3}", w1, h1, w2, h2), "03_ConThu_ChuyenTiep", "Côn thu & Chuyển tiếp",
                    "REDUCER_RIGHT", w1, h1, len, w2, h2, 0, string.Format("Côn thu lệch phải {0}x{1}->{2}x{3}", w1, h1, w2, h2));
            }
            int[,] r2r8 = new int[,]
            {
                {200,200,150},{250,200,200},{300,250,250},{400,250,300},{500,300,350},{600,350,400},{700,400,500},{800,500,600}
            };
            for (int i = 0; i < r2r8.GetLength(0); i++)
            {
                int w1 = r2r8[i, 0], h1 = r2r8[i, 1], d2 = r2r8[i, 2];
                AddSpec(list, string.Format("NTT-3D-R2R-{0}x{1}-D{2}", w1, h1, d2), "03_ConThu_ChuyenTiep", "Côn thu & Chuyển tiếp",
                    "RECT2ROUND", w1, h1, 350, d2, d2, 0, string.Format("Chuyển vuông sang tròn {0}x{1}->Ø{2}", w1, h1, d2));
            }
            int[,] roundRed6 = new int[,] { { 200, 150 }, { 250, 200 }, { 300, 250 }, { 400, 300 }, { 500, 400 }, { 600, 500 } };
            for (int i = 0; i < roundRed6.GetLength(0); i++)
            {
                int d1 = roundRed6[i, 0], d2 = roundRed6[i, 1];
                AddSpec(list, string.Format("NTT-3D-RRED-D{0}-D{1}", d1, d2), "03_ConThu_ChuyenTiep", "Côn thu & Chuyển tiếp",
                    "REDUCER_ROUND", d1, d1, 300, d2, d2, 0, string.Format("Côn thu tròn Ø{0}->Ø{1}", d1, d2));
            }

            // =========================================================================
            // 4. 04_VanGio_PhuKienTuyen (70 Block)
            // =========================================================================
            for (int i = 0; i < 14; i++)
            {
                int w = elbow20[i, 0], h = elbow20[i, 1];
                AddSpec(list, string.Format("NTT-3D-VCD-{0}x{1}", w, h), "04_VanGio_PhuKienTuyen", "Van & Phụ kiện tuyến",
                    "VCD_RECT", w, h, 200, w, h, 0, string.Format("Van chỉnh gió vuông VCD {0}x{1}", w, h));
            }
            int[] vcdRd10 = new int[] { 100, 125, 150, 200, 250, 300, 350, 400, 450, 500 };
            for (int i = 0; i < vcdRd10.Length; i++)
            {
                int d = vcdRd10[i];
                AddSpec(list, string.Format("NTT-3D-VCD-D{0}", d), "04_VanGio_PhuKienTuyen", "Van & Phụ kiện tuyến",
                    "VCD_ROUND", d, d, 180, d, d, 0, string.Format("Van chỉnh gió tròn VCD Ø{0}", d));
            }
            for (int i = 0; i < 10; i++)
            {
                int w = elbow20[i + 2, 0], h = elbow20[i + 2, 1];
                AddSpec(list, string.Format("NTT-3D-FD-{0}x{1}", w, h), "04_VanGio_PhuKienTuyen", "Van & Phụ kiện tuyến",
                    "FD", w, h, 250, w, h, 0, string.Format("Van chặn lửa FD {0}x{1}", w, h));
            }
            for (int i = 0; i < 8; i++)
            {
                int w = elbow20[i + 4, 0], h = elbow20[i + 4, 1];
                AddSpec(list, string.Format("NTT-3D-MFD-{0}x{1}", w, h), "04_VanGio_PhuKienTuyen", "Van & Phụ kiện tuyến",
                    "MFD", w, h, 280, w, h, 0, string.Format("Van chặn lửa motor MFD {0}x{1}", w, h));
            }
            for (int i = 0; i < 6; i++)
            {
                int w = elbow20[i + 3, 0], h = elbow20[i + 3, 1];
                AddSpec(list, string.Format("NTT-3D-RND-{0}x{1}", w, h), "04_VanGio_PhuKienTuyen", "Van & Phụ kiện tuyến",
                    "RND", w, h, 200, w, h, 0, string.Format("Van gió 1 chiều RND {0}x{1}", w, h));
            }
            int[] vav6 = new int[] { 150, 200, 250, 300, 350, 400 };
            for (int i = 0; i < vav6.Length; i++)
            {
                int d = vav6[i];
                AddSpec(list, string.Format("NTT-3D-VAV-D{0}", d), "04_VanGio_PhuKienTuyen", "Van & Phụ kiện tuyến",
                    "VAV", d + 100, d + 80, 450, d, d, 0, string.Format("Hộp van điều chỉnh lưu lượng VAV Box Ø{0}", d));
            }
            for (int i = 0; i < 6; i++)
            {
                int w = elbow20[i + 4, 0], h = elbow20[i + 4, 1];
                AddSpec(list, string.Format("NTT-3D-CANVAS-{0}x{1}", w, h), "04_VanGio_PhuKienTuyen", "Van & Phụ kiện tuyến",
                    "CANVAS", w, h, 150, w, h, 0, string.Format("Cổ bạt nối mềm chống rung {0}x{1}", w, h));
            }
            for (int i = 0; i < 6; i++)
            {
                int w = elbow20[i + 6, 0], h = elbow20[i + 6, 1];
                AddSpec(list, string.Format("NTT-3D-SILENCER-{0}x{1}", w, h), "04_VanGio_PhuKienTuyen", "Van & Phụ kiện tuyến",
                    "SILENCER", w, h, 1000, w, h, 0, string.Format("Hộp tiêu âm ống gió Silencer {0}x{1} L=1000", w, h));
            }
            int[,] hepa4 = new int[,] { { 610, 610, 350 }, { 610, 1220, 400 }, { 500, 500, 300 }, { 800, 600, 450 } };
            for (int i = 0; i < 4; i++)
            {
                AddSpec(list, string.Format("NTT-3D-HEPA-{0}x{1}", hepa4[i, 0], hepa4[i, 1]), "04_VanGio_PhuKienTuyen", "Van & Phụ kiện tuyến",
                    "HEPA", hepa4[i, 0], hepa4[i, 2], hepa4[i, 1], 250, 250, 0,
                    string.Format("Hộp lọc bụi / HEPA Box phòng sạch {0}x{1}", hepa4[i, 0], hepa4[i, 1]));
            }

            // =========================================================================
            // 5. 05_Quat_ThietBi_HVAC (54 Block)
            // =========================================================================
            int[] axial8 = new int[] { 300, 350, 400, 500, 600, 700, 800, 1000 };
            for (int i = 0; i < axial8.Length; i++)
            {
                int d = axial8[i];
                AddSpec(list, string.Format("NTT-3D-FAN-AXIAL-D{0}", d), "05_Quat_ThietBi_HVAC", "Quạt & Thiết bị HVAC",
                    "FAN_AXIAL", d, d, Math.Max(450, d * 0.9), d, d, 0, string.Format("Quạt hướng trục Axial Fan Ø{0}", d));
            }
            int[] inline8 = new int[] { 150, 200, 250, 315, 400, 500, 600, 700 };
            for (int i = 0; i < inline8.Length; i++)
            {
                int w = inline8[i];
                AddSpec(list, string.Format("NTT-3D-FAN-INLINE-{0}", w), "05_Quat_ThietBi_HVAC", "Quạt & Thiết bị HVAC",
                    "FAN_INLINE", w + 120, w * 0.8 + 80, w + 250, w, w, 0, string.Format("Quạt nối ống / Hộp tiêu âm Inline Cabinet {0}", w));
            }
            int[] cent8 = new int[] { 1500, 3000, 5000, 8000, 12000, 16000, 20000, 25000 };
            for (int i = 0; i < cent8.Length; i++)
            {
                double s = 600.0 + i * 140.0;
                AddSpec(list, string.Format("NTT-3D-FAN-CENT-{0}CMH", cent8[i]), "05_Quat_ThietBi_HVAC", "Quạt & Thiết bị HVAC",
                    "FAN_CENT", s, s * 1.1, s * 1.2, s * 0.5, s * 0.5, 0, string.Format("Quạt ly tâm vỏ xoắn ốc {0} CMH", cent8[i]));
            }
            int[] jet4 = new int[] { 315, 355, 400, 450 };
            for (int i = 0; i < jet4.Length; i++)
            {
                int d = jet4[i];
                AddSpec(list, string.Format("NTT-3D-FAN-JET-D{0}", d), "05_Quat_ThietBi_HVAC", "Quạt & Thiết bị HVAC",
                    "FAN_JET", d, d, d * 4.5, d, d, 0, string.Format("Quạt hướng dòng tầng hầm Jet Fan Ø{0}", d));
            }
            int[] roof4 = new int[] { 400, 500, 630, 800 };
            for (int i = 0; i < roof4.Length; i++)
            {
                int d = roof4[i];
                AddSpec(list, string.Format("NTT-3D-FAN-ROOF-D{0}", d), "05_Quat_ThietBi_HVAC", "Quạt & Thiết bị HVAC",
                    "FAN_ROOF", d * 1.5, d * 0.9, d * 1.5, d, d, 0, string.Format("Quạt hút mái hình nấm Roof Fan Ø{0}", d));
            }
            int[] wall4 = new int[] { 300, 400, 500, 600 };
            for (int i = 0; i < wall4.Length; i++)
            {
                int w = wall4[i];
                AddSpec(list, string.Format("NTT-3D-FAN-WALL-{0}x{0}", w), "05_Quat_ThietBi_HVAC", "Quạt & Thiết bị HVAC",
                    "FAN_WALL", w, w, 250, w, w, 0, string.Format("Quạt hút gắn tường Wall Exhaust Fan {0}x{0}", w));
            }
            int[] curt4 = new int[] { 900, 1200, 1500, 1800 };
            for (int i = 0; i < curt4.Length; i++)
            {
                int l = curt4[i];
                AddSpec(list, string.Format("NTT-3D-AIRCURTAIN-{0}", l), "05_Quat_ThietBi_HVAC", "Quạt & Thiết bị HVAC",
                    "AIR_CURTAIN", 220, 240, l, 220, 240, 0, string.Format("Quạt cắt gió cửa ra vào Air Curtain L={0}", l));
            }
            string[] fcuKw = new string[] { "2.2KW", "3.6KW", "5.6KW", "7.1KW", "11.2KW", "16.0KW" };
            int[,] fcuDim = new int[,] { { 700, 200, 450 }, { 900, 200, 450 }, { 1000, 250, 550 }, { 1200, 250, 600 }, { 1400, 300, 700 }, { 1600, 350, 750 } };
            for (int i = 0; i < fcuKw.Length; i++)
            {
                AddSpec(list, string.Format("NTT-3D-FCU-{0}", fcuKw[i]), "05_Quat_ThietBi_HVAC", "Quạt & Thiết bị HVAC",
                    "FCU", fcuDim[i, 0], fcuDim[i, 1], fcuDim[i, 2], fcuDim[i, 0] * 0.7, fcuDim[i, 1] * 0.8, 0,
                    string.Format("Dàn lạnh giấu trần FCU/VRV {0} + Hộp gió 2 đầu", fcuKw[i]));
            }
            int[] ahu4 = new int[] { 3000, 6000, 12000, 25000 };
            for (int i = 0; i < ahu4.Length; i++)
            {
                double w = 1000 + i * 350, h = 900 + i * 250, l = 2200 + i * 500;
                AddSpec(list, string.Format("NTT-3D-AHU-{0}CMH", ahu4[i]), "05_Quat_ThietBi_HVAC", "Quạt & Thiết bị HVAC",
                    "AHU", w, h, l, w * 0.6, h * 0.5, 0, string.Format("Bộ xử lý không khí AHU/PAU {0} CMH", ahu4[i]));
            }
            int[] erv4 = new int[] { 500, 1000, 1500, 2000 };
            for (int i = 0; i < erv4.Length; i++)
            {
                double w = 850 + i * 150, h = 300 + i * 50, l = 900 + i * 120;
                AddSpec(list, string.Format("NTT-3D-ERV-{0}CMH", erv4[i]), "05_Quat_ThietBi_HVAC", "Quạt & Thiết bị HVAC",
                    "ERV", w, h, l, 200, 200, 0, string.Format("Thiết bị thu hồi nhiệt ERV/HRV {0} CMH", erv4[i]));
            }

            // =========================================================================
            // 6. 06_MiengGio_HopGio (44 Block)
            // =========================================================================
            int[,] sqDiff8 = new int[,] { { 300, 150 }, { 300, 200 }, { 450, 200 }, { 450, 250 }, { 600, 200 }, { 600, 250 }, { 600, 300 }, { 600, 350 } };
            for (int i = 0; i < 8; i++)
            {
                AddSpec(list, string.Format("NTT-3D-DIFF-SQ-{0}x{0}-D{1}", sqDiff8[i, 0], sqDiff8[i, 1]), "06_MiengGio_HopGio", "Miệng gió & Cửa gió",
                    "DIFF_SQ", sqDiff8[i, 0], 260, sqDiff8[i, 0], sqDiff8[i, 1], sqDiff8[i, 1], 0,
                    string.Format("Miệng gió khuếch tán vuông {0}x{0} cổ Ø{1} + Box", sqDiff8[i, 0], sqDiff8[i, 1]));
            }
            int[] slot8 = new int[] { 1000, 1200, 1500, 1800, 2400, 3000, 3500, 4000 };
            for (int i = 0; i < slot8.Length; i++)
            {
                AddSpec(list, string.Format("NTT-3D-SLOT-{0}x120", slot8[i]), "06_MiengGio_HopGio", "Miệng gió & Cửa gió",
                    "DIFF_SLOT", 120, 240, slot8[i], 200, 200, 0, string.Format("Miệng gió khe dài Slot {0}x120 + Box Plenum", slot8[i]));
            }
            int[] swirl6 = new int[] { 150, 200, 250, 300, 400, 600 };
            for (int i = 0; i < swirl6.Length; i++)
            {
                AddSpec(list, string.Format("NTT-3D-SWIRL-D{0}", swirl6[i]), "06_MiengGio_HopGio", "Miệng gió & Cửa gió",
                    "DIFF_ROUND", swirl6[i], 220, swirl6[i], swirl6[i] * 0.7, swirl6[i] * 0.7, 0,
                    string.Format("Miệng gió tròn / Swirl xoáy trần cao Ø{0}", swirl6[i]));
            }
            int[] jetNoz6 = new int[] { 150, 200, 250, 315, 400, 500 };
            for (int i = 0; i < jetNoz6.Length; i++)
            {
                AddSpec(list, string.Format("NTT-3D-JETNOZZLE-D{0}", jetNoz6[i]), "06_MiengGio_HopGio", "Miệng gió & Cửa gió",
                    "JET_NOZZLE", jetNoz6[i], jetNoz6[i], jetNoz6[i] * 0.9, jetNoz6[i] * 0.65, jetNoz6[i] * 0.65, 0,
                    string.Format("Miệng gió thổi xa Jet Nozzle sảnh lớn Ø{0}", jetNoz6[i]));
            }
            int[,] egg6 = new int[,] { { 300, 300 }, { 450, 450 }, { 600, 600 }, { 600, 300 }, { 800, 400 }, { 1000, 400 } };
            for (int i = 0; i < 6; i++)
            {
                AddSpec(list, string.Format("NTT-3D-GRILLE-{0}x{1}", egg6[i, 0], egg6[i, 1]), "06_MiengGio_HopGio", "Miệng gió & Cửa gió",
                    "GRILLE", egg6[i, 0], 220, egg6[i, 1], 200, 200, 0, string.Format("Miệng gió hồi sọt trứng/nan đơn {0}x{1}", egg6[i, 0], egg6[i, 1]));
            }
            int[,] louv10 = new int[,]
            {
                {400,400},{500,500},{600,400},{600,600},{800,500},{800,600},{1000,600},{1000,800},{1200,800},{1500,1000}
            };
            for (int i = 0; i < 10; i++)
            {
                AddSpec(list, string.Format("NTT-3D-LOUVER-{0}x{1}", louv10[i, 0], louv10[i, 1]), "06_MiengGio_HopGio", "Miệng gió & Cửa gió",
                    "LOUVER", louv10[i, 0], louv10[i, 1], 160, louv10[i, 0], louv10[i, 1], 0,
                    string.Format("Cửa gió ngoài trời Louver chắn mưa {0}x{1}", louv10[i, 0], louv10[i, 1]));
            }

            // =========================================================================
            // 7. 07_HopGio_Plenum_Bep (26 Block)
            // =========================================================================
            int[,] plenum12 = new int[,]
            {
                {2,150},{2,200},{2,250},{3,150},{3,200},{3,250},{4,150},{4,200},{4,250},{6,200},{6,250},{8,200}
            };
            for (int i = 0; i < 12; i++)
            {
                int n = plenum12[i, 0], d = plenum12[i, 1];
                AddSpec(list, string.Format("NTT-3D-PLENUM-{0}xD{1}", n, d), "07_HopGio_Plenum_Bep", "Hộp gió & Chụp hút bếp",
                    "PLENUM_MULTI", n * (d + 80), d + 100, 400, d, n, 0,
                    string.Format("Hộp chia gió Plenum Box {0} cổ Ø{1}", n, d));
            }
            for (int i = 0; i < 8; i++)
            {
                int w = 500 + i * 150;
                AddSpec(list, string.Format("NTT-3D-FCUBOX-{0}x250", w), "07_HopGio_Plenum_Bep", "Hộp gió & Chụp hút bếp",
                    "REDUCER_SYM", w, 250, 350, Math.Max(300, w - 200), 250, 0,
                    string.Format("Hộp gió chuyển tiếp đầu dàn lạnh FCU {0}x250", w));
            }
            int[,] hood6 = new int[,] { { 1500, 900 }, { 2000, 1000 }, { 2500, 1100 }, { 3000, 1100 }, { 3500, 1200 }, { 4000, 1200 } };
            for (int i = 0; i < 6; i++)
            {
                AddSpec(list, string.Format("NTT-3D-HOOD-{0}x{1}", hood6[i, 0], hood6[i, 1]), "07_HopGio_Plenum_Bep", "Hộp gió & Chụp hút bếp",
                    "KITCHEN_HOOD", hood6[i, 1], 550, hood6[i, 0], 400, 300, 0,
                    string.Format("Chụp hút mùi bếp công nghiệp Inox {0}x{1}", hood6[i, 0], hood6[i, 1]));
            }

            // =========================================================================
            // 8. 08_GiaDo_CuaTham_OngMem (30 Block)
            // =========================================================================
            int[] sup10 = new int[] { 200, 300, 400, 500, 600, 700, 800, 1000, 1200, 1500 };
            for (int i = 0; i < sup10.Length; i++)
            {
                int w = sup10[i];
                AddSpec(list, string.Format("NTT-3D-HANGER-W{0}", w), "08_GiaDo_CuaTham_OngMem", "Giá đỡ, Cửa thăm & Ống mềm",
                    "HANGER_SINGLE", w + 120, 800, 50, w, 300, 0, string.Format("Giá treo đỡ ống gió đơn Unistrut + 2 ty ren W={0}", w));
            }
            int[] supDbl6 = new int[] { 400, 600, 800, 1000, 1200, 1500 };
            for (int i = 0; i < supDbl6.Length; i++)
            {
                int w = supDbl6[i];
                AddSpec(list, string.Format("NTT-3D-HANGER2T-W{0}", w), "08_GiaDo_CuaTham_OngMem", "Giá đỡ, Cửa thăm & Ống mềm",
                    "HANGER_DOUBLE", w + 140, 1100, 50, w, 450, 0, string.Format("Giá đỡ 2 tầng Double-Tier Trapeze W={0}", w));
            }
            int[] clamp4 = new int[] { 300, 500, 800, 1000 };
            for (int i = 0; i < clamp4.Length; i++)
            {
                int w = clamp4[i];
                AddSpec(list, string.Format("NTT-3D-RISERCLAMP-W{0}", w), "08_GiaDo_CuaTham_OngMem", "Giá đỡ, Cửa thăm & Ống mềm",
                    "RISER_CLAMP", w + 200, 80, w * 0.6 + 200, w, w * 0.6, 0, string.Format("Giá đỡ trục đứng xuyên sàn Riser Clamp W={0}", w));
            }
            int[,] acc4 = new int[,] { { 200, 200 }, { 300, 250 }, { 400, 300 }, { 500, 400 } };
            for (int i = 0; i < 4; i++)
            {
                AddSpec(list, string.Format("NTT-3D-ACCESS-{0}x{1}", acc4[i, 0], acc4[i, 1]), "08_GiaDo_CuaTham_OngMem", "Giá đỡ, Cửa thăm & Ống mềm",
                    "ACCESS_DOOR", acc4[i, 0], acc4[i, 1], 45, acc4[i, 0], acc4[i, 1], 0,
                    string.Format("Cửa thăm ống gió có chốt khóa {0}x{1}", acc4[i, 0], acc4[i, 1]));
            }
            int[] flex6 = new int[] { 100, 150, 200, 250, 300, 350 };
            for (int i = 0; i < flex6.Length; i++)
            {
                int d = flex6[i];
                AddSpec(list, string.Format("NTT-3D-FLEX-D{0}", d), "08_GiaDo_CuaTham_OngMem", "Giá đỡ, Cửa thăm & Ống mềm",
                    "FLEX_3D", d, d, 1000, d, d, 0, string.Format("Ống mềm cách nhiệt 3D Ø{0} L=1000", d));
            }

            // =========================================================================
            // 9. 09_GotGiay_CoTrich (40 Block): Đủ 5 chủng loại Gót giày & Cổ trích
            // =========================================================================
            // 9A. 10 cỡ Gót giày Vuông - Vuông 45° (ống nhánh chữ nhật từ ống chính chữ nhật)
            int[,] stRect10 = new int[,]
            {
                {150,100},{200,150},{250,200},{300,200},{350,250},{400,250},{500,250},{600,300},{700,350},{800,400}
            };
            for (int i = 0; i < 10; i++)
            {
                int w = stRect10[i, 0], h = stRect10[i, 1];
                AddSpec(list, string.Format("NTT-3D-SHOETAP-RECT-{0}x{1}", w, h), "09_GotGiay_CoTrich", "Gót giày & Cổ trích",
                    "SHOETAP_RECT", w, h, Math.Max(180.0, w * 0.7), w, h, 45,
                    string.Format("Gót giày Vuông-Vuông 45° {0}x{1} (bích TDC)", w, h));
            }

            // 9B. 10 cỡ Gót giày Vuông - Tròn 45° cho ống mềm VOM (đế vuông bám ống chính -> cổ tròn đai siết)
            int[] stR2c10 = new int[] { 100, 125, 150, 160, 200, 250, 300, 315, 350, 400 };
            for (int i = 0; i < stR2c10.Length; i++)
            {
                int d = stR2c10[i];
                AddSpec(list, string.Format("NTT-3D-SHOETAP-VOM-D{0}", d), "09_GotGiay_CoTrich", "Gót giày & Cổ trích",
                    "SHOETAP_R2C", d, Math.Max(200, d + 40), Math.Max(180.0, d * 0.85), d, d, 45,
                    string.Format("Gót giày Vuông-Tròn 45° nối ống mềm VOM Ø{0}", d));
            }

            // 9C. 6 cỡ Gót giày Vuông - Tròn tích hợp Van chỉnh gió VCD (có tay gạt đỏ)
            int[] stVcd6 = new int[] { 150, 200, 250, 300, 350, 400 };
            for (int i = 0; i < stVcd6.Length; i++)
            {
                int d = stVcd6[i];
                AddSpec(list, string.Format("NTT-3D-SHOETAP-VCD-D{0}", d), "09_GotGiay_CoTrich", "Gót giày & Cổ trích",
                    "SHOETAP_VCD", d, Math.Max(200, d + 40), Math.Max(220.0, d * 0.95), d, d, 45,
                    string.Format("Gót giày Vuông-Tròn 45° kèm Van VCD Ø{0}", d));
            }

            // 9D. 8 cỡ Gót giày Yên ngựa Tròn - Tròn 45° (rẽ nhánh ống tròn / VOM từ ống tròn Spiral)
            int[,] sad8 = new int[,]
            {
                {250,150},{300,200},{350,200},{400,250},{450,250},{500,300},{600,350},{800,400}
            };
            for (int i = 0; i < 8; i++)
            {
                int dMain = sad8[i, 0], dBr = sad8[i, 1];
                AddSpec(list, string.Format("NTT-3D-SADDLE45-D{0}-D{1}", dMain, dBr), "09_GotGiay_CoTrich", "Gót giày & Cổ trích",
                    "SADDLE45_ROUND", dBr, dBr, Math.Max(200.0, dBr * 0.9), dMain, dBr, 45,
                    string.Format("Gót giày Yên ngựa Tròn-Tròn 45° Ø{0}->Ø{1}", dMain, dBr));
            }

            // 9E. 6 cỡ Cổ trích tròn thẳng Spin-in Collar nối ống mềm VOM
            int[] spin6 = new int[] { 100, 150, 200, 250, 300, 350 };
            for (int i = 0; i < spin6.Length; i++)
            {
                int d = spin6[i];
                AddSpec(list, string.Format("NTT-3D-SPININ-D{0}", d), "09_GotGiay_CoTrich", "Gót giày & Cổ trích",
                    "SPININ_COLLAR", d, d, 140, d, d, 0,
                    string.Format("Cổ trích tròn thẳng Spin-in Collar nối VOM Ø{0}", d));
            }

            _cachedCatalog = list;
            return _cachedCatalog;
        }

        private static void AddSpec(List<Duct3DBlockSpec> list, string name, string sub, string cat, string kind,
            double w, double h, double l, double w2, double h2, double param, string desc)
        {
            list.Add(new Duct3DBlockSpec
            {
                BlockName = name,
                SubFolder = sub,
                Category = cat,
                Kind = kind,
                W = w,
                H = h,
                L = l,
                W2 = w2,
                H2 = h2,
                Param = param,
                Description = desc
            });
        }

        /// <summary>
        /// Tạo toàn bộ 464 file Block Hybrid 2D+3D LOD 300 trên đĩa (bỏ qua file đã tồn tại nếu forceRegenerate = false).
        /// </summary>
        public static int GenerateAllLibraryBlocks(bool forceRegenerate, Action<int, int, string> progressCallback = null)
        {
            List<Duct3DBlockSpec> catalog = GetCatalog();
            string root = Get3DLibraryRoot();
            int created = 0;

            for (int i = 0; i < catalog.Count; i++)
            {
                Duct3DBlockSpec spec = catalog[i];
                string folder = Path.Combine(root, spec.SubFolder);
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, spec.BlockName + ".dwg");

                if (forceRegenerate || !File.Exists(path))
                {
                    BuildHybridDwgFile(spec, path);
                    created++;
                }

                if (progressCallback != null && (i % 40 == 0 || i == catalog.Count - 1))
                {
                    progressCallback(i + 1, catalog.Count, spec.BlockName);
                }
            }

            WriteCatalogIndexJson(root, catalog);
            return created;
        }

        public static string EnsureSingleSpecDwg(Duct3DBlockSpec spec)
        {
            string root = Get3DLibraryRoot();
            string folder = Path.Combine(root, spec.SubFolder);
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, spec.BlockName + ".dwg");
            if (!File.Exists(path))
            {
                BuildHybridDwgFile(spec, path);
            }
            return path;
        }

        public static void EnsureLayer3DInDatabase(Database db)
        {
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                if (!lt.Has(Layer3D))
                {
                    lt.UpgradeOpen();
                    LayerTableRecord ltr = new LayerTableRecord();
                    ltr.Name = Layer3D;
                    ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, 4);
                    lt.Add(ltr);
                    tr.AddNewlyCreatedDBObject(ltr, true);
                }
                tr.Commit();
            }
        }

        #region Side-Database Hybrid 2D + 3D Solid3d Generator (An toàn WorkingDatabase)

        private static void BuildHybridDwgFile(Duct3DBlockSpec spec, string outPath)
        {
            Database prevDb = HostApplicationServices.WorkingDatabase;
            using (Database db = new Database(true, true))
            {
                try
                {
                    HostApplicationServices.WorkingDatabase = db;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        // Tạo Layer 3D chuyên biệt trong file Block DWG
                        LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                        if (!lt.Has(Layer3D))
                        {
                            lt.UpgradeOpen();
                            LayerTableRecord ltr = new LayerTableRecord();
                            ltr.Name = Layer3D;
                            ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, 7);
                            lt.Add(ltr);
                            tr.AddNewlyCreatedDBObject(ltr, true);
                        }

                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                        BuildHybridGeometry(tr, ms, spec);
                        tr.Commit();
                    }
                    db.SaveAs(outPath, DwgVersion.Current);
                }
                finally
                {
                    HostApplicationServices.WorkingDatabase = prevDb;
                }
            }
        }

        private static void BuildHybridGeometry(Transaction tr, BlockTableRecord ms, Duct3DBlockSpec s)
        {
            double w = Math.Max(50.0, s.W);
            double h = Math.Max(50.0, s.H);
            double l = Math.Max(30.0, s.L);
            double w2 = s.W2 > 0 ? s.W2 : w;
            double h2 = s.H2 > 0 ? s.H2 : h;
            string k = (s.Kind ?? "").ToUpperInvariant();

            if (k == "RECT_TDC" || k == "RECT_C")
            {
                // 2D Plan (Layer "0", Z=0)
                Add2DRect(tr, ms, 0, -w * 0.5, l, w);
                // 3D Solid3d (Layer NTT_3D_LOD300, đáy tại Z=0, đỉnh tại Z=h)
                AddBox3D(tr, ms, l, w, h, new Point3d(l * 0.5, 0, h * 0.5));
                if (k == "RECT_TDC")
                {
                    double fl = 30.0;
                    AddBox3D(tr, ms, 25.0, w + fl * 2, h + fl * 2, new Point3d(12.5, 0, h * 0.5));
                    AddBox3D(tr, ms, 25.0, w + fl * 2, h + fl * 2, new Point3d(l - 12.5, 0, h * 0.5));
                }
            }
            else if (k == "ROUND_SPIRAL" || k == "FLEX_3D")
            {
                Add2DRect(tr, ms, 0, -w * 0.5, l, w);
                if (k == "FLEX_3D")
                {
                    for (double x = 40.0; x < l; x += 50.0) Add2DLine(tr, ms, x, -w * 0.5, x, w * 0.5);
                }
                AddCylX3D(tr, ms, l, w * 0.5, w * 0.5, new Point3d(l * 0.5, 0, w * 0.5));
                if (k == "FLEX_3D")
                {
                    for (double x = 80.0; x < l - 40.0; x += 100.0)
                        AddCylX3D(tr, ms, 18.0, w * 0.53, w * 0.53, new Point3d(x, 0, w * 0.5));
                }
            }
            else if (k == "RISER")
            {
                Add2DRect(tr, ms, -w * 0.5, -h * 0.5, w, h);
                Add2DLine(tr, ms, -w * 0.5, -h * 0.5, w * 0.5, h * 0.5);
                AddBox3D(tr, ms, w, h, l, new Point3d(0, 0, l * 0.5));
                AddBox3D(tr, ms, w + 50, h + 50, 25, new Point3d(0, 0, 12.5));
                AddBox3D(tr, ms, w + 50, h + 50, 25, new Point3d(0, 0, l - 12.5));
            }
            else if (k == "ELBOW90_RECT" || k == "ELBOW45_RECT")
            {
                double angRad = (s.Param > 0 ? s.Param : 90.0) * Math.PI / 180.0;
                double rCtr = w;
                // 2D Arcs
                Add2DArc(tr, ms, new Point3d(0, rCtr, 0), rCtr - w * 0.5, -Math.PI * 0.5, -Math.PI * 0.5 + angRad);
                Add2DArc(tr, ms, new Point3d(0, rCtr, 0), rCtr + w * 0.5, -Math.PI * 0.5, -Math.PI * 0.5 + angRad);
                Add2DLine(tr, ms, 0, -w * 0.5, 0, w * 0.5);
                // 3D Segmented Smooth Elbow (8 đốt khối 3D khít nhau, 100% ổn định mọi phiên bản AutoCAD)
                BuildSegmentedHorizontalElbow3D(tr, ms, w, h, rCtr, angRad, false);
            }
            else if (k == "ELBOW90_VANE")
            {
                // CO VUÔNG 90° CÓ LÁ HƯỚNG DÒNG (SMACNA RE3): L = L' = 100mm, góc trong/ngoài vuông sắc + 3..9 lá cong 45°
                double th = 100.0;
                double hw = w * 0.5;
                double sb = th + hw;
                // 2D Shopdrawing (Layer 0)
                Add2DLine(tr, ms, 0, hw, th, hw);
                Add2DLine(tr, ms, th, hw, th, sb);
                Add2DLine(tr, ms, 0, -hw, th + w, -hw);
                Add2DLine(tr, ms, th + w, -hw, th + w, sb);
                Add2DLine(tr, ms, 0, -hw - 20, 0, hw + 20);
                Add2DLine(tr, ms, th - 20, sb, th + w + 20, sb);
                Add2DLine(tr, ms, th, hw, th + w, -hw);
                int vaneCount = Math.Max(3, Math.Min(9, (int)Math.Round(w / 90.0)));
                double rVane = Math.Max(32.0, Math.Min(72.0, (w / (vaneCount + 1.0)) * 0.92));
                double invS2 = 0.70710678;
                for (int vi = 1; vi <= vaneCount; vi++)
                {
                    double tk = (double)vi / (vaneCount + 1.0);
                    double mx = th + tk * w;
                    double my = hw - tk * w;
                    Add2DArc(tr, ms, new Point3d(mx - rVane * invS2, my + rVane * invS2, 0), rVane, -Math.PI * 0.5, 0.0);
                }
                // 3D Solid3d khối chữ L ép đùn chính xác + 2 bích TDC
                AddExtrudedPoly3D(tr, ms, new Point2d[]
                {
                    new Point2d(0, -hw),
                    new Point2d(th + w, -hw),
                    new Point2d(th + w, sb),
                    new Point2d(th, sb),
                    new Point2d(th, hw),
                    new Point2d(0, hw)
                }, h);
                AddBox3D(tr, ms, 20, w + 48, h + 48, new Point3d(10, 0, h * 0.5));
                AddBox3D(tr, ms, w + 48, 20, h + 48, new Point3d(sb, sb - 10, h * 0.5));
            }
            else if (k == "ELBOW90_ROUND" || k == "ELBOW45_ROUND")
            {
                double angRad = (s.Param > 0 ? s.Param : 90.0) * Math.PI / 180.0;
                double rCtr = w;
                Add2DArc(tr, ms, new Point3d(0, rCtr, 0), rCtr - w * 0.5, -Math.PI * 0.5, -Math.PI * 0.5 + angRad);
                Add2DArc(tr, ms, new Point3d(0, rCtr, 0), rCtr + w * 0.5, -Math.PI * 0.5, -Math.PI * 0.5 + angRad);
                BuildSegmentedHorizontalElbow3D(tr, ms, w, w, rCtr, angRad, true);
            }
            else if (k == "ELBOW_UP" || k == "ELBOW_DOWN")
            {
                double signZ = k == "ELBOW_UP" ? 1.0 : -1.0;
                double rCtr = h;
                Add2DRect(tr, ms, 0, -w * 0.5, h * 1.5, w);
                Add2DLine(tr, ms, h * 0.5, -w * 0.5, h * 0.5, w * 0.5);
                int segs = 6;
                for (int i = 0; i < segs; i++)
                {
                    double aMid = (i + 0.5) * (Math.PI * 0.5) / segs;
                    double dLen = (rCtr * Math.PI * 0.5 / segs) * 1.18;
                    double cx = rCtr * Math.Sin(aMid);
                    double cz = h * 0.5 + signZ * (rCtr - rCtr * Math.Cos(aMid));
                    Solid3d seg = new Solid3d();
                    seg.CreateBox(dLen, w, h);
                    seg.TransformBy(Matrix3d.Rotation(-signZ * aMid, Vector3d.YAxis, Point3d.Origin));
                    seg.TransformBy(Matrix3d.Displacement(new Vector3d(cx, 0, cz)));
                    AppendSolid3D(tr, ms, seg);
                }
            }
            else if (k == "REDUCER_SYM" || k == "REDUCER_LEFT" || k == "REDUCER_RIGHT" || k == "RECT2ROUND")
            {
                double yOff = k == "REDUCER_LEFT" ? 0.5 * (w - w2) : (k == "REDUCER_RIGHT" ? -0.5 * (w - w2) : 0.0);
                Add2DLine(tr, ms, 0, w * 0.5, l, yOff + w2 * 0.5);
                Add2DLine(tr, ms, 0, -w * 0.5, l, yOff - w2 * 0.5);
                Add2DLine(tr, ms, 0, -w * 0.5, 0, w * 0.5);
                Add2DLine(tr, ms, l, yOff - w2 * 0.5, l, yOff + w2 * 0.5);

                // 3D Côn thu ghép mượt 8 lát cắt (an toàn 100%, bám đúng đáy Z=0)
                int slices = 8;
                double sliceL = l / slices;
                for (int i = 0; i < slices; i++)
                {
                    double t = (i + 0.5) / slices;
                    double wi = w + (w2 - w) * t;
                    double hi = h + (h2 - h) * t;
                    double yi = yOff * t;
                    if (k == "RECT2ROUND" && i >= slices - 2)
                    {
                        AddCylX3D(tr, ms, sliceL * 1.05, wi * 0.5, wi * 0.5, new Point3d((i + 0.5) * sliceL, yi, hi * 0.5));
                    }
                    else
                    {
                        AddBox3D(tr, ms, sliceL * 1.02, wi, hi, new Point3d((i + 0.5) * sliceL, yi, hi * 0.5));
                    }
                }
            }
            else if (k == "REDUCER_ROUND")
            {
                Add2DLine(tr, ms, 0, w * 0.5, l, w2 * 0.5);
                Add2DLine(tr, ms, 0, -w * 0.5, l, -w2 * 0.5);
                AddCylX3D(tr, ms, l, w * 0.5, w2 * 0.5, new Point3d(l * 0.5, 0, Math.Max(w, w2) * 0.5));
            }
            else if (k == "RADTEE" || k == "SHOETAP" || k == "SHOETAP_RECT" || k == "SHOETAP_R2C" || k == "SHOETAP_VCD" || k == "SADDLE45_ROUND" || k == "SPININ_COLLAR" || k == "WYE45")
            {
                // 2D mặt bằng Gót giày / Cổ trích sạch đẹp chuẩn shopdrawing
                if (k == "SPININ_COLLAR")
                {
                    Add2DRect(tr, ms, -w * 0.5, 0, w, l);
                    Add2DLine(tr, ms, -w * 0.6, 0, w * 0.6, 0);
                    AddCylX3D(tr, ms, l, w * 0.5, w * 0.5, new Point3d(0, l * 0.5, w * 0.5));
                    AddBox3D(tr, ms, w + 40, 16, w + 40, new Point3d(0, 8, w * 0.5));
                }
                else if (k == "SHOETAP_R2C" || k == "SHOETAP_VCD" || k == "SADDLE45_ROUND")
                {
                    // Chuẩn bản vẽ kỹ thuật BKVN: cổ bám ống 50mm -> thân vát 45° -> cổ tròn 50mm + 2 gân Duct Beads
                    double colB = Math.Min(50.0, l * 0.22);
                    double colO = Math.Min(55.0, l * 0.26);
                    double slopeL = Math.Max(60.0, l - colB - colO);
                    double xMin = -w * 0.5 - slopeL;
                    double xMax = w * 0.5;

                    // 2D mặt bằng chuẩn BKVN (cổ 50 + vát 45° + cổ 50 + 2 vạch gân Duct Beads)
                    Add2DLine(tr, ms, xMin, 0, xMax, 0);
                    Add2DLine(tr, ms, xMin, 0, xMin, colB);
                    Add2DLine(tr, ms, xMin, colB, -w * 0.5, l - colO);
                    Add2DLine(tr, ms, -w * 0.5, l - colO, -w * 0.5, l);
                    Add2DLine(tr, ms, xMax, 0, xMax, l);
                    Add2DLine(tr, ms, -w * 0.5, l, xMax, l);
                    Add2DLine(tr, ms, xMin, colB, xMax, colB);
                    Add2DLine(tr, ms, -w * 0.5, l - colO, xMax, l - colO);
                    // 2 vạch gân tăng cứng Duct Beads trên cổ tròn
                    Add2DLine(tr, ms, -w * 0.5 - 6, l - colO * 0.45, xMax + 6, l - colO * 0.45);
                    Add2DLine(tr, ms, -w * 0.5 - 6, l - colO * 0.20, xMax + 6, l - colO * 0.20);

                    // Khối 3D Solid3d chuẩn BKVN
                    AddExtrudedPoly3D(tr, ms, new Point2d[]
                    {
                        new Point2d(xMin, 0), new Point2d(xMax, 0),
                        new Point2d(xMax, l - colO), new Point2d(-w * 0.5, l - colO),
                        new Point2d(xMin, colB)
                    }, h);
                    Solid3d col = new Solid3d();
                    col.CreateFrustum(colO, w * 0.5, w * 0.5, w * 0.5);
                    col.TransformBy(Matrix3d.Rotation(-Math.PI * 0.5, Vector3d.XAxis, Point3d.Origin));
                    col.TransformBy(Matrix3d.Displacement(new Vector3d(0, l - colO * 0.5, h * 0.5)));
                    AppendSolid3D(tr, ms, col);
                    if (k == "SHOETAP_VCD")
                    {
                        AddBox3D(tr, ms, 110, 24, 24, new Point3d(w * 0.5 + 55, l - colO * 0.5, h * 0.5));
                    }
                }
                else
                {
                    if (k == "SHOETAP" || k == "SHOETAP_RECT")
                    {
                        // Chuẩn bản vẽ kỹ thuật BKVN: cổ 50mm -> vát 45° -> cổ 50mm
                        double colB = Math.Min(50.0, l * 0.22);
                        double colO = Math.Min(50.0, l * 0.24);
                        double slopeL = Math.Max(60.0, l - colB - colO);
                        double xMin = -w * 0.5 - slopeL;
                        double xMax = w * 0.5;

                        Add2DLine(tr, ms, xMin, 0, xMax, 0);
                        Add2DLine(tr, ms, xMin, 0, xMin, colB);
                        Add2DLine(tr, ms, xMin, colB, -w * 0.5, l - colO);
                        Add2DLine(tr, ms, -w * 0.5, l - colO, -w * 0.5, l);
                        Add2DLine(tr, ms, xMax, 0, xMax, l);
                        Add2DLine(tr, ms, -w * 0.5, l, xMax, l);
                        Add2DLine(tr, ms, xMin, colB, xMax, colB);
                        Add2DLine(tr, ms, -w * 0.5, l - colO, xMax, l - colO);

                        AddExtrudedPoly3D(tr, ms, new Point2d[]
                        {
                            new Point2d(xMin, 0), new Point2d(xMax, 0),
                            new Point2d(xMax, l), new Point2d(-w * 0.5, l),
                            new Point2d(-w * 0.5, l - colO), new Point2d(xMin, colB)
                        }, h);
                        AddBox3D(tr, ms, w + 40, 20, h + 40, new Point3d(0, l - 10, h * 0.5));
                    }
                    else
                    {
                        Add2DRect(tr, ms, -w * 0.5, 0, w, l);
                        AddBox3D(tr, ms, w, l, h, new Point3d(0, l * 0.5, h * 0.5));
                        AddBox3D(tr, ms, w + 40, 25, h + 40, new Point3d(0, l - 12.5, h * 0.5));
                    }
                }
            }
            else if (k == "CROSS")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                Add2DRect(tr, ms, -w * 0.5, -l * 0.5, w, l);
                AddBox3D(tr, ms, l, w, h, new Point3d(0, 0, h * 0.5));
                AddBox3D(tr, ms, w, l, h, new Point3d(0, 0, h * 0.5));
            }
            else if (k == "OFFSET_Z")
            {
                double off = s.Param > 0 ? s.Param : 300.0;
                Add2DRect(tr, ms, 0, -w * 0.5, l * 0.25, w);
                Add2DRect(tr, ms, l * 0.75, off - w * 0.5, l * 0.25, w);
                int slices = 6;
                for (int i = 0; i < slices; i++)
                {
                    double t = (i + 0.5) / slices;
                    AddBox3D(tr, ms, l / slices * 1.1, w, h, new Point3d(l * t, off * t, h * 0.5));
                }
            }
            else if (k == "ENDCAP")
            {
                Add2DRect(tr, ms, 0, -w * 0.5, l, w);
                AddBox3D(tr, ms, l, w + 20, h + 20, new Point3d(l * 0.5, 0, h * 0.5));
            }
            else if (k == "VCD_RECT" || k == "FD" || k == "MFD" || k == "RND" || k == "CANVAS")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                Add2DLine(tr, ms, -l * 0.5, -w * 0.5, l * 0.5, w * 0.5);
                AddBox3D(tr, ms, l, w + 30, h + 30, new Point3d(0, 0, h * 0.5));
                if (k == "VCD_RECT")
                {
                    // Tay gạt VCD bên hông
                    AddBox3D(tr, ms, 30, 120, 30, new Point3d(0, w * 0.5 + 75, h * 0.5));
                }
                else if (k == "MFD" || k == "FD")
                {
                    // Hộp cơ cấu / Motor Actuator bên hông
                    AddBox3D(tr, ms, 140, 110, 180, new Point3d(0, w * 0.5 + 70, h * 0.5));
                }
            }
            else if (k == "VCD_ROUND")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                AddCylX3D(tr, ms, l, w * 0.5 + 10, w * 0.5 + 10, new Point3d(0, 0, w * 0.5));
                AddBox3D(tr, ms, 25, 110, 25, new Point3d(0, w * 0.5 + 65, w * 0.5));
            }
            else if (k == "VAV")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                AddBox3D(tr, ms, l * 0.7, w, h, new Point3d(0, 0, h * 0.5));
                AddCylX3D(tr, ms, l * 0.3, w2 * 0.5, w2 * 0.5, new Point3d(-l * 0.45, 0, h * 0.5));
                AddBox3D(tr, ms, 140, 80, 140, new Point3d(0, w * 0.5 + 45, h * 0.5));
            }
            else if (k == "SILENCER")
            {
                Add2DRect(tr, ms, 0, -w * 0.5, l, w);
                Add2DLine(tr, ms, 0, 0, l, 0);
                AddBox3D(tr, ms, l, w + 40, h + 40, new Point3d(l * 0.5, 0, h * 0.5));
            }
            else if (k == "HEPA")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                AddBox3D(tr, ms, l, w, h, new Point3d(0, 0, h * 0.5));
                AddCylZ3D(tr, ms, 120, w2 * 0.5, new Point3d(0, 0, h + 60));
            }
            else if (k == "FAN_AXIAL" || k == "FAN_JET")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                Add2DLine(tr, ms, -l * 0.5, -w * 0.5, l * 0.5, w * 0.5);
                Add2DLine(tr, ms, -l * 0.5, w * 0.5, l * 0.5, -w * 0.5);
                // Thân quạt trụ tròn + 2 bích + hộp đấu dây trên đỉnh + chân đế
                AddCylX3D(tr, ms, l, w * 0.5, w * 0.5, new Point3d(0, 0, w * 0.5));
                AddCylX3D(tr, ms, 25, w * 0.58, w * 0.58, new Point3d(-l * 0.5 + 12.5, 0, w * 0.5));
                AddCylX3D(tr, ms, 25, w * 0.58, w * 0.58, new Point3d(l * 0.5 - 12.5, 0, w * 0.5));
                AddBox3D(tr, ms, 140, 120, 90, new Point3d(0, 0, w + 45));
                AddBox3D(tr, ms, l * 0.7, w * 0.85, 35, new Point3d(0, 0, 17.5));
            }
            else if (k == "FAN_INLINE" || k == "FCU" || k == "AHU" || k == "ERV")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                Add2DLine(tr, ms, -l * 0.5, -w * 0.5, l * 0.5, w * 0.5);
                // Thân hộp thiết bị + 2 cổ bích cấp/hồi
                AddBox3D(tr, ms, l, w, h, new Point3d(0, 0, h * 0.5));
                AddBox3D(tr, ms, 120, w * 0.7, h * 0.7, new Point3d(l * 0.5 + 60, 0, h * 0.5));
                AddBox3D(tr, ms, 120, w * 0.7, h * 0.7, new Point3d(-l * 0.5 - 60, 0, h * 0.5));
            }
            else if (k == "FAN_CENT")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                Add2DCircle(tr, ms, new Point3d(0, 0, 0), w * 0.4);
                // Bệ quạt + Vỏ xoắn ốc + Motor rời
                AddBox3D(tr, ms, l, w, 80, new Point3d(0, 0, 40));
                AddCylX3D(tr, ms, w * 0.45, h * 0.42, h * 0.42, new Point3d(0, -w * 0.12, 80 + h * 0.42));
                AddCylX3D(tr, ms, w * 0.35, h * 0.22, h * 0.22, new Point3d(0, w * 0.30, 80 + h * 0.25));
            }
            else if (k == "FAN_ROOF")
            {
                Add2DCircle(tr, ms, Point3d.Origin, w * 0.5);
                Add2DCircle(tr, ms, Point3d.Origin, w2 * 0.5);
                AddBox3D(tr, ms, w2, w2, h * 0.45, new Point3d(0, 0, h * 0.225));
                AddCylZ3D(tr, ms, h * 0.55, w * 0.5, new Point3d(0, 0, h * 0.45 + h * 0.275));
            }
            else if (k == "FAN_WALL" || k == "LOUVER")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                AddBox3D(tr, ms, l, w, h, new Point3d(0, 0, h * 0.5));
                // Các nan chắn mưa 3D
                int blades = Math.Max(3, (int)(h / 120.0));
                for (int i = 1; i < blades; i++)
                {
                    AddBox3D(tr, ms, l * 0.7, w - 40, 15, new Point3d(0, 0, h * i / blades));
                }
            }
            else if (k == "AIR_CURTAIN")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                AddBox3D(tr, ms, l, w, h, new Point3d(0, 0, h * 0.5));
            }
            else if (k == "DIFF_SQ" || k == "DIFF_SLOT" || k == "GRILLE")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                if (k == "DIFF_SQ")
                {
                    Add2DLine(tr, ms, -l * 0.5, -w * 0.5, l * 0.5, w * 0.5);
                    Add2DLine(tr, ms, -l * 0.5, w * 0.5, l * 0.5, -w * 0.5);
                }
                else if (k == "DIFF_SLOT")
                {
                    Add2DLine(tr, ms, -l * 0.5, w * 0.2, l * 0.5, w * 0.2);
                    Add2DLine(tr, ms, -l * 0.5, -w * 0.2, l * 0.5, -w * 0.2);
                }
                // Mặt miệng gió + Hộp Plenum phía trên + Cổ tròn
                AddBox3D(tr, ms, l, w, 30, new Point3d(0, 0, 15));
                AddBox3D(tr, ms, l * 0.88, w * 0.88, h - 30, new Point3d(0, 0, 30 + (h - 30) * 0.5));
                AddCylZ3D(tr, ms, 90, w2 * 0.5, new Point3d(0, 0, h + 45));
            }
            else if (k == "DIFF_ROUND" || k == "JET_NOZZLE")
            {
                Add2DCircle(tr, ms, Point3d.Origin, w * 0.5);
                AddCylZ3D(tr, ms, 35, w * 0.5, new Point3d(0, 0, 17.5));
                AddCylZ3D(tr, ms, h - 35, w2 * 0.5, new Point3d(0, 0, 35 + (h - 35) * 0.5));
            }
            else if (k == "PLENUM_MULTI")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                AddBox3D(tr, ms, l, w, h, new Point3d(0, 0, h * 0.5));
                int cols = Math.Max(2, (int)h2);
                for (int i = 0; i < cols; i++)
                {
                    double y = -w * 0.5 + w * (i + 0.5) / cols;
                    AddCylX3D(tr, ms, 100, w2 * 0.5, w2 * 0.5, new Point3d(l * 0.5 + 50, y, h * 0.5));
                }
            }
            else if (k == "KITCHEN_HOOD")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                AddBox3D(tr, ms, l, w, 180, new Point3d(0, 0, 90));
                AddBox3D(tr, ms, l * 0.72, w * 0.72, 220, new Point3d(0, 0, 290));
                AddBox3D(tr, ms, w2, h2, 160, new Point3d(0, 0, 480));
            }
            else if (k == "HANGER_SINGLE" || k == "HANGER_DOUBLE")
            {
                Add2DLine(tr, ms, 0, -w * 0.5, 0, w * 0.5);
                // Thanh Unistrut đáy + 2 ty ren đứng
                AddBox3D(tr, ms, 41, w, 41, new Point3d(0, 0, -20.5));
                AddCylZ3D(tr, ms, h, 6, new Point3d(0, -w * 0.5 + 30, h * 0.5 - 40));
                AddCylZ3D(tr, ms, h, 6, new Point3d(0, w * 0.5 - 30, h * 0.5 - 40));
                if (k == "HANGER_DOUBLE")
                {
                    AddBox3D(tr, ms, 41, w, 41, new Point3d(0, 0, h2));
                }
            }
            else if (k == "RISER_CLAMP" || k == "ACCESS_DOOR")
            {
                Add2DRect(tr, ms, -l * 0.5, -w * 0.5, l, w);
                AddBox3D(tr, ms, l, w, h, new Point3d(0, 0, h * 0.5));
            }
        }

        private static void BuildSegmentedHorizontalElbow3D(Transaction tr, BlockTableRecord ms, double w, double h, double rCtr, double angRad, bool isRound)
        {
            int segs = Math.Max(5, (int)Math.Round(angRad / (Math.PI / 12.0)));
            double dAng = angRad / segs;
            double segLen = rCtr * dAng * 1.18;
            for (int i = 0; i < segs; i++)
            {
                double aMid = -Math.PI * 0.5 + (i + 0.5) * dAng;
                double cx = rCtr * Math.Cos(aMid);
                double cy = rCtr + rCtr * Math.Sin(aMid);
                double tangentRot = aMid + Math.PI * 0.5;
                Solid3d seg = new Solid3d();
                if (isRound)
                {
                    seg.CreateFrustum(segLen, w * 0.5, w * 0.5, w * 0.5);
                    seg.TransformBy(Matrix3d.Rotation(Math.PI * 0.5, Vector3d.YAxis, Point3d.Origin));
                }
                else
                {
                    seg.CreateBox(segLen, w, h);
                }
                seg.TransformBy(Matrix3d.Rotation(tangentRot, Vector3d.ZAxis, Point3d.Origin));
                seg.TransformBy(Matrix3d.Displacement(new Vector3d(cx, cy, h * 0.5)));
                AppendSolid3D(tr, ms, seg);
            }
        }

        private static void AddBox3D(Transaction tr, BlockTableRecord ms, double xLen, double yLen, double zLen, Point3d center)
        {
            if (xLen < 1.0 || yLen < 1.0 || zLen < 1.0) return;
            Solid3d s = new Solid3d();
            s.CreateBox(xLen, yLen, zLen);
            s.TransformBy(Matrix3d.Displacement(center - Point3d.Origin));
            AppendSolid3D(tr, ms, s);
        }

        private static void AddExtrudedPoly3D(Transaction tr, BlockTableRecord ms, Point2d[] pts, double heightZ)
        {
            if (pts == null || pts.Length < 3 || heightZ < 1.0) return;
            using (Polyline pl = new Polyline(pts.Length))
            {
                for (int i = 0; i < pts.Length; i++) pl.AddVertexAt(i, pts[i], 0, 0, 0);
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
                            AppendSolid3D(tr, ms, s);
                        }
                    }
                    for (int i = 1; i < regs.Count; i++) { if (regs[i] != null) regs[i].Dispose(); }
                }
            }
        }

        private static void AddCylX3D(Transaction tr, BlockTableRecord ms, double lenX, double r1, double r2, Point3d center)
        {
            if (lenX < 1.0 || r1 < 1.0 || r2 < 1.0) return;
            Solid3d s = new Solid3d();
            s.CreateFrustum(lenX, r1, r1, r2);
            s.TransformBy(Matrix3d.Rotation(Math.PI * 0.5, Vector3d.YAxis, Point3d.Origin));
            s.TransformBy(Matrix3d.Displacement(center - Point3d.Origin));
            AppendSolid3D(tr, ms, s);
        }

        private static void AddCylZ3D(Transaction tr, BlockTableRecord ms, double hZ, double r, Point3d center)
        {
            if (hZ < 1.0 || r < 1.0) return;
            Solid3d s = new Solid3d();
            s.CreateFrustum(hZ, r, r, r);
            s.TransformBy(Matrix3d.Displacement(center - Point3d.Origin));
            AppendSolid3D(tr, ms, s);
        }

        private static void AppendSolid3D(Transaction tr, BlockTableRecord ms, Solid3d s)
        {
            ms.AppendEntity(s);
            tr.AddNewlyCreatedDBObject(s, true);
            s.Layer = Layer3D;
            s.Color = Color.FromColorIndex(ColorMethod.ByBlock, 0);
        }

        private static void Add2DLine(Transaction tr, BlockTableRecord ms, double x1, double y1, double x2, double y2)
        {
            Line ln = new Line(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0));
            ms.AppendEntity(ln);
            tr.AddNewlyCreatedDBObject(ln, true);
            ln.Layer = "0";
            ln.Color = Color.FromColorIndex(ColorMethod.ByBlock, 0);
        }

        private static void Add2DRect(Transaction tr, BlockTableRecord ms, double x, double y, double dx, double dy)
        {
            Polyline pl = new Polyline(4);
            pl.AddVertexAt(0, new Point2d(x, y), 0, 0, 0);
            pl.AddVertexAt(1, new Point2d(x + dx, y), 0, 0, 0);
            pl.AddVertexAt(2, new Point2d(x + dx, y + dy), 0, 0, 0);
            pl.AddVertexAt(3, new Point2d(x, y + dy), 0, 0, 0);
            pl.Closed = true;
            ms.AppendEntity(pl);
            tr.AddNewlyCreatedDBObject(pl, true);
            pl.Layer = "0";
            pl.Color = Color.FromColorIndex(ColorMethod.ByBlock, 0);
        }

        private static void Add2DCircle(Transaction tr, BlockTableRecord ms, Point3d ctr, double r)
        {
            Circle c = new Circle(ctr, Vector3d.ZAxis, r);
            ms.AppendEntity(c);
            tr.AddNewlyCreatedDBObject(c, true);
            c.Layer = "0";
            c.Color = Color.FromColorIndex(ColorMethod.ByBlock, 0);
        }

        private static void Add2DArc(Transaction tr, BlockTableRecord ms, Point3d ctr, double r, double a0, double a1)
        {
            Arc arc = new Arc(ctr, r, a0, a1);
            ms.AppendEntity(arc);
            tr.AddNewlyCreatedDBObject(arc, true);
            arc.Layer = "0";
            arc.Color = Color.FromColorIndex(ColorMethod.ByBlock, 0);
        }

        private static void WriteCatalogIndexJson(string root, List<Duct3DBlockSpec> catalog)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendFormat("  \"total\": {0},\n", catalog.Count);
            sb.AppendLine("  \"blocks\": [");
            for (int i = 0; i < catalog.Count; i++)
            {
                Duct3DBlockSpec s = catalog[i];
                sb.AppendFormat(CultureInfo.InvariantCulture,
                    "    {{\"name\":\"{0}\",\"folder\":\"{1}\",\"category\":\"{2}\",\"kind\":\"{3}\",\"w\":{4:0},\"h\":{5:0},\"l\":{6:0},\"desc\":\"{7}\"}}{8}\n",
                    s.BlockName, s.SubFolder, s.Category, s.Kind, s.W, s.H, s.L,
                    (s.Description ?? "").Replace("\"", "'"),
                    i < catalog.Count - 1 ? "," : "");
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            File.WriteAllText(Path.Combine(root, "NTT_3D_HVAC_Catalog.json"), sb.ToString(), new UTF8Encoding(true));
        }

        #endregion
    }
}
