using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaiRevitAddin.Core;

namespace TaiRevitAddin.Engines
{
    public static class RevitInspectorEngine
    {
        public static object GetProjectInfo(Document doc)
        {
            var levels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .Select(l => new
                {
                    id = l.Id.Value,
                    name = l.Name,
                    elevation_mm = Math.Round(RevitUnitUtils.FeetToMm(l.Elevation), 1)
                }).ToList();

            var grids = new FilteredElementCollector(doc)
                .OfClass(typeof(Grid))
                .Cast<Grid>()
                .Select(g => new { id = g.Id.Value, name = g.Name })
                .Take(100)
                .ToList();

            var categoryCounts = new Dictionary<string, int>();
            var keyCats = new[]
            {
                BuiltInCategory.OST_CableTray, BuiltInCategory.OST_CableTrayFitting,
                BuiltInCategory.OST_Conduit, BuiltInCategory.OST_ConduitFitting,
                BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_DuctTerminal,
                BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_Sprinklers,
                BuiltInCategory.OST_ElectricalEquipment, BuiltInCategory.OST_ElectricalFixtures,
                BuiltInCategory.OST_LightingFixtures, BuiltInCategory.OST_LightingDevices,
                BuiltInCategory.OST_FireAlarmDevices, BuiltInCategory.OST_MechanicalEquipment,
                BuiltInCategory.OST_PlumbingFixtures, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Columns,
                BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Rooms
            };
            foreach (var bic in keyCats)
            {
                int cnt = new FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType().GetElementCount();
                if (cnt > 0)
                {
                    Category cat = doc.Settings.Categories.get_Item(bic);
                    categoryCounts[cat?.Name ?? bic.ToString()] = cnt;
                }
            }

            return new
            {
                success = true,
                title = doc.Title,
                path = doc.PathName ?? "(Chưa lưu)",
                is_family_document = doc.IsFamilyDocument,
                active_view = new
                {
                    id = doc.ActiveView?.Id.Value ?? -1,
                    name = doc.ActiveView?.Name ?? "N/A",
                    type = doc.ActiveView?.ViewType.ToString() ?? "N/A",
                    level = doc.ActiveView?.GenLevel?.Name ?? ""
                },
                level_count = levels.Count,
                levels,
                grid_count = grids.Count,
                element_summary = categoryCounts
            };
        }

        public static object GetSelection(Document doc, UIDocument uidoc)
        {
            var selIds = uidoc.Selection.GetElementIds();
            var items = new List<object>();
            foreach (ElementId id in selIds.Take(100))
            {
                Element el = doc.GetElement(id);
                if (el == null) continue;
                items.Add(BuildElementSummary(doc, el, includeParams: true));
            }
            return new
            {
                success = true,
                selected_count = selIds.Count,
                returned_count = items.Count,
                elements = items
            };
        }

        public static object QueryElements(Document doc, JsonElement args)
        {
            string categoryFilter = RevitUnitUtils.GetJsonString(args, "category", "");
            string levelFilter = RevitUnitUtils.GetJsonString(args, "level_name", "");
            string search = RevitUnitUtils.GetJsonString(args, "search", "");
            bool activeViewOnly = RevitUnitUtils.GetJsonBool(args, "active_view_only", false);
            bool includeParams = RevitUnitUtils.GetJsonBool(args, "include_params", false);
            int limit = RevitUnitUtils.GetJsonInt(args, "limit", 100);
            if (limit <= 0 || limit > 500) limit = 100;

            FilteredElementCollector col = activeViewOnly && doc.ActiveView != null
                ? new FilteredElementCollector(doc, doc.ActiveView.Id)
                : new FilteredElementCollector(doc);

            col = col.WhereElementIsNotElementType();

            var results = new List<object>();
            int totalMatched = 0;

            foreach (Element el in col)
            {
                if (el.Category == null) continue;
                string catName = el.Category.Name ?? "";

                if (!string.IsNullOrEmpty(categoryFilter) &&
                    catName.IndexOf(categoryFilter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                if (!string.IsNullOrEmpty(levelFilter))
                {
                    string lvlName = GetElementLevelName(doc, el);
                    if (lvlName.IndexOf(levelFilter, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                }

                if (!string.IsNullOrEmpty(search))
                {
                    string typeName = GetElementTypeName(doc, el);
                    bool match = (el.Name ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                              || typeName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                              || catName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!match) continue;
                }

                totalMatched++;
                if (results.Count < limit)
                {
                    results.Add(BuildElementSummary(doc, el, includeParams));
                }
            }

            return new
            {
                success = true,
                total_matched = totalMatched,
                returned_count = results.Count,
                elements = results
            };
        }

        public static object GetElementDetails(Document doc, JsonElement args)
        {
            var ids = RevitUnitUtils.GetElementIdsFromJson(args);
            var list = new List<object>();
            foreach (var id in ids.Take(50))
            {
                Element el = doc.GetElement(id);
                if (el == null) continue;
                list.Add(BuildElementSummary(doc, el, includeParams: true));
            }
            return new { success = true, count = list.Count, elements = list };
        }

        public static object ListTypes(Document doc, JsonElement args)
        {
            string categoryFilter = RevitUnitUtils.GetJsonString(args, "category", "");
            string search = RevitUnitUtils.GetJsonString(args, "search", "");
            int limit = RevitUnitUtils.GetJsonInt(args, "limit", 150);
            if (limit <= 0 || limit > 500) limit = 150;

            var types = new FilteredElementCollector(doc)
                .WhereElementIsElementType()
                .Cast<ElementType>()
                .Where(et => et.Category != null)
                .ToList();

            var items = new List<object>();
            foreach (var et in types)
            {
                string catName = et.Category?.Name ?? "";
                string famName = et.FamilyName ?? "";
                string name = et.Name ?? "";

                if (!string.IsNullOrEmpty(categoryFilter) &&
                    catName.IndexOf(categoryFilter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                if (!string.IsNullOrEmpty(search) &&
                    famName.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                items.Add(new
                {
                    id = et.Id.Value,
                    category = catName,
                    family = famName,
                    name,
                    label = $"{famName} : {name}"
                });
                if (items.Count >= limit) break;
            }

            return new { success = true, count = items.Count, types = items };
        }

        public static object BuildElementSummary(Document doc, Element el, bool includeParams)
        {
            object locationInfo = null;
            if (el.Location is LocationPoint lp)
            {
                locationInfo = new
                {
                    kind = "point",
                    x_mm = Math.Round(RevitUnitUtils.FeetToMm(lp.Point.X), 1),
                    y_mm = Math.Round(RevitUnitUtils.FeetToMm(lp.Point.Y), 1),
                    z_mm = Math.Round(RevitUnitUtils.FeetToMm(lp.Point.Z), 1),
                    rotation_deg = Math.Round(RevitUnitUtils.RadToDeg(lp.Rotation), 1)
                };
            }
            else if (el.Location is LocationCurve lc && lc.Curve != null)
            {
                XYZ p0 = lc.Curve.GetEndPoint(0);
                XYZ p1 = lc.Curve.GetEndPoint(1);
                locationInfo = new
                {
                    kind = "curve",
                    start_mm = new[] { Math.Round(RevitUnitUtils.FeetToMm(p0.X), 1), Math.Round(RevitUnitUtils.FeetToMm(p0.Y), 1), Math.Round(RevitUnitUtils.FeetToMm(p0.Z), 1) },
                    end_mm = new[] { Math.Round(RevitUnitUtils.FeetToMm(p1.X), 1), Math.Round(RevitUnitUtils.FeetToMm(p1.Y), 1), Math.Round(RevitUnitUtils.FeetToMm(p1.Z), 1) },
                    length_mm = Math.Round(RevitUnitUtils.FeetToMm(lc.Curve.Length), 1)
                };
            }

            string sizeStr = el.get_Parameter(BuiltInParameter.RBS_CALCULATED_SIZE)?.AsString()
                ?? el.get_Parameter(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)?.AsValueString()
                ?? "";

            Dictionary<string, object> paramDict = null;
            if (includeParams)
            {
                paramDict = new Dictionary<string, object>();
                foreach (Parameter p in el.Parameters)
                {
                    if (p?.Definition == null) continue;
                    string pName = p.Definition.Name;
                    if (paramDict.ContainsKey(pName)) continue;
                    paramDict[pName] = new
                    {
                        value = RevitUnitUtils.GetParamDisplayValue(doc, p),
                        read_only = p.IsReadOnly,
                        storage = p.StorageType.ToString()
                    };
                }
            }

            return new
            {
                id = el.Id.Value,
                category = el.Category?.Name ?? "",
                family_type = GetElementTypeName(doc, el),
                name = el.Name,
                level = GetElementLevelName(doc, el),
                size = sizeStr,
                location = locationInfo,
                parameters = paramDict
            };
        }

        private static string GetElementTypeName(Document doc, Element el)
        {
            ElementId tid = el.GetTypeId();
            if (tid != null && tid != ElementId.InvalidElementId)
            {
                if (doc.GetElement(tid) is ElementType et)
                    return $"{et.FamilyName} : {et.Name}";
            }
            return el.Name ?? "";
        }

        private static string GetElementLevelName(Document doc, Element el)
        {
            ElementId lid = el.LevelId;
            if (lid == null || lid == ElementId.InvalidElementId)
            {
                Parameter lp = el.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM)
                            ?? el.get_Parameter(BuiltInParameter.FAMILY_LEVEL_PARAM)
                            ?? el.get_Parameter(BuiltInParameter.SCHEDULE_LEVEL_PARAM);
                if (lp != null && lp.StorageType == StorageType.ElementId)
                    lid = lp.AsElementId();
            }
            if (lid != null && lid != ElementId.InvalidElementId)
                return doc.GetElement(lid)?.Name ?? "";
            return "";
        }
    }
}
