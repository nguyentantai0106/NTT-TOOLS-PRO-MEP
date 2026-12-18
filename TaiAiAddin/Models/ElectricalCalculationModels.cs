using System;
using System.Collections.Generic;

namespace TaiAiAddin.Models
{
    /// <summary>
    /// Phương pháp lắp đặt cáp theo IEC 60364-5-52 / TCVN 7447-5-52
    /// </summary>
    public enum CableInstallationMethod
    {
        MethodE_TrayMultiCore = 0,     // E: Cáp đa lõi trên khay cáp đục lỗ / thang cáp (phổ biến nhất cho tuyến chính)
        MethodF_TraySingleCore = 1,    // F: Cáp 1 lõi trên khay/thang cáp (trefoil chạm nhau)
        MethodC_ClippedDirect = 2,     // C: Cáp kẹp trực tiếp lên tường/trần
        MethodB2_ConduitMultiCore = 3, // B2: Cáp đa lõi luồn trong ống / máng kín
        MethodB1_ConduitSingleCore = 4,// B1: Dây đơn luồn trong ống / máng kín (phổ biến cho chiếu sáng/ổ cắm)
        MethodA1_InsulatedWall = 5,    // A1: Ống trong tường cách nhiệt
        MethodD1_BuriedDuct = 6        // D1: Cáp luồn trong ống chôn ngầm dưới đất
    }

    /// <summary>
    /// Loại cách điện ruột đồng theo IEC 60364-5-52
    /// </summary>
    public enum CableInsulationType
    {
        XLPE_90C = 0, // Cách điện XLPE (90°C, k = 143)
        PVC_70C = 1   // Cách điện PVC (70°C, k = 115)
    }

    /// <summary>
    /// Trạng thái kiểm toán kỹ thuật theo IEC / TCVN
    /// </summary>
    public enum ElectricalAuditStatus
    {
        Pass = 0,
        Warning = 1,
        Fail = 2
    }

    /// <summary>
    /// Cấu hình tiêu chuẩn nguồn và tính toán dự án
    /// </summary>
    public class PowerSourceDesignModel
    {
        public string ProjectName { get; set; }
        public string EngineerName { get; set; }
        public double NominalLineVoltageV { get; set; }         // 400V / 380V
        public double UpstreamShortCircuitMVA { get; set; }     // Công suất ngắn mạch lưới trung áp Sk'' (MVA), mặc định 250 MVA
        public double AmbientTempC { get; set; }                // Nhiệt độ môi trường thiết kế (°C), mặc định 35°C VN
        public double GroundTempC { get; set; }                 // Nhiệt độ đất (°C), mặc định 25°C VN
        public bool IsPrivateSubstation { get; set; }           // Trạm MBA riêng (cho phép sụt áp 6%/8% theo IEC 60364-5-52)
        public double MaxLightingDropPercent { get; set; }      // Ngưỡng sụt áp Chiếu sáng (3% hoặc 6%)
        public double MaxPowerDropPercent { get; set; }         // Ngưỡng sụt áp Động lực (5% hoặc 8%)

        // Cấu hình Trạm Biến Áp (MBA)
        public bool AutoSelectTransformer { get; set; }
        public double TransformerKVA { get; set; }              // Công suất chọn (kVA)
        public int TransformerCount { get; set; }               // Số máy (1 hoặc 2)
        public double TransformerUkPercent { get; set; }        // Điện áp ngắn mạch uk% (4% - 6%)
        public double TransformerPkPercent { get; set; }        // Tổn thất ngắn mạch đồng Pk% (~1.0% - 1.3%)
        public double TransformerTargetLoadRatio { get; set; }  // Hệ số mang tải mục tiêu (0.80 = 80%)

        // Cấu hình Máy Phát Điện Dự Phòng (MPĐ)
        public bool HasGenerator { get; set; }
        public double GeneratorKVA { get; set; }                // Công suất chọn MPĐ (kVA)
        public double GeneratorPowerFactor { get; set; }        // cos(phi) định mức MPĐ (0.80)
        public double GeneratorXdSubPercent { get; set; }       // Điện kháng siêu quá độ X''d (%) (~15%)
        public double LargestMotorStartKW { get; set; }         // Động cơ lớn nhất khởi động từ MPĐ

        // Kết quả tổng hợp toàn dự án
        public double TotalInstalledKW { get; set; }
        public double TotalDemandKW { get; set; }
        public double TotalDemandKVA { get; set; }
        public double TotalReactiveKvar { get; set; }
        public double SystemPowerFactor { get; set; }
        public double EssentialDemandKW { get; set; }
        public double EssentialDemandKVA { get; set; }
        public double TransformerLoadPercent { get; set; }
        public double GeneratorLoadPercent { get; set; }
        public double RecommendedTransformerKVA { get; set; }
        public double RecommendedGeneratorKVA { get; set; }
        public double TotalCapacitorKvar { get; set; }

        public PowerSourceDesignModel()
        {
            ProjectName = "DỰ ÁN HỆ THỐNG ĐIỆN MEP";
            EngineerName = "KS. Nguyễn Tấn Tài";
            NominalLineVoltageV = 400.0;
            UpstreamShortCircuitMVA = 250.0;
            AmbientTempC = 35.0;
            GroundTempC = 25.0;
            IsPrivateSubstation = false;
            MaxLightingDropPercent = 3.0;
            MaxPowerDropPercent = 5.0;

            AutoSelectTransformer = true;
            TransformerKVA = 1000.0;
            TransformerCount = 1;
            TransformerUkPercent = 5.0;
            TransformerPkPercent = 1.15;
            TransformerTargetLoadRatio = 0.80;

            HasGenerator = true;
            GeneratorKVA = 400.0;
            GeneratorPowerFactor = 0.80;
            GeneratorXdSubPercent = 15.0;
            LargestMotorStartKW = 15.0;
        }
    }

    /// <summary>
    /// Kết quả tính toán ngắn mạch tại một nút thanh cái hoặc cuối lộ theo IEC 60909
    /// </summary>
    public class ShortCircuitNodeResult
    {
        public string NodeName { get; set; }
        public string ParentNodeName { get; set; }
        public double ResistanceMaxMOhm { get; set; }   // R tổng ở 20°C (mΩ) cho Isc3max
        public double ReactanceMOhm { get; set; }       // X tổng (mΩ)
        public double ImpedanceMaxMOhm { get; set; }    // Z tổng (mΩ)
        public double Isc3MaxKA { get; set; }           // Dòng ngắn mạch 3 pha cực đại (kA)
        public double PeakIpKA { get; set; }            // Dòng ngắn mạch xung kích đỉnh ip (kA)
        public double KappaFactor { get; set; }         // Hệ số xung kích κ
        public double Isc1MinA { get; set; }            // Dòng ngắn mạch 1 pha cực tiểu (A)
        public string RecommendedIcu { get; set; }      // Dòng cắt khuyến nghị (10kA/15kA/25kA/36kA/50kA/65kA)
        public double UpstreamDropPercent { get; set; } // Sụt áp tích lũy từ nguồn đến thanh cái nút này (%)
    }

    /// <summary>
    /// Kết quả kiểm toán đầy đủ một lộ tải (Cáp + CB + Sụt áp + Ngắn mạch + Ổn định nhiệt)
    /// </summary>
    public class CircuitAuditRow
    {
        public string PanelName { get; set; }
        public string CircuitNumber { get; set; }
        public string LoadName { get; set; }
        public string LoadType { get; set; }
        public string PhaseLabel { get; set; }
        public double PowerKW { get; set; }
        public double CosPhi { get; set; }
        public double CurrentIbA { get; set; }
        public int BreakerInA { get; set; }
        public string BreakerSpec { get; set; }
        public string InstallMethodCode { get; set; }
        public string InsulationLabel { get; set; }
        public int ParallelRuns { get; set; }
        public string ConductorSize { get; set; }
        public string CableSpec { get; set; }
        public double BaseAmpacityI0A { get; set; }
        public double KtFactor { get; set; }
        public double KgFactor { get; set; }
        public double AllowableIzA { get; set; }
        public double LengthM { get; set; }
        public double SegmentDropPercent { get; set; }
        public double CumulativeDropPercent { get; set; }
        public double MaxAllowedDropPercent { get; set; }
        public double Isc3EndKA { get; set; }
        public double Isc1MinEndA { get; set; }
        public double MinThermalAreaMm2 { get; set; }
        public double ActualAreaMm2 { get; set; }
        public bool AmpacityOk { get; set; }
        public bool VoltageDropOk { get; set; }
        public bool ThermalOk { get; set; }
        public bool ProtectionOk { get; set; }
        public ElectricalAuditStatus Status { get; set; }
        public string StatusText { get; set; }
        public string AuditNote { get; set; }
        public ElectricalLoad SourceLoad { get; set; }
        public ElectricalPanel SourcePanel { get; set; }
    }

    /// <summary>
    /// Nút hiển thị trên cây phân cấp tủ điện (TreeView WPF)
    /// </summary>
    public class PanelTreeNodeItem
    {
        public string PanelName { get; set; }
        public string ParentName { get; set; }
        public ElectricalPanel Panel { get; set; }
        public ShortCircuitNodeResult ShortCircuit { get; set; }
        public string SummaryLine { get; set; }
        public string StatusBadge { get; set; }
        public List<PanelTreeNodeItem> Children { get; set; }

        public PanelTreeNodeItem()
        {
            Children = new List<PanelTreeNodeItem>();
        }
    }

    /// <summary>
    /// Tổng hợp toàn mạng điện đa tủ của dự án
    /// </summary>
    public class ElectricalProjectNetwork
    {
        public PowerSourceDesignModel SourceConfig { get; set; }
        public List<ElectricalPanel> Panels { get; set; }
        public List<PanelTreeNodeItem> RootNodes { get; set; }
        public Dictionary<string, ShortCircuitNodeResult> BusbarShortCircuits { get; set; }
        public List<CircuitAuditRow> AuditRows { get; set; }
        public int PassCount { get; set; }
        public int WarningCount { get; set; }
        public int FailCount { get; set; }

        public ElectricalProjectNetwork()
        {
            SourceConfig = new PowerSourceDesignModel();
            Panels = new List<ElectricalPanel>();
            RootNodes = new List<PanelTreeNodeItem>();
            BusbarShortCircuits = new Dictionary<string, ShortCircuitNodeResult>(StringComparer.OrdinalIgnoreCase);
            AuditRows = new List<CircuitAuditRow>();
        }
    }
}
