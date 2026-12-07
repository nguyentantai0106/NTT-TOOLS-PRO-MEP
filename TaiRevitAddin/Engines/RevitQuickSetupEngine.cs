using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.UI;
using TaiRevitAddin.Core;

namespace TaiRevitAddin.Engines
{
    internal class SimpleFamilyLoadOpts : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
        {
            overwriteParameterValues = false;
            return true;
        }
        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        {
            source = FamilySource.Family;
            overwriteParameterValues = false;
            return true;
        }
    }

    /// <summary>
    /// Bộ công cụ Setup nhanh 1-Click cho người mới & Kỹ sư MEP trên Thanh Bên (Dockable Palette).
    /// </summary>
    public static class RevitQuickSetupEngine
    {
        public static string SetProjectUnitsToMillimeters(Document doc)
        {
            using (Transaction t = new Transaction(doc, "NTT Revit AI - Đổi đơn vị sang mm"))
            {
                t.Start();
                Units units = doc.GetUnits();
                var foLen = new FormatOptions(UnitTypeId.Millimeters) { Accuracy = 1.0 };
                units.SetFormatOptions(SpecTypeId.Length, foLen);

                try
                {
                    var foTray = new FormatOptions(UnitTypeId.Millimeters) { Accuracy = 1.0 };
                    units.SetFormatOptions(SpecTypeId.CableTraySize, foTray);
                }
                catch { }
                try
                {
                    var foCond = new FormatOptions(UnitTypeId.Millimeters) { Accuracy = 1.0 };
                    units.SetFormatOptions(SpecTypeId.ConduitSize, foCond);
                }
                catch { }
                try
                {
                    var foDuct = new FormatOptions(UnitTypeId.Millimeters) { Accuracy = 1.0 };
                    units.SetFormatOptions(SpecTypeId.DuctSize, foDuct);
                }
                catch { }
                try
                {
                    var foPipe = new FormatOptions(UnitTypeId.Millimeters) { Accuracy = 1.0 };
                    units.SetFormatOptions(SpecTypeId.PipeSize, foPipe);
                }
                catch { }
                try
                {
                    var foArea = new FormatOptions(UnitTypeId.SquareMeters) { Accuracy = 0.01 };
                    units.SetFormatOptions(SpecTypeId.Area, foArea);
                }
                catch { }

                doc.SetUnits(units);
                t.Commit();
            }
            return "Đã chuyển toàn bộ đơn vị dự án sang Hệ Mét Việt Nam (mm & m²)!";
        }

        public static string FixActiveViewShowAllElectrical(Document doc)
        {
            View v = doc.ActiveView;
            if (v == null) return "Không có View đang mở.";

            using (Transaction t = new Transaction(doc, "NTT Revit AI - Bật hiển thị Full Hệ Điện"))
            {
                t.Start();
                // 1. Gỡ khóa View Template nếu đang khóa
                if (v.ViewTemplateId != null && v.ViewTemplateId != ElementId.InvalidElementId)
                {
                    v.ViewTemplateId = ElementId.InvalidElementId;
                }

                // 2. Bật độ chi tiết Fine
                try { v.DetailLevel = ViewDetailLevel.Fine; } catch { }

                // 3. Đổi Discipline sang Coordination hoặc Electrical để thấy rõ toàn bộ MEP
                try { v.Discipline = ViewDiscipline.Coordination; } catch { }

                // 4. Bật hiển thị toàn bộ các Category Hệ Điện & MEP
                var catsToShow = new[]
                {
                    BuiltInCategory.OST_CableTray, BuiltInCategory.OST_CableTrayFitting,
                    BuiltInCategory.OST_Conduit, BuiltInCategory.OST_ConduitFitting,
                    BuiltInCategory.OST_ElectricalEquipment, BuiltInCategory.OST_ElectricalFixtures,
                    BuiltInCategory.OST_LightingFixtures, BuiltInCategory.OST_LightingDevices,
                    BuiltInCategory.OST_FireAlarmDevices, BuiltInCategory.OST_DataDevices,
                    BuiltInCategory.OST_TelephoneDevices, BuiltInCategory.OST_CommunicationDevices,
                    BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_DuctFitting,
                    BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_PipeFitting
                };
                foreach (var bic in catsToShow)
                {
                    try
                    {
                        Category cat = doc.Settings.Categories.get_Item(bic);
                        if (cat != null && v.CanCategoryBeHidden(cat.Id))
                            v.SetCategoryHidden(cat.Id, false);
                    }
                    catch { }
                }

                // 5. Nếu là mặt bằng 2D -> nâng View Range lên 3600mm để thấy cả Máng cáp & Đèn trên trần
                if (v is ViewPlan vp)
                {
                    try
                    {
                        PlanViewRange vr = vp.GetViewRange();
                        vr.SetOffset(PlanViewPlane.TopClipPlane, RevitUnitUtils.MmToFeet(3800));
                        vr.SetOffset(PlanViewPlane.CutPlane, RevitUnitUtils.MmToFeet(2900));
                        vr.SetOffset(PlanViewPlane.BottomClipPlane, RevitUnitUtils.MmToFeet(-200));
                        vr.SetOffset(PlanViewPlane.ViewDepthPlane, RevitUnitUtils.MmToFeet(-500));
                        vp.SetViewRange(vr);
                    }
                    catch { }
                }

                t.Commit();
            }
            return $"Đã bật hiển thị Full Hệ Điện (Fine + Mở VV + Nâng View Range) cho View '{v.Name}'!";
        }

        public static string OpenOrCreateElectrical3DView(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            View3D v3d = new FilteredElementCollector(doc)
                .OfClass(typeof(View3D))
                .Cast<View3D>()
                .FirstOrDefault(x => !x.IsTemplate && x.Name.Equals("3D - NTT HE DIEN", StringComparison.OrdinalIgnoreCase));

            if (v3d == null)
            {
                using (Transaction t = new Transaction(doc, "NTT Revit AI - Tạo View 3D Hệ Điện"))
                {
                    t.Start();
                    ViewFamilyType vft = new FilteredElementCollector(doc)
                        .OfClass(typeof(ViewFamilyType))
                        .Cast<ViewFamilyType>()
                        .FirstOrDefault(x => x.ViewFamily == ViewFamily.ThreeDimensional);
                    if (vft == null) { t.RollBack(); return "Không tìm thấy ViewFamilyType 3D."; }
                    v3d = View3D.CreateIsometric(doc, vft.Id);
                    try { v3d.Name = "3D - NTT HE DIEN"; } catch { }
                    try { v3d.DetailLevel = ViewDetailLevel.Fine; } catch { }
                    try { v3d.DisplayStyle = DisplayStyle.ShadingWithEdges; } catch { }
                    t.Commit();
                }
            }

            uidoc.ActiveView = v3d;
            try
            {
                var uiv = uidoc.GetOpenUIViews().FirstOrDefault(x => x.ViewId == v3d.Id);
                uiv?.ZoomToFit();
            }
            catch { }

            return $"Đã mở View 3D '{v3d.Name}' (Fine + Shaded + Zoom Fit)!";
        }

        public static string OpenOrCreateElectrical2DPlanView(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            var plans = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewPlan))
                .Cast<ViewPlan>()
                .Where(x => !x.IsTemplate && x.ViewType == ViewType.FloorPlan)
                .ToList();

            ViewPlan vp = plans.FirstOrDefault(x => x.Name.IndexOf("Power", StringComparison.OrdinalIgnoreCase) >= 0)
                       ?? plans.FirstOrDefault(x => x.Name.IndexOf("Lighting", StringComparison.OrdinalIgnoreCase) >= 0)
                       ?? plans.FirstOrDefault(x => x.Name.IndexOf("Level 1", StringComparison.OrdinalIgnoreCase) >= 0)
                       ?? plans.OrderBy(x => x.GenLevel?.Elevation ?? 0).FirstOrDefault();

            if (vp == null)
            {
                Level lvl = RevitUnitUtils.FindLevel(doc);
                if (lvl == null) return "Không tìm thấy Level để tạo Mặt Bằng 2D.";

                using (Transaction t = new Transaction(doc, "NTT Revit AI - Tạo Mặt Bằng 2D Hệ Điện"))
                {
                    t.Start();
                    ViewFamilyType vft = new FilteredElementCollector(doc)
                        .OfClass(typeof(ViewFamilyType))
                        .Cast<ViewFamilyType>()
                        .FirstOrDefault(x => x.ViewFamily == ViewFamily.FloorPlan);
                    if (vft == null) { t.RollBack(); return "Không tìm thấy ViewFamilyType FloorPlan."; }
                    vp = ViewPlan.Create(doc, vft.Id, lvl.Id);
                    try { vp.Name = $"2D - NTT HE DIEN ({lvl.Name})"; } catch { }
                    t.Commit();
                }
            }

            // Đảm bảo View 2D hiển thị rõ nét (Fine + nâng View Range thấy cả máng cáp/đèn trần)
            using (Transaction t = new Transaction(doc, "NTT Revit AI - Tối ưu hiển thị 2D"))
            {
                t.Start();
                try { vp.DetailLevel = ViewDetailLevel.Fine; } catch { }
                try
                {
                    PlanViewRange vr = vp.GetViewRange();
                    vr.SetOffset(PlanViewPlane.TopClipPlane, RevitUnitUtils.MmToFeet(3800));
                    vr.SetOffset(PlanViewPlane.CutPlane, RevitUnitUtils.MmToFeet(2900));
                    vr.SetOffset(PlanViewPlane.BottomClipPlane, RevitUnitUtils.MmToFeet(-200));
                    vr.SetOffset(PlanViewPlane.ViewDepthPlane, RevitUnitUtils.MmToFeet(-500));
                    vp.SetViewRange(vr);
                }
                catch { }
                t.Commit();
            }

            uidoc.ActiveView = vp;
            try
            {
                var uiv = uidoc.GetOpenUIViews().FirstOrDefault(x => x.ViewId == vp.Id);
                uiv?.ZoomToFit();
            }
            catch { }

            return $"Đã chuyển sang Mặt Bằng 2D '{vp.Name}' (Fine + View Range thấy trần)!";
        }

        public static string ResolveElectricalLibraryPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string[] candidates =
            {
                Path.Combine(appData, "Autodesk", "Revit", "Addins", "2025", "Libraries", "Electrical"),
                @"D:\01. NGUYEN TAN TAI\CODING AI\01.ANTI__TO_GITBUB\CAD_TO_REVIT\Libraries\Electrical"
            };
            foreach (string c in candidates)
            {
                if (Directory.Exists(c) && Directory.GetFiles(c, "*.rfa", SearchOption.AllDirectories).Length > 0)
                    return c;
            }
            return candidates[0];
        }

        public static string LoadAllVnElectricalFamilies(Document doc)
        {
            string libDir = ResolveElectricalLibraryPath();
            if (!Directory.Exists(libDir))
                return "Không tìm thấy thư viện Family Hệ Điện tại: " + libDir;

            string[] files = Directory.GetFiles(libDir, "*.rfa", SearchOption.AllDirectories);
            int loaded = 0;
            var opts = new SimpleFamilyLoadOpts();

            using (Transaction t = new Transaction(doc, "NTT Revit AI - Nạp 72 Family Hệ Điện VN"))
            {
                t.Start();
                foreach (string f in files)
                {
                    try
                    {
                        if (doc.LoadFamily(f, opts, out _)) loaded++;
                    }
                    catch { }
                }
                t.Commit();
            }

            int sysTypes = EnsureVnElectricalSystemTypes(doc, loadMissingFittings: false);
            return $"Đã nạp thư viện Hệ Điện VN ({files.Length} .rfa, nạp mới {loaded}) & cấu hình {sysTypes} hệ Thang/Máng/Ống chuẩn VN (Co vát góc thực tế)!";
        }

        /// <summary>
        /// Tạo & gán Routing Preferences cho đủ 7 loại Thang/Máng cáp VN (gắn Co vát góc thực tế HT_E_Trunking/HT_E_Ladder)
        /// và 9 loại Ống Điện VN (uPVC/EMT/IMC/RMC/Ruột Gà/HDPE).
        /// </summary>
        public static int EnsureVnElectricalSystemTypes(Document doc, bool loadMissingFittings = true)
        {
            if (loadMissingFittings)
            {
                string libDir = ResolveElectricalLibraryPath();
                if (Directory.Exists(libDir))
                {
                    var subDirs = new[]
                    {
                        Path.Combine(libDir, "01_Thang_Mang_Cap_Fittings"),
                        Path.Combine(libDir, "02_Ong_Dien_Conduit_Fittings")
                    };
                    var opts = new SimpleFamilyLoadOpts();
                    using (Transaction tl = new Transaction(doc, "NTT Revit AI - Nạp Phụ Kiện Máng & Ống VN"))
                    {
                        tl.Start();
                        foreach (string sd in subDirs)
                        {
                            if (!Directory.Exists(sd)) continue;
                            foreach (string f in Directory.GetFiles(sd, "*.rfa"))
                            {
                                try { doc.LoadFamily(f, opts, out _); } catch { }
                            }
                        }
                        tl.Commit();
                    }
                }
            }

            int configured = 0;
            using (Transaction t = new Transaction(doc, "NTT Revit AI - Cấu Hình 16 Hệ Thang Máng & Ống Điện VN"))
            {
                t.Start();

                // --- 1. CẤU HÌNH 7 LOẠI THANG MÁNG CÁP VN (GẮN CO VÁT GÓC THỰC TẾ HT_E) ---
                FamilySymbol symLadderElbow90 = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "HT_E_Ladder Horizontal_Elbow 90");
                FamilySymbol symLadderTee = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "HT_E_Ladder Horizontal_Tee");
                FamilySymbol symLadderCross = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "HT_E_Ladder Horizontal_Cross");
                FamilySymbol symLadderRed = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "HT_E_Ladder Horizontal_Reducer");
                FamilySymbol symLadderUnion = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "HT_E_Horizoatal Ladder_Union");
                FamilySymbol symLadderVOut = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "HT_E_Ladder Vertical Outside_Elbow");
                FamilySymbol symLadderVIn = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "VN_E_Ladder_Vertical_Inside_Elbow") ?? symLadderVOut;

                FamilySymbol symTrunkElbow90 = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "HT_E_Trunking Horizontal_Elbow 90")
                    ?? FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "HT_E_Trunking Horizontal_Elbow");
                FamilySymbol symTrunkTee = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "HT_E_Trunking Horizontal_Tee");
                FamilySymbol symTrunkCross = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "HT_E_Trunking Horizontal_Cross");
                FamilySymbol symTrunkRed = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "HT_E_Trunking Horizontal_Reducer");
                FamilySymbol symTrunkUnion = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "HT_E_Trunking Channel_Union");
                FamilySymbol symTrunkVOut = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "HT_E_Trunking Vertical_Elbow")
                    ?? FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "VN_E_Trunking_Vertical_Outside_Elbow");
                FamilySymbol symTrunkVIn = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "VN_E_Trunking_Vertical_Inside_Elbow") ?? symTrunkVOut;

                FamilySymbol symWireElbow = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "VN_E_WireMesh_Elbow_90") ?? symTrunkElbow90;
                FamilySymbol symWireTee = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "VN_E_WireMesh_Tee") ?? symTrunkTee;
                FamilySymbol symWireCross = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "VN_E_WireMesh_Cross") ?? symTrunkCross;
                FamilySymbol symWireRed = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "VN_E_WireMesh_Reducer") ?? symTrunkRed;
                FamilySymbol symWireUnion = FindFittingSymbol(doc, BuiltInCategory.OST_CableTrayFitting, "VN_E_WireMesh_Union") ?? symTrunkUnion;

                var allTrayTypes = new FilteredElementCollector(doc)
                    .OfClass(typeof(CableTrayType))
                    .Cast<CableTrayType>()
                    .Where(x => x.IsWithFitting)
                    .ToList();

                CableTrayType baseLadder = allTrayTypes.FirstOrDefault(x => x.ShapeType == CableTrayShape.Ladder) ?? allTrayTypes.FirstOrDefault();
                CableTrayType baseChannel = allTrayTypes.FirstOrDefault(x => x.ShapeType == CableTrayShape.Channel) ?? allTrayTypes.FirstOrDefault();

                if (baseLadder != null || baseChannel != null)
                {
                    // Tạo 3 vật liệu chuẩn Bến Thành giúp phân biệt rõ 3 hệ trên 2D & 3D:
                    // 1. Thang Cáp (Cable Ladder): Sơn tĩnh điện Cam Bến Thành + thanh ngang bước 300mm
                    // 2. Máng Cáp kín có nắp (Cable Trunking): Thân máng kín sơn ghi sáng / tôn mạ kẽm phẳng
                    // 3. Khay Cáp đột lỗ (Perforated Cable Tray): Tôn mạ kẽm + họa tiết lỗ đột bề mặt 2D/3D
                    ElementId matLadder = GetOrCreateTrayMaterial(doc, "VN_Thang_Cap_BenThanh_Cam", new Color(235, 115, 25), perforated: false);
                    ElementId matTrunking = GetOrCreateTrayMaterial(doc, "VN_Mang_Cap_Trunking_Kin", new Color(200, 210, 220), perforated: false);
                    ElementId matPerforated = GetOrCreateTrayMaterial(doc, "VN_Khay_Cap_Dot_Lo", new Color(175, 198, 218), perforated: true);

                    var traySpecs = new[]
                    {
                        ("VN - Thang Cáp Điện Động Lực (Ladder)", CableTrayShape.Ladder, matLadder, symLadderElbow90, symLadderVIn, symLadderVOut, symLadderTee, symLadderCross, symLadderRed, symLadderUnion),
                        ("VN - Thang Cáp Điện Nhẹ (ELV Ladder)", CableTrayShape.Ladder, matLadder, symLadderElbow90, symLadderVIn, symLadderVOut, symLadderTee, symLadderCross, symLadderRed, symLadderUnion),
                        ("VN - Máng Cáp Có Nắp (Trunking)", CableTrayShape.Channel, matTrunking, symTrunkElbow90, symTrunkVIn, symTrunkVOut, symTrunkTee, symTrunkCross, symTrunkRed, symTrunkUnion),
                        ("VN - Máng Cáp Đột Lỗ (Khay Cáp)", CableTrayShape.Channel, matPerforated, symTrunkElbow90, symTrunkVIn, symTrunkVOut, symTrunkTee, symTrunkCross, symTrunkRed, symTrunkUnion),
                        ("VN - Máng Cáp Điện Nhẹ (ELV Trunking)", CableTrayShape.Channel, matTrunking, symTrunkElbow90, symTrunkVIn, symTrunkVOut, symTrunkTee, symTrunkCross, symTrunkRed, symTrunkUnion),
                        ("VN - Máng Cáp Báo Cháy (PCCC)", CableTrayShape.Channel, matLadder, symTrunkElbow90, symTrunkVIn, symTrunkVOut, symTrunkTee, symTrunkCross, symTrunkRed, symTrunkUnion),
                        ("VN - Máng Cáp Lưới (Wire Mesh)", CableTrayShape.Channel, matPerforated, symWireElbow, symTrunkVIn, symTrunkVOut, symWireTee, symWireCross, symWireRed, symWireUnion)
                    };

                    foreach (var s in traySpecs)
                    {
                        CableTrayType tmpl = s.Item2 == CableTrayShape.Ladder ? (baseLadder ?? baseChannel) : (baseChannel ?? baseLadder);
                        CableTrayType ct = GetOrDuplicateTrayType(doc, tmpl, s.Item1);
                        if (ct == null) continue;
                        if (s.Item3 != null && s.Item3 != ElementId.InvalidElementId)
                        {
                            try
                            {
                                Parameter mp = ct.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM);
                                if (mp != null && !mp.IsReadOnly) mp.Set(s.Item3);
                            }
                            catch { }
                        }
                        SetTypeParamId(ct, BuiltInParameter.RBS_CURVETYPE_DEFAULT_HORIZONTAL_BEND_PARAM, s.Item4);
                        SetTypeParamId(ct, BuiltInParameter.RBS_CURVETYPE_DEFAULT_ELBOWUP_PARAM, s.Item5);
                        SetTypeParamId(ct, BuiltInParameter.RBS_CURVETYPE_DEFAULT_ELBOWDOWN_PARAM, s.Item6);
                        SetTypeParamId(ct, BuiltInParameter.RBS_CURVETYPE_DEFAULT_TEE_PARAM, s.Item7);
                        SetTypeParamId(ct, BuiltInParameter.RBS_CURVETYPE_DEFAULT_CROSS_PARAM, s.Item8);
                        SetTypeParamId(ct, BuiltInParameter.RBS_CURVETYPE_DEFAULT_TRANSITION_PARAM, s.Item9);
                        SetTypeParamId(ct, BuiltInParameter.RBS_CURVETYPE_DEFAULT_UNION_PARAM, s.Item10);
                        configured++;
                    }
                }

                // --- 2. CẤU HÌNH 9 LOẠI ỐNG ĐIỆN VN ---
                FamilySymbol symPvcElbowCS = FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "HT_E_Conduit Elbow", "CS")
                    ?? FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "HT_E_Conduit Elbow");
                FamilySymbol symPvcElbowOC = FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "HT_E_Conduit Elbow", "OC") ?? symPvcElbowCS;
                FamilySymbol symPvcTeeCS = FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "HT_E_Conduit Junction Box 3Way_Tee", "CS")
                    ?? FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "VN_E_Conduit_Tee_Standard");
                FamilySymbol symPvcTeeOC = FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "HT_E_Conduit Junction Box 3Way_Tee", "OC") ?? symPvcTeeCS;
                FamilySymbol symPvcCrossCS = FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "HT_E_Conduit Junction Box 4Way_Cross", "CS")
                    ?? FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "VN_E_Conduit_Cross_Standard");
                FamilySymbol symPvcCrossOC = FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "HT_E_Conduit Junction Box 4Way_Cross", "OC") ?? symPvcCrossCS;
                FamilySymbol symPvcUnion = FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "M_Conduit Coupling - PVC")
                    ?? FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "VN_E_Conduit_Union_Steel");

                FamilySymbol symSteelElbow = FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "VN_E_Conduit_Elbow_Steel_EMT") ?? symPvcElbowCS;
                FamilySymbol symSteelTee = FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "VN_E_Conduit_Tee_Standard") ?? symPvcTeeCS;
                FamilySymbol symSteelCross = FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "VN_E_Conduit_Cross_Standard") ?? symPvcCrossCS;
                FamilySymbol symCondRed = FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "VN_E_Conduit_Transition_Reducer");
                FamilySymbol symSteelUnion = FindFittingSymbol(doc, BuiltInCategory.OST_ConduitFitting, "VN_E_Conduit_Union_Steel") ?? symPvcUnion;

                ConduitType baseCond = new FilteredElementCollector(doc)
                    .OfClass(typeof(ConduitType))
                    .Cast<ConduitType>()
                    .FirstOrDefault(x => x.IsWithFitting);

                if (baseCond != null)
                {
                    var condSpecs = new[]
                    {
                        ("VN - Ống uPVC Chiếu Sáng (CS)", symPvcElbowCS, symPvcTeeCS, symPvcCrossCS, symCondRed, symPvcUnion),
                        ("VN - Ống uPVC Ổ Cắm (OC)", symPvcElbowOC, symPvcTeeOC, symPvcCrossOC, symCondRed, symPvcUnion),
                        ("VN - Ống uPVC Điện Nhẹ (ELV)", symPvcElbowCS, symPvcTeeCS, symPvcCrossCS, symCondRed, symPvcUnion),
                        ("VN - Ống Thép Trơn EMT", symSteelElbow, symSteelTee, symSteelCross, symCondRed, symSteelUnion),
                        ("VN - Ống Thép Ren IMC", symSteelElbow, symSteelTee, symSteelCross, symCondRed, symSteelUnion),
                        ("VN - Ống Thép Dày RMC", symSteelElbow, symSteelTee, symSteelCross, symCondRed, symSteelUnion),
                        ("VN - Ống Thép Báo Cháy", symSteelElbow, symSteelTee, symSteelCross, symCondRed, symSteelUnion),
                        ("VN - Ống Ruột Gà Lõi Thép", symSteelElbow, symSteelTee, symSteelCross, symCondRed, symSteelUnion),
                        ("VN - Ống Xoắn HDPE Đi Ngầm", symPvcElbowOC, symPvcTeeOC, symPvcCrossOC, symCondRed, symPvcUnion)
                    };

                    foreach (var s in condSpecs)
                    {
                        ConduitType ct = GetOrDuplicateConduitType(doc, baseCond, s.Item1);
                        if (ct == null) continue;
                        SetTypeParamId(ct, BuiltInParameter.RBS_CURVETYPE_DEFAULT_BEND_PARAM, s.Item2);
                        SetTypeParamId(ct, BuiltInParameter.RBS_CURVETYPE_DEFAULT_TEE_PARAM, s.Item3);
                        SetTypeParamId(ct, BuiltInParameter.RBS_CURVETYPE_DEFAULT_CROSS_PARAM, s.Item4);
                        SetTypeParamId(ct, BuiltInParameter.RBS_CURVETYPE_DEFAULT_TRANSITION_PARAM, s.Item5);
                        SetTypeParamId(ct, BuiltInParameter.RBS_CURVETYPE_DEFAULT_UNION_PARAM, s.Item6);
                        configured++;
                    }
                }

                t.Commit();
            }

            return configured;
        }

        private static FamilySymbol FindFittingSymbol(Document doc, BuiltInCategory bic, string famNamePart, string typeHint = null)
        {
            var syms = new FilteredElementCollector(doc)
                .OfCategory(bic)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Where(s => s.FamilyName.IndexOf(famNamePart, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
            if (syms.Count == 0) return null;
            if (!string.IsNullOrEmpty(typeHint))
            {
                var exact = syms.FirstOrDefault(s => s.Name.IndexOf(typeHint, StringComparison.OrdinalIgnoreCase) >= 0);
                if (exact != null) return exact;
            }
            return syms.First();
        }

        private static CableTrayType GetOrDuplicateTrayType(Document doc, CableTrayType tmpl, string name)
        {
            var existing = new FilteredElementCollector(doc).OfClass(typeof(CableTrayType)).Cast<CableTrayType>()
                .FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;
            try { return tmpl.Duplicate(name) as CableTrayType; } catch { return null; }
        }

        private static ConduitType GetOrDuplicateConduitType(Document doc, ConduitType tmpl, string name)
        {
            var existing = new FilteredElementCollector(doc).OfClass(typeof(ConduitType)).Cast<ConduitType>()
                .FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;
            try { return tmpl.Duplicate(name) as ConduitType; } catch { return null; }
        }

        private static void SetTypeParamId(ElementType et, BuiltInParameter bip, FamilySymbol sym)
        {
            if (et == null || sym == null) return;
            try
            {
                Parameter p = et.get_Parameter(bip);
                if (p != null && !p.IsReadOnly) p.Set(sym.Id);
            }
            catch { }
        }

        private static ElementId GetOrCreateTrayMaterial(Document doc, string matName, Color rgb, bool perforated)
        {
            try
            {
                Material mat = new FilteredElementCollector(doc)
                    .OfClass(typeof(Material))
                    .Cast<Material>()
                    .FirstOrDefault(m => m.Name.Equals(matName, StringComparison.OrdinalIgnoreCase));

                if (mat == null)
                {
                    ElementId id = Material.Create(doc, matName);
                    mat = doc.GetElement(id) as Material;
                }
                if (mat == null) return ElementId.InvalidElementId;

                mat.Color = rgb;
                mat.UseRenderAppearanceForShading = false;

                if (perforated)
                {
                    // Tạo Model FillPattern dạng lỗ đột khay cáp (bước ngang 35mm x dọc 65mm) để hiện rõ trên cả 2D & 3D!
                    string patName = "VN_KhayCap_DotLo_Pattern";
                    FillPatternElement fpe = new FilteredElementCollector(doc)
                        .OfClass(typeof(FillPatternElement))
                        .Cast<FillPatternElement>()
                        .FirstOrDefault(f => f.Name.Equals(patName, StringComparison.OrdinalIgnoreCase));

                    if (fpe == null)
                    {
                        var fp = new FillPattern(patName, FillPatternTarget.Model, FillPatternHostOrientation.ToHost);
                        var g1 = new FillGrid(0.0, RevitUnitUtils.MmToFeet(40));
                        g1.SetSegments(new List<double> { RevitUnitUtils.MmToFeet(32), RevitUnitUtils.MmToFeet(18) });
                        var g2 = new FillGrid(Math.PI / 2.0, RevitUnitUtils.MmToFeet(50));
                        g2.SetSegments(new List<double> { RevitUnitUtils.MmToFeet(12), RevitUnitUtils.MmToFeet(28) });
                        fp.SetFillGrids(new List<FillGrid> { g1, g2 });
                        fpe = FillPatternElement.Create(doc, fp);
                    }

                    if (fpe != null)
                    {
                        mat.SurfaceForegroundPatternId = fpe.Id;
                        mat.SurfaceForegroundPatternColor = new Color(60, 70, 85);
                    }
                }

                return mat.Id;
            }
            catch
            {
                return ElementId.InvalidElementId;
            }
        }

        public static void QuickPlaceFamilyByKeyword(UIDocument uidoc, string familyKeyword)
        {
            Document doc = uidoc.Document;
            FamilySymbol sym = new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .FirstOrDefault(s => s.FamilyName.IndexOf(familyKeyword, StringComparison.OrdinalIgnoreCase) >= 0);

            if (sym == null)
            {
                // Tự động tìm & nạp từ thư viện .rfa
                string libDir = ResolveElectricalLibraryPath();
                if (Directory.Exists(libDir))
                {
                    string rfa = Directory.GetFiles(libDir, "*.rfa", SearchOption.AllDirectories)
                        .FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).IndexOf(familyKeyword, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!string.IsNullOrEmpty(rfa))
                    {
                        using (Transaction t = new Transaction(doc, "NTT Revit AI - Nạp Family"))
                        {
                            t.Start();
                            doc.LoadFamily(rfa, new SimpleFamilyLoadOpts(), out _);
                            t.Commit();
                        }
                        sym = new FilteredElementCollector(doc)
                            .OfClass(typeof(FamilySymbol))
                            .Cast<FamilySymbol>()
                            .FirstOrDefault(s => s.FamilyName.IndexOf(familyKeyword, StringComparison.OrdinalIgnoreCase) >= 0);
                    }
                }
            }

            if (sym == null)
            {
                TaskDialog.Show("NTT REVIT AI", $"Chưa tìm thấy Family khớp '{familyKeyword}'. Hãy bấm nút 'Nạp Full 72 Family Hệ Điện' trước.");
                return;
            }

            try
            {
                uidoc.PromptForFamilyInstancePlacement(sym);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { }
            catch (Exception ex)
            {
                TaskDialog.Show("NTT REVIT AI", $"Đã nạp Family '{sym.FamilyName}'.\n(Lưu ý đặt: {ex.Message})");
            }
        }
    }
}
