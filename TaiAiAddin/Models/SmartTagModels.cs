using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace TaiAiAddin.Models
{
    public enum SmartTagDiscipline
    {
        Tmc = 0,
        Conduit = 1,
        Duct = 2,
        Plumbing = 3,
        Equipment = 4
    }

    public enum SmartTagStyle
    {
        MLeader = 0,
        MText = 1
    }

    public enum SmartTagArrowStyle
    {
        Dot = 0,
        Arrow = 1
    }

    public class DisciplineTagRule
    {
        public SmartTagDiscipline Discipline { get; set; }
        public string DisplayName { get; set; }
        public bool Enabled { get; set; }
        public string Line1Template { get; set; }
        public string Line2Template { get; set; }
        public string LayerName { get; set; }
        public int ColorIndex { get; set; }
        public string Prefix { get; set; }
        public int StartNumber { get; set; }

        public DisciplineTagRule Clone()
        {
            return new DisciplineTagRule
            {
                Discipline = this.Discipline,
                DisplayName = this.DisplayName ?? "",
                Enabled = this.Enabled,
                Line1Template = this.Line1Template ?? "",
                Line2Template = this.Line2Template ?? "",
                LayerName = string.IsNullOrWhiteSpace(this.LayerName) ? "MEP_TAG" : this.LayerName,
                ColorIndex = this.ColorIndex > 0 && this.ColorIndex <= 255 ? this.ColorIndex : 4,
                Prefix = this.Prefix ?? "",
                StartNumber = this.StartNumber > 0 ? this.StartNumber : 1
            };
        }
    }

    public class SmartTagConfig
    {
        public int ScaleRatio { get; set; }
        public SmartTagStyle Style { get; set; }
        public SmartTagArrowStyle ArrowStyle { get; set; }
        public bool AntiOverlap { get; set; }
        public bool TcvnStandard { get; set; }
        public bool IncludeFittingsInBatch { get; set; }
        public bool AnchorAtEdge { get; set; }
        public List<DisciplineTagRule> Rules { get; set; }

        public SmartTagConfig()
        {
            ScaleRatio = 100;
            Style = SmartTagStyle.MLeader;
            ArrowStyle = SmartTagArrowStyle.Dot;
            AntiOverlap = true;
            TcvnStandard = true;
            IncludeFittingsInBatch = true;
            AnchorAtEdge = false;
            Rules = new List<DisciplineTagRule>();
        }

        public static SmartTagConfig CreateTcvnDefault()
        {
            SmartTagConfig cfg = new SmartTagConfig
            {
                ScaleRatio = 100,
                Style = SmartTagStyle.MLeader,
                ArrowStyle = SmartTagArrowStyle.Dot,
                AntiOverlap = true,
                TcvnStandard = true
            };
            cfg.Rules.Add(new DisciplineTagRule
            {
                Discipline = SmartTagDiscipline.Tmc,
                DisplayName = "1. Thang Máng Cáp (TMC)",
                Enabled = true,
                Line1Template = "{Type} {W}Wx{H}Hx{T}T - {Mat}",
                Line2Template = "BOP+{BOP}mm",
                LayerName = "MEP_TAG",
                ColorIndex = 4,
                Prefix = "KC-",
                StartNumber = 1
            });
            cfg.Rules.Add(new DisciplineTagRule
            {
                Discipline = SmartTagDiscipline.Conduit,
                DisplayName = "2. Ống Luồn Dây Điện",
                Enabled = true,
                Line1Template = "Ống {Mat} Ø{D}",
                Line2Template = "BOP+{BOP}mm",
                LayerName = "MEP_TAG",
                ColorIndex = 3,
                Prefix = "OD-",
                StartNumber = 1
            });
            cfg.Rules.Add(new DisciplineTagRule
            {
                Discipline = SmartTagDiscipline.Duct,
                DisplayName = "3. Ống Gió SMACNA",
                Enabled = true,
                Line1Template = "{Sys} {W}Wx{H}H",
                Line2Template = "BOP+{BOP}mm",
                LayerName = "MEP_TAG",
                ColorIndex = 4,
                Prefix = "SAD-",
                StartNumber = 1
            });
            cfg.Rules.Add(new DisciplineTagRule
            {
                Discipline = SmartTagDiscipline.Plumbing,
                DisplayName = "4. Cấp Thoát Nước (CTN)",
                Enabled = true,
                Line1Template = "{Sys} {Mat} D{D} (i={Slope}%)",
                Line2Template = "BOP+{BOP}mm",
                LayerName = "MEP_TAG",
                ColorIndex = 5,
                Prefix = "WP-",
                StartNumber = 1
            });
            cfg.Rules.Add(new DisciplineTagRule
            {
                Discipline = SmartTagDiscipline.Equipment,
                DisplayName = "5. Thiết Bị & Tủ Điện",
                Enabled = true,
                Line1Template = "{Prefix}{Num}",
                Line2Template = "EL+{EL}mm",
                LayerName = "MEP_TAG",
                ColorIndex = 2,
                Prefix = "FCU-",
                StartNumber = 1
            });
            return cfg;
        }

        public DisciplineTagRule GetRule(SmartTagDiscipline d)
        {
            if (Rules != null)
            {
                for (int i = 0; i < Rules.Count; i++)
                    if (Rules[i].Discipline == d) return Rules[i];
            }
            SmartTagConfig def = CreateTcvnDefault();
            for (int i = 0; i < def.Rules.Count; i++)
                if (def.Rules[i].Discipline == d) return def.Rules[i];
            return def.Rules[0];
        }

        public SmartTagConfig Clone()
        {
            SmartTagConfig c = new SmartTagConfig
            {
                ScaleRatio = this.ScaleRatio > 0 ? this.ScaleRatio : 100,
                Style = this.Style,
                ArrowStyle = this.ArrowStyle,
                AntiOverlap = this.AntiOverlap,
                TcvnStandard = this.TcvnStandard,
                IncludeFittingsInBatch = this.IncludeFittingsInBatch,
                AnchorAtEdge = this.AnchorAtEdge,
                Rules = new List<DisciplineTagRule>()
            };
            if (this.Rules != null)
            {
                for (int i = 0; i < this.Rules.Count; i++)
                    c.Rules.Add(this.Rules[i].Clone());
            }
            if (c.Rules.Count < 5)
            {
                SmartTagConfig def = CreateTcvnDefault();
                for (int i = 0; i < def.Rules.Count; i++)
                {
                    bool exists = false;
                    for (int j = 0; j < c.Rules.Count; j++)
                        if (c.Rules[j].Discipline == def.Rules[i].Discipline) { exists = true; break; }
                    if (!exists) c.Rules.Add(def.Rules[i]);
                }
            }
            return c;
        }

        public static string GetConfigFilePath()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NTT_Tools");
            return Path.Combine(dir, "smart_tag_config.json");
        }

        public static SmartTagConfig LoadFromDisk()
        {
            try
            {
                string path = GetConfigFilePath();
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    SmartTagConfig loaded = ser.Deserialize<SmartTagConfig>(json);
                    if (loaded != null && loaded.Rules != null && loaded.Rules.Count > 0)
                        return loaded.Clone();
                }
            }
            catch { }
            return CreateTcvnDefault();
        }

        public void SaveToDisk()
        {
            try
            {
                string path = GetConfigFilePath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = ser.Serialize(this);
                File.WriteAllText(path, json, new UTF8Encoding(true));
            }
            catch { }
        }
    }
}
