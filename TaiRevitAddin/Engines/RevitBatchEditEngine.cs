using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using TaiRevitAddin.Core;

namespace TaiRevitAddin.Engines
{
    public static class RevitBatchEditEngine
    {
        public static object SelectElements(Document doc, UIDocument uidoc, JsonElement args)
        {
            var ids = RevitUnitUtils.GetElementIdsFromJson(args)
                .Where(id => doc.GetElement(id) != null)
                .ToList();
            bool zoom = RevitUnitUtils.GetJsonBool(args, "zoom", true);

            uidoc.Selection.SetElementIds(ids);
            if (zoom && ids.Count > 0)
            {
                try { uidoc.ShowElements(ids); } catch { }
            }
            return new { success = true, selected_count = ids.Count };
        }

        public static object SetParameter(Document doc, UIDocument uidoc, JsonElement args)
        {
            var ids = ResolveTargetIds(uidoc, args);
            string paramName = RevitUnitUtils.GetJsonString(args, "param_name", "");
            if (ids.Count == 0) return new { success = false, error = "Chưa chỉ định element_ids và cũng không có đối tượng nào đang được chọn." };
            if (string.IsNullOrEmpty(paramName)) return new { success = false, error = "Thiếu tên tham số param_name." };
            if (!RevitUnitUtils.TryGetJsonProp(args, "value", out var valEl))
                return new { success = false, error = "Thiếu giá trị value." };

            int updated = 0;
            var errors = new List<string>();
            using (Transaction t = new Transaction(doc, $"NTT Revit AI - Sửa {paramName}"))
            {
                t.Start();
                foreach (var id in ids)
                {
                    Element el = doc.GetElement(id);
                    if (el == null) continue;
                    Parameter p = el.LookupParameter(paramName);
                    if (p == null)
                    {
                        foreach (Parameter cand in el.Parameters)
                        {
                            if (cand.Definition != null && cand.Definition.Name.Equals(paramName, StringComparison.OrdinalIgnoreCase))
                            {
                                p = cand;
                                break;
                            }
                        }
                    }
                    if (RevitUnitUtils.TrySetParameter(doc, p, valEl, out string err))
                        updated++;
                    else
                        errors.Add($"#{id.Value}: {err}");
                }
                t.Commit();
            }

            return new { success = updated > 0, updated_count = updated, total_targets = ids.Count, errors = errors.Take(15).ToList() };
        }

        public static object MoveRotateCopy(Document doc, UIDocument uidoc, JsonElement args)
        {
            var ids = ResolveTargetIds(uidoc, args);
            if (ids.Count == 0) return new { success = false, error = "Chưa có đối tượng mục tiêu (element_ids hoặc đang chọn trên Revit)." };

            string mode = RevitUnitUtils.GetJsonString(args, "mode", "move").ToLowerInvariant();
            double dx = RevitUnitUtils.MmToFeet(RevitUnitUtils.GetJsonDouble(args, "dx_mm", 0));
            double dy = RevitUnitUtils.MmToFeet(RevitUnitUtils.GetJsonDouble(args, "dy_mm", 0));
            double dz = RevitUnitUtils.MmToFeet(RevitUnitUtils.GetJsonDouble(args, "dz_mm", 0));
            double angleDeg = RevitUnitUtils.GetJsonDouble(args, "angle_deg", 0);

            XYZ translation = new XYZ(dx, dy, dz);
            var newIds = new List<long>();

            using (Transaction t = new Transaction(doc, $"NTT Revit AI - {mode.ToUpperInvariant()}"))
            {
                t.Start();
                if (mode == "copy")
                {
                    ICollection<ElementId> copied = ElementTransformUtils.CopyElements(doc, ids, translation);
                    newIds.AddRange(copied.Select(x => x.Value));
                }
                else if (mode == "rotate")
                {
                    double rad = RevitUnitUtils.DegToRad(angleDeg);
                    foreach (var id in ids)
                    {
                        Element el = doc.GetElement(id);
                        if (el == null) continue;
                        XYZ pivot = GetElementCenter(el);
                        Line axis = Line.CreateBound(pivot, pivot + XYZ.BasisZ);
                        ElementTransformUtils.RotateElement(doc, id, axis, rad);
                    }
                }
                else
                {
                    ElementTransformUtils.MoveElements(doc, ids, translation);
                }
                t.Commit();
            }

            return new { success = true, mode, affected_count = ids.Count, copied_ids = newIds };
        }

        public static object SetElevation(Document doc, UIDocument uidoc, JsonElement args)
        {
            var ids = ResolveTargetIds(uidoc, args);
            if (ids.Count == 0) return new { success = false, error = "Chưa chọn đối tượng nào để đổi cao độ." };
            double elevMm = RevitUnitUtils.GetJsonDouble(args, "elevation_mm", 3000.0);
            double elevFt = RevitUnitUtils.MmToFeet(elevMm);

            int updated = 0;
            using (Transaction t = new Transaction(doc, $"NTT Revit AI - Đổi cao độ {elevMm}mm"))
            {
                t.Start();
                foreach (var id in ids)
                {
                    Element el = doc.GetElement(id);
                    if (el == null) continue;
                    Parameter p = el.get_Parameter(BuiltInParameter.RBS_OFFSET_PARAM)
                               ?? el.get_Parameter(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM)
                               ?? el.get_Parameter(BuiltInParameter.INSTANCE_ELEVATION_PARAM)
                               ?? el.LookupParameter("Middle Elevation")
                               ?? el.LookupParameter("Elevation from Level");
                    if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double)
                    {
                        p.Set(elevFt);
                        updated++;
                    }
                }
                t.Commit();
            }
            return new { success = updated > 0, elevation_mm = elevMm, updated_count = updated, total_targets = ids.Count };
        }

        public static object ChangeType(Document doc, UIDocument uidoc, JsonElement args)
        {
            var ids = ResolveTargetIds(uidoc, args);
            if (ids.Count == 0) return new { success = false, error = "Chưa có đối tượng mục tiêu." };

            long typeIdVal = (long)RevitUnitUtils.GetJsonDouble(args, "type_id", -1);
            string typeName = RevitUnitUtils.GetJsonString(args, "type_name", "");

            ElementId targetTypeId = ElementId.InvalidElementId;
            if (typeIdVal > 0 && doc.GetElement(new ElementId(typeIdVal)) is ElementType)
            {
                targetTypeId = new ElementId(typeIdVal);
            }
            else if (!string.IsNullOrEmpty(typeName))
            {
                Element firstEl = doc.GetElement(ids[0]);
                var validTypes = firstEl?.GetValidTypes();
                if (validTypes != null)
                {
                    foreach (ElementId tid in validTypes)
                    {
                        if (doc.GetElement(tid) is ElementType et &&
                            (et.Name.IndexOf(typeName, StringComparison.OrdinalIgnoreCase) >= 0 ||
                             $"{et.FamilyName} : {et.Name}".IndexOf(typeName, StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            targetTypeId = tid;
                            break;
                        }
                    }
                }
            }

            if (targetTypeId == ElementId.InvalidElementId)
                return new { success = false, error = $"Không tìm thấy Family Type tương thích với '{typeName}' (id={typeIdVal})." };

            int changed = 0;
            using (Transaction t = new Transaction(doc, "NTT Revit AI - Đổi Family Type"))
            {
                t.Start();
                foreach (var id in ids)
                {
                    Element el = doc.GetElement(id);
                    if (el != null && el.IsValidType(targetTypeId))
                    {
                        el.ChangeTypeId(targetTypeId);
                        changed++;
                    }
                }
                t.Commit();
            }

            return new { success = changed > 0, changed_count = changed, new_type = doc.GetElement(targetTypeId)?.Name ?? "" };
        }

        public static object AvoidClashUpDown(Document doc, UIDocument uidoc, JsonElement args)
        {
            var ids = ResolveTargetIds(uidoc, args);
            double offsetMm = RevitUnitUtils.GetJsonDouble(args, "offset_mm", 350.0);
            double spanMm = RevitUnitUtils.GetJsonDouble(args, "span_mm", 1200.0);
            bool goUp = RevitUnitUtils.GetJsonBool(args, "go_up", true);

            double dz = RevitUnitUtils.MmToFeet(goUp ? Math.Abs(offsetMm) : -Math.Abs(offsetMm));
            double halfSpan = RevitUnitUtils.MmToFeet(spanMm * 0.5);
            double ramp = Math.Abs(dz); // góc 45 độ

            int processed = 0;
            var newSegmentIds = new List<long>();

            using (Transaction t = new Transaction(doc, "NTT Revit AI - Né Va Chạm 45°"))
            {
                t.Start();
                foreach (var id in ids)
                {
                    if (!(doc.GetElement(id) is MEPCurve curve)) continue;
                    if (!(curve.Location is LocationCurve lc) || !(lc.Curve is Line line)) continue;

                    XYZ p0 = line.GetEndPoint(0);
                    XYZ p1 = line.GetEndPoint(1);
                    double totalLen = p0.DistanceTo(p1);
                    if (totalLen < (halfSpan + ramp) * 2.2) continue;

                    XYZ dir = (p1 - p0).Normalize();
                    XYZ mid = (p0 + p1) * 0.5;
                    XYZ a = mid - dir * (halfSpan + ramp);
                    XYZ b = mid - dir * halfSpan + new XYZ(0, 0, dz);
                    XYZ c = mid + dir * halfSpan + new XYZ(0, 0, dz);
                    XYZ d = mid + dir * (halfSpan + ramp);

                    var created = CreateMepPolylineLike(doc, curve, new[] { p0, a, b, c, d, p1 });
                    if (created.Count >= 3)
                    {
                        doc.Delete(curve.Id);
                        doc.Regenerate();
                        for (int i = 0; i < created.Count - 1; i++)
                            RevitMepDrawEngine.TryConnectPairElbow(doc, created[i], created[i + 1]);
                        newSegmentIds.AddRange(created.Select(x => x.Id.Value));
                        processed++;
                    }
                }
                t.Commit();
            }

            return new { success = processed > 0, processed_curves = processed, offset_mm = goUp ? offsetMm : -offsetMm, new_segment_ids = newSegmentIds };
        }

        public static object DeleteElements(Document doc, UIDocument uidoc, JsonElement args)
        {
            var ids = ResolveTargetIds(uidoc, args);
            if (ids.Count == 0) return new { success = false, error = "Không có đối tượng nào để xóa." };

            ICollection<ElementId> deleted;
            using (Transaction t = new Transaction(doc, "NTT Revit AI - Xóa Đối Tượng"))
            {
                t.Start();
                deleted = doc.Delete(ids);
                t.Commit();
            }
            return new { success = true, requested_count = ids.Count, deleted_total_count = deleted.Count };
        }

        private static List<MEPCurve> CreateMepPolylineLike(Document doc, MEPCurve template, XYZ[] pts)
        {
            var list = new List<MEPCurve>();
            ElementId lvlId = template.ReferenceLevel?.Id ?? RevitUnitUtils.FindLevel(doc)?.Id;
            if (lvlId == null) return list;

            for (int i = 0; i < pts.Length - 1; i++)
            {
                if (pts[i].DistanceTo(pts[i + 1]) <= doc.Application.ShortCurveTolerance) continue;
                MEPCurve seg = null;
                if (template is CableTray ct)
                {
                    var nct = CableTray.Create(doc, ct.GetTypeId(), pts[i], pts[i + 1], lvlId);
                    CopyDoubleParam(ct, nct, BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM);
                    CopyDoubleParam(ct, nct, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM);
                    seg = nct;
                }
                else if (template is Conduit cd)
                {
                    var ncd = Conduit.Create(doc, cd.GetTypeId(), pts[i], pts[i + 1], lvlId);
                    CopyDoubleParam(cd, ncd, BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM);
                    seg = ncd;
                }
                else if (template is Duct dt)
                {
                    ElementId sysId = dt.MEPSystem?.GetTypeId() ?? new FilteredElementCollector(doc).OfClass(typeof(MechanicalSystemType)).FirstElementId();
                    var ndt = Duct.Create(doc, sysId, dt.GetTypeId(), lvlId, pts[i], pts[i + 1]);
                    CopyDoubleParam(dt, ndt, BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
                    CopyDoubleParam(dt, ndt, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM);
                    CopyDoubleParam(dt, ndt, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
                    seg = ndt;
                }
                else if (template is Pipe pp)
                {
                    ElementId sysId = pp.MEPSystem?.GetTypeId() ?? new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)).FirstElementId();
                    var npp = Pipe.Create(doc, sysId, pp.GetTypeId(), lvlId, pts[i], pts[i + 1]);
                    CopyDoubleParam(pp, npp, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
                    seg = npp;
                }
                if (seg != null) list.Add(seg);
            }
            return list;
        }

        private static void CopyDoubleParam(Element src, Element dst, BuiltInParameter bip)
        {
            Parameter p1 = src.get_Parameter(bip);
            Parameter p2 = dst.get_Parameter(bip);
            if (p1 != null && p2 != null && !p2.IsReadOnly && p1.HasValue)
                p2.Set(p1.AsDouble());
        }

        private static List<ElementId> ResolveTargetIds(UIDocument uidoc, JsonElement args)
        {
            var ids = RevitUnitUtils.GetElementIdsFromJson(args);
            if (ids.Count > 0) return ids;
            return uidoc?.Selection?.GetElementIds()?.ToList() ?? new List<ElementId>();
        }

        private static XYZ GetElementCenter(Element el)
        {
            if (el.Location is LocationPoint lp) return lp.Point;
            if (el.Location is LocationCurve lc && lc.Curve != null) return lc.Curve.Evaluate(0.5, true);
            BoundingBoxXYZ bb = el.get_BoundingBox(null);
            return bb != null ? (bb.Min + bb.Max) * 0.5 : XYZ.Zero;
        }
    }
}
