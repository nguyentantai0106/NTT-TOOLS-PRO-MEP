using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using AcPolyline = Autodesk.AutoCAD.DatabaseServices.Polyline;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Dịch vụ thiết kế & dựng tự động Sơ Đồ Không Gian (Isometric 30°) Hệ Nước Ngưng (Condensate Drain) trong AutoCAD.
    /// Hỗ trợ 2 chế độ:
    /// 1. ISONN (GenerateIsometricFromPlan): Chiếu tự động từ mặt bằng ống nước ngưng / FCU sang Isometric 30° kèm cao độ theo độ dốc i%.
    /// 2. ISONNMAU (DrawTypicalCondensateIsometric): Vẽ trọn bộ Chi tiết Isometric điển hình chuẩn thi công (FCU trọng lực P-Trap + Cassette có bơm cổ ngỗng 180° + Legend + Ghi chú).
    /// </summary>
    public static class CondensateIsometricService
    {
        public const string LayerIsoPipe = "MEP_HVAC_ISO_NUOC_NGUNG";
        public const string LayerIsoFitting = "MEP_HVAC_ISO_NUOC_NGUNG_PHUKIEN";
        public const string LayerIsoText = "MEP_HVAC_ISO_NUOC_NGUNG_TEXT";
        public const string LayerIsoFrame = "MEP_HVAC_ISO_NUOC_NGUNG_KHUNG";

        private static readonly double Cos30 = Math.Cos(Math.PI / 6.0);
        private static readonly double Sin30 = 0.5;

        /// <summary>
        /// Phép chiếu trục đo Isometric chuẩn MEP (trục X = +30°, trục Y = +150°, trục Z = +90°).
        /// </summary>
        private static Point3d IsoPt(Point3d origin, double x, double y, double z)
        {
            double ix = origin.X + (x - y) * Cos30;
            double iy = origin.Y + (x + y) * Sin30 + z;
            return new Point3d(ix, iy, 0.0);
        }

        private static void EnsureLayer(Database db, Transaction tr, string layerName, short colorIndex, LineWeight lw)
        {
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (!lt.Has(layerName))
            {
                lt.UpgradeOpen();
                LayerTableRecord ltr = new LayerTableRecord();
                ltr.Name = layerName;
                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
                ltr.LineWeight = lw;
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
        }

        private static void EnsureIsoLayers(Database db, Transaction tr)
        {
            EnsureLayer(db, tr, LayerIsoPipe, 4, LineWeight.LineWeight035);     // Cyan đậm cho đường ống
            EnsureLayer(db, tr, LayerIsoFitting, 2, LineWeight.LineWeight025);  // Vàng cho phụ kiện (P-Trap, Tê Y, CO, Vent, Van)
            EnsureLayer(db, tr, LayerIsoText, 7, LineWeight.LineWeight018);     // Trắng cho chữ & ghi chú
            EnsureLayer(db, tr, LayerIsoFrame, 8, LineWeight.LineWeight013);    // Xám cho đường gióng & khung
        }

        private static AcPolyline AddPolyline2D(BlockTableRecord ms, Transaction tr, List<Point3d> pts, string layer, short colorIndex, bool closed, double constWidth)
        {
            if (pts == null || pts.Count < 2) return null;
            AcPolyline pl = new AcPolyline();
            for (int i = 0; i < pts.Count; i++)
            {
                pl.AddVertexAt(i, new Point2d(pts[i].X, pts[i].Y), 0.0, constWidth, constWidth);
            }
            pl.Closed = closed;
            pl.Layer = layer;
            pl.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
            ms.AppendEntity(pl);
            tr.AddNewlyCreatedDBObject(pl, true);
            return pl;
        }

        private static void AddLine(BlockTableRecord ms, Transaction tr, Point3d a, Point3d b, string layer, short colorIndex)
        {
            if (a.DistanceTo(b) < 0.5) return;
            Line ln = new Line(a, b);
            ln.Layer = layer;
            ln.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
            ms.AppendEntity(ln);
            tr.AddNewlyCreatedDBObject(ln, true);
        }

        private static void AddCircle(BlockTableRecord ms, Transaction tr, Point3d center, double radius, string layer, short colorIndex)
        {
            Circle c = new Circle(center, Vector3d.ZAxis, radius);
            c.Layer = layer;
            c.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
            ms.AppendEntity(c);
            tr.AddNewlyCreatedDBObject(c, true);
        }

        private static MText AddLabel(BlockTableRecord ms, Transaction tr, Point3d loc, string text, double height, double rotRad, AttachmentPoint attach, string layer, short colorIndex)
        {
            MText mt = new MText();
            mt.Location = loc;
            mt.Contents = text;
            mt.TextHeight = height;
            mt.Rotation = rotRad;
            mt.Attachment = attach;
            mt.Layer = layer;
            mt.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);
            ms.AppendEntity(mt);
            tr.AddNewlyCreatedDBObject(mt, true);
            return mt;
        }

        /// <summary>
        /// Vẽ hộp 3D Isometric tượng trưng dàn lạnh (FCU / Cassette)
        /// </summary>
        private static void DrawIsoEquipmentBox(BlockTableRecord ms, Transaction tr, Point3d origin, double cx, double cy, double cz, double dx, double dy, double dz, string title, double textH)
        {
            double x0 = cx - dx * 0.5, x1 = cx + dx * 0.5;
            double y0 = cy - dy * 0.5, y1 = cy + dy * 0.5;
            double z0 = cz, z1 = cz + dz;

            Point3d b00 = IsoPt(origin, x0, y0, z0);
            Point3d b10 = IsoPt(origin, x1, y0, z0);
            Point3d b11 = IsoPt(origin, x1, y1, z0);
            Point3d b01 = IsoPt(origin, x0, y1, z0);

            Point3d t00 = IsoPt(origin, x0, y0, z1);
            Point3d t10 = IsoPt(origin, x1, y0, z1);
            Point3d t11 = IsoPt(origin, x1, y1, z1);
            Point3d t01 = IsoPt(origin, x0, y1, z1);

            // Mặt trên
            AddPolyline2D(ms, tr, new List<Point3d> { t00, t10, t11, t01 }, LayerIsoFrame, 3, true, 0.0);
            // Cạnh nhìn thấy phía trước & 2 bên
            AddLine(ms, tr, b00, b10, LayerIsoFrame, 3);
            AddLine(ms, tr, b00, b01, LayerIsoFrame, 3);
            AddLine(ms, tr, b00, t00, LayerIsoFrame, 3);
            AddLine(ms, tr, b10, t10, LayerIsoFrame, 3);
            AddLine(ms, tr, b01, t01, LayerIsoFrame, 3);

            Point3d lblPt = IsoPt(origin, cx, cy, z1 + textH * 1.4);
            AddLabel(ms, tr, lblPt, title, textH * 0.9, 0.0, AttachmentPoint.BottomCenter, LayerIsoText, 3);
        }

        /// <summary>
        /// Vẽ mũi tên chỉ hướng dòng chảy trên đoạn thẳng Isometric
        /// </summary>
        private static void DrawIsoFlowArrow(BlockTableRecord ms, Transaction tr, Point3d pFrom, Point3d pTo, double arrowLen)
        {
            Vector3d v = pTo - pFrom;
            if (v.Length < arrowLen * 1.5) return;
            Vector3d u = v.GetNormal();
            Vector3d n = new Vector3d(-u.Y, u.X, 0.0);
            Point3d mid = new Point3d((pFrom.X + pTo.X) * 0.5, (pFrom.Y + pTo.Y) * 0.5, 0.0);
            Point3d tip = mid + u * (arrowLen * 0.6);
            Point3d back = mid - u * (arrowLen * 0.6);
            Point3d w1 = back + n * (arrowLen * 0.35);
            Point3d w2 = back - n * (arrowLen * 0.35);

            AddPolyline2D(ms, tr, new List<Point3d> { w1, tip, w2 }, LayerIsoFitting, 2, true, 0.0);
        }

        /// <summary>
        /// Vẽ ký hiệu Nút Thông Tắc (Cleanout - CO) và dấu gạch khớp nối
        /// </summary>
        private static void DrawIsoCleanout(BlockTableRecord ms, Transaction tr, Point3d pt, Vector3d dir, double size, double textH, string tag)
        {
            Vector3d u = dir.Length > 1e-3 ? dir.GetNormal() : new Vector3d(Cos30, Sin30, 0.0);
            Vector3d n = new Vector3d(-u.Y, u.X, 0.0);
            Point3d pEnd = pt + u * size;
            AddLine(ms, tr, pt, pEnd, LayerIsoFitting, 2);
            AddLine(ms, tr, pEnd - n * (size * 0.45), pEnd + n * (size * 0.45), LayerIsoFitting, 2);
            AddLine(ms, tr, pEnd + u * (size * 0.25) - n * (size * 0.35), pEnd + u * (size * 0.25) + n * (size * 0.35), LayerIsoFitting, 2);
            if (!string.IsNullOrEmpty(tag))
            {
                AddLabel(ms, tr, pEnd + u * (size * 0.6), tag, textH * 0.72, 0.0, AttachmentPoint.MiddleLeft, LayerIsoFitting, 2);
            }
        }

        /// <summary>
        /// Vẽ ký hiệu khớp nối mềm (Flexible Connector - 2 vạch chéo + vòng)
        /// </summary>
        private static void DrawIsoFlexConnector(BlockTableRecord ms, Transaction tr, Point3d pA, Point3d pB, double r)
        {
            Vector3d v = pB - pA;
            if (v.Length < 1.0) return;
            Vector3d u = v.GetNormal();
            Vector3d n = new Vector3d(-u.Y, u.X, 0.0);
            AddLine(ms, tr, pA - n * r, pA + n * r, LayerIsoFitting, 6);
            AddLine(ms, tr, pB - n * r, pB + n * r, LayerIsoFitting, 6);
            AddLine(ms, tr, pA - n * (r * 0.7), pB + n * (r * 0.7), LayerIsoFitting, 6);
            AddLine(ms, tr, pA + n * (r * 0.7), pB - n * (r * 0.7), LayerIsoFitting, 6);
        }

        /// <summary>
        /// Vẽ ký hiệu dấu Tê Y 45° tại giao điểm nhập nhánh vào ống góp
        /// </summary>
        private static void DrawIsoWyeMarker(BlockTableRecord ms, Transaction tr, Point3d pt, double r)
        {
            AddCircle(ms, tr, pt, r, LayerIsoFitting, 2);
        }

        /// <summary>
        /// Vẽ ký hiệu Phễu thu sàn / Cấp xả hở (Air Gap >= 50mm) tại chân trục đứng
        /// </summary>
        private static void DrawIsoFloorDrain(BlockTableRecord ms, Transaction tr, Point3d floorPt, double size, double textH)
        {
            Point3d topL = new Point3d(floorPt.X - size * 0.7, floorPt.Y, 0.0);
            Point3d topR = new Point3d(floorPt.X + size * 0.7, floorPt.Y, 0.0);
            Point3d botL = new Point3d(floorPt.X - size * 0.35, floorPt.Y - size * 0.6, 0.0);
            Point3d botR = new Point3d(floorPt.X + size * 0.35, floorPt.Y - size * 0.6, 0.0);

            AddPolyline2D(ms, tr, new List<Point3d> { topL, topR, botR, botL }, LayerIsoFitting, 2, true, 0.0);
            // Miệng cống & Air Gap
            AddLine(ms, tr, new Point3d(floorPt.X - size * 1.1, floorPt.Y, 0.0), new Point3d(floorPt.X + size * 1.1, floorPt.Y, 0.0), LayerIsoFrame, 8);
            AddLabel(ms, tr, new Point3d(floorPt.X + size * 0.9, floorPt.Y - size * 0.3, 0.0),
                "PHỄU THU SÀN / HỐ GA\n(XẢ HỞ AIR-GAP >= 50mm)", textH * 0.72, 0.0, AttachmentPoint.MiddleLeft, LayerIsoText, 7);
        }

        /// <summary>
        /// CHẾ ĐỘ 2 (ISONNMAU): Vẽ trọn bộ Chi tiết Isometric điển hình chuẩn thi công hệ nước ngưng
        /// (gồm FCU xả trọng lực có P-Trap + Cassette có bơm cổ ngỗng 180° + Ống góp dốc i=1% + Vent + Trục đứng + Phễu thu sàn + Bảng Legend & Ghi chú).
        /// </summary>
        public static bool DrawTypicalCondensateIsometric(Document doc, double textHeight, double slopePercent)
        {
            if (doc == null) return false;
            Editor ed = doc.Editor;
            Database db = doc.Database;

            PromptPointOptions ppo = new PromptPointOptions("\n[ĐHKK - ISONNMAU] Chọn điểm đặt Bộ Sơ Đồ Isometric Hệ Nước Ngưng Điển Hình: ");
            PromptPointResult ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) return false;

            Point3d basePt = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            double h = textHeight > 20.0 ? textHeight : 200.0;
            double sc = h / 200.0; // Tỷ lệ chuẩn theo cỡ chữ (1/100 -> sc=1.0, 1/200 -> sc=2.0)
            double slope = slopePercent > 0 ? slopePercent : 1.0;

            using (DocumentLock docLock = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                EnsureIsoLayers(db, tr);
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                // Hệ tọa độ 3D nội bộ (đơn vị mm nhân theo sc để đẹp đồng nhất ở mọi tỷ lệ bản vẽ)
                Point3d origin = new Point3d(basePt.X + 2600.0 * sc, basePt.Y + 1800.0 * sc, 0.0);
                double pipeW = 28.0 * sc;
                double zFloor = 0.0;
                double zCeil = 2700.0 * sc;
                double zHeaderStart = 3100.0 * sc;
                double zHeaderMid = 2980.0 * sc;
                double zHeaderEnd = 2850.0 * sc;

                // 1. Khung bao sơ đồ & Tiêu đề chính
                double frameW = 11500.0 * sc;
                double frameH = 7200.0 * sc;
                AddPolyline2D(ms, tr, new List<Point3d>
                {
                    basePt,
                    new Point3d(basePt.X + frameW, basePt.Y, 0.0),
                    new Point3d(basePt.X + frameW, basePt.Y + frameH, 0.0),
                    new Point3d(basePt.X, basePt.Y + frameH, 0.0)
                }, LayerIsoFrame, 8, true, 0.0);

                AddLabel(ms, tr, new Point3d(basePt.X + frameW * 0.5, basePt.Y + frameH - 280.0 * sc, 0.0),
                    "SƠ ĐỒ KHÔNG GIAN (ISOMETRIC 30°) HỆ THỐNG THOÁT NƯỚC NGƯNG ĐHKK",
                    h * 1.35, 0.0, AttachmentPoint.TopCenter, LayerIsoText, 4);
                AddLabel(ms, tr, new Point3d(basePt.X + frameW * 0.5, basePt.Y + frameH - 640.0 * sc, 0.0),
                    string.Format(CultureInfo.InvariantCulture, "TIÊU CHUẨN: ỐNG uPVC BỌC CÁCH NHIỆT SUPERLON 13-19mm | ĐỘ DỐC THIẾT KẾ i = {0:0.#}%", slope),
                    h * 0.85, 0.0, AttachmentPoint.TopCenter, LayerIsoFitting, 2);

                // 2. Đường gióng mốc cao độ (Sàn ±0.000 & Trần giả +2.700)
                Point3d floorLineL = new Point3d(basePt.X + 400.0 * sc, origin.Y + zFloor, 0.0);
                Point3d floorLineR = new Point3d(basePt.X + 7600.0 * sc, origin.Y + zFloor, 0.0);
                AddLine(ms, tr, floorLineL, floorLineR, LayerIsoFrame, 8);
                AddLabel(ms, tr, new Point3d(floorLineL.X, floorLineL.Y + 60.0 * sc, 0.0),
                    "COS SÀN HOÀN THIỆN ±0.000", h * 0.72, 0.0, AttachmentPoint.BottomLeft, LayerIsoFrame, 8);

                Point3d ceilLineL = new Point3d(basePt.X + 400.0 * sc, origin.Y + zCeil, 0.0);
                Point3d ceilLineR = new Point3d(basePt.X + 7600.0 * sc, origin.Y + zCeil, 0.0);
                AddLine(ms, tr, ceilLineL, ceilLineR, LayerIsoFrame, 8);
                AddLabel(ms, tr, new Point3d(ceilLineL.X, ceilLineL.Y + 60.0 * sc, 0.0),
                    "COS TRẦN GIẢ +2.700", h * 0.72, 0.0, AttachmentPoint.BottomLeft, LayerIsoFrame, 8);

                // 3. NHÁNH 1: FCU ÂM TRẦN XẢ TRỌNG LỰC (Khớp nối mềm -> Bẫy chữ P P-Trap -> Cleanout -> Tê Y 45°)
                double fcu1X = 0.0, fcu1Y = 2200.0 * sc, fcu1Z = 3350.0 * sc;
                DrawIsoEquipmentBox(ms, tr, origin, fcu1X, fcu1Y, fcu1Z, 900.0 * sc, 700.0 * sc, 350.0 * sc,
                    "FCU ÂM TRẦN\n(XẢ TRỌNG LỰC)", h * 0.8);

                Point3d f1Out = IsoPt(origin, fcu1X, fcu1Y - 350.0 * sc, fcu1Z + 60.0 * sc);
                Point3d f1FlexEnd = IsoPt(origin, fcu1X, fcu1Y - 620.0 * sc, fcu1Z + 60.0 * sc);
                DrawIsoFlexConnector(ms, tr, f1Out, f1FlexEnd, 65.0 * sc);

                // Bẫy nước chữ P (P-Trap: xuống -> đáy bẫy -> lên -> ngang ra ống góp)
                Point3d pTrapTop1 = IsoPt(origin, fcu1X, fcu1Y - 760.0 * sc, fcu1Z + 60.0 * sc);
                Point3d pTrapBot1 = IsoPt(origin, fcu1X, fcu1Y - 760.0 * sc, fcu1Z - 240.0 * sc);
                Point3d pTrapBot2 = IsoPt(origin, fcu1X, fcu1Y - 1020.0 * sc, fcu1Z - 240.0 * sc);
                Point3d pTrapUp = IsoPt(origin, fcu1X, fcu1Y - 1020.0 * sc, zHeaderStart + 120.0 * sc);
                Point3d f1Join = IsoPt(origin, fcu1X, 0.0, zHeaderStart);

                AddPolyline2D(ms, tr, new List<Point3d> { f1FlexEnd, pTrapTop1, pTrapBot1, pTrapBot2, pTrapUp }, LayerIsoFitting, 2, false, pipeW * 0.85);
                AddPolyline2D(ms, tr, new List<Point3d> { pTrapUp, f1Join }, LayerIsoPipe, 4, false, pipeW * 0.85);
                DrawIsoFlowArrow(ms, tr, pTrapUp, f1Join, 150.0 * sc);
                DrawIsoCleanout(ms, tr, pTrapTop1, new Vector3d(0.0, 1.0, 0.0), 150.0 * sc, h, "CO (THÔNG TẮC)");
                AddLabel(ms, tr, new Point3d(pTrapBot2.X - 80.0 * sc, pTrapBot2.Y - 110.0 * sc, 0.0),
                    "BẪY CHỮ P (P-TRAP)\nH >= 50mm", h * 0.72, 0.0, AttachmentPoint.TopRight, LayerIsoFitting, 2);
                AddLabel(ms, tr, new Point3d((pTrapUp.X + f1Join.X) * 0.5, (pTrapUp.Y + f1Join.Y) * 0.5 + 140.0 * sc, 0.0),
                    string.Format(CultureInfo.InvariantCulture, "uPVC Ø27 (i={0:0.#}%)", slope),
                    h * 0.75, -Math.PI / 6.0, AttachmentPoint.BottomCenter, LayerIsoText, 7);

                // 4. NHÁNH 2: CASSETTE / VRV CÓ BƠM NƯỚC NGƯNG (Đẩy lên cao -> Cổ ngỗng 180° -> Nhập trên Tê Y 45°)
                double fcu2X = 2400.0 * sc, fcu2Y = 1800.0 * sc, fcu2Z = 2800.0 * sc;
                DrawIsoEquipmentBox(ms, tr, origin, fcu2X, fcu2Y, fcu2Z, 850.0 * sc, 850.0 * sc, 320.0 * sc,
                    "CASSETTE / VRV\n(CÓ BƠM NƯỚC NGƯNG)", h * 0.8);

                Point3d f2Out = IsoPt(origin, fcu2X, fcu2Y - 425.0 * sc, fcu2Z + 120.0 * sc);
                Point3d f2PumpStart = IsoPt(origin, fcu2X, fcu2Y - 620.0 * sc, fcu2Z + 120.0 * sc);
                Point3d f2GooseTop1 = IsoPt(origin, fcu2X, fcu2Y - 620.0 * sc, zHeaderMid + 580.0 * sc);
                Point3d f2GooseTop2 = IsoPt(origin, fcu2X, fcu2Y - 920.0 * sc, zHeaderMid + 580.0 * sc);
                Point3d f2Drop = IsoPt(origin, fcu2X, fcu2Y - 920.0 * sc, zHeaderMid + 160.0 * sc);
                Point3d f2Join = IsoPt(origin, fcu2X, 0.0, zHeaderMid);

                AddPolyline2D(ms, tr, new List<Point3d> { f2Out, f2PumpStart, f2GooseTop1, f2GooseTop2, f2Drop }, LayerIsoFitting, 2, false, pipeW * 0.85);
                AddPolyline2D(ms, tr, new List<Point3d> { f2Drop, f2Join }, LayerIsoPipe, 4, false, pipeW * 0.85);
                DrawIsoFlowArrow(ms, tr, f2Drop, f2Join, 150.0 * sc);
                AddLabel(ms, tr, new Point3d((f2GooseTop1.X + f2GooseTop2.X) * 0.5, f2GooseTop1.Y + 110.0 * sc, 0.0),
                    "CỔ NGỖNG 180° (CHỐNG CHẢY NGƯỢC)\nH ĐẨY BƠM <= 750mm", h * 0.72, 0.0, AttachmentPoint.BottomCenter, LayerIsoFitting, 2);
                AddLabel(ms, tr, new Point3d((f2Drop.X + f2Join.X) * 0.5, (f2Drop.Y + f2Join.Y) * 0.5 + 140.0 * sc, 0.0),
                    string.Format(CultureInfo.InvariantCulture, "uPVC Ø27 (i={0:0.#}%)", slope),
                    h * 0.75, -Math.PI / 6.0, AttachmentPoint.BottomCenter, LayerIsoText, 7);

                // 5. ỐNG GÓP CHÍNH (HEADER) DỐC i=1% + ỐNG THÔNG HƠI (VENT) + CLEANOUT CUỐI TUYẾN
                Point3d hTail = IsoPt(origin, -450.0 * sc, 0.0, zHeaderStart + 25.0 * sc);
                Point3d hRiserTop = IsoPt(origin, 4800.0 * sc, 0.0, zHeaderEnd);

                // Ống góp chính từ f1Join -> f2Join (Ø34) -> hRiserTop (Ø42)
                AddPolyline2D(ms, tr, new List<Point3d> { hTail, f1Join, f2Join, hRiserTop }, LayerIsoPipe, 4, false, pipeW);
                DrawIsoWyeMarker(ms, tr, f1Join, 65.0 * sc);
                DrawIsoWyeMarker(ms, tr, f2Join, 65.0 * sc);
                DrawIsoFlowArrow(ms, tr, f1Join, f2Join, 170.0 * sc);
                DrawIsoFlowArrow(ms, tr, f2Join, hRiserTop, 170.0 * sc);

                // Cleanout đầu tuyến góp
                DrawIsoCleanout(ms, tr, hTail, new Vector3d(-Cos30, -Sin30, 0.0), 180.0 * sc, h, "CO ĐẦU TUYẾN");

                // Ống thông hơi (Air Vent Ø27) gần trục đứng
                Point3d ventBase = IsoPt(origin, 4050.0 * sc, 0.0, zHeaderEnd + 40.0 * sc);
                Point3d ventTop1 = IsoPt(origin, 4050.0 * sc, 0.0, zHeaderEnd + 780.0 * sc);
                Point3d ventTop2 = IsoPt(origin, 3850.0 * sc, 0.0, zHeaderEnd + 780.0 * sc);
                Point3d ventTip = IsoPt(origin, 3850.0 * sc, 0.0, zHeaderEnd + 620.0 * sc);
                AddPolyline2D(ms, tr, new List<Point3d> { ventBase, ventTop1, ventTop2, ventTip }, LayerIsoFitting, 2, false, pipeW * 0.7);
                AddLabel(ms, tr, new Point3d(ventTop1.X, ventTop1.Y + 90.0 * sc, 0.0),
                    "ỐNG THÔNG HƠI (AIR VENT Ø27)\nCO QUẶP CHỐNG BỤI", h * 0.72, 0.0, AttachmentPoint.BottomCenter, LayerIsoFitting, 2);

                // Nhãn cỡ ống góp + độ dốc + cao độ
                AddLabel(ms, tr, new Point3d((f1Join.X + f2Join.X) * 0.5, (f1Join.Y + f2Join.Y) * 0.5 - 160.0 * sc, 0.0),
                    string.Format(CultureInfo.InvariantCulture, "uPVC Ø34 - i={0:0.#}% (+2.850)", slope),
                    h * 0.8, Math.PI / 6.0, AttachmentPoint.TopCenter, LayerIsoText, 7);
                AddLabel(ms, tr, new Point3d((f2Join.X + hRiserTop.X) * 0.5, (f2Join.Y + hRiserTop.Y) * 0.5 - 160.0 * sc, 0.0),
                    string.Format(CultureInfo.InvariantCulture, "uPVC Ø42 - i={0:0.#}% (+2.790)\nTÊ Y 45° + BẢO ÔN SUPERLON", slope),
                    h * 0.8, Math.PI / 6.0, AttachmentPoint.TopCenter, LayerIsoText, 7);

                // 6. TRỤC ĐỨNG THOÁT NƯỚC NGƯNG (uPVC Ø49/Ø60) + VAN XẢ ĐÁY + PHỄU THU SÀN
                Point3d riserBot = IsoPt(origin, 4800.0 * sc, 0.0, zFloor + 160.0 * sc);
                Point3d drainFloor = IsoPt(origin, 4800.0 * sc, 0.0, zFloor);
                AddPolyline2D(ms, tr, new List<Point3d> { hRiserTop, riserBot }, LayerIsoPipe, 4, false, pipeW * 1.15);
                DrawIsoFlowArrow(ms, tr, hRiserTop, riserBot, 180.0 * sc);
                DrawIsoCleanout(ms, tr, new Point3d(riserBot.X, riserBot.Y + 420.0 * sc, 0.0), new Vector3d(1.0, 0.0, 0.0), 180.0 * sc, h, "CO / VAN XẢ ĐÁY");
                DrawIsoFloorDrain(ms, tr, drainFloor, 240.0 * sc, h);

                AddLabel(ms, tr, new Point3d(hRiserTop.X + 180.0 * sc, (hRiserTop.Y + riserBot.Y) * 0.5, 0.0),
                    "TRỤC ĐỨNG NƯỚC NGƯNG\nuPVC Ø49 / Ø60\n(BỌC BẢO ÔN 19mm)", h * 0.82, 0.0, AttachmentPoint.MiddleLeft, LayerIsoText, 4);

                // 7. BẢNG LEGEND & GHI CHÚ KỸ THUẬT THI CÔNG (Góc phải khung)
                double boxX = basePt.X + 7950.0 * sc;
                double boxY = basePt.Y + 450.0 * sc;
                double boxW = 3250.0 * sc;
                double boxH = 5400.0 * sc;
                AddPolyline2D(ms, tr, new List<Point3d>
                {
                    new Point3d(boxX, boxY, 0.0),
                    new Point3d(boxX + boxW, boxY, 0.0),
                    new Point3d(boxX + boxW, boxY + boxH, 0.0),
                    new Point3d(boxX, boxY + boxH, 0.0)
                }, LayerIsoFrame, 8, true, 0.0);

                AddLabel(ms, tr, new Point3d(boxX + boxW * 0.5, boxY + boxH - 180.0 * sc, 0.0),
                    "GHI CHÚ KỸ THUẬT & CHÚ GIẢI", h * 0.95, 0.0, AttachmentPoint.TopCenter, LayerIsoFitting, 2);

                string notes =
                    "1. VẬT LIỆU ỐNG:\n" +
                    "   - Ống nhựa uPVC Class 2 (Tiền Phong / Bình Minh).\n" +
                    "   - Bọc bảo ôn Superlon/Armaflex dày 13-19mm\n" +
                    "     toàn tuyến chống đọng sương.\n\n" +
                    "2. ĐỘ DỐC & KẾT NỐI:\n" +
                    string.Format(CultureInfo.InvariantCulture, "   - Độ dốc tối thiểu i >= {0:0.#}% về trục đứng.\n", slope) +
                    "   - Bắt buộc nối nhánh bằng Tê Y 45° (Wye),\n" +
                    "     cấm nối T vuông 90° gây trào ngược.\n\n" +
                    "3. BẪY NƯỚC & BƠM NƯỚC NGƯNG:\n" +
                    "   - FCU xả trọng lực: bắt buộc lắp P-Trap (H>=50mm)\n" +
                    "     + nút thông tắc (CO) tại đầu bẫy.\n" +
                    "   - Cassette/VRV có bơm: đẩy cao + cổ ngỗng 180°\n" +
                    "     nhập từ phía trên ống góp chính.\n\n" +
                    "4. THÔNG HƠI & XẢ HỞ:\n" +
                    "   - Lắp ống thông hơi Ø27 (co quặp chống bụi).\n" +
                    "   - Chân trục đứng xả hở (Air Gap >= 50mm)\n" +
                    "     vào phễu thu sàn / hố ga.\n\n" +
                    "5. NGHIỆM THU:\n" +
                    "   - Thử kín nước ngâm đầy 24 giờ, không rò rỉ\n" +
                    "     trước khi bọc bảo ôn và đóng trần giả.";

                AddLabel(ms, tr, new Point3d(boxX + 160.0 * sc, boxY + boxH - 580.0 * sc, 0.0),
                    notes, h * 0.72, 0.0, AttachmentPoint.TopLeft, LayerIsoText, 7);

                tr.Commit();
            }

            ed.Regen();
            ed.WriteMessage("\n[ĐHKK - ISONNMAU] ✓ Đã vẽ hoàn chỉnh Bộ Sơ Đồ Isometric Hệ Nước Ngưng Điển Hình (P-Trap + Cổ ngỗng 180° + Tê Y 45° + Vent + Ghi chú)!\n");
            return true;
        }

        /// <summary>
        /// CHẾ ĐỘ 1 (ISONN): Tự động dựng sơ đồ Isometric 30° trực tiếp từ mặt bằng ống nước ngưng / FCU đã chọn trên bản vẽ CAD.
        /// </summary>
        public static bool GenerateIsometricFromPlan(Document doc, double textHeight, double slopePercent)
        {
            if (doc == null) return false;
            Editor ed = doc.Editor;
            Database db = doc.Database;

            PromptSelectionOptions pso = new PromptSelectionOptions();
            pso.MessageForAdding = "\n[ĐHKK - ISONN] Quét chọn tuyến ống nước ngưng (LWPOLYLINE/LINE) & dàn lạnh trên mặt bằng: ";
            PromptSelectionResult psr = ed.GetSelection(pso);
            if (psr.Status != PromptStatus.OK || psr.Value == null || psr.Value.Count == 0) return false;

            PromptPointOptions ppo = new PromptPointOptions("\n[ĐHKK - ISONN] Chọn điểm đặt Sơ Đồ Isometric 30°: ");
            PromptPointResult ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) return false;

            Point3d placePt = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            double h = textHeight > 20.0 ? textHeight : 200.0;
            double sc = h / 200.0;
            double slope = slopePercent > 0 ? slopePercent : 1.0;

            using (DocumentLock docLock = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                EnsureIsoLayers(db, tr);
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                List<List<Point3d>> pipePaths = new List<List<Point3d>>();
                List<Point3d> fcuPts = new List<Point3d>();
                double minX = double.MaxValue, minY = double.MaxValue;
                double maxX = double.MinValue, maxY = double.MinValue;

                foreach (SelectedObject so in psr.Value)
                {
                    if (so == null || so.ObjectId.IsNull) continue;
                    Entity ent = tr.GetObject(so.ObjectId, OpenMode.ForRead) as Entity;
                    if (ent == null || ent.IsErased) continue;

                    if (ent is AcPolyline)
                    {
                        AcPolyline pl = (AcPolyline)ent;
                        if (pl.NumberOfVertices < 2) continue;
                        List<Point3d> pts = new List<Point3d>();
                        for (int i = 0; i < pl.NumberOfVertices; i++)
                        {
                            Point3d p = pl.GetPoint3dAt(i);
                            pts.Add(new Point3d(p.X, p.Y, 0.0));
                            if (p.X < minX) minX = p.X;
                            if (p.X > maxX) maxX = p.X;
                            if (p.Y < minY) minY = p.Y;
                            if (p.Y > maxY) maxY = p.Y;
                        }
                        pipePaths.Add(pts);
                    }
                    else if (ent is Line)
                    {
                        Line ln = (Line)ent;
                        Point3d a = new Point3d(ln.StartPoint.X, ln.StartPoint.Y, 0.0);
                        Point3d b = new Point3d(ln.EndPoint.X, ln.EndPoint.Y, 0.0);
                        pipePaths.Add(new List<Point3d> { a, b });
                        if (a.X < minX) minX = a.X; if (a.X > maxX) maxX = a.X;
                        if (a.Y < minY) minY = a.Y; if (a.Y > maxY) maxY = a.Y;
                        if (b.X < minX) minX = b.X; if (b.X > maxX) maxX = b.X;
                        if (b.Y < minY) minY = b.Y; if (b.Y > maxY) maxY = b.Y;
                    }
                    else if (ent is BlockReference)
                    {
                        BlockReference br = (BlockReference)ent;
                        Point3d p = new Point3d(br.Position.X, br.Position.Y, 0.0);
                        fcuPts.Add(p);
                        if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
                        if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
                    }
                }

                if (pipePaths.Count == 0)
                {
                    ed.WriteMessage("\n[ĐHKK - ISONN] Không tìm thấy đoạn ống LWPOLYLINE / LINE nào trong vùng chọn!\n");
                    return false;
                }

                // Tìm điểm thoát cuối (ưu tiên đầu mút xa nhất theo trục X/Y để hạ trục đứng thoát nước ngưng)
                Point3d riserPlanPt = pipePaths[0][pipePaths[0].Count - 1];
                double bestExitScore = double.MinValue;
                for (int i = 0; i < pipePaths.Count; i++)
                {
                    Point3d pEnd = pipePaths[i][pipePaths[i].Count - 1];
                    double score = (pEnd.X - minX) + (maxY - pEnd.Y);
                    if (score > bestExitScore)
                    {
                        bestExitScore = score;
                        riserPlanPt = pEnd;
                    }
                }

                double startElevMm = 2850.0;
                double pipeW = 24.0 * sc;
                Point3d isoOrigin = new Point3d(placePt.X + 1800.0 * sc, placePt.Y + 1200.0 * sc, 0.0);

                // Tính độ cao Z tại mỗi điểm dựa trên khoảng cách tới điểm thoát trục đứng (xa trục đứng -> cao hơn theo độ dốc i%)
                double maxDistToRiser = 1.0;
                for (int i = 0; i < pipePaths.Count; i++)
                {
                    for (int j = 0; j < pipePaths[i].Count; j++)
                    {
                        double d = pipePaths[i][j].DistanceTo(riserPlanPt);
                        if (d > maxDistToRiser) maxDistToRiser = d;
                    }
                }
                double riserTopZ = Math.Max(1800.0, startElevMm - maxDistToRiser * (slope / 100.0));

                // Chiếu từng tuyến ống sang Isometric 30°
                List<Point3d> allIsoPts = new List<Point3d>();
                for (int i = 0; i < pipePaths.Count; i++)
                {
                    List<Point3d> planPts = pipePaths[i];
                    List<Point3d> isoPath = new List<Point3d>();
                    for (int j = 0; j < planPts.Count; j++)
                    {
                        Point3d p = planPts[j];
                        double dToRiser = p.DistanceTo(riserPlanPt);
                        double z = riserTopZ + dToRiser * (slope / 100.0);
                        Point3d ip = IsoPt(isoOrigin, p.X - minX, p.Y - minY, z);
                        isoPath.Add(ip);
                        allIsoPts.Add(ip);
                    }

                    AddPolyline2D(ms, tr, isoPath, LayerIsoPipe, 4, false, pipeW);

                    // Ghi chú cỡ ống + mũi tên độ dốc trên đoạn dài nhất của tuyến
                    int bestSeg = 0;
                    double bestLen = 0.0;
                    for (int j = 0; j < isoPath.Count - 1; j++)
                    {
                        double l = isoPath[j].DistanceTo(isoPath[j + 1]);
                        if (l > bestLen) { bestLen = l; bestSeg = j; }
                    }
                    if (bestLen > 300.0 * sc)
                    {
                        Point3d pA = isoPath[bestSeg];
                        Point3d pB = isoPath[bestSeg + 1];
                        // Mũi tên hướng về phía điểm thấp hơn (gần riserPlanPt hơn)
                        double dA = planPts[bestSeg].DistanceTo(riserPlanPt);
                        double dB = planPts[bestSeg + 1].DistanceTo(riserPlanPt);
                        DrawIsoFlowArrow(ms, tr, dA >= dB ? pA : pB, dA >= dB ? pB : pA, 150.0 * sc);

                        double ang = Math.Atan2(pB.Y - pA.Y, pB.X - pA.X);
                        if (ang > Math.PI * 0.5) ang -= Math.PI;
                        if (ang < -Math.PI * 0.5) ang += Math.PI;

                        double segZ = riserTopZ + Math.Min(dA, dB) * (slope / 100.0);
                        string dia = (bestLen > 2500.0) ? "uPVC Ø34" : "uPVC Ø27";
                        Point3d mid = new Point3d((pA.X + pB.X) * 0.5, (pA.Y + pB.Y) * 0.5 + 120.0 * sc, 0.0);
                        AddLabel(ms, tr, mid,
                            string.Format(CultureInfo.InvariantCulture, "{0} i={1:0.#}% (+{2:0.000})", dia, slope, segZ / 1000.0),
                            h * 0.72, ang, AttachmentPoint.BottomCenter, LayerIsoText, 7);
                    }
                }

                // Vẽ phụ kiện P-Trap + hộp FCU Isometric cho từng dàn lạnh được chọn
                for (int f = 0; f < fcuPts.Count; f++)
                {
                    Point3d fp = fcuPts[f];
                    double dToRiser = fp.DistanceTo(riserPlanPt);
                    double zPipe = riserTopZ + dToRiser * (slope / 100.0);
                    double zFcu = zPipe + 380.0 * sc;

                    DrawIsoEquipmentBox(ms, tr, isoOrigin, fp.X - minX, fp.Y - minY, zFcu,
                        650.0 * sc, 520.0 * sc, 260.0 * sc, string.Format("FCU-{0:00}", f + 1), h * 0.72);

                    // Ống xả đứng + P-Trap từ đáy FCU xuống tuyến ống nước ngưng
                    Point3d pTop = IsoPt(isoOrigin, fp.X - minX, fp.Y - minY, zFcu);
                    Point3d pTrapBot = IsoPt(isoOrigin, fp.X - minX, fp.Y - minY, zPipe - 160.0 * sc);
                    Point3d pTrapOut = IsoPt(isoOrigin, fp.X - minX + 180.0 * sc, fp.Y - minY, zPipe - 160.0 * sc);
                    Point3d pPipePt = IsoPt(isoOrigin, fp.X - minX + 180.0 * sc, fp.Y - minY, zPipe);
                    AddPolyline2D(ms, tr, new List<Point3d> { pTop, pTrapBot, pTrapOut, pPipePt }, LayerIsoFitting, 2, false, pipeW * 0.8);
                }

                // Vẽ Trục đứng thoát nước ngưng + Ống thông hơi + Phễu thu sàn tại điểm thoát cuối
                Point3d isoRiserTop = IsoPt(isoOrigin, riserPlanPt.X - minX, riserPlanPt.Y - minY, riserTopZ);
                Point3d isoRiserBot = IsoPt(isoOrigin, riserPlanPt.X - minX, riserPlanPt.Y - minY, 160.0 * sc);
                Point3d isoFloorPt = IsoPt(isoOrigin, riserPlanPt.X - minX, riserPlanPt.Y - minY, 0.0);

                AddPolyline2D(ms, tr, new List<Point3d> { isoRiserTop, isoRiserBot }, LayerIsoPipe, 4, false, pipeW * 1.15);
                DrawIsoFlowArrow(ms, tr, isoRiserTop, isoRiserBot, 160.0 * sc);
                DrawIsoCleanout(ms, tr, new Point3d(isoRiserBot.X, isoRiserBot.Y + 380.0 * sc, 0.0), new Vector3d(1.0, 0.0, 0.0), 160.0 * sc, h, "CO / VAN XẢ ĐÁY");
                DrawIsoFloorDrain(ms, tr, isoFloorPt, 220.0 * sc, h);

                // Ống thông hơi đỉnh trục
                Point3d ventTop = IsoPt(isoOrigin, riserPlanPt.X - minX, riserPlanPt.Y - minY, riserTopZ + 680.0 * sc);
                Point3d ventBent = IsoPt(isoOrigin, riserPlanPt.X - minX - 180.0 * sc, riserPlanPt.Y - minY, riserTopZ + 680.0 * sc);
                Point3d ventEnd = IsoPt(isoOrigin, riserPlanPt.X - minX - 180.0 * sc, riserPlanPt.Y - minY, riserTopZ + 520.0 * sc);
                AddPolyline2D(ms, tr, new List<Point3d> { isoRiserTop, ventTop, ventBent, ventEnd }, LayerIsoFitting, 2, false, pipeW * 0.7);
                AddLabel(ms, tr, new Point3d(ventTop.X, ventTop.Y + 90.0 * sc, 0.0),
                    "AIR VENT Ø27", h * 0.72, 0.0, AttachmentPoint.BottomCenter, LayerIsoFitting, 2);

                AddLabel(ms, tr, new Point3d(isoRiserTop.X + 160.0 * sc, (isoRiserTop.Y + isoRiserBot.Y) * 0.5, 0.0),
                    string.Format(CultureInfo.InvariantCulture, "TRỤC ĐỨNG NƯỚC NGƯNG\nuPVC Ø49 (+{0:0.000} -> ±0.000)", riserTopZ / 1000.0),
                    h * 0.78, 0.0, AttachmentPoint.MiddleLeft, LayerIsoText, 4);

                // Tiêu đề bản vẽ Isometric
                AddLabel(ms, tr, new Point3d(placePt.X, placePt.Y - 260.0 * sc, 0.0),
                    string.Format(CultureInfo.InvariantCulture, "SƠ ĐỒ ISOMETRIC 30° HỆ NƯỚC NGƯNG ({0} TUYẾN, {1} FCU, i = {2:0.#}%)", pipePaths.Count, fcuPts.Count, slope),
                    h * 1.05, 0.0, AttachmentPoint.TopLeft, LayerIsoText, 4);

                tr.Commit();
            }

            ed.Regen();
            ed.WriteMessage("\n[ĐHKK - ISONN] ✓ Đã dựng Sơ Đồ Isometric 30° hệ nước ngưng từ mặt bằng thành công!\n");
            return true;
        }
    }
}
