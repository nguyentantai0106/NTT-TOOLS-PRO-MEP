using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.Geometry;

namespace TaiAiAddin.Models
{
    public enum SocketCategory
    {
        Wall1P = 0,          // Ổ cắm đơn / đôi 3 cực / USB (1P 220V, EL +300mm)
        WaterproofIp55 = 1,  // Ổ cắm chống nước IP55 (1P 220V, EL +1100mm)
        FloorBox = 2,        // Ổ cắm âm sàn 120x120 (1P 220V + RJ45, EL +0mm)
        Industrial3P5W = 3,  // Ổ cắm công nghiệp 3 Pha 5 dây (3P+N+PE, 380V, EL +1200mm)
        Industrial3P4W = 4,  // Ổ cắm công nghiệp 3 Pha 4 dây (3P+PE, 380V, EL +1200mm)
        FcuPower = 5,        // Ổ cắm / Công tắc cấp nguồn FCU & ĐHKK (1P 20A/25A, EL +2800mm)
        ElvData = 6          // Ổ điện nhẹ: LAN RJ45 Đơn/Đôi, TV, RJ11 (EL +300mm)
    }

    public enum SocketPlacementMode
    {
        PickPoints = 0,              // Chấm từng điểm (tự xoay áp sát tường gần nhất)
        AlongWallSpacing = 1,        // Rải dọc đoạn tường theo bước S (mm)
        RoomPerimeterOrFloorGrid = 2 // Quét phòng (Polyline / 2 góc) rải chu vi tường hoặc lưới âm sàn
    }

    public enum SocketLayoutMode
    {
        Concept = 0,     // Thiết kế Concept: chèn block + dây cong/vuông + gạch chéo số dây ///
        ShopDrawing = 1  // Shop Ổ Cắm: ống theo Spec Ống + Box chia ngả + Co 90° lên/xuống + Auto DIM
    }

    public enum SocketRoutingPlane
    {
        AutoByCategory = 0, // Tự động: Tường(+300) & Âm sàn(+0) đi âm sàn (-50mm); IP55/3P/FCU đi trần
        UnderFloor = 1,     // Ép đi âm sàn (-50mm) uốn 90° lên ổ cắm
        CeilingDrop = 2     // Ép đi trên trần (EL trần) thả 90° xuống ổ cắm
    }

    public enum SocketWireStyle
    {
        CurvedArc = 0,
        Orthogonal = 1
    }

    public class SocketSpec
    {
        public string Code { get; set; }
        public string Name { get; set; }
        public SocketCategory Category { get; set; }
        public string DwgFileName { get; set; }
        public int Phases { get; set; }          // 1 hoặc 3 (0 cho ELV)
        public int WireCount { get; set; }       // 3 (1P+N+PE), 4 (3P+PE), 5 (3P+N+PE), 1 (ELV)
        public int RatedCurrentA { get; set; }   // 16, 20, 25, 32, 63
        public double UnitPowerW { get; set; }   // Công suất quy đổi mỗi ổ (W)
        public double DefaultElevMm { get; set; }
        public double WidthMm { get; set; }
        public double DepthMm { get; set; }
        public double HeightMm { get; set; }
        public string DefaultPrefix { get; set; }
        public int MaxPerCircuit { get; set; }
        public bool DefaultUnderFloor { get; set; }

        public override string ToString()
        {
            if (Phases == 0)
                return string.Format("{0} — EL +{1:0}mm", Name, DefaultElevMm);
            return string.Format("{0} ({1}A, {2:0}W) — EL +{3:0}mm", Name, RatedCurrentA, UnitPowerW, DefaultElevMm);
        }
    }

    public class SocketDesignParams
    {
        public string RoomName { get; set; }
        public double LengthMm { get; set; }
        public double WidthMm { get; set; }
        public double CeilingHeightMm { get; set; }
        public double FloorConduitElMm { get; set; }

        public SocketSpec SelectedSocket { get; set; }
        public double InstallElevMm { get; set; }
        public int CustomRatedCurrentA { get; set; } // Cho phép đổi 16A/32A/63A trên 3P hoặc 16A/20A/25A trên FCU
        public SocketPlacementMode PlacementMode { get; set; }
        public SocketLayoutMode LayoutMode { get; set; }
        public SocketRoutingPlane RoutingPlane { get; set; }
        public SocketWireStyle WireStyle { get; set; }

        public double WallSpacingMm { get; set; }    // Bước rải dọc tường (mặc định 2500mm)
        public int FloorGridCols { get; set; }       // Lưới cột khi rải âm sàn / FCU trong phòng
        public int FloorGridRows { get; set; }       // Lưới hàng khi rải âm sàn / FCU trong phòng
        public int MaxSocketsPerCircuit { get; set; }
        public string CircuitPrefix { get; set; }
        public int StartCircuitIndex { get; set; }
        public double BlockScale { get; set; }
        public string CustomBlockName { get; set; }

        public bool DrawWiring { get; set; }
        public bool AddWireTicks { get; set; }       // Vẽ gạch chéo số dây (/// = 3 dây, //// = 4 dây, ///// = 5 dây)
        public bool AddCircuitLabels { get; set; }
        public bool AddShopDimensions { get; set; }

        // Dữ liệu phòng từ CAD
        public bool HasCadRoom { get; set; }
        public double OriginX { get; set; }
        public double OriginY { get; set; }
        public List<Point2d> PolygonWcs { get; set; }

        public SocketDesignParams()
        {
            RoomName = "Văn phòng / Khu vực";
            LengthMm = 8000.0;
            WidthMm = 6000.0;
            CeilingHeightMm = 3000.0;
            FloorConduitElMm = -50.0;
            InstallElevMm = 300.0;
            CustomRatedCurrentA = 16;
            PlacementMode = SocketPlacementMode.PickPoints;
            LayoutMode = SocketLayoutMode.ShopDrawing;
            RoutingPlane = SocketRoutingPlane.AutoByCategory;
            WireStyle = SocketWireStyle.CurvedArc;
            WallSpacingMm = 2500.0;
            FloorGridCols = 2;
            FloorGridRows = 2;
            MaxSocketsPerCircuit = 8;
            CircuitPrefix = "S";
            StartCircuitIndex = 1;
            BlockScale = 1.0;
            CustomBlockName = "";
            DrawWiring = true;
            AddWireTicks = true;
            AddCircuitLabels = true;
            AddShopDimensions = true;
            PolygonWcs = new List<Point2d>();
        }
    }

    public class SocketCalcResult
    {
        public int EstimatedSocketCount { get; set; }
        public int CircuitCount { get; set; }
        public double TotalPowerW { get; set; }
        public double DiversityFactorKs { get; set; }
        public double DemandPowerW { get; set; }
        public double CircuitCurrentA { get; set; }
        public string ProtectionText { get; set; }   // VD: RCBO 1P+N 20A 30mA / RCBO 3P+N 32A 30mA / MCB 3P 32A
        public int RecommendedCbA { get; set; }
        public bool IsThreePhase { get; set; }
        public bool IsRcbo { get; set; }
        public int WireCount { get; set; }
        public double WireSectionMm2 { get; set; }
        public string WireSpecText { get; set; }     // VD: Cu/PVC 2x2.5+E2.5mm² | 4x6+E6mm² | 3x6+E6mm²
        public int ConduitDiameterMm { get; set; }
        public string ConduitSpecText { get; set; }  // VD: uPVC Ø20 | uPVC Ø25 | EMT Ø32
        public bool EffectiveUnderFloor { get; set; }
        public double EffectiveConduitElMm { get; set; }
    }

    public static class SocketCatalog
    {
        public static List<SocketSpec> GetSockets()
        {
            return new List<SocketSpec>
            {
                new SocketSpec
                {
                    Code = "OC-DOI",
                    Name = "Ổ cắm đôi 3 cực có tiếp địa (16A)",
                    Category = SocketCategory.Wall1P,
                    DwgFileName = "NTT-OCam-Doi3Cuc-70x120.dwg",
                    Phases = 1, WireCount = 3, RatedCurrentA = 16, UnitPowerW = 300,
                    DefaultElevMm = 300, WidthMm = 120, DepthMm = 45, HeightMm = 70,
                    DefaultPrefix = "S", MaxPerCircuit = 8, DefaultUnderFloor = true
                },
                new SocketSpec
                {
                    Code = "OC-DON",
                    Name = "Ổ cắm đơn 3 cực có tiếp địa (16A)",
                    Category = SocketCategory.Wall1P,
                    DwgFileName = "NTT-OCam-Don3Cuc-70x120.dwg",
                    Phases = 1, WireCount = 3, RatedCurrentA = 16, UnitPowerW = 200,
                    DefaultElevMm = 300, WidthMm = 120, DepthMm = 45, HeightMm = 70,
                    DefaultPrefix = "S", MaxPerCircuit = 10, DefaultUnderFloor = true
                },
                new SocketSpec
                {
                    Code = "OC-USB",
                    Name = "Ổ cắm đôi 3 cực + Sạc USB (16A)",
                    Category = SocketCategory.Wall1P,
                    DwgFileName = "NTT-OCam-DoiUSB-70x120.dwg",
                    Phases = 1, WireCount = 3, RatedCurrentA = 16, UnitPowerW = 350,
                    DefaultElevMm = 300, WidthMm = 120, DepthMm = 45, HeightMm = 70,
                    DefaultPrefix = "S", MaxPerCircuit = 8, DefaultUnderFloor = true
                },
                new SocketSpec
                {
                    Code = "OC-IP55",
                    Name = "Ổ cắm chống nước IP55 có nắp đậy (16A)",
                    Category = SocketCategory.WaterproofIp55,
                    DwgFileName = "NTT-OCam-ChongNuoc-IP55-86x86.dwg",
                    Phases = 1, WireCount = 3, RatedCurrentA = 16, UnitPowerW = 500,
                    DefaultElevMm = 1100, WidthMm = 86, DepthMm = 65, HeightMm = 86,
                    DefaultPrefix = "SWP", MaxPerCircuit = 6, DefaultUnderFloor = false
                },
                new SocketSpec
                {
                    Code = "OC-AMSAN",
                    Name = "Ổ cắm âm sàn 120×120 (Đôi 3 cực + RJ45)",
                    Category = SocketCategory.FloorBox,
                    DwgFileName = "NTT-OCam-AmSan-120x120.dwg",
                    Phases = 1, WireCount = 3, RatedCurrentA = 16, UnitPowerW = 400,
                    DefaultElevMm = 0, WidthMm = 120, DepthMm = 120, HeightMm = 55,
                    DefaultPrefix = "SF", MaxPerCircuit = 6, DefaultUnderFloor = true
                },
                new SocketSpec
                {
                    Code = "OC-3P5D",
                    Name = "Ổ cắm công nghiệp 3 Pha 5 dây (3P+N+PE, CEE Đỏ)",
                    Category = SocketCategory.Industrial3P5W,
                    DwgFileName = "NTT-OCam-3P5Day-32A.dwg",
                    Phases = 3, WireCount = 5, RatedCurrentA = 32, UnitPowerW = 12000,
                    DefaultElevMm = 1200, WidthMm = 110, DepthMm = 120, HeightMm = 160,
                    DefaultPrefix = "3P5-", MaxPerCircuit = 1, DefaultUnderFloor = false
                },
                new SocketSpec
                {
                    Code = "OC-3P4D",
                    Name = "Ổ cắm công nghiệp 3 Pha 4 dây (3P+PE, CEE)",
                    Category = SocketCategory.Industrial3P4W,
                    DwgFileName = "NTT-OCam-3P4Day-32A.dwg",
                    Phases = 3, WireCount = 4, RatedCurrentA = 32, UnitPowerW = 12000,
                    DefaultElevMm = 1200, WidthMm = 110, DepthMm = 120, HeightMm = 160,
                    DefaultPrefix = "3P4-", MaxPerCircuit = 1, DefaultUnderFloor = false
                },
                new SocketSpec
                {
                    Code = "OC-FCU",
                    Name = "Ổ cắm / Công tắc cấp nguồn FCU & Điều hòa (20A)",
                    Category = SocketCategory.FcuPower,
                    DwgFileName = "NTT-OCam-FCU-20A.dwg",
                    Phases = 1, WireCount = 3, RatedCurrentA = 20, UnitPowerW = 2200,
                    DefaultElevMm = 2800, WidthMm = 90, DepthMm = 55, HeightMm = 90,
                    DefaultPrefix = "FCU", MaxPerCircuit = 2, DefaultUnderFloor = false
                },
                new SocketSpec
                {
                    Code = "LAN-DOI",
                    Name = "Ổ mạng Internet LAN RJ45 Đôi",
                    Category = SocketCategory.ElvData,
                    DwgFileName = "NTT-OMang-RJ45-Doi-70x120.dwg",
                    Phases = 0, WireCount = 2, RatedCurrentA = 0, UnitPowerW = 0,
                    DefaultElevMm = 300, WidthMm = 120, DepthMm = 45, HeightMm = 70,
                    DefaultPrefix = "LAN", MaxPerCircuit = 12, DefaultUnderFloor = true
                },
                new SocketSpec
                {
                    Code = "LAN-DON",
                    Name = "Ổ mạng Internet LAN RJ45 Đơn",
                    Category = SocketCategory.ElvData,
                    DwgFileName = "NTT-OMang-RJ45-Don-70x120.dwg",
                    Phases = 0, WireCount = 1, RatedCurrentA = 0, UnitPowerW = 0,
                    DefaultElevMm = 300, WidthMm = 120, DepthMm = 45, HeightMm = 70,
                    DefaultPrefix = "LAN", MaxPerCircuit = 12, DefaultUnderFloor = true
                },
                new SocketSpec
                {
                    Code = "TV-COAX",
                    Name = "Ổ truyền hình TV (Cáp đồng trục)",
                    Category = SocketCategory.ElvData,
                    DwgFileName = "NTT-ODienNhe-TV-70x120.dwg",
                    Phases = 0, WireCount = 1, RatedCurrentA = 0, UnitPowerW = 0,
                    DefaultElevMm = 300, WidthMm = 120, DepthMm = 45, HeightMm = 70,
                    DefaultPrefix = "TV", MaxPerCircuit = 12, DefaultUnderFloor = true
                }
            };
        }
    }
}
