using System;
using System.Collections.Generic;

namespace TaiAiAddin.Models
{
    public enum LightingWireStyle
    {
        CurvedArc = 0,   // Dây cong Arc mềm chuẩn bản vẽ điện TCVN
        Orthogonal = 1   // Dây vuông góc Orthogonal
    }

    public enum LightingLayoutMode
    {
        Concept = 0,     // Bố trí nhanh Concept (đèn + dây Arc/Ortho)
        ShopDrawing = 1  // Shop Đèn Đầy Đủ (Ống điện + Hộp Box + Co 90° + Ống đứng Công tắc + Auto DIM + Nhãn dây/ống)
    }

    public class RoomLightingPreset
    {
        public string Name { get; set; }
        public double TargetLux { get; set; }
        public double WorkPlaneM { get; set; }
        public string StandardRef { get; set; }

        public override string ToString()
        {
            return string.Format("{0} ({1:0} lx)", Name, TargetLux);
        }
    }

    public class LuminaireSpec
    {
        public string Code { get; set; }
        public string DisplayName { get; set; }
        public double PowerW { get; set; }
        public double Lumen { get; set; }
        public double DefaultScale { get; set; }
        public double FixtureWidthMm { get; set; }
        public double FixtureDepthMm { get; set; }
        public double FixtureHeightMm { get; set; }
        public string FixtureShape { get; set; } // PANEL, TUBE, DOWNLIGHT, HIGHBAY, EMERGENCY
        public string VisibilityKeywords { get; set; }
        public string BlockName { get; set; }
        public string DwgFileName { get; set; }
        public bool IsEmergency { get; set; }

        public override string ToString()
        {
            return string.Format("{0} — {1:0}W / {2:0} lm", DisplayName, PowerW, Lumen);
        }
    }

    public class SwitchSpec
    {
        public string DisplayName { get; set; }
        public int Gangs { get; set; }
        public string BlockName { get; set; }
        public string DwgFileName { get; set; }

        public override string ToString()
        {
            return DisplayName;
        }
    }

    public class LightingPoint2D
    {
        public double X { get; set; }
        public double Y { get; set; }
        public LightingPoint2D() { }
        public LightingPoint2D(double x, double y) { X = x; Y = y; }
    }

    public class LightingDesignParams
    {
        public string RoomName { get; set; }
        public double TargetLux { get; set; }
        public double LengthMm { get; set; }
        public double WidthMm { get; set; }
        public double CeilingHeightMm { get; set; }
        public double SwitchElevationMm { get; set; }
        public double WorkPlaneMm { get; set; }
        public double MaintenanceFactor { get; set; }

        public LightingLayoutMode LayoutMode { get; set; }
        public LuminaireSpec Luminaire { get; set; }
        public string CustomBlockName { get; set; }
        public double BlockScale { get; set; }
        public double BlockRotationDeg { get; set; }

        public int Cols { get; set; }
        public int Rows { get; set; }
        public bool AutoCalculateGrid { get; set; }

        public SwitchSpec Switch { get; set; }
        public LightingWireStyle WireStyle { get; set; }
        public bool InsertSwitch { get; set; }
        public bool DrawWiring { get; set; }
        public bool AddCircuitLabels { get; set; }
        public bool AddEmergencyLight { get; set; }
        public bool AddShopDimensions { get; set; }
        public string CircuitPrefix { get; set; }
        public int StartCircuitIndex { get; set; }

        // Dữ liệu bao phòng thật từ AutoCAD (nếu đã pick)
        public bool HasCadRoom { get; set; }
        public double OriginX { get; set; }
        public double OriginY { get; set; }
        public double RoomAngleRad { get; set; }
        public List<LightingPoint2D> PolygonWcs { get; set; }

        public LightingDesignParams()
        {
            RoomName = "Văn phòng làm việc";
            TargetLux = 400.0;
            LengthMm = 8000.0;
            WidthMm = 6000.0;
            CeilingHeightMm = 3000.0;
            SwitchElevationMm = 1200.0;
            WorkPlaneMm = 800.0;
            MaintenanceFactor = 0.80;
            LayoutMode = LightingLayoutMode.ShopDrawing;
            BlockScale = 1.0;
            BlockRotationDeg = 0.0;
            Cols = 4;
            Rows = 3;
            AutoCalculateGrid = true;
            WireStyle = LightingWireStyle.CurvedArc;
            InsertSwitch = true;
            DrawWiring = true;
            AddCircuitLabels = true;
            AddEmergencyLight = false;
            AddShopDimensions = true;
            CircuitPrefix = "L";
            StartCircuitIndex = 1;
            PolygonWcs = new List<LightingPoint2D>();
        }
    }

    public class LightingCalcResult
    {
        public double AreaM2 { get; set; }
        public double MountingHeightM { get; set; }
        public double RoomIndexK { get; set; }
        public double UtilizationFactorU { get; set; }
        public int RequiredCount { get; set; }
        public int ActualCount { get; set; }
        public double AchievedLux { get; set; }
        public double TotalPowerW { get; set; }
        public double SpacingXMm { get; set; }
        public double SpacingYMm { get; set; }
        public double UniformityRatio { get; set; }
        public bool MeetsLux { get; set; }
        public bool MeetsUniformity { get; set; }
        public int CircuitCount { get; set; }

        // Kết quả tính toán tiết diện dây & cỡ ống theo Spec Ống Điện
        public double CircuitCurrentA { get; set; }
        public double WireSectionMm2 { get; set; }
        public string WireSpecText { get; set; }
        public string ConduitMaterialName { get; set; }
        public int ConduitDiameterMm { get; set; }
        public string ConduitSpecText { get; set; }
        public int RecommendedMcbA { get; set; }
    }
}
