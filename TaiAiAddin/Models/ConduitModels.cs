using System;

namespace TaiAiAddin.Models
{
    public enum ConduitKind
    {
        Rigid = 0, // Ống cứng uPVC (D16-D40)
        Flex = 1   // Ống ruột gà mềm (D16-D40)
    }

    public enum ConduitJunctionMode
    {
        ElbowAndTee = 0,    // Đi Co 90°/45° & Tê kiểm tra E246
        JunctionBoxV240 = 1 // Đi Hộp chia ngả kiểu V (V240: 2L / 3 / 4 ngả)
    }

    public enum ConduitClampKind
    {
        ClipC_V280 = 0, // Kẹp chữ C đế bắt vít V280
        Omega = 1       // Kẹp Omega 2 tai
    }

    public class ConduitParams
    {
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

        public ConduitParams()
        {
            Kind = ConduitKind.Rigid;
            DiameterMm = 20;
            JunctionMode = ConduitJunctionMode.ElbowAndTee;
            ClampKind = ConduitClampKind.ClipC_V280;
            ElevationText = "+3.20m";
            ClampSpacingM = 1.2;
            StickLengthM = 2.92;
            InsertCouplings = true;
            InsertClamps = true;
            AddAnnotations = true;
            TextHeightMm = 200.0;
        }

        public static int NormalizeDiameter(int d)
        {
            if (d <= 18) return 16;
            if (d <= 22) return 20;
            if (d <= 28) return 25;
            if (d <= 36) return 32;
            return 40;
        }

        public ConduitParams Clone()
        {
            return new ConduitParams
            {
                Kind = this.Kind,
                DiameterMm = NormalizeDiameter(this.DiameterMm),
                JunctionMode = this.JunctionMode,
                ClampKind = this.ClampKind,
                ElevationText = this.ElevationText,
                ClampSpacingM = this.ClampSpacingM,
                StickLengthM = this.StickLengthM,
                InsertCouplings = this.InsertCouplings,
                InsertClamps = this.InsertClamps,
                AddAnnotations = this.AddAnnotations,
                TextHeightMm = this.TextHeightMm > 0.5 ? this.TextHeightMm : 200.0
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
