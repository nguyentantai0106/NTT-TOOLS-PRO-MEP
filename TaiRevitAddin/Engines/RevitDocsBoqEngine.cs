using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaiRevitAddin.Core;

namespace TaiRevitAddin.Engines
{
    public static class RevitDocsBoqEngine
    {
        public static object AutoTagView(Document doc, JsonElement args)
        {
            View view = doc.ActiveView;
            if (view == null || view.ViewType == ViewType.ThreeD || view.ViewType == ViewType.Schedule)
                return new { success = false, error = "Vui lòng chuyển sang View Mặt Bằng / Mặt Cắt (2D View) để thực hiện Auto Tag." };

            string categoryFilter = RevitUnitUtils.GetJsonString(args, "category", "Cable Trays");
            bool addLeader = RevitUnitUtils.GetJsonBool(args, "add_leader", false);
            double offsetMm = RevitUnitUtils.GetJsonDouble(args, "offset_mm", 300.0);

            var existingTaggedIds = new HashSet<long>();
            foreach (IndependentTag tag in new FilteredElementCollector(doc, view.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
            {
                try
                {
                    foreach (ElementId lid in tag.GetTaggedLocalElementIds())
                        existingTaggedIds.Add(lid.Value);
                }
                catch { }
            }

            var targets = new FilteredElementCollector(doc, view.Id)
                .WhereElementIsNotElementType()
                .Where(e => e.Category != null &&
                            e.Category.Name.IndexOf(categoryFilter, StringComparison.OrdinalIgnoreCase) >= 0 &&
                            !existingTaggedIds.Contains(e.Id.Value))
                .ToList();

            int taggedCount = 0;
            int skipped = 0;
            XYZ offsetVec = new XYZ(RevitUnitUtils.MmToFeet(offsetMm), RevitUnitUtils.MmToFeet(offsetMm), 0);

            using (Transaction t = new Transaction(doc, $"NTT Revit AI - Auto Tag {categoryFilter}"))
            {
                t.Start();
                foreach (Element el in targets)
                {
                    try
                    {
                        XYZ pt = GetAnchorPoint(el);
                        if (pt == null) { skipped++; continue; }
                        IndependentTag.Create(doc, view.Id, new Reference(el), addLeader, TagMode.TM_ADDBY_CATEGORY, TagOrientation.Horizontal, pt + offsetVec);
                        taggedCount++;
                    }
                    catch { skipped++; }
                }
                t.Commit();
            }

            return new
            {
                success = true,
                view = view.Name,
                category = categoryFilter,
                tagged_count = taggedCount,
                skipped_count = skipped
            };
        }

        public static object CreateViewOrSheet(Document doc, JsonElement args)
        {
            string kind = RevitUnitUtils.GetJsonString(args, "kind", "floor_plan").ToLowerInvariant();
            string name = RevitUnitUtils.GetJsonString(args, "name", "");
            string levelName = RevitUnitUtils.GetJsonString(args, "level_name", "");
            string sheetNumber = RevitUnitUtils.GetJsonString(args, "sheet_number", "E-101");

            using (Transaction t = new Transaction(doc, $"NTT Revit AI - Tạo {kind}"))
            {
                t.Start();
                if (kind == "sheet")
                {
                    ElementId tbId = new FilteredElementCollector(doc)
                        .OfCategory(BuiltInCategory.OST_TitleBlocks)
                        .WhereElementIsElementType()
                        .FirstElementId();
                    ViewSheet sheet = ViewSheet.Create(doc, tbId ?? ElementId.InvalidElementId);
                    if (!string.IsNullOrEmpty(sheetNumber))
                    {
                        try { sheet.SheetNumber = sheetNumber; } catch { }
                    }
                    if (!string.IsNullOrEmpty(name))
                    {
                        try { sheet.Name = name; } catch { }
                    }
                    t.Commit();
                    return new { success = true, kind = "sheet", id = sheet.Id.Value, sheet_number = sheet.SheetNumber, name = sheet.Name };
                }
                else if (kind == "3d")
                {
                    ViewFamilyType vft = new FilteredElementCollector(doc)
                        .OfClass(typeof(ViewFamilyType))
                        .Cast<ViewFamilyType>()
                        .FirstOrDefault(x => x.ViewFamily == ViewFamily.ThreeDimensional);
                    if (vft == null) { t.RollBack(); return new { success = false, error = "Không tìm thấy ViewFamilyType 3D." }; }
                    View3D v3d = View3D.CreateIsometric(doc, vft.Id);
                    if (!string.IsNullOrEmpty(name)) { try { v3d.Name = name; } catch { } }
                    t.Commit();
                    return new { success = true, kind = "3d", id = v3d.Id.Value, name = v3d.Name };
                }
                else
                {
                    Level lvl = RevitUnitUtils.FindLevel(doc, levelName);
                    if (lvl == null) { t.RollBack(); return new { success = false, error = "Không tìm thấy Level." }; }
                    ViewFamily targetVf = kind == "ceiling_plan" ? ViewFamily.CeilingPlan : ViewFamily.FloorPlan;
                    ViewFamilyType vft = new FilteredElementCollector(doc)
                        .OfClass(typeof(ViewFamilyType))
                        .Cast<ViewFamilyType>()
                        .FirstOrDefault(x => x.ViewFamily == targetVf);
                    if (vft == null) { t.RollBack(); return new { success = false, error = $"Không tìm thấy ViewFamilyType {targetVf}." }; }
                    ViewPlan vp = ViewPlan.Create(doc, vft.Id, lvl.Id);
                    if (!string.IsNullOrEmpty(name)) { try { vp.Name = name; } catch { } }
                    t.Commit();
                    return new { success = true, kind, id = vp.Id.Value, name = vp.Name, level = lvl.Name };
                }
            }
        }

        public static object ExportBoqCsv(Document doc, JsonElement args)
        {
            string outPath = RevitUnitUtils.GetJsonString(args, "output_path", "");
            string categoryFilter = RevitUnitUtils.GetJsonString(args, "category", "");

            if (string.IsNullOrWhiteSpace(outPath))
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string safeTitle = string.IsNullOrWhiteSpace(doc.Title) ? "Revit_Project" : doc.Title;
                foreach (char c in Path.GetInvalidFileNameChars()) safeTitle = safeTitle.Replace(c, '_');
                outPath = Path.Combine(desktop, $"BOQ_{safeTitle}_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            }

            var targetCategories = new[]
            {
                BuiltInCategory.OST_CableTray, BuiltInCategory.OST_CableTrayFitting,
                BuiltInCategory.OST_Conduit, BuiltInCategory.OST_ConduitFitting,
                BuiltInCategory.OST_ElectricalEquipment, BuiltInCategory.OST_ElectricalFixtures,
                BuiltInCategory.OST_LightingFixtures, BuiltInCategory.OST_LightingDevices,
                BuiltInCategory.OST_FireAlarmDevices, BuiltInCategory.OST_DataDevices,
                BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_DuctTerminal,
                BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_Sprinklers,
                BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_PlumbingFixtures
            };

            var groups = new Dictionary<string, (string Cat, string FamilyType, string Size, string Level, int Count, double TotalLengthM)>();
            int totalElements = 0;

            foreach (var bic in targetCategories)
            {
                Category catObj = doc.Settings.Categories.get_Item(bic);
                string catName = catObj?.Name ?? bic.ToString();
                if (!string.IsNullOrEmpty(categoryFilter) &&
                    catName.IndexOf(categoryFilter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var elems = new FilteredElementCollector(doc)
                    .OfCategory(bic)
                    .WhereElementIsNotElementType()
                    .ToList();

                foreach (Element el in elems)
                {
                    totalElements++;
                    ElementType et = doc.GetElement(el.GetTypeId()) as ElementType;
                    string famType = et != null ? $"{et.FamilyName} : {et.Name}" : el.Name;
                    string sizeStr = el.get_Parameter(BuiltInParameter.RBS_CALCULATED_SIZE)?.AsString()
                                  ?? el.get_Parameter(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)?.AsValueString()
                                  ?? "-";

                    string lvlName = "";
                    ElementId lid = el.LevelId;
                    if (lid == null || lid == ElementId.InvalidElementId)
                    {
                        Parameter lp = el.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM)
                                    ?? el.get_Parameter(BuiltInParameter.FAMILY_LEVEL_PARAM);
                        if (lp != null && lp.StorageType == StorageType.ElementId) lid = lp.AsElementId();
                    }
                    if (lid != null && lid != ElementId.InvalidElementId)
                        lvlName = doc.GetElement(lid)?.Name ?? "";

                    double lenM = 0.0;
                    if (el.Location is LocationCurve lc && lc.Curve != null)
                        lenM = RevitUnitUtils.FeetToMm(lc.Curve.Length) / 1000.0;
                    else
                    {
                        Parameter lenP = el.get_Parameter(BuiltInParameter.CURVE_ELEM_LENGTH);
                        if (lenP != null && lenP.HasValue)
                            lenM = RevitUnitUtils.FeetToMm(lenP.AsDouble()) / 1000.0;
                    }

                    string key = $"{catName}|{famType}|{sizeStr}|{lvlName}";
                    if (groups.TryGetValue(key, out var acc))
                        groups[key] = (acc.Cat, acc.FamilyType, acc.Size, acc.Level, acc.Count + 1, acc.TotalLengthM + lenM);
                    else
                        groups[key] = (catName, famType, sizeStr, lvlName, 1, lenM);
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            var sb = new StringBuilder();
            sb.AppendLine("STT,Hạng Mục (Category),Chủng Loại (Family : Type),Kích Thước (Size),Tầng (Level),Số Lượng (Cái/Đoạn),Tổng Chiều Dài (m)");

            var rows = groups.Values
                .OrderBy(r => r.Cat)
                .ThenBy(r => r.FamilyType)
                .ThenBy(r => r.Size)
                .ToList();

            int stt = 1;
            foreach (var r in rows)
            {
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0},\"{1}\",\"{2}\",\"{3}\",\"{4}\",{5},{6:F2}",
                    stt++,
                    r.Cat.Replace("\"", "\"\""),
                    r.FamilyType.Replace("\"", "\"\""),
                    r.Size.Replace("\"", "\"\""),
                    r.Level.Replace("\"", "\"\""),
                    r.Count,
                    r.TotalLengthM));
            }

            // UTF-8 with BOM so Excel displays Vietnamese perfectly
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true));

            var preview = rows.Take(40).Select(r => new
            {
                category = r.Cat,
                family_type = r.FamilyType,
                size = r.Size,
                level = r.Level,
                count = r.Count,
                total_length_m = Math.Round(r.TotalLengthM, 2)
            }).ToList();

            return new
            {
                success = true,
                output_csv = outPath,
                total_elements_scanned = totalElements,
                grouped_rows = rows.Count,
                preview
            };
        }

        private static XYZ GetAnchorPoint(Element el)
        {
            if (el.Location is LocationPoint lp) return lp.Point;
            if (el.Location is LocationCurve lc && lc.Curve != null) return lc.Curve.Evaluate(0.5, true);
            BoundingBoxXYZ bb = el.get_BoundingBox(null);
            return bb != null ? (bb.Min + bb.Max) * 0.5 : null;
        }
    }
}
