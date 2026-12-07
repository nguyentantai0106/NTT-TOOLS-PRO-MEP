using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using TaiRevitAddin.Core;

namespace TaiRevitAddin.Engines
{
    public static class RevitMepDrawEngine
    {
        public static object DrawCableTray(Document doc, JsonElement args)
        {
            double elevMm = RevitUnitUtils.GetJsonDouble(args, "elevation_mm", 3000.0);
            double widthMm = RevitUnitUtils.GetJsonDouble(args, "width_mm", 300.0);
            double heightMm = RevitUnitUtils.GetJsonDouble(args, "height_mm", 100.0);
            string typeName = RevitUnitUtils.GetJsonString(args, "type_name", "");
            string levelName = RevitUnitUtils.GetJsonString(args, "level_name", "");
            string serviceType = RevitUnitUtils.GetJsonString(args, "service_type", "");
            bool autoConnect = RevitUnitUtils.GetJsonBool(args, "auto_connect", true);

            List<XYZ> pts = ExtractRoutePoints(args, elevMm);
            if (pts.Count < 2)
                return new { success = false, error = "Cần ít nhất 2 điểm tọa độ (points_mm hoặc start_mm + end_mm)." };

            Level lvl = RevitUnitUtils.FindLevel(doc, levelName);
            if (lvl == null) return new { success = false, error = "Không tìm thấy Level hợp lệ trong dự án." };

            CableTrayType trayType = FindType<CableTrayType>(doc, typeName, x => x.IsWithFitting);
            if (trayType == null) return new { success = false, error = "Dự án chưa có CableTrayType." };

            var createdIds = new List<long>();
            var createdTrays = new List<CableTray>();
            int fittingsCreated = 0;

            using (Transaction t = new Transaction(doc, "NTT Revit AI - Vẽ Thang Máng Cáp"))
            {
                t.Start();
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    if (pts[i].DistanceTo(pts[i + 1]) <= doc.Application.ShortCurveTolerance) continue;
                    CableTray ct = CableTray.Create(doc, trayType.Id, pts[i], pts[i + 1], lvl.Id);
                    ct.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.Set(RevitUnitUtils.MmToFeet(widthMm));
                    ct.get_Parameter(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM)?.Set(RevitUnitUtils.MmToFeet(heightMm));
                    if (!string.IsNullOrEmpty(serviceType))
                        ct.get_Parameter(BuiltInParameter.RBS_CTC_SERVICE_TYPE)?.Set(serviceType);
                    createdTrays.Add(ct);
                    createdIds.Add(ct.Id.Value);
                }

                if (autoConnect && createdTrays.Count >= 2)
                {
                    doc.Regenerate();
                    for (int i = 0; i < createdTrays.Count - 1; i++)
                    {
                        if (TryConnectPairElbow(doc, createdTrays[i], createdTrays[i + 1]))
                            fittingsCreated++;
                    }
                }
                t.Commit();
            }

            return new
            {
                success = true,
                type_used = trayType.Name,
                level = lvl.Name,
                size_mm = $"{widthMm}x{heightMm}",
                segments_created = createdIds.Count,
                fittings_created = fittingsCreated,
                element_ids = createdIds
            };
        }

        public static object DrawConduit(Document doc, JsonElement args)
        {
            double elevMm = RevitUnitUtils.GetJsonDouble(args, "elevation_mm", 2900.0);
            double diaMm = RevitUnitUtils.GetJsonDouble(args, "diameter_mm", 25.0);
            string typeName = RevitUnitUtils.GetJsonString(args, "type_name", "");
            string levelName = RevitUnitUtils.GetJsonString(args, "level_name", "");
            bool autoConnect = RevitUnitUtils.GetJsonBool(args, "auto_connect", true);

            List<XYZ> pts = ExtractRoutePoints(args, elevMm);
            if (pts.Count < 2)
                return new { success = false, error = "Cần ít nhất 2 điểm tọa độ (points_mm hoặc start_mm + end_mm)." };

            Level lvl = RevitUnitUtils.FindLevel(doc, levelName);
            if (lvl == null) return new { success = false, error = "Không tìm thấy Level hợp lệ." };

            ConduitType condType = FindType<ConduitType>(doc, typeName, x => x.IsWithFitting);
            if (condType == null) return new { success = false, error = "Dự án chưa có ConduitType." };

            var createdIds = new List<long>();
            var createdConduits = new List<Conduit>();
            int fittingsCreated = 0;

            using (Transaction t = new Transaction(doc, "NTT Revit AI - Vẽ Ống Điện"))
            {
                t.Start();
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    if (pts[i].DistanceTo(pts[i + 1]) <= doc.Application.ShortCurveTolerance) continue;
                    Conduit c = Conduit.Create(doc, condType.Id, pts[i], pts[i + 1], lvl.Id);
                    c.get_Parameter(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)?.Set(RevitUnitUtils.MmToFeet(diaMm));
                    createdConduits.Add(c);
                    createdIds.Add(c.Id.Value);
                }

                if (autoConnect && createdConduits.Count >= 2)
                {
                    doc.Regenerate();
                    for (int i = 0; i < createdConduits.Count - 1; i++)
                    {
                        if (TryConnectPairElbow(doc, createdConduits[i], createdConduits[i + 1]))
                            fittingsCreated++;
                    }
                }
                t.Commit();
            }

            return new
            {
                success = true,
                type_used = condType.Name,
                level = lvl.Name,
                diameter_mm = diaMm,
                segments_created = createdIds.Count,
                fittings_created = fittingsCreated,
                element_ids = createdIds
            };
        }

        public static object DrawDuct(Document doc, JsonElement args)
        {
            double elevMm = RevitUnitUtils.GetJsonDouble(args, "elevation_mm", 3200.0);
            double widthMm = RevitUnitUtils.GetJsonDouble(args, "width_mm", 400.0);
            double heightMm = RevitUnitUtils.GetJsonDouble(args, "height_mm", 250.0);
            double diaMm = RevitUnitUtils.GetJsonDouble(args, "diameter_mm", 0.0);
            string typeName = RevitUnitUtils.GetJsonString(args, "type_name", "");
            string sysTypeName = RevitUnitUtils.GetJsonString(args, "system_type", "");
            string levelName = RevitUnitUtils.GetJsonString(args, "level_name", "");
            bool autoConnect = RevitUnitUtils.GetJsonBool(args, "auto_connect", true);

            List<XYZ> pts = ExtractRoutePoints(args, elevMm);
            if (pts.Count < 2)
                return new { success = false, error = "Cần ít nhất 2 điểm tọa độ (points_mm hoặc start_mm + end_mm)." };

            Level lvl = RevitUnitUtils.FindLevel(doc, levelName);
            if (lvl == null) return new { success = false, error = "Không tìm thấy Level hợp lệ." };

            MechanicalSystemType sysType = FindType<MechanicalSystemType>(doc, sysTypeName);
            DuctType ductType = FindType<DuctType>(doc, typeName, d => diaMm > 0 ? d.Shape == ConnectorProfileType.Round : d.Shape == ConnectorProfileType.Rectangular);
            if (sysType == null || ductType == null)
                return new { success = false, error = "Dự án chưa có MechanicalSystemType hoặc DuctType." };

            var createdIds = new List<long>();
            var createdDucts = new List<Duct>();
            int fittingsCreated = 0;

            using (Transaction t = new Transaction(doc, "NTT Revit AI - Vẽ Ống Gió"))
            {
                t.Start();
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    if (pts[i].DistanceTo(pts[i + 1]) <= doc.Application.ShortCurveTolerance) continue;
                    Duct d = Duct.Create(doc, sysType.Id, ductType.Id, lvl.Id, pts[i], pts[i + 1]);
                    if (diaMm > 0 && d.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM) != null)
                        d.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM).Set(RevitUnitUtils.MmToFeet(diaMm));
                    else
                    {
                        d.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM)?.Set(RevitUnitUtils.MmToFeet(widthMm));
                        d.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)?.Set(RevitUnitUtils.MmToFeet(heightMm));
                    }
                    createdDucts.Add(d);
                    createdIds.Add(d.Id.Value);
                }

                if (autoConnect && createdDucts.Count >= 2)
                {
                    doc.Regenerate();
                    for (int i = 0; i < createdDucts.Count - 1; i++)
                    {
                        if (TryConnectPairElbow(doc, createdDucts[i], createdDucts[i + 1]))
                            fittingsCreated++;
                    }
                }
                t.Commit();
            }

            return new
            {
                success = true,
                type_used = ductType.Name,
                system_type = sysType.Name,
                level = lvl.Name,
                segments_created = createdIds.Count,
                fittings_created = fittingsCreated,
                element_ids = createdIds
            };
        }

        public static object DrawPipe(Document doc, JsonElement args)
        {
            double elevMm = RevitUnitUtils.GetJsonDouble(args, "elevation_mm", 3100.0);
            double diaMm = RevitUnitUtils.GetJsonDouble(args, "diameter_mm", 50.0);
            string typeName = RevitUnitUtils.GetJsonString(args, "type_name", "");
            string sysTypeName = RevitUnitUtils.GetJsonString(args, "system_type", "");
            string levelName = RevitUnitUtils.GetJsonString(args, "level_name", "");
            bool autoConnect = RevitUnitUtils.GetJsonBool(args, "auto_connect", true);

            List<XYZ> pts = ExtractRoutePoints(args, elevMm);
            if (pts.Count < 2)
                return new { success = false, error = "Cần ít nhất 2 điểm tọa độ (points_mm hoặc start_mm + end_mm)." };

            Level lvl = RevitUnitUtils.FindLevel(doc, levelName);
            if (lvl == null) return new { success = false, error = "Không tìm thấy Level hợp lệ." };

            PipingSystemType sysType = FindType<PipingSystemType>(doc, sysTypeName);
            PipeType pipeType = FindType<PipeType>(doc, typeName);
            if (sysType == null || pipeType == null)
                return new { success = false, error = "Dự án chưa có PipingSystemType hoặc PipeType." };

            var createdIds = new List<long>();
            var createdPipes = new List<Pipe>();
            int fittingsCreated = 0;

            using (Transaction t = new Transaction(doc, "NTT Revit AI - Vẽ Ống Nước/PCCC"))
            {
                t.Start();
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    if (pts[i].DistanceTo(pts[i + 1]) <= doc.Application.ShortCurveTolerance) continue;
                    Pipe p = Pipe.Create(doc, sysType.Id, pipeType.Id, lvl.Id, pts[i], pts[i + 1]);
                    p.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)?.Set(RevitUnitUtils.MmToFeet(diaMm));
                    createdPipes.Add(p);
                    createdIds.Add(p.Id.Value);
                }

                if (autoConnect && createdPipes.Count >= 2)
                {
                    doc.Regenerate();
                    for (int i = 0; i < createdPipes.Count - 1; i++)
                    {
                        if (TryConnectPairElbow(doc, createdPipes[i], createdPipes[i + 1]))
                            fittingsCreated++;
                    }
                }
                t.Commit();
            }

            return new
            {
                success = true,
                type_used = pipeType.Name,
                system_type = sysType.Name,
                level = lvl.Name,
                diameter_mm = diaMm,
                segments_created = createdIds.Count,
                fittings_created = fittingsCreated,
                element_ids = createdIds
            };
        }

        public static object PlaceFamily(Document doc, JsonElement args)
        {
            string familySearch = RevitUnitUtils.GetJsonString(args, "family_name", "");
            string typeSearch = RevitUnitUtils.GetJsonString(args, "type_name", "");
            long typeIdVal = (long)RevitUnitUtils.GetJsonDouble(args, "type_id", -1);
            string levelName = RevitUnitUtils.GetJsonString(args, "level_name", "");
            double elevMm = RevitUnitUtils.GetJsonDouble(args, "elevation_mm", 0.0);
            double rotDeg = RevitUnitUtils.GetJsonDouble(args, "rotation_deg", 0.0);

            FamilySymbol sym = null;
            if (typeIdVal > 0)
                sym = doc.GetElement(new ElementId(typeIdVal)) as FamilySymbol;

            if (sym == null)
            {
                var allSyms = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().ToList();
                sym = allSyms.FirstOrDefault(s =>
                    (string.IsNullOrEmpty(familySearch) || s.FamilyName.IndexOf(familySearch, StringComparison.OrdinalIgnoreCase) >= 0) &&
                    (string.IsNullOrEmpty(typeSearch) || s.Name.IndexOf(typeSearch, StringComparison.OrdinalIgnoreCase) >= 0));
            }
            if (sym == null)
                return new { success = false, error = $"Không tìm thấy FamilySymbol khớp với family='{familySearch}', type='{typeSearch}'." };

            Level lvl = RevitUnitUtils.FindLevel(doc, levelName);
            List<XYZ> pts = RevitUnitUtils.ParsePointsMm(args, "points_mm", elevMm);
            if (pts.Count == 0 && RevitUnitUtils.TryGetJsonProp(args, "x_mm", out _))
            {
                pts.Add(new XYZ(
                    RevitUnitUtils.MmToFeet(RevitUnitUtils.GetJsonDouble(args, "x_mm", 0)),
                    RevitUnitUtils.MmToFeet(RevitUnitUtils.GetJsonDouble(args, "y_mm", 0)),
                    RevitUnitUtils.MmToFeet(elevMm)));
            }
            if (pts.Count == 0)
                return new { success = false, error = "Cần cung cấp vị trí đặt (points_mm hoặc x_mm, y_mm, elevation_mm)." };

            var createdIds = new List<long>();
            using (Transaction t = new Transaction(doc, $"NTT Revit AI - Đặt Family {sym.FamilyName}"))
            {
                t.Start();
                if (!sym.IsActive) sym.Activate();

                foreach (XYZ pt in pts)
                {
                    FamilyInstance fi = lvl != null
                        ? doc.Create.NewFamilyInstance(pt, sym, lvl, StructuralType.NonStructural)
                        : doc.Create.NewFamilyInstance(pt, sym, StructuralType.NonStructural);

                    if (Math.Abs(rotDeg) > 0.01)
                    {
                        Line axis = Line.CreateBound(pt, pt + XYZ.BasisZ);
                        ElementTransformUtils.RotateElement(doc, fi.Id, axis, RevitUnitUtils.DegToRad(rotDeg));
                    }
                    createdIds.Add(fi.Id.Value);
                }
                t.Commit();
            }

            return new
            {
                success = true,
                family = sym.FamilyName,
                type = sym.Name,
                placed_count = createdIds.Count,
                element_ids = createdIds
            };
        }

        public static object ConnectMepElements(Document doc, JsonElement args)
        {
            var ids = RevitUnitUtils.GetElementIdsFromJson(args);
            if (ids.Count < 2)
                return new { success = false, error = "Cần ít nhất 2 Element ID để nối (2 cho Co/Elbow, 3 cho Tê/Tee)." };

            var elems = ids.Select(id => doc.GetElement(id)).Where(e => e != null).ToList();
            if (elems.Count < 2) return new { success = false, error = "Không tìm thấy đủ đối tượng hợp lệ." };

            bool connected = false;
            string mode = "elbow";
            long fittingId = -1;

            using (Transaction t = new Transaction(doc, "NTT Revit AI - Đấu Nối MEP"))
            {
                t.Start();
                try
                {
                    if (elems.Count == 2)
                    {
                        var (c1, c2) = FindClosestConnectorPair(elems[0], elems[1]);
                        if (c1 != null && c2 != null)
                        {
                            FamilyInstance fit = doc.Create.NewElbowFitting(c1, c2);
                            fittingId = fit?.Id.Value ?? -1;
                            connected = true;
                        }
                    }
                    else if (elems.Count >= 3)
                    {
                        mode = "tee";
                        var (c1, c2) = FindClosestConnectorPair(elems[0], elems[1]);
                        var (c3, _) = FindClosestConnectorPair(elems[2], elems[0]);
                        if (c1 != null && c2 != null && c3 != null)
                        {
                            FamilyInstance fit = doc.Create.NewTeeFitting(c1, c2, c3);
                            fittingId = fit?.Id.Value ?? -1;
                            connected = true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    return new { success = false, error = $"Không thể đấu nối tự động: {ex.Message}" };
                }
                t.Commit();
            }

            return new { success = connected, mode, fitting_id = fittingId };
        }

        public static bool TryConnectPairElbow(Document doc, Element e1, Element e2)
        {
            try
            {
                var (c1, c2) = FindClosestConnectorPair(e1, e2);
                if (c1 != null && c2 != null)
                {
                    doc.Create.NewElbowFitting(c1, c2);
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static (Connector, Connector) FindClosestConnectorPair(Element e1, Element e2)
        {
            var s1 = GetConnectors(e1);
            var s2 = GetConnectors(e2);
            if (s1 == null || s2 == null) return (null, null);

            Connector best1 = null, best2 = null;
            double minDist = double.MaxValue;
            foreach (Connector c1 in s1)
            {
                if (c1.IsConnected) continue;
                foreach (Connector c2 in s2)
                {
                    if (c2.IsConnected) continue;
                    double d = c1.Origin.DistanceTo(c2.Origin);
                    if (d < minDist)
                    {
                        minDist = d;
                        best1 = c1;
                        best2 = c2;
                    }
                }
            }
            return (best1, best2);
        }

        private static ConnectorSet GetConnectors(Element e)
        {
            if (e is MEPCurve mc) return mc.ConnectorManager?.Connectors;
            if (e is FamilyInstance fi) return fi.MEPModel?.ConnectorManager?.Connectors;
            return null;
        }

        private static List<XYZ> ExtractRoutePoints(JsonElement args, double defaultZMm)
        {
            var pts = RevitUnitUtils.ParsePointsMm(args, "points_mm", defaultZMm);
            if (pts.Count >= 2) return pts;

            if (RevitUnitUtils.TryGetJsonProp(args, "start_mm", out var sEl) &&
                RevitUnitUtils.TryGetJsonProp(args, "end_mm", out var eEl) &&
                sEl.ValueKind == JsonValueKind.Array && eEl.ValueKind == JsonValueKind.Array &&
                sEl.GetArrayLength() >= 2 && eEl.GetArrayLength() >= 2)
            {
                double sz = sEl.GetArrayLength() >= 3 ? sEl[2].GetDouble() : defaultZMm;
                double ez = eEl.GetArrayLength() >= 3 ? eEl[2].GetDouble() : defaultZMm;
                pts.Add(new XYZ(RevitUnitUtils.MmToFeet(sEl[0].GetDouble()), RevitUnitUtils.MmToFeet(sEl[1].GetDouble()), RevitUnitUtils.MmToFeet(sz)));
                pts.Add(new XYZ(RevitUnitUtils.MmToFeet(eEl[0].GetDouble()), RevitUnitUtils.MmToFeet(eEl[1].GetDouble()), RevitUnitUtils.MmToFeet(ez)));
            }
            return pts;
        }

        private static T FindType<T>(Document doc, string nameSearch, Func<T, bool> predicate = null) where T : ElementType
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(T)).Cast<T>().ToList();
            if (!string.IsNullOrEmpty(nameSearch))
            {
                var exact = all.FirstOrDefault(x => x.Name.Equals(nameSearch, StringComparison.OrdinalIgnoreCase));
                if (exact != null) return exact;
                var partial = all.FirstOrDefault(x => x.Name.IndexOf(nameSearch, StringComparison.OrdinalIgnoreCase) >= 0);
                if (partial != null) return partial;
            }
            if (predicate != null)
            {
                var pref = all.FirstOrDefault(predicate);
                if (pref != null) return pref;
            }
            return all.FirstOrDefault();
        }
    }
}
