using System;

namespace TaiAiAddin.Models
{
    public enum CableTrayType
    {
        Trunking, // Máng cáp trơn có nắp
        Ladder,   // Thang cáp có bậc thang giằng (250mm/300mm)
        Tray      // Khay cáp đột lỗ thông khí
    }

    public enum CableTrayMaterial
    {
        PowderCoatedStd = 0, // Sơn tĩnh điện (STD) - cho phép chọn màu
        GalvanizedZinc = 1,  // Tôn mạ kẽm (Pre-galvanized)
        HotDipGalvanized = 2 // Mạ kẽm nhúng nóng (HDG)
    }

    public enum CableTrayZOffsetKind
    {
        Z45, // Phụ kiện chữ Z góc 45° (vát 45° liền khối)
        Z90  // Phụ kiện chữ Z góc 90° (2 co đứng 90° + đoạn đứng)
    }

    public enum TmcElbowStyle
    {
        MiterBoth = 0,  // Vát 2 bên 45° (lưng ngoài & bụng trong)
        MiterInner = 1, // Chỉ vát lòng trong 45° (lưng ngoài vuông 90°)
        Square = 2,     // Vuông 90° không vát
        Curved = 3      // Bo tròn mượt (cung đồng tâm Arc)
    }

    public enum TmcRiserStyle
    {
        Miter45 = 0,  // Vát 45° (chuẩn Co lơi đứng)
        Square90 = 1, // Vuông 90° không vát
        Curved = 2    // Bo tròn cung Arc
    }

    public enum TmcJunctionStyle
    {
        Bevel45 = 0,  // Tê / Chữ Thập vát góc 45°
        Square90 = 1  // Tê / Chữ Thập vuông góc 90°
    }

    public enum TmcReducerAlign
    {
        Symmetric = 0, // Côn thu đồng tâm
        Left = 1,      // Côn thu lệch trái (giữ thẳng mép trái +Y)
        Right = 2      // Côn thu lệch phải (giữ thẳng mép phải -Y)
    }

    public class CableTrayXDataInfo
    {
        public string HandleHex { get; set; }
        public CableTrayType Type { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public double Z1Mm { get; set; }
        public double Z2Mm { get; set; }
        public string FittingKind { get; set; }
        public string BlockName { get; set; }
        public double StartX { get; set; }
        public double StartY { get; set; }
        public double EndX { get; set; }
        public double EndY { get; set; }
        public bool HasXData { get; set; }
        public CableTrayParams RawParams { get; set; }
    }

    public class CableTrayZOffsetDialogResult
    {
        public bool Confirmed { get; set; }
        public bool RequestRescan { get; set; }
        public bool UseOldElevation { get; set; }
        public CableTrayZOffsetKind Kind { get; set; }
        public TmcRiserStyle RiserStyle { get; set; }
        public double Z1Mm { get; set; }
        public double Z2Mm { get; set; }
        public bool AutoTrimSegments { get; set; }
        public bool AddTextAnnotation { get; set; }
    }

    public class CableTrayParams
    {
        public CableTrayType Type { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public double ThicknessMm { get; set; }
        public double SupportSpacingM { get; set; }
        public double BendRadiusMm { get; set; }
        public bool InsertSupports { get; set; }
        public bool AddAnnotations { get; set; }
        public double RungSpacingMm { get; set; } // Khoảng cách bậc thang Ladder
        public string ElevationText { get; set; } // Cao độ lắp đặt TMC theo spec điện (VD: "+3.20m")
        public double StandardLengthM { get; set; } // Chiều dài tiêu chuẩn 1 cây máng theo spec điện (m, VD: 2.5 hoặc 3.0)
        public double TextHeightMm { get; set; } // Cỡ chữ ghi chú theo tỷ lệ bản vẽ (VD: 1/100 -> 200mm)
        public CableTrayMaterial Material { get; set; } // Vật liệu: STD / Kẽm / Nhúng nóng
        public string StdColorHex { get; set; } // Mã màu sơn tĩnh điện STD (VD: #CBD5E1, #EF4444)
        public string SourceElevationText { get; set; } // Cao độ gốc hút từ máng hiện hữu (ELOLD)
        public string TargetElevationText { get; set; } // Cao độ mới thiết lập trên Palette (ELNEW)
        public string ElevationTransitionMode { get; set; } // Chế độ chuyển cao độ đã chọn (OLD / Z45 / Z90)
        public TmcElbowStyle ElbowStyle { get; set; } // Kiểu Co ngang 90°/45° (FSTYLE)
        public TmcRiserStyle RiserStyle { get; set; } // Kiểu Trục đứng / Co Lên-Xuống / Tê mổ đáy / Chữ Z (RSTYLE)
        public TmcJunctionStyle JunctionStyle { get; set; } // Kiểu Tê & Chữ Thập (TSTYLE)
        public bool HasExplicitFittingStyle { get; set; } // Tuyến đã chọn kiểu phụ kiện trong XData chưa

        public string MaterialCode
        {
            get
            {
                if (Material == CableTrayMaterial.GalvanizedZinc) return "ZINC";
                if (Material == CableTrayMaterial.HotDipGalvanized) return "HDG";
                return "STD";
            }
        }

        public string MaterialShortLabel
        {
            get
            {
                if (Material == CableTrayMaterial.GalvanizedZinc) return "Kẽm";
                if (Material == CableTrayMaterial.HotDipGalvanized) return "Nhúng nóng";
                return "STD";
            }
        }

        public string MaterialFullLabel
        {
            get
            {
                if (Material == CableTrayMaterial.GalvanizedZinc) return "Tôn mạ kẽm";
                if (Material == CableTrayMaterial.HotDipGalvanized) return "Mạ kẽm nhúng nóng (HDG)";
                return "Sơn tĩnh điện (STD)";
            }
        }

        public CableTrayParams()
        {
            Type = CableTrayType.Trunking;
            WidthMm = 300.0;
            HeightMm = 100.0;
            ThicknessMm = 1.5;
            SupportSpacingM = 1.5;
            BendRadiusMm = 150.0;
            InsertSupports = true;
            AddAnnotations = true;
            RungSpacingMm = 250.0;
            ElevationText = "+3200mm";
            StandardLengthM = 2.5;
            TextHeightMm = 200.0;
            Material = CableTrayMaterial.PowderCoatedStd;
            StdColorHex = "#CBD5E1";
        }
    }

    public class CableTrayRouteResult
    {
        public string TypeName { get; set; }
        public string DimensionLabel { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public double ThicknessMm { get; set; }
        public double TotalLengthM { get; set; }
        public int SupportCount { get; set; }
        public int ElbowCount { get; set; }
        public int Elbow90Count { get; set; }
        public int Elbow45Count { get; set; }
        public int TeeCount { get; set; }
        public int CrossCount { get; set; }
        public int SegmentCount { get; set; }
        public double SheetMetalWeightKg { get; set; }
        public double StandardLengthM { get; set; }
        public int StandardStickCount { get; set; }
        public string ElevationText { get; set; }
        public string MaterialLabel { get; set; }
    }
}
