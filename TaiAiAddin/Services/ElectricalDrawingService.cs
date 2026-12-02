using System;

using System.Collections.Generic;

using System.IO;

using System.Linq;

using System.Reflection;

using Autodesk.AutoCAD.ApplicationServices;

using Autodesk.AutoCAD.Colors;

using Autodesk.AutoCAD.DatabaseServices;

using Autodesk.AutoCAD.EditorInput;

using Autodesk.AutoCAD.Geometry;

using TaiAiAddin.Models;

namespace TaiAiAddin.Services

{

    public class ElectricalDrawingService

    {

        private const string LayerBorder = "E-BORDER";

        private const string LayerSchematic = "E-SCHEMATIC";

        private const string LayerBusbar = "E-BUSBAR";

        private const string LayerText = "E-TEXT";

        private const string LayerLoad3P = "E-LOAD-3P";

        private const string LayerLoad1P = "E-LOAD-1P";

        private const string LayerControl = "E-CONTROL";

        private const string LayerMetering = "E-METERING";

        private ObjectIdCollection _currentCabinetEntities = new ObjectIdCollection();

        /// <summary>

        /// Thông tin 2 điểm Point kết nối của Block MCCB

        /// </summary>

        public class BlockConnectionInfo

        {

            public bool HasPoints { get; set; }

            public Point3d Point1 { get; set; }

            public Point3d Point2 { get; set; }

            public double Distance { get; set; }

            public double RotationAngle { get; set; }

            public bool HasAttributes { get; set; }

            public List<string> AttributeTags { get; set; }

            public BlockConnectionInfo()

            {

                AttributeTags = new List<string>();

            }

        }

        /// <summary>

        /// Vẽ toàn bộ Sơ đồ nguyên lý tủ điện DẠNG DỌC với tham số tinh chỉnh kích thước từ Preview

        /// và các tùy chọn bật/tắt thiết bị phụ trợ (Cầu chì, Đèn báo pha, Relay, MCT, SPD, Spare)

        /// </summary>

        public bool DrawSingleLineDiagram(Document doc, ElectricalPanel panel, Point3d origin, DrawingParameters p = null)

        {

            if (doc == null || panel == null) return false;

            if (p == null) p = new DrawingParameters();
            panel.LastOriginX = origin.X;
            panel.LastOriginY = origin.Y;
            panel.HasLastOrigin = true;
            panel.DrawingParams = p.Clone();

            if (p.LayoutScheme != LayoutScheme.LayoutBasic)
            {
                return PanelTreeDrawerService.DrawTreeDiagram(doc, panel, origin, p);
            }

            Database db = doc.Database;

            Editor ed = doc.Editor;

            _currentCabinetEntities.Clear();

            using (doc.LockDocument())

            {

                // Tải trước tất cả Block vào bản vẽ trước khi mở Transaction chính

                PreloadAllBlocks(db);

                using (Transaction tr = db.TransactionManager.StartTransaction())

                {

                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);

                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);

                // Khởi tạo các Layer chuẩn màu

                EnsureLayer(db, tr, LayerBorder, 7);

                EnsureLayer(db, tr, LayerSchematic, 7);

                EnsureLayer(db, tr, LayerBusbar, 7);

                EnsureLayer(db, tr, LayerText, 7);

                EnsureLayer(db, tr, LayerLoad3P, 1);    // Màu 1: Đỏ (3 Pha)

                EnsureLayer(db, tr, LayerLoad1P, 3);    // Màu 3: Xanh lá (1 Pha)

                EnsureLayer(db, tr, LayerControl, 3);   // Màu 3: Xanh lá (Dây đo lường & Rơ le)

                EnsureLayer(db, tr, LayerMetering, 4);  // Màu 4: Cyan (Cầu chì, Đồng hồ PM)

                // 1. KÍCH THƯỚC HÌNH HỌC THEO THAM SỐ TINH CHỈNH & TỰ ĐỘNG CO DÃN

                if (p.AutoFitSpacing)

                {

                    p.AutoFitForPanel(panel);

                }

                double colW = p.ColWidth;

                double hdrMainW = p.HeaderMainWidth;

                double hdrSubW = p.HeaderSubWidth;

                double totalHdrW = p.TotalHeaderWidth;

                double hName = p.RowNameHeight;

                double hCircuit = p.RowCircuitHeight;

                double hPower = p.RowPowerHeight;

                double hCableZone = (p.RowCableHeight > 0) ? p.RowCableHeight : 85.0;

                double totalTableH = hName + hCircuit + hPower;

                int loadCount = panel.Loads.Count;

                int nSpareCols = p.IncludeSpare ? ((p.SpareCount3P + p.SpareCount1P > 0) ? (p.SpareCount3P + p.SpareCount1P) : Math.Max(1, p.SpareCount)) : 0;

                int totalCols = loadCount + nSpareCols + (p.IncludeSpd ? 1 : 0) + (panel.HasCapacitorBank ? 1 : 0);

                double totalLoadW = totalCols * colW;

                double totalTableW = totalHdrW + totalLoadW;

                double x0 = origin.X;

                double y0 = origin.Y;

                double yTableBottom = y0;

                double yTableTop = yTableBottom + totalTableH;

                // 2. VẼ BẢNG THỐNG KÊ PHÍA DƯỚI (VERTICAL TABLE GRID GỒM CÔNG SUẤT, SỐ MẠCH, PHỤ TẢI)

                DrawVerticalTableGrid(btr, tr, x0, yTableBottom, hdrMainW, hdrSubW, colW, totalCols,

                    hName, hCircuit, hPower, loadCount);

                // Điền dữ liệu text vào bảng

                PopulateTableData(btr, tr, panel, x0, yTableBottom, hdrMainW, hdrSubW, colW,

                    hName, hCircuit, hPower, p.TextSize, p.IncludeSpare, p.IncludeSpd, panel.HasCapacitorBank, p.SpareCount3P, p.SpareCount1P);

                // 3. KHUNG VỎ TỦ ĐIỆN PHÍA TRÊN (ENCLOSURE) - ĐẶT CÁCH MÉP TRÊN BẢNG 1 ĐOẠN CABLE ZONE

                double cabBot = yTableTop + hCableZone;

                double cabH = (p.CabinetHeight > 0) ? p.CabinetHeight : 145.0;

                double cabTop = cabBot + cabH;

                double cabLeft = x0 - 8.0;

                // Chiều rộng vỏ tủ: đảm bảo đủ chỗ cho cả bảng tải và cụm đo lường bên phải

                double minCabRight = x0 + totalHdrW + Math.Min(2.0, (double)loadCount) * colW + 65.0;

                double cabRight = Math.Max(x0 + totalTableW + 28.0, minCabRight);

                Entity cabRect = AddRectangle(btr, tr, new Point3d(cabLeft, cabTop, 0), new Point3d(cabRight, cabBot, 0), LayerBorder, 7);

                // 4. THANH CÁI ĐỒNG CHÍNH (MAIN COPPER BUSBAR)

                double busY = cabBot + 65.0;

                double busStartX = x0 + totalHdrW - 8.0;

                double busEndX = x0 + totalTableW + 8.0;

                AddLine(btr, tr, new Point3d(busStartX, busY, 0), new Point3d(busEndX, busY, 0), LayerBusbar, 7);
                if (panel.IsSinglePhasePanel)
                {
                    AddText(btr, tr, "BUSBAR 1P+N+PE (220V)", new Point3d(busStartX + 2.0, busY + 2.5, 0), 2.0, AttachmentPoint.BottomLeft, LayerText, 0);
                }

                // 5. NẠP VÀ PHÂN TÍCH 2 ĐIỂM POINT KẾT NỐI CỦA BLOCK MCCB & DOL

                ObjectId mccbBlockId = GetOrLoadMccbBlock(db);

                ObjectId dolBlockId = GetOrLoadDolBlock(db);

                BlockConnectionInfo connInfo = AnalyzeBlockConnection(db, tr, mccbBlockId);

                double targetBreakerCenterY = cabBot + 25.0;

                // 6. VẼ CÁC NHÁNH LỘ RA (DÂY NGUỒN CHẠY XUỐNG MÉP TRÊN BẢNG & GHI CHÚ CÁP DỌC THEO DÂY)

                for (int i = 0; i < loadCount; i++)

                {

                    ElectricalLoad load = panel.Loads[i];

                    double fx = x0 + totalHdrW + (i + 0.5) * colW;

                    bool is3P = load.Phase == PhaseType.ThreePhase;

                    string loadLayer = is3P ? LayerLoad3P : LayerLoad1P;

                    int loadColor = is3P ? 1 : 3;

                    AddCircle(btr, tr, new Point3d(fx, busY, 0), 0.8, LayerSchematic);

                    bool isSpareLoad = load.IsSpare || (!string.IsNullOrEmpty(load.LoadName) && (load.LoadName.ToUpper().Contains("SPARE") || load.LoadName.ToUpper().Contains("DỰ PHÒNG")));

                    bool drawWire = !isSpareLoad && load.DrawOutgoingWire;

                    SldInteractiveItem branchItem = (p != null) ? p.FindCustomItem("LOAD_CB_" + i) : null;
                    InsertBreakerWithConnectionPoints(btr, tr, mccbBlockId, dolBlockId, connInfo, fx, busY, yTableTop, targetBreakerCenterY, load.BreakerSpec, false, load.Starter, load.Control, loadLayer, loadColor, drawWire, branchItem);

                    // GHI CHÚ CÁP ĐIỆN DỌC THEO DÂY NGUỒN (CHỮ MÀU TRẮNG, 1 HÀNG DUY NHẤT, NẰM BÊN TRÁI DÂY)

                    string cableStr = load.FullCableString;

                    if (drawWire && !string.IsNullOrEmpty(cableStr))

                    {

                        Point3d textStartPt = new Point3d(fx - 1.2, yTableTop + 4.0, 0);

                        AddText(btr, tr, cableStr, textStartPt, p.TextSize > 0 ? p.TextSize : 2.0, AttachmentPoint.BottomLeft, LayerText, Math.PI / 2.0, 7);

                    }

                }

                int currentExtraCol = loadCount;

                // Nhánh Lộ Dự Phòng (nếu được bật - hỗ trợ nhiều lộ 3P & 1P, mặc định không vẽ dây ra từ CB)

                if (p.IncludeSpare)

                {

                    int n3P = p.SpareCount3P;

                    int n1P = p.SpareCount1P;

                    if (n3P + n1P == 0) n3P = Math.Max(1, p.SpareCount);

                    for (int s = 0; s < n3P; s++)

                    {

                        double spareCenterX = x0 + totalHdrW + (currentExtraCol + 0.5) * colW;

                        AddCircle(btr, tr, new Point3d(spareCenterX, busY, 0), 0.8, LayerSchematic);

                        InsertBreakerWithConnectionPoints(btr, tr, mccbBlockId, dolBlockId, connInfo, spareCenterX, busY, yTableTop, targetBreakerCenterY, "MCCB 3P-25kA 40A", false, StarterType.Direct, ControlMode.None, LayerLoad3P, 1, p.DrawSpareOutgoingWire);

                        if (p.DrawSpareOutgoingWire)

                        {

                            AddText(btr, tr, "Cu/XLPE/PVC 4C-10mm2 + (E) Cu/PVC 1C-10mm2", new Point3d(spareCenterX - 1.2, yTableTop + 4.0, 0), p.TextSize > 0 ? p.TextSize : 2.0, AttachmentPoint.BottomLeft, LayerText, Math.PI / 2.0, 7);

                        }

                        currentExtraCol++;

                    }

                    for (int s = 0; s < n1P; s++)

                    {

                        double spareCenterX = x0 + totalHdrW + (currentExtraCol + 0.5) * colW;

                        AddCircle(btr, tr, new Point3d(spareCenterX, busY, 0), 0.8, LayerSchematic);

                        InsertBreakerWithConnectionPoints(btr, tr, mccbBlockId, dolBlockId, connInfo, spareCenterX, busY, yTableTop, targetBreakerCenterY, "MCB 1P-6kA 16A", false, StarterType.Direct, ControlMode.None, LayerLoad1P, 3, p.DrawSpareOutgoingWire);

                        if (p.DrawSpareOutgoingWire)

                        {

                            AddText(btr, tr, "Cu/PVC/PVC 2Cx2.5mm2 + E2.5mm2", new Point3d(spareCenterX - 1.2, yTableTop + 4.0, 0), p.TextSize > 0 ? p.TextSize : 2.0, AttachmentPoint.BottomLeft, LayerText, Math.PI / 2.0, 7);

                        }

                        currentExtraCol++;

                    }

                }

                // Nhánh Chống Sét Lan Truyền SPD (nếu được bật)

                if (p.IncludeSpd)

                {

                    double spdCenterX = x0 + totalHdrW + (currentExtraCol + 0.5) * colW;

                    AddCircle(btr, tr, new Point3d(spdCenterX, busY, 0), 0.8, LayerSchematic);

                    double spdBoxY = cabBot + 10.0;

                    InsertBreakerWithConnectionPoints(btr, tr, mccbBlockId, dolBlockId, connInfo, spdCenterX, busY, spdBoxY + 5.0, targetBreakerCenterY, "MCCB 3P-10kA 40A", false, StarterType.Direct, ControlMode.None, LayerSchematic, 7);

                    // Hộp SPD

                    AddRectangle(btr, tr, new Point3d(spdCenterX - 4.0, spdBoxY + 5.0, 0), new Point3d(spdCenterX + 4.0, spdBoxY - 5.0, 0), LayerSchematic, 7);

                    AddText(btr, tr, "CHỐNG SÉT LAN TRUYỀN", new Point3d(spdCenterX, spdBoxY - 9.0, 0), 2.0, AttachmentPoint.TopCenter, LayerText, 0);

                    currentExtraCol++;

                }

                // Nhánh Tụ Bù Công Suất Phản Kháng (nếu được bật)

                if (panel.HasCapacitorBank)

                {

                    double capCenterX = x0 + totalHdrW + (currentExtraCol + 0.5) * colW;

                    AddCircle(btr, tr, new Point3d(capCenterX, busY, 0), 0.8, LayerSchematic);

                    DrawCapacitorBankBranch(btr, tr, capCenterX, busY, cabBot, panel.CapacitorBankKvar, panel.CapacitorSteps);

                    currentExtraCol++;

                }

                // 7. NHÁNH CẤP NGUỒN TỔNG (INCOMING FEEDER) & CÁC BLOCK ĐO LƯỜNG (CẦU CHÌ, MCT, ĐÈN BÁO PHA, RELAY)

                double incomingX = x0 + totalHdrW + Math.Min(2.0, (double)loadCount) * colW;

                double incomingTop = cabTop + 25.0;

                double blkScale = (p != null && p.MeteringBlockScale > 0) ? p.MeteringBlockScale : 0.1;

                double topBranchY = cabTop - 15.0;

                // Vị trí MCT và Breaker Tổng

                double mctCenterY = busY + 22.0;

                double mainCbCenterY = p.IncludeMct ? ((topBranchY + mctCenterY + 14.0) / 2.0) : ((topBranchY + busY) / 2.0);

                double mccbDist = connInfo.Distance > 0 ? connInfo.Distance : 8.051;

                Point3d worldMccbTop = new Point3d(incomingX, mainCbCenterY + mccbDist / 2.0, 0);

                Point3d worldMccbBot = new Point3d(incomingX, mainCbCenterY - mccbDist / 2.0, 0);

                if (panel.Incomer == IncomerType.DualATS)

                {

                    // NGUỒN KÉP ATS

                    DrawDualAtsIncomer(btr, tr, incomingX, incomingTop, topBranchY, worldMccbTop, panel);

                }

                else if (panel.Incomer == IncomerType.DualInterlock)

                {

                    // NGUỒN KÉP KHÓA LIÊN ĐỘNG

                    DrawDualInterlockIncomer(btr, tr, incomingX, incomingTop, topBranchY, worldMccbTop, panel, p);

                }

                else

                {

                    // NGUỒN ĐƠN LƯỚI TIÊU CHUẨN

                    DrawIncomingArrow(btr, tr, new Point3d(incomingX, incomingTop, 0));

                    AddText(btr, tr, "CẤP NGUỒN TỪ CHỦ ĐẦU TƯ", new Point3d(incomingX, incomingTop + 7.0, 0), 2.8, AttachmentPoint.BottomCenter, LayerText, 0);

                    if (!string.IsNullOrEmpty(panel.MainCableSpec))

                    {

                        AddText(btr, tr, panel.MainCableSpec, new Point3d(incomingX, incomingTop + 2.5, 0), 2.3, AttachmentPoint.BottomCenter, LayerText, 0);

                    }

                    // Dây cấp nguồn đứng:

                    AddLine(btr, tr, new Point3d(incomingX, incomingTop, 0), new Point3d(incomingX, topBranchY, 0), LayerSchematic, 7);

                    // (Wire drawn via AddOrthogonalWire below)

                }

                // Chèn Block MCCB Tổng xoay đứng (Đồng bộ Move, Rotate, Scale từ Preview)
                SldInteractiveItem mainCustom = (p != null) ? p.FindCustomItem("MAIN_BREAKER") : null;
                double mainCadOffX = 0;
                double mainCadOffY = 0;
                double mainCadRot = 0;
                double mainCadScale = 1.0;
                if (mainCustom != null && !mainCustom.IsDeleted)
                {
                    mainCadOffX = mainCustom.OffsetX / 2.8;
                    mainCadOffY = -mainCustom.OffsetY / 2.8;
                    mainCadRot = mainCustom.RotationAngle * Math.PI / 180.0;
                    mainCadScale = mainCustom.Scale;
                }

                Point3d actualMccbCenter = new Point3d(incomingX + mainCadOffX, mainCbCenterY + mainCadOffY, 0);
                Point3d actualMccbTop = new Point3d(actualMccbCenter.X, actualMccbCenter.Y + mccbDist / 2.0 * mainCadScale, 0);
                Point3d actualMccbBot = new Point3d(actualMccbCenter.X, actualMccbCenter.Y - mccbDist / 2.0 * mainCadScale, 0);

                // Dây từ nguồn đỉnh tủ đến ngõ vào MCCB Tổng (Dây trực giao thích ứng)
                AddOrthogonalWire(btr, tr, new Point3d(incomingX, topBranchY, 0), actualMccbTop, LayerSchematic, 7);

                if (mccbBlockId != ObjectId.Null && !mccbBlockId.IsErased)
                {
                    BlockReference mainMccbRef = new BlockReference(actualMccbBot, mccbBlockId);
                    mainMccbRef.Rotation = connInfo.RotationAngle + mainCadRot;
                    mainMccbRef.ScaleFactors = new Scale3d(mainCadScale, mainCadScale, 1.0);
                    mainMccbRef.Layer = LayerSchematic;
                    btr.AppendEntity(mainMccbRef);
                    tr.AddNewlyCreatedDBObject(mainMccbRef, true);
                    _currentCabinetEntities.Add(mainMccbRef.ObjectId);
                }
                else
                {
                    double rectH = 8.0 * mainCadScale;
                    double rectW = 4.0 * mainCadScale;
                    AddRectangle(btr, tr, new Point3d(actualMccbCenter.X - rectW / 2.0, actualMccbCenter.Y + rectH / 2.0, 0),
                        new Point3d(actualMccbCenter.X + rectW / 2.0, actualMccbCenter.Y - rectH / 2.0, 0), LayerSchematic, 7);
                    AddLine(btr, tr, new Point3d(actualMccbCenter.X - rectW / 2.0, actualMccbCenter.Y - rectH / 2.0, 0),
                        new Point3d(actualMccbCenter.X + rectW / 2.0, actualMccbCenter.Y + rectH / 2.0, 0), LayerSchematic, 7);
                }

                // Chữ thông số MCCB Tổng (bên trái)
                string[] mparts = panel.MainBreakerSpec.Split(' ');
                string ml1 = mparts.Length > 0 ? mparts[0] : "MCCB";
                string ml2 = mparts.Length > 1 ? mparts[1] : "";
                string ml3 = mparts.Length > 2 ? mparts[2] : "";

                double mtextX = actualMccbCenter.X - 5.5 * mainCadScale;
                AddText(btr, tr, ml1, new Point3d(mtextX, actualMccbCenter.Y + 3.0 * mainCadScale, 0), 2.0 * mainCadScale, AttachmentPoint.MiddleRight, LayerText, 0);
                AddText(btr, tr, ml2, new Point3d(mtextX, actualMccbCenter.Y, 0), 2.0 * mainCadScale, AttachmentPoint.MiddleRight, LayerText, 0);
                if (!string.IsNullOrEmpty(ml3)) AddText(btr, tr, ml3, new Point3d(mtextX, actualMccbCenter.Y - 3.0 * mainCadScale, 0), 2.0 * mainCadScale, AttachmentPoint.MiddleRight, LayerText, 0);

                // Đoạn 3 & 4: Từ cực dưới MCCB Tổng -> MCT -> Busbar
                if (p.IncludeMct)
                {
                    AddOrthogonalWire(btr, tr, actualMccbBot, new Point3d(incomingX, mctCenterY + 4.0, 0), LayerSchematic, 7);
                    DrawMctRings(btr, tr, new Point3d(incomingX, mctCenterY, 0));
                    AddText(btr, tr, panel.IsSinglePhasePanel ? "1xCT" : "3xMCT", new Point3d(incomingX - 6.0, mctCenterY, 0), 2.0, AttachmentPoint.MiddleRight, LayerText, 0);
                    AddLine(btr, tr, new Point3d(incomingX, mctCenterY - 4.0, 0), new Point3d(incomingX, busY, 0), LayerSchematic, 7);
                }
                else
                {
                    AddOrthogonalWire(btr, tr, actualMccbBot, new Point3d(incomingX, busY, 0), LayerSchematic, 7);
                }

                AddCircle(btr, tr, new Point3d(incomingX, busY, 0), 0.8, LayerSchematic);

                // 8. CỤM THIẾT BỊ PHỤ TRỢ (CẦU CHÌ, ĐÈN BÁO PHA, RELAY, PM - TƯƠNG TÁC TỰ DO)
                bool hasAccessory = p.IncludeFuse || p.IncludeLamps || p.IncludeRelay || p.IncludeMct;
                if (hasAccessory)
                {
                    AddCircle(btr, tr, new Point3d(incomingX, topBranchY, 0), 0.8, LayerSchematic);
                    double dropX = incomingX + 22.0;

                    // (A) CẦU CHÌ ĐO LƯỜNG (TỰ DO DI CHUYỂN, XOAY, SCALE)
                    if (p.IncludeFuse)
                    {
                        Point3d fusePt1, fusePt2;
                        ObjectId fuseBlockId = GetOrLoadFuseBlock(db, tr, out fusePt1, out fusePt2);
                        bool hasFuseBlock = (fuseBlockId != ObjectId.Null && !fuseBlockId.IsErased);
                        double fuseInX = incomingX + 4.0;
                        double fuseOutX = fuseInX + 10.192;

                        SldInteractiveItem fuseCustom = (p != null) ? p.FindCustomItem("ACCESSORY_FUSE") : null;
                        double fuseCadOffX = 0, fuseCadOffY = 0, fuseCadScale = 1.0, fuseCadRot = 0;
                        if (fuseCustom != null && !fuseCustom.IsDeleted)
                        {
                            fuseCadOffX = fuseCustom.OffsetX / 2.8;
                            fuseCadOffY = -fuseCustom.OffsetY / 2.8;
                            fuseCadScale = fuseCustom.Scale;
                            fuseCadRot = fuseCustom.RotationAngle * Math.PI / 180.0;
                        }

                        Point3d actualFuseIn = new Point3d(fuseInX + fuseCadOffX, topBranchY + fuseCadOffY, 0);
                        Point3d actualFuseOut = new Point3d(fuseOutX + fuseCadOffX, topBranchY + fuseCadOffY, 0);

                        AddOrthogonalWire(btr, tr, new Point3d(incomingX, topBranchY, 0), actualFuseIn, LayerSchematic, 7);

                        if (hasFuseBlock)
                        {
                            double fuseInsX = actualFuseIn.X - fusePt1.X * blkScale * fuseCadScale;
                            double fuseInsY = actualFuseIn.Y - fusePt1.Y * blkScale * fuseCadScale;
                            BlockReference fuseRef = new BlockReference(new Point3d(fuseInsX, fuseInsY, 0), fuseBlockId);
                            fuseRef.ScaleFactors = new Scale3d(blkScale * fuseCadScale, blkScale * fuseCadScale, 1.0);
                            fuseRef.Rotation = fuseCadRot;
                            fuseRef.Layer = LayerMetering;
                            fuseRef.ColorIndex = 4;
                            btr.AppendEntity(fuseRef);
                            tr.AddNewlyCreatedDBObject(fuseRef, true);
                            _currentCabinetEntities.Add(fuseRef.ObjectId);
                        }
                        else
                        {
                            AddRectangle(btr, tr, new Point3d(actualFuseIn.X, actualFuseIn.Y + 2.0 * fuseCadScale, 0), new Point3d(actualFuseOut.X, actualFuseOut.Y - 2.0 * fuseCadScale, 0), LayerMetering, 4);
                            AddText(btr, tr, "3x2A FUSE", new Point3d((actualFuseIn.X + actualFuseOut.X) / 2.0, actualFuseIn.Y + 3.2 * fuseCadScale, 0), 1.8 * fuseCadScale, AttachmentPoint.BottomCenter, LayerMetering, 0, 4);
                        }

                        AddOrthogonalWire(btr, tr, actualFuseOut, new Point3d(dropX, topBranchY, 0), LayerSchematic, 7);
                    }
                    else
                    {
                        AddLine(btr, tr, new Point3d(incomingX, topBranchY, 0), new Point3d(dropX, topBranchY, 0), LayerSchematic, 7);
                    }

                    // (B) ĐÈN BÁO PHA (R, Y, B - TỰ DO DI CHUYỂN, XOAY, SCALE)
                    if (p.IncludeLamps)
                    {
                        Point3d lampInPt;
                        ObjectId lampsBlockId = GetOrLoadLampsBlock(db, tr, out lampInPt);
                        bool hasLampsBlock = (lampsBlockId != ObjectId.Null && !lampsBlockId.IsErased);
                        double lampStartX = dropX + 2.0;

                        SldInteractiveItem lampsCustom = (p != null) ? p.FindCustomItem("ACCESSORY_LAMPS") : null;
                        double lampCadOffX = 0, lampCadOffY = 0, lampCadScale = 1.0, lampCadRot = 0;
                        if (lampsCustom != null && !lampsCustom.IsDeleted)
                        {
                            lampCadOffX = lampsCustom.OffsetX / 2.8;
                            lampCadOffY = -lampsCustom.OffsetY / 2.8;
                            lampCadScale = lampsCustom.Scale;
                            lampCadRot = lampsCustom.RotationAngle * Math.PI / 180.0;
                        }

                        Point3d actualLampStart = new Point3d(lampStartX + lampCadOffX, topBranchY + lampCadOffY, 0);
                        AddOrthogonalWire(btr, tr, new Point3d(dropX, topBranchY, 0), actualLampStart, LayerSchematic, 7);

                        if (hasLampsBlock)
                        {
                            double lampInsX = actualLampStart.X - lampInPt.X * blkScale * lampCadScale;
                            double lampInsY = actualLampStart.Y - lampInPt.Y * blkScale * lampCadScale;
                            BlockReference lampRef = new BlockReference(new Point3d(lampInsX, lampInsY, 0), lampsBlockId);
                            lampRef.ScaleFactors = new Scale3d(blkScale * lampCadScale, blkScale * lampCadScale, 1.0);
                            lampRef.Rotation = lampCadRot;
                            lampRef.Layer = LayerSchematic;
                            btr.AppendEntity(lampRef);
                            tr.AddNewlyCreatedDBObject(lampRef, true);
                            _currentCabinetEntities.Add(lampRef.ObjectId);
                        }
                        else
                        {
                            double[] lampOffsets = panel.IsSinglePhasePanel ? new double[] { 6.0 * lampCadScale } : new double[] { 3.0 * lampCadScale, 10.0 * lampCadScale, 17.0 * lampCadScale };
                            string[] lampNames = panel.IsSinglePhasePanel ? new string[] { "220V" } : new string[] { "R", "Y", "B" };
                            int[] lampColors = panel.IsSinglePhasePanel ? new int[] { 1 } : new int[] { 1, 2, 5 };
                            AddLine(btr, tr, actualLampStart, new Point3d(actualLampStart.X + (panel.IsSinglePhasePanel ? 10.0 : 20.0) * lampCadScale, actualLampStart.Y, 0), LayerSchematic, 7);
                            for (int l = 0; l < lampOffsets.Length; l++)
                            {
                                double lx = actualLampStart.X + lampOffsets[l];
                                AddCircle(btr, tr, new Point3d(lx, actualLampStart.Y, 0), 1.8 * lampCadScale, LayerSchematic, lampColors[l]);
                                AddText(btr, tr, lampNames[l], new Point3d(lx, actualLampStart.Y + 3.2 * lampCadScale, 0), 1.8 * lampCadScale, AttachmentPoint.BottomCenter, LayerText, 0, lampColors[l]);
                            }
                        }
                    }

                    // (C) DÂY ĐIỀU KHIỂN & ĐO LƯỜNG MÀU XANH LÁ RẼ XUỐNG RELAY & PM
                    if (p.IncludeRelay || p.IncludeMct)
                    {
                        AddCircle(btr, tr, new Point3d(dropX, topBranchY, 0), 0.6, LayerControl, 3);
                        double relayX = dropX + 7.0;
                        double relayY = topBranchY - 14.0;
                        double pmX = dropX + 7.0;
                        double pmY = mctCenterY;
                        double greenDropEndY = p.IncludeMct ? pmY : relayY;

                        AddLine(btr, tr, new Point3d(dropX, topBranchY, 0), new Point3d(dropX, greenDropEndY, 0), LayerControl, 3);

                        // (D) RƠ LE BẢO VỆ
                        if (p.IncludeRelay)
                        {
                            Point3d relayConnPt;
                            ObjectId relayBlockId = GetOrLoadRelayBlock(db, tr, out relayConnPt);
                            bool hasRelayBlock = (relayBlockId != ObjectId.Null && !relayBlockId.IsErased);

                            SldInteractiveItem relayCustom = (p != null) ? p.FindCustomItem("ACCESSORY_RELAY") : null;
                            double relayCadOffX = 0, relayCadOffY = 0, relayCadScale = 1.0, relayCadRot = 0;
                            if (relayCustom != null && !relayCustom.IsDeleted)
                            {
                                relayCadOffX = relayCustom.OffsetX / 2.8;
                                relayCadOffY = -relayCustom.OffsetY / 2.8;
                                relayCadScale = relayCustom.Scale;
                                relayCadRot = relayCustom.RotationAngle * Math.PI / 180.0;
                            }

                            Point3d actualRelay = new Point3d(relayX + relayCadOffX, relayY + relayCadOffY, 0);
                            AddOrthogonalWire(btr, tr, new Point3d(dropX, relayY, 0), actualRelay, LayerControl, 3);

                            if (hasRelayBlock)
                            {
                                double rScale = ((p.RelayScale > 0) ? p.RelayScale : 0.334) * relayCadScale;
                                double rInsX = actualRelay.X - relayConnPt.X * rScale;
                                double rInsY = actualRelay.Y - relayConnPt.Y * rScale;
                                BlockReference relayRef = new BlockReference(new Point3d(rInsX, rInsY, 0), relayBlockId);
                                relayRef.ScaleFactors = new Scale3d(rScale, rScale, 1.0);
                                relayRef.Rotation = relayCadRot;
                                relayRef.Layer = LayerControl;
                                relayRef.ColorIndex = 3;
                                btr.AppendEntity(relayRef);
                                tr.AddNewlyCreatedDBObject(relayRef, true);
                                _currentCabinetEntities.Add(relayRef.ObjectId);
                            }
                            else
                            {
                                AddRectangle(btr, tr, new Point3d(actualRelay.X, actualRelay.Y + 3.0 * relayCadScale, 0), new Point3d(actualRelay.X + 11.0 * relayCadScale, actualRelay.Y - 3.0 * relayCadScale, 0), LayerControl, 3);
                                AddLine(btr, tr, new Point3d(actualRelay.X + 5.5 * relayCadScale, actualRelay.Y + 3.0 * relayCadScale, 0), new Point3d(actualRelay.X + 5.5 * relayCadScale, actualRelay.Y - 3.0 * relayCadScale, 0), LayerControl, 3);
                                AddLine(btr, tr, actualRelay, new Point3d(actualRelay.X + 11.0 * relayCadScale, actualRelay.Y, 0), LayerControl, 3);
                                AddText(btr, tr, "OV", new Point3d(actualRelay.X + 2.75 * relayCadScale, actualRelay.Y + 1.5 * relayCadScale, 0), 1.5 * relayCadScale, AttachmentPoint.MiddleCenter, LayerControl, 0, 3);
                                AddText(btr, tr, "UV", new Point3d(actualRelay.X + 8.25 * relayCadScale, actualRelay.Y + 1.5 * relayCadScale, 0), 1.5 * relayCadScale, AttachmentPoint.MiddleCenter, LayerControl, 0, 3);
                                AddText(btr, tr, "EF", new Point3d(actualRelay.X + 2.75 * relayCadScale, actualRelay.Y - 1.5 * relayCadScale, 0), 1.5 * relayCadScale, AttachmentPoint.MiddleCenter, LayerControl, 0, 3);
                                AddText(btr, tr, "OC", new Point3d(actualRelay.X + 8.25 * relayCadScale, actualRelay.Y - 1.5 * relayCadScale, 0), 1.5 * relayCadScale, AttachmentPoint.MiddleCenter, LayerControl, 0, 3);
                            }
                        }

                        // (E) ĐỒNG HỒ ĐA NĂNG PM
                        if (p.IncludeMct)
                        {
                            SldInteractiveItem pmCustom = (p != null) ? p.FindCustomItem("ACCESSORY_PM") : null;
                            double pmCadOffX = 0, pmCadOffY = 0, pmCadScale = 1.0, pmCadRot = 0;
                            if (pmCustom != null && !pmCustom.IsDeleted)
                            {
                                pmCadOffX = pmCustom.OffsetX / 2.8;
                                pmCadOffY = -pmCustom.OffsetY / 2.8;
                                pmCadScale = pmCustom.Scale;
                                pmCadRot = pmCustom.RotationAngle * Math.PI / 180.0;
                            }

                            Point3d actualPm = new Point3d(pmX + pmCadOffX, pmY + pmCadOffY, 0);
                            AddOrthogonalWire(btr, tr, new Point3d(dropX, pmY, 0), actualPm, LayerControl, 3);
                            AddRectangle(btr, tr, new Point3d(actualPm.X, actualPm.Y + 4.5 * pmCadScale, 0), new Point3d(actualPm.X + 11.0 * pmCadScale, actualPm.Y - 4.5 * pmCadScale, 0), LayerMetering, 4);
                            AddText(btr, tr, "PM", new Point3d(actualPm.X + 5.5 * pmCadScale, actualPm.Y, 0), 2.2 * pmCadScale, AttachmentPoint.MiddleCenter, LayerMetering, 0, 4);
                            AddOrthogonalWire(btr, tr, new Point3d(incomingX + 1.5, mctCenterY, 0), actualPm, LayerControl, 3);
                            AddCircle(btr, tr, new Point3d(incomingX + 1.5, mctCenterY, 0), 0.5, LayerControl, 3);
                        }
                    }
                }

                // 8.1. VẼ CÁC ĐỐI TƯỢNG SAO CHÉP (COPIED ITEMS TRÊN BẢN VẼ CAD)
                if (p != null && p.SldCustomItems != null)
                {
                    foreach (var cItem in p.SldCustomItems)
                    {
                        if (cItem.IsCopied && !cItem.IsDeleted)
                        {
                            double cOffX = cItem.OffsetX / 2.8;
                            double cOffY = -cItem.OffsetY / 2.8;
                            double cRot = cItem.RotationAngle * Math.PI / 180.0;
                            double cScale = cItem.Scale;
                            Point3d cPos = new Point3d(x0 + totalHdrW + cOffX, targetBreakerCenterY + cOffY, 0);

                            if (cItem.ItemType == "MainBreaker" || cItem.ItemType == "BranchBreaker")
                            {
                                if (mccbBlockId != ObjectId.Null && !mccbBlockId.IsErased)
                                {
                                    BlockReference cRef = new BlockReference(cPos, mccbBlockId);
                                    cRef.Rotation = connInfo.RotationAngle + cRot;
                                    cRef.ScaleFactors = new Scale3d(cScale, cScale, 1.0);
                                    cRef.Layer = LayerSchematic;
                                    btr.AppendEntity(cRef);
                                    tr.AddNewlyCreatedDBObject(cRef, true);
                                    _currentCabinetEntities.Add(cRef.ObjectId);
                                }
                                else
                                {
                                    AddRectangle(btr, tr, new Point3d(cPos.X - 2.0 * cScale, cPos.Y + 4.0 * cScale, 0), new Point3d(cPos.X + 2.0 * cScale, cPos.Y - 4.0 * cScale, 0), LayerSchematic, 7);
                                }
                                AddText(btr, tr, cItem.DisplayName, new Point3d(cPos.X - 5.0 * cScale, cPos.Y, 0), 1.6 * cScale, AttachmentPoint.MiddleRight, LayerText, 0);
                            }
                        }
                    }
                }

                // 9. TIÊU ĐỀ TỦ ĐIỆN & CÔNG SUẤT

                double titleX = cabLeft + 8.0;

                double titleY = cabTop - 10.0;

                AddText(btr, tr, string.Format("TỦ ĐIỆN: {0}", panel.PanelName), new Point3d(titleX, titleY, 0), 3.5, AttachmentPoint.TopLeft, LayerText, 0);

                AddText(btr, tr, string.Format("(Ptt= {0:N3} KW)", panel.TotalCalculatedPowerKW), new Point3d(titleX, titleY - 7.0, 0), 3.0, AttachmentPoint.TopLeft, LayerText, 0);

                // 10. TIẾP ĐỊA TỦ ĐIỆN (EARTHING)

                                // 10. TIẾP ĐỊA TỦ ĐIỆN (EARTHING)

                DrawSideEarthing(btr, tr, new Point3d(cabRight, cabTop - 25.0, 0));

                // TÍNH TOÁN TỶ LỆ KHUNG BẢN VẼ A3 (420 x 297 mm)

                double diagWidth = Math.Max(cabRight, x0 + totalTableW) - origin.X + 15.0;

                double diagHeight = incomingTop - yTableBottom + 30.0;

                double scaleA3 = 1.0;

                if (p.IncludeTitleBlock)

                {

                    double sx = (diagWidth + (p.IncludeLegend ? 105.0 : 20.0)) / 330.0;

                    double sy = diagHeight / 265.0;

                    double maxRatio = Math.Max(sx, sy);

                    if (maxRatio > 1.0)

                    {

                        scaleA3 = Math.Ceiling(maxRatio * 10.0) / 10.0;

                    }

                }

                // 11. BẢNG CHÚ THÍCH KÝ HIỆU BLOCK (LEGEND) NẾU ĐƯỢC CHỌN

                if (p.IncludeLegend)

                {

                    double legX = origin.X + Math.Max(cabRight + 12.0, x0 + totalTableW + 10.0);

                    if (p.IncludeTitleBlock && (legX > origin.X + 355.0 * scaleA3 - 102.0))

                    {

                        legX = origin.X + 355.0 * scaleA3 - 102.0;

                    }

                    double legY = origin.Y + (p.IncludeTitleBlock ? (282.0 * scaleA3) : incomingTop);

                    // Đồng bộ tọa độ dịch chuyển tự do từ Canvas Preview sang CAD

                    legX += (p.LegendOffsetX / 2.8) * scaleA3;

                    legY -= (p.LegendOffsetY / 2.8) * scaleA3;

                    DrawLegendTable(db, btr, tr, new Point3d(legX, legY, 0), panel, p, scaleA3);

                }

                // 12. LỒNG KHUNG BẢN VẼ A3 NGANG (TỪ HT - Khung ten A3-HE DIEN.dwg)

                if (p.IncludeTitleBlock)

                {

                    InsertTitleBlockA3(db, btr, tr, origin, scaleA3, p, panel, 

                        !string.IsNullOrEmpty(p.DrawingTitle) ? p.DrawingTitle : ("SƠ ĐỒ NGUYÊN LÝ TỦ " + panel.PanelName), 

                        !string.IsNullOrEmpty(p.DrawingNumber) ? (p.DrawingNumber + "-01") : "EL-01");

                }

                // 13. VẼ MẶT NGOÀI VỎ TỦ THÀNH BẢN VẼ RIÊNG BIỆT (FRONT VIEW ENCLOSURE SHEET)

                if (p.DrawFrontView)

                {

                    double fvOffsetX = p.IncludeTitleBlock ? (450.0 * scaleA3) : (Math.Max(cabRight, x0 + totalTableW) + 50.0);

                    Point3d fvOrigin = new Point3d(origin.X + fvOffsetX, origin.Y, 0);

                    DrawFrontViewEnclosureSheet(db, btr, tr, fvOrigin, scaleA3, p, panel);

                }

                // 11. TẠO GROUP VÀ GẮN XDATA ĐỂ PHỤC VỤ CHỨC NĂNG CẬP NHẬT TỦ ĐIỆN VỀ SAU

                try

                {

                    RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForWrite);

                    if (!rat.Has(PanelStorageService.RegAppName))

                    {

                        RegAppTableRecord ratr = new RegAppTableRecord();

                        ratr.Name = PanelStorageService.RegAppName;

                        rat.Add(ratr);

                        tr.AddNewlyCreatedDBObject(ratr, true);

                    }

                    // Áp dụng tỷ lệ xuất CAD (mặc định 55x) quanh điểm chèn origin trước khi lưu XData/ANCHOR & Group
                    double cadScale = (p.CadDrawScale > 0.0) ? p.CadDrawScale : 55.0;
                    PanelStorageService.ScaleEntitiesUniformly(tr, _currentCabinetEntities, origin, cadScale);

                    // Lưu toàn bộ cấu hình tủ vào XData của vỏ tủ cabRect

                    ResultBuffer rb = PanelStorageService.SerializePanelToXData(panel, origin, p);

                    cabRect.XData = rb;

                    // Gắn thêm XData nhỏ nhận diện panelName lên các đối tượng chính để double-click ở đâu cũng nhận được

                    ResultBuffer idRb = new ResultBuffer(

                        new TypedValue((int)DxfCode.ExtendedDataRegAppName, PanelStorageService.RegAppName),

                        new TypedValue((int)DxfCode.ExtendedDataAsciiString, panel.PanelName)

                    );

                    foreach (ObjectId entId in _currentCabinetEntities)

                    {

                        if (entId.IsValid && !entId.IsNull && !entId.IsErased)

                        {

                            try

                            {

                                DBObject entObj = tr.GetObject(entId, OpenMode.ForWrite, false, true);

                                if (entObj != null && !(entObj is AttributeReference) && entObj != cabRect)

                                {

                                    entObj.XData = idRb;

                                }

                            }

                            catch { }

                        }

                    }

                    DBDictionary groupDict = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForWrite);

                    string cleanName = "TAIAI_PANEL_" + panel.PanelName.Replace("-", "_").Replace(" ", "_");

                    if (groupDict.Contains(cleanName))

                    {

                        Group oldG = tr.GetObject(groupDict.GetAt(cleanName), OpenMode.ForWrite) as Group;

                        if (oldG != null) oldG.Erase();

                    }

                    PanelStorageService.AttachAnchorAndRoleXData(tr, panel.PanelName, rb, _currentCabinetEntities, null);
                    Group newG = new Group("Tủ điện " + panel.PanelName, false);

                    foreach (ObjectId id in _currentCabinetEntities)

                    {

                        if (id.IsValid && !id.IsNull && !id.IsErased)

                        {

                            try

                            {

                                DBObject obj = tr.GetObject(id, OpenMode.ForRead, false, true);

                                if (obj is Entity && !(obj is AttributeReference))

                                {

                                    newG.Append(id);

                                }

                            }

                            catch { }

                        }

                    }

                    groupDict.SetAt(cleanName, newG);

                    tr.AddNewlyCreatedDBObject(newG, true);

                    try { newG.XData = rb; } catch { }

                    PanelStorageService.SavePanelToNod(db, panel);

                }

                catch { }

                tr.Commit();

                }

            }

            ed.WriteMessage(string.Format("\n[TaiAi] Đã hoàn thành vẽ Sơ đồ nguyên lý tủ điện '{0}' chuẩn kích thước không lỗi chữ!", panel.PanelName));

            return true;

        }

        /// <summary>

        /// Cập nhật lại sơ đồ nguyên lý tủ điện đã xuất ra trước đó trên bản vẽ AutoCAD

        /// Tự động tìm tủ cũ, xóa các đối tượng cũ và vẽ lại đúng vị trí ban đầu với dữ liệu mới.

        /// </summary>

        public bool UpdateSingleLineDiagram(Document doc, ElectricalPanel panel, DrawingParameters p)
        {
            if (doc == null || panel == null) return false;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            Point3d insertPt = Point3d.Origin;
            bool foundOld = false;

            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                // 1. Đọc ngược tọa độ thực tế trên bản vẽ CAD (nếu Kỹ sư đã dùng lệnh MOVE kéo cả tủ hoặc kéo từng thiết bị trên CAD)
                foundOld = PanelStorageService.SyncLivePositionsFromCad(db, tr, panel, p, out insertPt);

                // 2. Thu thập toàn bộ đối tượng của tủ (qua Group + qua XData PanelName trên ModelSpace)
                List<ObjectId> allIds = PanelStorageService.CollectAllPanelEntityIds(db, tr, panel.PanelName);
                if (allIds.Count > 0)
                {
                    if (!foundOld)
                    {
                        Extents3d totalExt = new Extents3d();
                        bool hasExt = false;
                        foreach (ObjectId id in allIds)
                        {
                            if (!id.IsErased)
                            {
                                Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                                if (ent != null)
                                {
                                    try
                                    {
                                        if (!hasExt) { totalExt = ent.GeometricExtents; hasExt = true; }
                                        else totalExt.AddExtents(ent.GeometricExtents);
                                    }
                                    catch { }
                                }
                            }
                        }
                        if (hasExt)
                        {
                            insertPt = totalExt.MinPoint;
                            foundOld = true;
                        }
                    }

                    // Xóa toàn bộ thực thể cũ của tủ
                    foreach (ObjectId id in allIds)
                    {
                        if (id.IsValid && !id.IsNull && !id.IsErased)
                        {
                            try
                            {
                                DBObject obj = tr.GetObject(id, OpenMode.ForWrite, false, true);
                                if (obj != null && !(obj is AttributeReference))
                                {
                                    obj.Erase();
                                }
                            }
                            catch { }
                        }
                    }
                }

                // Xóa Group cũ và Legend cũ nếu có
                try
                {
                    DBDictionary groupDict = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForWrite);
                    string cleanName = "TAIAI_PANEL_" + panel.PanelName.Replace("-", "_").Replace(" ", "_");
                    if (groupDict.Contains(cleanName))
                    {
                        Group oldGrp = tr.GetObject(groupDict.GetAt(cleanName), OpenMode.ForWrite) as Group;
                        if (oldGrp != null) oldGrp.Erase();
                    }
                }
                catch { }

                try
                {
                    string legBlockName = "TAIAI_LEGEND_" + panel.PanelName.Replace("-", "_").Replace(" ", "_");
                    BlockTableRecord btrCurr = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);
                    foreach (ObjectId entId in btrCurr)
                    {
                        if (!entId.IsErased)
                        {
                            BlockReference br = tr.GetObject(entId, OpenMode.ForWrite, false, true) as BlockReference;
                            if (br != null)
                            {
                                BlockTableRecord btrTgt = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                                if (btrTgt != null && btrTgt.Name == legBlockName)
                                {
                                    br.Erase();
                                }
                            }
                        }
                    }
                }
                catch { }

                tr.Commit();
            }

            if (!foundOld && panel.HasLastOrigin)
            {
                insertPt = new Point3d(panel.LastOriginX, panel.LastOriginY, 0);
                foundOld = true;
            }

            if (!foundOld)
            {
                PromptPointOptions ppo = new PromptPointOptions("\n[TaiAi] Chọn điểm đặt Sơ đồ nguyên lý tủ điện trên bản vẽ: ");
                PromptPointResult ppr = ed.GetPoint(ppo);
                if (ppr.Status != PromptStatus.OK) return false;
                insertPt = ppr.Value;
            }

            return DrawSingleLineDiagram(doc, panel, insertPt, p);
        }

        #region Block Points & Placement Helpers

        private List<Point3d> GetPointsFromBlockRecord(BlockTableRecord btr, Transaction tr)

        {

            List<Point3d> points = new List<Point3d>();

            foreach (ObjectId id in btr)

            {

                DBObject obj = tr.GetObject(id, OpenMode.ForRead);

                DBPoint pt = obj as DBPoint;

                if (pt != null)

                {

                    points.Add(pt.Position);

                }

                else

                {

                    BlockReference subRef = obj as BlockReference;

                    if (subRef != null)

                    {

                        BlockTableRecord subBtr = tr.GetObject(subRef.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;

                        if (subBtr != null)

                        {

                            List<Point3d> subPts = GetPointsFromBlockRecord(subBtr, tr);

                            foreach (Point3d sp in subPts)

                            {

                                points.Add(sp.TransformBy(subRef.BlockTransform));

                            }

                        }

                    }

                }

            }

            return points;

        }

        private BlockConnectionInfo AnalyzeBlockConnection(Database db, Transaction tr, ObjectId blockId)

        {

            BlockConnectionInfo info = new BlockConnectionInfo();

            if (blockId == ObjectId.Null || blockId.IsErased) return info;

            BlockTableRecord btr = (BlockTableRecord)tr.GetObject(blockId, OpenMode.ForRead);

            List<Point3d> points = GetPointsFromBlockRecord(btr, tr);

            if (points.Count >= 2)

            {

                Point3d p1 = points[0];

                Point3d p2 = points[1];

                double dx = p2.X - p1.X;

                double dy = p2.Y - p1.Y;

                double dist = Math.Sqrt(dx * dx + dy * dy);

                info.HasPoints = true;

                info.Point1 = p1;

                info.Point2 = p2;

                info.Distance = dist;

                info.RotationAngle = Math.PI / 2.0;

            }

            else

            {

                info.HasPoints = false;

                info.Point1 = Point3d.Origin;

                info.Point2 = new Point3d(0, 8.051, 0);

                info.Distance = 8.051;

                info.RotationAngle = Math.PI / 2.0;

            }

            if (btr.HasAttributeDefinitions)

            {

                info.HasAttributes = true;

                foreach (ObjectId id in btr)

                {

                    AttributeDefinition att = tr.GetObject(id, OpenMode.ForRead) as AttributeDefinition;

                    if (att != null)

                    {

                        info.AttributeTags.Add(att.Tag);

                    }

                }

            }

            return info;

        }

        private void InsertBreakerWithConnectionPoints(BlockTableRecord btr, Transaction tr, ObjectId blockId, ObjectId dolBlockId,
            BlockConnectionInfo connInfo, double lineX, double fromY, double toY, double targetCenterY, string spec, bool isMainBreaker,
            StarterType starter = StarterType.Direct, ControlMode control = ControlMode.None,
            string downstreamLayer = LayerSchematic, int downstreamColor = 7, bool drawOutgoingWire = true,
            SldInteractiveItem customItem = null)

        {

            double brkOffX = 0;
            double brkOffY = 0;
            double brkRot = 0;
            double brkScale = 1.0;
            if (customItem != null && !customItem.IsDeleted)
            {
                brkOffX = customItem.OffsetX / 2.8;
                brkOffY = -customItem.OffsetY / 2.8;
                brkRot = customItem.RotationAngle * Math.PI / 180.0;
                brkScale = customItem.Scale;
            }

            double actualCenterX = lineX + brkOffX;
            double actualCenterY = targetCenterY + brkOffY;
            double breakerBottomY;

            if (blockId != ObjectId.Null && !blockId.IsErased)
            {
                double dist = connInfo.Distance > 0 ? connInfo.Distance : 8.051;
                double halfDist = dist / 2.0;
                Point3d worldTop = new Point3d(actualCenterX, actualCenterY + halfDist * brkScale, 0);
                Point3d worldBot = new Point3d(actualCenterX, actualCenterY - halfDist * brkScale, 0);
                breakerBottomY = worldBot.Y;
                Point3d insertPos = worldBot;
                double rotation = connInfo.RotationAngle + brkRot;

                AddOrthogonalWire(btr, tr, new Point3d(lineX, fromY, 0), worldTop, LayerSchematic, 7);

                ObjectId effectiveBlockId = blockId;
                Point3d effectivePos = insertPos;
                double effectiveRot = rotation;
                double effectiveScale = brkScale;

                bool isRcboSpec = !string.IsNullOrEmpty(spec) && (spec.ToUpper().Contains("RCBO") || spec.ToUpper().Contains("RCCB"));
                if (isRcboSpec)
                {
                    try
                    {
                        BlockTable btCur = (BlockTable)tr.GetObject(btr.Database.BlockTableId, OpenMode.ForRead);
                        if (btCur.Has("RCBO"))
                        {
                            ObjectId rcboId = btCur["RCBO"];
                            BlockTableRecord rcboDef = (BlockTableRecord)tr.GetObject(rcboId, OpenMode.ForRead);
                            Extents3d? rExt = null;
                            foreach (ObjectId eid in rcboDef)
                            {
                                Entity ent = tr.GetObject(eid, OpenMode.ForRead) as Entity;
                                if (ent != null)
                                {
                                    try
                                    {
                                        Extents3d eExt = ent.GeometricExtents;
                                        if (!rExt.HasValue) rExt = eExt;
                                        else { Extents3d tmp = rExt.Value; tmp.AddExtents(eExt); rExt = tmp; }
                                    }
                                    catch { }
                                }
                            }
                            effectiveBlockId = rcboId;
                            if (rExt.HasValue)
                            {
                                double rw = Math.Abs(rExt.Value.MaxPoint.X - rExt.Value.MinPoint.X);
                                double rh = Math.Abs(rExt.Value.MaxPoint.Y - rExt.Value.MinPoint.Y);
                                double rMax = Math.Max(rw, rh);
                                effectiveScale = (rMax > 0.01 ? (dist / rMax) : (1.0 / 150.0)) * brkScale;
                                double baseR = (rw > rh * 1.15) ? (-Math.PI / 2.0) : 0.0;
                                effectiveRot = baseR + brkRot;
                                double gcx = (rExt.Value.MinPoint.X + rExt.Value.MaxPoint.X) / 2.0;
                                double gcy = (rExt.Value.MinPoint.Y + rExt.Value.MaxPoint.Y) / 2.0;
                                double rc = Math.Cos(effectiveRot);
                                double rs = Math.Sin(effectiveRot);
                                effectivePos = new Point3d(
                                    actualCenterX - (gcx * rc - gcy * rs) * effectiveScale,
                                    actualCenterY - (gcx * rs + gcy * rc) * effectiveScale,
                                    0.0);
                            }
                        }
                    }
                    catch { }
                }

                BlockReference blkRef = new BlockReference(effectivePos, effectiveBlockId);
                blkRef.Rotation = effectiveRot;
                blkRef.ScaleFactors = new Scale3d(effectiveScale, effectiveScale, effectiveScale);
                blkRef.Layer = LayerSchematic;

                btr.AppendEntity(blkRef);

                tr.AddNewlyCreatedDBObject(blkRef, true);

                _currentCabinetEntities.Add(blkRef.ObjectId);

                bool hasHandledAttribute = false;

                BlockTableRecord btrBlock = (BlockTableRecord)tr.GetObject(blockId, OpenMode.ForRead);

                if (btrBlock.HasAttributeDefinitions)

                {

                    foreach (ObjectId attId in btrBlock)

                    {

                        AttributeDefinition attDef = tr.GetObject(attId, OpenMode.ForRead) as AttributeDefinition;

                        if (attDef != null && !attDef.Constant)

                        {

                            AttributeReference attRef = new AttributeReference();

                            attRef.SetAttributeFromBlock(attDef, blkRef.BlockTransform);

                            attRef.TextString = spec;

                            blkRef.AttributeCollection.AppendAttribute(attRef);

                            tr.AddNewlyCreatedDBObject(attRef, true);

                            hasHandledAttribute = true;

                        }

                    }

                }

                if (!hasHandledAttribute)

                {

                    string[] parts = spec.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

                    string l1 = parts.Length > 0 ? parts[0] : "";

                    string l2 = "";

                    string l3 = "";

                    if (parts.Length == 2)

                    {

                        l2 = parts[1];

                    }

                    else if (parts.Length == 3)

                    {

                        l2 = parts[1];

                        l3 = parts[2];

                    }

                    else if (parts.Length >= 4)

                    {

                        l2 = string.Join(" ", parts.Skip(1).Take(parts.Length - 2));

                        l3 = parts[parts.Length - 1];

                    }

                    double textX = actualCenterX - 4.2 * brkScale;

                    AddText(btr, tr, l1, new Point3d(textX, actualCenterY + 2.5 * brkScale, 0), 1.6 * brkScale, AttachmentPoint.MiddleRight, downstreamLayer, 0, downstreamColor);

                    AddText(btr, tr, l2, new Point3d(textX, actualCenterY, 0), 1.6 * brkScale, AttachmentPoint.MiddleRight, downstreamLayer, 0, downstreamColor);

                    if (!string.IsNullOrEmpty(l3))

                    {

                        AddText(btr, tr, l3, new Point3d(textX, actualCenterY - 2.5 * brkScale, 0), 1.6 * brkScale, AttachmentPoint.MiddleRight, downstreamLayer, 0, downstreamColor);

                    }

                    bool isRccb = !string.IsNullOrEmpty(spec) && (spec.ToUpper().Contains("RCCB") || spec.ToUpper().Contains("RCBO"));

                    if (isRccb)

                    {

                        AddText(btr, tr, "\u0394I 30mA", new Point3d(lineX + 3.0, targetCenterY, 0), 1.2, AttachmentPoint.MiddleLeft, downstreamLayer, 0, 30);

                    }

                }

            }

            else

            {

                // Vẽ ký hiệu Aptomat hình chữ nhật dự phòng

                double rectH = 8.0;

                double rectW = 4.0;

                Point3d pTop = new Point3d(actualCenterX, actualCenterY + (rectH * brkScale) / 2.0, 0);

                Point3d pBot = new Point3d(actualCenterX, actualCenterY - (rectH * brkScale) / 2.0, 0);

                breakerBottomY = pBot.Y;

                AddOrthogonalWire(btr, tr, new Point3d(lineX, fromY, 0), pTop, LayerSchematic, 7);

                AddRectangle(btr, tr, new Point3d(actualCenterX - (rectW * brkScale) / 2.0, actualCenterY + (rectH * brkScale) / 2.0, 0),

                    new Point3d(actualCenterX + (rectW * brkScale) / 2.0, actualCenterY - (rectH * brkScale) / 2.0, 0), LayerSchematic, 7);

                AddLine(btr, tr, new Point3d(actualCenterX - (rectW * brkScale) / 2.0, actualCenterY - (rectH * brkScale) / 2.0, 0),

                    new Point3d(actualCenterX + (rectW * brkScale) / 2.0, actualCenterY + (rectH * brkScale) / 2.0, 0), LayerSchematic, 7);

                string[] parts = spec.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

                string l1 = parts.Length > 0 ? parts[0] : "";

                string l2 = "";

                string l3 = "";

                if (parts.Length == 2)

                {

                    l2 = parts[1];

                }

                else if (parts.Length == 3)

                {

                    l2 = parts[1];

                    l3 = parts[2];

                }

                else if (parts.Length >= 4)

                {

                    l2 = string.Join(" ", parts.Skip(1).Take(parts.Length - 2));

                    l3 = parts[parts.Length - 1];

                }

                double textX = lineX - 4.2;

                AddText(btr, tr, l1, new Point3d(textX, targetCenterY + 2.5, 0), 1.6, AttachmentPoint.MiddleRight, downstreamLayer, 0, downstreamColor);

                AddText(btr, tr, l2, new Point3d(textX, targetCenterY, 0), 1.6, AttachmentPoint.MiddleRight, downstreamLayer, 0, downstreamColor);

                if (!string.IsNullOrEmpty(l3))

                {

                    AddText(btr, tr, l3, new Point3d(textX, targetCenterY - 2.5, 0), 1.6, AttachmentPoint.MiddleRight, downstreamLayer, 0, downstreamColor);

                }

                bool isRccbElse = !string.IsNullOrEmpty(spec) && (spec.ToUpper().Contains("RCCB") || spec.ToUpper().Contains("RCBO"));

                if (isRccbElse)

                {

                    AddText(btr, tr, "\u0394I 30mA", new Point3d(lineX + 3.0, targetCenterY, 0), 1.2, AttachmentPoint.MiddleLeft, downstreamLayer, 0, 30);

                }

            }

            if (!drawOutgoingWire)

            {

                return;

            }

            // XỬ LÝ PHẦN DƯỚI ĐẦU RA CỦA BREAKER (CÓ DOL HOẶC KHÔNG CÓ DOL)

            // XỬ LÝ PHẦN DƯỚI ĐẦU RA CỦA BREAKER (BỘ KHỞI ĐỘNG STARTER & ĐIỀU KHIỂN)

            double starterTopY = breakerBottomY - 2.5;

            double starterBotY = starterTopY - 5.5;

            if (starter == StarterType.DOL)

            {

                AddOrthogonalWire(btr, tr, new Point3d(actualCenterX, breakerBottomY, 0), new Point3d(lineX, starterTopY, 0), downstreamLayer, downstreamColor);

                if (dolBlockId != ObjectId.Null && !dolBlockId.IsErased)

                {

                    BlockReference dolRef = new BlockReference(new Point3d(lineX, starterTopY, 0), dolBlockId);

                    dolRef.Layer = downstreamLayer;

                    dolRef.ColorIndex = downstreamColor;

                    btr.AppendEntity(dolRef);

                    tr.AddNewlyCreatedDBObject(dolRef, true);

                    _currentCabinetEntities.Add(dolRef.ObjectId);

                }

                else

                {

                    AddRectangle(btr, tr, new Point3d(lineX - 2.5, starterTopY, 0), new Point3d(lineX + 2.5, starterBotY, 0), downstreamLayer, downstreamColor);

                    AddText(btr, tr, "DOL", new Point3d(lineX, (starterTopY + starterBotY) / 2.0, 0), 1.6, AttachmentPoint.MiddleCenter, downstreamLayer, 0, downstreamColor);

                }

                if (starterBotY > toY)

                {

                    AddLine(btr, tr, new Point3d(lineX, starterBotY, 0), new Point3d(lineX, toY, 0), downstreamLayer, downstreamColor);

                }

            }

            else if (starter == StarterType.StarDelta)

            {

                // KHỞI ĐỘNG SAO - TAM GIÁC (Y - Δ): CẤP 2 ĐƯỜNG CÁP 2x3C

                AddOrthogonalWire(btr, tr, new Point3d(actualCenterX, breakerBottomY, 0), new Point3d(lineX, starterTopY, 0), downstreamLayer, downstreamColor);

                AddRectangle(btr, tr, new Point3d(lineX - 4.0, starterTopY, 0), new Point3d(lineX + 4.0, starterBotY, 0), downstreamLayer, downstreamColor);

                AddText(btr, tr, "Y - Δ", new Point3d(lineX, (starterTopY + starterBotY) / 2.0 + 0.8, 0), 1.8, AttachmentPoint.MiddleCenter, downstreamLayer, 0, downstreamColor);

                AddText(btr, tr, "STARTER", new Point3d(lineX, (starterTopY + starterBotY) / 2.0 - 1.2, 0), 1.2, AttachmentPoint.MiddleCenter, downstreamLayer, 0, downstreamColor);

                // 2 ĐƯỜNG CÁP SONG SONG RA ĐỘNG CƠ (2x3C)

                double cOffset = 1.4;

                if (starterBotY > toY)

                {

                    AddLine(btr, tr, new Point3d(lineX - cOffset, starterBotY, 0), new Point3d(lineX - cOffset, toY, 0), downstreamLayer, downstreamColor);

                    AddLine(btr, tr, new Point3d(lineX + cOffset, starterBotY, 0), new Point3d(lineX + cOffset, toY, 0), downstreamLayer, downstreamColor);

                }

            }

            else if (starter == StarterType.VFD)

            {

                // BIẾN TẦN VFD

                AddOrthogonalWire(btr, tr, new Point3d(actualCenterX, breakerBottomY, 0), new Point3d(lineX, starterTopY, 0), downstreamLayer, downstreamColor);

                AddRectangle(btr, tr, new Point3d(lineX - 3.5, starterTopY, 0), new Point3d(lineX + 3.5, starterBotY, 0), downstreamLayer, downstreamColor);

                AddLine(btr, tr, new Point3d(lineX - 3.5, starterBotY, 0), new Point3d(lineX + 3.5, starterTopY, 0), downstreamLayer, downstreamColor);

                AddText(btr, tr, "VFD", new Point3d(lineX, (starterTopY + starterBotY) / 2.0, 0), 1.6, AttachmentPoint.MiddleCenter, downstreamLayer, 0, downstreamColor);

                if (starterBotY > toY)

                {

                    AddLine(btr, tr, new Point3d(lineX, starterBotY, 0), new Point3d(lineX, toY, 0), downstreamLayer, downstreamColor);

                }

            }

            else if (starter == StarterType.SoftStarter)

            {

                // KHỞI ĐỘNG MỀM SOFT STARTER

                AddOrthogonalWire(btr, tr, new Point3d(actualCenterX, breakerBottomY, 0), new Point3d(lineX, starterTopY, 0), downstreamLayer, downstreamColor);

                AddRectangle(btr, tr, new Point3d(lineX - 3.5, starterTopY, 0), new Point3d(lineX + 3.5, starterBotY, 0), downstreamLayer, downstreamColor);

                AddText(btr, tr, "SS", new Point3d(lineX, (starterTopY + starterBotY) / 2.0, 0), 1.6, AttachmentPoint.MiddleCenter, downstreamLayer, 0, downstreamColor);

                if (starterBotY > toY)

                {

                    AddLine(btr, tr, new Point3d(lineX, starterBotY, 0), new Point3d(lineX, toY, 0), downstreamLayer, downstreamColor);

                }

            }

            else

            {

                AddOrthogonalWire(btr, tr, new Point3d(actualCenterX, breakerBottomY, 0), new Point3d(lineX, toY, 0), downstreamLayer, downstreamColor);

            }

            // KÝ HIỆU CHẾ ĐỘ ĐIỀU KHIỂN (H-O-A / Phao FS / Áp suất PS)

            if (control != ControlMode.None)

            {

                double ctrlY = toY + 12.0;

                double ctrlX = lineX + 3.2;

                if (control == ControlMode.AutoManual)

                {

                    AddCircle(btr, tr, new Point3d(ctrlX, ctrlY, 0), 1.8, LayerControl, 3);

                    AddText(btr, tr, "A-O-M", new Point3d(ctrlX, ctrlY, 0), 1.0, AttachmentPoint.MiddleCenter, LayerControl, 0, 3);

                    AddLine(btr, tr, new Point3d(lineX, ctrlY, 0), new Point3d(ctrlX - 1.8, ctrlY, 0), LayerControl, 3);

                }

                else if (control == ControlMode.FloatSwitch)

                {

                    AddRectangle(btr, tr, new Point3d(ctrlX - 1.8, ctrlY + 1.8, 0), new Point3d(ctrlX + 1.8, ctrlY - 1.8, 0), LayerControl, 3);

                    AddText(btr, tr, "FS", new Point3d(ctrlX, ctrlY, 0), 1.3, AttachmentPoint.MiddleCenter, LayerControl, 0, 3);

                    AddLine(btr, tr, new Point3d(lineX, ctrlY, 0), new Point3d(ctrlX - 1.8, ctrlY, 0), LayerControl, 3);

                }

                else if (control == ControlMode.PressureSwitch)

                {

                    AddRectangle(btr, tr, new Point3d(ctrlX - 1.8, ctrlY + 1.8, 0), new Point3d(ctrlX + 1.8, ctrlY - 1.8, 0), LayerControl, 3);

                    AddText(btr, tr, "PS", new Point3d(ctrlX, ctrlY, 0), 1.3, AttachmentPoint.MiddleCenter, LayerControl, 0, 3);

                    AddLine(btr, tr, new Point3d(lineX, ctrlY, 0), new Point3d(ctrlX - 1.8, ctrlY, 0), LayerControl, 3);

                }

            }

        }

        #endregion

        #region Block Loader Helpers

        private void PreloadAllBlocks(Database db)

        {

            PreloadBlock(db, "MCCB", "MCCB.dwg", new string[] { "mccb.dwg" });

            PreloadBlock(db, "C\u1EA6U CH\u00CC", "c\u1EA7u ch\u00EC.dwg", new string[] { "cau_chi.dwg", "cầu chì.dwg" });

            PreloadBlock(db, "CAU_CHI", "c\u1EA7u ch\u00EC.dwg", new string[] { "cau_chi.dwg", "cầu chì.dwg" });

            PreloadBlock(db, "\u0111\u00E8n b\u00E1o", "\u0111\u00E8n b\u00E1o pha.dwg", new string[] { "den_bao_pha.dwg", "đèn báo.dwg", "đèn báo pha.dwg" });

            PreloadBlock(db, "DEN_BAO", "\u0111\u00E8n b\u00E1o pha.dwg", new string[] { "den_bao_pha.dwg" });

            PreloadBlock(db, "RELAY BAO VE", "RELAY.dwg", new string[] { "relay.dwg" });

            PreloadBlock(db, "RELAY", "RELAY.dwg", new string[] { "relay.dwg" });

            PreloadBlock(db, "MCT", "MCT.dwg", new string[] { "mct.dwg" });

            PreloadBlock(db, "DOL", "DOL.dwg", new string[] { "dol.dwg" });
            PreloadBlock(db, "RCBO", "RCBO.dwg", new string[] { "rcbo.dwg" });

        }

        private ObjectId GetOrLoadDolBlock(Database targetDb)

        {

            return GetOrLoadBlock(targetDb, "DOL", new string[] { "dol", "*U3" }, "DOL.dwg", new string[] { "dol.dwg" });

        }

        private void PreloadBlock(Database targetDb, string blockName, string primaryDwg, string[] alternateDwgs)

        {

            try

            {

                using (Transaction tr = targetDb.TransactionManager.StartTransaction())

                {

                    BlockTable bt = (BlockTable)tr.GetObject(targetDb.BlockTableId, OpenMode.ForRead);

                    if (bt.Has(blockName)) return;

                    tr.Commit();

                }

                string dwgPath = FindBlockPath(primaryDwg, alternateDwgs);

                if (string.IsNullOrEmpty(dwgPath) || !File.Exists(dwgPath)) return;

                using (Database sourceDb = new Database(false, true))
                {
                    sourceDb.ReadDwgFile(dwgPath, FileOpenMode.OpenForReadAndAllShare, true, "");

                    ObjectId existingSrcBlockId = ObjectId.Null;
                    using (Transaction trSrc = sourceDb.TransactionManager.StartTransaction())
                    {
                        BlockTable btSrc = (BlockTable)trSrc.GetObject(sourceDb.BlockTableId, OpenMode.ForRead);
                        if (btSrc.Has(blockName))
                        {
                            existingSrcBlockId = btSrc[blockName];
                        }
                        trSrc.Commit();
                    }

                    if (existingSrcBlockId != ObjectId.Null)
                    {
                        ObjectIdCollection ids = new ObjectIdCollection();
                        ids.Add(existingSrcBlockId);
                        IdMapping mapping = new IdMapping();
                        sourceDb.WblockCloneObjects(ids, targetDb.BlockTableId, mapping, DuplicateRecordCloning.Ignore, false);
                    }
                    else
                    {
                        targetDb.Insert(blockName, sourceDb, true);
                    }
                }

            }

            catch { }

        }

        private string FindBlockPath(string primaryName, string[] alternateNames)

        {

            List<string> candidateNames = new List<string>();

            if (!string.IsNullOrEmpty(primaryName)) candidateNames.Add(primaryName.ToLowerInvariant());

            if (alternateNames != null)

            {

                foreach (string an in alternateNames)

                {

                    if (!string.IsNullOrEmpty(an)) candidateNames.Add(an.ToLowerInvariant());

                }

            }

            List<string> searchRoots = new List<string>();

            try

            {

                string asmPath = "";
                try { asmPath = Assembly.GetExecutingAssembly().Location; } catch { }
                string asmDir = !string.IsNullOrEmpty(asmPath) ? Path.GetDirectoryName(asmPath) : "";

                if (!string.IsNullOrEmpty(asmDir))

                {

                    searchRoots.Add(asmDir);

                    DirectoryInfo p1 = Directory.GetParent(asmDir);

                    if (p1 != null)

                    {

                        searchRoots.Add(p1.FullName);

                        DirectoryInfo p2 = Directory.GetParent(p1.FullName);

                        if (p2 != null) searchRoots.Add(p2.FullName);

                    }

                }

            }

            catch { }

            try

            {

                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

                searchRoots.Add(Path.Combine(appData, "Autodesk", "ApplicationPlugins", "TaiAiAddin.bundle"));

            }

            catch { }

            searchRoots.Add(@"d:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS");

            try

            {

                searchRoots.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));

            }

            catch { }

            foreach (string root in searchRoots)

            {

                if (Directory.Exists(root))

                {

                    try

                    {

                        string[] files = Directory.GetFiles(root, "*.dwg", SearchOption.AllDirectories);

                        foreach (string file in files)

                        {

                            string fName = Path.GetFileName(file).ToLowerInvariant();

                            foreach (string target in candidateNames)

                            {

                                if (fName == target || fName == target + ".dwg")

                                {

                                    return file;

                                }

                            }

                        }

                    }

                    catch { }

                }

            }

            return null;

        }

        private ObjectId GetOrLoadBlock(Database targetDb, string preferredName, string[] alternateNames, string primaryDwg, string[] alternateDwgs)

        {

            List<string> names = new List<string>();

            if (!string.IsNullOrEmpty(preferredName)) names.Add(preferredName);

            if (alternateNames != null) names.AddRange(alternateNames);

            // 1. Kiểm tra nếu Block đã có sẵn trong bản vẽ

            using (Transaction tr = targetDb.TransactionManager.StartTransaction())

            {

                BlockTable bt = (BlockTable)tr.GetObject(targetDb.BlockTableId, OpenMode.ForRead);

                foreach (string n in names)

                {

                    if (bt.Has(n)) return bt[n];

                }

            }

            // 2. Chưa có trong BlockTable: Thử nạp on-demand từ file DWG

            try

            {

                string dwgPath = FindBlockPath(primaryDwg, alternateDwgs);

                if (!string.IsNullOrEmpty(dwgPath) && File.Exists(dwgPath))

                {

                    string blockToInsert = !string.IsNullOrEmpty(preferredName) ? preferredName : Path.GetFileNameWithoutExtension(dwgPath);

                    using (Database sourceDb = new Database(false, true))

                    {

                        sourceDb.ReadDwgFile(dwgPath, FileOpenMode.OpenForReadAndAllShare, true, "");

                        targetDb.Insert(blockToInsert, sourceDb, true);

                    }

                    using (Transaction tr = targetDb.TransactionManager.StartTransaction())

                    {

                        BlockTable bt = (BlockTable)tr.GetObject(targetDb.BlockTableId, OpenMode.ForRead);

                        if (bt.Has(blockToInsert)) return bt[blockToInsert];

                        foreach (string n in names)

                        {

                            if (bt.Has(n)) return bt[n];

                        }

                    }

                }

            }

            catch { }

            return ObjectId.Null;

        }

        private ObjectId GetOrLoadMccbBlock(Database targetDb)

        {

            return GetOrLoadBlock(targetDb, "MCCB", new string[] { "mccb" }, "MCCB.dwg", null);

        }

        private ObjectId GetOrLoadFuseBlock(Database targetDb, Transaction tr, out Point3d p1, out Point3d p2)

        {

            p1 = Point3d.Origin;

            p2 = new Point3d(101.9237, 0, 0);

            ObjectId blkId = GetOrLoadBlock(targetDb, "C\u1EA6U CH\u00CC", new string[] { "CẦU CHÌ", "CAU_CHI", "cau_chi", "cầu chì" }, "c\u1EA7u ch\u00EC.dwg", new string[] { "cau_chi.dwg" });

            if (blkId == ObjectId.Null || blkId.IsErased) return ObjectId.Null;

            BlockTableRecord btr = (BlockTableRecord)tr.GetObject(blkId, OpenMode.ForRead);

            List<Point3d> pts = GetPointsFromBlockRecord(btr, tr);

            if (pts.Count >= 2)

            {

                pts.Sort(delegate(Point3d a, Point3d b) { return a.X.CompareTo(b.X); });

                p1 = pts[0];

                p2 = pts[pts.Count - 1];

            }

            return blkId;

        }

        private ObjectId GetOrLoadLampsBlock(Database targetDb, Transaction tr, out Point3d pIn)

        {

            pIn = Point3d.Origin;

            ObjectId blkId = GetOrLoadBlock(targetDb, "\u0111\u00E8n b\u00E1o", new string[] { "đèn báo", "den_bao_pha", "DEN_BAO_PHA", "đèn báo pha", "den_bao", "DEN_BAO" }, "\u0111\u00E8n b\u00E1o pha.dwg", new string[] { "den_bao_pha.dwg", "đèn báo.dwg" });

            if (blkId == ObjectId.Null || blkId.IsErased) return ObjectId.Null;

            BlockTableRecord btr = (BlockTableRecord)tr.GetObject(blkId, OpenMode.ForRead);

            List<Point3d> pts = GetPointsFromBlockRecord(btr, tr);

            if (pts.Count > 0)

            {

                pts.Sort(delegate(Point3d a, Point3d b) { return a.X.CompareTo(b.X); });

                pIn = pts[0];

            }

            return blkId;

        }

        private ObjectId GetOrLoadRelayBlock(Database targetDb, Transaction tr, out Point3d pConn)

        {

            pConn = Point3d.Origin;

            ObjectId blkId = GetOrLoadBlock(targetDb, "RELAY BAO VE", new string[] { "RELAY", "relay", "relay bao ve" }, "RELAY.dwg", new string[] { "relay.dwg" });

            if (blkId == ObjectId.Null || blkId.IsErased) return ObjectId.Null;

            BlockTableRecord btr = (BlockTableRecord)tr.GetObject(blkId, OpenMode.ForRead);

            List<Point3d> pts = GetPointsFromBlockRecord(btr, tr);

            if (pts.Count > 0)

            {

                pts.Sort(delegate(Point3d a, Point3d b) { return a.X.CompareTo(b.X); });

                pConn = pts[0];

            }

            return blkId;

        }

        private ObjectId GetOrLoadMctBlock(Database targetDb, Transaction tr, out Point3d pDrop, out Point3d pTop, out Point3d pBot)

        {

            pDrop = Point3d.Origin;

            pTop = new Point3d(0, 0, 0);

            pBot = new Point3d(0, -25.7973, 0);

            ObjectId blkId = GetOrLoadBlock(targetDb, "MCT", new string[] { "mct" }, "MCT.dwg", new string[] { "mct.dwg" });

            if (blkId == ObjectId.Null || blkId.IsErased) return ObjectId.Null;

            BlockTableRecord btr = (BlockTableRecord)tr.GetObject(blkId, OpenMode.ForRead);

            List<Point3d> pts = GetPointsFromBlockRecord(btr, tr);

            if (pts.Count >= 2)

            {

                List<Point3d> feederPts = new List<Point3d>();

                foreach (Point3d pt in pts)

                {

                    if (Math.Abs(pt.X) < 10.0)

                    {

                        feederPts.Add(pt);

                    }

                }

                if (feederPts.Count >= 2)

                {

                    feederPts.Sort(delegate(Point3d a, Point3d b) { return b.Y.CompareTo(a.Y); });

                    pTop = feederPts[0];

                    pBot = feederPts[feederPts.Count - 1];

                }

            }

            return blkId;

        }

        #endregion

        #region Table Grid & Data Drawing Helpers

        private void DrawVerticalTableGrid(BlockTableRecord btr, Transaction tr,

            double x0, double y0, double hdrMainW, double hdrSubW, double colW, int totalCols,

            double hName, double hCircuit, double hPower, int loadCount)

        {

            double totalHdrW = hdrMainW + hdrSubW;

            double totalLoadW = totalCols * colW;

            double totalW = totalHdrW + totalLoadW;

            double totalH = hName + hCircuit + hPower;

            double yName = y0;

            double yCircuit = yName + hName;

            double yPower = yCircuit + hCircuit;

            double yTop = yPower + hPower;

            AddRectangle(btr, tr, new Point3d(x0, yTop, 0), new Point3d(x0 + totalW, y0, 0), LayerBorder, 7);

            AddLine(btr, tr, new Point3d(x0, yCircuit, 0), new Point3d(x0 + totalW, yCircuit, 0), LayerBorder, 7);

            AddLine(btr, tr, new Point3d(x0, yPower, 0), new Point3d(x0 + totalW, yPower, 0), LayerBorder, 7);

            AddLine(btr, tr, new Point3d(x0 + hdrMainW, yTop, 0), new Point3d(x0 + hdrMainW, y0, 0), LayerBorder, 7);

            AddLine(btr, tr, new Point3d(x0 + totalHdrW, yTop, 0), new Point3d(x0 + totalHdrW, y0, 0), LayerBorder, 7);

            double subH = hPower / 3.0;

            AddLine(btr, tr, new Point3d(x0 + hdrMainW, yPower + 2 * subH, 0), new Point3d(x0 + totalHdrW, yPower + 2 * subH, 0), LayerBorder, 7);

            AddLine(btr, tr, new Point3d(x0 + hdrMainW, yPower + subH, 0), new Point3d(x0 + totalHdrW, yPower + subH, 0), LayerBorder, 7);

            for (int c = 1; c <= totalCols; c++)

            {

                double cx = x0 + totalHdrW + c * colW;

                AddLine(btr, tr, new Point3d(cx, yTop, 0), new Point3d(cx, y0, 0), LayerBorder, 7);

            }

        }

        private void PopulateTableData(BlockTableRecord btr, Transaction tr, ElectricalPanel panel,

            double x0, double y0, double hdrMainW, double hdrSubW, double colW,

            double hName, double hCircuit, double hPower, double textSize,

            bool includeSpare, bool includeSpd, bool hasCapacitor = false,

            int spareCount3P = 1, int spareCount1P = 0)

        {

            double totalHdrW = hdrMainW + hdrSubW;

            double yName = y0;

            double yCircuit = yName + hName;

            double yPower = yCircuit + hCircuit;

            double yTop = yPower + hPower;

            double midMainX = x0 + hdrMainW / 2.0;

            AddText(btr, tr, "C\u00D4NG SU\u1EA4T\nLOAD (KW)", new Point3d(midMainX, yPower + hPower / 2.0, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0);

            AddText(btr, tr, "S\u1ED0 M\u1EA0CH / CCT", new Point3d(midMainX, yCircuit + hCircuit / 2.0, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0);

            AddText(btr, tr, "PH\u1EE4 T\u1EA2I / LOAD", new Point3d(midMainX, yName + hName / 2.0, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0);

            double subMidX = x0 + hdrMainW + hdrSubW / 2.0;

            double subH = hPower / 3.0;

            AddText(btr, tr, "R", new Point3d(subMidX, yPower + 2.5 * subH, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0);

            AddText(btr, tr, "Y", new Point3d(subMidX, yPower + 1.5 * subH, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0);

            AddText(btr, tr, "B", new Point3d(subMidX, yPower + 0.5 * subH, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0);

            int count = panel.Loads.Count;

            for (int i = 0; i < count; i++)

            {

                ElectricalLoad load = panel.Loads[i];

                double colCenterX = x0 + totalHdrW + (i + 0.5) * colW;

                bool is3P = load.Phase == PhaseType.ThreePhase;

                string loadLayer = is3P ? LayerLoad3P : LayerLoad1P;

                int loadColor = is3P ? 1 : 3;

                bool isSpareLoad = load.IsSpare || (!string.IsNullOrEmpty(load.LoadName) && (load.LoadName.ToUpper().Contains("SPARE") || load.LoadName.ToUpper().Contains("DỰ PHÒNG")));

                string pr = isSpareLoad ? "-" : load.DisplayPowerR;

                string py = isSpareLoad ? "-" : load.DisplayPowerY;

                string pb = isSpareLoad ? "-" : load.DisplayPowerB;

                string cct = isSpareLoad && (string.IsNullOrEmpty(load.CircuitNumber) || load.CircuitNumber.StartsWith("C")) ? "SPARE" : load.CircuitNumber;

                AddText(btr, tr, pr, new Point3d(colCenterX, yPower + 2.5 * subH, 0), textSize, AttachmentPoint.MiddleCenter, loadLayer, 0, loadColor);

                AddText(btr, tr, py, new Point3d(colCenterX, yPower + 1.5 * subH, 0), textSize, AttachmentPoint.MiddleCenter, loadLayer, 0, loadColor);

                AddText(btr, tr, pb, new Point3d(colCenterX, yPower + 0.5 * subH, 0), textSize, AttachmentPoint.MiddleCenter, loadLayer, 0, loadColor);

                AddText(btr, tr, cct, new Point3d(colCenterX, yCircuit + hCircuit / 2.0, 0), textSize, AttachmentPoint.MiddleCenter, loadLayer, 0, loadColor);

                string loadNameText = load.LoadName;

                if (loadNameText.Length > 20 && !loadNameText.Contains("\n"))

                {

                    int mid = loadNameText.Length / 2;

                    int splitIdx = loadNameText.IndexOfAny(new char[] { ' ', '-' }, mid - 5);

                    if (splitIdx > 0 && splitIdx < loadNameText.Length - 3)

                    {

                        loadNameText = loadNameText.Substring(0, splitIdx + 1) + "\n" + loadNameText.Substring(splitIdx + 1);

                    }

                }

                AddText(btr, tr, loadNameText, new Point3d(colCenterX, yName + hName / 2.0, 0), textSize, AttachmentPoint.MiddleCenter, loadLayer, Math.PI / 2.0, loadColor);

            }

            int extraCol = count;

            if (includeSpare)

            {

                int n3P = spareCount3P;

                int n1P = spareCount1P;

                if (n3P + n1P == 0) n3P = 1;

                for (int s = 0; s < n3P; s++)

                {

                    double colCenterX = x0 + totalHdrW + (extraCol + 0.5) * colW;

                    AddText(btr, tr, "-", new Point3d(colCenterX, yPower + 2.5 * subH, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0, 7);

                    AddText(btr, tr, "-", new Point3d(colCenterX, yPower + 1.5 * subH, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0, 7);

                    AddText(btr, tr, "-", new Point3d(colCenterX, yPower + 0.5 * subH, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0, 7);

                    AddText(btr, tr, "L\u1ED8 D\u1EF0 PH\u00D2NG 3P\nSPARE", new Point3d(colCenterX, yName + hName / 2.0, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, Math.PI / 2.0, 7);

                    AddText(btr, tr, "SPARE", new Point3d(colCenterX, yCircuit + hCircuit / 2.0, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0, 7);

                    extraCol++;

                }

                for (int s = 0; s < n1P; s++)

                {

                    double colCenterX = x0 + totalHdrW + (extraCol + 0.5) * colW;

                    AddText(btr, tr, "-", new Point3d(colCenterX, yPower + 2.5 * subH, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0, 7);

                    AddText(btr, tr, "-", new Point3d(colCenterX, yPower + 1.5 * subH, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0, 7);

                    AddText(btr, tr, "-", new Point3d(colCenterX, yPower + 0.5 * subH, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0, 7);

                    AddText(btr, tr, "L\u1ED8 D\u1EF0 PH\u00D2NG 1P\nSPARE", new Point3d(colCenterX, yName + hName / 2.0, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, Math.PI / 2.0, 7);

                    AddText(btr, tr, "SPARE", new Point3d(colCenterX, yCircuit + hCircuit / 2.0, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0, 7);

                    extraCol++;

                }

            }

            if (includeSpd)

            {

                double colCenterX = x0 + totalHdrW + (extraCol + 0.5) * colW;

                AddText(btr, tr, "CH\u1ED0NG S\u00C9T\nSPD", new Point3d(colCenterX, yName + hName / 2.0, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, Math.PI / 2.0, 7);

                AddText(btr, tr, "SPD", new Point3d(colCenterX, yCircuit + hCircuit / 2.0, 0), textSize, AttachmentPoint.MiddleCenter, LayerText, 0, 7);

                extraCol++;

            }

            if (hasCapacitor)

            {

                double colCenterX = x0 + totalHdrW + (extraCol + 0.5) * colW;

                AddText(btr, tr, string.Format("T\u1EE4 B\u00D9\n{0} kVAR", panel.CapacitorBankKvar), new Point3d(colCenterX, yName + hName / 2.0, 0), textSize, AttachmentPoint.MiddleCenter, LayerMetering, Math.PI / 2.0, 4);

                AddText(btr, tr, "CAP", new Point3d(colCenterX, yCircuit + hCircuit / 2.0, 0), textSize, AttachmentPoint.MiddleCenter, LayerMetering, 0, 4);

            }

        }

        #endregion

        private void DrawMctRings(BlockTableRecord btr, Transaction tr, Point3d center)

        {

            double r = 1.6;

            AddCircle(btr, tr, new Point3d(center.X, center.Y + 2.2, 0), r, LayerMetering, 4);

            AddCircle(btr, tr, new Point3d(center.X, center.Y, 0), r, LayerMetering, 4);

            AddCircle(btr, tr, new Point3d(center.X, center.Y - 2.2, 0), r, LayerMetering, 4);

        }

        private void DrawIncomingArrow(BlockTableRecord btr, Transaction tr, Point3d pt)

        {

            Polyline arrow = new Polyline(3);

            arrow.AddVertexAt(0, new Point2d(pt.X - 2.5, pt.Y + 4.0), 0, 0, 0);

            arrow.AddVertexAt(1, new Point2d(pt.X + 2.5, pt.Y + 4.0), 0, 0, 0);

            arrow.AddVertexAt(2, new Point2d(pt.X, pt.Y), 0, 0, 0);

            arrow.Closed = true;

            arrow.Layer = LayerSchematic;

            btr.AppendEntity(arrow);

            tr.AddNewlyCreatedDBObject(arrow, true);

            _currentCabinetEntities.Add(arrow.ObjectId);

        }

        private void DrawSideEarthing(BlockTableRecord btr, Transaction tr, Point3d pos)

        {

            AddRectangle(btr, tr, new Point3d(pos.X - 18.0, pos.Y + 4.0, 0), new Point3d(pos.X - 10.0, pos.Y - 4.0, 0), LayerSchematic, 7);

            AddText(btr, tr, "E", new Point3d(pos.X - 14.0, pos.Y, 0), 2.2, AttachmentPoint.MiddleCenter, LayerText, 0);

            AddLine(btr, tr, new Point3d(pos.X - 10.0, pos.Y, 0), new Point3d(pos.X + 12.0, pos.Y, 0), LayerSchematic, 7);

            AddCircle(btr, tr, new Point3d(pos.X, pos.Y, 0), 0.7, LayerSchematic);

            double gx = pos.X + 12.0;

            AddLine(btr, tr, new Point3d(gx, pos.Y, 0), new Point3d(gx, pos.Y - 8.0, 0), LayerSchematic, 7);

            double gy = pos.Y - 8.0;

            AddLine(btr, tr, new Point3d(gx - 4.0, gy, 0), new Point3d(gx + 4.0, gy, 0), LayerSchematic, 7);

            AddLine(btr, tr, new Point3d(gx - 2.5, gy - 2.0, 0), new Point3d(gx + 2.5, gy - 2.0, 0), LayerSchematic, 7);

            AddLine(btr, tr, new Point3d(gx - 1.0, gy - 4.0, 0), new Point3d(gx + 1.0, gy - 4.0, 0), LayerSchematic, 7);

            AddText(btr, tr, "R < 4 OHM", new Point3d(gx + 2.0, gy - 6.0, 0), 2.2, AttachmentPoint.TopLeft, LayerText, 0);

        }

        private Entity AddLine(BlockTableRecord btr, Transaction tr, Point3d p1, Point3d p2, string layer, int colorIndex = 0, bool addToCabinetEntities = true)
        {
            Line line = new Line(p1, p2);
            line.Layer = layer;
            if (colorIndex > 0) line.ColorIndex = colorIndex;
            btr.AppendEntity(line);
            tr.AddNewlyCreatedDBObject(line, true);
            if (addToCabinetEntities) _currentCabinetEntities.Add(line.ObjectId);
            return line;
        }

        private void AddOrthogonalWire(BlockTableRecord btr, Transaction tr, Point3d p1, Point3d p2, string layer, int colorIndex = 0, bool addToCabinetEntities = true)
        {
            if (Math.Abs(p1.X - p2.X) < 0.2)
            {
                AddLine(btr, tr, p1, p2, layer, colorIndex, addToCabinetEntities);
            }
            else if (Math.Abs(p1.Y - p2.Y) < 0.2)
            {
                AddLine(btr, tr, p1, p2, layer, colorIndex, addToCabinetEntities);
            }
            else
            {
                double midY = (p1.Y + p2.Y) / 2.0;
                Point3d pm1 = new Point3d(p1.X, midY, 0);
                Point3d pm2 = new Point3d(p2.X, midY, 0);
                AddLine(btr, tr, p1, pm1, layer, colorIndex, addToCabinetEntities);
                AddLine(btr, tr, pm1, pm2, layer, colorIndex, addToCabinetEntities);
                AddLine(btr, tr, pm2, p2, layer, colorIndex, addToCabinetEntities);
            }
        }

        private Entity AddRectangle(BlockTableRecord btr, Transaction tr, Point3d p1, Point3d p2, string layer, int colorIndex = 0, bool addToCabinetEntities = true)

        {

            Polyline pline = new Polyline(4);

            pline.AddVertexAt(0, new Point2d(p1.X, p1.Y), 0, 0, 0);

            pline.AddVertexAt(1, new Point2d(p2.X, p1.Y), 0, 0, 0);

            pline.AddVertexAt(2, new Point2d(p2.X, p2.Y), 0, 0, 0);

            pline.AddVertexAt(3, new Point2d(p1.X, p2.Y), 0, 0, 0);

            pline.Closed = true;

            pline.Layer = layer;

            if (colorIndex > 0) pline.ColorIndex = colorIndex;

            btr.AppendEntity(pline);

            tr.AddNewlyCreatedDBObject(pline, true);

            if (addToCabinetEntities) _currentCabinetEntities.Add(pline.ObjectId);

            return pline;

        }

        private Entity AddCircle(BlockTableRecord btr, Transaction tr, Point3d center, double radius, string layer, int colorIndex = 0, bool addToCabinetEntities = true)

        {

            Circle circle = new Circle(center, Vector3d.ZAxis, radius);

            circle.Layer = layer;

            if (colorIndex > 0) circle.ColorIndex = colorIndex;

            btr.AppendEntity(circle);

            tr.AddNewlyCreatedDBObject(circle, true);

            if (addToCabinetEntities) _currentCabinetEntities.Add(circle.ObjectId);

            return circle;

        }

        private Entity AddText(BlockTableRecord btr, Transaction tr, string text, Point3d pos, double height, AttachmentPoint align, string layer, double rotation = 0, int colorIndex = 0, bool addToCabinetEntities = true)

        {

            MText mtext = new MText();

            mtext.Contents = text;

            mtext.TextHeight = height;

            mtext.Attachment = align;

            mtext.Location = pos;

            mtext.Rotation = rotation;

            mtext.Layer = layer;

            if (colorIndex > 0)

            {

                mtext.ColorIndex = colorIndex;

            }

            btr.AppendEntity(mtext);

            tr.AddNewlyCreatedDBObject(mtext, true);

            if (addToCabinetEntities) _currentCabinetEntities.Add(mtext.ObjectId);

            return mtext;

        }

        private void EnsureLayer(Database db, Transaction tr, string layerName, short colorIndex)

        {

            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);

            if (!lt.Has(layerName))

            {

                lt.UpgradeOpen();

                LayerTableRecord ltr = new LayerTableRecord();

                ltr.Name = layerName;

                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, colorIndex);

                lt.Add(ltr);

                tr.AddNewlyCreatedDBObject(ltr, true);

            }

        }

        /// <summary>

        /// Tìm tên tủ điện từ một Entity bất kỳ được chọn hoặc double-click

        /// </summary>

        public static string GetPanelNameFromEntity(Entity ent, Transaction tr, Database db)

        {

            if (ent == null) return null;

            // 1. Kiểm tra XData TAIAI_PANEL trực tiếp trên đối tượng

            ResultBuffer rb = ent.GetXDataForApplication(PanelStorageService.RegAppName);

            if (rb != null)

            {

                TypedValue[] tvs = rb.AsArray();

                foreach (TypedValue tv in tvs)

                {

                    if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && !tv.Value.ToString().StartsWith("LOAD:"))

                    {

                        return tv.Value.ToString();

                    }

                }

            }

            // 2. Kiểm tra nếu đối tượng thuộc Group TAIAI_PANEL_*

            ObjectIdCollection groupIds = ent.GetPersistentReactorIds();

            if (groupIds != null)

            {

                foreach (ObjectId gid in groupIds)

                {

                    if (gid.IsValid && !gid.IsNull && !gid.IsErased)

                    {

                        Group grp = tr.GetObject(gid, OpenMode.ForRead) as Group;

                        if (grp != null && !string.IsNullOrEmpty(grp.Name) && grp.Name.StartsWith("TAIAI_PANEL_"))

                        {

                            string pName = grp.Name.Substring("TAIAI_PANEL_".Length).Replace("_", "-");

                            return pName;

                        }

                    }

                }

            }            // 3. Kiểm tra nếu đối tượng là Text/MText chứa tên tủ điện
            DBText dt = ent as DBText;
            if (dt != null && !string.IsNullOrEmpty(dt.TextString))
            {
                string match = ExtractPanelNameFromText(dt.TextString);
                if (!string.IsNullOrEmpty(match)) return match;
            }
            MText mt = ent as MText;
            if (mt != null && !string.IsNullOrEmpty(mt.Contents))
            {
                string match = ExtractPanelNameFromText(mt.Contents);
                if (!string.IsNullOrEmpty(match)) return match;
            }

            // 4. Nếu click vào thực thể trong phạm vi sơ đồ, quét bán kính tìm Text tên tủ gần nhất
            try
            {
                Extents3d ext = ent.GeometricExtents;
                Point3d clickCenter = new Point3d((ext.MinPoint.X + ext.MaxPoint.X) / 2.0, (ext.MinPoint.Y + ext.MaxPoint.Y) / 2.0, 0);
                string nearbyPanel = FindNearbyPanelName(clickCenter, tr, db);
                if (!string.IsNullOrEmpty(nearbyPanel)) return nearbyPanel;
            }
            catch { }

            // 5. Fallback tên bản vẽ hiện hành nếu bản vẽ mang tên tủ điện (VD: DB-XLDC.dwg)
            try
            {
                if (db != null && !string.IsNullOrEmpty(db.Filename))
                {
                    string fn = System.IO.Path.GetFileNameWithoutExtension(db.Filename);
                    if (fn.StartsWith("DB", StringComparison.OrdinalIgnoreCase) || fn.StartsWith("MDB", StringComparison.OrdinalIgnoreCase) || fn.StartsWith("MSB", StringComparison.OrdinalIgnoreCase))
                    {
                        return fn.ToUpperInvariant();
                    }
                }
            }
            catch { }

            return null;
        }

        private static string ExtractPanelNameFromText(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string t = CleanMTextContent(text).Trim();
            var mSld = System.Text.RegularExpressions.Regex.Match(t, @"(?:SƠ\s+ĐỒ\s+NGUYÊN\s+LÝ\s+TỦ(?:\s+ĐIỆN)?\s*:?)\s*([A-Za-z0-9][A-Za-z0-9\s\-_.]{1,30})$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (mSld.Success)
            {
                string val = mSld.Groups[1].Value.Trim().ToUpperInvariant();
                if (val.Length >= 2) return val;
            }
            var mPrefix = System.Text.RegularExpressions.Regex.Match(t, @"(?:TÊN\s+TỦ(?:\s+ĐIỆN)?(?:[^\w:]*)?:?|TỦ\s+ĐIỆN\s*:|TỦ\s+SỐ:?|TỦ:)\s*([A-Za-z0-9][A-Za-z0-9\s\-_.]{1,30})$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (mPrefix.Success)
            {
                string val = mPrefix.Groups[1].Value.Trim().ToUpperInvariant();
                if (val.Length >= 2 && !val.Contains("VỊ TRÍ")) return val;
            }
            var mDirect = System.Text.RegularExpressions.Regex.Match(t, @"^(?:DB|MDB|MSB|SDB|LP|PP|MCC|ATS)\s*[-_]\s*[A-Za-z0-9\-_]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (mDirect.Success)
            {
                return mDirect.Value.Trim().ToUpperInvariant();
            }
            return null;
        }

        private static string FindNearbyPanelName(Point3d center, Transaction tr, Database db)
        {
            try
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                double maxDist = 3000.0;
                string foundName = null;
                double closestDist = double.MaxValue;

                foreach (ObjectId id in ms)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    DBText dt = tr.GetObject(id, OpenMode.ForRead) as DBText;
                    if (dt != null && !string.IsNullOrEmpty(dt.TextString))
                    {
                        string pName = ExtractPanelNameFromText(dt.TextString);
                        if (!string.IsNullOrEmpty(pName))
                        {
                            double d = dt.Position.DistanceTo(center);
                            if (d < maxDist && d < closestDist)
                            {
                                closestDist = d;
                                foundName = pName;
                            }
                        }
                    }
                    else
                    {
                        MText mt = tr.GetObject(id, OpenMode.ForRead) as MText;
                        if (mt != null && !string.IsNullOrEmpty(mt.Contents))
                        {
                            string pName = ExtractPanelNameFromText(mt.Contents);
                            if (!string.IsNullOrEmpty(pName))
                            {
                                double d = mt.Location.DistanceTo(center);
                                if (d < maxDist && d < closestDist)
                                {
                                    closestDist = d;
                                    foundName = pName;
                                }
                            }
                        }
                    }
                }
                return foundName;
            }
            catch { return null; }
        }

        private static ElectricalPanel ParsePanelFromModelSpace(string panelName, Transaction tr, Database db)
        {
            try
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                List<CadTextItem> textItems = new List<CadTextItem>();

                foreach (ObjectId id in ms)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    DBText dt = tr.GetObject(id, OpenMode.ForRead) as DBText;
                    if (dt != null && !string.IsNullOrEmpty(dt.TextString))
                    {
                        textItems.Add(new CadTextItem { Text = dt.TextString.Trim(), X = dt.Position.X, Y = dt.Position.Y });
                    }
                    else
                    {
                        MText mt = tr.GetObject(id, OpenMode.ForRead) as MText;
                        if (mt != null && !string.IsNullOrEmpty(mt.Contents))
                        {
                            textItems.Add(new CadTextItem { Text = mt.Contents.Trim(), X = mt.Location.X, Y = mt.Location.Y });
                        }
                    }
                }

                if (textItems.Count == 0) return null;

                double targetMinY = double.MinValue;
                double targetMaxY = double.MaxValue;
                foreach (var t in textItems)
                {
                    if (!string.IsNullOrEmpty(panelName) && t.Text.IndexOf(panelName, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        targetMaxY = t.Y + 200.0;
                        targetMinY = t.Y - 2500.0;
                        break;
                    }
                }

                var filteredTexts = textItems
                    .Where(t => t.Y >= targetMinY && t.Y <= targetMaxY)
                    .ToList();
                if (filteredTexts.Count == 0) filteredTexts = textItems;

                var rows = filteredTexts
                    .GroupBy(t => Math.Round(t.Y / 4.0) * 4.0)
                    .OrderByDescending(g => g.Key)
                    .ToList();

                List<ElectricalLoad> loads = new List<ElectricalLoad>();
                int sttCounter = 1;

                foreach (var row in rows)
                {
                    var items = row.OrderBy(t => t.X).ToList();
                    string breaker = "";
                    string cable = "";
                    string loadName = "";
                    string tag = "";
                    List<double> powers = new List<double>();
                    bool is3P = false;

                    foreach (var it in items)
                    {
                        string s = it.Text.Trim();
                        double numVal;
                        if (s.StartsWith("MCB") || s.StartsWith("MCCB") || s.StartsWith("RCCB") || s.StartsWith("RCBO"))
                        {
                            breaker = s;
                            if (s.Contains("3P") || s.Contains("4P")) is3P = true;
                        }
                        else if (s.Contains("Cu/") || s.Contains("PVC") || s.Contains("XLPE") || s.Contains("mm2"))
                        {
                            cable = s;
                        }
                        else if (System.Text.RegularExpressions.Regex.IsMatch(s, @"^C\d{1,3}$") || s.ToUpperInvariant().Contains("SPARE") || s.ToUpperInvariant().StartsWith("SP"))
                        {
                            tag = s;
                        }
                        else if (double.TryParse(s, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out numVal))
                        {
                            if (numVal > 10.0)
                            {
                                powers.Add(numVal);
                            }
                            else if (numVal > 0.05 && numVal <= 10.0)
                            {
                                powers.Add(numVal * 1000.0);
                            }
                        }
                        else if (s.Length > 2 && !PanelStorageService.IsInvalidOrHeaderLoad(s)
                                 && !s.StartsWith("TỦ") && !s.StartsWith("VỊ TRÍ") && !s.StartsWith("KÍCH THƯỚC")
                                 && !s.Equals("DOL", StringComparison.OrdinalIgnoreCase) && !s.Equals("-")
                                 && !s.Contains("THIẾT BỊ") && !s.Contains("CÁP / DÂY") && !s.Contains("PHẠM VI")
                                 && !s.Contains("KHỞI ĐỘNG") && !s.Contains("GHI CHÚ") && !s.Contains("ĐỒNG HỒ")
                                 && !s.Contains("ĐÈN BÁO") && !s.Contains("BUSBAR") && !s.Contains("HỆ SỐ")
                                 && !s.Contains("ĐẦU VÀO") && !s.Contains("CÔNG SUẤT") && !s.Contains("TỔNG"))
                        {
                            if (string.IsNullOrEmpty(loadName))
                                loadName = s;
                        }
                    }

                    bool hasCircuitTag = !string.IsNullOrEmpty(tag) && (System.Text.RegularExpressions.Regex.IsMatch(tag, @"^C\d{1,3}$") || tag.ToUpperInvariant().Contains("SPARE") || tag.ToUpperInvariant().StartsWith("SP"));
                    bool hasBreaker = !string.IsNullOrEmpty(breaker) && !breaker.Contains("100A") && !breaker.Contains("25kA 100A");
                    if (!hasBreaker && !string.IsNullOrEmpty(breaker)) hasBreaker = true;

                    if ((hasCircuitTag || hasBreaker) && !string.IsNullOrEmpty(loadName) && !PanelStorageService.IsInvalidOrHeaderLoad(loadName))
                    {
                        double finalPowerKW = 1.5;
                        double pR = 0, pY = 0, pB = 0;
                        if (powers.Count >= 3)
                        {
                            pR = powers[0] / 1000.0;
                            pY = powers[1] / 1000.0;
                            pB = powers[2] / 1000.0;
                            finalPowerKW = pR + pY + pB;
                            is3P = true;
                        }
                        else if (powers.Count == 1)
                        {
                            finalPowerKW = powers[0] / 1000.0;
                        }
                        else if (powers.Count > 0)
                        {
                            double maxP = powers.Max();
                            finalPowerKW = maxP / 1000.0;
                        }

                        ElectricalLoad load = new ElectricalLoad
                        {
                            Stt = sttCounter++,
                            LoadName = loadName,
                            CircuitNumber = tag,
                            BreakerSpec = breaker,
                            CableSpec = cable,
                            PowerKW = finalPowerKW > 0.01 ? Math.Round(finalPowerKW, 3) : 1.5,
                            Phase = is3P ? PhaseType.ThreePhase : PhaseType.SinglePhase
                        };
                        if (is3P && pR > 0.001)
                        {
                            load.PowerR = pR;
                            load.PowerY = pY;
                            load.PowerB = pB;
                        }
                        loads.Add(load);
                    }
                }

                if (loads.Count > 0)
                {
                    var orderedLoads = loads.OrderBy(ld => {
                        int num = 0;
                        var m = System.Text.RegularExpressions.Regex.Match(ld.CircuitNumber, @"\d+");
                        if (m.Success) int.TryParse(m.Value, out num);
                        return num > 0 ? num : ld.Stt;
                    }).ToList();

                    for (int k = 0; k < orderedLoads.Count; k++)
                    {
                        orderedLoads[k].Stt = k + 1;
                    }

                    string actualPanelName = !string.IsNullOrEmpty(panelName) ? panelName : "DB-XLDC";
                    ElectricalPanel p = new ElectricalPanel
                    {
                        PanelName = actualPanelName,
                        VoltageV = 380,
                        SimultaneousFactor = 0.85,
                        PowerFactor = 0.85,
                        Loads = orderedLoads
                    };
                    PanelStorageService.SanitizePanel(p);
                    ElectricalCalculator calc = new ElectricalCalculator();
                    calc.CalculatePanel(p);
                    return p;
                }
            }
            catch { }
            return null;
        }




        /// <summary>

        /// Thử khôi phục toàn bộ đối tượng ElectricalPanel từ XData lưu trên bản vẽ CAD

        /// </summary>

        public static string CleanMTextContent(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string s = raw.Replace("\\P", " ").Replace("\n", " ").Replace("\r", " ");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\\[A-Za-z0-9]+[^;]*;", "");
            s = s.Replace("{", "").Replace("}", "");
            return s.Trim();
        }

        private static void ExtractTextsFromEntity(Entity ent, Transaction tr, Matrix3d parentTransform, List<CadTextItem> outList, int depth = 0)
        {
            if (ent == null || depth > 3) return;
            try
            {
                if (ent is DBText)
                {
                    DBText dt = (DBText)ent;
                    string txt = CleanMTextContent(dt.TextString);
                    if (!string.IsNullOrEmpty(txt))
                    {
                        Point3d pt = dt.Position.TransformBy(parentTransform);
                        double h = dt.Height > 0 ? dt.Height : 2.0;
                        try
                        {
                            Extents3d ext = dt.GeometricExtents;
                            Point3d pMin = ext.MinPoint.TransformBy(parentTransform);
                            Point3d pMax = ext.MaxPoint.TransformBy(parentTransform);
                            pt = new Point3d((pMin.X + pMax.X) / 2.0, (pMin.Y + pMax.Y) / 2.0, 0);
                            double extMinDim = Math.Min(Math.Abs(pMax.X - pMin.X), Math.Abs(pMax.Y - pMin.Y));
                            if (extMinDim > 0.2) h = Math.Max(h, extMinDim);
                        }
                        catch
                        {
                            if (dt.Justify != AttachmentPoint.BaseLeft && dt.AlignmentPoint.DistanceTo(Point3d.Origin) > 1e-4)
                                pt = dt.AlignmentPoint.TransformBy(parentTransform);
                        }
                        outList.Add(new CadTextItem { Text = txt, X = pt.X, Y = pt.Y, H = h, Rotation = dt.Rotation });
                    }
                }
                else if (ent is MText)
                {
                    MText mt = (MText)ent;
                    string txt = CleanMTextContent(mt.Contents);
                    if (!string.IsNullOrEmpty(txt))
                    {
                        Point3d pt = mt.Location.TransformBy(parentTransform);
                        double h = mt.TextHeight > 0 ? mt.TextHeight : 2.0;
                        try
                        {
                            Extents3d ext = mt.GeometricExtents;
                            Point3d pMin = ext.MinPoint.TransformBy(parentTransform);
                            Point3d pMax = ext.MaxPoint.TransformBy(parentTransform);
                            pt = new Point3d((pMin.X + pMax.X) / 2.0, (pMin.Y + pMax.Y) / 2.0, 0);
                        }
                        catch { }
                        outList.Add(new CadTextItem { Text = txt, X = pt.X, Y = pt.Y, H = h, Rotation = mt.Rotation });
                    }
                }
                else if (ent is Table)
                {
                    Table tb = (Table)ent;
                    for (int r = 0; r < tb.Rows.Count; r++)
                    {
                        for (int c = 0; c < tb.Columns.Count; c++)
                        {
                            try
                            {
                                string cellTxt = CleanMTextContent(tb.Cells[r, c].TextString);
                                if (!string.IsNullOrEmpty(cellTxt))
                                {
                                    Point3d cpt = tb.AttachmentPoint(r, c).TransformBy(parentTransform);
                                    outList.Add(new CadTextItem { Text = cellTxt, X = cpt.X, Y = cpt.Y, H = 2.0 });
                                }
                            }
                            catch { }
                        }
                    }
                }
                else if (ent is BlockReference)
                {
                    BlockReference br = (BlockReference)ent;
                    Matrix3d combined = parentTransform.PreMultiplyBy(br.BlockTransform);
                    foreach (ObjectId attId in br.AttributeCollection)
                    {
                        if (!attId.IsValid || attId.IsErased) continue;
                        AttributeReference att = tr.GetObject(attId, OpenMode.ForRead) as AttributeReference;
                        if (att != null)
                        {
                            string atxt = CleanMTextContent(att.TextString);
                            if (!string.IsNullOrEmpty(atxt))
                            {
                                Point3d apt = att.Position.TransformBy(parentTransform);
                                try
                                {
                                    Extents3d ext = att.GeometricExtents;
                                    Point3d pMin = ext.MinPoint.TransformBy(parentTransform);
                                    Point3d pMax = ext.MaxPoint.TransformBy(parentTransform);
                                    apt = new Point3d((pMin.X + pMax.X) / 2.0, (pMin.Y + pMax.Y) / 2.0, 0);
                                }
                                catch { }
                                outList.Add(new CadTextItem { Text = atxt, X = apt.X, Y = apt.Y, H = att.Height > 0 ? att.Height : 2.0 });
                            }
                        }
                    }
                    if (depth < 2 && br.BlockTableRecord.IsValid && !br.BlockTableRecord.IsErased)
                    {
                        BlockTableRecord btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                        if (btr != null)
                        {
                            foreach (ObjectId subId in btr)
                            {
                                if (!subId.IsValid || subId.IsErased) continue;
                                Entity subEnt = tr.GetObject(subId, OpenMode.ForRead) as Entity;
                                if (subEnt is DBText || subEnt is MText || subEnt is BlockReference)
                                {
                                    ExtractTextsFromEntity(subEnt, tr, combined, outList, depth + 1);
                                }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private static bool IsBreakerToken(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string u = s.Trim().ToUpperInvariant();
            if (u.StartsWith("MCB") || u.StartsWith("MCCB") || u.StartsWith("ACB") || u.StartsWith("RCBO") || u.StartsWith("RCCB") || u.StartsWith("ELCB"))
                return true;
            return System.Text.RegularExpressions.Regex.IsMatch(u, @"\b(MCB|MCCB|RCBO|RCCB|ACB)\b.*\d+\s*A");
        }

        private static bool IsBreakerSubPartToken(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string u = s.Trim().ToUpperInvariant();
            if (IsBreakerToken(u)) return true;
            // VD: "1P-6kA", "2P-10kA", "3P-16kA", "2P-30mA", "20A", "16A", "63A", "1P", "2P", "3P", "4P", "6kA", "10kA"
            if (System.Text.RegularExpressions.Regex.IsMatch(u, @"^[1234]P(\+N)?(\s*[-/]\s*\d+(\.\d+)?\s*(KA|MA|A))?(\s+\d+\s*A)?$"))
                return true;
            if (System.Text.RegularExpressions.Regex.IsMatch(u, @"^\d+(\.\d+)?\s*KA(\s+\d+\s*A)?$"))
                return true;
            if (System.Text.RegularExpressions.Regex.IsMatch(u, @"^\d{1,4}\s*A$"))
                return true;
            return false;
        }

        private static string ReconstructBreakerAt(CadTextItem headAnchor, List<CadTextItem> allTexts, double colW)
        {
            if (headAnchor == null || allTexts == null) return "";
            double tolX = colW * 0.44;
            var parts = allTexts
                .Where(t => Math.Abs(t.X - headAnchor.X) <= tolX
                    && t.Y <= headAnchor.Y + colW * 0.18
                    && t.Y >= headAnchor.Y - colW * 0.78
                    && IsBreakerSubPartToken(t.Text)
                    && (t == headAnchor || !IsBreakerToken(t.Text) || Math.Abs(t.Y - headAnchor.Y) <= colW * 0.12))
                .OrderByDescending(t => t.Y)
                .ThenBy(t => t.X)
                .Select(t => t.Text.Trim())
                .ToList();

            List<string> uniqueParts = new List<string>();
            foreach (string p in parts)
            {
                if (!uniqueParts.Any(u => string.Equals(u, p, StringComparison.OrdinalIgnoreCase)))
                    uniqueParts.Add(p);
            }
            return uniqueParts.Count > 0 ? string.Join(" ", uniqueParts) : headAnchor.Text.Trim();
        }

        private static string InferBreakerTypeFromSpec(string breakerSpec, bool is3P)
        {
            if (string.IsNullOrEmpty(breakerSpec))
                return is3P ? "MCCB 3P" : "MCB 1P";
            string bu = breakerSpec.ToUpperInvariant();
            string poles = is3P ? "3P" : "1P";
            if (bu.Contains("4P")) poles = "4P";
            else if (bu.Contains("3P+N")) poles = "3P+N";
            else if (bu.Contains("3P")) poles = "3P";
            else if (bu.Contains("1P+N")) poles = "1P+N";
            else if (bu.Contains("2P")) poles = "2P";
            else if (bu.Contains("1P")) poles = "1P";

            if (bu.Contains("RCBO"))
                return (poles == "4P" || poles == "3P" || poles == "3P+N") ? "RCBO 4P" : "RCBO 2P";
            if (bu.Contains("RCCB"))
                return (poles == "4P" || poles == "3P" || poles == "3P+N") ? "RCCB 4P" : "RCCB 2P";
            if (bu.Contains("MCCB") || bu.Contains("ACB"))
                return "MCCB " + ((poles == "1P+N") ? "2P" : ((poles == "3P+N") ? "4P" : poles));
            return "MCB " + ((poles == "1P+N") ? "2P" : ((poles == "3P+N") ? "4P" : poles));
        }

        private static bool IsSinglePhaseBreakerSpec(string spec)
        {
            if (string.IsNullOrEmpty(spec)) return false;
            string u = spec.ToUpperInvariant();
            return System.Text.RegularExpressions.Regex.IsMatch(u, @"\b(1P|2P|1P\+N)(?=[\s\-/]|$)");
        }

        private static bool IsThreePhaseBreakerSpec(string spec)
        {
            if (string.IsNullOrEmpty(spec)) return false;
            string u = spec.ToUpperInvariant();
            return System.Text.RegularExpressions.Regex.IsMatch(u, @"\b(3P|4P|3P\+N)(?=[\s\-/]|$)");
        }

        private static bool IsCableToken(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string u = s.Trim().ToUpperInvariant();
            if (u.Contains("CU/") || u.Contains("CU//") || u.Contains("XLPE") || u.Contains("PVC") || u.Contains("MM2"))
                return true;
            return System.Text.RegularExpressions.Regex.IsMatch(u, @"\d+\s*[XC]\s*\d+(\.\d+)?");
        }

        private static bool TryParseStarterToken(string s, out StarterType starter)
        {
            starter = StarterType.Direct;
            if (string.IsNullOrEmpty(s)) return false;
            string u = s.Trim().ToUpperInvariant();
            if (u == "DOL" || u == "DIRECT ON LINE") { starter = StarterType.DOL; return true; }
            if (u == "Y - Δ" || u == "Y-Δ" || u == "Y/D" || u == "Y-D" || u == "STAR-DELTA" || u.Contains("SAO")) { starter = StarterType.StarDelta; return true; }
            if (u == "VFD" || u == "INVERTER" || u == "VVVF" || u == "BIẾN TẦN") { starter = StarterType.VFD; return true; }
            if (u == "SOFT STARTER" || u == "SOFTSTARTER" || u == "SS") { starter = StarterType.SoftStarter; return true; }
            if (u == "-") return true;
            return false;
        }

        private static bool IsStrictCircuitTagToken(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string u = s.Trim().ToUpperInvariant();
            return System.Text.RegularExpressions.Regex.IsMatch(u, @"^(C|L|P|F|M|DB|Q)\s*[-_]?\d{1,3}[A-Z]?$");
        }

        private static bool IsCircuitTagToken(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string u = s.Trim().ToUpperInvariant();
            return IsStrictCircuitTagToken(u)
                || System.Text.RegularExpressions.Regex.IsMatch(u, @"^(SP|SPARE)\s*[-_]?\d{0,3}[A-Z]?$")
                || u.StartsWith("SPARE");
        }

        private static bool IsVerticalTableHeaderText(string s)
        {
            if (string.IsNullOrEmpty(s)) return true;
            string u = s.Trim().ToUpperInvariant();
            if (u == "R" || u == "Y" || u == "B" || u == "A" || u == "C" || u == "N" || u == "PE" || u == "E" || u == "-")
                return true;
            if (u.Contains("SƠ ĐỒ NGUYÊN LÝ") || u.Contains("PHỤ TẢI") || u.Contains("LOAD NAME") || u == "LOAD"
                || u.Contains("SỐ MẠCH") || u.Contains("CIRCUIT") || u == "CCT"
                || u.Contains("CÔNG SUẤT") || u.Contains("LOAD (KW)") || u.Contains("LOAD(KW)") || u.Contains("LOAD (W)")
                || u.Contains("CẤP NGUỒN TỪ") || u.Contains("TỦ ĐIỆN:") || u.Contains("TÊN TỦ")
                || u.Contains("BUSBAR") || u.Contains("3XMCT") || u.Contains("1XCT") || u.Contains("FUSE")
                || u.Contains("R < 4") || u.Contains("OHM") || u.Contains("ΔI 30MA"))
                return true;
            return PanelStorageService.IsInvalidOrHeaderLoad(s);
        }

        /// <summary>
        /// Quét ngược vùng chọn bất kỳ trên bản vẽ AutoCAD (Sơ đồ Hàng Ngang hoặc Cột Dọc) để chuyển thành ElectricalPanel chuẩn của Tools.
        /// Bảo toàn 100% quy cách CB, Cáp, Số mạch (P1..Pn / C01..Cn) và Tên phụ tải gốc đọc được từ bản vẽ.
        /// </summary>
        public static ElectricalPanel ScanPanelFromCadSelection(ObjectId[] selectedIds, Transaction tr, Database db, string defaultPanelName = "DB-SCAN-01")
        {
            if (selectedIds == null || selectedIds.Length == 0 || tr == null) return null;

            List<CadTextItem> textItems = new List<CadTextItem>();
            foreach (ObjectId id in selectedIds)
            {
                if (!id.IsValid || id.IsNull || id.IsErased) continue;
                Entity ent = tr.GetObject(id, OpenMode.ForRead, false, true) as Entity;
                if (ent == null) continue;
                ExtractTextsFromEntity(ent, tr, Matrix3d.Identity, textItems, 0);
            }

            if (textItems.Count == 0) return null;

            string detectedPanelName = "";
            string detectedParentName = "MSB";
            double detectedKdt = 0.85;
            string detectedMainBreaker = "";
            string detectedMainCable = "";

            // 1. Quét thông tin chung của tủ (Tên tủ từ tiêu đề "SƠ ĐỒ NGUYÊN LÝ TỦ ĐIỆN DB - AC" hoặc "TÊN TỦ:", Từ tủ, Hệ số đồng thời)
            var sortedTopDown = textItems.OrderByDescending(t => t.Y).ThenBy(t => t.X).ToList();
            for (int i = 0; i < sortedTopDown.Count; i++)
            {
                string s = sortedTopDown[i].Text.Trim();
                string u = s.ToUpperInvariant();

                if (string.IsNullOrEmpty(detectedPanelName))
                {
                    string extracted = ExtractPanelNameFromText(s);
                    if (!string.IsNullOrEmpty(extracted))
                    {
                        detectedPanelName = extracted;
                    }
                }

                // Quét hệ số đồng thời (Ksd = 0.8 / Kđt = 0.85 / Ks = 0.8) ở góc trên tủ
                var mKsd = System.Text.RegularExpressions.Regex.Match(s, @"(?:K\s*(?:SD|Đ?T|S)|HỆ\s*SỐ\s*ĐỒNG\s*THỜI)\s*[:=]\s*([0-9]+(?:[.,][0-9]+)?)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (mKsd.Success)
                {
                    double kVal;
                    if (double.TryParse(mKsd.Groups[1].Value.Replace(",", "."), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out kVal))
                    {
                        if (kVal >= 0.1 && kVal <= 1.0) detectedKdt = kVal;
                    }
                }

                if (u.StartsWith("TÊN TỦ") || u.StartsWith("TEN TU") || u.StartsWith("TỦ ĐIỆN:") || u.StartsWith("PANEL:"))
                {
                    int colon = s.IndexOf(':');
                    if (colon >= 0 && colon + 1 < s.Length)
                    {
                        string after = s.Substring(colon + 1).Trim();
                        if (!string.IsNullOrEmpty(after)) detectedPanelName = after;
                    }
                    if (string.IsNullOrEmpty(detectedPanelName))
                    {
                        var rightTxt = textItems
                            .Where(t => Math.Abs(t.Y - sortedTopDown[i].Y) <= 3.5 && t.X > sortedTopDown[i].X + 1.0 && t.X < sortedTopDown[i].X + 120.0)
                            .OrderBy(t => t.X)
                            .FirstOrDefault();
                        if (rightTxt != null && !rightTxt.Text.ToUpperInvariant().Contains("VỊ TRÍ"))
                            detectedPanelName = rightTxt.Text.Trim();
                    }
                }
                else if (u.StartsWith("TỪ TỦ") || u.StartsWith("FROM:"))
                {
                    int colon = s.IndexOf(':');
                    if (colon >= 0 && colon + 1 < s.Length)
                    {
                        string after = s.Substring(colon + 1).Trim();
                        if (!string.IsNullOrEmpty(after)) detectedParentName = after;
                    }
                    else
                    {
                        var rightTxt = textItems
                            .Where(t => Math.Abs(t.Y - sortedTopDown[i].Y) <= 3.5 && t.X > sortedTopDown[i].X + 1.0 && t.X < sortedTopDown[i].X + 120.0)
                            .OrderBy(t => t.X)
                            .FirstOrDefault();
                        if (rightTxt != null && !rightTxt.Text.ToUpperInvariant().Contains("KÍCH THƯỚC"))
                            detectedParentName = rightTxt.Text.Trim();
                    }
                }
                else if (string.IsNullOrEmpty(detectedPanelName) && System.Text.RegularExpressions.Regex.IsMatch(u, @"^(MSB|MDB|DB|SDB|LP|PP|MCC|ACP|TĐ)\s*[-_.]\s*[A-Z0-9\-_.]{1,18}$"))
                {
                    detectedPanelName = s;
                }
            }

            // 2. PHÁT HIỆN HƯỚNG SƠ ĐỒ: CỘT DỌC (Layout Basic, VD: P1..P9 nằm ngang cùng hàng Y) hay HÀNG NGANG (Kiểu Miền Nam, C01..Cn nằm dọc cùng cột X)
            var strictTags = textItems.Where(t => IsStrictCircuitTagToken(t.Text)).ToList();
            double refH = 2.0;
            if (strictTags.Count > 0)
            {
                var heights = strictTags.Select(t => t.H).Where(h => h > 0.1).OrderBy(h => h).ToList();
                if (heights.Count > 0) refH = heights[heights.Count / 2];
            }
            double tagBandTol = Math.Max(3.5, refH * 2.2);

            List<List<CadTextItem>> horizTagBands = new List<List<CadTextItem>>();
            foreach (var st in strictTags.OrderBy(t => t.X))
            {
                var band = horizTagBands.FirstOrDefault(b => Math.Abs(st.Y - b.Average(x => x.Y)) <= tagBandTol);
                if (band != null)
                {
                    if (!band.Any(x => Math.Abs(x.X - st.X) <= refH * 1.2))
                        band.Add(st);
                }
                else
                {
                    horizTagBands.Add(new List<CadTextItem> { st });
                }
            }
            var bestHorizTagBand = horizTagBands.OrderByDescending(b => b.Count).FirstOrDefault();
            int maxHorizCircuitTags = bestHorizTagBand != null ? bestHorizTagBand.Count : 0;

            List<List<CadTextItem>> vertTagCols = new List<List<CadTextItem>>();
            foreach (var st in strictTags.OrderByDescending(t => t.Y))
            {
                var col = vertTagCols.FirstOrDefault(c => Math.Abs(st.X - c.Average(x => x.X)) <= tagBandTol);
                if (col != null)
                {
                    if (!col.Any(x => Math.Abs(x.Y - st.Y) <= refH * 1.2))
                        col.Add(st);
                }
                else
                {
                    vertTagCols.Add(new List<CadTextItem> { st });
                }
            }
            int maxVertCircuitTags = vertTagCols.Count > 0 ? vertTagCols.Max(c => c.Count) : 0;

            // Kiểm tra thêm hàng cáp xoay dọc cùng nằm trên 1 dải Y
            var allCableTokens = textItems.Where(t => IsCableToken(t.Text)).OrderBy(t => t.X).ToList();
            int maxHorizCables = 0;
            List<CadTextItem> bestHorizCableBand = null;
            if (allCableTokens.Count >= 2)
            {
                List<List<CadTextItem>> cableBands = new List<List<CadTextItem>>();
                foreach (var cb in allCableTokens)
                {
                    var band = cableBands.FirstOrDefault(b => Math.Abs(cb.Y - b.Average(x => x.Y)) <= tagBandTol * 2.5);
                    if (band != null)
                    {
                        if (!band.Any(x => Math.Abs(x.X - cb.X) <= refH * 1.5))
                            band.Add(cb);
                    }
                    else
                    {
                        cableBands.Add(new List<CadTextItem> { cb });
                    }
                }
                bestHorizCableBand = cableBands.OrderByDescending(b => b.Count).FirstOrDefault();
                maxHorizCables = bestHorizCableBand != null ? bestHorizCableBand.Count : 0;
            }

            bool isVerticalSchedule = (maxHorizCircuitTags >= 2 && maxHorizCircuitTags >= maxVertCircuitTags)
                || (maxHorizCables >= 2 && maxVertCircuitTags < 2);

            List<ElectricalLoad> finalLoads = new List<ElectricalLoad>();
            bool isVerticalScanned = false;
            double scannedColW = 0.0;

            // 3A. QUÉT SƠ ĐỒ DẠNG CỘT DỌC (LAYOUT BASIC / BẢNG ĐỨNG: P1..P9, ODU-GF-01..SPARE)
            if (isVerticalSchedule)
            {
                List<double> colCentersX = new List<double>();
                double circuitBandY = 0;

                if (bestHorizTagBand != null && bestHorizTagBand.Count >= 2)
                {
                    var orderedTags = bestHorizTagBand.OrderBy(t => t.X).ToList();
                    circuitBandY = orderedTags.Average(t => t.Y);
                    foreach (var tg in orderedTags)
                    {
                        colCentersX.Add(tg.X);
                    }
                }
                else if (bestHorizCableBand != null && bestHorizCableBand.Count >= 2)
                {
                    var orderedCbs = bestHorizCableBand.OrderBy(t => t.X).ToList();
                    circuitBandY = orderedCbs.Average(t => t.Y) - 45.0;
                    foreach (var cb in orderedCbs)
                    {
                        colCentersX.Add(cb.X);
                    }
                }

                // Tính bề rộng cột trung vị (colW) từ khoảng cách X giữa các cột liền kề
                double colW = 26.0;
                if (colCentersX.Count >= 2)
                {
                    List<double> diffs = new List<double>();
                    for (int k = 0; k < colCentersX.Count - 1; k++)
                    {
                        double dx = colCentersX[k + 1] - colCentersX[k];
                        if (dx > refH * 1.5) diffs.Add(dx);
                    }
                    if (diffs.Count > 0)
                    {
                        diffs.Sort();
                        colW = diffs[diffs.Count / 2];
                    }
                }
                scannedColW = colW;

                double tolX = Math.Max(refH * 1.4, colW * 0.46);
                double firstColX = colCentersX.Count > 0 ? colCentersX[0] : 0;
                double headerMaxX = firstColX - tolX;

                // Bổ sung các cột SPARE ở bên phải nếu cột đó không có mã P1..Pn mà ghi trực tiếp "SPARE"
                var extraSpares = textItems
                    .Where(t => t.X > firstColX - tolX * 0.5
                        && t.Y <= circuitBandY + tagBandTol * 1.5
                        && t.Y >= circuitBandY - colW * 3.5
                        && (t.Text.Trim().ToUpperInvariant().StartsWith("SPARE") || t.Text.Trim().ToUpperInvariant().Contains("DỰ PHÒNG")))
                    .OrderBy(t => t.X)
                    .ToList();
                foreach (var sp in extraSpares)
                {
                    if (!colCentersX.Any(cx => Math.Abs(cx - sp.X) <= tolX))
                    {
                        colCentersX.Add(sp.X);
                    }
                }
                colCentersX.Sort();

                // Phân tích cột Header bên trái bảng (X < headerMaxX) để tìm tọa độ Y của 3 dòng pha R, Y, B và đơn vị kW/W
                double? phaseRY = null, phaseYY = null, phaseBY = null;
                bool headerIsWatt = false;
                foreach (var ht in textItems.Where(t => t.X < headerMaxX))
                {
                    string hu = ht.Text.Trim().ToUpperInvariant();
                    if (hu.Contains("(W)") && !hu.Contains("KW")) headerIsWatt = true;
                    if (ht.Y > circuitBandY + refH)
                    {
                        if (hu == "R" || hu == "A") phaseRY = ht.Y;
                        else if (hu == "Y") phaseYY = ht.Y;
                        else if (hu == "B" || hu == "C")
                        {
                            if (!phaseYY.HasValue && hu == "B" && phaseRY.HasValue) phaseYY = ht.Y;
                            else phaseBY = ht.Y;
                        }
                    }
                }

                // Xác định dải Y của Cáp nhánh và CB nhánh phía trên bảng
                var colCableItems = textItems
                    .Where(t => t.X >= headerMaxX && t.Y > circuitBandY + refH * 2.0 && IsCableToken(t.Text))
                    .ToList();
                double cableBandY = colCableItems.Count > 0
                    ? colCableItems.Average(t => t.Y)
                    : (circuitBandY + colW * 2.2);
                double powerBandMaxY = colCableItems.Count > 0
                    ? (colCableItems.Min(t => t.Y) - refH * 1.5)
                    : (circuitBandY + colW * 1.6);

                // Tìm dải Y của CB nhánh (hàng MCB/MCCB/RCBO có nhiều lộ nằm ngay phía trên vùng cáp) và CB tổng (nằm cao hơn thanh cái)
                var breakerHeadItems = textItems
                    .Where(t => t.Y > circuitBandY + colW * 0.8 && IsBreakerToken(t.Text))
                    .OrderBy(t => t.Y)
                    .ToList();
                List<List<CadTextItem>> breakerBands = new List<List<CadTextItem>>();
                double brkBandTolY = Math.Max(refH * 2.5, colW * 0.35);
                foreach (var bi in breakerHeadItems)
                {
                    var bBand = breakerBands.FirstOrDefault(b => Math.Abs(bi.Y - b.Average(x => x.Y)) <= brkBandTolY);
                    if (bBand != null) bBand.Add(bi);
                    else breakerBands.Add(new List<CadTextItem> { bi });
                }

                double branchBreakerY = cableBandY + colW * 1.2;
                List<CadTextItem> branchBand = null;
                if (breakerBands.Count > 0)
                {
                    // Hàng CB nhánh là hàng có nhiều CB nhất (VD: 9 CB nhánh) hoặc hàng thấp nhất ngay trên cáp
                    branchBand = breakerBands
                        .OrderByDescending(b => b.Count >= 2 ? 1 : 0)
                        .ThenBy(b => b.Average(x => x.Y))
                        .First();
                    branchBreakerY = branchBand.Average(x => x.Y);

                    // Nhóm CB nằm cao hơn hàng CB nhánh (> 0.55 * colW) chính là CB Tổng (Main Breaker, VD: MCB 2P-10kA 63A)
                    var mainBand = breakerBands
                        .Where(b => b != branchBand && b.Average(x => x.Y) > branchBreakerY + colW * 0.55)
                        .OrderBy(b => b.Average(x => x.Y))
                        .FirstOrDefault();
                    if (mainBand != null && string.IsNullOrEmpty(detectedMainBreaker))
                    {
                        detectedMainBreaker = ReconstructBreakerAt(mainBand[0], textItems, colW);
                    }
                }

                // Tìm cáp nguồn tổng (nếu có text cáp nằm phía trên hàng CB nhánh)
                var mainCableCandidate = textItems
                    .Where(t => t.Y > branchBreakerY + colW * 0.55 && IsCableToken(t.Text))
                    .OrderByDescending(t => t.Y)
                    .FirstOrDefault();
                if (mainCableCandidate != null && string.IsNullOrEmpty(detectedMainCable))
                {
                    detectedMainCable = mainCableCandidate.Text.Trim();
                }

                var orderedBranchHeads = branchBand != null
                    ? branchBand.OrderBy(b => b.X).ToList()
                    : new List<CadTextItem>();

                int sttV = 1;
                for (int cIdx = 0; cIdx < colCentersX.Count; cIdx++)
                {
                    double colX = colCentersX[cIdx];
                    var colItems = textItems
                        .Where(t => Math.Abs(t.X - colX) <= tolX)
                        .OrderByDescending(t => t.Y)
                        .ToList();

                    // 1. Mã mạch (Circuit Number: P1..P9, C01..Cn) tại dải circuitBandY
                    string tag = "";
                    var tagItem = colItems
                        .Where(t => Math.Abs(t.Y - circuitBandY) <= tagBandTol * 1.6 && IsCircuitTagToken(t.Text))
                        .OrderBy(t => Math.Abs(t.Y - circuitBandY))
                        .FirstOrDefault();
                    if (tagItem != null) tag = tagItem.Text.Trim();

                    // 2. Tên phụ tải (Load Name: ODU-GF-01..ODU-2F-01, SPARE) nằm ở ô dưới dải circuitBandY
                    string loadName = "";
                    var loadNameItems = colItems
                        .Where(t => t.Y < circuitBandY - refH * 1.2
                            && t.Y > circuitBandY - colW * 4.5
                            && !IsVerticalTableHeaderText(t.Text)
                            && !IsStrictCircuitTagToken(t.Text)
                            && !IsCableToken(t.Text))
                        .OrderByDescending(t => t.Y)
                        .ToList();
                    if (loadNameItems.Count > 0)
                    {
                        loadName = string.Join(" ", loadNameItems.Select(x => x.Text.Trim()));
                    }

                    // 3. Cáp điện dọc theo dây nhánh (phía trên bảng)
                    string cable = "";
                    var cableItem = colItems
                        .Where(t => t.Y > circuitBandY + refH * 1.5 && t.Y < branchBreakerY + refH * 2.0 && IsCableToken(t.Text))
                        .OrderBy(t => Math.Abs(t.Y - cableBandY))
                        .FirstOrDefault();
                    if (cableItem != null) cable = cableItem.Text.Trim();

                    // 4. Thông số CB nhánh (ghép đủ 3 dòng chữ "MCB" + "2P-6kA" + "16A" xếp chồng bên trái ký hiệu CB)
                    string breaker = "";
                    CadTextItem matchedHead = null;
                    if (orderedBranchHeads.Count == colCentersX.Count)
                    {
                        matchedHead = orderedBranchHeads[cIdx];
                    }
                    else if (orderedBranchHeads.Count > 0)
                    {
                        matchedHead = orderedBranchHeads
                            .Where(bh => bh.X >= colX - colW * 0.68 && bh.X <= colX + colW * 0.40)
                            .OrderBy(bh => Math.Abs(bh.X - (colX - colW * 0.18)))
                            .FirstOrDefault();
                    }

                    if (matchedHead != null)
                    {
                        breaker = ReconstructBreakerAt(matchedHead, textItems, colW);
                    }
                    else
                    {
                        var brkParts = textItems
                            .Where(t => t.X >= colX - colW * 0.65 && t.X <= colX + colW * 0.38
                                && t.Y <= branchBreakerY + colW * 0.25 && t.Y >= branchBreakerY - colW * 0.78
                                && IsBreakerSubPartToken(t.Text))
                            .OrderByDescending(t => t.Y)
                            .ThenBy(t => t.X)
                            .Select(t => t.Text.Trim())
                            .ToList();
                        if (brkParts.Count > 0)
                        {
                            breaker = string.Join(" ", brkParts);
                        }
                    }

                    // 5. Công suất (kW) trong dải CÔNG SUẤT / LOAD (kW) (nằm giữa circuitBandY và vùng Cáp)
                    List<Tuple<double, double>> powerNums = new List<Tuple<double, double>>(); // (Y, ValKW)
                    foreach (var pit in colItems.Where(t => t.Y > circuitBandY + refH * 1.2 && t.Y <= powerBandMaxY))
                    {
                        string ps = pit.Text.Trim().Replace(",", ".");
                        double pVal;
                        if (double.TryParse(ps, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out pVal))
                        {
                            if (pVal > 0.01)
                            {
                                double valKw = (headerIsWatt || pVal > 100.0) ? (pVal / 1000.0) : pVal;
                                powerNums.Add(new Tuple<double, double>(pit.Y, valKw));
                            }
                        }
                    }

                    // 6. Khởi động từ (DOL / VFD / Y-Δ) nếu có
                    StarterType starter = StarterType.Direct;
                    foreach (var sit in colItems.Where(t => t.Y > circuitBandY + refH * 2.0))
                    {
                        StarterType stTmp;
                        if (TryParseStarterToken(sit.Text, out stTmp) && stTmp != StarterType.Direct)
                        {
                            starter = stTmp;
                            break;
                        }
                    }

                    if (string.IsNullOrEmpty(tag) && string.IsNullOrEmpty(loadName) && string.IsNullOrEmpty(cable) && powerNums.Count == 0)
                        continue;

                    bool isSpare = (!string.IsNullOrEmpty(loadName) && (loadName.ToUpperInvariant().Contains("SPARE") || loadName.ToUpperInvariant().Contains("DỰ PHÒNG")))
                        || (!string.IsNullOrEmpty(tag) && tag.ToUpperInvariant().StartsWith("SP"))
                        || (string.IsNullOrEmpty(loadName) && powerNums.Count == 0 && string.IsNullOrEmpty(cable));

                    if (string.IsNullOrEmpty(loadName))
                    {
                        loadName = isSpare ? "SPARE" : ("Phụ tải " + sttV);
                    }

                    bool is3P = IsThreePhaseBreakerSpec(breaker)
                        || (!string.IsNullOrEmpty(cable) && (cable.ToUpperInvariant().Contains("3C") || cable.ToUpperInvariant().Contains("4C") || cable.ToUpperInvariant().Contains("3X") || cable.ToUpperInvariant().Contains("4X")))
                        || powerNums.Count >= 3;

                    double pKW = 0.0;
                    double pR = 0.0, pY = 0.0, pB = 0.0;
                    string assignedPhase = "R";

                    if (isSpare && powerNums.Count == 0)
                    {
                        pKW = 0.0;
                    }
                    else if (powerNums.Count >= 3)
                    {
                        var sortedP = powerNums.OrderByDescending(p => p.Item1).ToList();
                        pR = Math.Round(sortedP[0].Item2, 3);
                        pY = Math.Round(sortedP[1].Item2, 3);
                        pB = Math.Round(sortedP[2].Item2, 3);
                        pKW = Math.Round(pR + pY + pB, 3);
                        is3P = true;
                        assignedPhase = "3P";
                    }
                    else if (powerNums.Count >= 1)
                    {
                        pKW = Math.Round(powerNums[0].Item2, 3);
                        double pyCoord = powerNums[0].Item1;
                        if (is3P)
                        {
                            pR = Math.Round(pKW / 3.0, 3);
                            pY = Math.Round(pKW / 3.0, 3);
                            pB = Math.Round(pKW / 3.0, 3);
                            assignedPhase = "3P";
                        }
                        else
                        {
                            // Khớp tọa độ Y của con số công suất với hàng pha R / Y / B bên cột Header trái
                            double dR = phaseRY.HasValue ? Math.Abs(pyCoord - phaseRY.Value) : double.MaxValue;
                            double dY = phaseYY.HasValue ? Math.Abs(pyCoord - phaseYY.Value) : double.MaxValue;
                            double dB = phaseBY.HasValue ? Math.Abs(pyCoord - phaseBY.Value) : double.MaxValue;

                            if (dR < dY && dR < dB && dR < colW)
                            {
                                assignedPhase = "R";
                                pR = pKW;
                            }
                            else if (dY <= dR && dY <= dB && dY < colW)
                            {
                                assignedPhase = "Y";
                                pY = pKW;
                            }
                            else if (dB < dR && dB < dY && dB < colW)
                            {
                                assignedPhase = "B";
                                pB = pKW;
                            }
                            else
                            {
                                assignedPhase = (sttV % 3 == 1) ? "R" : ((sttV % 3 == 2) ? "Y" : "B");
                                pR = assignedPhase == "R" ? pKW : 0;
                                pY = assignedPhase == "Y" ? pKW : 0;
                                pB = assignedPhase == "B" ? pKW : 0;
                            }
                        }
                    }
                    else
                    {
                        pKW = isSpare ? 0.0 : 1.5;
                    }

                    ElectricalLoad ld = new ElectricalLoad
                    {
                        Stt = sttV,
                        CircuitNumber = !string.IsNullOrEmpty(tag) ? tag : string.Format("P{0}", sttV),
                        LoadName = loadName,
                        Phase = is3P ? PhaseType.ThreePhase : PhaseType.SinglePhase,
                        AssignedPhase = assignedPhase,
                        PowerKW = pKW,
                        PowerR = pR,
                        PowerY = pY,
                        PowerB = pB,
                        Starter = starter,
                        HasDol = (starter != StarterType.Direct),
                        IsSpare = isSpare,
                        DrawOutgoingWire = !isSpare || !string.IsNullOrEmpty(cable)
                    };

                    if (!string.IsNullOrEmpty(breaker))
                    {
                        ld.BreakerSpec = breaker;
                        ld.IsBreakerUserDefined = true;
                        ld.BreakerType = InferBreakerTypeFromSpec(breaker, is3P);
                    }
                    if (!string.IsNullOrEmpty(cable))
                    {
                        ld.FullCableString = cable;
                        ld.CableSpec = cable;
                    }

                    finalLoads.Add(ld);
                    sttV++;
                }

                if (finalLoads.Count > 0)
                {
                    isVerticalScanned = true;
                }
            }

            // 3B. QUÉT SƠ ĐỒ DẠNG HÀNG NGANG (KIỂU MIỀN NAM / BẢNG NGANG: các phần tử cùng 1 hàng có |ΔY| <= 3.6mm)
            if (finalLoads.Count == 0)
            {
                List<List<CadTextItem>> horizRows = new List<List<CadTextItem>>();
                foreach (var item in sortedTopDown)
                {
                    List<CadTextItem> matchedRow = null;
                    foreach (var r in horizRows)
                    {
                        double avgY = r.Average(x => x.Y);
                        if (Math.Abs(item.Y - avgY) <= 3.6)
                        {
                            matchedRow = r;
                            break;
                        }
                    }
                    if (matchedRow != null) matchedRow.Add(item);
                    else horizRows.Add(new List<CadTextItem> { item });
                }

                int sttH = 1;
                foreach (var row in horizRows.OrderByDescending(r => r.Average(x => x.Y)))
                {
                    var items = row.OrderBy(x => x.X).ToList();
                    string rowJoined = string.Join(" ", items.Select(x => x.Text)).ToUpperInvariant();

                    if (rowJoined.Contains("HỆ SỐ ĐỒNG THỜI") || rowJoined.Contains("SIMULTANEOUS"))
                    {
                        foreach (var it in items)
                        {
                            double kVal;
                            if (double.TryParse(it.Text.Replace(",", "."), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out kVal))
                            {
                                if (kVal >= 0.1 && kVal <= 1.0) detectedKdt = kVal;
                            }
                        }
                        continue;
                    }
                    if (rowJoined.Contains("ĐẦU VÀO") || rowJoined.Contains("CÔNG SUẤT TÍNH TOÁN") || rowJoined.Contains("INCOMER"))
                    {
                        foreach (var it in items)
                        {
                            if (IsBreakerToken(it.Text)) detectedMainBreaker = it.Text.Trim();
                            else if (IsCableToken(it.Text)) detectedMainCable = it.Text.Trim();
                        }
                        continue;
                    }
                    if (rowJoined.Contains("ĐÈN BÁO") || rowJoined.Contains("ĐỒNG HỒ PM") || rowJoined.Contains("CÔNG SUẤT THIẾT KẾ")
                        || rowJoined.Contains("THIẾT BỊ BẢO VỆ") || rowJoined.Contains("PHẠM VI CẤP ĐIỆN")
                        || rowJoined.Contains("TÊN TỦ ĐIỆN") || rowJoined.Contains("SƠ ĐỒ NGUYÊN LÝ"))
                    {
                        continue;
                    }

                    string breaker = "";
                    string cable = "";
                    string tag = "";
                    StarterType starter = StarterType.Direct;
                    List<Tuple<double, double>> powerCols = new List<Tuple<double, double>>();
                    List<CadTextItem> descCandidates = new List<CadTextItem>();

                    foreach (var it in items)
                    {
                        string s = it.Text.Trim();
                        if (string.IsNullOrEmpty(s)) continue;
                        StarterType stTmp;
                        double numVal;

                        if (string.IsNullOrEmpty(breaker) && IsBreakerToken(s))
                        {
                            breaker = s;
                        }
                        else if (string.IsNullOrEmpty(cable) && IsCableToken(s))
                        {
                            cable = s;
                        }
                        else if (TryParseStarterToken(s, out stTmp))
                        {
                            if (stTmp != StarterType.Direct) starter = stTmp;
                        }
                        else if (string.IsNullOrEmpty(tag) && IsCircuitTagToken(s))
                        {
                            tag = s;
                        }
                        else if (double.TryParse(s.Replace(",", "."), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out numVal))
                        {
                            powerCols.Add(new Tuple<double, double>(it.X, numVal));
                        }
                        else if (s.Length >= 2 && !PanelStorageService.IsInvalidOrHeaderLoad(s))
                        {
                            descCandidates.Add(it);
                        }
                    }

                    if (string.IsNullOrEmpty(breaker) && string.IsNullOrEmpty(tag) && string.IsNullOrEmpty(cable))
                        continue;

                    string loadName = "";
                    if (descCandidates.Count > 0)
                    {
                        loadName = descCandidates.OrderByDescending(c => c.X).First().Text.Trim();
                    }
                    bool isSpare = (!string.IsNullOrEmpty(tag) && tag.ToUpperInvariant().StartsWith("SP"))
                        || loadName.ToUpperInvariant().Contains("DỰ PHÒNG")
                        || loadName.ToUpperInvariant().Contains("SPARE");
                    if (string.IsNullOrEmpty(loadName))
                    {
                        loadName = isSpare ? "DỰ PHÒNG" : ("Phụ tải " + sttH);
                    }

                    double descX = descCandidates.Count > 0 ? descCandidates.OrderByDescending(c => c.X).First().X : double.MaxValue;
                    var validPowers = powerCols
                        .Where(p => !(p.Item1 > descX && p.Item2 <= 100.0 && Math.Abs(p.Item2 - Math.Round(p.Item2)) < 1e-4))
                        .Select(p => p.Item2)
                        .ToList();

                    bool is3P = IsThreePhaseBreakerSpec(breaker)
                        || (!string.IsNullOrEmpty(cable) && (cable.ToUpperInvariant().Contains("3C") || cable.ToUpperInvariant().Contains("4C") || cable.ToUpperInvariant().Contains("4X") || cable.ToUpperInvariant().Contains("3X")));

                    double pKW = 1.5;
                    double pR = 0, pY = 0, pB = 0;
                    if (validPowers.Count >= 3)
                    {
                        double v0 = validPowers[0];
                        double v1 = validPowers[1];
                        double v2 = validPowers[2];
                        bool isWatt = (v0 > 45.0 || v1 > 45.0 || v2 > 45.0);
                        pR = isWatt ? (v0 / 1000.0) : v0;
                        pY = isWatt ? (v1 / 1000.0) : v1;
                        pB = isWatt ? (v2 / 1000.0) : v2;
                        pKW = Math.Round(pR + pY + pB, 3);
                        is3P = true;
                    }
                    else if (validPowers.Count == 1 || validPowers.Count == 2)
                    {
                        double vMax = validPowers.Max();
                        bool isWatt = vMax > 45.0;
                        pKW = Math.Round(isWatt ? (vMax / 1000.0) : vMax, 3);
                    }
                    else if (isSpare)
                    {
                        pKW = 0.0;
                    }

                    ElectricalLoad ld = new ElectricalLoad
                    {
                        Stt = sttH,
                        CircuitNumber = !string.IsNullOrEmpty(tag) ? tag : string.Format("C{0:D2}", sttH),
                        LoadName = loadName,
                        Phase = is3P ? PhaseType.ThreePhase : PhaseType.SinglePhase,
                        PowerKW = pKW,
                        Starter = starter,
                        HasDol = (starter != StarterType.Direct),
                        IsSpare = isSpare
                    };
                    if (is3P)
                    {
                        ld.AssignedPhase = "R-Y-B";
                        ld.PowerR = pR > 0 ? Math.Round(pR, 3) : Math.Round(pKW / 3.0, 3);
                        ld.PowerY = pY > 0 ? Math.Round(pY, 3) : Math.Round(pKW / 3.0, 3);
                        ld.PowerB = pB > 0 ? Math.Round(pB, 3) : Math.Round(pKW / 3.0, 3);
                    }
                    else
                    {
                        ld.AssignedPhase = (sttH % 3 == 1) ? "R" : ((sttH % 3 == 2) ? "Y" : "B");
                        ld.PowerR = ld.AssignedPhase == "R" ? pKW : 0;
                        ld.PowerY = ld.AssignedPhase == "Y" ? pKW : 0;
                        ld.PowerB = ld.AssignedPhase == "B" ? pKW : 0;
                    }

                    if (!string.IsNullOrEmpty(breaker))
                    {
                        ld.BreakerSpec = breaker;
                        ld.IsBreakerUserDefined = true;
                        ld.BreakerType = InferBreakerTypeFromSpec(breaker, is3P);
                    }
                    if (!string.IsNullOrEmpty(cable))
                    {
                        ld.FullCableString = cable;
                        ld.CableSpec = cable;
                    }

                    finalLoads.Add(ld);
                    sttH++;
                }
            }

            if (finalLoads.Count == 0) return null;

            // Lưu lại CableSpec, BreakerSpec, BreakerType và CircuitNumber gốc để sau khi CalculatePanel vẫn giữ nguyên 100% của bản vẽ
            Dictionary<int, string> savedCables = new Dictionary<int, string>();
            Dictionary<int, string> savedBreakers = new Dictionary<int, string>();
            Dictionary<int, string> savedBreakerTypes = new Dictionary<int, string>();
            Dictionary<int, string> savedCircuits = new Dictionary<int, string>();
            for (int i = 0; i < finalLoads.Count; i++)
            {
                if (!string.IsNullOrEmpty(finalLoads[i].CableSpec))
                    savedCables[i] = finalLoads[i].CableSpec;
                if (!string.IsNullOrEmpty(finalLoads[i].BreakerSpec))
                    savedBreakers[i] = finalLoads[i].BreakerSpec;
                if (!string.IsNullOrEmpty(finalLoads[i].BreakerType))
                    savedBreakerTypes[i] = finalLoads[i].BreakerType;
                if (!string.IsNullOrEmpty(finalLoads[i].CircuitNumber))
                    savedCircuits[i] = finalLoads[i].CircuitNumber;
            }

            // PHÂN LOẠI HỆ TỦ 1 PHA (220V) / 3 PHA (380V) DỰA VÀO CB TỔNG (VÀ CÁP NGUỒN TỔNG)
            bool mainBreakerIs1P = IsSinglePhaseBreakerSpec(detectedMainBreaker);
            bool mainBreakerIs3P = IsThreePhaseBreakerSpec(detectedMainBreaker);
            bool mainCableIs1P = !string.IsNullOrEmpty(detectedMainCable)
                && System.Text.RegularExpressions.Regex.IsMatch(detectedMainCable.ToUpperInvariant(), @"\b2\s*[XC]\s*(1\s*C|\d)");

            bool isSinglePhasePanel = mainBreakerIs1P
                || (!mainBreakerIs3P && finalLoads.All(l => l.Phase == PhaseType.SinglePhase) && mainCableIs1P);

            if (isSinglePhasePanel)
            {
                foreach (var ld in finalLoads)
                {
                    ld.Phase = PhaseType.SinglePhase;
                    ld.AssignedPhase = "1P";
                }
            }

            ElectricalPanel resultPanel = new ElectricalPanel
            {
                PanelName = !string.IsNullOrEmpty(detectedPanelName) ? detectedPanelName : defaultPanelName,
                ParentPanelName = !string.IsNullOrEmpty(detectedParentName) ? detectedParentName : "MSB",
                PanelPhaseSystem = isSinglePhasePanel ? PhaseType.SinglePhase : PhaseType.ThreePhase,
                VoltageV = isSinglePhasePanel ? 220.0 : 380.0,
                SimultaneousFactor = detectedKdt,
                PowerFactor = 0.85,
                Loads = finalLoads
            };

            DrawingParameters dp = new DrawingParameters();
            if (!isVerticalScanned)
            {
                dp.LayoutScheme = LayoutScheme.SouthRegion;
                dp.SymbolRegion = SymbolRegion.South_Iec;
                dp.TreeOrientation = TreeOrientation.HorizontalLeftRight;
                dp.DiagramType = SldDiagramType.TreeSinglePanel;
            }
            else
            {
                dp.LayoutScheme = LayoutScheme.LayoutBasic;
                dp.DiagramType = SldDiagramType.StandardSchedule;
                dp.IncludeSpare = false; // Các lộ SPARE đã nằm trực tiếp trong danh sách Loads (P8, P9)
            }
            double estCadScale = isVerticalScanned && scannedColW > 0.0 ? (scannedColW / 26.0) : (refH / 2.2);
            dp.CadDrawScale = (estCadScale >= 10.0 && estCadScale <= 200.0 && Math.Abs(estCadScale - 55.0) > 10.0)
                ? Math.Round(estCadScale, 1)
                : 55.0;
            resultPanel.DrawingParams = dp;

            ElectricalCalculator calc = new ElectricalCalculator();
            calc.CalculatePanel(resultPanel);

            // Khôi phục lại CableSpec, BreakerSpec, BreakerType, CircuitNumber và MainBreakerSpec gốc từ bản vẽ CAD
            foreach (var kv in savedCables)
            {
                if (kv.Key < resultPanel.Loads.Count)
                {
                    resultPanel.Loads[kv.Key].FullCableString = kv.Value;
                    resultPanel.Loads[kv.Key].CableSpec = kv.Value;
                }
            }
            foreach (var kv in savedBreakers)
            {
                if (kv.Key < resultPanel.Loads.Count)
                {
                    resultPanel.Loads[kv.Key].BreakerSpec = kv.Value;
                    resultPanel.Loads[kv.Key].IsBreakerUserDefined = true;
                }
            }
            foreach (var kv in savedBreakerTypes)
            {
                if (kv.Key < resultPanel.Loads.Count)
                {
                    resultPanel.Loads[kv.Key].BreakerType = kv.Value;
                }
            }
            foreach (var kv in savedCircuits)
            {
                if (kv.Key < resultPanel.Loads.Count)
                {
                    resultPanel.Loads[kv.Key].CircuitNumber = kv.Value;
                }
            }
            if (!string.IsNullOrEmpty(detectedMainBreaker))
                resultPanel.MainBreakerSpec = detectedMainBreaker;
            if (!string.IsNullOrEmpty(detectedMainCable))
                resultPanel.MainCableSpec = detectedMainCable;

            return resultPanel;
        }

        private class CadTextItem
        {
            public string Text { get; set; }
            public double X { get; set; }
            public double Y { get; set; }
            public double H { get; set; }
            public double Rotation { get; set; }
        }

        private static ElectricalPanel ParsePanelFromGroupEntities(string panelName, Group grp, Transaction tr)
        {
            if (grp == null) return null;
            try
            {
                ObjectId[] ids = grp.GetAllEntityIds();
                List<CadTextItem> textItems = new List<CadTextItem>();

                foreach (ObjectId id in ids)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    DBObject obj = tr.GetObject(id, OpenMode.ForRead);
                    MText mt = obj as MText;
                    if (mt != null)
                    {
                        string txt = mt.Contents != null ? mt.Contents.Trim() : null;
                        if (!string.IsNullOrEmpty(txt))
                            textItems.Add(new CadTextItem { Text = txt, X = mt.Location.X, Y = mt.Location.Y });
                    }
                    else
                    {
                        DBText dt = obj as DBText;
                        if (dt != null)
                        {
                            string txt = dt.TextString != null ? dt.TextString.Trim() : null;
                            if (!string.IsNullOrEmpty(txt))
                                textItems.Add(new CadTextItem { Text = txt, X = dt.Position.X, Y = dt.Position.Y });
                        }
                    }
                }

                if (textItems.Count == 0) return null;

                // Nhóm theo tọa độ Y (các hàng phụ tải) với dung sai 4.0
                var rows = textItems
                    .GroupBy(t => Math.Round(t.Y / 4.0) * 4.0)
                    .OrderByDescending(g => g.Key)
                    .ToList();

                List<ElectricalLoad> loads = new List<ElectricalLoad>();
                int sttCounter = 1;

                foreach (var row in rows)
                {
                    var items = row.OrderBy(t => t.X).ToList();
                    string breaker = "";
                    string cable = "";
                    string loadName = "";
                    string tag = "";
                    double power = 0.0;
                    bool is3P = false;

                    foreach (var it in items)
                    {
                        string s = it.Text.Trim();
                        double numVal;
                        if (s.StartsWith("MCB") || s.StartsWith("MCCB") || s.StartsWith("RCCB") || s.StartsWith("RCBO"))
                        {
                            breaker = s;
                            if (s.Contains("3P")) is3P = true;
                        }
                        else if (s.Contains("Cu/") || s.Contains("PVC") || s.Contains("XLPE") || s.Contains("mm2"))
                        {
                            cable = s;
                        }
                        else if (System.Text.RegularExpressions.Regex.IsMatch(s, @"^C\d{1,3}$") || s.Equals("SPARE", StringComparison.OrdinalIgnoreCase))
                        {
                            tag = s;
                        }
                        else if (double.TryParse(s, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out numVal))
                        {
                            if (numVal > 10.0)
                            {
                                double kw = numVal / 1000.0;
                                if (kw > power) power = kw;
                            }
                            else if (numVal > 0.05 && numVal <= 10.0)
                            {
                                if (numVal > power) power = numVal;
                            }
                        }
                        else if (s.Length > 2 && !PanelStorageService.IsInvalidOrHeaderLoad(s)
                                 && !s.StartsWith("TỦ") && !s.StartsWith("VỊ TRÍ") && !s.StartsWith("KÍCH THƯỚC")
                                 && !s.Equals("DOL", StringComparison.OrdinalIgnoreCase) && !s.Equals("-")
                                 && !s.Contains("THIẾT BỊ") && !s.Contains("CÁP / DÂY") && !s.Contains("PHẠM VI"))
                        {
                            if (string.IsNullOrEmpty(loadName))
                                loadName = s;
                        }
                    }

                    bool hasCircuitTag = !string.IsNullOrEmpty(tag) && (System.Text.RegularExpressions.Regex.IsMatch(tag, @"^C\d{1,3}$") || tag.ToUpperInvariant().Contains("SPARE"));
                    bool hasBreaker = !string.IsNullOrEmpty(breaker);
                    if ((hasCircuitTag || hasBreaker) && !string.IsNullOrEmpty(loadName) && !PanelStorageService.IsInvalidOrHeaderLoad(loadName))
                    {
                        ElectricalLoad load = new ElectricalLoad
                        {
                            Stt = sttCounter++,
                            LoadName = loadName,
                            CircuitNumber = tag,
                            BreakerSpec = breaker,
                            CableSpec = cable,
                            PowerKW = power > 0 ? power : 1.5,
                            Phase = is3P ? PhaseType.ThreePhase : PhaseType.SinglePhase
                        };
                        loads.Add(load);
                    }
                }

                if (loads.Count > 0)
                {
                    ElectricalPanel p = new ElectricalPanel
                    {
                        PanelName = panelName,
                        VoltageV = 380,
                        SimultaneousFactor = 0.85,
                        PowerFactor = 0.85,
                        Loads = loads
                    };
                    PanelStorageService.SanitizePanel(p);
                    ElectricalCalculator calc = new ElectricalCalculator();
                    calc.CalculatePanel(p);
                    return p;
                }
            }
            catch { }
            return null;
        }

        public static ElectricalPanel RestorePanelFromDrawing(string panelName, Transaction tr, Database db)
        {
            if (string.IsNullOrEmpty(panelName)) return null;

            // 1. Kiểm tra trong NamedObjectDictionary (NOD) của bản vẽ DWG
            try
            {
                DBDictionary nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
                if (nod.Contains(PanelStorageService.NodPanelsDictKey))
                {
                    DBDictionary panelDict = (DBDictionary)tr.GetObject(nod.GetAt(PanelStorageService.NodPanelsDictKey), OpenMode.ForRead);
                    string key = panelName.Trim().ToUpperInvariant();
                    string normKey = key.Replace("-", "").Replace("_", "").Replace(" ", "");
                    
                    ObjectId targetId = ObjectId.Null;
                    if (panelDict.Contains(key))
                    {
                        targetId = panelDict.GetAt(key);
                    }
                    else
                    {
                        foreach (DBDictionaryEntry entry in panelDict)
                        {
                            string eKey = entry.Key.Trim().ToUpperInvariant().Replace("-", "").Replace("_", "").Replace(" ", "");
                            if (eKey == normKey)
                            {
                                targetId = entry.Value;
                                break;
                            }
                        }
                    }

                    if (targetId.IsValid && !targetId.IsErased)
                    {
                        Xrecord xrec = tr.GetObject(targetId, OpenMode.ForRead) as Xrecord;
                        if (xrec != null && xrec.Data != null)
                        {
                            Point3d dummy;
                            ElectricalPanel p = PanelStorageService.DeserializePanelFromXData(xrec.Data, out dummy);
                            if (p != null && p.Loads != null && p.Loads.Count > 0)
                            {
                                PanelStorageService.SanitizePanel(p);
                                Point3d liveOrg;
                                PanelStorageService.SyncLivePositionsFromCad(db, tr, p, p.DrawingParams, out liveOrg);
                                return p;
                            }
                        }
                    }
                }
            }
            catch { }

            // 2. Kiểm tra trong Group TAIAI_PANEL_*
            DBDictionary groupDict = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
            string cleanName = "TAIAI_PANEL_" + panelName.Replace("-", "_").Replace(" ", "_");
            if (groupDict.Contains(cleanName))
            {
                ObjectId gid = groupDict.GetAt(cleanName);
                Group grp = tr.GetObject(gid, OpenMode.ForRead) as Group;
                if (grp != null)
                {
                    // 2a. Kiểm tra XData trên chính đối tượng Group
                    try
                    {
                        ResultBuffer grpRb = grp.GetXDataForApplication(PanelStorageService.RegAppName);
                        if (grpRb != null)
                        {
                            Point3d pt;
                            ElectricalPanel panel = PanelStorageService.DeserializePanelFromXData(grpRb, out pt);
                            if (panel != null && panel.Loads != null && panel.Loads.Count > 0)
                            {
                                PanelStorageService.SavePanelToNod(db, panel);
                                return panel;
                            }
                        }
                    }
                    catch { }

                    // 2b. Kiểm tra XData trên các thực thể trong Group
                    ObjectId[] ids = grp.GetAllEntityIds();
                    foreach (ObjectId id in ids)
                    {
                        if (id.IsValid && !id.IsNull && !id.IsErased)
                        {
                            DBObject obj = tr.GetObject(id, OpenMode.ForRead);
                            ResultBuffer rb = obj.GetXDataForApplication(PanelStorageService.RegAppName);
                            if (rb != null)
                            {
                                Point3d pt;
                                ElectricalPanel panel = PanelStorageService.DeserializePanelFromXData(rb, out pt);
                                if (panel != null && panel.Loads != null && panel.Loads.Count > 0)
                                {
                                    PanelStorageService.SavePanelToNod(db, panel);
                                    return panel;
                                }
                            }
                        }
                    }

                    // 2c. Fallback tái tạo từ Text/MText trong Group
                    ElectricalPanel parsed = ParsePanelFromGroupEntities(panelName, grp, tr);
                    if (parsed != null && parsed.Loads != null && parsed.Loads.Count > 0)
                    {
                        PanelStorageService.SanitizePanel(parsed);
                        return parsed;
                    }
                }
            }

            // 2.5. Nếu trong bộ nhớ phiên làm việc đã có sẵn tủ này với cấu hình đầy đủ thì giữ nguyên (không dùng bộ quét chữ dự phòng tránh nhân bản dòng)
            ElectricalPanel memPanel = PanelStorageService.GetPanelByName(panelName);
            if (memPanel != null && memPanel.Loads != null && memPanel.Loads.Count > 0)
            {
                return memPanel;
            }

            // 3. Fallback: Quét trực tiếp ModelSpace của bản vẽ DWG để tái tạo Panel từ sơ đồ
            try
            {
                ElectricalPanel parsedFromMs = ParsePanelFromModelSpace(panelName, tr, db);
                if (parsedFromMs != null && parsedFromMs.Loads != null && parsedFromMs.Loads.Count > 0)
                {
                    PanelStorageService.SanitizePanel(parsedFromMs);
                    PanelStorageService.SavePanelToNod(db, parsedFromMs);
                    return parsedFromMs;
                }
            }
            catch { }

            return null;
        }

        #region New Technical Features: ATS, Capacitor Bank, Front View, Title Block, Riser

        private void DrawCapacitorBankBranch(BlockTableRecord btr, Transaction tr, double cx, double busY, double cabBot, double kvar, int steps)

        {

            double cbY = cabBot + 38.0;

            double kmY = cabBot + 24.0;

            double capY = cabBot + 9.0;

            // Dây từ thanh cái xuống CB tụ bù

            AddLine(btr, tr, new Point3d(cx, busY, 0), new Point3d(cx, cbY + 4.0, 0), LayerSchematic, 7);

            // Aptomat bảo vệ tụ bù

            AddRectangle(btr, tr, new Point3d(cx - 2.5, cbY + 4.0, 0), new Point3d(cx + 2.5, cbY - 4.0, 0), LayerSchematic, 7);

            AddLine(btr, tr, new Point3d(cx - 2.5, cbY - 4.0, 0), new Point3d(cx + 2.5, cbY + 4.0, 0), LayerSchematic, 7);

            AddText(btr, tr, "MCCB 3P", new Point3d(cx - 3.0, cbY, 0), 1.5, AttachmentPoint.MiddleRight, LayerText, 0);

            // Dây từ CB xuống Contactor

            AddLine(btr, tr, new Point3d(cx, cbY - 4.0, 0), new Point3d(cx, kmY + 3.0, 0), LayerSchematic, 7);

            // Contactor KM

            AddRectangle(btr, tr, new Point3d(cx - 2.5, kmY + 3.0, 0), new Point3d(cx + 2.5, kmY - 3.0, 0), LayerSchematic, 7);

            AddText(btr, tr, "KM", new Point3d(cx, kmY, 0), 1.5, AttachmentPoint.MiddleCenter, LayerText, 0);

            // Dây xuống khối tụ bù

            AddLine(btr, tr, new Point3d(cx, kmY - 3.0, 0), new Point3d(cx, capY + 3.5, 0), LayerSchematic, 7);

            // Khối tụ bù màu Cyan

            AddRectangle(btr, tr, new Point3d(cx - 6.0, capY + 3.5, 0), new Point3d(cx + 6.0, capY - 3.5, 0), LayerMetering, 4);

            AddText(btr, tr, string.Format("T\u1EE4 B\u00D9 {0} kVAR", kvar), new Point3d(cx, capY + 1.0, 0), 1.4, AttachmentPoint.MiddleCenter, LayerMetering, 0, 4);

            AddText(btr, tr, string.Format("({0} C\u1EA4P B\u00D9)", steps), new Point3d(cx, capY - 1.5, 0), 1.2, AttachmentPoint.MiddleCenter, LayerText, 0);

        }

        private void DrawDualAtsIncomer(BlockTableRecord btr, Transaction tr, double incomingX, double incomingTop, double topBranchY, Point3d worldMccbTop, ElectricalPanel panel)

        {

            double src1X = incomingX - 9.0;

            double src2X = incomingX + 9.0;

            double atsTopY = topBranchY + 14.0;

            double atsBotY = topBranchY + 2.0;

            // Nguồn 1 EVN

            DrawIncomingArrow(btr, tr, new Point3d(src1X, incomingTop, 0));

            AddText(btr, tr, "NGU\u1ED2N 1: L\u01AF\u1EDAI EVN", new Point3d(src1X, incomingTop + 6.0, 0), 2.2, AttachmentPoint.BottomCenter, LayerText, 0);

            AddLine(btr, tr, new Point3d(src1X, incomingTop, 0), new Point3d(src1X, atsTopY, 0), LayerSchematic, 7);

            // Nguồn 2 GEN

            DrawIncomingArrow(btr, tr, new Point3d(src2X, incomingTop, 0));

            AddText(btr, tr, "NGU\u1ED2N 2: M\u00C1Y PH\u00C1T (GEN)", new Point3d(src2X, incomingTop + 6.0, 0), 2.2, AttachmentPoint.BottomCenter, LayerText, 0);

            AddLine(btr, tr, new Point3d(src2X, incomingTop, 0), new Point3d(src2X, atsTopY, 0), LayerSchematic, 7);

            // ATS Box

            AddRectangle(btr, tr, new Point3d(incomingX - 13.0, atsTopY, 0), new Point3d(incomingX + 13.0, atsBotY, 0), LayerMetering, 4);

            AddText(btr, tr, "B\u1ED8 CHUY\u1EC2N NGU\u1ED2N T\u1EF0 \u0110\u1ED8NG ATS", new Point3d(incomingX, (atsTopY + atsBotY) / 2.0 + 1.5, 0), 2.0, AttachmentPoint.MiddleCenter, LayerMetering, 0, 4);

            AddText(btr, tr, "(AUTOMATIC TRANSFER SWITCH)", new Point3d(incomingX, (atsTopY + atsBotY) / 2.0 - 1.5, 0), 1.5, AttachmentPoint.MiddleCenter, LayerText, 0);

            // Dây ngõ ra từ ATS xuống cực trên MCCB Tổng

            AddLine(btr, tr, new Point3d(incomingX, atsBotY, 0), worldMccbTop, LayerSchematic, 7);

        }

        private void DrawDualInterlockIncomer(BlockTableRecord btr, Transaction tr, double incomingX, double incomingTop, double topBranchY, Point3d worldMccbTop, ElectricalPanel panel, DrawingParameters p)

        {

            double src1X = incomingX - 8.0;

            double src2X = incomingX + 8.0;

            double cbY = worldMccbTop.Y + 4.0;

            // Nguồn 1 EVN (Tương tác tự do)
            DrawIncomingArrow(btr, tr, new Point3d(src1X, incomingTop, 0));
            AddText(btr, tr, "NGU\u1ED2N 1 (EVN)", new Point3d(src1X, incomingTop + 5.0, 0), 2.0, AttachmentPoint.BottomCenter, LayerText, 0);

            SldInteractiveItem evnCustom = (p != null) ? p.FindCustomItem("INTERLOCK_CB_EVN") : null;
            double evnCadOffX = 0, evnCadOffY = 0, evnScale = 1.0;
            if (evnCustom != null && !evnCustom.IsDeleted)
            {
                evnCadOffX = evnCustom.OffsetX / 2.8;
                evnCadOffY = -evnCustom.OffsetY / 2.8;
                evnScale = evnCustom.Scale;
            }
            Point3d actualEvnPt = new Point3d(src1X + evnCadOffX, cbY + evnCadOffY, 0);

            AddOrthogonalWire(btr, tr, new Point3d(src1X, incomingTop, 0), new Point3d(actualEvnPt.X, actualEvnPt.Y + 4.0 * evnScale, 0), LayerSchematic, 7);
            AddRectangle(btr, tr, new Point3d(actualEvnPt.X - 2.5 * evnScale, actualEvnPt.Y + 4.0 * evnScale, 0), new Point3d(actualEvnPt.X + 2.5 * evnScale, actualEvnPt.Y - 4.0 * evnScale, 0), LayerSchematic, 7);
            AddLine(btr, tr, new Point3d(actualEvnPt.X - 2.5 * evnScale, actualEvnPt.Y - 4.0 * evnScale, 0), new Point3d(actualEvnPt.X + 2.5 * evnScale, actualEvnPt.Y + 4.0 * evnScale, 0), LayerSchematic, 7);

            // Nguồn 2 GEN (Tương tác tự do)
            DrawIncomingArrow(btr, tr, new Point3d(src2X, incomingTop, 0));
            AddText(btr, tr, "NGU\u1ED2N 2 (M\u00C1Y PH\u00C1T)", new Point3d(src2X, incomingTop + 5.0, 0), 2.0, AttachmentPoint.BottomCenter, LayerText, 0);

            SldInteractiveItem genCustom = (p != null) ? p.FindCustomItem("INTERLOCK_CB_GEN") : null;
            double genCadOffX = 0, genCadOffY = 0, genScale = 1.0;
            if (genCustom != null && !genCustom.IsDeleted)
            {
                genCadOffX = genCustom.OffsetX / 2.8;
                genCadOffY = -genCustom.OffsetY / 2.8;
                genScale = genCustom.Scale;
            }
            Point3d actualGenPt = new Point3d(src2X + genCadOffX, cbY + genCadOffY, 0);

            AddOrthogonalWire(btr, tr, new Point3d(src2X, incomingTop, 0), new Point3d(actualGenPt.X, actualGenPt.Y + 4.0 * genScale, 0), LayerSchematic, 7);
            AddRectangle(btr, tr, new Point3d(actualGenPt.X - 2.5 * genScale, actualGenPt.Y + 4.0 * genScale, 0), new Point3d(actualGenPt.X + 2.5 * genScale, actualGenPt.Y - 4.0 * genScale, 0), LayerSchematic, 7);
            AddLine(btr, tr, new Point3d(actualGenPt.X - 2.5 * genScale, actualGenPt.Y - 4.0 * genScale, 0), new Point3d(actualGenPt.X + 2.5 * genScale, actualGenPt.Y + 4.0 * genScale, 0), LayerSchematic, 7);

            // Khóa liên động

            AddLine(btr, tr, new Point3d(src1X + 2.5, cbY, 0), new Point3d(src2X - 2.5, cbY, 0), LayerControl, 3);

            AddText(btr, tr, "INTERLOCK", new Point3d(incomingX, cbY + 2.0, 0), 1.5, AttachmentPoint.MiddleCenter, LayerControl, 0, 3);

            // Gộp 2 đầu ra xuống

            double joinY = cbY - 9.0;

            AddLine(btr, tr, new Point3d(src1X, cbY - 4.0, 0), new Point3d(src1X, joinY, 0), LayerSchematic, 7);

            AddLine(btr, tr, new Point3d(src2X, cbY - 4.0, 0), new Point3d(src2X, joinY, 0), LayerSchematic, 7);

            AddLine(btr, tr, new Point3d(src1X, joinY, 0), new Point3d(src2X, joinY, 0), LayerSchematic, 7);

            AddCircle(btr, tr, new Point3d(incomingX, joinY, 0), 0.7, LayerSchematic);

            AddLine(btr, tr, new Point3d(incomingX, joinY, 0), worldMccbTop, LayerSchematic, 7);

        }

                public static string FindTitleBlockDwgPath()

        {

            string p1 = @"C:\Users\ADMIN\Desktop\HT - Khung ten A3-HE DIEN.dwg";

            if (System.IO.File.Exists(p1)) return p1;

            string p2 = @"C:\Users\ADMIN\AppData\Roaming\Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Windows\HT_Khung_ten_A3_HE_DIEN.dwg";

            if (System.IO.File.Exists(p2)) return p2;

            string p3 = @"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\TaiAiAddin.bundle\Contents\Windows\HT_Khung_ten_A3_HE_DIEN.dwg";

            if (System.IO.File.Exists(p3)) return p3;

            string p4 = @"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\Thu Viện\Điện\HT - Khung ten A3-HE DIEN.dwg";

            if (System.IO.File.Exists(p4)) return p4;

            return null;

        }

        private void InsertTitleBlockA3(Database db, BlockTableRecord btr, Transaction tr, Point3d insertPt, double scale, DrawingParameters p, ElectricalPanel panel, string drawingTitle, string sheetNo)

        {

            string blockName = "HT_KHUNG_TEN_A3_HE_DIEN";

            ObjectId blockId = ObjectId.Null;

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);

            if (bt.Has(blockName))

            {

                blockId = bt[blockName];

            }

            else

            {

                string dwgPath = FindTitleBlockDwgPath();

                if (!string.IsNullOrEmpty(dwgPath) && System.IO.File.Exists(dwgPath))

                {

                    try

                    {

                        using (Database sourceDb = new Database(false, true))

                        {

                            sourceDb.ReadDwgFile(dwgPath, System.IO.FileShare.ReadWrite, true, "");

                            blockId = db.Insert(blockName, sourceDb, true);

                        }

                    }

                    catch (Exception)

                    {

                        blockId = ObjectId.Null;

                    }

                }

            }

            if (!blockId.IsNull)

            {

                BlockReference br = new BlockReference(insertPt, blockId);

                br.ScaleFactors = new Scale3d(scale, scale, 1.0);

                br.Layer = LayerBorder;

                btr.AppendEntity(br);

                tr.AddNewlyCreatedDBObject(br, true);

                _currentCabinetEntities.Add(br.ObjectId);

                double s = scale;

                double ox = insertPt.X;

                double oy = insertPt.Y;

                string proj = !string.IsNullOrEmpty(p.ProjectName) ? p.ProjectName : "CÔNG TRÌNH CƠ ĐIỆN TÒA NHÀ & NHÀ XƯỞNG";

                AddText(btr, tr, proj, new Point3d(ox + 388.5 * s, oy + 53.0 * s, 0), 2.2 * s, AttachmentPoint.MiddleCenter, LayerText, 0);

                string title = !string.IsNullOrEmpty(drawingTitle) ? drawingTitle : (!string.IsNullOrEmpty(p.DrawingTitle) ? p.DrawingTitle : "SƠ ĐỒ NGUYÊN LÝ TỦ ĐIỆN");

                AddText(btr, tr, title, new Point3d(ox + 388.5 * s, oy + 35.0 * s, 0), 2.4 * s, AttachmentPoint.MiddleCenter, LayerText, 0);

                AddText(btr, tr, string.Format("TỦ ĐIỆN: {0}", panel.PanelName), new Point3d(ox + 388.5 * s, oy + 43.5 * s, 0), 1.9 * s, AttachmentPoint.MiddleCenter, LayerText, 0);

                string drawnBy = !string.IsNullOrEmpty(p.DrawnBy) ? p.DrawnBy : "NGUYỄN TẤN TÀI";

                AddText(btr, tr, drawnBy, new Point3d(ox + 377.5 * s, oy + 64.5 * s, 0), 1.6 * s, AttachmentPoint.MiddleLeft, LayerText, 0);

                string desBy = !string.IsNullOrEmpty(p.DesignerName) ? p.DesignerName : "NTT TOOLS";

                AddText(btr, tr, desBy, new Point3d(ox + 377.5 * s, oy + 69.5 * s, 0), 1.6 * s, AttachmentPoint.MiddleLeft, LayerText, 0);

                string chkBy = !string.IsNullOrEmpty(p.CheckedBy) ? p.CheckedBy : "CAO VĂN SIÊU";

                AddText(btr, tr, chkBy, new Point3d(ox + 377.5 * s, oy + 74.4 * s, 0), 1.6 * s, AttachmentPoint.MiddleLeft, LayerText, 0);

                string appBy = !string.IsNullOrEmpty(p.ApprovedBy) ? p.ApprovedBy : "DƯƠNG CAO SƠN";

                AddText(btr, tr, appBy, new Point3d(ox + 377.5 * s, oy + 79.4 * s, 0), 1.6 * s, AttachmentPoint.MiddleLeft, LayerText, 0);

                string sc = !string.IsNullOrEmpty(p.DrawingScale) ? p.DrawingScale : (s > 1.05 ? string.Format("1:{0:0}", s * 25.0) : "1:25");

                AddText(btr, tr, sc, new Point3d(ox + 372.0 * s, oy + 8.7 * s, 0), 1.6 * s, AttachmentPoint.MiddleCenter, LayerText, 0);

                string dwgNo = !string.IsNullOrEmpty(sheetNo) ? sheetNo : (!string.IsNullOrEmpty(p.DrawingNumber) ? p.DrawingNumber : "EL-01");

                AddText(btr, tr, dwgNo, new Point3d(ox + 372.0 * s, oy + 13.7 * s, 0), 1.8 * s, AttachmentPoint.MiddleCenter, LayerText, 0);

                AddText(btr, tr, DateTime.Now.ToString("dd/MM/yyyy"), new Point3d(ox + 372.5 * s, oy + 191.1 * s, 0), 1.5 * s, AttachmentPoint.MiddleCenter, LayerText, 0);

                string rev = !string.IsNullOrEmpty(p.Revision) ? p.Revision : "00";

                AddText(btr, tr, rev, new Point3d(ox + 406.6 * s, oy + 13.7 * s, 0), 1.6 * s, AttachmentPoint.MiddleCenter, LayerText, 0);

            }

            else

            {

                DrawFallbackTitleBlock(btr, tr, insertPt, scale, p, panel, drawingTitle, sheetNo);

            }

        }

        private void DrawFallbackTitleBlock(BlockTableRecord btr, Transaction tr, Point3d insertPt, double scale, DrawingParameters p, ElectricalPanel panel, string drawingTitle, string sheetNo)

        {

            double w = 420.0 * scale;

            double h = 297.0 * scale;

            double x1 = insertPt.X;

            double y1 = insertPt.Y;

            double x2 = x1 + w;

            double y2 = y1 + h;

            AddRectangle(btr, tr, new Point3d(x1, y2, 0), new Point3d(x2, y1, 0), LayerBorder, 7);

            AddRectangle(btr, tr, new Point3d(x1 + 10.0 * scale, y2 - 5.0 * scale, 0), new Point3d(x2 - 5.0 * scale, y1 + 5.0 * scale, 0), LayerBorder, 7);

            double tbW = 95.0 * scale;

            double tbH = 36.0 * scale;

            double tbX1 = x2 - 5.0 * scale - tbW;

            double tbY1 = y1 + 5.0 * scale;

            AddRectangle(btr, tr, new Point3d(tbX1, tbY1 + tbH, 0), new Point3d(x2 - 5.0 * scale, tbY1, 0), LayerBorder, 7);

            AddText(btr, tr, "NTT TOOLS - MEP PRO", new Point3d(tbX1 + tbW / 2.0, tbY1 + tbH - 6.0 * scale, 0), 2.2 * scale, AttachmentPoint.MiddleCenter, LayerText, 0);

            AddText(btr, tr, string.Format("DỰ ÁN: {0}", p.ProjectName ?? "CÔNG TRÌNH MEP"), new Point3d(tbX1 + 4.0 * scale, tbY1 + tbH - 14.0 * scale, 0), 1.6 * scale, AttachmentPoint.MiddleLeft, LayerText, 0);

            AddText(btr, tr, string.Format("BẢN VẼ: {0}", drawingTitle ?? "SƠ ĐỒ NGUYÊN LÝ"), new Point3d(tbX1 + 4.0 * scale, tbY1 + tbH - 22.0 * scale, 0), 1.8 * scale, AttachmentPoint.MiddleLeft, LayerText, 0);

            AddText(btr, tr, string.Format("SỐ BV: {0}  |  TỶ LỆ: {1}", sheetNo ?? "EL-01", p.DrawingScale ?? "1:25"), new Point3d(tbX1 + 4.0 * scale, tbY1 + 5.0 * scale, 0), 1.5 * scale, AttachmentPoint.MiddleLeft, LayerText, 0);

        }

        private void DrawLegendTable(Database db, BlockTableRecord currentSpace, Transaction tr, Point3d tableOrigin, ElectricalPanel panel, DrawingParameters p, double scale)

        {

            string cleanName = panel.PanelName.Replace("-", "_").Replace(" ", "_");

            string blockName = "TAIAI_LEGEND_" + cleanName;

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);

            BlockTableRecord btrLegend;

            if (bt.Has(blockName))

            {

                btrLegend = (BlockTableRecord)tr.GetObject(bt[blockName], OpenMode.ForWrite);

                foreach (ObjectId id in btrLegend)

                {

                    DBObject obj = tr.GetObject(id, OpenMode.ForWrite);

                    obj.Erase();

                }

            }

            else

            {

                btrLegend = new BlockTableRecord();

                btrLegend.Name = blockName;

                btrLegend.Origin = Point3d.Origin;

                bt.Add(btrLegend);

                tr.AddNewlyCreatedDBObject(btrLegend, true);

            }

            // Tọa độ gốc bên trong Block: (0,0) là góc trên bên trái

            double ox = 0.0;

            double topY = 0.0;

            double s = Math.Max(0.85, Math.Min(1.3, scale));

            double tblW = 98.0 * s;

            double col1W = 20.0 * s;

            double col2W = 28.0 * s;

            double col3W = tblW - col1W - col2W;

            double x0 = ox;

            double x1 = x0 + col1W;

            double x2 = x1 + col2W;

            double x3 = x0 + tblW;

            double rowH = 7.5 * s;

            double titleH = 7.0 * s;

            double hdrH = 5.5 * s;

            bool has1P = false;

            bool hasDol = false;

            bool hasStarDelta = false;

            bool hasVfd = false;

            bool hasSs = false;

            bool hasHoa = false;

            bool hasFsPs = false;

            bool hasRccb = false;

            if (panel.Loads != null)

            {

                foreach (ElectricalLoad ld in panel.Loads)

                {

                    if (ld.Phase == PhaseType.SinglePhase) has1P = true;

                    if (ld.Starter == StarterType.DOL || ld.HasDol) hasDol = true;

                    if (ld.Starter == StarterType.StarDelta) hasStarDelta = true;

                    if (ld.Starter == StarterType.VFD) hasVfd = true;

                    if (ld.Starter == StarterType.SoftStarter) hasSs = true;

                    if (ld.Control == ControlMode.AutoManual) hasHoa = true;

                    if (ld.Control == ControlMode.FloatSwitch || ld.Control == ControlMode.PressureSwitch) hasFsPs = true;

                    if (!string.IsNullOrEmpty(ld.BreakerSpec) && (ld.BreakerSpec.ToUpper().Contains("RCCB") || ld.BreakerSpec.ToUpper().Contains("RCBO"))) hasRccb = true;

                }

            }

            var items = new List<Tuple<string, string, string, Action<double, double>>>();

            items.Add(new Tuple<string, string, string, Action<double, double>>(

                "MCCB",

                "Aptomat khối (MCCB 3P)",

                "Đóng cắt, bảo vệ quá tải & ngắn mạch nguồn tổng.",

                (cx, cy) => {

                    AddCircle(btrLegend, tr, new Point3d(cx, cy + 2.2 * s, 0), 0.6 * s, LayerSchematic, 0, false);

                    AddCircle(btrLegend, tr, new Point3d(cx, cy - 2.2 * s, 0), 0.6 * s, LayerSchematic, 0, false);

                    AddLine(btrLegend, tr, new Point3d(cx, cy + 1.6 * s, 0), new Point3d(cx + 2.0 * s, cy - 1.6 * s, 0), LayerSchematic, 7, false);

                }

            ));

            if (has1P)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "MCB",

                    "Aptomat tép (MCB 1P/3P)",

                    "Bảo vệ đóng ngắt lộ tải phân phối nhánh.",

                    (cx, cy) => {

                        AddCircle(btrLegend, tr, new Point3d(cx, cy + 1.8 * s, 0), 0.5 * s, LayerLoad1P, 3, false);

                        AddCircle(btrLegend, tr, new Point3d(cx, cy - 1.8 * s, 0), 0.5 * s, LayerLoad1P, 3, false);

                        AddLine(btrLegend, tr, new Point3d(cx, cy + 1.6 * s, 0), new Point3d(cx + 1.8 * s, cy - 1.6 * s, 0), LayerLoad1P, 3, false);

                    }

                ));

            }

            if (hasRccb)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "RCCB/RCBO",

                    "Aptomat chống rò (30mA)",

                    "Bảo vệ chống dòng rò đất (30mA), quá tải & ngắn mạch.",

                    (cx, cy) => {

                        AddCircle(btrLegend, tr, new Point3d(cx, cy + 1.8 * s, 0), 0.5 * s, LayerSchematic, 30, false);

                        AddCircle(btrLegend, tr, new Point3d(cx, cy - 1.8 * s, 0), 0.5 * s, LayerSchematic, 30, false);

                        AddLine(btrLegend, tr, new Point3d(cx, cy + 1.6 * s, 0), new Point3d(cx + 1.8 * s, cy - 1.6 * s, 0), LayerSchematic, 30, false);

                        AddText(btrLegend, tr, "\u0394I", new Point3d(cx + 2.4 * s, cy, 0), 1.2 * s, AttachmentPoint.MiddleLeft, LayerText, 0, 30, false);

                    }

                ));

            }

            if (hasDol)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "DOL",

                    "Khởi động trực tiếp (DOL)",

                    "Cụm Contactor + Rơ le nhiệt bảo vệ động cơ.",

                    (cx, cy) => {

                        AddRectangle(btrLegend, tr, new Point3d(cx - 5.5 * s, cy + 2.5 * s, 0), new Point3d(cx + 5.5 * s, cy - 2.5 * s, 0), LayerSchematic, 1, false);

                        AddText(btrLegend, tr, "DOL", new Point3d(cx, cy, 0), 1.6 * s, AttachmentPoint.MiddleCenter, LayerSchematic, 0, 1, false);

                    }

                ));

            }

            if (hasStarDelta)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "Y - Δ",

                    "Khởi động Sao - Tam giác",

                    "Giảm dòng khởi động động cơ công suất lớn.",

                    (cx, cy) => {

                        AddRectangle(btrLegend, tr, new Point3d(cx - 6.0 * s, cy + 2.5 * s, 0), new Point3d(cx + 6.0 * s, cy - 2.5 * s, 0), LayerSchematic, 1, false);

                        AddText(btrLegend, tr, "Y-Δ", new Point3d(cx, cy, 0), 1.5 * s, AttachmentPoint.MiddleCenter, LayerSchematic, 0, 1, false);

                    }

                ));

            }

            if (hasVfd)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "VFD",

                    "Biến tần (Inverter/VFD)",

                    "Điều khiển vô cấp tốc độ động cơ theo tải.",

                    (cx, cy) => {

                        AddRectangle(btrLegend, tr, new Point3d(cx - 5.5 * s, cy + 2.5 * s, 0), new Point3d(cx + 5.5 * s, cy - 2.5 * s, 0), LayerSchematic, 6, false);

                        AddText(btrLegend, tr, "VFD", new Point3d(cx, cy, 0), 1.5 * s, AttachmentPoint.MiddleCenter, LayerSchematic, 0, 6, false);

                    }

                ));

            }

            if (hasSs)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "SS",

                    "Khởi động mềm (Soft Starter)",

                    "Tăng áp dần đều tránh sụt áp lưới và búa nước.",

                    (cx, cy) => {

                        AddRectangle(btrLegend, tr, new Point3d(cx - 5.5 * s, cy + 2.5 * s, 0), new Point3d(cx + 5.5 * s, cy - 2.5 * s, 0), LayerSchematic, 2, false);

                        AddText(btrLegend, tr, "SS", new Point3d(cx, cy, 0), 1.5 * s, AttachmentPoint.MiddleCenter, LayerSchematic, 0, 2, false);

                    }

                ));

            }

            if (p.IncludeFuse)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "FUSE",

                    "Cầu chì đo lường (3x2A)",

                    "Bảo vệ mạch đo lường và tín hiệu đèn báo.",

                    (cx, cy) => {

                        AddRectangle(btrLegend, tr, new Point3d(cx - 4.5 * s, cy + 1.8 * s, 0), new Point3d(cx + 4.5 * s, cy - 1.8 * s, 0), LayerMetering, 4, false);

                        AddLine(btrLegend, tr, new Point3d(cx - 5.0 * s, cy, 0), new Point3d(cx + 5.0 * s, cy, 0), LayerMetering, 4, false);

                    }

                ));

            }

            if (p.IncludeLamps)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "ĐÈN BÁO",

                    "Đèn báo pha R-Y-B",

                    "Chỉ thị có điện trên các pha thanh cái chính.",

                    (cx, cy) => {

                        AddCircle(btrLegend, tr, new Point3d(cx - 3.2 * s, cy, 0), 1.1 * s, LayerSchematic, 1, false);

                        AddCircle(btrLegend, tr, new Point3d(cx, cy, 0), 1.1 * s, LayerSchematic, 2, false);

                        AddCircle(btrLegend, tr, new Point3d(cx + 3.2 * s, cy, 0), 1.1 * s, LayerSchematic, 5, false);

                    }

                ));

            }

            if (p.IncludeMct)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "3xMCT",

                    "Biến dòng đo lường (CT)",

                    "Biến đổi dòng sơ cấp sang 5A cho đồng hồ đo.",

                    (cx, cy) => {

                        AddCircle(btrLegend, tr, new Point3d(cx - 2.2 * s, cy, 0), 1.4 * s, LayerSchematic, 0, false);

                        AddCircle(btrLegend, tr, new Point3d(cx, cy, 0), 1.4 * s, LayerSchematic, 0, false);

                        AddCircle(btrLegend, tr, new Point3d(cx + 2.2 * s, cy, 0), 1.4 * s, LayerSchematic, 0, false);

                    }

                ));

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "PM",

                    "Đồng hồ đa năng (Digital PM)",

                    "Đo và hiển thị V, A, kW, kVA, kWh, cosφ.",

                    (cx, cy) => {

                        AddRectangle(btrLegend, tr, new Point3d(cx - 4.5 * s, cy + 2.2 * s, 0), new Point3d(cx + 4.5 * s, cy - 2.2 * s, 0), LayerMetering, 4, false);

                        AddText(btrLegend, tr, "PM", new Point3d(cx, cy, 0), 1.4 * s, AttachmentPoint.MiddleCenter, LayerMetering, 0, 4, false);

                    }

                ));

            }

            if (p.IncludeRelay)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "RELAY",

                    "Rơ-le bảo vệ số",

                    "Bảo vệ quá áp, thấp áp, chạm đất, quá dòng.",

                    (cx, cy) => {

                        AddRectangle(btrLegend, tr, new Point3d(cx - 5.5 * s, cy + 2.2 * s, 0), new Point3d(cx + 5.5 * s, cy - 2.2 * s, 0), LayerControl, 3, false);

                        AddText(btrLegend, tr, "OV/UV", new Point3d(cx, cy, 0), 1.2 * s, AttachmentPoint.MiddleCenter, LayerControl, 0, 3, false);

                    }

                ));

            }

            if (p.IncludeSpd)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "SPD",

                    "Chống sét lan truyền",

                    "Triệt tiêu xung quá điện áp đột biến.",

                    (cx, cy) => {

                        AddRectangle(btrLegend, tr, new Point3d(cx - 5.0 * s, cy + 2.0 * s, 0), new Point3d(cx + 5.0 * s, cy - 2.0 * s, 0), LayerControl, 6, false);

                        AddText(btrLegend, tr, "SPD", new Point3d(cx, cy, 0), 1.3 * s, AttachmentPoint.MiddleCenter, LayerControl, 0, 6, false);

                    }

                ));

            }

            if (panel.HasCapacitorBank)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "TỤ BÙ",

                    "Tụ bù công suất phản kháng",

                    "Tự động bù cosφ >= 0.95, giảm tiền phạt EVN.",

                    (cx, cy) => {

                        AddLine(btrLegend, tr, new Point3d(cx - 3.0 * s, cy + 2.0 * s, 0), new Point3d(cx - 3.0 * s, cy - 2.0 * s, 0), LayerSchematic, 5, false);

                        AddLine(btrLegend, tr, new Point3d(cx - 1.5 * s, cy + 2.0 * s, 0), new Point3d(cx - 1.5 * s, cy - 2.0 * s, 0), LayerSchematic, 5, false);

                        AddLine(btrLegend, tr, new Point3d(cx + 1.5 * s, cy + 2.0 * s, 0), new Point3d(cx + 1.5 * s, cy - 2.0 * s, 0), LayerSchematic, 5, false);

                        AddLine(btrLegend, tr, new Point3d(cx + 3.0 * s, cy + 2.0 * s, 0), new Point3d(cx + 3.0 * s, cy - 2.0 * s, 0), LayerSchematic, 5, false);

                    }

                ));

            }

            if (hasHoa)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "A-O-M",

                    "Chuyển mạch 3 vị trí (A-O-M)",

                    "Lựa chọn chế độ điều khiển Tay - Dừng - Tự động.",

                    (cx, cy) => {

                        AddRectangle(btrLegend, tr, new Point3d(cx - 5.0 * s, cy + 2.0 * s, 0), new Point3d(cx + 5.0 * s, cy - 2.0 * s, 0), LayerSchematic, 7, false);

                        AddText(btrLegend, tr, "A-O-M", new Point3d(cx, cy, 0), 1.0 * s, AttachmentPoint.MiddleCenter, LayerSchematic, 0, 7, false);

                    }

                ));

            }

            if (hasFsPs)

            {

                items.Add(new Tuple<string, string, string, Action<double, double>>(

                    "FS / PS",

                    "Tín hiệu cảm biến (Phao/Áp)",

                    "Tiếp điểm liên động phao báo mức hoặc áp suất.",

                    (cx, cy) => {

                        AddCircle(btrLegend, tr, new Point3d(cx, cy, 0), 1.8 * s, LayerControl, 3, false);

                        AddText(btrLegend, tr, "FS", new Point3d(cx, cy, 0), 1.3 * s, AttachmentPoint.MiddleCenter, LayerControl, 0, 3, false);

                    }

                ));

            }

            int nRows = items.Count;

            double totalH = titleH + hdrH + nRows * rowH;

            double botY = topY - totalH;

            AddRectangle(btrLegend, tr, new Point3d(x0, topY, 0), new Point3d(x3, botY, 0), LayerBorder, 7, false);

            AddLine(btrLegend, tr, new Point3d(x0, topY - titleH, 0), new Point3d(x3, topY - titleH, 0), LayerBorder, 7, false);

            AddText(btrLegend, tr, "BẢNG CHÚ THÍCH KÝ HIỆU (LEGEND)", new Point3d(x0 + tblW / 2.0, topY - titleH / 2.0, 0), 2.0 * s, AttachmentPoint.MiddleCenter, LayerText, 0, 4, false);

            double yHdr = topY - titleH - hdrH;

            AddLine(btrLegend, tr, new Point3d(x0, yHdr, 0), new Point3d(x3, yHdr, 0), LayerBorder, 7, false);

            AddLine(btrLegend, tr, new Point3d(x1, topY - titleH, 0), new Point3d(x1, botY, 0), LayerBorder, 7, false);

            AddLine(btrLegend, tr, new Point3d(x2, topY - titleH, 0), new Point3d(x2, botY, 0), LayerBorder, 7, false);

            AddText(btrLegend, tr, "KÝ HIỆU", new Point3d((x0 + x1) / 2.0, topY - titleH - hdrH / 2.0, 0), 1.5 * s, AttachmentPoint.MiddleCenter, LayerText, 0, 0, false);

            AddText(btrLegend, tr, "THIẾT BỊ", new Point3d((x1 + x2) / 2.0, topY - titleH - hdrH / 2.0, 0), 1.5 * s, AttachmentPoint.MiddleCenter, LayerText, 0, 0, false);

            AddText(btrLegend, tr, "CHỨC NĂNG KỸ THUẬT", new Point3d((x2 + x3) / 2.0, topY - titleH - hdrH / 2.0, 0), 1.5 * s, AttachmentPoint.MiddleCenter, LayerText, 0, 0, false);

            for (int r = 0; r < nRows; r++)

            {

                double rowTop = yHdr - r * rowH;

                double rowBot = rowTop - rowH;

                double midY = (rowTop + rowBot) / 2.0;

                if (r < nRows - 1)

                {

                    AddLine(btrLegend, tr, new Point3d(x0, rowBot, 0), new Point3d(x3, rowBot, 0), LayerBorder, 8, false);

                }

                var item = items[r];

                item.Item4((x0 + x1) / 2.0, midY);

                AddText(btrLegend, tr, item.Item1, new Point3d(x1 + 2.0 * s, midY + 1.2 * s, 0), 1.5 * s, AttachmentPoint.MiddleLeft, LayerText, 0, 0, false);

                AddText(btrLegend, tr, item.Item2, new Point3d(x1 + 2.0 * s, midY - 1.2 * s, 0), 1.2 * s, AttachmentPoint.MiddleLeft, LayerText, 0, 8, false);

                AddText(btrLegend, tr, item.Item3, new Point3d(x2 + 2.0 * s, midY, 0), 1.2 * s, AttachmentPoint.MiddleLeft, LayerText, 0, 0, false);

            }

            // Chèn BlockReference vào ModelSpace tại vị trí tableOrigin

            // Đối tượng Block này cho phép người dùng click chọn 1 lần và kéo di chuyển (grip drag) tự do trên CAD

            BlockReference brLegend = new BlockReference(tableOrigin, btrLegend.Id);

            brLegend.Layer = LayerBorder;

            currentSpace.AppendEntity(brLegend);

            tr.AddNewlyCreatedDBObject(brLegend, true);

            _currentCabinetEntities.Add(brLegend.ObjectId);

        }

        private void DrawFrontViewEnclosureSheet(Database db, BlockTableRecord btr, Transaction tr, Point3d origin, double scale, DrawingParameters p, ElectricalPanel panel)

        {

            if (p.IncludeTitleBlock)

            {

                InsertTitleBlockA3(db, btr, tr, origin, scale, p, panel, 

                    "MẶT NGOÀI & KÍCH THƯỚC VỎ TỦ ĐIỆN " + panel.PanelName, 

                    !string.IsNullOrEmpty(p.DrawingNumber) ? (p.DrawingNumber + "-02") : "EL-02");

            }

            double s = scale;

            double sheetCenterX = origin.X + 175.0 * s;

            double sheetCenterY = origin.Y + 145.0 * s;

            ElectricalCalculator.EstimateEnclosureDimensions(panel);

            double estH = panel.EstimatedHeight > 0 ? panel.EstimatedHeight : 1400.0;

            double estW = panel.EstimatedWidth > 0 ? panel.EstimatedWidth : 800.0;

            double estD = panel.EstimatedDepth > 0 ? panel.EstimatedDepth : 350.0;

            double drawH = 150.0 * s;

            double drawW = Math.Max(75.0 * s, drawH * ((double)estW / Math.Max(1.0, (double)estH)));

            double cabX1 = sheetCenterX - drawW / 2.0 - 20.0 * s;

            double cabY1 = sheetCenterY - drawH / 2.0 + 5.0 * s;

            double cabX2 = cabX1 + drawW;

            double cabY2 = cabY1 + drawH;

            double plinthH = 10.0 * s;

            AddRectangle(btr, tr, new Point3d(cabX1 + 2.0 * s, cabY1, 0), new Point3d(cabX2 - 2.0 * s, cabY1 - plinthH, 0), LayerBorder, 8);

            AddText(btr, tr, "CHÂN ĐẾ TỦ (PLINTH 100mm)", new Point3d((cabX1 + cabX2) / 2.0, cabY1 - plinthH / 2.0, 0), 1.6 * s, AttachmentPoint.MiddleCenter, LayerText, 0);

            AddRectangle(btr, tr, new Point3d(cabX1, cabY2, 0), new Point3d(cabX2, cabY1, 0), LayerBorder, 7);

            double doorMargin = 4.0 * s;

            double dX1 = cabX1 + doorMargin;

            double dY1 = cabY1 + doorMargin;

            double dX2 = cabX2 - doorMargin;

            double dY2 = cabY2 - doorMargin;

            AddRectangle(btr, tr, new Point3d(dX1, dY2, 0), new Point3d(dX2, dY1, 0), LayerBorder, 8);

            for (int hg = 0; hg < 3; hg++)

            {

                double hgY = dY1 + (hg + 0.5) * (dY2 - dY1) / 3.0;

                AddRectangle(btr, tr, new Point3d(cabX1, hgY + 3.0 * s, 0), new Point3d(cabX1 + 2.5 * s, hgY - 3.0 * s, 0), LayerSchematic, 7);

            }

            double doorMidX = (dX1 + dX2) / 2.0;

            double lampY = dY2 - 18.0 * s;

            double lampSpacing = 16.0 * s;

            AddCircle(btr, tr, new Point3d(doorMidX - lampSpacing, lampY, 0), 2.5 * s, LayerLoad3P, 1);

            AddText(btr, tr, "R", new Point3d(doorMidX - lampSpacing, lampY - 4.5 * s, 0), 1.8 * s, AttachmentPoint.MiddleCenter, LayerLoad3P, 0, 1);

            AddCircle(btr, tr, new Point3d(doorMidX, lampY, 0), 2.5 * s, LayerControl, 2);

            AddText(btr, tr, "Y", new Point3d(doorMidX, lampY - 4.5 * s, 0), 1.8 * s, AttachmentPoint.MiddleCenter, LayerControl, 0, 2);

            AddCircle(btr, tr, new Point3d(doorMidX + lampSpacing, lampY, 0), 2.5 * s, LayerLoad1P, 3);

            AddText(btr, tr, "B", new Point3d(doorMidX + lampSpacing, lampY - 4.5 * s, 0), 1.8 * s, AttachmentPoint.MiddleCenter, LayerLoad1P, 0, 3);

            double pmY = lampY - 26.0 * s;

            double pmW = 22.0 * s;

            double pmH = 20.0 * s;

            AddRectangle(btr, tr, new Point3d(doorMidX - pmW / 2.0, pmY + pmH / 2.0, 0), new Point3d(doorMidX + pmW / 2.0, pmY - pmH / 2.0, 0), LayerMetering, 4);

            AddText(btr, tr, "ĐỒNG HỒ ĐA NĂNG PM", new Point3d(doorMidX, pmY + 3.0 * s, 0), 1.8 * s, AttachmentPoint.MiddleCenter, LayerMetering, 0, 4);

            AddText(btr, tr, "MULTIFUNCTION METER", new Point3d(doorMidX, pmY - 3.0 * s, 0), 1.4 * s, AttachmentPoint.MiddleCenter, LayerMetering, 0, 4);

            double lockX = dX2 - 6.0 * s;

            double lockY = (dY1 + dY2) / 2.0;

            AddRectangle(btr, tr, new Point3d(lockX - 2.0 * s, lockY + 12.0 * s, 0), new Point3d(lockX + 2.0 * s, lockY - 12.0 * s, 0), LayerSchematic, 7);

            AddCircle(btr, tr, new Point3d(lockX, lockY - 5.0 * s, 0), 1.5 * s, LayerSchematic, 7);

            double louvY = dY1 + 18.0 * s;

            double louvW = 30.0 * s;

            for (int lv = -2; lv <= 2; lv++)

            {

                AddLine(btr, tr, new Point3d(doorMidX - louvW / 2.0, louvY + lv * 2.5 * s, 0), new Point3d(doorMidX + louvW / 2.0, louvY + lv * 2.5 * s, 0), LayerBorder, 8);

            }

            AddText(btr, tr, "CHỚP THÔNG GIÓ", new Point3d(doorMidX, louvY - 9.0 * s, 0), 1.4 * s, AttachmentPoint.MiddleCenter, LayerText, 0);

            double dimX = cabX2 + 15.0 * s;

            AddLine(btr, tr, new Point3d(cabX2 + 4.0 * s, cabY1 - plinthH, 0), new Point3d(dimX + 5.0 * s, cabY1 - plinthH, 0), LayerBorder, 8);

            AddLine(btr, tr, new Point3d(cabX2 + 4.0 * s, cabY2, 0), new Point3d(dimX + 5.0 * s, cabY2, 0), LayerBorder, 8);

            AddLine(btr, tr, new Point3d(dimX, cabY1 - plinthH, 0), new Point3d(dimX, cabY2, 0), LayerBorder, 7);

            AddText(btr, tr, string.Format("H = {0} mm", estH), new Point3d(dimX + 3.0 * s, (cabY1 - plinthH + cabY2) / 2.0, 0), 2.2 * s, AttachmentPoint.MiddleLeft, LayerText, 0);

            double dimY = cabY2 + 12.0 * s;

            AddLine(btr, tr, new Point3d(cabX1, cabY2 + 2.0 * s, 0), new Point3d(cabX1, dimY + 4.0 * s, 0), LayerBorder, 8);

            AddLine(btr, tr, new Point3d(cabX2, cabY2 + 2.0 * s, 0), new Point3d(cabX2, dimY + 4.0 * s, 0), LayerBorder, 8);

            AddLine(btr, tr, new Point3d(cabX1, dimY, 0), new Point3d(cabX2, dimY, 0), LayerBorder, 7);

            AddText(btr, tr, string.Format("W = {0} mm", estW), new Point3d((cabX1 + cabX2) / 2.0, dimY + 3.0 * s, 0), 2.2 * s, AttachmentPoint.BottomCenter, LayerText, 0);

            double specX = cabX2 + 45.0 * s;

            double specY = cabY2;

            double specW = 90.0 * s;

            double specH = 65.0 * s;

            AddRectangle(btr, tr, new Point3d(specX, specY, 0), new Point3d(specX + specW, specY - specH, 0), LayerBorder, 7);

            AddLine(btr, tr, new Point3d(specX, specY - 8.0 * s, 0), new Point3d(specX + specW, specY - 8.0 * s, 0), LayerBorder, 7);

            AddText(btr, tr, "BẢNG THÔNG SỐ KỸ THUẬT VỎ TỦ", new Point3d(specX + specW / 2.0, specY - 4.0 * s, 0), 1.8 * s, AttachmentPoint.MiddleCenter, LayerText, 0, 4);

            string[] specs = new string[] {

                string.Format("Kích thước: {0}x{1}x{2} mm (HxWxD)", estH, estW, estD),

                "Vật liệu: Thép tấm cán nguội dày 1.5 - 2.0 mm",

                "Bề mặt: Sơn tĩnh điện công nghiệp RAL 7035",

                "Cấp bảo vệ: IP43 (Trong nhà) / IP54 (Ngoài trời)",

                "Dạng ngăn cách: Form 2B / Form 3B - IEC 61439",

                "Chân đế: Thép hình U100 sơn đen chống rỉ",

                "Cánh tủ: Bản lề thép, góc mở 110 độ có khóa"

            };

            for (int sp = 0; sp < specs.Length; sp++)

            {

                double sy = specY - 14.0 * s - sp * 7.0 * s;

                AddText(btr, tr, specs[sp], new Point3d(specX + 3.0 * s, sy, 0), 1.5 * s, AttachmentPoint.MiddleLeft, LayerText, 0);

            }

        }

public bool DrawRiserDiagram(Document doc, List<ElectricalPanel> panels, Point3d origin)

        {

            if (doc == null || panels == null || panels.Count == 0) return false;

            Database db = doc.Database;

            Editor ed = doc.Editor;

            using (doc.LockDocument())

            using (Transaction tr = db.TransactionManager.StartTransaction())

            {

                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);

                EnsureLayer(db, tr, LayerBorder, 7);

                EnsureLayer(db, tr, LayerSchematic, 7);

                EnsureLayer(db, tr, LayerText, 7);

                EnsureLayer(db, tr, LayerLoad3P, 1);

                double rootX = origin.X;

                double rootY = origin.Y;

                // 1. Trạm biến áp MBA ở đỉnh

                double mbaW = 95.0;

                double mbaH = 22.0;

                AddRectangle(btr, tr, new Point3d(rootX - mbaW / 2.0, rootY + mbaH / 2.0, 0), new Point3d(rootX + mbaW / 2.0, rootY - mbaH / 2.0, 0), LayerBorder, 7);

                AddText(btr, tr, "TR\u1EA0M BI\u1EBEN \u00C1P (MBA) 1000kVA 22/0.4kV", new Point3d(rootX, rootY + 3.0, 0), 2.6, AttachmentPoint.MiddleCenter, LayerText, 0);

                AddText(btr, tr, "C\u1EA4P NGU\u1ED2N CH\u00CDNH TO\u00C0N C\u00D4NG TR\u00CCNH", new Point3d(rootX, rootY - 4.0, 0), 2.0, AttachmentPoint.MiddleCenter, LayerLoad3P, 0, 1);

                // Dây nguồn chính xuống các tủ

                double lineDownY = rootY - mbaH / 2.0;

                double panelRowY = lineDownY - 35.0;

                AddLine(btr, tr, new Point3d(rootX, lineDownY, 0), new Point3d(rootX, lineDownY - 15.0, 0), LayerSchematic, 7);

                int pCount = panels.Count;

                double colSpacing = 75.0;

                double totalW = (pCount - 1) * colSpacing;

                double startX = rootX - totalW / 2.0;

                // Thanh cái phân phối ngang

                AddLine(btr, tr, new Point3d(startX, lineDownY - 15.0, 0), new Point3d(startX + totalW, lineDownY - 15.0, 0), LayerSchematic, 7);

                for (int i = 0; i < pCount; i++)

                {

                    ElectricalPanel p = panels[i];

                    double px = startX + i * colSpacing;

                    // Dây nhánh xuống tủ

                    AddLine(btr, tr, new Point3d(px, lineDownY - 15.0, 0), new Point3d(px, panelRowY + 12.0, 0), LayerSchematic, 7);

                    AddCircle(btr, tr, new Point3d(px, lineDownY - 15.0, 0), 0.8, LayerSchematic);

                    AddText(btr, tr, p.MainBreakerSpec ?? "MCCB 3P", new Point3d(px - 1.5, panelRowY + 22.0, 0), 1.6, AttachmentPoint.MiddleRight, LayerText, 0);

                    // Khối biểu diễn tủ điện

                    double pw = 65.0;

                    double ph = 24.0;

                    AddRectangle(btr, tr, new Point3d(px - pw / 2.0, panelRowY + ph / 2.0, 0), new Point3d(px + pw / 2.0, panelRowY - ph / 2.0, 0), LayerBorder, 7);

                    AddText(btr, tr, string.Format("T\u1EE6 \u0110I\u1EC6N: {0}", p.PanelName), new Point3d(px, panelRowY + 5.0, 0), 2.4, AttachmentPoint.MiddleCenter, LayerText, 0);

                    AddText(btr, tr, string.Format("Ptt = {0:N2} kW | Itt = {1:N1} A", p.TotalCalculatedPowerKW, p.TotalCurrentA), new Point3d(px, panelRowY, 0), 1.8, AttachmentPoint.MiddleCenter, LayerLoad3P, 0, 1);

                    AddText(btr, tr, string.Format("S\u1ED1 l\u1ED9 ra: {0} t\u1EA3i", p.Loads != null ? p.Loads.Count : 0), new Point3d(px, panelRowY - 5.0, 0), 1.6, AttachmentPoint.MiddleCenter, LayerText, 0);

                }

                tr.Commit();

            }

            ed.WriteMessage("\n[NTT TOOLS] \u0110\u00E3 ho\u00E0n th\u00E0nh v\u1EBD S\u01A1 \u0111\u1ED3 C\u00E2y Ph\u00E2n Ph\u1ED1i (Riser Diagram) th\u00E0nh c\u00F4ng!");

            return true;

        }

        #endregion

}

}
