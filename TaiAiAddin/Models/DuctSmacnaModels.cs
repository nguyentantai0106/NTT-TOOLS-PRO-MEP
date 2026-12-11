using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;

namespace TaiAiAddin.Models
{
    public enum DuctSystemType
    {
        SA = 0,  // Gió cấp lạnh
        RA = 1,  // Gió hồi
        FA = 2,  // Gió tươi
        EA = 3,  // Gió thải / Hút mùi
        SEA = 4  // Hút khói / Tăng áp
    }

    public enum DuctShape
    {
        Rectangular = 0,
        Round = 1
    }

    public enum DuctFlangeType
    {
        TDC = 0,
        C = 1,
        Spiral = 2
    }

    public enum DuctJustification
    {
        Center = 0,
        Left = 1,
        Right = 2
    }

    public enum DuctElbowStyle
    {
        RadiusStandard = 0,
        SquareVanes = 1
    }

    public enum DuctBranchStyle
    {
        ShoeTap45 = 0,
        Tee90 = 1,
        Wye45 = 2,
        Collar45 = 3
    }

    public class DuctDesignConfig
    {
        public DuctSystemType SystemType { get; set; }
        public DuctShape Shape { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public double DiameterMm { get; set; }
        public DuctFlangeType FlangeType { get; set; }
        public double SegmentLengthMm { get; set; }
        public DuctJustification Justification { get; set; }
        public DuctElbowStyle ElbowStyle { get; set; }
        public DuctBranchStyle BranchStyle { get; set; }
        public double BopElevationMm { get; set; }
        public bool HasInsulation { get; set; }
        public double InsulationThicknessMm { get; set; }
        public bool DrawCenterline { get; set; }
        public bool DrawLabel { get; set; }
        public bool ShowBopInLabel { get; set; }
        public double AirflowCmh { get; set; }
        public bool AutoInsertFcuCanvas { get; set; }
        public bool AutoInsertFcuPlenum { get; set; }
        public bool NoSplitSegments { get; set; }

        public DuctDesignConfig()
        {
            SystemType = DuctSystemType.SA;
            Shape = DuctShape.Rectangular;
            WidthMm = 500.0;
            HeightMm = 250.0;
            DiameterMm = 200.0;
            FlangeType = DuctFlangeType.TDC;
            SegmentLengthMm = 1180.0;
            Justification = DuctJustification.Center;
            ElbowStyle = DuctElbowStyle.RadiusStandard;
            BranchStyle = DuctBranchStyle.ShoeTap45;
            BopElevationMm = 2800.0;
            HasInsulation = false;
            InsulationThicknessMm = 25.0;
            DrawCenterline = false;
            DrawLabel = true;
            ShowBopInLabel = false;
            AirflowCmh = 0.0;
            AutoInsertFcuCanvas = true;
            AutoInsertFcuPlenum = true;
            NoSplitSegments = true;
        }

        public DuctDesignConfig Clone()
        {
            return (DuctDesignConfig)this.MemberwiseClone();
        }

        public double ActivePlanWidthMm
        {
            get { return Shape == DuctShape.Round ? DiameterMm : WidthMm; }
        }

        public string GetSizeText()
        {
            if (Shape == DuctShape.Round)
            {
                return string.Format("Ø{0:0}", DiameterMm);
            }
            return string.Format("{0:0}x{1:0}", WidthMm, HeightMm);
        }
    }

    public class DuctMetadata
    {
        public const string RegAppName = "NTT_HVAC_DUCT";

        public string PartType { get; set; }
        public string SystemCode { get; set; }
        public string Shape { get; set; }
        public double W1 { get; set; }
        public double H1 { get; set; }
        public double W2 { get; set; }
        public double H2 { get; set; }
        public double LengthMm { get; set; }
        public double AngleDeg { get; set; }
        public string Flange { get; set; }
        public double BopMm { get; set; }
        public double InsulMm { get; set; }
        public double AreaM2 { get; set; }
        public double InsulAreaM2 { get; set; }
        public double GaugeMm { get; set; }
        public double FlowCmh { get; set; }

        public string SerializePayload()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}|{1}|{2}|{3:0.##}|{4:0.##}|{5:0.##}|{6:0.##}|{7:0.##}|{8:0.##}|{9}|{10:0.##}|{11:0.##}|{12:0.####}|{13:0.####}|{14:0.##}|{15:0.##}",
                PartType ?? "STRAIGHT",
                SystemCode ?? "SA",
                Shape ?? "RECT",
                W1, H1, W2, H2, LengthMm, AngleDeg,
                Flange ?? "TDC",
                BopMm, InsulMm, AreaM2, InsulAreaM2, GaugeMm, FlowCmh);
        }

        public static DuctMetadata TryParsePayload(string payload)
        {
            if (string.IsNullOrEmpty(payload)) return null;
            string[] p = payload.Split('|');
            if (p.Length < 15) return null;

            DuctMetadata m = new DuctMetadata();
            m.PartType = p[0];
            m.SystemCode = p[1];
            m.Shape = p[2];
            m.W1 = ParseD(p[3]);
            m.H1 = ParseD(p[4]);
            m.W2 = ParseD(p[5]);
            m.H2 = ParseD(p[6]);
            m.LengthMm = ParseD(p[7]);
            m.AngleDeg = ParseD(p[8]);
            m.Flange = p[9];
            m.BopMm = ParseD(p[10]);
            m.InsulMm = ParseD(p[11]);
            m.AreaM2 = ParseD(p[12]);
            m.InsulAreaM2 = ParseD(p[13]);
            m.GaugeMm = ParseD(p[14]);
            if (p.Length > 15) m.FlowCmh = ParseD(p[15]);
            return m;
        }

        public static void AttachToEntity(Transaction tr, Database db, Entity ent, DuctMetadata meta)
        {
            if (ent == null || meta == null) return;
            RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!rat.Has(RegAppName))
            {
                rat.UpgradeOpen();
                RegAppTableRecord ratr = new RegAppTableRecord();
                ratr.Name = RegAppName;
                rat.Add(ratr);
                tr.AddNewlyCreatedDBObject(ratr, true);
            }

            ResultBuffer rb = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppName),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, meta.SerializePayload()));
            ent.XData = rb;
        }

        public static DuctMetadata ReadFromEntity(Entity ent)
        {
            if (ent == null) return null;
            ResultBuffer rb = ent.GetXDataForApplication(RegAppName);
            if (rb == null) return null;
            try
            {
                TypedValue[] vals = rb.AsArray();
                for (int i = 0; i < vals.Length; i++)
                {
                    if (vals[i].TypeCode == (int)DxfCode.ExtendedDataAsciiString && vals[i].Value != null)
                    {
                        return TryParsePayload(vals[i].Value.ToString());
                    }
                }
            }
            finally
            {
                rb.Dispose();
            }
            return null;
        }

        private static double ParseD(string s)
        {
            double v;
            if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out v)) return v;
            return 0.0;
        }
    }

    public static class SmacnaStandards
    {
        public static string GetSystemLayerName(DuctSystemType sys)
        {
            switch (sys)
            {
                case DuctSystemType.SA: return "M-HVAC-SA";
                case DuctSystemType.RA: return "M-HVAC-RA";
                case DuctSystemType.FA: return "M-HVAC-FA";
                case DuctSystemType.EA: return "M-HVAC-EA";
                case DuctSystemType.SEA: return "M-HVAC-SEA";
                default: return "M-HVAC-SA";
            }
        }

        public static short GetSystemColorIndex(DuctSystemType sys)
        {
            switch (sys)
            {
                case DuctSystemType.SA: return 4;   // Cyan (Gió cấp lạnh SAD)
                case DuctSystemType.RA: return 30;  // Cam (Gió hồi RAD - chuẩn bản vẽ mẫu)
                case DuctSystemType.FA: return 3;   // Xanh lá (Gió tươi FAD - chuẩn bản vẽ mẫu)
                case DuctSystemType.EA: return 1;   // Đỏ (Gió thải EAD - chuẩn bản vẽ mẫu)
                case DuctSystemType.SEA: return 6;  // Tím Magenta (Hút khói / Tăng áp SEAD)
                default: return 4;
            }
        }

        public static string GetSystemDuctPrefix(DuctSystemType sys)
        {
            switch (sys)
            {
                case DuctSystemType.SA: return "SAD";
                case DuctSystemType.RA: return "RAD";
                case DuctSystemType.FA: return "FAD";
                case DuctSystemType.EA: return "EAD";
                case DuctSystemType.SEA: return "SEAD";
                default: return "SAD";
            }
        }

        public static string GetSystemCode(DuctSystemType sys)
        {
            return sys.ToString();
        }

        public static string GetSystemDisplayName(DuctSystemType sys)
        {
            switch (sys)
            {
                case DuctSystemType.SA: return "Gió cấp lạnh (SA)";
                case DuctSystemType.RA: return "Gió hồi (RA)";
                case DuctSystemType.FA: return "Gió tươi (FA)";
                case DuctSystemType.EA: return "Gió thải (EA)";
                case DuctSystemType.SEA: return "Hút khói / Tăng áp (SEA)";
                default: return "Gió cấp lạnh (SA)";
            }
        }

        /// <summary>
        /// Độ dày tôn mạ kẽm chuẩn SMACNA / TCVN 5687:2024 theo cạnh lớn nhất (mm).
        /// </summary>
        public static double GetSheetThicknessMm(double maxDimMm)
        {
            if (maxDimMm <= 300.0) return 0.58;
            if (maxDimMm <= 750.0) return 0.75;
            if (maxDimMm <= 1350.0) return 0.95;
            return 1.15;
        }

        /// <summary>
        /// Kiểu bích khuyến nghị theo cạnh lớn nhất.
        /// </summary>
        public static DuctFlangeType GetRecommendedFlange(double maxDimMm, DuctShape shape)
        {
            if (shape == DuctShape.Round) return DuctFlangeType.Spiral;
            return maxDimMm <= 400.0 ? DuctFlangeType.C : DuctFlangeType.TDC;
        }

        /// <summary>
        /// Chiều dài côn thu tối thiểu theo góc nghiêng SMACNA <= 30 độ (bội số 50mm, >= 300mm).
        /// </summary>
        public static double GetMinTransitionLengthMm(double w1, double h1, double w2, double h2)
        {
            double diff = Math.Max(Math.Abs(w1 - w2), Math.Abs(h1 - h2));
            double raw = Math.Max(300.0, diff * 1.15);
            return Math.Ceiling(raw / 50.0) * 50.0;
        }

        /// <summary>
        /// Bán kính cong trong của co 90/45 chuẩn SMACNA (R_in = 0.5*W, tối thiểu 150mm).
        /// </summary>
        public static double GetElbowInnerRadiusMm(double widthMm, DuctElbowStyle style)
        {
            if (style == DuctElbowStyle.SquareVanes) return 0.0;
            double r = Math.Round((widthMm * 0.5) / 50.0) * 50.0;
            return Math.Max(150.0, r);
        }

        public static double CalcRectAreaM2(double wMm, double hMm, double lenMm)
        {
            return 2.0 * (wMm + hMm) * lenMm / 1000000.0;
        }

        public static double CalcRoundAreaM2(double dMm, double lenMm)
        {
            return Math.PI * dMm * lenMm / 1000000.0;
        }

        public static double CalcRectInsulAreaM2(double wMm, double hMm, double lenMm, double insulMm)
        {
            if (insulMm <= 0.0) return 0.0;
            return 2.0 * ((wMm + 2.0 * insulMm) + (hMm + 2.0 * insulMm)) * lenMm / 1000000.0;
        }

        public static double CalcRoundInsulAreaM2(double dMm, double lenMm, double insulMm)
        {
            if (insulMm <= 0.0) return 0.0;
            return Math.PI * (dMm + 2.0 * insulMm) * lenMm / 1000000.0;
        }

        public static double CalcElbowAreaM2(DuctShape shape, double wMm, double hMm, double angleDeg, DuctElbowStyle style)
        {
            double rad = angleDeg * Math.PI / 180.0;
            double rCenter = (style == DuctElbowStyle.SquareVanes) ? (wMm * 0.65) : (GetElbowInnerRadiusMm(wMm, style) + wMm * 0.5);
            double arcLen = rCenter * rad + 100.0; // cộng 2 cổ bích 50mm
            if (shape == DuctShape.Round) return CalcRoundAreaM2(wMm, arcLen);
            return CalcRectAreaM2(wMm, hMm, arcLen);
        }

        public static double CalcReducerAreaM2(DuctShape shape, double w1, double h1, double w2, double h2, double lenMm)
        {
            double wm = 0.5 * (w1 + w2);
            double hm = 0.5 * (h1 + h2);
            if (shape == DuctShape.Round) return CalcRoundAreaM2(wm, lenMm);
            return CalcRectAreaM2(wm, hm, lenMm);
        }
    }
}
