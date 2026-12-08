using System;
using System.Collections.Generic;
using System.Windows.Media.Media3D;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    public enum Lod300PrimType
    {
        Box = 0,
        Cylinder = 1,
        TorusXY = 2
    }

    /// <summary>
    /// Một chi tiết hình học LOD300 đơn giản (Box hoặc Cylinder) đặt trong hệ tọa độ cục bộ (mét),
    /// dùng chung 100% cho cả WPF Viewport3D DirectX và WebGL Three.js!
    /// </summary>
    public class Lod300Part
    {
        public Lod300PrimType Type { get; set; }
        public string ColorHex { get; set; }
        public bool IsEmissive { get; set; }

        // Hệ cục bộ (mét) quanh tâm block trước khi xoay theo RotationRad & dịch tới Center
        public double LocalX { get; set; }
        public double LocalY { get; set; }
        public double LocalZ { get; set; }

        // Với Box: SizeX, SizeY, SizeZ (tâm tại LocalX, LocalY, LocalZ)
        public double SizeX { get; set; }
        public double SizeY { get; set; }
        public double SizeZ { get; set; }

        // Với Cylinder: đi từ điểm (LocalX, LocalY, LocalZ) đến (EndX, EndY, EndZ) với bán kính Radius
        public double EndX { get; set; }
        public double EndY { get; set; }
        public double EndZ { get; set; }
        public double Radius { get; set; }
        public int Sides { get; set; }
    }

    public class Lod300ColoredMesh
    {
        public string ColorHex { get; set; }
        public bool IsEmissive { get; set; }
        public MeshGeometry3D Mesh { get; set; }
    }

    /// <summary>
    /// Bộ dựng hình học LOD300 đa vật liệu cho toàn bộ 322 Block Hệ Điện:
    /// Tủ điện (MSB/ATS/MCC/DB/LP), Hộp chia ngả 1-4 ngả, Conduit Body (LB/LL/LR/T/C),
    /// Đầu nối hộp Locknut+Bushing xanh, Kẹp C/Omega/SKI/Tiếp địa, Măng sông, Co/Tê đúc,
    /// Hộp kéo dây, Đèn LED/Sự cố, Công tắc, Ổ cắm, Cảm biến, Đầu báo khói/nhiệt, TMC & Giá đỡ Unistrut.
    /// </summary>
    public static class ElectricalLod300MeshBuilder
    {
        private const double ScaleM = 0.001;

        public static List<Lod300Part> BuildParts(Mep3DItem it, double ceilingHeightMm)
        {
            List<Lod300Part> parts = new List<Lod300Part>();
            if (it == null || it.LodKind == ElectricalLod300Kind.None) return parts;

            double d = Math.Max(16.0, it.DiameterMm > 0.1 ? it.DiameterMm : 20.0) * ScaleM;
            double w = Math.Max(40.0, it.WidthMm > 0.1 ? it.WidthMm : 100.0) * ScaleM;
            double dep = Math.Max(40.0, it.DepthMm > 0.1 ? it.DepthMm : w / ScaleM) * ScaleM;
            double h = Math.Max(30.0, it.HeightMm > 0.1 ? it.HeightMm : 100.0) * ScaleM;

            string bodyCol = it.IsSteel ? "#CBD5E1" : (string.IsNullOrEmpty(it.ColorHex) ? "#FF9100" : it.ColorHex);
            string lidCol = it.IsSteel ? "#E2E8F0" : "#F59E0B";
            string screwCol = "#475569";

            switch (it.LodKind)
            {
                case ElectricalLod300Kind.PanelFloor:
                case ElectricalLod300Kind.PanelWall:
                    BuildPanelParts(parts, w, dep, h, it.LodKind == ElectricalLod300Kind.PanelFloor, it.BlockName);
                    break;

                case ElectricalLod300Kind.RoundBox1:
                case ElectricalLod300Kind.RoundBox2:
                case ElectricalLod300Kind.RoundBox2L:
                case ElectricalLod300Kind.RoundBox3:
                case ElectricalLod300Kind.RoundBox4:
                    BuildRoundBoxParts(parts, it.LodKind, d, it.IsSteel, bodyCol, lidCol, screwCol);
                    break;

                case ElectricalLod300Kind.ConduitBodyLB:
                case ElectricalLod300Kind.ConduitBodyLL:
                case ElectricalLod300Kind.ConduitBodyLR:
                case ElectricalLod300Kind.ConduitBodyT:
                case ElectricalLod300Kind.ConduitBodyC:
                    BuildConduitBodyParts(parts, it.LodKind, d);
                    break;

                case ElectricalLod300Kind.BoxConnector:
                    BuildBoxConnectorParts(parts, d, bodyCol);
                    break;

                case ElectricalLod300Kind.Coupling:
                    BuildCouplingParts(parts, d, it.IsSteel, bodyCol);
                    break;

                case ElectricalLod300Kind.ClampC:
                case ElectricalLod300Kind.ClampOmega:
                case ElectricalLod300Kind.ClampSki:
                case ElectricalLod300Kind.ClampGround:
                    BuildClampParts(parts, it.LodKind, d, it.IsSteel, bodyCol);
                    break;

                case ElectricalLod300Kind.Elbow90:
                    BuildElbow90Parts(parts, d, it.IsSteel, bodyCol, lidCol);
                    break;

                case ElectricalLod300Kind.TeeFitting:
                    BuildTeeParts(parts, d, it.IsSteel, bodyCol, lidCol);
                    break;

                case ElectricalLod300Kind.PullBox:
                    BuildPullBoxParts(parts, w, dep, h, bodyCol, lidCol, it.IsWallMounted);
                    break;

                case ElectricalLod300Kind.LightFixture:
                    BuildLightFixtureParts(parts, w, dep, h);
                    break;

                case ElectricalLod300Kind.EmergencyLight:
                    BuildEmergencyLightParts(parts, w, dep, h);
                    break;

                case ElectricalLod300Kind.SwitchWall:
                    BuildSwitchParts(parts, it.BlockName);
                    break;

                case ElectricalLod300Kind.SocketWall:
                    BuildSocketParts(parts, it.BlockName);
                    break;

                case ElectricalLod300Kind.MotionSensor:
                    BuildMotionSensorParts(parts);
                    break;

                case ElectricalLod300Kind.SmokeDetector:
                case ElectricalLod300Kind.HeatDetector:
                    BuildDetectorParts(parts, it.LodKind == ElectricalLod300Kind.HeatDetector);
                    break;

                case ElectricalLod300Kind.TraySupportUnistrut:
                    BuildTraySupportParts(parts, w, h, it.ElevationMm * ScaleM, ceilingHeightMm * ScaleM);
                    break;

                case ElectricalLod300Kind.TrayElbow90:
                case ElectricalLod300Kind.TrayElbow45:
                case ElectricalLod300Kind.TrayTee:
                case ElectricalLod300Kind.TrayCross:
                case ElectricalLod300Kind.TrayReducer:
                case ElectricalLod300Kind.TrayElbowUpDown:
                    BuildTrayFittingParts(parts, it.LodKind, w, dep, h, string.IsNullOrEmpty(it.ColorHex) ? "#06B6D4" : it.ColorHex);
                    break;
            }

            // Mọi dạng hộp tròn / conduit body / hộp chia ngả khi bật Gắn tường (Đứng) -> xoay +90° quanh trục X để mặt nắp quay ra trước (-Y)
            if (it.IsWallMounted && it.LodKind != ElectricalLod300Kind.PullBox)
            {
                for (int pi = 0; pi < parts.Count; pi++)
                {
                    Lod300Part pt = parts[pi];
                    double ny = -pt.LocalZ;
                    double nz = pt.LocalY;
                    pt.LocalY = ny;
                    pt.LocalZ = nz;
                    if (pt.Type == Lod300PrimType.Box)
                    {
                        double tmp = pt.SizeY;
                        pt.SizeY = pt.SizeZ;
                        pt.SizeZ = tmp;
                    }
                    else
                    {
                        double ney = -pt.EndZ;
                        double nez = pt.EndY;
                        pt.EndY = ney;
                        pt.EndZ = nez;
                    }
                }
            }

            return parts;
        }

        public static List<Lod300ColoredMesh> BuildWpfColoredMeshes(Mep3DItem it, double originX, double originY, double ceilingHeightMm)
        {
            List<Lod300Part> parts = BuildParts(it, ceilingHeightMm);
            if (parts.Count == 0 || it.Center == null) return new List<Lod300ColoredMesh>();

            double cx = (it.Center.X - originX) * ScaleM;
            double cy = (it.Center.Y - originY) * ScaleM;
            double cz = it.Center.Z * ScaleM;
            double cosR = Math.Cos(it.RotationRad);
            double sinR = Math.Sin(it.RotationRad);

            // Gom theo (ColorHex + IsEmissive) để mỗi đối tượng chỉ tạo 2–5 GeometryModel3D siêu nhẹ
            Dictionary<string, Lod300ColoredMesh> grouped = new Dictionary<string, Lod300ColoredMesh>();

            for (int i = 0; i < parts.Count; i++)
            {
                Lod300Part p = parts[i];
                string key = (p.ColorHex ?? "#CBD5E1") + (p.IsEmissive ? "|E" : "|N");
                Lod300ColoredMesh bucket;
                if (!grouped.TryGetValue(key, out bucket))
                {
                    bucket = new Lod300ColoredMesh
                    {
                        ColorHex = p.ColorHex ?? "#CBD5E1",
                        IsEmissive = p.IsEmissive,
                        Mesh = new MeshGeometry3D()
                    };
                    grouped[key] = bucket;
                }

                if (p.Type == Lod300PrimType.Box)
                {
                    AddRotatedBox(bucket.Mesh, cx, cy, cz, cosR, sinR, p.LocalX, p.LocalY, p.LocalZ, p.SizeX, p.SizeY, p.SizeZ);
                }
                else
                {
                    Point3D a = LocalToWorld(cx, cy, cz, cosR, sinR, p.LocalX, p.LocalY, p.LocalZ);
                    Point3D b = LocalToWorld(cx, cy, cz, cosR, sinR, p.EndX, p.EndY, p.EndZ);
                    AddCylinder(bucket.Mesh, a, b, Math.Max(0.003, p.Radius), p.Sides > 4 ? p.Sides : 10);
                }
            }

            List<Lod300ColoredMesh> result = new List<Lod300ColoredMesh>();
            foreach (KeyValuePair<string, Lod300ColoredMesh> kv in grouped)
            {
                kv.Value.Mesh.Freeze();
                result.Add(kv.Value);
            }
            return result;
        }

        #region Chi tiết từng nhóm thiết bị LOD300

        private static void BuildPanelParts(List<Lod300Part> parts, double w, double d, double h, bool isFloor, string blockName)
        {
            string bUp = (blockName ?? "").ToUpperInvariant();

            // A. MÁY BIẾN ÁP (MBA): Thân máy + 2 dàn cánh tản nhiệt + 3 sứ trung thế nâu gốm + 4 sứ hạ thế
            if (bUp.Contains("-MBA-"))
            {
                double tankH = h * 0.72;
                double tankW = w * 0.76;
                double tankD = d * 0.78;
                AddPartBox(parts, 0, 0, 0.06, w * 0.86, d * 0.82, 0.12, "#1E293B", false); // Khung bệ sắt I
                AddPartBox(parts, 0, 0, 0.12 + tankH * 0.5, tankW, tankD, tankH, "#475569", false); // Thân thùng dầu
                AddPartBox(parts, 0, 0, 0.12 + tankH + 0.02, tankW + 0.06, tankD + 0.06, 0.04, "#334155", false); // Nắp máy
                // 2 dàn cánh tản nhiệt 2 bên (6 cánh mỗi bên)
                for (int f = 0; f < 6; f++)
                {
                    double fy = -tankD * 0.42 + f * (tankD * 0.84 / 5.0);
                    AddPartBox(parts, -tankW * 0.5 - 0.08, fy, 0.12 + tankH * 0.5, 0.14, 0.022, tankH * 0.82, "#64748B", false);
                    AddPartBox(parts, tankW * 0.5 + 0.08, fy, 0.12 + tankH * 0.5, 0.14, 0.022, tankH * 0.82, "#64748B", false);
                }
                // 3 Sứ cách điện cao áp (nâu gốm) phía sau + 4 sứ hạ thế phía trước
                double lidZ = 0.12 + tankH + 0.04;
                for (int i = -1; i <= 1; i++)
                {
                    double bx = i * (tankW * 0.28);
                    AddPartCyl(parts, bx, tankD * 0.22, lidZ, bx, tankD * 0.22, lidZ + h * 0.22, 0.045, 10, "#92400E", false);
                    AddPartCyl(parts, bx, tankD * 0.22, lidZ + h * 0.22, bx, tankD * 0.22, lidZ + h * 0.25, 0.014, 8, "#D97706", false);
                }
                for (int i = 0; i < 4; i++)
                {
                    double bx = -tankW * 0.30 + i * (tankW * 0.20);
                    AddPartCyl(parts, bx, -tankD * 0.25, lidZ, bx, -tankD * 0.25, lidZ + h * 0.11, 0.026, 8, "#B45309", false);
                }
                return;
            }

            // B. TỦ RACK MẠNG / SERVER (42U / 12U): Khung đen nhám + cửa kính xanh đen + 4 thanh switch LED
            if (bUp.Contains("-RACK"))
            {
                double plinthH = isFloor ? 0.08 : 0.0;
                double bodyH = Math.Max(0.35, h - plinthH);
                if (isFloor) AddPartBox(parts, 0, 0, plinthH * 0.5, w - 0.04, d - 0.04, plinthH, "#0F172A", false);
                AddPartBox(parts, 0, 0, plinthH + bodyH * 0.5, w, d, bodyH, "#1E293B", false);
                double frontY = -d * 0.5 - 0.012;
                // Khung cửa trước + mặt kính xanh đen
                AddPartBox(parts, 0, frontY, plinthH + bodyH * 0.5, w - 0.04, 0.018, bodyH - 0.04, "#0F172A", false);
                AddPartBox(parts, 0, frontY - 0.008, plinthH + bodyH * 0.5, w - 0.14, 0.008, bodyH - 0.14, "#1E3A5F", false);
                // Các thanh switch / server LED xanh dương & xanh lá
                int units = isFloor ? 5 : 3;
                for (int u = 0; u < units; u++)
                {
                    double uz = plinthH + bodyH * (0.22 + u * (0.62 / Math.Max(1, units - 1)));
                    AddPartBox(parts, 0, frontY - 0.013, uz, w - 0.20, 0.006, 0.035, "#334155", false);
                    AddPartBox(parts, -w * 0.28, frontY - 0.017, uz, 0.04, 0.004, 0.012, "#22C55E", true);
                    AddPartBox(parts, -w * 0.20, frontY - 0.017, uz, 0.04, 0.004, 0.012, "#00E5FF", true);
                }
                return;
            }

            // C. TRỤ SẠC XE ĐIỆN (EV CHARGER): Thân trắng viền cyan + màn hình LED + hốc súng sạc
            if (bUp.Contains("-EV-"))
            {
                AddPartBox(parts, 0, 0, 0.04, w + 0.08, d + 0.08, 0.08, "#334155", false);
                AddPartBox(parts, 0, 0, 0.08 + (h - 0.08) * 0.5, w, d, h - 0.08, "#F8FAFC", false);
                AddPartBox(parts, -w * 0.5 - 0.006, 0, 0.08 + (h - 0.08) * 0.5, 0.012, d * 0.86, h - 0.12, "#0EA5E9", false);
                AddPartBox(parts, w * 0.5 + 0.006, 0, 0.08 + (h - 0.08) * 0.5, 0.012, d * 0.86, h - 0.12, "#0EA5E9", false);
                double frontY = -d * 0.5 - 0.008;
                AddPartBox(parts, 0, frontY, h * 0.72, w * 0.56, 0.012, 0.18, "#0F172A", false);
                AddPartBox(parts, 0, frontY - 0.008, h * 0.72, w * 0.48, 0.004, 0.13, "#00E5FF", true);
                // Hốc súng sạc bên hông phải
                AddPartBox(parts, w * 0.5 + 0.035, 0, h * 0.55, 0.06, 0.07, 0.16, "#1E293B", false);
                return;
            }

            // D. CÁC DÒNG TỦ ĐIỆN CHUẨN (MSB, RMU, ATS, CAP, MCC, PCCC, FACP, EMDB, UPS, BATT, PV, DDC, MD, IP65, DB...)
            double plinthH2 = isFloor ? 0.10 : 0.0;
            double bodyH2 = Math.Max(0.30, h - plinthH2);

            bool isFire = bUp.Contains("-PCCC-") || bUp.Contains("-FACP-");
            bool isEmdb = bUp.Contains("-EMDB-");
            bool isDarkPower = bUp.Contains("-UPS-") || bUp.Contains("-BATT-");
            bool isIp65 = bUp.Contains("-IP65-");
            bool isMd = bUp.Contains("-MD-");
            bool isThreeBay = bUp.Contains("-RMU-") || w >= 2.2;

            string bodyColor = isFire ? "#B91C1C" : (isEmdb ? "#C2410C" : (isDarkPower ? "#1E293B" : "#94A3B8"));
            string doorColor = isFire ? "#DC2626" : (isEmdb ? "#EA580C" : (isDarkPower ? "#334155" : "#E2E8F0"));

            // 1. Chân đế Plinth đen (tủ đứng) hoặc 4 tai treo tường (tủ treo)
            if (isFloor)
            {
                AddPartBox(parts, 0, 0, plinthH2 * 0.5, w - 0.02, d - 0.02, plinthH2, "#1E293B", false);
            }
            else
            {
                double earX = w * 0.5 + 0.015;
                double earY = d * 0.5 - 0.01;
                AddPartBox(parts, -earX, earY, h - 0.04, 0.03, 0.012, 0.05, "#64748B", false);
                AddPartBox(parts, earX, earY, h - 0.04, 0.03, 0.012, 0.05, "#64748B", false);
                AddPartBox(parts, -earX, earY, 0.04, 0.03, 0.012, 0.05, "#64748B", false);
                AddPartBox(parts, earX, earY, 0.04, 0.03, 0.012, 0.05, "#64748B", false);
            }

            // 2. Thân vỏ tủ
            AddPartBox(parts, 0, 0, plinthH2 + bodyH2 * 0.5, w, d, bodyH2, bodyColor, false);

            // Mái che mưa nhô ra mặt trước cho tủ ngoài trời IP65
            if (isIp65)
            {
                AddPartBox(parts, 0, -0.04, h + 0.018, w + 0.05, d + 0.10, 0.032, "#CBD5E1", false);
            }

            // 3. Cánh cửa phía trước (-Y): chia 3 khoang (RMU / MSB 3600), 2 cánh (>=1.0m) hoặc 1 cánh
            double frontY2 = -d * 0.5 - 0.012;
            if (isThreeBay)
            {
                double bayW = w / 3.0;
                for (int b = -1; b <= 1; b++)
                {
                    double bx = b * bayW;
                    AddPartBox(parts, bx, frontY2, plinthH2 + bodyH2 * 0.5, bayW - 0.03, 0.02, bodyH2 - 0.03, doorColor, false);
                    AddPartBox(parts, bx + bayW * 0.36, frontY2 - 0.018, plinthH2 + bodyH2 * 0.5, 0.024, 0.022, 0.11, "#1E293B", false);
                }
            }
            else if (w >= 1.0)
            {
                double leafW = w * 0.47;
                AddPartBox(parts, -w * 0.245, frontY2, plinthH2 + bodyH2 * 0.5, leafW, 0.02, bodyH2 - 0.03, doorColor, false);
                AddPartBox(parts, w * 0.245, frontY2, plinthH2 + bodyH2 * 0.5, leafW, 0.02, bodyH2 - 0.03, doorColor, false);
                AddPartBox(parts, -0.04, frontY2 - 0.018, plinthH2 + bodyH2 * 0.5, 0.026, 0.022, 0.11, "#334155", false);
                AddPartBox(parts, 0.04, frontY2 - 0.018, plinthH2 + bodyH2 * 0.5, 0.026, 0.022, 0.11, "#334155", false);
            }
            else
            {
                AddPartBox(parts, 0, frontY2, plinthH2 + bodyH2 * 0.5, w - 0.03, 0.02, bodyH2 - 0.03, doorColor, false);
                AddPartBox(parts, w * 0.36, frontY2 - 0.018, plinthH2 + bodyH2 * 0.5, 0.024, 0.02, 0.095, "#334155", false);
            }

            // Ô cửa kính soi chỉ số cho Tủ Công Tơ (MD)
            if (isMd)
            {
                AddPartBox(parts, 0, frontY2 - 0.014, plinthH2 + bodyH2 * 0.62, w * 0.52, 0.008, bodyH2 * 0.30, "#1E3A5F", false);
            }

            // 4. 3 Đèn báo pha Đỏ - Vàng - Xanh phát sáng + Đồng hồ / LCD kỹ thuật số
            double lampZ = h - Math.Min(0.16, bodyH2 * 0.16);
            double lampY = frontY2 - 0.014;
            AddPartCyl(parts, -0.075, lampY, lampZ, -0.075, lampY - 0.015, lampZ, 0.012, 8, "#EF4444", true);
            AddPartCyl(parts, -0.040, lampY, lampZ, -0.040, lampY - 0.015, lampZ, 0.012, 8, "#FACC15", true);
            AddPartCyl(parts, -0.005, lampY, lampZ, -0.005, lampY - 0.015, lampZ, 0.012, 8, "#22C55E", true);

            double meterX = Math.Min(0.11, w * 0.24);
            double meterW = (bUp.Contains("-FACP-") || bUp.Contains("-UPS-")) ? 0.15 : 0.096;
            AddPartBox(parts, meterX, lampY, lampZ, meterW, 0.016, 0.096, "#1E293B", false);
            AddPartBox(parts, meterX, lampY - 0.009, lampZ, meterW - 0.022, 0.004, 0.052, "#00E5FF", true);

            // 5. Khe tản nhiệt đáy cánh cửa
            double louverZ = plinthH2 + 0.14;
            for (int k = 0; k < 3; k++)
            {
                AddPartBox(parts, 0, frontY2 - 0.011, louverZ + k * 0.025, Math.Min(0.32, w * 0.45), 0.005, 0.010, "#475569", false);
            }
        }

        private static void BuildRoundBoxParts(List<Lod300Part> parts, ElectricalLod300Kind kind, double d, bool isSteel,
            string bodyCol, string lidCol, string screwCol)
        {
            double r = Math.Max(0.0325, d * 1.32);
            double bh = Math.Max(0.044, d * 1.65);
            double sockR = Math.Max(0.011, d * 0.60);
            double sockL = Math.Max(0.026, d * 1.05);

            // Thân trụ tròn + nắp nổi + 2 ốc vít nắp
            AddPartCyl(parts, 0, 0, -bh * 0.5, 0, 0, bh * 0.5, r, 14, bodyCol, false);
            AddPartCyl(parts, 0, 0, bh * 0.5, 0, 0, bh * 0.5 + 0.006, r * 1.04, 14, lidCol, false);
            AddPartCyl(parts, -r * 0.72, 0, bh * 0.5 + 0.005, -r * 0.72, 0, bh * 0.5 + 0.010, 0.0038, 6, screwCol, false);
            AddPartCyl(parts, r * 0.72, 0, bh * 0.5 + 0.005, r * 0.72, 0, bh * 0.5 + 0.010, 0.0038, 6, screwCol, false);

            // Góc cổng chuẩn khớp 100% với ConduitService.GetV240LocalPortVectors (0°, +90°, 180°, -90°)
            double[] angles;
            if (kind == ElectricalLod300Kind.RoundBox1) angles = new double[] { 0.0 };
            else if (kind == ElectricalLod300Kind.RoundBox2) angles = new double[] { 0.0, Math.PI };
            else if (kind == ElectricalLod300Kind.RoundBox2L) angles = new double[] { 0.0, Math.PI * 0.5 };
            else if (kind == ElectricalLod300Kind.RoundBox3) angles = new double[] { 0.0, Math.PI * 0.5, Math.PI };
            else angles = new double[] { 0.0, Math.PI * 0.5, Math.PI, -Math.PI * 0.5 };

            for (int i = 0; i < angles.Length; i++)
            {
                double a = angles[i];
                double ca = Math.Cos(a), sa = Math.Sin(a);
                AddPartCyl(parts, ca * (r * 0.8), sa * (r * 0.8), 0, ca * (r + sockL), sa * (r + sockL), 0, sockR, 10, bodyCol, false);
                if (isSteel)
                {
                    double sx = ca * (r + sockL * 0.58), sy = sa * (r + sockL * 0.58);
                    AddPartCyl(parts, sx, sy, sockR * 0.85, sx, sy, sockR + 0.008, 0.0035, 6, screwCol, false);
                }
            }
        }

        private static void BuildConduitBodyParts(List<Lod300Part> parts, ElectricalLod300Kind kind, double d)
        {
            double len = Math.Max(0.095, d * 4.4);
            double bw = Math.Max(0.034, d * 1.55);
            double bh = Math.Max(0.036, d * 1.60);
            double sockR = Math.Max(0.012, d * 0.60);

            // Thân oval đúc nhôm + 2 đầu bo tròn
            AddPartBox(parts, 0, 0, 0, len * 0.72, bw, bh, "#CBD5E1", false);
            AddPartCyl(parts, -len * 0.36, 0, -bh * 0.5, -len * 0.36, 0, bh * 0.5, bw * 0.5, 10, "#CBD5E1", false);
            AddPartCyl(parts, len * 0.36, 0, -bh * 0.5, len * 0.36, 0, bh * 0.5, bw * 0.5, 10, "#CBD5E1", false);

            // Nắp kiểm tra nổi + 2 ốc vít
            AddPartBox(parts, 0, 0, bh * 0.5 + 0.003, len * 0.68, bw * 0.85, 0.006, "#E2E8F0", false);
            AddPartCyl(parts, -len * 0.30, 0, bh * 0.5 + 0.005, -len * 0.30, 0, bh * 0.5 + 0.010, 0.0035, 6, "#475569", false);
            AddPartCyl(parts, len * 0.30, 0, bh * 0.5 + 0.005, len * 0.30, 0, bh * 0.5 + 0.010, 0.0035, 6, "#475569", false);

            // Cổ ống ren theo loại LB / LL / LR / T / C
            AddPartCyl(parts, -len * 0.45, 0, 0, -len * 0.45 - d * 0.9, 0, 0, sockR, 10, "#94A3B8", false);
            if (kind == ElectricalLod300Kind.ConduitBodyC || kind == ElectricalLod300Kind.ConduitBodyT)
            {
                AddPartCyl(parts, len * 0.45, 0, 0, len * 0.45 + d * 0.9, 0, 0, sockR, 10, "#94A3B8", false);
            }
            if (kind == ElectricalLod300Kind.ConduitBodyT || kind == ElectricalLod300Kind.ConduitBodyLR)
            {
                AddPartCyl(parts, 0, -bw * 0.45, 0, 0, -bw * 0.45 - d * 0.9, 0, sockR, 10, "#94A3B8", false);
            }
            else if (kind == ElectricalLod300Kind.ConduitBodyLL)
            {
                AddPartCyl(parts, 0, bw * 0.45, 0, 0, bw * 0.45 + d * 0.9, 0, sockR, 10, "#94A3B8", false);
            }
            else if (kind == ElectricalLod300Kind.ConduitBodyLB)
            {
                AddPartCyl(parts, len * 0.25, 0, -bh * 0.45, len * 0.25, 0, -bh * 0.45 - d * 0.9, sockR, 10, "#94A3B8", false);
            }
        }

        private static void BuildBoxConnectorParts(List<Lod300Part> parts, double d, string bodyCol)
        {
            // Khớp 1:1 ConduitService.InsertTmcEdgeConnector:
            // Origin (0,0) ở mép ngoài vai lục giác; -X dài lSock = d+6mm hướng về ống, +X hướng vào trong thành máng/hộp
            double r = Math.Max(0.011, d * 0.58);
            double lSock = d + 0.009;          // Dư +3mm phủ kín khớp miệng ống (socketMouthPt = -(d + 6mm))
            double lThd = 0.75 * d + 0.008;

            AddPartCyl(parts, -lSock, 0, 0, 0.0, 0, 0, r * 1.14, 12, bodyCol, false);                       // Cổ nong cắm ống
            AddPartCyl(parts, 0.0, 0, 0, 0.005, 0, 0, r * 1.44, 6, "#94A3B8", false);                         // Vai lục giác ngoài áp mép máng
            AddPartCyl(parts, 0.005, 0, 0, lThd, 0, 0, r * 0.96, 10, "#CBD5E1", false);                       // Thân ren ngoài
            AddPartCyl(parts, 0.006, 0, 0, 0.012, 0, 0, r * 1.40, 6, "#64748B", false);                       // Đai ốc khóa (Locknut) bên trong
            AddPartCyl(parts, lThd - 0.005, 0, 0, lThd + 0.002, 0, 0, r * 1.12, 10, "#2563EB", false);        // Bạc lót nhựa Bushing xanh dương
        }

        private static void BuildCouplingParts(List<Lod300Part> parts, double d, bool isSteel, string bodyCol)
        {
            double r = Math.Max(0.011, d * 0.58);
            double len = Math.Max(0.038, d * 1.85);
            AddPartCyl(parts, -len * 0.5, 0, 0, len * 0.5, 0, 0, r, 10, bodyCol, false);
            AddPartCyl(parts, -0.003, 0, 0, 0.003, 0, 0, r * 1.14, 10, "#64748B", false); // Gờ chặn giữa
            if (isSteel)
            {
                AddPartCyl(parts, -len * 0.28, 0, r * 0.85, -len * 0.28, 0, r + 0.007, 0.0032, 6, "#475569", false);
                AddPartCyl(parts, len * 0.28, 0, r * 0.85, len * 0.28, 0, r + 0.007, 0.0032, 6, "#475569", false);
            }
        }

        private static void BuildClampParts(List<Lod300Part> parts, ElectricalLod300Kind kind, double d, bool isSteel, string bodyCol)
        {
            double r = Math.Max(0.011, d * 0.56);
            double bandW = Math.Max(0.014, d * 0.55);
            string col = (kind == ElectricalLod300Kind.ClampGround) ? "#F59E0B" : (isSteel ? "#CBD5E1" : bodyCol);

            // Đai ôm quanh ống
            AddPartCyl(parts, -bandW * 0.5, 0, 0, bandW * 0.5, 0, 0, r * 1.18, 10, col, false);

            if (kind == ElectricalLod300Kind.ClampSki)
            {
                // Kẹp SKI có cổ treo ty ren lên đỉnh
                AddPartCyl(parts, 0, 0, r * 1.1, 0, 0, r * 1.1 + 0.032, 0.007, 6, "#64748B", false);
            }
            else if (kind == ElectricalLod300Kind.ClampOmega)
            {
                // Kẹp Omega 2 tai bắt vít 2 bên
                AddPartBox(parts, 0, 0, -r * 1.05, bandW * 1.1, r * 4.2, 0.005, "#64748B", false);
            }
            else
            {
                // Kẹp chữ C có đế vít / Kẹp tiếp địa đồng
                AddPartBox(parts, 0, 0, -r * 1.12, bandW * 1.2, r * 3.4, 0.006, kind == ElectricalLod300Kind.ClampGround ? "#D97706" : "#64748B", false);
            }
        }

        private static void BuildElbow90Parts(List<Lod300Part> parts, double d, bool isSteel, string bodyCol, string lidCol)
        {
            double r = Math.Max(0.011, d * 0.58);
            double arm = Math.Max(0.042, d * 2.0);
            AddPartCyl(parts, 0, 0, 0, arm, 0, 0, r, 10, bodyCol, false);
            AddPartCyl(parts, 0, 0, 0, 0, arm, 0, r, 10, bodyCol, false);
            AddPartCyl(parts, 0, 0, -r, 0, 0, r, r * 1.15, 10, bodyCol, false);
            if (isSteel)
            {
                // Nắp kiểm tra Co đúc NQT
                AddPartBox(parts, arm * 0.28, arm * 0.28, r * 0.75, arm * 0.65, r * 1.6, 0.006, lidCol, false);
            }
        }

        private static void BuildTeeParts(List<Lod300Part> parts, double d, bool isSteel, string bodyCol, string lidCol)
        {
            double r = Math.Max(0.011, d * 0.58);
            double arm = Math.Max(0.042, d * 2.0);
            AddPartCyl(parts, -arm, 0, 0, arm, 0, 0, r, 10, bodyCol, false);
            AddPartCyl(parts, 0, 0, 0, 0, -arm, 0, r, 10, bodyCol, false);
            if (isSteel)
            {
                AddPartBox(parts, 0, -r * 0.3, r * 0.78, arm * 1.15, r * 2.1, 0.006, lidCol, false);
            }
        }

        private static void BuildPullBoxParts(List<Lod300Part> parts, double w, double d, double h, string bodyCol, string lidCol, bool isWallMounted)
        {
            if (isWallMounted)
            {
                // Dựng đứng 90° áp tường: mặt nắp + 4 vít quay ra phía trước (-Y), chiều cao đứng h theo trục Z
                AddPartBox(parts, 0, 0, 0, w, d, h, bodyCol, false);
                AddPartBox(parts, 0, -d * 0.5 - 0.003, 0, w + 0.008, 0.006, h + 0.008, lidCol, false);
                double sx = w * 0.42, sz = h * 0.42;
                double yIn = -d * 0.5 - 0.005, yOut = -d * 0.5 - 0.010;
                AddPartCyl(parts, -sx, yIn, -sz, -sx, yOut, -sz, 0.004, 6, "#475569", false);
                AddPartCyl(parts, sx, yIn, -sz, sx, yOut, -sz, 0.004, 6, "#475569", false);
                AddPartCyl(parts, -sx, yIn, sz, -sx, yOut, sz, 0.004, 6, "#475569", false);
                AddPartCyl(parts, sx, yIn, sz, sx, yOut, sz, 0.004, 6, "#475569", false);
                return;
            }
            AddPartBox(parts, 0, 0, 0, w, d, h, bodyCol, false);
            AddPartBox(parts, 0, 0, h * 0.5 + 0.003, w + 0.008, d + 0.008, 0.006, lidCol, false);
            double fx = w * 0.42, fy = d * 0.42;
            AddPartCyl(parts, -fx, -fy, h * 0.5 + 0.005, -fx, -fy, h * 0.5 + 0.010, 0.004, 6, "#475569", false);
            AddPartCyl(parts, fx, -fy, h * 0.5 + 0.005, fx, -fy, h * 0.5 + 0.010, 0.004, 6, "#475569", false);
            AddPartCyl(parts, -fx, fy, h * 0.5 + 0.005, -fx, fy, h * 0.5 + 0.010, 0.004, 6, "#475569", false);
            AddPartCyl(parts, fx, fy, h * 0.5 + 0.005, fx, fy, h * 0.5 + 0.010, 0.004, 6, "#475569", false);
        }

        private static void BuildLightFixtureParts(List<Lod300Part> parts, double w, double d, double h)
        {
            double fw = Math.Max(0.18, Math.Min(1.25, w));
            double fd = Math.Max(0.12, Math.Min(0.65, d));
            double fh = Math.Max(0.035, Math.Min(0.09, h));
            if (Math.Abs(fw - fd) < 0.06 && fw <= 0.28)
            {
                // Đèn Downlight tròn âm trần
                double r = fw * 0.5;
                AddPartCyl(parts, 0, 0, -fh * 0.5, 0, 0, fh * 0.5, r, 14, "#E2E8F0", false);
                AddPartCyl(parts, 0, 0, -fh * 0.5 - 0.004, 0, 0, -fh * 0.5, r * 0.82, 14, "#FEF9C3", true);
            }
            else
            {
                // Đèn LED Panel 600x600 / Đèn tuýp 1200x150
                AddPartBox(parts, 0, 0, 0, fw, fd, fh, "#E2E8F0", false);
                AddPartBox(parts, 0, 0, -fh * 0.5 - 0.004, fw - 0.03, fd - 0.03, 0.008, "#FEF9C3", true);
            }
        }

        private static void BuildEmergencyLightParts(List<Lod300Part> parts, double w, double d, double h)
        {
            double fw = Math.Max(0.24, Math.Min(0.40, w));
            // Thân đèn sự cố xanh EXIT + 2 chóa đèn mắt ếch phát sáng
            AddPartBox(parts, 0, 0, 0, fw, 0.07, 0.14, "#16A34A", false);
            AddPartBox(parts, 0, -0.038, 0, fw - 0.03, 0.006, 0.10, "#4ADE80", true);
            AddPartCyl(parts, -fw * 0.34, 0, 0.07, -fw * 0.34, -0.02, 0.13, 0.036, 10, "#FEF08A", true);
            AddPartCyl(parts, fw * 0.34, 0, 0.07, fw * 0.34, -0.02, 0.13, 0.036, 10, "#FEF08A", true);
        }

        private static void BuildSwitchParts(List<Lod300Part> parts, string blockName)
        {
            string bUp = (blockName ?? "").ToUpperInvariant();
            // Chuẩn mặt nạ Panasonic Wide Series 70x120mm + đế âm 50mm
            AddPartBox(parts, 0, 0.024, 0, 0.062, 0.044, 0.106, "#475569", false);   // Đế âm
            AddPartBox(parts, 0, -0.005, 0, 0.070, 0.011, 0.120, "#F8FAFC", false);  // Mặt nạ trắng bo vát
            AddPartBox(parts, 0, -0.010, 0, 0.042, 0.003, 0.074, "#E2E8F0", false);  // Khung âm giữa

            if (bUp.Contains("DIMMER"))
            {
                AddPartCyl(parts, 0, -0.011, 0, 0, -0.026, 0, 0.017, 16, "#E2E8F0", false);
                AddPartBox(parts, 0, -0.027, 0.008, 0.003, 0.002, 0.010, "#334155", false);
                return;
            }
            if (bUp.Contains("20A"))
            {
                AddPartBox(parts, 0, -0.014, -0.004, 0.036, 0.007, 0.024, "#F1F5F9", false);
                AddPartBox(parts, 0, -0.014, 0.022, 0.012, 0.005, 0.008, "#EF4444", false); // Đèn báo đỏ 20A
                return;
            }

            int gangs = 2;
            if (bUp.Contains("1HAT") || bUp.Contains("2CHIEU")) gangs = 1;
            else if (bUp.Contains("3HAT")) gangs = 3;
            else if (bUp.Contains("2HAT")) gangs = 2;

            double keyH = (gangs == 3) ? 0.022 : 0.025;
            double pitch = (gangs == 3) ? 0.024 : 0.028;
            double zStart = (gangs - 1) * 0.5 * pitch;
            for (int i = 0; i < gangs; i++)
            {
                double kz = zStart - i * pitch;
                AddPartBox(parts, 0, -0.014, kz, 0.038, 0.006, keyH, "#F1F5F9", false);           // Phím nhấn Wide
                AddPartBox(parts, 0.012, -0.0175, kz, 0.0025, 0.002, 0.009, "#1E293B", false);    // Khe đèn báo dọc Panasonic
            }
        }

        private static void BuildSocketParts(List<Lod300Part> parts, string blockName)
        {
            string bUp = (blockName ?? "").ToUpperInvariant();

            // 1. Ổ cắm âm sàn 120x120mm (nằm phẳng trên mặt sàn)
            if (bUp.Contains("AMSAN"))
            {
                AddPartBox(parts, 0, 0, -0.025, 0.110, 0.110, 0.050, "#475569", false); // Hộp đế âm sàn
                AddPartBox(parts, 0, 0, 0.004, 0.120, 0.120, 0.008, "#CBD5E1", false);  // Nắp nhôm xước
                AddPartBox(parts, 0, 0, 0.009, 0.096, 0.096, 0.002, "#94A3B8", false);  // Viền nắp mở
                AddPartBox(parts, -0.024, 0, 0.010, 0.026, 0.026, 0.002, "#1E293B", false);
                AddPartBox(parts, 0.024, 0, 0.010, 0.026, 0.026, 0.002, "#2563EB", false);
                return;
            }

            // 2. Ổ cắm chống nước IP55 (hộp 86x86mm có nắp che)
            if (bUp.Contains("IP55") || bUp.Contains("CHONGNUOC"))
            {
                AddPartBox(parts, 0, 0.018, 0, 0.086, 0.044, 0.086, "#94A3B8", false);
                AddPartBox(parts, 0, -0.010, 0, 0.088, 0.014, 0.088, "#64748B", false); // Nắp che chống nước
                AddPartBox(parts, 0, -0.018, -0.036, 0.028, 0.006, 0.010, "#1E293B", false); // Chốt gài dưới
                return;
            }

            // Chuẩn mặt nạ Panasonic Wide 70x120mm
            AddPartBox(parts, 0, 0.024, 0, 0.062, 0.044, 0.106, "#475569", false);
            AddPartBox(parts, 0, -0.005, 0, 0.070, 0.011, 0.120, "#F8FAFC", false);
            AddPartBox(parts, 0, -0.010, 0, 0.042, 0.003, 0.078, "#E2E8F0", false);

            // 3. Ổ mạng RJ45 (Đơn / Đôi)
            if (bUp.Contains("RJ45") || bUp.Contains("OMANG"))
            {
                bool dbl = bUp.Contains("DOI");
                double[] zs = dbl ? new double[] { 0.018, -0.018 } : new double[] { 0.0 };
                for (int i = 0; i < zs.Length; i++)
                {
                    AddPartBox(parts, 0, -0.013, zs[i], 0.024, 0.005, 0.024, "#F1F5F9", false);
                    AddPartBox(parts, 0, -0.016, zs[i], 0.013, 0.004, 0.011, "#0F172A", false); // Khe RJ45
                    AddPartBox(parts, 0, -0.016, zs[i] + 0.009, 0.010, 0.003, 0.003, "#3B82F6", false); // Nhãn Cat6 xanh
                }
                return;
            }

            // 4. Ổ cắm Tivi đồng trục (TV)
            if (bUp.Contains("-TV-") || bUp.EndsWith("-TV"))
            {
                AddPartBox(parts, 0, -0.013, 0, 0.026, 0.005, 0.026, "#F1F5F9", false);
                AddPartCyl(parts, 0, -0.014, 0, 0, -0.022, 0, 0.006, 12, "#94A3B8", false);
                return;
            }

            // 5. Ổ điện thoại RJ11
            if (bUp.Contains("RJ11"))
            {
                AddPartBox(parts, 0, -0.013, 0, 0.024, 0.005, 0.024, "#F1F5F9", false);
                AddPartBox(parts, 0, -0.016, 0, 0.010, 0.004, 0.009, "#0F172A", false);
                AddPartBox(parts, 0, -0.016, 0.009, 0.010, 0.003, 0.003, "#22C55E", false);
                return;
            }

            // 6. Ổ cắm điện 3 cực (Đơn / Đôi / Đôi+USB)
            bool isSingle = bUp.Contains("DON3CUC");
            bool hasUsb = bUp.Contains("USB");
            double[] sockZs = isSingle ? new double[] { 0.0 } : (hasUsb ? new double[] { 0.024, -0.004 } : new double[] { 0.020, -0.020 });
            for (int i = 0; i < sockZs.Length; i++)
            {
                double sz = sockZs[i];
                AddPartBox(parts, 0, -0.013, sz, 0.036, 0.005, 0.028, "#F1F5F9", false);
                AddPartBox(parts, -0.008, -0.016, sz + 0.004, 0.004, 0.003, 0.008, "#0F172A", false); // Lỗ L
                AddPartBox(parts, 0.008, -0.016, sz + 0.004, 0.004, 0.003, 0.008, "#0F172A", false);  // Lỗ N
                AddPartCyl(parts, 0, -0.014, sz - 0.007, 0, -0.017, sz - 0.007, 0.003, 8, "#0F172A", false); // Lỗ tiếp địa E
            }
            if (hasUsb)
            {
                AddPartBox(parts, -0.008, -0.016, -0.029, 0.011, 0.003, 0.005, "#2563EB", false); // USB-A
                AddPartBox(parts, 0.009, -0.016, -0.029, 0.008, 0.003, 0.004, "#0F172A", false);  // USB-C
            }
        }

        private static void BuildMotionSensorParts(List<Lod300Part> parts)
        {
            AddPartCyl(parts, 0, 0, -0.018, 0, 0, 0.0, 0.056, 14, "#F8FAFC", false);
            AddPartCyl(parts, 0, 0, -0.042, 0, 0, -0.018, 0.034, 12, "#38BDF8", true); // Chóa Fresnel xanh
        }

        private static void BuildDetectorParts(List<Lod300Part> parts, bool isHeat)
        {
            // Đầu báo khói / nhiệt 2 bậc + đèn LED báo trạng thái đỏ
            AddPartCyl(parts, 0, 0, -0.018, 0, 0, 0.0, 0.054, 14, "#E2E8F0", false);
            AddPartCyl(parts, 0, 0, -0.046, 0, 0, -0.018, 0.042, 14, isHeat ? "#FED7AA" : "#F8FAFC", false);
            AddPartCyl(parts, 0.022, 0, -0.052, 0.022, 0, -0.044, 0.007, 8, "#EF4444", true);
        }

        private static void BuildTraySupportParts(List<Lod300Part> parts, double w, double h, double elM, double ceilingM)
        {
            double span = Math.Max(0.32, w);
            double rodTop = Math.Max(h + 0.22, ceilingM - elM);
            // NTT_GIADO đặt Rotation vuông góc sẵn với tim máng -> thanh Unistrut chạy dọc LocalX!
            // Thanh đỡ ngang Unistrut chữ C 41x41mm (đáy + 2 thành tạo khe chữ C)
            AddPartBox(parts, 0, 0, -0.036, span, 0.041, 0.008, "#94A3B8", false);
            AddPartBox(parts, 0, -0.017, -0.020, span, 0.007, 0.036, "#94A3B8", false);
            AddPartBox(parts, 0, 0.017, -0.020, span, 0.007, 0.036, "#94A3B8", false);
            // 2 nắp chụp nhựa đầu thanh Unistrut
            AddPartBox(parts, -span * 0.5 - 0.003, 0, -0.020, 0.006, 0.044, 0.044, "#334155", false);
            AddPartBox(parts, span * 0.5 + 0.003, 0, -0.020, 0.006, 0.044, 0.044, "#334155", false);

            // 2 Ty ren M10 + long đền + tán lục giác kẹp trên/dưới thanh Unistrut + bát nở trần
            double halfSpan = span * 0.42;
            AddPartCyl(parts, -halfSpan, 0, -0.055, -halfSpan, 0, rodTop, 0.006, 8, "#CBD5E1", false);
            AddPartCyl(parts, halfSpan, 0, -0.055, halfSpan, 0, rodTop, 0.006, 8, "#CBD5E1", false);
            // Long đền + Tán lục giác M10 dưới & trên thanh Unistrut
            AddPartCyl(parts, -halfSpan, 0, -0.050, -halfSpan, 0, -0.040, 0.012, 6, "#475569", false);
            AddPartCyl(parts, halfSpan, 0, -0.050, halfSpan, 0, -0.040, 0.012, 6, "#475569", false);
            AddPartCyl(parts, -halfSpan, 0, 0.0, -halfSpan, 0, 0.010, 0.012, 6, "#475569", false);
            AddPartCyl(parts, halfSpan, 0, 0.0, halfSpan, 0, 0.010, 0.012, 6, "#475569", false);
            // Bát nở gắn trần
            AddPartBox(parts, -halfSpan, 0, rodTop - 0.006, 0.065, 0.065, 0.012, "#64748B", false);
            AddPartBox(parts, halfSpan, 0, rodTop - 0.006, 0.065, 0.065, 0.012, "#64748B", false);
        }

        private static void BuildTrayFittingParts(List<Lod300Part> parts, ElectricalLod300Kind kind, double w, double dep, double h, string col)
        {
            double wallT = 0.014;
            // Đáy chữ U + thành 2 bên + gờ mặt bích kết nối
            AddPartBox(parts, 0, 0, wallT * 0.5, w, dep, wallT, col, false);
            AddPartBox(parts, 0, -dep * 0.5 + wallT * 0.5, h * 0.5, w, wallT, h, col, false);
            AddPartBox(parts, 0, dep * 0.5 - wallT * 0.5, h * 0.5, w, wallT, h, col, false);
            // Gờ mặt bích nối đầu/cuối (màu đậm hơn để nổi khối LOD300)
            AddPartBox(parts, -w * 0.5 + 0.01, 0, h * 0.5, 0.02, dep + 0.016, h + 0.012, "#0284C7", false);
            AddPartBox(parts, w * 0.5 - 0.01, 0, h * 0.5, 0.02, dep + 0.016, h + 0.012, "#0284C7", false);

            if (kind == ElectricalLod300Kind.TrayElbowUpDown)
            {
                // Đoạn chuyển cao độ đứng 3D
                AddPartBox(parts, w * 0.35, 0, h + 0.14, 0.14, dep, 0.28, col, false);
            }
        }

        #endregion

        #region Helpers sinh Part & Mesh 3D WPF

        private static void AddPartBox(List<Lod300Part> list, double lx, double ly, double lz,
            double sx, double sy, double sz, string colorHex, bool emissive)
        {
            list.Add(new Lod300Part
            {
                Type = Lod300PrimType.Box,
                LocalX = lx, LocalY = ly, LocalZ = lz,
                SizeX = sx, SizeY = sy, SizeZ = sz,
                ColorHex = colorHex,
                IsEmissive = emissive
            });
        }

        private static void AddPartCyl(List<Lod300Part> list, double x1, double y1, double z1,
            double x2, double y2, double z2, double r, int sides, string colorHex, bool emissive)
        {
            list.Add(new Lod300Part
            {
                Type = Lod300PrimType.Cylinder,
                LocalX = x1, LocalY = y1, LocalZ = z1,
                EndX = x2, EndY = y2, EndZ = z2,
                Radius = r, Sides = sides,
                ColorHex = colorHex,
                IsEmissive = emissive
            });
        }

        private static Point3D LocalToWorld(double cx, double cy, double cz, double cosR, double sinR, double lx, double ly, double lz)
        {
            return new Point3D(cx + lx * cosR - ly * sinR, cy + lx * sinR + ly * cosR, cz + lz);
        }

        private static void AddRotatedBox(MeshGeometry3D mesh, double cx, double cy, double cz, double cosR, double sinR,
            double lx, double ly, double lz, double sx, double sy, double sz)
        {
            double hx = sx * 0.5, hy = sy * 0.5, hz = sz * 0.5;
            Point3D p0 = LocalToWorld(cx, cy, cz, cosR, sinR, lx - hx, ly - hy, lz - hz);
            Point3D p1 = LocalToWorld(cx, cy, cz, cosR, sinR, lx + hx, ly - hy, lz - hz);
            Point3D p2 = LocalToWorld(cx, cy, cz, cosR, sinR, lx + hx, ly + hy, lz - hz);
            Point3D p3 = LocalToWorld(cx, cy, cz, cosR, sinR, lx - hx, ly + hy, lz - hz);

            Point3D p4 = LocalToWorld(cx, cy, cz, cosR, sinR, lx - hx, ly - hy, lz + hz);
            Point3D p5 = LocalToWorld(cx, cy, cz, cosR, sinR, lx + hx, ly - hy, lz + hz);
            Point3D p6 = LocalToWorld(cx, cy, cz, cosR, sinR, lx + hx, ly + hy, lz + hz);
            Point3D p7 = LocalToWorld(cx, cy, cz, cosR, sinR, lx - hx, ly + hy, lz + hz);

            AddQuad(mesh, p0, p3, p2, p1);
            AddQuad(mesh, p4, p5, p6, p7);
            AddQuad(mesh, p0, p1, p5, p4);
            AddQuad(mesh, p1, p2, p6, p5);
            AddQuad(mesh, p2, p3, p7, p6);
            AddQuad(mesh, p3, p0, p4, p7);
        }

        private static void AddCylinder(MeshGeometry3D mesh, Point3D a, Point3D b, double radius, int sides)
        {
            Vector3D axis = b - a;
            double len = axis.Length;
            if (len < 1e-5) return;
            axis /= len;

            Vector3D refVec = Math.Abs(axis.Z) < 0.9 ? new Vector3D(0, 0, 1) : new Vector3D(1, 0, 0);
            Vector3D u = Vector3D.CrossProduct(axis, refVec);
            u.Normalize();
            Vector3D v = Vector3D.CrossProduct(axis, u);
            v.Normalize();

            int baseIdx = mesh.Positions.Count;
            for (int i = 0; i < sides; i++)
            {
                double ang = 2.0 * Math.PI * i / sides;
                Vector3D off = (u * Math.Cos(ang) + v * Math.Sin(ang)) * radius;
                mesh.Positions.Add(a + off);
                mesh.Positions.Add(b + off);
            }
            // Tâm 2 nắp đầu trụ để kín khối LOD300
            int capA = mesh.Positions.Count;
            mesh.Positions.Add(a);
            int capB = mesh.Positions.Count;
            mesh.Positions.Add(b);

            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                int a0 = baseIdx + i * 2;
                int b0 = baseIdx + i * 2 + 1;
                int a1 = baseIdx + next * 2;
                int b1 = baseIdx + next * 2 + 1;

                mesh.TriangleIndices.Add(a0); mesh.TriangleIndices.Add(a1); mesh.TriangleIndices.Add(b1);
                mesh.TriangleIndices.Add(a0); mesh.TriangleIndices.Add(b1); mesh.TriangleIndices.Add(b0);

                mesh.TriangleIndices.Add(capA); mesh.TriangleIndices.Add(a1); mesh.TriangleIndices.Add(a0);
                mesh.TriangleIndices.Add(capB); mesh.TriangleIndices.Add(b0); mesh.TriangleIndices.Add(b1);
            }
        }

        private static void AddQuad(MeshGeometry3D mesh, Point3D p0, Point3D p1, Point3D p2, Point3D p3)
        {
            int idx = mesh.Positions.Count;
            mesh.Positions.Add(p0);
            mesh.Positions.Add(p1);
            mesh.Positions.Add(p2);
            mesh.Positions.Add(p3);
            mesh.TriangleIndices.Add(idx); mesh.TriangleIndices.Add(idx + 1); mesh.TriangleIndices.Add(idx + 2);
            mesh.TriangleIndices.Add(idx); mesh.TriangleIndices.Add(idx + 2); mesh.TriangleIndices.Add(idx + 3);
        }

        #endregion
    }
}
