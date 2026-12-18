using System;
using System.IO;

using System.Collections.Generic;

using System.Globalization;

using Autodesk.AutoCAD.DatabaseServices;

using Autodesk.AutoCAD.Geometry;

using TaiAiAddin.Models;

namespace TaiAiAddin.Services

{

    /// <summary>

    /// Quản lý danh sách nhiều tủ điện trong phiên làm việc và lưu trữ / khôi phục dữ liệu tủ từ bản vẽ CAD (XData).

    /// Hỗ trợ chuyển đổi qua lại giữa các tủ và tự động mở đúng tủ khi double-click trên AutoCAD.

    /// </summary>

    public static class PanelStorageService

    {

        public const string RegAppName = "TAIAI_PANEL";
        public const string NodPanelsDictKey = "TAIAI_PANELS_DICT";

        public static string RemoveDiacritics(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            string normalized = text.Normalize(System.Text.NormalizationForm.FormD);
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < normalized.Length; i++)
            {
                char c = normalized[i];
                var uc = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
                if (uc != System.Globalization.UnicodeCategory.NonSpacingMark)
                {
                    if (c == 'đ' || c == 'Đ') sb.Append('D');
                    else sb.Append(c);
                }
            }
            return sb.ToString().Normalize(System.Text.NormalizationForm.FormC);
        }

        public static bool IsInvalidOrHeaderLoad(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string norm = RemoveDiacritics(name).Trim().ToUpperInvariant();
            if (norm.Contains("SO DO") || norm.Contains("SCHEMATIC")) return true;
            if (norm.StartsWith("TEN TU") || norm.StartsWith("PANEL NAME")) return true;
            if (norm.StartsWith("TU TU") || norm.StartsWith("FROM PANEL")) return true;
            if (norm.Contains("PHA, CONG SUAT") || norm.Contains("CONG SUAT (W)") || norm.Contains("POWER (W)")) return true;
            if (norm.Equals("BUSBAR") || norm.StartsWith("BUSBAR") || norm.Equals("THANH CAI") || norm.Equals("THANHCAI")) return true;
            if (norm.Equals("KHOI DONG") || norm.StartsWith("KHOI DONG") || norm.StartsWith("STARTER")) return true;
            if (norm.Equals("DIEU KHIEN") || norm.StartsWith("DIEU KHIEN") || norm.StartsWith("CONTROL")) return true;
            if (norm.Contains("THIET BI BAO VE") || norm.Contains("PROTECTION")) return true;
            if (norm.Contains("PHAM VI CAP DIEN") || norm.Contains("LOCATION")) return true;
            if (norm.Contains("DEN BAO PHA") || norm.Contains("DEN BAO") || norm.Contains("PILOT LAMP") || norm.Contains("SIGNAL LAMP")) return true;
            if (norm.Contains("DONG HO P/M") || norm.Contains("DONG HO") || norm.Contains("METER") || norm.Contains("MULTIMETER")) return true;
            if (norm.Equals("FUSE") || norm.Contains("CAU CHI")) return true;
            if (norm.Equals("DAU VAO") || norm.StartsWith("DAU VAO") || norm.Equals("INCOMER") || norm.StartsWith("INCOMER")) return true;
            if (norm.Contains("KICH THUOC") || norm.Contains("DIMENSION")) return true;
            if (norm.Contains("VI TRI") || norm.Contains("POSITION")) return true;
            if (norm.Contains("TONG CONG SUAT") || norm.Contains("TOTAL POWER")) return true;
            if (norm.Contains("DONG DIEN TONG") || norm.Contains("TOTAL CURRENT")) return true;
            if (norm.Contains("CAP NGUON TONG") || norm.Contains("MAIN CABLE")) return true;
            return false;
        }

        public static void SanitizePanel(ElectricalPanel panel)
        {
            if (panel == null || panel.Loads == null) return;
            // Tự động khôi phục nếu bảng tải bị bộ quét chữ dự phòng quét nhầm cột Khởi động (Y - Δ / VFD / Soft Starter) thành 14 dòng
            bool hasCorruptedScrapedRows = false;
            foreach (var ld in panel.Loads)
            {
                if (ld != null && !string.IsNullOrEmpty(ld.LoadName))
                {
                    string nm = ld.LoadName.Trim();
                    if (nm == "Y - Δ" || nm == "VFD" || nm == "Soft Starter")
                    {
                        hasCorruptedScrapedRows = true;
                        break;
                    }
                }
            }
            if (hasCorruptedScrapedRows && string.Equals(panel.PanelName, "DB-HVAC-01", StringComparison.OrdinalIgnoreCase))
            {
                ElectricalPanel cleanDef = ElectricalCalculator.CreateDefaultHvacPanel();
                panel.Loads = cleanDef.Loads;
                new ElectricalCalculator().CalculatePanel(panel);
                return;
            }
            bool modified = false;
            List<ElectricalLoad> cleanLoads = new List<ElectricalLoad>();
            foreach (var ld in panel.Loads)
            {
                if (ld == null) continue;
                if (IsInvalidOrHeaderLoad(ld.LoadName))
                {
                    modified = true;
                    continue;
                }
                cleanLoads.Add(ld);
            }
            if (modified)
            {
                panel.Loads = cleanLoads;
                for (int i = 0; i < panel.Loads.Count; i++)
                {
                    panel.Loads[i].Stt = i + 1;
                }
                try
                {
                    ElectricalCalculator calc = new ElectricalCalculator();
                    calc.CalculatePanel(panel);
                }
                catch { }
            }
        }


        private static readonly List<ElectricalPanel> _panels = new List<ElectricalPanel>();
        private static bool _loadedFromDwg = false;

        static PanelStorageService()

        {

            InitDefaultPanels();

        }

        public static void EnsurePanelsLoadedFromActiveDwg()
        {
            try
            {
                var doc = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager != null ? Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument : null;
                if (doc != null && !_loadedFromDwg)
                {
                    using (doc.LockDocument())
                    {
                        LoadPanelsFromDwg(doc.Database);
                    }
                }
            }
            catch { }
        }

        private static string GetAppDataPanelsDir()
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TaiAiAddin", "Panels");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
            catch { return null; }
        }

        public static void SavePanelToAppData(ElectricalPanel panel)
        {
            if (panel == null || string.IsNullOrEmpty(panel.PanelName)) return;
            try
            {
                string dir = GetAppDataPanelsDir();
                if (string.IsNullOrEmpty(dir)) return;
                Point3d org = new Point3d(panel.LastOriginX, panel.LastOriginY, 0);
                ResultBuffer rb = SerializePanelToXData(panel, org, panel.DrawingParams);
                if (rb == null) return;
                List<string> lines = new List<string>();
                foreach (TypedValue tv in rb.AsArray())
                {
                    if (tv.TypeCode == (short)DxfCode.ExtendedDataXCoordinate)
                    {
                        Point3d pt = (Point3d)tv.Value;
                        lines.Add(string.Format(CultureInfo.InvariantCulture, "{0}|{1:0.###},{2:0.###},{3:0.###}", tv.TypeCode, pt.X, pt.Y, pt.Z));
                    }
                    else
                    {
                        lines.Add(string.Format(CultureInfo.InvariantCulture, "{0}|{1}", tv.TypeCode, tv.Value));
                    }
                }
                string clean = panel.PanelName.Trim().Replace("/", "_").Replace("\\", "_").Replace(":", "_");
                File.WriteAllLines(Path.Combine(dir, clean + ".dat"), lines.ToArray(), System.Text.Encoding.UTF8);
            }
            catch { }
        }

        public static void LoadPanelsFromAppData()
        {
            try
            {
                string dir = GetAppDataPanelsDir();
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                foreach (string file in Directory.GetFiles(dir, "*.dat"))
                {
                    try
                    {
                        string[] lines = File.ReadAllLines(file, System.Text.Encoding.UTF8);
                        ResultBuffer rb = new ResultBuffer();
                        foreach (string line in lines)
                        {
                            if (string.IsNullOrEmpty(line)) continue;
                            int sep = line.IndexOf('|');
                            if (sep <= 0) continue;
                            short code;
                            if (!short.TryParse(line.Substring(0, sep), out code)) continue;
                            string valStr = line.Substring(sep + 1);
                            if (code == (short)DxfCode.ExtendedDataXCoordinate)
                            {
                                string[] xyz = valStr.Split(',');
                                double x = 0, y = 0, z = 0;
                                if (xyz.Length >= 2)
                                {
                                    double.TryParse(xyz[0], NumberStyles.Any, CultureInfo.InvariantCulture, out x);
                                    double.TryParse(xyz[1], NumberStyles.Any, CultureInfo.InvariantCulture, out y);
                                }
                                rb.Add(new TypedValue(code, new Point3d(x, y, z)));
                            }
                            else if (code == (short)DxfCode.ExtendedDataReal)
                            {
                                double d = 0;
                                double.TryParse(valStr, NumberStyles.Any, CultureInfo.InvariantCulture, out d);
                                rb.Add(new TypedValue(code, d));
                            }
                            else
                            {
                                rb.Add(new TypedValue(code, valStr));
                            }
                        }
                        Point3d org;
                        ElectricalPanel p = DeserializePanelFromXData(rb, out org);
                        if (p != null && !string.IsNullOrEmpty(p.PanelName) && p.Loads != null && p.Loads.Count > 0)
                        {
                            SanitizePanel(p);
                            UpsertPanelInMemory(p);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void InitDefaultPanels()

        {
            LoadPanelsFromAppData();

            if (_panels.Count == 0)

            {

                ElectricalPanel p1 = ElectricalCalculator.CreateDefaultHvacPanel();

                _panels.Add(p1);

                ElectricalPanel p2 = new ElectricalPanel();

                p2.PanelName = "DB-HVAC-02";

                p2.ParentPanelName = "DB-HVAC-01";

                p2.VoltageV = 380;

                p2.SimultaneousFactor = 0.85;

                p2.PowerFactor = 0.85;

                p2.DefaultCableType = "Cu/XLPE/PVC";

                p2.Incomer = IncomerType.SingleNormal;

                p2.HasCapacitorBank = false;

                p2.Loads.Add(new ElectricalLoad { LoadName = "PAU-01", PowerKW = 22.0, Phase = PhaseType.ThreePhase, Starter = StarterType.StarDelta, CableLength = 30.0 });

                p2.Loads.Add(new ElectricalLoad { LoadName = "AHU-01", PowerKW = 18.5, Phase = PhaseType.ThreePhase, Starter = StarterType.DOL, Control = ControlMode.AutoManual, CableLength = 25.0 });

                p2.Loads.Add(new ElectricalLoad { LoadName = "FCU-L02-01", PowerKW = 2.2, Phase = PhaseType.SinglePhase, CableLength = 20.0 });

                p2.Loads.Add(new ElectricalLoad { LoadName = "FCU-L02-02", PowerKW = 2.2, Phase = PhaseType.SinglePhase, CableLength = 20.0 });

                p2.Loads.Add(new ElectricalLoad { LoadName = "FCU-L02-03", PowerKW = 1.5, Phase = PhaseType.SinglePhase, CableLength = 20.0 });

                ElectricalCalculator calc = new ElectricalCalculator();

                calc.CalculatePanel(p2);

                _panels.Add(p2);

            }

        }

        public static List<ElectricalPanel> GetAllPanels()

        {
            EnsurePanelsLoadedFromActiveDwg();

            if (_panels.Count == 0) InitDefaultPanels();

            foreach (ElectricalPanel p in _panels)

            {

                if (p.Loads != null)

                {

                    foreach (var ld in p.Loads)

                    {

                        if (string.IsNullOrEmpty(ld.BreakerSpec))

                        {

                            ld.BreakerSpec = ld.Phase == PhaseType.ThreePhase ? "MCCB 3P-25kA 40A" : "MCB 1P-6kA 16A";

                        }

                        if (string.IsNullOrEmpty(ld.CableSpec))

                        {

                            ld.UpdateCableSpec();

                        }

                    }

                }

            }

            return _panels;

        }

        public static ElectricalPanel GetPanelByName(string name)

        {

            if (string.IsNullOrEmpty(name)) return null;
            EnsurePanelsLoadedFromActiveDwg();

            foreach (ElectricalPanel p in _panels)

            {

                if (string.Equals(p.PanelName, name, StringComparison.OrdinalIgnoreCase))
                {
                    SanitizePanel(p);
                    return p;
                }

            }

            return null;

        }

        public static void UpsertPanelInMemory(ElectricalPanel panel)
        {
            if (panel == null || string.IsNullOrEmpty(panel.PanelName)) return;
            for (int i = 0; i < _panels.Count; i++)
            {
                if (string.Equals(_panels[i].PanelName, panel.PanelName, StringComparison.OrdinalIgnoreCase))
                {
                    _panels[i] = panel;
                    return;
                }
            }
            _panels.Add(panel);
        }

                public static void RenamePanel(string oldName, string newName)
        {
            if (string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName) || oldName.Equals(newName, StringComparison.OrdinalIgnoreCase)) return;

            for (int i = 0; i < _panels.Count; i++)
            {
                if (string.Equals(_panels[i].PanelName, oldName, StringComparison.OrdinalIgnoreCase))
                {
                    _panels[i].PanelName = newName;
                    break;
                }
            }

            try
            {
                var doc = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager != null ? Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument : null;
                if (doc != null)
                {
                    using (doc.LockDocument())
                    using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                    {
                        DBDictionary nod = (DBDictionary)tr.GetObject(doc.Database.NamedObjectsDictionaryId, OpenMode.ForWrite);
                        if (nod.Contains(NodPanelsDictKey))
                        {
                            DBDictionary panelDict = (DBDictionary)tr.GetObject(nod.GetAt(NodPanelsDictKey), OpenMode.ForWrite);
                            string oldKey = oldName.Trim().ToUpperInvariant();
                            string newKey = newName.Trim().ToUpperInvariant();
                            if (panelDict.Contains(oldKey))
                            {
                                ObjectId xid = panelDict.GetAt(oldKey);
                                panelDict.Remove(oldKey);
                                panelDict.SetAt(newKey, tr.GetObject(xid, OpenMode.ForWrite));
                            }
                        }
                        tr.Commit();
                    }
                }
            }
            catch { }
        }

public static void AddOrUpdatePanel(ElectricalPanel panel)

        {

            if (panel == null || string.IsNullOrEmpty(panel.PanelName)) return;

            UpsertPanelInMemory(panel);
            SavePanelToAppData(panel);

            try
            {
                var doc = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager != null ? Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument : null;
                if (doc != null)
                {
                    using (doc.LockDocument())
                    {
                        SavePanelToNod(doc.Database, panel);
                    }
                }
            }
            catch { }

        }

        public static bool DeletePanel(string name)

        {

            if (string.IsNullOrEmpty(name) || _panels.Count <= 1) return false;

            for (int i = 0; i < _panels.Count; i++)

            {

                if (string.Equals(_panels[i].PanelName, name, StringComparison.OrdinalIgnoreCase))

                {

                    _panels.RemoveAt(i);

                    try
                    {
                        var doc = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager != null ? Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument : null;
                        if (doc != null)
                        {
                            using (doc.LockDocument())
                            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                            {
                                DBDictionary nod = (DBDictionary)tr.GetObject(doc.Database.NamedObjectsDictionaryId, OpenMode.ForWrite);
                                if (nod.Contains(NodPanelsDictKey))
                                {
                                    DBDictionary panelDict = (DBDictionary)tr.GetObject(nod.GetAt(NodPanelsDictKey), OpenMode.ForWrite);
                                    string key = name.Trim().ToUpperInvariant();
                                    if (panelDict.Contains(key))
                                    {
                                        ObjectId xid = panelDict.GetAt(key);
                                        DBObject xrec = tr.GetObject(xid, OpenMode.ForWrite);
                                        xrec.Erase();
                                        panelDict.Remove(key);
                                    }
                                }
                                tr.Commit();
                            }
                        }
                    }
                    catch { }

                    return true;

                }

            }

            return false;

        }

        public static void SavePanelsToDwg(Database db)
        {
            if (db == null) return;
            try
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    DBDictionary nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForWrite);
                    DBDictionary panelDict;
                    if (nod.Contains(NodPanelsDictKey))
                    {
                        panelDict = (DBDictionary)tr.GetObject(nod.GetAt(NodPanelsDictKey), OpenMode.ForWrite);
                    }
                    else
                    {
                        panelDict = new DBDictionary();
                        nod.SetAt(NodPanelsDictKey, panelDict);
                        tr.AddNewlyCreatedDBObject(panelDict, true);
                    }

                    foreach (ElectricalPanel p in _panels)
                    {
                        if (p == null || string.IsNullOrEmpty(p.PanelName)) continue;
                        Point3d savedOrg = new Point3d(p.LastOriginX, p.LastOriginY, 0);
                        ResultBuffer rb = SerializePanelToXData(p, savedOrg, p.DrawingParams);
                        if (rb != null)
                        {
                            string key = p.PanelName.Trim().ToUpperInvariant();
                            if (panelDict.Contains(key))
                            {
                                Xrecord xrec = (Xrecord)tr.GetObject(panelDict.GetAt(key), OpenMode.ForWrite);
                                xrec.Data = rb;
                            }
                            else
                            {
                                Xrecord xrec = new Xrecord();
                                xrec.Data = rb;
                                panelDict.SetAt(key, xrec);
                                tr.AddNewlyCreatedDBObject(xrec, true);
                            }
                        }
                    }
                    tr.Commit();
                }
            }
            catch { }
        }

        public static void SavePanelToNod(Database db, ElectricalPanel panel)
        {
            if (db == null || panel == null || string.IsNullOrEmpty(panel.PanelName)) return;
            try
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    DBDictionary nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForWrite);
                    DBDictionary panelDict;
                    if (nod.Contains(NodPanelsDictKey))
                    {
                        panelDict = (DBDictionary)tr.GetObject(nod.GetAt(NodPanelsDictKey), OpenMode.ForWrite);
                    }
                    else
                    {
                        panelDict = new DBDictionary();
                        nod.SetAt(NodPanelsDictKey, panelDict);
                        tr.AddNewlyCreatedDBObject(panelDict, true);
                    }

                    Point3d savedOrg = new Point3d(panel.LastOriginX, panel.LastOriginY, 0);
                    ResultBuffer rb = SerializePanelToXData(panel, savedOrg, panel.DrawingParams);
                    if (rb != null)
                    {
                        string key = panel.PanelName.Trim().ToUpperInvariant();
                        if (panelDict.Contains(key))
                        {
                            Xrecord xrec = (Xrecord)tr.GetObject(panelDict.GetAt(key), OpenMode.ForWrite);
                            xrec.Data = rb;
                        }
                        else
                        {
                            Xrecord xrec = new Xrecord();
                            xrec.Data = rb;
                            panelDict.SetAt(key, xrec);
                            tr.AddNewlyCreatedDBObject(xrec, true);
                        }
                    }
                    tr.Commit();
                }
            }
            catch { }
        }

        public static List<ElectricalPanel> LoadPanelsFromDwg(Database db)
        {
            if (db == null) return _panels;
            try
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    DBDictionary nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
                    if (nod.Contains(NodPanelsDictKey))
                    {
                        DBDictionary panelDict = (DBDictionary)tr.GetObject(nod.GetAt(NodPanelsDictKey), OpenMode.ForRead);
                        foreach (DBDictionaryEntry entry in panelDict)
                        {
                            if (entry.Value.IsValid && !entry.Value.IsErased)
                            {
                                Xrecord xrec = tr.GetObject(entry.Value, OpenMode.ForRead) as Xrecord;
                                if (xrec != null && xrec.Data != null)
                                {
                                    Point3d dummy;
                                    ElectricalPanel p = DeserializePanelFromXData(xrec.Data, out dummy);
                                    if (p != null && !string.IsNullOrEmpty(p.PanelName))
                                    {
                                        SanitizePanel(p);
                                        UpsertPanelInMemory(p);
                                        _loadedFromDwg = true;
                                    }
                                }
                            }
                        }
                    }
                    tr.Commit();
                }
            }
            catch { }
            return _panels;
        }

        /// <summary>

        /// Tạo ResultBuffer chứa toàn bộ thông số cấu hình và danh sách phụ tải của tủ để lưu vào XData của đối tượng CAD

        /// </summary>

        public static ResultBuffer SerializePanelToXData(ElectricalPanel panel, Point3d origin, DrawingParameters p = null)
        {
            if (panel == null) return null;

            if (Math.Abs(origin.X) > 1e-6 || Math.Abs(origin.Y) > 1e-6)
            {
                panel.LastOriginX = origin.X;
                panel.LastOriginY = origin.Y;
                panel.HasLastOrigin = true;
            }
            else if (panel.HasLastOrigin)
            {
                origin = new Point3d(panel.LastOriginX, panel.LastOriginY, 0);
            }

            ResultBuffer rb = new ResultBuffer();
            rb.Add(new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppName));
            rb.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, panel.PanelName ?? ""));
            rb.Add(new TypedValue((int)DxfCode.ExtendedDataXCoordinate, origin));
            rb.Add(new TypedValue((int)DxfCode.ExtendedDataReal, panel.VoltageV));
            rb.Add(new TypedValue((int)DxfCode.ExtendedDataReal, panel.SimultaneousFactor));
            rb.Add(new TypedValue((int)DxfCode.ExtendedDataReal, panel.PowerFactor));
            rb.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, panel.DefaultCableType ?? "Cu/XLPE/PVC"));

            string panelExt = string.Format(CultureInfo.InvariantCulture,
                "CFG:{0}|{1}|{2}|{3:0.###}|{4}|{5:0.###}|{6:0.###}|{7}|{8:0.###}|{9}|{10}",
                (int)panel.Incomer,
                panel.ParentPanelName ?? "",
                panel.HasCapacitorBank ? "1" : "0",
                panel.CapacitorBankKvar,
                panel.CapacitorSteps,
                panel.LastOriginX,
                panel.LastOriginY,
                panel.HasLastOrigin ? "1" : "0",
                panel.FeederLengthM,
                (int)panel.FeederInstallMethod,
                panel.IsEssentialPanel ? "1" : "0"
            );
            rb.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, panelExt));

            if (panel.Loads != null)
            {
                foreach (ElectricalLoad l in panel.Loads)
                {
                    if (l == null) continue;
                    string loadStr = string.Format(CultureInfo.InvariantCulture,
                        "{0}|{1}|{2}|{3:0.###}|{4:0.###}|{5:0.###}|{6:0.###}|{7}|{8}|{9}|{10}|{11}|{12:0.###}|{13}|{14}|{15}|{16}|{17}|{18}|{19:0.###}|{20}|{21:0.#}|{22}|{23}|{24}|{25}",
                        l.Stt,
                        (l.LoadName ?? "").Replace("|", "/"),
                        l.Phase == PhaseType.ThreePhase ? "3" : "1",
                        l.PowerKW,
                        l.PowerR,
                        l.PowerY,
                        l.PowerB,
                        (l.BreakerSpec ?? "").Replace("|", "/"),
                        (l.FullCableString ?? "").Replace("|", "/"),
                        l.HasDol ? "1" : "0",
                        (int)l.Starter,
                        (int)l.Control,
                        l.CableLength,
                        (l.CircuitNumber ?? "").Replace("|", "/"),
                        (l.BreakerType ?? "").Replace("|", "/"),
                        l.IsControlGrouped ? "1" : "0",
                        (l.LoadType ?? "Động cơ").Replace("|", "/"),
                        l.IsSpare ? "1" : "0",
                        l.DrawOutgoingWire ? "1" : "0",
                        l.LoadCosPhi,
                        (int)l.InstallMethod,
                        l.AmbientTempC,
                        l.GroupedCircuitsCount,
                        l.ParallelRuns,
                        l.IsEssentialLoad ? "1" : "0",
                        (l.TargetChildPanelName ?? "").Replace("|", "/")
                    );
                    rb.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, "LOAD:" + loadStr));
                }
            }

            if (p == null && panel.DrawingParams != null) p = panel.DrawingParams;
            if (p != null)
            {
                panel.DrawingParams = p;
                string pStr = string.Format(CultureInfo.InvariantCulture,
                    "PARAMS:{0}|{1}|{2}|{3}|{4:0.###}|{5:0.###}|{6:0.###}|{7:0.###}|{8}|{9}|{10}|{11}|{12}|{13}|{14}|{15}|{16}|{17}|{18}|{19}|{20}|{21}|{22:0.###}",
                    (int)p.LayoutScheme,
                    (int)p.TreeOrientation,
                    (int)p.SymbolRegion,
                    (int)p.DiagramType,
                    p.ColWidth,
                    p.RowCableHeight,
                    p.RowNameHeight,
                    p.RowPowerHeight,
                    p.SplitCableTwoLines ? "1" : "0",
                    p.IncludeFuse ? "1" : "0",
                    p.IncludeLamps ? "1" : "0",
                    p.IncludeRelay ? "1" : "0",
                    p.IncludeMct ? "1" : "0",
                    p.IncludeSpd ? "1" : "0",
                    p.IncludeSpare ? "1" : "0",
                    p.SpareCount3P,
                    p.SpareCount1P,
                    p.IncludeTitleBlock ? "1" : "0",
                    p.IncludeLegend ? "1" : "0",
                    p.DrawFrontView ? "1" : "0",
                    p.IncludeFuse2 ? "1" : "0",
                    p.IncludeLamps2 ? "1" : "0",
                    p.CadDrawScale > 0.0 ? p.CadDrawScale : 55.0
                );
                rb.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, pStr));

                if (p.SldCustomItems != null)
                {
                    foreach (var it in p.SldCustomItems)
                    {
                        if (it == null) continue;
                        string itStr = string.Format(CultureInfo.InvariantCulture,
                            "SLDITEM:{0}|{1:0.###}|{2:0.###}|{3:0.###}|{4:0.###}|{5}|{6}|{7}|{8}|{9}|{10:0.###}|{11:0.###}",
                            it.Id ?? "",
                            it.OffsetX,
                            it.OffsetY,
                            it.RotationAngle,
                            it.Scale,
                            it.IsDeleted ? "1" : "0",
                            it.IsCopied ? "1" : "0",
                            (it.DisplayName ?? "").Replace("|", "/"),
                            it.ItemType ?? "",
                            it.LoadIndex,
                            it.Width,
                            it.Height
                        );
                        rb.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, itStr));
                    }
                }
            }

            return rb;
        }

        public static ElectricalPanel DeserializePanelFromXData(ResultBuffer rb, out Point3d origin)
        {
            origin = Point3d.Origin;
            if (rb == null) return null;

            TypedValue[] tvs = rb.AsArray();
            if (tvs == null || tvs.Length < 2) return null;

            ElectricalPanel panel = new ElectricalPanel();
            panel.Loads.Clear();
            int state = 0;

            foreach (TypedValue tv in tvs)
            {
                if (tv.TypeCode == (short)DxfCode.ExtendedDataRegAppName)
                {
                    continue;
                }
                if (state == 0 && tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString)
                {
                    panel.PanelName = tv.Value.ToString();
                    state++;
                }
                else if (state == 1 && tv.TypeCode == (short)DxfCode.ExtendedDataXCoordinate)
                {
                    origin = (Point3d)tv.Value;
                    if (Math.Abs(origin.X) > 1e-6 || Math.Abs(origin.Y) > 1e-6)
                    {
                        panel.LastOriginX = origin.X;
                        panel.LastOriginY = origin.Y;
                        panel.HasLastOrigin = true;
                    }
                    state++;
                }
                else if (state == 2 && tv.TypeCode == (short)DxfCode.ExtendedDataReal)
                {
                    panel.VoltageV = Convert.ToDouble(tv.Value);
                    panel.PanelPhaseSystem = (panel.VoltageV > 0 && panel.VoltageV <= 240) ? PhaseType.SinglePhase : PhaseType.ThreePhase;
                    state++;
                }
                else if (state == 3 && tv.TypeCode == (short)DxfCode.ExtendedDataReal)
                {
                    panel.SimultaneousFactor = Convert.ToDouble(tv.Value);
                    state++;
                }
                else if (state == 4 && tv.TypeCode == (short)DxfCode.ExtendedDataReal)
                {
                    panel.PowerFactor = Convert.ToDouble(tv.Value);
                    state++;
                }
                else if (state == 5 && tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && !tv.Value.ToString().StartsWith("LOAD:") && !tv.Value.ToString().StartsWith("CFG:") && !tv.Value.ToString().StartsWith("PARAMS:") && !tv.Value.ToString().StartsWith("SLDITEM:"))
                {
                    panel.DefaultCableType = tv.Value.ToString();
                    state++;
                }
                else if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString)
                {
                    string str = tv.Value.ToString();
                    if (str.StartsWith("CFG:"))
                    {
                        string data = str.Substring(4);
                        string[] parts = data.Split('|');
                        if (parts.Length >= 5)
                        {
                            int incVal;
                            if (int.TryParse(parts[0], out incVal)) panel.Incomer = (IncomerType)incVal;
                            panel.ParentPanelName = parts[1];
                            panel.HasCapacitorBank = parts[2] == "1";
                            double ck;
                            if (double.TryParse(parts[3], NumberStyles.Any, CultureInfo.InvariantCulture, out ck)) panel.CapacitorBankKvar = ck;
                            int cs;
                            if (int.TryParse(parts[4], out cs)) panel.CapacitorSteps = cs;
                        }
                        if (parts.Length >= 8)
                        {
                            double ox, oy;
                            if (double.TryParse(parts[5], NumberStyles.Any, CultureInfo.InvariantCulture, out ox)) panel.LastOriginX = ox;
                            if (double.TryParse(parts[6], NumberStyles.Any, CultureInfo.InvariantCulture, out oy)) panel.LastOriginY = oy;
                            if (parts[7] == "1")
                            {
                                panel.HasLastOrigin = true;
                                origin = new Point3d(panel.LastOriginX, panel.LastOriginY, 0);
                            }
                        }
                        if (parts.Length >= 11)
                        {
                            double fLen;
                            int fMeth;
                            if (double.TryParse(parts[8], NumberStyles.Any, CultureInfo.InvariantCulture, out fLen) && fLen >= 0.0) panel.FeederLengthM = fLen;
                            if (int.TryParse(parts[9], out fMeth)) panel.FeederInstallMethod = (CableInstallationMethod)fMeth;
                            panel.IsEssentialPanel = (parts[10] == "1");
                        }
                    }
                    else if (str.StartsWith("LOAD:"))
                    {
                        string data = str.Substring(5);
                        string[] parts = data.Split('|');
                        if (parts.Length >= 10)
                        {
                            ElectricalLoad load = new ElectricalLoad();
                            int stt;
                            int.TryParse(parts[0], out stt);
                            load.Stt = stt;
                            load.LoadName = parts[1];
                            load.Phase = parts[2] == "3" ? PhaseType.ThreePhase : PhaseType.SinglePhase;
                            double p, pr, py, pb;
                            double.TryParse(parts[3], NumberStyles.Any, CultureInfo.InvariantCulture, out p);
                            double.TryParse(parts[4], NumberStyles.Any, CultureInfo.InvariantCulture, out pr);
                            double.TryParse(parts[5], NumberStyles.Any, CultureInfo.InvariantCulture, out py);
                            double.TryParse(parts[6], NumberStyles.Any, CultureInfo.InvariantCulture, out pb);
                            load.PowerKW = p;
                            load.PowerR = pr;
                            load.PowerY = py;
                            load.PowerB = pb;
                            load.BreakerSpec = parts[7];
                            load.FullCableString = parts[8];
                            load.HasDol = parts[9] == "1";

                            if (parts.Length >= 13)
                            {
                                int stVal, ctrlVal;
                                if (int.TryParse(parts[10], out stVal)) load.Starter = (StarterType)stVal;
                                if (int.TryParse(parts[11], out ctrlVal)) load.Control = (ControlMode)ctrlVal;
                                double len;
                                if (double.TryParse(parts[12], NumberStyles.Any, CultureInfo.InvariantCulture, out len)) load.CableLength = len;
                            }
                            if (parts.Length >= 16)
                            {
                                if (!string.IsNullOrEmpty(parts[13])) load.CircuitNumber = parts[13];
                                if (!string.IsNullOrEmpty(parts[14])) load.BreakerType = parts[14];
                                load.IsControlGrouped = (parts[15] == "1");
                            }
                            if (parts.Length >= 19)
                            {
                                if (!string.IsNullOrEmpty(parts[16])) load.LoadType = parts[16];
                                load.IsSpare = (parts[17] == "1");
                                load.DrawOutgoingWire = (parts[18] == "1");
                            }
                            if (parts.Length >= 26)
                            {
                                double lCos, lTemp;
                                int lMeth, lGrp, lPar;
                                if (double.TryParse(parts[19], NumberStyles.Any, CultureInfo.InvariantCulture, out lCos) && lCos > 0.4) load.LoadCosPhi = lCos;
                                if (int.TryParse(parts[20], out lMeth)) load.InstallMethod = (CableInstallationMethod)lMeth;
                                if (double.TryParse(parts[21], NumberStyles.Any, CultureInfo.InvariantCulture, out lTemp) && lTemp > 10.0) load.AmbientTempC = lTemp;
                                if (int.TryParse(parts[22], out lGrp) && lGrp >= 1) load.GroupedCircuitsCount = lGrp;
                                if (int.TryParse(parts[23], out lPar) && lPar >= 1) load.ParallelRuns = lPar;
                                load.IsEssentialLoad = (parts[24] == "1");
                                load.TargetChildPanelName = parts[25] ?? "";
                            }
                            panel.Loads.Add(load);
                        }
                    }
                    else if (str.StartsWith("PARAMS:"))
                    {
                        try
                        {
                            string[] pParts = str.Substring(7).Split('|');
                            if (panel.DrawingParams == null) panel.DrawingParams = new DrawingParameters();
                            DrawingParameters p = panel.DrawingParams;
                            if (pParts.Length >= 4)
                            {
                                int ls, to, sr, dt;
                                if (int.TryParse(pParts[0], out ls)) p.LayoutScheme = (LayoutScheme)ls;
                                if (int.TryParse(pParts[1], out to)) p.TreeOrientation = (TreeOrientation)to;
                                if (int.TryParse(pParts[2], out sr)) p.SymbolRegion = (SymbolRegion)sr;
                                if (int.TryParse(pParts[3], out dt)) p.DiagramType = (SldDiagramType)dt;
                            }
                            if (pParts.Length >= 9)
                            {
                                double cw, rch, rnh, rph;
                                if (double.TryParse(pParts[4], NumberStyles.Any, CultureInfo.InvariantCulture, out cw)) p.ColWidth = cw;
                                if (double.TryParse(pParts[5], NumberStyles.Any, CultureInfo.InvariantCulture, out rch)) p.RowCableHeight = rch;
                                if (double.TryParse(pParts[6], NumberStyles.Any, CultureInfo.InvariantCulture, out rnh)) p.RowNameHeight = rnh;
                                if (double.TryParse(pParts[7], NumberStyles.Any, CultureInfo.InvariantCulture, out rph)) p.RowPowerHeight = rph;
                                p.SplitCableTwoLines = (pParts[8] == "1");
                            }
                            if (pParts.Length >= 20)
                            {
                                p.IncludeFuse = (pParts[9] == "1");
                                p.IncludeLamps = (pParts[10] == "1");
                                p.IncludeRelay = (pParts[11] == "1");
                                p.IncludeMct = (pParts[12] == "1");
                                p.IncludeSpd = (pParts[13] == "1");
                                p.IncludeSpare = (pParts[14] == "1");
                                int sp3, sp1;
                                if (int.TryParse(pParts[15], out sp3)) p.SpareCount3P = sp3;
                                if (int.TryParse(pParts[16], out sp1)) p.SpareCount1P = sp1;
                                p.IncludeTitleBlock = (pParts[17] == "1");
                                p.IncludeLegend = (pParts[18] == "1");
                                p.DrawFrontView = (pParts[19] == "1");
                            }
                            if (pParts.Length >= 22)
                            {
                                p.IncludeFuse2 = (pParts[20] == "1");
                                p.IncludeLamps2 = (pParts[21] == "1");
                            }
                            if (pParts.Length >= 23)
                            {
                                double cds;
                                if (double.TryParse(pParts[22], NumberStyles.Any, CultureInfo.InvariantCulture, out cds) && cds > 0.0)
                                {
                                    p.CadDrawScale = cds;
                                }
                            }
                        }
                        catch { }
                    }
                    else if (str.StartsWith("SLDITEM:"))
                    {
                        try
                        {
                            string[] itParts = str.Substring(8).Split('|');
                            if (panel.DrawingParams == null) panel.DrawingParams = new DrawingParameters();
                            if (panel.DrawingParams.SldCustomItems == null) panel.DrawingParams.SldCustomItems = new System.Collections.Generic.List<SldInteractiveItem>();
                            if (itParts.Length >= 7)
                            {
                                string id = itParts[0];
                                double offX, offY, rot, scale;
                                double.TryParse(itParts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out offX);
                                double.TryParse(itParts[2], NumberStyles.Any, CultureInfo.InvariantCulture, out offY);
                                double.TryParse(itParts[3], NumberStyles.Any, CultureInfo.InvariantCulture, out rot);
                                double.TryParse(itParts[4], NumberStyles.Any, CultureInfo.InvariantCulture, out scale);
                                bool isDel = (itParts[5] == "1");
                                bool isCopied = (itParts[6] == "1");
                                string disp = (itParts.Length > 7) ? itParts[7] : id;
                                string itType = (itParts.Length > 8) ? itParts[8] : "BranchBreaker";
                                int ldIdx = -1;
                                if (itParts.Length > 9) int.TryParse(itParts[9], out ldIdx);
                                double w = 30.0, h = 30.0;
                                if (itParts.Length > 10) double.TryParse(itParts[10], NumberStyles.Any, CultureInfo.InvariantCulture, out w);
                                if (itParts.Length > 11) double.TryParse(itParts[11], NumberStyles.Any, CultureInfo.InvariantCulture, out h);

                                SldInteractiveItem item = new SldInteractiveItem(id, disp, itType, w, h)
                                {
                                    OffsetX = offX,
                                    OffsetY = offY,
                                    RotationAngle = rot,
                                    Scale = (scale > 0) ? scale : 1.0,
                                    IsDeleted = isDel,
                                    IsCopied = isCopied,
                                    LoadIndex = ldIdx
                                };
                                panel.DrawingParams.SldCustomItems.Add(item);
                            }
                        }
                        catch { }
                    }
                }
            }

            ElectricalCalculator calc = new ElectricalCalculator();
            calc.CalculatePanel(panel);
            return panel;
        }

        public static Point3d GetEntityAnchorPoint(Entity ent)
        {
            if (ent == null) return Point3d.Origin;
            try
            {
                if (ent is Line) return ((Line)ent).StartPoint;
                if (ent is BlockReference) return ((BlockReference)ent).Position;
                if (ent is Circle) return ((Circle)ent).Center;
                if (ent is MText) return ((MText)ent).Location;
                if (ent is DBText) return ((DBText)ent).Position;
                if (ent is Polyline)
                {
                    Polyline pl = (Polyline)ent;
                    if (pl.NumberOfVertices > 0) return pl.GetPoint3dAt(0);
                }
                return ent.GeometricExtents.MinPoint;
            }
            catch
            {
                return Point3d.Origin;
            }
        }

        /// <summary>
        /// Phóng đồng bộ tỷ lệ CAD quanh điểm chuẩn origin cho toàn bộ danh sách thực thể SLD mới tạo.
        /// </summary>
        public static void ScaleEntitiesUniformly(Transaction tr, System.Collections.IEnumerable entityIds, Point3d origin, double cadScale)
        {
            if (tr == null || entityIds == null || cadScale <= 0.0 || Math.Abs(cadScale - 1.0) <= 1e-4) return;
            Matrix3d scaleMat = Matrix3d.Scaling(cadScale, origin);
            HashSet<ObjectId> processed = new HashSet<ObjectId>();
            foreach (ObjectId id in entityIds)
            {
                if (!id.IsValid || id.IsNull || id.IsErased || !processed.Add(id)) continue;
                try
                {
                    DBObject obj = tr.GetObject(id, OpenMode.ForWrite, false, true);
                    Entity ent = obj as Entity;
                    if (ent != null && !(ent is AttributeReference))
                    {
                        ent.TransformBy(scaleMat);
                    }
                }
                catch { }
            }
        }

        public static void AttachAnchorAndRoleXData(Transaction tr, string panelName, ResultBuffer fullRb, System.Collections.IEnumerable drawnIds, Dictionary<ObjectId, string> roleTags)
        {
            if (tr == null || drawnIds == null) return;

            int i = 0;
            foreach (ObjectId id in drawnIds)
            {
                if (!id.IsValid || id.IsNull || id.IsErased) continue;
                try
                {
                    DBObject obj = tr.GetObject(id, OpenMode.ForWrite, false, true);
                    if (obj == null || (obj is AttributeReference)) continue;
                    Entity ent = obj as Entity;
                    Point3d anchorPt = GetEntityAnchorPoint(ent);

                    if (i == 0 && fullRb != null)
                    {
                        ResultBuffer rb0 = new ResultBuffer();
                        foreach (TypedValue tv in fullRb.AsArray())
                        {
                            if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null && tv.Value.ToString().StartsWith("ANCHOR:"))
                                continue;
                            rb0.Add(tv);
                        }
                        rb0.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString,
                            string.Format(CultureInfo.InvariantCulture, "ANCHOR:{0:0.###}|{1:0.###}", anchorPt.X, anchorPt.Y)));
                        if (roleTags != null && roleTags.ContainsKey(id))
                        {
                            rb0.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, roleTags[id]));
                        }
                        obj.XData = rb0;
                    }
                    else
                    {
                        ResultBuffer rbItem = new ResultBuffer(
                            new TypedValue((int)DxfCode.ExtendedDataRegAppName, RegAppName),
                            new TypedValue((int)DxfCode.ExtendedDataAsciiString, panelName ?? "")
                        );
                        if (roleTags != null && roleTags.ContainsKey(id))
                        {
                            rbItem.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, roleTags[id]));
                        }
                        obj.XData = rbItem;
                    }
                    i++;
                }
                catch { }
            }
        }

        public static List<ObjectId> CollectAllPanelEntityIds(Database db, Transaction tr, string panelName)
        {
            List<ObjectId> result = new List<ObjectId>();
            HashSet<ObjectId> seen = new HashSet<ObjectId>();
            if (db == null || tr == null || string.IsNullOrEmpty(panelName)) return result;

            try
            {
                DBDictionary groupDict = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
                string cleanName = "TAIAI_PANEL_" + panelName.Replace("-", "_").Replace(" ", "_");
                if (groupDict.Contains(cleanName))
                {
                    Group grp = tr.GetObject(groupDict.GetAt(cleanName), OpenMode.ForRead) as Group;
                    if (grp != null)
                    {
                        foreach (ObjectId id in grp.GetAllEntityIds())
                        {
                            if (id.IsValid && !id.IsNull && !id.IsErased && seen.Add(id))
                                result.Add(id);
                        }
                    }
                }
            }
            catch { }

            try
            {
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
                foreach (ObjectId id in btr)
                {
                    if (!id.IsValid || id.IsNull || id.IsErased || seen.Contains(id)) continue;
                    DBObject obj = tr.GetObject(id, OpenMode.ForRead, false, true);
                    if (obj == null) continue;
                    ResultBuffer rb = obj.GetXDataForApplication(RegAppName);
                    if (rb != null)
                    {
                        TypedValue[] tvs = rb.AsArray();
                        for (int i = 0; i < tvs.Length; i++)
                        {
                            if (tvs[i].TypeCode == (short)DxfCode.ExtendedDataAsciiString && tvs[i].Value != null)
                            {
                                string s = tvs[i].Value.ToString();
                                if (string.Equals(s, panelName, StringComparison.OrdinalIgnoreCase))
                                {
                                    if (seen.Add(id)) result.Add(id);
                                    break;
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            return result;
        }

        /// <summary>
        /// Đọc ngược tọa độ thực tế trên bản vẽ CAD (khi Kỹ sư dùng lệnh MOVE kéo cả sơ đồ hoặc kéo riêng từng thiết bị)
        /// để cập nhật chính xác Origin mới và OffsetX/OffsetY của từng thiết bị trong SldCustomItems.
        /// </summary>
        public static bool SyncLivePositionsFromCad(Database db, Transaction tr, ElectricalPanel panel, DrawingParameters p, out Point3d liveOrigin)
        {
            liveOrigin = (panel != null && panel.HasLastOrigin)
                ? new Point3d(panel.LastOriginX, panel.LastOriginY, 0)
                : Point3d.Origin;
            bool foundAny = (panel != null && panel.HasLastOrigin);
            if (db == null || tr == null || panel == null) return foundAny;
            if (p == null) p = panel.DrawingParams ?? new DrawingParameters();

            List<ObjectId> ids = CollectAllPanelEntityIds(db, tr, panel.PanelName);
            double deltaMoveX = 0.0;
            double deltaMoveY = 0.0;
            Point3d savedOrigin = liveOrigin;
            bool foundAnchor = false;
            double drawnCadScale = 1.0;

            // Bước 1: Tìm thực thể gốc mang ANCHOR:<initX>|<initY> và tọa độ origin lúc vẽ
            foreach (ObjectId id in ids)
            {
                if (id.IsErased) continue;
                Entity ent = tr.GetObject(id, OpenMode.ForRead, false, true) as Entity;
                if (ent == null) continue;
                ResultBuffer rb = ent.GetXDataForApplication(RegAppName);
                if (rb == null) continue;

                bool hasCoord = false;
                double initAnchorX = 0, initAnchorY = 0;
                bool hasAnchorTag = false;

                foreach (TypedValue tv in rb.AsArray())
                {
                    if (tv.TypeCode == (short)DxfCode.ExtendedDataXCoordinate)
                    {
                        savedOrigin = (Point3d)tv.Value;
                        hasCoord = true;
                    }
                    else if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                    {
                        string s = tv.Value.ToString();
                        if (s.StartsWith("PARAMS:"))
                        {
                            string[] pp = s.Substring(7).Split('|');
                            double cds;
                            if (pp.Length >= 23 && double.TryParse(pp[22], NumberStyles.Any, CultureInfo.InvariantCulture, out cds) && cds > 0.0)
                            {
                                drawnCadScale = cds;
                            }
                        }
                        else if (s.StartsWith("ANCHOR:"))
                        {
                            string[] ap = s.Substring(7).Split('|');
                            if (ap.Length >= 2)
                            {
                                double.TryParse(ap[0], NumberStyles.Any, CultureInfo.InvariantCulture, out initAnchorX);
                                double.TryParse(ap[1], NumberStyles.Any, CultureInfo.InvariantCulture, out initAnchorY);
                                hasAnchorTag = true;
                            }
                        }
                    }
                }

                if (hasCoord)
                {
                    if (hasAnchorTag)
                    {
                        Point3d curAnchor = GetEntityAnchorPoint(ent);
                        deltaMoveX = curAnchor.X - initAnchorX;
                        deltaMoveY = curAnchor.Y - initAnchorY;
                    }
                    liveOrigin = new Point3d(savedOrigin.X + deltaMoveX, savedOrigin.Y + deltaMoveY, 0);
                    panel.LastOriginX = liveOrigin.X;
                    panel.LastOriginY = liveOrigin.Y;
                    panel.HasLastOrigin = true;
                    foundAny = true;
                    foundAnchor = true;
                    break;
                }
            }

            // Bước 2: Kiểm tra từng thiết bị có gắn ROLE:<ItemId>|<InitEntX>|<InitEntY> để đọc độ dời riêng trên CAD
            foreach (ObjectId id in ids)
            {
                if (id.IsErased) continue;
                Entity ent = tr.GetObject(id, OpenMode.ForRead, false, true) as Entity;
                if (ent == null) continue;
                ResultBuffer rb = ent.GetXDataForApplication(RegAppName);
                if (rb == null) continue;

                foreach (TypedValue tv in rb.AsArray())
                {
                    if (tv.TypeCode == (short)DxfCode.ExtendedDataAsciiString && tv.Value != null)
                    {
                        string s = tv.Value.ToString();
                        if (s.StartsWith("ROLE:"))
                        {
                            // Định dạng ROLE:<ItemId>|<InitEntX>|<InitEntY>
                            string[] rp = s.Substring(5).Split('|');
                            if (rp.Length >= 3)
                            {
                                string itemId = rp[0];
                                double initEntX = 0, initEntY = 0;
                                double.TryParse(rp[1], NumberStyles.Any, CultureInfo.InvariantCulture, out initEntX);
                                double.TryParse(rp[2], NumberStyles.Any, CultureInfo.InvariantCulture, out initEntY);

                                Point3d curEnt = GetEntityAnchorPoint(ent);
                                // Độ dời riêng của thiết bị (đã trừ đi độ dời chung deltaMove của cả sơ đồ)
                                double itemDeltaCadX = (curEnt.X - initEntX) - (foundAnchor ? deltaMoveX : 0.0);
                                double itemDeltaCadY = (curEnt.Y - initEntY) - (foundAnchor ? deltaMoveY : 0.0);

                                if (Math.Abs(itemDeltaCadX) > 0.05 || Math.Abs(itemDeltaCadY) > 0.05)
                                {
                                    SldInteractiveItem cItem = p.GetOrCreateCustomItem(itemId, itemId, "BranchBreaker", 36.0, 24.0);
                                    double scaleDiv = (drawnCadScale > 0.0) ? drawnCadScale : 1.0;
                                    cItem.OffsetX += (itemDeltaCadX / scaleDiv) * 2.8;
                                    cItem.OffsetY -= (itemDeltaCadY / scaleDiv) * 2.8;
                                }
                            }
                        }
                    }
                }
            }

            return foundAny;
        }
    }
}
