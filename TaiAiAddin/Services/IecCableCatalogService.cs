using System;
using System.Collections.Generic;
using System.Globalization;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Thư viện bảng tra chuẩn IEC 60364-5-52 / TCVN 7447-5-52 & Catalog cáp Cadivi / LS Vina:
    /// - Dòng điện cho phép I0 (A) ở 30°C (không khí) / 20°C (đất) theo 7 phương pháp lắp đặt (A1..F, D1).
    /// - Hệ số hiệu chỉnh nhiệt độ kt, hệ số đi chùm kg.
    /// - Điện trở R20, R75, R90 (Ω/km) và cảm kháng X (Ω/km) chuẩn tiết diện đồng.
    /// - Đường kính ngoài phủ bì Dout (mm) phục vụ tính hệ số lấp đầy TMC & Ống điện.
    /// </summary>
    public static class IecCableCatalogService
    {
        public static readonly string[] StandardSizes = new string[]
        {
            "1.5", "2.5", "4", "6", "10", "16", "25", "35", "50", "70", "95", "120", "150", "185", "240", "300", "400"
        };

        public static readonly double[] StandardSizesNumeric = new double[]
        {
            1.5, 2.5, 4.0, 6.0, 10.0, 16.0, 25.0, 35.0, 50.0, 70.0, 95.0, 120.0, 150.0, 185.0, 240.0, 300.0, 400.0
        };

        public static readonly int[] StandardTransformerRatingsKVA = new int[]
        {
            100, 160, 250, 320, 400, 560, 630, 750, 800, 1000, 1250, 1600, 2000, 2500, 3200
        };

        public static readonly int[] StandardGeneratorRatingsKVA = new int[]
        {
            30, 50, 60, 80, 100, 125, 150, 200, 250, 300, 350, 400, 500, 630, 750, 800, 1000, 1250, 1500, 2000, 2500
        };

        public static readonly int[] StandardBreakerRatingsA = new int[]
        {
            6, 10, 16, 20, 25, 32, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800, 1000, 1250, 1600, 2000, 2500, 3200
        };

        // Bảng dòng cho phép I0 (A) cho cáp ĐỒNG cách điện XLPE 90°C, 3 lõi mang tải (3 pha), 30°C không khí / 20°C đất (IEC 60364-5-52)
        private static readonly double[] AmpXlpe3P_MethodE = new double[]
        {
            23, 32, 42, 54, 75, 100, 127, 158, 192, 246, 298, 346, 399, 456, 538, 621, 741
        };

        private static readonly double[] AmpXlpe3P_MethodF = new double[]
        {
            25, 34, 46, 59, 82, 110, 141, 176, 216, 279, 342, 400, 464, 533, 634, 736, 868
        };

        private static readonly double[] AmpXlpe3P_MethodC = new double[]
        {
            22, 30, 40, 52, 71, 96, 119, 147, 179, 229, 278, 322, 371, 424, 500, 576, 656
        };

        private static readonly double[] AmpXlpe3P_MethodB2 = new double[]
        {
            19.5, 26, 35, 44, 60, 80, 105, 128, 154, 194, 233, 268, 300, 340, 398, 455, 515
        };

        private static readonly double[] AmpXlpe3P_MethodB1 = new double[]
        {
            20, 28, 37, 48, 66, 88, 117, 144, 175, 222, 269, 312, 355, 405, 475, 545, 620
        };

        private static readonly double[] AmpXlpe3P_MethodA1 = new double[]
        {
            17, 23, 30, 39, 52, 69, 90, 111, 133, 168, 201, 232, 265, 300, 351, 401, 455
        };

        private static readonly double[] AmpXlpe3P_MethodD1 = new double[]
        {
            22, 29, 38, 47, 63, 81, 104, 125, 148, 183, 216, 246, 278, 312, 361, 408, 460
        };

        // Điện trở DC tiêu chuẩn ở 20°C (Ohm/km) theo IEC 60228 Class 2 ruột đồng
        private static readonly double[] Resistance20OhmPerKm = new double[]
        {
            12.1, 7.41, 4.61, 3.08, 1.83, 1.15, 0.727, 0.524, 0.387, 0.268, 0.193, 0.153, 0.124, 0.0991, 0.0754, 0.0601, 0.0470
        };

        // Cảm kháng X (Ohm/km) ở 50Hz theo tiết diện thực tế (IEC / Schneider Handbook)
        private static readonly double[] ReactanceOhmPerKm = new double[]
        {
            0.115, 0.105, 0.098, 0.093, 0.088, 0.084, 0.082, 0.080, 0.080, 0.078, 0.077, 0.076, 0.076, 0.075, 0.075, 0.074, 0.074
        };

        // Đường kính ngoài phủ bì gần đúng (mm) cáp đa lõi CXV 4C (Cadivi / LS Vina) dùng cho tính lấp đầy TMC/Ống
        private static readonly double[] OuterDiameter4CMm = new double[]
        {
            10.5, 11.8, 13.0, 14.5, 17.0, 19.5, 24.0, 26.8, 30.5, 35.0, 39.5, 43.5, 48.0, 53.0, 59.5, 65.5, 74.0
        };

        // Đường kính ngoài phủ bì gần đúng (mm) dây đơn CV / CXV 1C
        private static readonly double[] OuterDiameter1CMm = new double[]
        {
            3.1, 3.8, 4.4, 5.0, 6.2, 7.4, 9.2, 10.5, 12.2, 14.0, 16.0, 17.8, 19.8, 22.0, 24.8, 27.6, 31.2
        };

        public static int GetSizeIndex(string sizeStr)
        {
            if (string.IsNullOrEmpty(sizeStr)) return 1; // 2.5mm2
            string clean = sizeStr.Trim().Replace(",", ".");
            for (int i = 0; i < StandardSizes.Length; i++)
            {
                if (string.Equals(StandardSizes[i], clean, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            double val;
            if (double.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out val))
            {
                int best = 0;
                double bestDiff = double.MaxValue;
                for (int i = 0; i < StandardSizesNumeric.Length; i++)
                {
                    double d = Math.Abs(StandardSizesNumeric[i] - val);
                    if (d < bestDiff) { bestDiff = d; best = i; }
                }
                return best;
            }
            return 1;
        }

        public static double ParseSizeMm2(string sizeStr)
        {
            int idx = GetSizeIndex(sizeStr);
            return StandardSizesNumeric[idx];
        }

        public static string GetMethodShortCode(CableInstallationMethod method)
        {
            switch (method)
            {
                case CableInstallationMethod.MethodE_TrayMultiCore: return "E";
                case CableInstallationMethod.MethodF_TraySingleCore: return "F";
                case CableInstallationMethod.MethodC_ClippedDirect: return "C";
                case CableInstallationMethod.MethodB2_ConduitMultiCore: return "B2";
                case CableInstallationMethod.MethodB1_ConduitSingleCore: return "B1";
                case CableInstallationMethod.MethodA1_InsulatedWall: return "A1";
                case CableInstallationMethod.MethodD1_BuriedDuct: return "D1";
                default: return "E";
            }
        }

        public static string GetMethodDisplayVi(CableInstallationMethod method)
        {
            switch (method)
            {
                case CableInstallationMethod.MethodE_TrayMultiCore: return "E — Khay/Thang cáp (Đa lõi)";
                case CableInstallationMethod.MethodF_TraySingleCore: return "F — Khay/Thang cáp (1 lõi)";
                case CableInstallationMethod.MethodC_ClippedDirect: return "C — Kẹp trực tiếp tường/trần";
                case CableInstallationMethod.MethodB2_ConduitMultiCore: return "B2 — Ống/Máng kín (Đa lõi)";
                case CableInstallationMethod.MethodB1_ConduitSingleCore: return "B1 — Ống/Máng kín (Dây đơn)";
                case CableInstallationMethod.MethodA1_InsulatedWall: return "A1 — Ống trong tường cách nhiệt";
                case CableInstallationMethod.MethodD1_BuriedDuct: return "D1 — Ống chôn ngầm đất";
                default: return "E — Khay/Thang cáp";
            }
        }

        /// <summary>
        /// Dòng điện định mức chuẩn I0 (A) theo IEC 60364-5-52
        /// </summary>
        public static double GetBaseAmpacityI0(
            string sizeStr,
            CableInstallationMethod method,
            CableInsulationType insulation,
            bool isThreePhase)
        {
            int idx = GetSizeIndex(sizeStr);
            double[] tbl;
            switch (method)
            {
                case CableInstallationMethod.MethodF_TraySingleCore: tbl = AmpXlpe3P_MethodF; break;
                case CableInstallationMethod.MethodC_ClippedDirect: tbl = AmpXlpe3P_MethodC; break;
                case CableInstallationMethod.MethodB2_ConduitMultiCore: tbl = AmpXlpe3P_MethodB2; break;
                case CableInstallationMethod.MethodB1_ConduitSingleCore: tbl = AmpXlpe3P_MethodB1; break;
                case CableInstallationMethod.MethodA1_InsulatedWall: tbl = AmpXlpe3P_MethodA1; break;
                case CableInstallationMethod.MethodD1_BuriedDuct: tbl = AmpXlpe3P_MethodD1; break;
                default: tbl = AmpXlpe3P_MethodE; break;
            }

            double amp = tbl[idx];

            // 1 Pha (2 lõi mang tải) theo IEC 60364-5-52 cao hơn 3 lõi khoảng 12%
            if (!isThreePhase) amp *= 1.12;

            // Cách điện PVC 70°C giảm so với XLPE 90°C theo hệ số nhiệt sqrt((70-30)/(90-30)) ≈ 0.80
            if (insulation == CableInsulationType.PVC_70C)
            {
                amp *= (method == CableInstallationMethod.MethodD1_BuriedDuct) ? 0.84 : 0.80;
            }

            return Math.Round(amp, 1);
        }

        /// <summary>
        /// Hệ số hiệu chỉnh nhiệt độ môi trường kt theo IEC 60364-5-52 Table B.52.14 / B.52.15
        /// </summary>
        public static double GetTemperatureFactorKt(double tempC, CableInsulationType insulation, CableInstallationMethod method)
        {
            bool isBuried = (method == CableInstallationMethod.MethodD1_BuriedDuct);
            double maxTemp = (insulation == CableInsulationType.PVC_70C) ? 70.0 : 90.0;
            double refTemp = isBuried ? 20.0 : 30.0;
            double clamped = Math.Max(10.0, Math.Min(maxTemp - 10.0, tempC));
            double kt = Math.Sqrt((maxTemp - clamped) / (maxTemp - refTemp));
            return Math.Round(kt, 3);
        }

        /// <summary>
        /// Hệ số hiệu chỉnh đi chùm kg theo IEC 60364-5-52 Table B.52.17
        /// </summary>
        public static double GetGroupingFactorKg(int circuitCount, CableInstallationMethod method)
        {
            if (circuitCount <= 1) return 1.0;

            bool isPerforatedTray = (method == CableInstallationMethod.MethodE_TrayMultiCore ||
                                     method == CableInstallationMethod.MethodF_TraySingleCore);
            if (isPerforatedTray)
            {
                // Khay cáp đục lỗ 1 lớp chạm nhau (Table B.52.17 hàng 4)
                if (circuitCount == 2) return 0.88;
                if (circuitCount == 3) return 0.82;
                if (circuitCount == 4) return 0.77;
                if (circuitCount == 5) return 0.75;
                if (circuitCount == 6) return 0.73;
                if (circuitCount <= 9) return 0.72;
                return 0.70;
            }
            else
            {
                // Luồn ống / Máng kín / Đi chùm (Table B.52.17 hàng 1)
                if (circuitCount == 2) return 0.80;
                if (circuitCount == 3) return 0.70;
                if (circuitCount == 4) return 0.65;
                if (circuitCount == 5) return 0.60;
                if (circuitCount == 6) return 0.57;
                if (circuitCount == 7) return 0.54;
                if (circuitCount == 8) return 0.52;
                if (circuitCount == 9) return 0.50;
                if (circuitCount <= 12) return 0.45;
                if (circuitCount <= 16) return 0.41;
                return 0.38;
            }
        }

        /// <summary>
        /// Điện trở R (Ohm/km) tại nhiệt độ làm việc hoặc 20°C (cho ngắn mạch cực đại IEC 60909)
        /// </summary>
        public static double GetResistanceOhmPerKm(string sizeStr, double conductorTempC)
        {
            int idx = GetSizeIndex(sizeStr);
            double r20 = Resistance20OhmPerKm[idx];
            // Hệ số nhiệt đồng alpha20 = 0.00393 / °C
            double factor = 1.0 + 0.00393 * (conductorTempC - 20.0);
            return r20 * factor;
        }

        public static double GetReactanceOhmPerKm(string sizeStr)
        {
            return ReactanceOhmPerKm[GetSizeIndex(sizeStr)];
        }

        /// <summary>
        /// Hằng số ổn định nhiệt k (IEC 60364-4-43): XLPE Cu = 143, PVC Cu = 115
        /// </summary>
        public static double GetThermalConstantK(CableInsulationType insulation)
        {
            return (insulation == CableInsulationType.PVC_70C) ? 115.0 : 143.0;
        }

        /// <summary>
        /// Đường kính ngoài phủ bì Dout (mm) phục vụ Phase 2 tính lấp đầy TMC & Ống
        /// </summary>
        public static double GetOuterDiameterMm(string sizeStr, int coreCount)
        {
            int idx = GetSizeIndex(sizeStr);
            if (coreCount <= 1) return OuterDiameter1CMm[idx];
            if (coreCount == 2) return Math.Round(OuterDiameter4CMm[idx] * 0.82, 1);
            if (coreCount == 3) return Math.Round(OuterDiameter4CMm[idx] * 0.92, 1);
            return OuterDiameter4CMm[idx];
        }

        /// <summary>
        /// Chọn công suất MBA tiêu chuẩn (kVA) lớn hơn hoặc bằng Sreq
        /// </summary>
        public static int SelectStandardTransformerKVA(double requiredKva)
        {
            for (int i = 0; i < StandardTransformerRatingsKVA.Length; i++)
            {
                if (StandardTransformerRatingsKVA[i] >= requiredKva)
                    return StandardTransformerRatingsKVA[i];
            }
            return StandardTransformerRatingsKVA[StandardTransformerRatingsKVA.Length - 1];
        }

        /// <summary>
        /// Chọn công suất Máy Phát Điện tiêu chuẩn (kVA) lớn hơn hoặc bằng Sreq
        /// </summary>
        public static int SelectStandardGeneratorKVA(double requiredKva)
        {
            for (int i = 0; i < StandardGeneratorRatingsKVA.Length; i++)
            {
                if (StandardGeneratorRatingsKVA[i] >= requiredKva)
                    return StandardGeneratorRatingsKVA[i];
            }
            return StandardGeneratorRatingsKVA[StandardGeneratorRatingsKVA.Length - 1];
        }

        /// <summary>
        /// Đề xuất kích thước Thanh cái Đồng (Busbar) theo dòng định mức CB tổng (TCVN / DIN 43671)
        /// </summary>
        public static string SuggestCopperBusbarSpec(double ratedCurrentA)
        {
            if (ratedCurrentA <= 100.0) return "Cu 15×3 mm (1 thanh/pha)";
            if (ratedCurrentA <= 160.0) return "Cu 20×3 mm (1 thanh/pha)";
            if (ratedCurrentA <= 250.0) return "Cu 25×4 mm (1 thanh/pha)";
            if (ratedCurrentA <= 400.0) return "Cu 30×5 mm (1 thanh/pha)";
            if (ratedCurrentA <= 630.0) return "Cu 40×6 mm (1 thanh/pha)";
            if (ratedCurrentA <= 800.0) return "Cu 50×8 mm (1 thanh/pha)";
            if (ratedCurrentA <= 1000.0) return "Cu 60×8 mm (1 thanh/pha)";
            if (ratedCurrentA <= 1250.0) return "Cu 60×10 mm (1 thanh/pha)";
            if (ratedCurrentA <= 1600.0) return "Cu 2×(60×8 mm) / pha";
            if (ratedCurrentA <= 2000.0) return "Cu 2×(80×8 mm) / pha";
            if (ratedCurrentA <= 2500.0) return "Cu 2×(100×8 mm) / pha";
            return "Cu 3×(100×10 mm) / pha";
        }

        /// <summary>
        /// Phân biệt cách điện PVC vs XLPE từ chuỗi loại cáp hiện có (VD: Cu/PVC/PVC vs Cu/XLPE/PVC)
        /// </summary>
        public static CableInsulationType InferInsulationFromCableType(string cableType)
        {
            if (!string.IsNullOrEmpty(cableType) &&
                cableType.IndexOf("XLPE", StringComparison.OrdinalIgnoreCase) < 0 &&
                cableType.IndexOf("PVC", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return CableInsulationType.PVC_70C;
            }
            return CableInsulationType.XLPE_90C;
        }

        /// <summary>
        /// Đề xuất tiết diện dây tiếp địa PE theo IEC 60364-5-54 (Bảng 54.2):
        /// S <= 16 -> PE = S; 16 < S <= 35 -> PE = 16; S > 35 -> PE >= S/2
        /// </summary>
        public static string SuggestGroundSizeIec542(string phaseSizeStr)
        {
            double s = ParseSizeMm2(phaseSizeStr);
            if (s <= 16.0) return phaseSizeStr;
            if (s <= 35.0) return "16";
            double half = s * 0.5;
            for (int i = 0; i < StandardSizesNumeric.Length; i++)
            {
                if (StandardSizesNumeric[i] >= half - 0.01)
                    return StandardSizes[i];
            }
            return "150";
        }
    }
}
