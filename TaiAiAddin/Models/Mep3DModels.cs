using System;
using System.Collections.Generic;
using System.Globalization;

namespace TaiAiAddin.Models
{
    public enum Mep3DSystem
    {
        CableTray = 0,
        ElectricalConduit = 1,
        HvacDuct = 2,
        HvacPipe = 3,
        FireProtection = 4,
        PlumbingSupply = 5,
        PlumbingDrain = 6,
        Architecture2D = 7,
        ElectricalEquipment = 8, // Tủ điện MSB/DB/ATS/LP, Đèn, Công tắc, Ổ cắm, Cảm biến, Đầu báo
        ElectricalAccessory = 9  // Phụ kiện LOD300: Hộp chia ngả, Conduit Body, Locknut/Bushing, Kẹp C/Omega/SKI, Măng sông
    }

    public enum Mep3DShapeType
    {
        RectChannel = 0, // Thang/Máng/Khay cáp (có đáy, 2 thành bên có mép gấp C-flange, bậc thang nếu Ladder)
        RectBox = 1,     // Ống gió vuông/chữ nhật, FCU, Tủ điện, Pullbox
        RoundPipe = 2,   // Ống điện uPVC/EMT/IMC/FMC, Ống đồng, PCCC, CTN
        Cylinder = 3,    // Hộp chia ngả tròn, Đầu phun Sprinkler, Miệng gió tròn, Ty ren
        Line2D = 4,      // Nền 2D kiến trúc Z=0
        Lod300Assembly = 5 // Khối lắp ghép đa vật liệu LOD300 (Tủ điện, Box 1-4 ngả, Conduit Body, Đèn, Công tắc, Ổ cắm, Kẹp...)
    }

    public enum ElectricalLod300Kind
    {
        None = 0,
        PanelFloor = 1,
        PanelWall = 2,
        RoundBox1 = 3,
        RoundBox2 = 4,
        RoundBox2L = 5,
        RoundBox3 = 6,
        RoundBox4 = 7,
        ConduitBodyLB = 8,
        ConduitBodyLL = 9,
        ConduitBodyLR = 10,
        ConduitBodyT = 11,
        ConduitBodyC = 12,
        BoxConnector = 13,
        Coupling = 14,
        ClampC = 15,
        ClampOmega = 16,
        ClampSki = 17,
        ClampGround = 18,
        Elbow90 = 19,
        TeeFitting = 20,
        PullBox = 21,
        LightFixture = 22,
        EmergencyLight = 23,
        SwitchWall = 24,
        SocketWall = 25,
        MotionSensor = 26,
        SmokeDetector = 27,
        HeatDetector = 28,
        TraySupportUnistrut = 29,
        TrayElbow90 = 30,
        TrayElbow45 = 31,
        TrayElbowUpDown = 32,
        TrayTee = 33,
        TrayCross = 34,
        TrayReducer = 35,
        TrayRiserUp = 36,
        TrayRiserDown = 37,
        TrayVerticalTee = 38,
        TrayVerticalShaft = 39,
        VrvOutdoorUnit = 40,
        VrvIndoorUnit = 41,
        SkyAirOutdoorUnit = 42,
        HrvUnit = 43,
        TrayWallTee = 44,
        TrayWallElbow90 = 45,
        TrayRiserHorizTee = 46,
        TrayVerticalCross = 47
    }

    public class Mep3DPoint
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }

        public Mep3DPoint() { }

        public Mep3DPoint(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    public class Mep3DSegment
    {
        public Mep3DPoint Start { get; set; }
        public Mep3DPoint End { get; set; }
        public string LayerName { get; set; }
    }

    public class Mep3DItem
    {
        public string Id { get; set; }
        public string EntityHandle { get; set; }
        public Mep3DSystem System { get; set; }
        public Mep3DShapeType Shape { get; set; }
        public ElectricalLod300Kind LodKind { get; set; }
        public string SubType { get; set; }
        public string LayerName { get; set; }
        public string BlockName { get; set; }
        public string ColorHex { get; set; }
        public string HvacSystemCode { get; set; }
        public string TeeSpecRaw { get; set; }
        public string CrossWidthsRaw { get; set; }

        public double WidthMm { get; set; }
        public double DepthMm { get; set; }
        public double HeightMm { get; set; }
        public double DiameterMm { get; set; }
        public double ElevationMm { get; set; }
        public double TargetElevationMm { get; set; }
        public string ElevationText { get; set; }
        public double LengthMm { get; set; }

        public bool IsLadder { get; set; }
        public bool IsTrayPerforated { get; set; }
        public bool IsFlexible { get; set; }
        public bool IsSteel { get; set; }
        public bool IsWallMounted { get; set; }
        public string MaterialTag { get; set; }
        public string MaterialColorHex { get; set; }
        public bool HasExplicitElevation { get; set; }
        public bool ExcludeFromClash { get; set; }

        public List<Mep3DPoint> PathPoints { get; set; }
        public List<Mep3DPoint> FootprintPoly { get; set; }
        public List<int> OpenPortEdges { get; set; }
        public double BranchWidthMm { get; set; }
        public double EndHeightMm { get; set; }
        public Mep3DPoint Center { get; set; }
        public double RotationRad { get; set; }
        public double RollDeg { get; set; }
        public double ScaleY { get; set; }

        public double MinX { get; set; }
        public double MaxX { get; set; }
        public double MinY { get; set; }
        public double MaxY { get; set; }
        public double MinZ { get; set; }
        public double MaxZ { get; set; }

        public Mep3DItem()
        {
            PathPoints = new List<Mep3DPoint>();
            FootprintPoly = new List<Mep3DPoint>();
            OpenPortEdges = new List<int>();
        }

        public string SystemDisplayName
        {
            get { return GetSystemDisplayName(System); }
        }

        public string SizeSummary
        {
            get
            {
                if (LodKind == ElectricalLod300Kind.PanelFloor || LodKind == ElectricalLod300Kind.PanelWall)
                {
                    return string.Format(CultureInfo.InvariantCulture, "{0:0}×{1:0}×{2:0} mm", WidthMm, DepthMm, HeightMm);
                }
                if (Shape == Mep3DShapeType.RoundPipe || Shape == Mep3DShapeType.Cylinder ||
                    (Shape == Mep3DShapeType.Lod300Assembly && DiameterMm > 0.1 && WidthMm <= DiameterMm * 1.5))
                {
                    if (DiameterMm > 0.1)
                        return string.Format(CultureInfo.InvariantCulture, "Ø{0:0}", DiameterMm);
                }
                if (WidthMm > 0.1 && HeightMm > 0.1)
                    return string.Format(CultureInfo.InvariantCulture, "{0:0}×{1:0} mm", WidthMm, HeightMm);
                if (DiameterMm > 0.1)
                    return string.Format(CultureInfo.InvariantCulture, "Ø{0:0}", DiameterMm);
                return "-";
            }
        }

        public string ElevationDisplay
        {
            get
            {
                double m = ElevationMm / 1000.0;
                return string.Format(CultureInfo.InvariantCulture, "{0}{1:0.00}m", m >= 0 ? "+" : "", m);
            }
        }

        public string LengthDisplay
        {
            get
            {
                if (LengthMm <= 1.0) return "-";
                return string.Format(CultureInfo.InvariantCulture, "{0:0.00} m", LengthMm / 1000.0);
            }
        }

        public static string GetSystemDisplayName(Mep3DSystem sys)
        {
            switch (sys)
            {
                case Mep3DSystem.CableTray: return "Thang Máng Cáp (TMC)";
                case Mep3DSystem.ElectricalConduit: return "Ống Điện & Ống Thép";
                case Mep3DSystem.ElectricalEquipment: return "Tủ Điện & Thiết Bị Điện";
                case Mep3DSystem.ElectricalAccessory: return "Phụ Kiện Ống LOD300";
                case Mep3DSystem.HvacDuct: return "Ống Gió ĐHKK";
                case Mep3DSystem.HvacPipe: return "Ống Đồng & Nước Ngưng ĐHKK";
                case Mep3DSystem.FireProtection: return "Phòng Cháy Chữa Cháy (PCCC)";
                case Mep3DSystem.PlumbingSupply: return "Cấp Nước (CTN)";
                case Mep3DSystem.PlumbingDrain: return "Thoát Nước (CTN)";
                default: return "Nền Kiến Trúc 2D";
            }
        }

        public static string GetDefaultSystemColor(Mep3DSystem sys)
        {
            switch (sys)
            {
                case Mep3DSystem.CableTray: return "#00E5FF";
                case Mep3DSystem.ElectricalConduit: return "#FF9100";
                case Mep3DSystem.ElectricalEquipment: return "#E2E8F0";
                case Mep3DSystem.ElectricalAccessory: return "#94A3B8";
                case Mep3DSystem.HvacDuct: return "#38BDF8";
                case Mep3DSystem.HvacPipe: return "#F59E0B";
                case Mep3DSystem.FireProtection: return "#FF3B30";
                case Mep3DSystem.PlumbingSupply: return "#2563EB";
                case Mep3DSystem.PlumbingDrain: return "#10B981";
                default: return "#475569";
            }
        }
    }

    public class Mep3DClash
    {
        public int Index { get; set; }
        public string ItemAId { get; set; }
        public string ItemBId { get; set; }
        public string HandleA { get; set; }
        public string HandleB { get; set; }
        public Mep3DSystem SystemA { get; set; }
        public Mep3DSystem SystemB { get; set; }
        public string LabelA { get; set; }
        public string LabelB { get; set; }
        public Mep3DPoint Location { get; set; }
        public double OverlapMm { get; set; }

        public string SystemPair
        {
            get { return Mep3DItem.GetSystemDisplayName(SystemA) + " × " + Mep3DItem.GetSystemDisplayName(SystemB); }
        }

        public string LocationText
        {
            get
            {
                if (Location == null) return "-";
                return string.Format(CultureInfo.InvariantCulture, "EL +{0:0.00}m", Location.Z / 1000.0);
            }
        }

        public string Summary
        {
            get
            {
                return string.Format(CultureInfo.InvariantCulture,
                    "#{0}: {1} đụng {2} (EL {3:+0.00;-0.00}m, chồng {4:0}mm)",
                    Index, LabelA, LabelB, Location != null ? Location.Z / 1000.0 : 0.0, OverlapMm);
            }
        }
    }

    public class Mep3DSceneSettings
    {
        public double DefaultTmcElevMm { get; set; }
        public double DefaultConduitElevMm { get; set; }
        public double DefaultDuctElevMm { get; set; }
        public double DefaultHvacPipeElevMm { get; set; }
        public double DefaultFireElevMm { get; set; }
        public double DefaultPlumbSupplyElevMm { get; set; }
        public double DefaultPlumbDrainElevMm { get; set; }
        public double CeilingHeightMm { get; set; }
        public double ClashToleranceMm { get; set; }
        public bool IncludeArchitecture2D { get; set; }
        public bool SelectionOnly { get; set; }

        public Mep3DSceneSettings()
        {
            DefaultTmcElevMm = 3200.0;
            DefaultConduitElevMm = 3200.0;
            DefaultDuctElevMm = 3000.0;
            DefaultHvacPipeElevMm = 3100.0;
            DefaultFireElevMm = 3400.0;
            DefaultPlumbSupplyElevMm = 3300.0;
            DefaultPlumbDrainElevMm = 2850.0;
            CeilingHeightMm = 3600.0;
            ClashToleranceMm = 10.0;
            IncludeArchitecture2D = true;
            SelectionOnly = false;
        }
    }

    public class Mep3DSceneData
    {
        public string DrawingName { get; set; }
        public DateTime ExtractedAt { get; set; }
        public Mep3DSceneSettings Settings { get; set; }
        public List<Mep3DItem> Items { get; set; }
        public List<Mep3DSegment> ArchLines { get; set; }
        public List<Mep3DClash> Clashes { get; set; }

        public double OriginX { get; set; }
        public double OriginY { get; set; }
        public double MinX { get; set; }
        public double MaxX { get; set; }
        public double MinY { get; set; }
        public double MaxY { get; set; }
        public double MinZ { get; set; }
        public double MaxZ { get; set; }

        public Mep3DSceneData()
        {
            Items = new List<Mep3DItem>();
            ArchLines = new List<Mep3DSegment>();
            Clashes = new List<Mep3DClash>();
            Settings = new Mep3DSceneSettings();
            ExtractedAt = DateTime.Now;
        }
    }
}
