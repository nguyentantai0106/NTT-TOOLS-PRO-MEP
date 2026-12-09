using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Autodesk.Revit.DB;

namespace TaiRevitAddin.Core
{
    public static class RevitUnitUtils
    {
        public const double MM_PER_FOOT = 304.8;

        public static double MmToFeet(double mm) => mm / MM_PER_FOOT;
        public static double FeetToMm(double ft) => ft * MM_PER_FOOT;
        public static double SqFeetToSqM(double sqft) => sqft * 0.09290304;
        public static double DegToRad(double deg) => deg * Math.PI / 180.0;
        public static double RadToDeg(double rad) => rad * 180.0 / Math.PI;

        public static long GetIdValue(ElementId id)
        {
            if (id == null) return -1;
            return id.Value;
        }

        public static ElementId MakeId(long idVal)
        {
            return new ElementId(idVal);
        }

        public static Level FindLevel(Document doc, string levelName = null)
        {
            var levels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();

            if (!string.IsNullOrWhiteSpace(levelName))
            {
                var exact = levels.FirstOrDefault(l => l.Name.Equals(levelName, StringComparison.OrdinalIgnoreCase));
                if (exact != null) return exact;
                var partial = levels.FirstOrDefault(l => l.Name.IndexOf(levelName, StringComparison.OrdinalIgnoreCase) >= 0);
                if (partial != null) return partial;
            }

            if (doc.ActiveView?.GenLevel != null)
                return doc.ActiveView.GenLevel;

            return levels.FirstOrDefault();
        }

        public static string GetParamDisplayValue(Document doc, Parameter p)
        {
            if (p == null || !p.HasValue) return "";
            switch (p.StorageType)
            {
                case StorageType.String:
                    return p.AsString() ?? "";
                case StorageType.Integer:
                    return p.AsValueString() ?? p.AsInteger().ToString(CultureInfo.InvariantCulture);
                case StorageType.Double:
                    return p.AsValueString() ?? Math.Round(FeetToMm(p.AsDouble()), 2).ToString(CultureInfo.InvariantCulture);
                case StorageType.ElementId:
                    ElementId eid = p.AsElementId();
                    if (eid == null || eid == ElementId.InvalidElementId) return "";
                    Element el = doc.GetElement(eid);
                    return el != null ? $"{el.Name} (#{eid.Value})" : eid.Value.ToString();
                default:
                    return "";
            }
        }

        public static bool TrySetParameter(Document doc, Parameter p, JsonElement val, out string error)
        {
            error = null;
            if (p == null) { error = "Parameter không tồn tại"; return false; }
            if (p.IsReadOnly) { error = $"Parameter '{p.Definition.Name}' là Read-Only"; return false; }

            try
            {
                switch (p.StorageType)
                {
                    case StorageType.String:
                        string s = val.ValueKind == JsonValueKind.String ? val.GetString() : val.ToString();
                        return p.Set(s ?? "");

                    case StorageType.Integer:
                        if (val.ValueKind == JsonValueKind.True) return p.Set(1);
                        if (val.ValueKind == JsonValueKind.False) return p.Set(0);
                        if (val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out int iv)) return p.Set(iv);
                        string si = val.ToString().Trim();
                        if (int.TryParse(si, out int iv2)) return p.Set(iv2);
                        if (si.Equals("true", StringComparison.OrdinalIgnoreCase) || si.Equals("yes", StringComparison.OrdinalIgnoreCase)) return p.Set(1);
                        if (si.Equals("false", StringComparison.OrdinalIgnoreCase) || si.Equals("no", StringComparison.OrdinalIgnoreCase)) return p.Set(0);
                        error = $"Giá trị '{si}' không hợp lệ cho kiểu số nguyên";
                        return false;

                    case StorageType.Double:
                        double num;
                        if (val.ValueKind == JsonValueKind.Number)
                            num = val.GetDouble();
                        else if (!double.TryParse(val.ToString().Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out num))
                        {
                            error = $"Giá trị '{val}' không phải số hợp lệ";
                            return false;
                        }

                        ForgeTypeId dataType = p.Definition.GetDataType();
                        if (dataType == SpecTypeId.Length || dataType == SpecTypeId.PipeSize || dataType == SpecTypeId.DuctSize
                            || dataType == SpecTypeId.CableTraySize || dataType == SpecTypeId.ConduitSize)
                        {
                            return p.Set(MmToFeet(num));
                        }
                        if (dataType == SpecTypeId.Angle)
                        {
                            return p.Set(DegToRad(num));
                        }
                        return p.Set(num);

                    case StorageType.ElementId:
                        if (val.ValueKind == JsonValueKind.Number && val.TryGetInt64(out long eid))
                            return p.Set(new ElementId(eid));
                        if (long.TryParse(val.ToString().Trim(), out long eid2))
                            return p.Set(new ElementId(eid2));
                        error = $"Giá trị '{val}' không phải ElementId hợp lệ";
                        return false;

                    default:
                        error = "Kiểu StorageType chưa được hỗ trợ";
                        return false;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static string GetJsonString(JsonElement obj, string key, string def = null)
        {
            if (obj.ValueKind != JsonValueKind.Object) return def;
            foreach (var prop in obj.EnumerateObject())
            {
                if (prop.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind == JsonValueKind.String) return prop.Value.GetString();
                    if (prop.Value.ValueKind == JsonValueKind.Null) return def;
                    return prop.Value.ToString();
                }
            }
            return def;
        }

        public static double GetJsonDouble(JsonElement obj, string key, double def = 0.0)
        {
            if (obj.ValueKind != JsonValueKind.Object) return def;
            foreach (var prop in obj.EnumerateObject())
            {
                if (prop.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDouble(out double d)) return d;
                    if (double.TryParse(prop.Value.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double d2)) return d2;
                }
            }
            return def;
        }

        public static int GetJsonInt(JsonElement obj, string key, int def = 0)
        {
            if (obj.ValueKind != JsonValueKind.Object) return def;
            foreach (var prop in obj.EnumerateObject())
            {
                if (prop.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out int i)) return i;
                    if (int.TryParse(prop.Value.ToString(), out int i2)) return i2;
                }
            }
            return def;
        }

        public static bool GetJsonBool(JsonElement obj, string key, bool def = false)
        {
            if (obj.ValueKind != JsonValueKind.Object) return def;
            foreach (var prop in obj.EnumerateObject())
            {
                if (prop.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind == JsonValueKind.True) return true;
                    if (prop.Value.ValueKind == JsonValueKind.False) return false;
                    if (bool.TryParse(prop.Value.ToString(), out bool b)) return b;
                }
            }
            return def;
        }

        public static bool TryGetJsonProp(JsonElement obj, string key, out JsonElement val)
        {
            val = default;
            if (obj.ValueKind != JsonValueKind.Object) return false;
            foreach (var prop in obj.EnumerateObject())
            {
                if (prop.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    val = prop.Value;
                    return true;
                }
            }
            return false;
        }

        public static List<ElementId> GetElementIdsFromJson(JsonElement obj)
        {
            var ids = new List<ElementId>();
            if (TryGetJsonProp(obj, "element_id", out var single) && single.ValueKind == JsonValueKind.Number && single.TryGetInt64(out long sVal))
                ids.Add(new ElementId(sVal));

            if (TryGetJsonProp(obj, "element_ids", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out long v))
                        ids.Add(new ElementId(v));
                    else if (long.TryParse(item.ToString(), out long v2))
                        ids.Add(new ElementId(v2));
                }
            }
            return ids.Distinct().ToList();
        }

        public static List<XYZ> ParsePointsMm(JsonElement obj, string key, double defaultZMm)
        {
            var pts = new List<XYZ>();
            if (TryGetJsonProp(obj, key, out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() >= 2)
                    {
                        double x = item[0].GetDouble();
                        double y = item[1].GetDouble();
                        double z = item.GetArrayLength() >= 3 ? item[2].GetDouble() : defaultZMm;
                        pts.Add(new XYZ(MmToFeet(x), MmToFeet(y), MmToFeet(z)));
                    }
                    else if (item.ValueKind == JsonValueKind.Object)
                    {
                        double x = GetJsonDouble(item, "x", 0);
                        double y = GetJsonDouble(item, "y", 0);
                        double z = TryGetJsonProp(item, "z", out _) ? GetJsonDouble(item, "z", defaultZMm) : defaultZMm;
                        pts.Add(new XYZ(MmToFeet(x), MmToFeet(y), MmToFeet(z)));
                    }
                }
            }
            return pts;
        }
    }
}
