using System;
using System.Globalization;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;

namespace TaiAiAddin.Services
{
    public enum MepAngleLockMode
    {
        Magnetic45 = 0, // Hút từ tính mỗi 45° trong vùng ±7°
        HardLock45 = 1, // Khóa cứng 100% theo bội 45°
        Free = 2        // Tự do
    }

    /// <summary>
    /// Bộ La bàn Khóa Góc 8 hướng (0°/45°/90°/135°/180°/225°/270°/315°) + Nhãn chiều dài L=...
    /// Dùng chung 60 FPS cho cả 4 hệ vẽ Live MEP: TMC, Ống gió (VOG), Ống điện (VOD) và Cấp thoát nước (VCTN).
    /// </summary>
    public static class MepAngleSnapHelper
    {
        public static MepAngleLockMode Mode = MepAngleLockMode.HardLock45;
        public const double MagneticToleranceDeg = 7.0;

        public static string GetModeShortLabel()
        {
            if (Mode == MepAngleLockMode.HardLock45) return "Khóa 45°";
            if (Mode == MepAngleLockMode.Free) return "Tự do";
            return "Hút 45°";
        }

        public static void CycleMode(Editor ed)
        {
            if (Mode == MepAngleLockMode.Magnetic45) Mode = MepAngleLockMode.HardLock45;
            else if (Mode == MepAngleLockMode.HardLock45) Mode = MepAngleLockMode.Free;
            else Mode = MepAngleLockMode.Magnetic45;

            if (ed != null)
            {
                ed.WriteMessage(string.Format("\n[KHÓA GÓC MEP] Đã chuyển chế độ: {0}.\n", GetModeShortLabel()));
            }
        }

        public static Point3d SnapPoint(
            Point3d baseWcs,
            Point3d rawWcs,
            out bool isLocked,
            out double lockedAngleDeg,
            bool bypassWhenOsnapped = false)
        {
            isLocked = false;
            lockedAngleDeg = 0.0;

            double dx = rawWcs.X - baseWcs.X;
            double dy = rawWcs.Y - baseWcs.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1.0) return rawWcs;

            double rawDeg = Math.Atan2(dy, dx) * 180.0 / Math.PI;
            double nearest = Math.Round(rawDeg / 45.0) * 45.0;
            double diff = Math.Abs(rawDeg - nearest);

            if (Mode == MepAngleLockMode.Free || bypassWhenOsnapped)
            {
                // Khi đang Osnap chính xác nhưng tình cờ nằm đúng tia 45° -> vẫn sáng tia chỉ hướng
                if (diff <= 0.5)
                {
                    isLocked = true;
                    lockedAngleDeg = NormalizeDeg360(nearest);
                }
                return rawWcs;
            }

            if (Mode == MepAngleLockMode.HardLock45 || diff <= MagneticToleranceDeg)
            {
                double rad = nearest * Math.PI / 180.0;
                isLocked = true;
                lockedAngleDeg = NormalizeDeg360(nearest);
                return new Point3d(
                    baseWcs.X + Math.Cos(rad) * len,
                    baseWcs.Y + Math.Sin(rad) * len,
                    rawWcs.Z);
            }

            return rawWcs;
        }

        public static Point3d SnapPointWithPrevDir(
            Point3d baseWcs,
            Point3d rawWcs,
            Vector3d? prevDir,
            out bool isLocked,
            out double lockedAngleDeg,
            out bool isInvalidAngle,
            out string invalidReason,
            bool isOsnapped = false)
        {
            isLocked = false;
            lockedAngleDeg = 0.0;
            isInvalidAngle = false;
            invalidReason = null;

            double dx = rawWcs.X - baseWcs.X;
            double dy = rawWcs.Y - baseWcs.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1.0) return rawWcs;

            if (Mode == MepAngleLockMode.Free)
            {
                return SnapPoint(baseWcs, rawWcs, out isLocked, out lockedAngleDeg, isOsnapped);
            }

            if (!prevDir.HasValue || prevDir.Value.Length < 1e-4)
            {
                return SnapPoint(baseWcs, rawWcs, out isLocked, out lockedAngleDeg, isOsnapped);
            }

            double prevDeg = Math.Atan2(prevDir.Value.Y, prevDir.Value.X) * 180.0 / Math.PI;
            double rawDeg = Math.Atan2(dy, dx) * 180.0 / Math.PI;
            double relDeg = NormalizeSigned180(rawDeg - prevDeg);
            double absRel = Math.Abs(relDeg);

            // Vùng góc quá hẹp / quay ngược (>105° so với hướng đi, tức góc nội giữa 2 thân < 75°) -> không có phụ kiện!
            if (absRel > 105.0)
            {
                isInvalidAngle = true;
                invalidReason = "GOC QUA HEP (<90 DO) — KHONG CO PHU KIEN!";
                return rawWcs;
            }

            if (isOsnapped)
            {
                // Khi bắt Osnap chính xác: chỉ chấp nhận nếu khớp 0° (±5°), 45° (±5°), hoặc 90° (±5°)
                double nearestRel = Math.Round(relDeg / 45.0) * 45.0;
                if (nearestRel > 90.0) nearestRel = 90.0;
                else if (nearestRel < -90.0) nearestRel = -90.0;
                double diff = Math.Abs(relDeg - nearestRel);
                if (diff <= 5.0)
                {
                    isLocked = true;
                    lockedAngleDeg = NormalizeDeg360(prevDeg + nearestRel);
                    return rawWcs;
                }
                isInvalidAngle = true;
                invalidReason = absRel < 45.0
                    ? "GOC < 45 DO — KHONG CO PHU KIEN!"
                    : "GOC LE — CHI HO TRO 0 / 45 / 90 DO!";
                return rawWcs;
            }

            // Khóa cứng vào đúng hướng có phụ kiện gần nhất: 0°, ±45°, ±90°
            double snappedRel = Math.Round(relDeg / 45.0) * 45.0;
            if (snappedRel > 90.0) snappedRel = 90.0;
            else if (snappedRel < -90.0) snappedRel = -90.0;

            double finalDeg = prevDeg + snappedRel;
            double rad = finalDeg * Math.PI / 180.0;
            isLocked = true;
            lockedAngleDeg = NormalizeDeg360(finalDeg);
            return new Point3d(
                baseWcs.X + Math.Cos(rad) * len,
                baseWcs.Y + Math.Sin(rad) * len,
                rawWcs.Z);
        }

        private static double NormalizeSigned180(double deg)
        {
            double r = (deg + 180.0) % 360.0;
            if (r < 0.0) r += 360.0;
            return r - 180.0;
        }

        private static double NormalizeDeg360(double deg)
        {
            double r = deg % 360.0;
            if (r < 0.0) r += 360.0;
            if (Math.Abs(r - 360.0) < 0.01) r = 0.0;
            return Math.Round(r);
        }

        private static double GetAdaptiveViewSize()
        {
            try
            {
                object vs = Application.GetSystemVariable("VIEWSIZE");
                if (vs != null)
                {
                    double v = Convert.ToDouble(vs, CultureInfo.InvariantCulture);
                    if (v > 50.0 && v < 10000000.0) return v;
                }
            }
            catch { }
            return 3000.0;
        }

        public static void DrawOverlay(
            WorldDraw worldDraw,
            Point3d baseWcs,
            Point3d snappedWcs,
            double halfWidthMm,
            bool isLocked,
            double lockedAngleDeg,
            bool isInvalidAngle = false,
            string invalidReason = null)
        {
            if (worldDraw == null) return;
            DrawOverlayCore(worldDraw.Geometry, worldDraw.SubEntityTraits, baseWcs, snappedWcs, halfWidthMm, isLocked, lockedAngleDeg, isInvalidAngle, invalidReason);
        }

        public static void DrawOverlay(
            ViewportDraw viewportDraw,
            Point3d baseWcs,
            Point3d snappedWcs,
            double halfWidthMm,
            bool isLocked,
            double lockedAngleDeg,
            bool isInvalidAngle = false,
            string invalidReason = null)
        {
            if (viewportDraw == null) return;
            DrawOverlayCore(viewportDraw.Geometry, viewportDraw.SubEntityTraits, baseWcs, snappedWcs, halfWidthMm, isLocked, lockedAngleDeg, isInvalidAngle, invalidReason);
        }

        private static void DrawOverlayCore(
            Geometry geom,
            SubEntityTraits traits,
            Point3d baseWcs,
            Point3d snappedWcs,
            double halfWidthMm,
            bool isLocked,
            double lockedAngleDeg,
            bool isInvalidAngle = false,
            string invalidReason = null)
        {
            if (geom == null || traits == null) return;
            short oldColor = traits.Color;

            try
            {
                double viewSize = GetAdaptiveViewSize();
                double compassR = Math.Max(220.0, viewSize * 0.16);
                double dotR = Math.Max(5.0, viewSize * 0.0034);
                double dotStep = dotR * 3.3;
                double txtH = Math.Max(45.0, viewSize * 0.024);

                int lockedIdx = -1;
                if (isLocked)
                {
                    lockedIdx = ((int)Math.Round(lockedAngleDeg / 45.0)) % 8;
                    if (lockedIdx < 0) lockedIdx += 8;
                }

                // 1. Vẽ 8 cụm chấm ••• quanh điểm gốc (0°, 45°, 90°, 135°, 180°, 225°, 270°, 315°)
                for (int k = 0; k < 8; k++)
                {
                    double ang = k * (Math.PI * 0.25);
                    double ux = Math.Cos(ang);
                    double uy = Math.Sin(ang);
                    bool lit = (k == lockedIdx);

                    traits.Color = lit ? (short)3 : (short)252;
                    for (int di = -1; di <= 1; di++)
                    {
                        double rr = compassR + di * dotStep;
                        Point3d cPt = new Point3d(baseWcs.X + ux * rr, baseWcs.Y + uy * rr, baseWcs.Z);
                        geom.Circle(cPt, dotR, Vector3d.ZAxis);
                    }

                    // Khi đang hút dính góc: vẽ thêm tia dẫn hướng xanh lá sáng nổi bật
                    if (lit)
                    {
                        double rayLen = Math.Max(compassR + dotStep * 4.0, baseWcs.DistanceTo(snappedWcs) + dotStep * 3.0);
                        Point3d rayEnd = new Point3d(baseWcs.X + ux * rayLen, baseWcs.Y + uy * rayLen, baseWcs.Z);
                        geom.WorldLine(baseWcs, rayEnd);
                    }
                }

                // 2. Vẽ nhãn chiều dài L=... màu xanh lá xoay song song theo đoạn đang kéo
                Vector3d seg = new Vector3d(snappedWcs.X - baseWcs.X, snappedWcs.Y - baseWcs.Y, 0.0);
                double segLen = seg.Length;
                if (segLen >= 10.0)
                {
                    Vector3d dir = seg.GetNormal();
                    Vector3d textDir = dir;
                    // Tự lật chữ khi kéo sang trái để không bao giờ bị lộn ngược
                    if (textDir.X < -0.01 || (Math.Abs(textDir.X) <= 0.01 && textDir.Y < 0.0))
                    {
                        textDir = -textDir;
                    }
                    Vector3d textUp = new Vector3d(-textDir.Y, textDir.X, 0.0);

                    string lbl = isInvalidAngle
                        ? (!string.IsNullOrEmpty(invalidReason) ? invalidReason : "GOC KHONG CO PHU KIEN!")
                        : (isLocked
                            ? string.Format(CultureInfo.InvariantCulture, "L={0:0} [{1:0}°]", segLen, lockedAngleDeg)
                            : string.Format(CultureInfo.InvariantCulture, "L={0:0}", segLen));

                    if (isInvalidAngle)
                    {
                        traits.Color = 1; // Đỏ cảnh báo
                        geom.WorldLine(baseWcs, snappedWcs);
                    }

                    double offset = Math.Max(halfWidthMm, 40.0) + txtH * 0.55;
                    Point3d mid = new Point3d(
                        (baseWcs.X + snappedWcs.X) * 0.5,
                        (baseWcs.Y + snappedWcs.Y) * 0.5,
                        baseWcs.Z);
                    // Lùi nhẹ vị trí chữ để căn giữa theo chiều dài chuỗi
                    Point3d txtPos = mid + textUp * offset - textDir * (lbl.Length * txtH * 0.30);

                    traits.Color = isInvalidAngle ? (short)1 : (short)3; // Đỏ cảnh báo hoặc Xanh lá sáng
                    geom.Text(txtPos, Vector3d.ZAxis, textDir, txtH, 1.0, 0.0, lbl);
                }
            }
            catch { }
            finally
            {
                traits.Color = oldColor;
            }
        }
    }
}
