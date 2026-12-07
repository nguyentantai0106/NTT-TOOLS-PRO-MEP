using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using TaiRevitAddin.Core;

namespace TaiRevitAddin.Engines
{
    public class ElectricalBoqRow
    {
        public int Stt { get; set; }
        public string Category { get; set; }
        public string TypeName { get; set; }
        public int Count { get; set; }
        public double LengthM { get; set; }
        public string LengthText { get; set; }
    }

    internal class NttLiveDrawUpdater : IUpdater
    {
        private readonly UpdaterId _updaterId;
        public static readonly Guid StaticGuid = new Guid("8D5A7E21-4F92-4B83-A1C6-9E047B3D2F15");

        public static bool TrayArmed;
        public static double TrayW = 300, TrayH = 100, TrayEl = 2700, TraySupportSp = 1.5;
        public static bool TraySupports = true, TrayTags = true;

        public static bool CondArmed;
        public static double CondD = 20, CondEl = 2750, CondClampSp = 1.2;
        public static bool CondClamps = true;

        public static bool DuctArmed;
        public static double DuctW = 400, DuctH = 250, DuctEl = 3100;

        public static bool PipeArmed;
        public static double PipeD = 50, PipeEl = 2950;

        public NttLiveDrawUpdater(AddInId addInId)
        {
            _updaterId = new UpdaterId(addInId, StaticGuid);
        }

        public UpdaterId GetUpdaterId() => _updaterId;
        public ChangePriority GetChangePriority() => ChangePriority.MEPSystems;
        public string GetUpdaterName() => "NTT Revit AI Live Draw Auto-Spec";
        public string GetAdditionalInformation() => "Tự động áp kích thước WxH/DN, cao độ EL, giá treo, kẹp ống & Tag ngay khi vẽ live.";

        public void Execute(UpdaterData data)
        {
            Document doc = data.GetDocument();
            if (doc == null) return;
            var added = data.GetAddedElementIds();
            if (added == null || added.Count == 0) return;

            Level fallbackLvl = null;

            foreach (ElementId id in added)
            {
                Element el = doc.GetElement(id);
                if (el == null) continue;

                if (el is CableTray ct && TrayArmed)
                {
                    try
                    {
                        // CHỈ chuẩn hóa bước thanh ngang 300mm cho Thang Cáp (Cable Ladder chuẩn Bến Thành)
                        // TUYỆT ĐỐI KHÔNG tự động rải Giá treo hay gắn Tag khi đang vẽ!
                        CableTrayType ctt = doc.GetElement(ct.GetTypeId()) as CableTrayType;
                        if (ctt != null && ctt.ShapeType == CableTrayShape.Ladder)
                        {
                            double rung300 = RevitUnitUtils.MmToFeet(300);
                            if (Math.Abs(ct.RungSpace - rung300) > 0.001)
                                ct.RungSpace = rung300;
                        }
                    }
                    catch { }
                }
                else if (el is Conduit c && CondArmed)
                {
                    try
                    {
                        if (CondClamps && CondClampSp > 0.2)
                        {
                            double actualDMm = RevitUnitUtils.FeetToMm(c.get_Parameter(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)?.AsDouble() ?? RevitUnitUtils.MmToFeet(CondD));
                            Level lvl = c.ReferenceLevel ?? (fallbackLvl ??= RevitUnitUtils.FindLevel(doc));
                            if (lvl != null)
                                RevitElectricalInteractiveEngine.PlaceClampsAlongConduits(doc, lvl, new List<Conduit> { c }, actualDMm, CondClampSp);
                        }
                    }
                    catch { }
                }
            }
        }
    }

    /// <summary>
    /// Engine Vẽ Điện Tương Tác 3D (Biên dịch trực tiếp nghiệp vụ Điện của TaiAiAddin sang Revit 2025):
    /// - Kích hoạt lệnh kéo thả LIVE gốc của Revit (PostableCommand) -> Click điểm 1 rê chuột thấy ngay thân máng/ống kéo dãn tức thì!
    /// - Tự động áp WxH/DN, Cao độ EL, Giá treo Trapeze, Kẹp Omega, Đầu nối DropOut & Auto Tag qua Dynamic Updater (IUpdater).
    /// </summary>
    public static class RevitElectricalInteractiveEngine
    {
        private static void EnsureLiveUpdaterRegistered(UIApplication uiapp, Document doc)
        {
            try
            {
                AddInId addInId = uiapp?.ActiveAddInId;
                if (addInId == null) return;

                UpdaterId uid = new UpdaterId(addInId, NttLiveDrawUpdater.StaticGuid);
                if (UpdaterRegistry.IsUpdaterRegistered(uid, doc))
                {
                    UpdaterRegistry.UnregisterUpdater(uid, doc);
                }
                else if (UpdaterRegistry.IsUpdaterRegistered(uid))
                {
                    UpdaterRegistry.UnregisterUpdater(uid);
                }

                var updater = new NttLiveDrawUpdater(addInId);
                UpdaterRegistry.RegisterUpdater(updater, doc, true);
                var cats = new List<BuiltInCategory>
                {
                    BuiltInCategory.OST_CableTray,
                    BuiltInCategory.OST_Conduit,
                    BuiltInCategory.OST_DuctCurves,
                    BuiltInCategory.OST_PipeCurves
                };
                UpdaterRegistry.AddTrigger(uid, doc, new ElementMulticategoryFilter(cats), Element.GetChangeTypeElementAddition());
            }
            catch { }
        }

        public static string DrawCableTrayInteractive(
            UIApplication uiapp,
            string trayKind,
            double widthMm,
            double heightMm,
            double elevMm,
            double supportSpacingM,
            bool insertSupports,
            bool addTags)
        {
            UIDocument uidoc = uiapp.ActiveUIDocument;
            Document doc = uidoc.Document;

            string typeKeyword = trayKind switch
            {
                "LADDER" => "VN - Thang Cáp Điện Động Lực",
                "TRAY" => "VN - Máng Cáp Đột Lỗ",
                "WIREMESH" => "VN - Máng Cáp Lưới",
                _ => "VN - Máng Cáp Có Nắp"
            };

            // Đảm bảo đủ 7 loại Thang/Máng/Khay chuẩn VN (kèm vật liệu 3D Bến Thành & Co vát góc HT_E)
            RevitQuickSetupEngine.EnsureVnElectricalSystemTypes(doc, loadMissingFittings: FindExactVnCableTrayType(doc, typeKeyword) == null);
            CableTrayType trayType = FindExactVnCableTrayType(doc, typeKeyword) ?? FindCableTrayType(doc, typeKeyword);
            if (trayType == null)
                return "Chưa có CableTrayType trong dự án. Hãy bấm '⚡ Nạp 72 Family VN' trước.";

            RevitCommandId cmdId = RevitCommandId.LookupPostableCommandId(PostableCommand.CableTray);
            if (cmdId == null || !uiapp.CanPostCommand(cmdId))
                return "View hiện tại không hỗ trợ vẽ Thang Máng Cáp 3D! Hãy bấm '📐 Về 2D' hoặc '🧊 Sang 3D' trước.";

            using (Transaction t = new Transaction(doc, $"NTT Điện - Chọn loại {trayKind}"))
            {
                t.Start();
                doc.SetDefaultElementTypeId(ElementTypeGroup.CableTrayType, trayType.Id);
                t.Commit();
            }

            NttLiveDrawUpdater.TrayArmed = true;
            NttLiveDrawUpdater.TrayW = widthMm;
            NttLiveDrawUpdater.TrayH = heightMm;
            NttLiveDrawUpdater.TrayEl = elevMm;
            NttLiveDrawUpdater.TraySupports = false;
            NttLiveDrawUpdater.TrayTags = false;
            EnsureLiveUpdaterRegistered(uiapp, doc);

            uiapp.PostCommand(cmdId);
            return $"⚡ LIVE '{trayType.Name}' (Sạch 100%, không tự rải giá treo/Tag): Click kéo thả 3D ngay!";
        }

        private static CableTrayType FindExactVnCableTrayType(Document doc, string keyword)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(CableTrayType))
                .Cast<CableTrayType>()
                .FirstOrDefault(x => x.IsWithFitting && x.Name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public static string UpdateSelectedCableTrays(UIDocument uidoc, double widthMm, double heightMm, double elevMm)
        {
            Document doc = uidoc.Document;
            var trays = uidoc.Selection.GetElementIds()
                .Select(id => doc.GetElement(id) as CableTray)
                .Where(x => x != null)
                .ToList();

            if (trays.Count == 0)
                return "Chưa chọn đoạn Thang/Máng cáp nào trên bản vẽ để cập nhật!";

            using (Transaction t = new Transaction(doc, $"NTT Điện - Cập nhật TMC {widthMm}x{heightMm}"))
            {
                t.Start();
                foreach (var ct in trays)
                {
                    ct.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.Set(RevitUnitUtils.MmToFeet(widthMm));
                    ct.get_Parameter(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM)?.Set(RevitUnitUtils.MmToFeet(heightMm));
                    if (elevMm > 0)
                        ct.get_Parameter(BuiltInParameter.RBS_OFFSET_PARAM)?.Set(RevitUnitUtils.MmToFeet(elevMm));
                }
                t.Commit();
            }
            return $"Đã cập nhật {trays.Count} đoạn Thang/Máng cáp sang kích thước {widthMm}x{heightMm} mm (EL +{elevMm}mm)!";
        }

        public static string InsertSupportsOnSelectedTrays(UIDocument uidoc, double spacingM)
        {
            Document doc = uidoc.Document;
            var trays = uidoc.Selection.GetElementIds()
                .Select(id => doc.GetElement(id) as CableTray)
                .Where(x => x != null)
                .ToList();

            if (trays.Count == 0)
                return "Hãy chọn các đoạn Thang/Máng cáp cần rải Giá treo Trapeze trước!";

            Level lvl = RevitUnitUtils.FindLevel(doc);
            int placed = 0;
            using (Transaction t = new Transaction(doc, "NTT Điện - Rải Giá Treo Trapeze"))
            {
                t.Start();
                foreach (var ct in trays)
                {
                    double wMm = RevitUnitUtils.FeetToMm(ct.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.AsDouble() ?? RevitUnitUtils.MmToFeet(300));
                    double eMm = RevitUnitUtils.FeetToMm(ct.get_Parameter(BuiltInParameter.RBS_OFFSET_PARAM)?.AsDouble() ?? RevitUnitUtils.MmToFeet(2700));
                    Level ctLvl = ct.ReferenceLevel ?? lvl;
                    placed += PlaceSupportsAlongTrays(doc, ctLvl, new List<CableTray> { ct }, wMm, eMm, spacingM);
                }
                t.Commit();
            }
            return $"Đã tự động rải {placed} bộ Giá treo Trapeze Unistrut (bước {spacingM}m) cho {trays.Count} đoạn máng!";
        }

        internal static int PlaceSupportsAlongTrays(Document doc, Level lvl, List<CableTray> trays, double widthMm, double elevMm, double spacingM)
        {
            var syms = new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Where(s => s.FamilyName.IndexOf("Support_Trapeze", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            if (syms.Count == 0) return 0;

            string wTag = $"W{(int)Math.Round(widthMm / 100.0) * 100}";
            FamilySymbol sym = syms.FirstOrDefault(s => s.Name.IndexOf(wTag, StringComparison.OrdinalIgnoreCase) >= 0) ?? syms.First();
            if (!sym.IsActive) sym.Activate();

            double stepFt = RevitUnitUtils.MmToFeet(spacingM * 1000.0);
            int count = 0;

            foreach (var ct in trays)
            {
                if (!(ct.Location is LocationCurve lc) || !(lc.Curve is Line line)) continue;
                double len = line.Length;
                if (len < RevitUnitUtils.MmToFeet(600)) continue;

                XYZ p0 = line.GetEndPoint(0);
                XYZ p1 = line.GetEndPoint(1);
                XYZ dir = (p1 - p0).Normalize();
                double angle = Math.Atan2(dir.Y, dir.X);

                double hFt = ct.get_Parameter(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM)?.AsDouble() ?? RevitUnitUtils.MmToFeet(100);
                double zSupport = (lvl?.Elevation ?? 0) + RevitUnitUtils.MmToFeet(elevMm) - hFt * 0.5;

                int n = Math.Max(1, (int)Math.Floor(len / stepFt));
                double margin = (len - (n - 1) * stepFt) * 0.5;
                if (margin < RevitUnitUtils.MmToFeet(300)) margin = RevitUnitUtils.MmToFeet(300);

                for (double d = margin; d <= len - RevitUnitUtils.MmToFeet(250); d += stepFt)
                {
                    XYZ pos = p0 + dir * d;
                    XYZ placePt = new XYZ(pos.X, pos.Y, zSupport);
                    FamilyInstance fi = doc.Create.NewFamilyInstance(placePt, sym, lvl, StructuralType.NonStructural);
                    if (Math.Abs(angle) > 0.001)
                    {
                        Line axis = Line.CreateBound(placePt, placePt + XYZ.BasisZ);
                        ElementTransformUtils.RotateElement(doc, fi.Id, axis, angle);
                    }
                    count++;
                }
            }
            return count;
        }

        public static string DrawConduitInteractive(UIApplication uiapp, string typeKeyword, double diameterMm, double elevMm, bool insertClamps = true, double clampSpacingM = 1.2)
        {
            UIDocument uidoc = uiapp.ActiveUIDocument;
            Document doc = uidoc.Document;

            ConduitType condType = new FilteredElementCollector(doc)
                .OfClass(typeof(ConduitType))
                .Cast<ConduitType>()
                .FirstOrDefault(x => x.IsWithFitting && x.Name.StartsWith("VN -", StringComparison.OrdinalIgnoreCase) && x.Name.IndexOf(typeKeyword, StringComparison.OrdinalIgnoreCase) >= 0);

            if (condType == null)
            {
                RevitQuickSetupEngine.EnsureVnElectricalSystemTypes(doc, loadMissingFittings: true);
                condType = FindConduitType(doc, typeKeyword);
            }
            if (condType == null) return "Chưa có ConduitType trong dự án. Hãy bấm '⚡ Nạp 72 Family VN' trước.";

            RevitCommandId cmdId = RevitCommandId.LookupPostableCommandId(PostableCommand.Conduit);
            if (cmdId == null || !uiapp.CanPostCommand(cmdId))
                return "View hiện tại không hỗ trợ vẽ Ống Điện 3D! Hãy bấm '📐 Về 2D' hoặc '🧊 Sang 3D' trước.";

            using (Transaction t = new Transaction(doc, $"NTT Điện - Chọn loại Ống D{diameterMm}"))
            {
                t.Start();
                doc.SetDefaultElementTypeId(ElementTypeGroup.ConduitType, condType.Id);
                t.Commit();
            }

            NttLiveDrawUpdater.CondArmed = true;
            NttLiveDrawUpdater.CondD = diameterMm;
            NttLiveDrawUpdater.CondEl = elevMm;
            NttLiveDrawUpdater.CondClamps = insertClamps;
            NttLiveDrawUpdater.CondClampSp = clampSpacingM;
            EnsureLiveUpdaterRegistered(uiapp, doc);

            uiapp.PostCommand(cmdId);
            return $"🔌 LIVE KÉO THẢ {condType.Name} (D{diameterMm} @+{elevMm}mm): Click điểm 1 rồi rê chuột để thấy ống kéo ra ngay!";
        }

        /// <summary>
        /// Vẽ Tuyến Thang Máng Cáp 3D tự động dọc theo các nét Detail Line / Model Line đang chọn (tương đương Route Along Polyline trên CAD).
        /// </summary>
        public static string RouteCableTrayAlongSelectedLines(UIDocument uidoc, string trayKind, double widthMm, double heightMm, double elevMm, double supportSpacingM, bool insertSupports)
        {
            Document doc = uidoc.Document;
            Level lvl = RevitUnitUtils.FindLevel(doc);
            if (lvl == null) return "Không tìm thấy Level hợp lệ.";

            var curves = new List<Line>();
            var selIds = uidoc.Selection.GetElementIds();
            foreach (ElementId id in selIds)
            {
                Element el = doc.GetElement(id);
                if (el is CurveElement ce && ce.GeometryCurve is Line ln)
                    curves.Add(ln);
                else if (el is ImportInstance imp)
                {
                    // Trích xuất đoạn thẳng từ bản vẽ CAD Link đang chọn
                    GeometryElement ge = imp.get_Geometry(new Options());
                    if (ge != null)
                    {
                        foreach (GeometryObject obj in ge)
                        {
                            if (obj is GeometryInstance gi)
                            {
                                foreach (GeometryObject g2 in gi.GetInstanceGeometry())
                                {
                                    if (g2 is Line l2 && l2.Length > RevitUnitUtils.MmToFeet(300)) curves.Add(l2);
                                    else if (g2 is PolyLine pl)
                                    {
                                        var coords = pl.GetCoordinates();
                                        for (int k = 0; k < coords.Count - 1; k++)
                                        {
                                            if (coords[k].DistanceTo(coords[k + 1]) > RevitUnitUtils.MmToFeet(300))
                                                curves.Add(Line.CreateBound(coords[k], coords[k + 1]));
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            if (curves.Count == 0)
                return "Hãy chọn trước 1 hoặc nhiều nét Detail Line / Model Line (hoặc file CAD Link) làm tim máng cáp rồi bấm lại!";

            string typeKeyword = trayKind switch
            {
                "LADDER" => "Thang Cáp Điện Động Lực",
                "TRAY" => "Máng Cáp Đột Lỗ",
                "WIREMESH" => "Máng Cáp Lưới",
                _ => "Máng Cáp Có Nắp"
            };
            CableTrayType trayType = FindCableTrayType(doc, typeKeyword);
            if (trayType == null) return "Dự án chưa có CableTrayType.";

            double zFt = lvl.Elevation + RevitUnitUtils.MmToFeet(elevMm);
            var created = new List<CableTray>();
            int elbows = 0, supports = 0;

            using (Transaction t = new Transaction(doc, $"NTT Điện - Dựng TMC từ {curves.Count} nét"))
            {
                t.Start();
                foreach (Line ln in curves.Take(80))
                {
                    XYZ p0 = new XYZ(ln.GetEndPoint(0).X, ln.GetEndPoint(0).Y, zFt);
                    XYZ p1 = new XYZ(ln.GetEndPoint(1).X, ln.GetEndPoint(1).Y, zFt);
                    if (p0.DistanceTo(p1) <= doc.Application.ShortCurveTolerance) continue;
                    CableTray ct = CableTray.Create(doc, trayType.Id, p0, p1, lvl.Id);
                    ct.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.Set(RevitUnitUtils.MmToFeet(widthMm));
                    ct.get_Parameter(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM)?.Set(RevitUnitUtils.MmToFeet(heightMm));
                    ct.get_Parameter(BuiltInParameter.RBS_OFFSET_PARAM)?.Set(RevitUnitUtils.MmToFeet(elevMm));
                    created.Add(ct);
                }

                if (created.Count >= 2)
                {
                    doc.Regenerate();
                    for (int i = 0; i < created.Count; i++)
                    {
                        for (int j = i + 1; j < created.Count; j++)
                        {
                            var (c1, c2) = RevitMepDrawEngine.FindClosestConnectorPair(created[i], created[j]);
                            if (c1 != null && c2 != null && c1.Origin.DistanceTo(c2.Origin) < RevitUnitUtils.MmToFeet(200))
                            {
                                try { doc.Create.NewElbowFitting(c1, c2); elbows++; } catch { }
                            }
                        }
                    }
                }

                if (insertSupports && supportSpacingM > 0.2)
                    supports = PlaceSupportsAlongTrays(doc, lvl, created, widthMm, elevMm, supportSpacingM);

                t.Commit();
            }
            return $"Đã dựng {created.Count} đoạn {trayType.Name} ({widthMm}x{heightMm}) theo nét chọn | Co nối: {elbows} | Giá treo: {supports}.";
        }

        /// <summary>
        /// Tự động nối dây cong (Arc Wiring) qua toàn bộ nhóm Đèn / Ổ cắm / Công tắc đang chọn trên View 2D theo đường đi ngắn nhất!
        /// </summary>
        public static string ConnectSelectedFixturesWithArcWire(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            View v = doc.ActiveView;
            if (!(v is ViewPlan))
                return "Vui lòng chuyển sang View Mặt Bằng 2D (Floor Plan / Ceiling Plan) để vẽ dây nối mạch đèn/ổ cắm!";

            var pts = new List<XYZ>();
            foreach (ElementId id in uidoc.Selection.GetElementIds())
            {
                Element el = doc.GetElement(id);
                if (el?.Location is LocationPoint lp)
                    pts.Add(new XYZ(lp.Point.X, lp.Point.Y, 0));
            }
            if (pts.Count < 2)
                return "Hãy quét chọn ít nhất 2 Đèn / Ổ cắm / Công tắc trên mặt bằng để tự động nối dây cong!";

            // Sắp xếp đường đi ngắn nhất (Nearest-Neighbor Chain)
            var ordered = new List<XYZ> { pts[0] };
            var remaining = pts.Skip(1).ToList();
            while (remaining.Count > 0)
            {
                XYZ cur = ordered.Last();
                int bestIdx = 0;
                double bestD = double.MaxValue;
                for (int i = 0; i < remaining.Count; i++)
                {
                    double d = cur.DistanceTo(remaining[i]);
                    if (d < bestD) { bestD = d; bestIdx = i; }
                }
                ordered.Add(remaining[bestIdx]);
                remaining.RemoveAt(bestIdx);
            }

            int wires = 0;
            using (Transaction t = new Transaction(doc, "NTT Điện - Nối Dây Mạch Đèn / Ổ Cắm"))
            {
                t.Start();
                for (int i = 0; i < ordered.Count - 1; i++)
                {
                    XYZ p0 = ordered[i];
                    XYZ p1 = ordered[i + 1];
                    double dist = p0.DistanceTo(p1);
                    if (dist < RevitUnitUtils.MmToFeet(50)) continue;
                    XYZ dir = (p1 - p0).Normalize();
                    XYZ perp = new XYZ(-dir.Y, dir.X, 0);
                    XYZ mid = (p0 + p1) * 0.5 + perp * (dist * 0.16);
                    try
                    {
                        Arc arc = Arc.Create(p0, p1, mid);
                        doc.Create.NewDetailCurve(v, arc);
                        wires++;
                    }
                    catch { }
                }
                t.Commit();
            }
            return $"Đã nối dây mạch cong hoàn chỉnh cho {ordered.Count} thiết bị ({wires} đoạn dây cong) trên View '{v.Name}'!";
        }

        private static bool TryAutoTapIntoMainTray(Document doc, CableTray branchTray, XYZ tapPt)
        {
            try
            {
                var others = new FilteredElementCollector(doc)
                    .OfClass(typeof(CableTray))
                    .Cast<CableTray>()
                    .Where(x => x.Id != branchTray.Id)
                    .ToList();

                foreach (var main in others)
                {
                    if (!(main.Location is LocationCurve lc) || !(lc.Curve is Line mainLine)) continue;
                    IntersectionResult proj = mainLine.Project(tapPt);
                    if (proj == null) continue;
                    double dist = proj.Distance;
                    double param = proj.Parameter;
                    double margin = RevitUnitUtils.MmToFeet(250);
                    if (dist <= RevitUnitUtils.MmToFeet(300) && param > margin && param < mainLine.Length - margin)
                    {
                        XYZ splitPt = proj.XYZPoint;
                        ElementId lvlId = main.ReferenceLevel?.Id ?? RevitUnitUtils.FindLevel(doc).Id;
                        double w = main.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.AsDouble() ?? RevitUnitUtils.MmToFeet(300);
                        double h = main.get_Parameter(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM)?.AsDouble() ?? RevitUnitUtils.MmToFeet(100);
                        XYZ m0 = mainLine.GetEndPoint(0);
                        XYZ m1 = mainLine.GetEndPoint(1);
                        ElementId tid = main.GetTypeId();

                        CableTray segA = CableTray.Create(doc, tid, m0, splitPt, lvlId);
                        CableTray segB = CableTray.Create(doc, tid, splitPt, m1, lvlId);
                        foreach (var s in new[] { segA, segB })
                        {
                            s.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.Set(w);
                            s.get_Parameter(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM)?.Set(h);
                        }
                        doc.Delete(main.Id);
                        doc.Regenerate();

                        var (c1, c2) = RevitMepDrawEngine.FindClosestConnectorPair(segA, segB);
                        var (c3, _) = RevitMepDrawEngine.FindClosestConnectorPair(branchTray, segA);
                        if (c1 != null && c2 != null && c3 != null)
                        {
                            doc.Create.NewTeeFitting(c1, c2, c3);
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        internal static bool IsNearAnyCableTray(Document doc, XYZ pt, double tolFt)
        {
            foreach (var ct in new FilteredElementCollector(doc).OfClass(typeof(CableTray)).Cast<CableTray>())
            {
                if (ct.Location is LocationCurve lc && lc.Curve != null)
                {
                    if (lc.Curve.Distance(pt) <= tolFt) return true;
                }
            }
            return false;
        }

        internal static bool TryPlaceFittingNearPoint(Document doc, Level lvl, string famKey, string typeHint, XYZ pt)
        {
            try
            {
                var syms = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                    .Where(s => s.FamilyName.IndexOf(famKey, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (syms.Count == 0) return false;
                var sym = syms.FirstOrDefault(s => s.Name.IndexOf(typeHint, StringComparison.OrdinalIgnoreCase) >= 0) ?? syms.First();
                if (!sym.IsActive) sym.Activate();
                doc.Create.NewFamilyInstance(pt, sym, lvl, StructuralType.NonStructural);
                return true;
            }
            catch { return false; }
        }

        internal static int PlaceClampsAlongConduits(Document doc, Level lvl, List<Conduit> conduits, double diaMm, double spacingM)
        {
            var syms = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                .Where(s => s.FamilyName.IndexOf("Saddle_Clamp", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (syms.Count == 0) return 0;
            var sym = syms.FirstOrDefault(s => s.Name.IndexOf($"D{(int)diaMm}", StringComparison.OrdinalIgnoreCase) >= 0) ?? syms.First();
            if (!sym.IsActive) sym.Activate();

            double stepFt = RevitUnitUtils.MmToFeet(spacingM * 1000.0);
            int cnt = 0;
            foreach (var c in conduits)
            {
                if (!(c.Location is LocationCurve lc) || !(lc.Curve is Line line)) continue;
                double len = line.Length;
                if (len < RevitUnitUtils.MmToFeet(500)) continue;
                XYZ p0 = line.GetEndPoint(0), p1 = line.GetEndPoint(1);
                XYZ dir = (p1 - p0).Normalize();
                double ang = Math.Atan2(dir.Y, dir.X);
                for (double d = RevitUnitUtils.MmToFeet(300); d <= len - RevitUnitUtils.MmToFeet(250); d += stepFt)
                {
                    XYZ pos = p0 + dir * d;
                    FamilyInstance fi = doc.Create.NewFamilyInstance(pos, sym, lvl, StructuralType.NonStructural);
                    if (Math.Abs(ang) > 0.001)
                    {
                        Line ax = Line.CreateBound(pos, pos + XYZ.BasisZ);
                        ElementTransformUtils.RotateElement(doc, fi.Id, ax, ang);
                    }
                    cnt++;
                }
            }
            return cnt;
        }

        public static string UpdateSelectedConduits(UIDocument uidoc, double diameterMm, double elevMm)
        {
            Document doc = uidoc.Document;
            var list = uidoc.Selection.GetElementIds()
                .Select(id => doc.GetElement(id) as Conduit)
                .Where(x => x != null)
                .ToList();
            if (list.Count == 0) return "Chưa chọn đoạn Ống điện nào để cập nhật!";

            using (Transaction t = new Transaction(doc, $"NTT Điện - Đổi Cỡ Ống D{diameterMm}"))
            {
                t.Start();
                foreach (var c in list)
                {
                    c.get_Parameter(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)?.Set(RevitUnitUtils.MmToFeet(diameterMm));
                    if (elevMm > 0) c.get_Parameter(BuiltInParameter.RBS_OFFSET_PARAM)?.Set(RevitUnitUtils.MmToFeet(elevMm));
                }
                t.Commit();
            }
            return $"Đã cập nhật {list.Count} đoạn Ống điện sang D{diameterMm} mm (EL +{elevMm}mm)!";
        }

        public static string LayoutGridByTwoCorners(UIDocument uidoc, string familyKeyword, double spacingXMm, double spacingYMm, double elevMm)
        {
            Document doc = uidoc.Document;
            Level lvl = RevitUnitUtils.FindLevel(doc);
            if (lvl == null) return "Không tìm thấy Level.";

            FamilySymbol sym = new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .FirstOrDefault(s => s.FamilyName.IndexOf(familyKeyword, StringComparison.OrdinalIgnoreCase) >= 0);

            if (sym == null)
                return $"Chưa tìm thấy Family '{familyKeyword}'. Hãy bấm Nạp Full 72 Family Hệ Điện VN trước!";

            XYZ p1, p2;
            try
            {
                p1 = uidoc.Selection.PickPoint("Click góc THỨ 1 của khu vực phòng cần rải lưới...");
                p2 = uidoc.Selection.PickPoint("Click góc ĐỐI DIỆN của khu vực phòng...");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return "Đã hủy rải lưới.";
            }

            double minX = Math.Min(p1.X, p2.X), maxX = Math.Max(p1.X, p2.X);
            double minY = Math.Min(p1.Y, p2.Y), maxY = Math.Max(p1.Y, p2.Y);
            double stepX = RevitUnitUtils.MmToFeet(Math.Max(500, spacingXMm));
            double stepY = RevitUnitUtils.MmToFeet(Math.Max(500, spacingYMm));

            int nx = Math.Max(1, (int)Math.Floor((maxX - minX) / stepX));
            int ny = Math.Max(1, (int)Math.Floor((maxY - minY) / stepY));
            double actualDx = (maxX - minX) / nx;
            double actualDy = (maxY - minY) / ny;
            double zFt = lvl.Elevation + RevitUnitUtils.MmToFeet(elevMm);

            int placed = 0;
            using (Transaction t = new Transaction(doc, $"NTT Điện - Rải Lưới {sym.FamilyName}"))
            {
                t.Start();
                if (!sym.IsActive) sym.Activate();
                for (int ix = 0; ix < nx && placed < 120; ix++)
                {
                    for (int iy = 0; iy < ny && placed < 120; iy++)
                    {
                        double x = minX + actualDx * (ix + 0.5);
                        double y = minY + actualDy * (iy + 0.5);
                        doc.Create.NewFamilyInstance(new XYZ(x, y, zFt), sym, lvl, StructuralType.NonStructural);
                        placed++;
                    }
                }
                t.Commit();
            }
            return $"Đã rải đều {placed} thiết bị '{sym.FamilyName}' ({nx}×{ny}) tại cao độ +{elevMm}mm!";
        }

        public static string DrawMepCurveInteractive(UIApplication uiapp, string discipline, double widthOrDiaMm, double heightMm, double elevMm)
        {
            Document doc = uiapp.ActiveUIDocument.Document;
            bool isHvac = discipline == "HVAC";
            RevitCommandId cmdId = RevitCommandId.LookupPostableCommandId(isHvac ? PostableCommand.Duct : PostableCommand.Pipe);
            if (cmdId == null || !uiapp.CanPostCommand(cmdId))
                return "View hiện tại không hỗ trợ vẽ Ống 3D! Hãy bấm '📐 Về 2D' hoặc '🧊 Sang 3D' trước.";

            if (isHvac)
            {
                NttLiveDrawUpdater.DuctArmed = true;
                NttLiveDrawUpdater.DuctW = widthOrDiaMm;
                NttLiveDrawUpdater.DuctH = heightMm;
                NttLiveDrawUpdater.DuctEl = elevMm;
            }
            else
            {
                NttLiveDrawUpdater.PipeArmed = true;
                NttLiveDrawUpdater.PipeD = widthOrDiaMm;
                NttLiveDrawUpdater.PipeEl = elevMm;
            }
            EnsureLiveUpdaterRegistered(uiapp, doc);

            uiapp.PostCommand(cmdId);
            return $"LIVE KÉO THẢ Ống {discipline} (@+{elevMm}mm): Click điểm 1 rồi rê chuột để thấy ống kéo ra ngay!";
        }

        public static List<ElectricalBoqRow> ScanElectricalBoqRows(Document doc, bool useMeters)
        {
            var cats = new[]
            {
                BuiltInCategory.OST_CableTray,
                BuiltInCategory.OST_CableTrayFitting,
                BuiltInCategory.OST_Conduit,
                BuiltInCategory.OST_ConduitFitting,
                BuiltInCategory.OST_ElectricalEquipment,
                BuiltInCategory.OST_ElectricalFixtures,
                BuiltInCategory.OST_LightingFixtures,
                BuiltInCategory.OST_LightingDevices,
                BuiltInCategory.OST_FireAlarmDevices,
                BuiltInCategory.OST_DataDevices
            };

            var dict = new Dictionary<string, (string Cat, string Name, int Count, double LenM)>();
            foreach (var bic in cats)
            {
                string catName = doc.Settings.Categories.get_Item(bic)?.Name ?? bic.ToString();
                var elems = new FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType().ToList();
                foreach (var el in elems)
                {
                    ElementType et = doc.GetElement(el.GetTypeId()) as ElementType;
                    string tName = et != null ? et.Name : el.Name;
                    double lenM = 0;
                    if (el.Location is LocationCurve lc && lc.Curve != null)
                        lenM = RevitUnitUtils.FeetToMm(lc.Curve.Length) / 1000.0;

                    string k = $"{catName}|{tName}";
                    if (dict.TryGetValue(k, out var acc))
                        dict[k] = (acc.Cat, acc.Name, acc.Count + 1, acc.LenM + lenM);
                    else
                        dict[k] = (catName, tName, 1, lenM);
                }
            }

            int idx = 1;
            return dict.Values
                .OrderBy(x => x.Cat)
                .ThenBy(x => x.Name)
                .Select(x => new ElectricalBoqRow
                {
                    Stt = idx++,
                    Category = x.Cat,
                    TypeName = x.Name,
                    Count = x.Count,
                    LengthM = Math.Round(x.LenM, 2),
                    LengthText = x.LenM > 0.001
                        ? (useMeters ? $"{x.LenM:F2} m" : $"{x.LenM * 1000:N0} mm")
                        : "-"
                }).ToList();
        }

        private static CableTrayType FindCableTrayType(Document doc, string keyword)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(CableTrayType)).Cast<CableTrayType>().Where(x => x.IsWithFitting).ToList();
            return all.FirstOrDefault(x => x.Name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                ?? all.FirstOrDefault();
        }

        private static ConduitType FindConduitType(Document doc, string keyword)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(ConduitType)).Cast<ConduitType>().Where(x => x.IsWithFitting).ToList();
            return all.FirstOrDefault(x => x.Name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                ?? all.FirstOrDefault();
        }
    }
}
