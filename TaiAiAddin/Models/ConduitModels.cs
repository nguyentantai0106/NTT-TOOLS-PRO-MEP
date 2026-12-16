using System;

namespace TaiAiAddin.Models
{
    public enum ConduitMaterial
    {
        Pvc = 0,      // Ống nhựa cứng uPVC & Ruột gà nhựa (D16-D40)
        SteelEmt = 1, // Ống thép trơn EMT & Ruột gà lõi thép FMC (D20-D50)
        SteelImc = 2  // Ống thép ren IMC & Ruột gà lõi thép FMC (D20-D50)
    }

    public enum ConduitKind
    {
        Rigid = 0, // Ống cứng (uPVC / Thép EMT / Thép IMC)
        Flex = 1   // Ống ruột gà mềm (Nhựa / Lõi thép FMC)
    }

    public enum ConduitJunctionMode
    {
        ElbowAndTee = 0,    // Uốn/Co góc + Rẽ nhánh Box tròn
        JunctionBoxV240 = 1 // Toàn bộ Hộp chia ngả tròn (V240 / Hộp thép tròn)
    }

    public enum ConduitClampKind
    {
        ClipC_V280 = 0, // Kẹp chữ C đế bắt vít (V280 / Thép)
        Omega = 1,      // Kẹp Omega 2 tai
        HangerSki = 2   // Kẹp treo ống thép kết hợp ty ren (SKI / Clevis)
    }

    public class ConduitParams
    {
        public ConduitMaterial Material { get; set; }
        public ConduitKind Kind { get; set; }
        public int DiameterMm { get; set; }
        public ConduitJunctionMode JunctionMode { get; set; }
        public ConduitClampKind ClampKind { get; set; }
        public string ElevationText { get; set; }
        public double ClampSpacingM { get; set; }
        public double StickLengthM { get; set; }
        public bool InsertCouplings { get; set; }
        public bool InsertClamps { get; set; }
        public bool AddAnnotations { get; set; }
        public double TextHeightMm { get; set; } // Cỡ chữ ghi chú theo tỷ lệ bản vẽ (VD: 1/100 -> 200mm)
        public double FlexBendFactor { get; set; } // Hệ số bán kính uốn ống ruột gà: R = FlexBendFactor × D (3 / 4 / 6)
        public bool FlexSmoothSpline { get; set; } // Chế độ uốn cong mềm chữ S / Spline cho ống ruột gà

        public bool IsSteel
        {
            get { return Material == ConduitMaterial.SteelEmt || Material == ConduitMaterial.SteelImc; }
        }

        public ConduitParams()
        {
            Material = ConduitMaterial.Pvc;
            Kind = ConduitKind.Rigid;
            DiameterMm = 20;
            JunctionMode = ConduitJunctionMode.ElbowAndTee;
            ClampKind = ConduitClampKind.ClipC_V280;
            ElevationText = "+3200mm";
            ClampSpacingM = 1.2;
            StickLengthM = 2.92;
            InsertCouplings = true;
            InsertClamps = true;
            AddAnnotations = true;
            TextHeightMm = 200.0;
            FlexBendFactor = 3.0;
            FlexSmoothSpline = false;
        }

        public static int NormalizeDiameter(int d)
        {
            if (d <= 18) return 16;
            if (d <= 22) return 20;
            if (d <= 28) return 25;
            if (d <= 36) return 32;
            if (d <= 45) return 40;
            return 50;
        }

        public static int NormalizeDiameterForMaterial(int d, ConduitMaterial mat)
        {
            int n = NormalizeDiameter(d);
            if (mat == ConduitMaterial.Pvc)
            {
                if (n > 40) return 40;
                return n;
            }
            if (n < 20) return 20;
            return n;
        }

        public ConduitParams Clone()
        {
            return new ConduitParams
            {
                Material = this.Material,
                Kind = this.Kind,
                DiameterMm = NormalizeDiameterForMaterial(this.DiameterMm, this.Material),
                JunctionMode = this.JunctionMode,
                ClampKind = this.ClampKind,
                ElevationText = this.ElevationText,
                ClampSpacingM = this.ClampSpacingM,
                StickLengthM = this.StickLengthM,
                InsertCouplings = this.InsertCouplings,
                InsertClamps = this.InsertClamps,
                AddAnnotations = this.AddAnnotations,
                TextHeightMm = this.TextHeightMm > 0.5 ? this.TextHeightMm : 200.0,
                FlexBendFactor = this.FlexBendFactor >= 2.0 ? this.FlexBendFactor : 3.0,
                FlexSmoothSpline = this.FlexSmoothSpline
            };
        }
    }

    public class ConduitRouteResult
    {
        public double TotalLengthM { get; set; }
        public int CouplingCount { get; set; }
        public int ClampCount { get; set; }
        public int Elbow90Count { get; set; }
        public int Elbow45Count { get; set; }
        public int TeeCount { get; set; }
        public int BoxCount { get; set; }
        public int ConnectorCount { get; set; }
        public int JoinerCount { get; set; }
        public int ReducerCount { get; set; }
    }
}
