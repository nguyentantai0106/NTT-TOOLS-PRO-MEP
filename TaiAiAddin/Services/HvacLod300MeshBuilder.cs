using System;
using System.Collections.Generic;
using System.Linq;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Xây dựng mô hình lắp ghép 3D đa vật liệu LOD 300 (List&lt;Lod300Part&gt;, đơn vị mét)
    /// cho toàn bộ 464 Block HVAC NTT-3D-*.
    /// Dùng chung cho cả Viewport3D xoay 360° trong QuickBlockSearchDialog và WebGL BIM 3D MEP STUDIO.
    /// </summary>
    public static class HvacLod300MeshBuilder
    {
        private const string ColGalv = "#CBD5E1";     // Tôn mạ kẽm sáng
        private const string ColFlange = "#94A3B8";   // Bích TDC / thép mạ
        private const string ColDarkMetal = "#475569";// Khung thép / chân đế / hộp đấu dây
        private const string ColFanBody = "#38BDF8";  // Thân quạt sơn xanh công nghiệp
        private const string ColMotor = "#F59E0B";    // Motor / Actuator màu cam kỹ thuật
        private const string ColRedHandle = "#EF4444";// Tay gạt van / nút chặn lửa
        private const string ColWhiteDiff = "#F1F5F9";// Miệng gió sơn tĩnh điện trắng
        private const string ColPlenum = "#64748B";   // Hộp gió Plenum

        public static Duct3DBlockSpec FindSpecByBlockName(string blockName)
        {
            if (string.IsNullOrEmpty(blockName)) return null;
            List<Duct3DBlockSpec> cat = Duct3DBlockLibraryService.GetCatalog();
            for (int i = 0; i < cat.Count; i++)
            {
                if (string.Equals(cat[i].BlockName, blockName, StringComparison.OrdinalIgnoreCase))
                    return cat[i];
            }
            return null;
        }

        public static List<Lod300Part> BuildPartsByBlockName(string blockName)
        {
            if (string.IsNullOrEmpty(blockName)) return null;
            string up = blockName.ToUpperInvariant();
            if (up.StartsWith("NTT-3D-CANVAS-"))
            {
                return BuildFcuCanvasParts(up);
            }
            if (up.StartsWith("NTT-3D-SPLENUM-"))
            {
                return BuildFcuSupplyPlenumParts(up);
            }
            if (up.StartsWith("NTT-3D-PLENUM-"))
            {
                return BuildFcuPlenumParts(up);
            }
            Duct3DBlockSpec spec = FindSpecByBlockName(blockName);
            if (spec == null) return null;
            return BuildParts(spec);
        }

        private static List<Lod300Part> BuildFcuCanvasParts(string bUpper)
        {
            // Format: NTT-3D-CANVAS-{W}X{H}-L{L}
            double wMm = 800.0, hMm = 200.0, lMm = 150.0;
            try
            {
                string[] tok = bUpper.Split('-');
                for (int i = 0; i < tok.Length; i++)
                {
                    if (tok[i].Contains("X"))
                    {
                        string[] wh = tok[i].Split('X');
                        double tw, th;
                        if (wh.Length >= 2 &&
                            double.TryParse(wh[0], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out tw) &&
                            double.TryParse(wh[1], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out th))
                        {
                            wMm = tw; hMm = th;
                        }
                    }
                    else if (tok[i].StartsWith("L") && tok[i].Length > 1)
                    {
                        double tl;
                        if (double.TryParse(tok[i].Substring(1), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out tl))
                            lMm = tl;
                    }
                }
            }
            catch { }

            double w = Math.Max(0.10, wMm / 1000.0);
            double h = Math.Max(0.08, hMm / 1000.0);
            double l = Math.Max(0.08, lMm / 1000.0);
            double flThk = 0.022;
            double flExt = 0.025;

            List<Lod300Part> parts = new List<Lod300Part>();
            // 2 khung bích TDC đầu vào & đầu ra
            AddBox(parts, flThk * 0.5, 0.0, h * 0.5, flThk, w + flExt * 2.0, h + flExt * 2.0, ColFlange);
            AddBox(parts, l - flThk * 0.5, 0.0, h * 0.5, flThk, w + flExt * 2.0, h + flExt * 2.0, ColFlange);
            // Thân vải bạt chống cháy xám đen + 2 nếp gấp gân giữa
            double midL = Math.Max(0.03, l - flThk * 2.0);
            AddBox(parts, l * 0.5, 0.0, h * 0.5, midL, Math.Max(0.04, w - 0.016), Math.Max(0.04, h - 0.016), "#334155");
            AddBox(parts, l * 0.38, 0.0, h * 0.5, 0.014, w + 0.006, h + 0.006, "#1E293B");
            AddBox(parts, l * 0.62, 0.0, h * 0.5, 0.014, w + 0.006, h + 0.006, "#1E293B");
            return parts;
        }

        private static List<Lod300Part> BuildFcuSupplyPlenumParts(string bUpper)
        {
            // Format: NTT-3D-SPLENUM-{W}X{H}-D{D}-O{OW}X{OH}
            double wMm = 1100.0, hMm = 250.0, dMm = 320.0, owMm = 500.0, ohMm = 250.0;
            try
            {
                string[] tok = bUpper.Split('-');
                for (int i = 0; i < tok.Length; i++)
                {
                    if (tok[i].StartsWith("O") && tok[i].Contains("X"))
                    {
                        string[] owh = tok[i].Substring(1).Split('X');
                        double tow, toh;
                        if (owh.Length >= 2 &&
                            double.TryParse(owh[0], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out tow) &&
                            double.TryParse(owh[1], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out toh))
                        {
                            owMm = tow; ohMm = toh;
                        }
                    }
                    else if (tok[i].Contains("X"))
                    {
                        string[] wh = tok[i].Split('X');
                        double tw, th;
                        if (wh.Length >= 2 &&
                            double.TryParse(wh[0], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out tw) &&
                            double.TryParse(wh[1], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out th))
                        {
                            wMm = tw; hMm = th;
                        }
                    }
                    else if (tok[i].StartsWith("D") && tok[i].Length > 1)
                    {
                        double td;
                        if (double.TryParse(tok[i].Substring(1), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out td))
                            dMm = td;
                    }
                }
            }
            catch { }

            double w = Math.Max(0.25, wMm / 1000.0);
            double h = Math.Max(0.14, hMm / 1000.0);
            double dep = Math.Max(0.18, dMm / 1000.0);
            double ow = Math.Max(0.15, Math.Min(w, owMm / 1000.0));
            double oh = Math.Max(0.12, Math.Min(h, ohMm / 1000.0));
            double collarL = 0.045;
            double bodyDep = Math.Max(0.14, dep - collarL);
            double yShift = 0.0;
            if (bUpper.EndsWith("-L")) yShift = 0.5 * (w - ow);
            else if (bUpper.EndsWith("-R")) yShift = -0.5 * (w - ow);

            List<Lod300Part> parts = new List<Lod300Part>();
            AddBox(parts, bodyDep * 0.5, 0.0, h * 0.5, bodyDep, w, h, ColGalv);
            AddBox(parts, 0.012, 0.0, h * 0.5, 0.024, w + 0.045, h + 0.045, ColFlange);
            AddBox(parts, bodyDep + collarL * 0.5, yShift, h * 0.5, collarL, ow, oh, ColGalv);
            AddBox(parts, dep - 0.011, yShift, h * 0.5, 0.022, ow + 0.045, oh + 0.045, ColFlange);
            return parts;
        }

        private static List<Lod300Part> BuildFcuPlenumParts(string bUpper)
        {
            // Format: NTT-3D-PLENUM-{W}X{H}-D{D}-FA{FA}
            double wMm = 900.0, hMm = 220.0, dMm = 300.0, faMm = 150.0;
            try
            {
                string[] tok = bUpper.Split('-');
                for (int i = 0; i < tok.Length; i++)
                {
                    if (tok[i].Contains("X"))
                    {
                        string[] wh = tok[i].Split('X');
                        double tw, th;
                        if (wh.Length >= 2 &&
                            double.TryParse(wh[0], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out tw) &&
                            double.TryParse(wh[1], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out th))
                        {
                            wMm = tw; hMm = th;
                        }
                    }
                    else if (tok[i].StartsWith("D") && tok[i].Length > 1)
                    {
                        double td;
                        if (double.TryParse(tok[i].Substring(1), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out td))
                            dMm = td;
                    }
                    else if (tok[i].StartsWith("FA") && tok[i].Length > 2)
                    {
                        double tfa;
                        if (double.TryParse(tok[i].Substring(2), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out tfa))
                            faMm = tfa;
                    }
                }
            }
            catch { }

            bool isCompact = bUpper.Contains("COMPACT");
            double w = Math.Max(0.25, wMm / 1000.0);
            double h = Math.Max(0.12, hMm / 1000.0);
            double dep = Math.Max(0.16, dMm / 1000.0);
            double fa = (!isCompact && faMm > 10.0) ? Math.Min(faMm / 1000.0, h - 0.02) : 0.0;
            double rearW = Math.Max(0.20, w * 0.55);
            double rearH = Math.Max(0.12, h * 0.78);
            double rearL = 0.060;

            List<Lod300Part> parts = new List<Lod300Part>();
            // Thân hộp Plenum hồi (tôn -> Studio tự tô màu cam hệ RA) + Bích TDC nối cổ FCU
            AddBox(parts, dep * 0.5, 0.0, h * 0.5, dep, w, h, ColGalv);
            AddBox(parts, 0.012, 0.0, h * 0.5, 0.024, w + 0.04, h + 0.04, ColFlange);
            // Miệng hồi đáy tối màu
            AddBox(parts, dep * 0.5, 0.0, -0.003, dep * 0.65, w * 0.72, 0.006, "#1E293B");
            if (!isCompact)
            {
                // Cổ nối hồi phía sau + lòng miệng gió
                AddBox(parts, dep + rearL * 0.5, 0.0, h * 0.5, rearL, rearW, rearH, ColGalv);
                AddBox(parts, dep + rearL + 0.004, 0.0, h * 0.5, 0.008, rearW + 0.036, rearH + 0.036, ColFlange);
                AddBox(parts, dep + rearL + 0.008, 0.0, h * 0.5, 0.004, rearW - 0.02, rearH - 0.02, "#0F172A");
                // Cổ gió tươi Ø150 bên hông +Y (= phía -X của FCU, né hộp điện) màu xanh lá FAD
                if (fa > 0.02)
                {
                    AddCyl(parts, dep * 0.5, w * 0.5, h * 0.5, dep * 0.5, w * 0.5 + 0.070, h * 0.5, fa * 0.5, "#00E676", 16);
                    AddCyl(parts, dep * 0.5, w * 0.5 + 0.056, h * 0.5, dep * 0.5, w * 0.5 + 0.068, h * 0.5, fa * 0.54, ColFlange, 16);
                }
            }
            return parts;
        }

        public static List<Lod300Part> BuildParts(Duct3DBlockSpec s)
        {
            if (s == null) return null;
            List<Lod300Part> parts = new List<Lod300Part>();

            double w = Math.Max(0.05, s.W / 1000.0);
            double h = Math.Max(0.05, s.H / 1000.0);
            double l = Math.Max(0.03, s.L / 1000.0);
            double w2 = s.W2 > 0 ? s.W2 / 1000.0 : w;
            double h2 = s.H2 > 0 ? s.H2 / 1000.0 : h;
            string k = (s.Kind ?? "").ToUpperInvariant();

            if (k == "RECT_TDC" || k == "RECT_C")
            {
                AddBox(parts, 0, 0, h * 0.5, l, w, h, ColGalv);
                double fl = k == "RECT_TDC" ? 0.03 : 0.015;
                AddBox(parts, -l * 0.5 + 0.012, 0, h * 0.5, 0.025, w + fl * 2, h + fl * 2, ColFlange);
                AddBox(parts, l * 0.5 - 0.012, 0, h * 0.5, 0.025, w + fl * 2, h + fl * 2, ColFlange);
            }
            else if (k == "ROUND_SPIRAL" || k == "FLEX_3D")
            {
                AddCyl(parts, -l * 0.5, 0, w * 0.5, l * 0.5, 0, w * 0.5, w * 0.5, k == "FLEX_3D" ? ColPlenum : ColGalv, 18);
                if (k == "FLEX_3D")
                {
                    for (double x = -l * 0.45; x <= l * 0.45; x += 0.08)
                        AddCyl(parts, x - 0.01, 0, w * 0.5, x + 0.01, 0, w * 0.5, w * 0.54, ColFlange, 16);
                }
            }
            else if (k == "RISER")
            {
                double hShow = Math.Min(l, 2.4);
                AddBox(parts, 0, 0, hShow * 0.5, w, h, hShow, ColGalv);
                AddBox(parts, 0, 0, 0.02, w + 0.06, h + 0.06, 0.04, ColFlange);
                AddBox(parts, 0, 0, hShow - 0.02, w + 0.06, h + 0.06, 0.04, ColFlange);
            }
            else if (k == "ELBOW90_RECT" || k == "ELBOW45_RECT" || k == "ELBOW90_ROUND" || k == "ELBOW45_ROUND")
            {
                double angRad = (s.Param > 0 ? s.Param : 90.0) * Math.PI / 180.0;
                double rCtr = w;
                bool isRnd = k.Contains("ROUND");
                int segs = 6;
                for (int i = 0; i < segs; i++)
                {
                    double a0 = -Math.PI * 0.5 + angRad * i / segs;
                    double a1 = -Math.PI * 0.5 + angRad * (i + 1) / segs;
                    double x0 = rCtr * Math.Cos(a0), y0 = rCtr + rCtr * Math.Sin(a0);
                    double x1 = rCtr * Math.Cos(a1), y1 = rCtr + rCtr * Math.Sin(a1);
                    if (isRnd)
                        AddCyl(parts, x0, y0, w * 0.5, x1, y1, w * 0.5, w * 0.5, ColGalv, 16);
                    else
                        AddBox(parts, 0.5 * (x0 + x1), 0.5 * (y0 + y1), h * 0.5, w * 0.42, w * 0.42, h, ColGalv);
                }
                AddBox(parts, 0, 0, h * 0.5, 0.03, w + 0.05, h + 0.05, ColFlange);
            }
            else if (k == "ELBOW90_VANE")
            {
                // Co vuông 90° có lá hướng dòng (L = L' = 0.10m)
                double th = 0.10;
                double sb = th + w * 0.5;
                AddBox(parts, (th + w) * 0.5, 0, h * 0.5, th + w, w, h, ColGalv);
                AddBox(parts, sb, (w * 0.5 + sb) * 0.5, h * 0.5, w, th, h, ColGalv);
                // 2 bích TDC đầu vào & đầu ra
                AddBox(parts, 0.01, 0, h * 0.5, 0.02, w + 0.05, h + 0.05, ColFlange);
                AddBox(parts, sb, sb - 0.01, h * 0.5, w + 0.05, 0.02, h + 0.05, ColFlange);
                // Hàng lá hướng dòng dọc đường chéo 45°
                int vc = Math.Max(3, Math.Min(9, (int)Math.Round(w / 0.09)));
                for (int vi = 1; vi <= vc; vi++)
                {
                    double tk = (double)vi / (vc + 1.0);
                    double vx = th + tk * w;
                    double vy = w * 0.5 - tk * w;
                    AddBox(parts, vx, vy, h * 0.5, 0.016, 0.045, h * 0.94, "#334155");
                }
            }
            else if (k == "ELBOW_UP" || k == "ELBOW_DOWN")
            {
                double signZ = k == "ELBOW_UP" ? 1.0 : -1.0;
                double rCtr = h;
                int segs = 6;
                for (int i = 0; i < segs; i++)
                {
                    double aMid = (i + 0.5) * (Math.PI * 0.5) / segs;
                    double cx = rCtr * Math.Sin(aMid);
                    double cz = h * 0.5 + signZ * (rCtr - rCtr * Math.Cos(aMid));
                    AddBox(parts, cx, 0, cz, h * 0.45, w, h * 0.45, ColGalv);
                }
                AddBox(parts, 0, 0, h * 0.5, 0.03, w + 0.05, h + 0.05, ColFlange);
            }
            else if (k == "REDUCER_SYM" || k == "REDUCER_LEFT" || k == "REDUCER_RIGHT" || k == "RECT2ROUND" || k == "REDUCER_ROUND")
            {
                double yOff = k == "REDUCER_LEFT" ? 0.5 * (w - w2) : (k == "REDUCER_RIGHT" ? -0.5 * (w - w2) : 0.0);
                int slices = 6;
                double sl = l / slices;
                for (int i = 0; i < slices; i++)
                {
                    double t = (i + 0.5) / slices;
                    double wi = w + (w2 - w) * t;
                    double hi = h + (h2 - h) * t;
                    double yi = yOff * t;
                    double xi = -l * 0.5 + (i + 0.5) * sl;
                    if (k == "REDUCER_ROUND" || (k == "RECT2ROUND" && i >= slices - 2))
                        AddCyl(parts, xi - sl * 0.5, yi, hi * 0.5, xi + sl * 0.5, yi, hi * 0.5, wi * 0.5, ColGalv, 16);
                    else
                        AddBox(parts, xi, yi, hi * 0.5, sl * 1.04, wi, hi, ColGalv);
                }
                AddBox(parts, -l * 0.5, 0, h * 0.5, 0.025, w + 0.04, h + 0.04, ColFlange);
                AddBox(parts, l * 0.5, yOff, h2 * 0.5, 0.025, w2 + 0.04, h2 + 0.04, ColFlange);
            }
            else if (k == "RADTEE" || k == "SHOETAP" || k == "SHOETAP_RECT" || k == "SHOETAP_R2C" || k == "SHOETAP_VCD" || k == "SADDLE45_ROUND" || k == "SPININ_COLLAR" || k == "WYE45")
            {
                if (k == "SPININ_COLLAR")
                {
                    AddBox(parts, 0, 0.008, w * 0.5, w + 0.04, 0.016, w + 0.04, ColFlange);
                    AddCyl(parts, 0, 0.01, w * 0.5, 0, l, w * 0.5, w * 0.5, ColGalv, 20);
                    AddCyl(parts, 0, l - 0.015, w * 0.5, 0, l, w * 0.5, w * 0.53, ColFlange, 20);
                }
                else if (k == "SHOETAP_R2C" || k == "SHOETAP_VCD" || k == "SADDLE45_ROUND")
                {
                    // Bích phẳng / đế yên ngựa bám ống chính
                    if (k == "SADDLE45_ROUND")
                    {
                        AddCyl(parts, -w * 0.85, -0.02, h * 0.5, w * 0.65, -0.02, h * 0.5, Math.Min(0.25, w2 * 0.25), ColDarkMetal, 16);
                    }
                    else
                    {
                        AddBox(parts, -w * 0.2, 0.008, h * 0.5, w * 1.48, 0.016, h + 0.035, ColFlange);
                    }
                    // Thân gót giày vát 45° (ghép bậc mượt) + cổ tròn đai siết
                    AddBox(parts, 0, l * 0.28, h * 0.5, w, l * 0.56, h, ColGalv);
                    AddBox(parts, -w * 0.62, l * 0.14, h * 0.5, w * 0.42, l * 0.28, h, ColGalv);
                    AddBox(parts, -w * 0.54, l * 0.34, h * 0.5, w * 0.22, l * 0.24, h, ColGalv);
                    AddCyl(parts, 0, l * 0.55, h * 0.5, 0, l, h * 0.5, w * 0.5, ColFlange, 20);
                    AddCyl(parts, 0, l - 0.015, h * 0.5, 0, l, h * 0.5, w * 0.53, ColDarkMetal, 20);
                    if (k == "SHOETAP_VCD")
                    {
                        AddBox(parts, w * 0.5 + 0.055, l * 0.78, h * 0.5, 0.11, 0.022, 0.022, ColRedHandle);
                    }
                }
                else
                {
                    // Gót giày Vuông-Vuông 45° / Tê bo cong / Wye 45°
                    AddBox(parts, -w * 0.2, 0.008, h * 0.5, w * 1.45, 0.016, h + 0.035, ColFlange);
                    AddBox(parts, 0, l * 0.5, h * 0.5, w, l, h, ColGalv);
                    AddBox(parts, 0, l, h * 0.5, w + 0.05, 0.025, h + 0.05, ColFlange);
                    if (k == "SHOETAP" || k == "SHOETAP_RECT")
                    {
                        AddBox(parts, -w * 0.62, l * 0.18, h * 0.5, w * 0.42, l * 0.36, h, ColGalv);
                        AddBox(parts, -w * 0.54, l * 0.42, h * 0.5, w * 0.20, l * 0.24, h, ColGalv);
                    }
                }
            }
            else if (k == "CROSS")
            {
                AddBox(parts, 0, 0, h * 0.5, l, w, h, ColGalv);
                AddBox(parts, 0, 0, h * 0.5, w, l, h, ColGalv);
            }
            else if (k == "OFFSET_Z")
            {
                double off = s.Param > 0 ? s.Param / 1000.0 : 0.30;
                for (int i = 0; i < 6; i++)
                {
                    double t = (i + 0.5) / 6.0;
                    AddBox(parts, -l * 0.5 + l * t, off * t, h * 0.5, l / 5.5, w, h, ColGalv);
                }
            }
            else if (k == "ENDCAP")
            {
                AddBox(parts, 0, 0, h * 0.5, Math.Max(0.03, l), w + 0.02, h + 0.02, ColFlange);
            }
            else if (k == "VCD_RECT" || k == "FD" || k == "MFD" || k == "RND" || k == "CANVAS")
            {
                AddBox(parts, 0, 0, h * 0.5, l, w + 0.03, h + 0.03, k == "CANVAS" ? ColDarkMetal : ColFlange);
                AddBox(parts, 0, 0, h * 0.5, l * 0.4, w * 0.9, h * 0.9, ColGalv);
                if (k == "VCD_RECT")
                    AddBox(parts, 0, w * 0.5 + 0.07, h * 0.5, 0.025, 0.12, 0.03, ColRedHandle);
                else if (k == "MFD" || k == "FD")
                    AddBox(parts, 0, w * 0.5 + 0.07, h * 0.5, 0.14, 0.10, 0.16, k == "MFD" ? ColMotor : ColRedHandle);
            }
            else if (k == "VCD_ROUND")
            {
                AddCyl(parts, -l * 0.5, 0, w * 0.5, l * 0.5, 0, w * 0.5, w * 0.5 + 0.01, ColFlange, 18);
                AddBox(parts, 0, w * 0.5 + 0.06, w * 0.5, 0.025, 0.11, 0.025, ColRedHandle);
            }
            else if (k == "VAV")
            {
                AddBox(parts, 0, 0, h * 0.5, l * 0.7, w, h, ColGalv);
                AddCyl(parts, -l * 0.55, 0, h * 0.5, -l * 0.35, 0, h * 0.5, w2 * 0.5, ColFlange, 16);
                AddBox(parts, 0, w * 0.5 + 0.045, h * 0.5, 0.14, 0.08, 0.14, ColMotor);
            }
            else if (k == "SILENCER")
            {
                AddBox(parts, 0, 0, h * 0.5, l, w + 0.04, h + 0.04, ColPlenum);
                AddBox(parts, -l * 0.5, 0, h * 0.5, 0.03, w + 0.07, h + 0.07, ColFlange);
                AddBox(parts, l * 0.5, 0, h * 0.5, 0.03, w + 0.07, h + 0.07, ColFlange);
            }
            else if (k == "HEPA")
            {
                AddBox(parts, 0, 0, h * 0.5, l, w, h, ColWhiteDiff);
                AddCyl(parts, 0, 0, h, 0, 0, h + 0.12, w2 * 0.5, ColFlange, 16);
            }
            else if (k == "FAN_AXIAL" || k == "FAN_JET")
            {
                AddCyl(parts, -l * 0.5, 0, w * 0.5, l * 0.5, 0, w * 0.5, w * 0.5, ColFanBody, 20);
                AddCyl(parts, -l * 0.5, 0, w * 0.5, -l * 0.5 + 0.03, 0, w * 0.5, w * 0.58, ColFlange, 20);
                AddCyl(parts, l * 0.5 - 0.03, 0, w * 0.5, l * 0.5, 0, w * 0.5, w * 0.58, ColFlange, 20);
                AddBox(parts, 0, 0, w + 0.05, 0.14, 0.12, 0.09, ColMotor);
                AddBox(parts, 0, 0, 0.02, l * 0.72, w * 0.85, 0.04, ColDarkMetal);
            }
            else if (k == "FAN_INLINE" || k == "FCU" || k == "AHU" || k == "ERV")
            {
                string bodyCol = (k == "AHU" || k == "ERV") ? "#E2E8F0" : ColGalv;
                AddBox(parts, 0, 0, h * 0.5, l, w, h, bodyCol);
                AddBox(parts, l * 0.5 + 0.06, 0, h * 0.5, 0.12, w * 0.68, h * 0.68, ColPlenum);
                AddBox(parts, -l * 0.5 - 0.06, 0, h * 0.5, 0.12, w * 0.68, h * 0.68, ColPlenum);
                AddBox(parts, 0, w * 0.5 + 0.03, h * 0.5, 0.18, 0.06, 0.18, ColMotor);
            }
            else if (k == "FAN_CENT")
            {
                AddBox(parts, 0, 0, 0.04, l, w, 0.08, ColDarkMetal);
                AddCyl(parts, -w * 0.22, -w * 0.12, 0.08 + h * 0.42, w * 0.22, -w * 0.12, 0.08 + h * 0.42, h * 0.42, ColFanBody, 20);
                AddCyl(parts, -w * 0.18, w * 0.30, 0.08 + h * 0.25, w * 0.18, w * 0.30, 0.08 + h * 0.25, h * 0.22, ColMotor, 16);
                AddBox(parts, 0, -w * 0.12, 0.08 + h * 0.78, w * 0.45, w * 0.38, h * 0.25, ColFlange);
            }
            else if (k == "FAN_ROOF")
            {
                AddBox(parts, 0, 0, h * 0.22, w2, w2, h * 0.44, ColDarkMetal);
                AddCyl(parts, 0, 0, h * 0.44, 0, 0, h, w * 0.5, ColFanBody, 20);
            }
            else if (k == "FAN_WALL" || k == "LOUVER")
            {
                AddBox(parts, 0, 0, h * 0.5, l, w, h, ColDarkMetal);
                int blades = Math.Max(3, (int)(h / 0.12));
                for (int i = 1; i < blades; i++)
                    AddBox(parts, 0, 0, h * i / blades, l * 0.75, w - 0.04, 0.018, ColGalv);
            }
            else if (k == "DIFF_SQ" || k == "DIFF_SLOT" || k == "GRILLE")
            {
                AddBox(parts, 0, 0, 0.015, l, w, 0.03, ColWhiteDiff);
                AddBox(parts, 0, 0, 0.03 + (h - 0.03) * 0.5, l * 0.88, w * 0.88, h - 0.03, ColPlenum);
                AddCyl(parts, 0, 0, h, 0, 0, h + 0.09, w2 * 0.5, ColFlange, 16);
            }
            else if (k == "DIFF_ROUND" || k == "JET_NOZZLE")
            {
                AddCyl(parts, 0, 0, 0, 0, 0, 0.035, w * 0.5, ColWhiteDiff, 20);
                AddCyl(parts, 0, 0, 0.035, 0, 0, h, w2 * 0.5, ColFlange, 18);
            }
            else if (k == "PLENUM_MULTI")
            {
                AddBox(parts, 0, 0, h * 0.5, l, w, h, ColPlenum);
                int cols = Math.Max(2, (int)s.H2);
                for (int i = 0; i < cols; i++)
                {
                    double y = -w * 0.5 + w * (i + 0.5) / cols;
                    AddCyl(parts, l * 0.5, y, h * 0.5, l * 0.5 + 0.10, y, h * 0.5, w2 * 0.5, ColFlange, 14);
                }
            }
            else if (k == "KITCHEN_HOOD")
            {
                AddBox(parts, 0, 0, 0.09, l, w, 0.18, ColGalv);
                AddBox(parts, 0, 0, 0.29, l * 0.72, w * 0.72, 0.22, ColFlange);
                AddBox(parts, 0, 0, 0.48, w2, h2, 0.16, ColPlenum);
            }
            else if (k == "HANGER_SINGLE" || k == "HANGER_DOUBLE")
            {
                AddBox(parts, 0, 0, 0.02, 0.041, w, 0.041, ColDarkMetal);
                AddCyl(parts, 0, -w * 0.5 + 0.03, 0, 0, -w * 0.5 + 0.03, h, 0.008, ColFlange, 10);
                AddCyl(parts, 0, w * 0.5 - 0.03, 0, 0, w * 0.5 - 0.03, h, 0.008, ColFlange, 10);
                if (k == "HANGER_DOUBLE") AddBox(parts, 0, 0, h2, 0.041, w, 0.041, ColDarkMetal);
            }
            else
            {
                AddBox(parts, 0, 0, h * 0.5, l, w, h, ColGalv);
            }

            return parts;
        }

        private static void AddBox(List<Lod300Part> parts, double x, double y, double z, double sx, double sy, double sz, string col)
        {
            parts.Add(new Lod300Part
            {
                Type = Lod300PrimType.Box,
                LocalX = x,
                LocalY = y,
                LocalZ = z,
                SizeX = Math.Max(0.005, sx),
                SizeY = Math.Max(0.005, sy),
                SizeZ = Math.Max(0.005, sz),
                ColorHex = col
            });
        }

        private static void AddCyl(List<Lod300Part> parts, double x0, double y0, double z0, double x1, double y1, double z1, double r, string col, int sides)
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
                Radius = Math.Max(0.004, r),
                Sides = sides,
                ColorHex = col
            });
        }
    }
}
