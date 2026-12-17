using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using Gdi = System.Drawing;
using Gdi2D = System.Drawing.Drawing2D;
using GdiImg = System.Drawing.Imaging;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Dịch vụ quét Thư Viện Block MEP đa phân hệ (Điện / Ống Điện / Thang Máng / ĐHKK / CTN / PCCC + Bản vẽ hiện tại),
    /// lọc tiếng Việt không dấu tức thì, đọc Thumbnail DWG siêu tốc, lưu lịch sử gần đây và chèn Block thông minh vào AutoCAD.
    /// </summary>
    public static class QuickBlockLibraryService
    {
        private const string PendingBlockSlot = "NTT_QUICK_BLOCK_PENDING_V1";
        private static readonly object _cacheLock = new object();
        private static List<QuickBlockItem> _cachedLibraryItems = null;
        private static readonly ConcurrentDictionary<string, BitmapImage> _thumbCache =
            new ConcurrentDictionary<string, BitmapImage>(StringComparer.OrdinalIgnoreCase);

        private static readonly byte[] DwgThumbSentinel = new byte[]
        {
            0x1F, 0x25, 0x6D, 0x07, 0xD4, 0x36, 0x28, 0x28,
            0x9D, 0x57, 0xCA, 0x3F, 0x9D, 0x44, 0x10, 0x2B
        };

        #region Tra cứu thư mục Thư Viện & Chuẩn hóa tìm kiếm

        public static string GetLibraryRootPath()
        {
            string devPath = @"D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\Thư Viện";
            if (Directory.Exists(devPath)) return devPath;

            try
            {
                string asmLoc = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(asmLoc))
                {
                    string dir = Path.GetDirectoryName(asmLoc);
                    string p1 = Path.Combine(dir, "Thư Viện");
                    if (Directory.Exists(p1)) return p1;
                    DirectoryInfo parent = Directory.GetParent(dir);
                    if (parent != null)
                    {
                        string p2 = Path.Combine(parent.FullName, "Thư Viện");
                        if (Directory.Exists(p2)) return p2;
                    }
                }
            }
            catch { }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string bundleLib = Path.Combine(appData, @"Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Thư Viện");
            if (Directory.Exists(bundleLib)) return bundleLib;

            return devPath;
        }

        public static string NormalizeSearchText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            string normalized = text.Normalize(NormalizationForm.FormD);
            StringBuilder sb = new StringBuilder(normalized.Length);
            for (int i = 0; i < normalized.Length; i++)
            {
                char ch = normalized[i];
                if (ch == 'đ' || ch == 'Đ')
                {
                    sb.Append('d');
                    continue;
                }
                UnicodeCategory uc = CharUnicodeInfo.GetUnicodeCategory(ch);
                if (uc != UnicodeCategory.NonSpacingMark)
                {
                    char low = char.ToLowerInvariant(ch);
                    if (char.IsLetterOrDigit(low))
                        sb.Append(low);
                    else
                        sb.Append(' ');
                }
            }
            return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        }

        public static string MapPalettePanelToCategoryKey(string activePanelName)
        {
            if (string.IsNullOrEmpty(activePanelName)) return "ELEC";
            if (string.Equals(activePanelName, "pnlModuleElectrical", StringComparison.OrdinalIgnoreCase)) return "ELEC";
            if (string.Equals(activePanelName, "pnlMepHvac", StringComparison.OrdinalIgnoreCase)) return "HVAC";
            if (string.Equals(activePanelName, "pnlMepPlumbing", StringComparison.OrdinalIgnoreCase)) return "CTN";
            if (string.Equals(activePanelName, "pnlMepFire", StringComparison.OrdinalIgnoreCase)) return "PCCC";
            return "ALL";
        }

        #endregion

        #region Quét danh mục Block (Thư Viện DWG + JSON mô tả + Bản vẽ hiện tại)

        private static Dictionary<string, string> LoadFriendlyNamesFromJson(string libRoot)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(libRoot) || !Directory.Exists(libRoot)) return map;
            try
            {
                string[] jsonFiles = Directory.GetFiles(libRoot, "NTT_Library_*.json", SearchOption.AllDirectories);
                Regex rxPair = new Regex("\"AutoCADBlockName\"\\s*:\\s*\"([^\"]+)\"[\\s\\S]{0,1800}?\"Name\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
                for (int fi = 0; fi < jsonFiles.Length; fi++)
                {
                    string fName = Path.GetFileName(jsonFiles[fi]);
                    if (fName.IndexOf("Classified", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    string content = File.ReadAllText(jsonFiles[fi], Encoding.UTF8);
                    MatchCollection matches = rxPair.Matches(content);
                    for (int mi = 0; mi < matches.Count; mi++)
                    {
                        string bName = matches[mi].Groups[1].Value.Trim();
                        string viName = matches[mi].Groups[2].Value.Trim();
                        if (!string.IsNullOrEmpty(bName) && !string.IsNullOrEmpty(viName) && !map.ContainsKey(bName))
                        {
                            map[bName] = viName;
                        }
                    }
                }
            }
            catch { }
            return map;
        }

        private static string BuildFriendlyDisplayName(string rawName, Dictionary<string, string> jsonMap)
        {
            if (string.IsNullOrEmpty(rawName)) return "";
            string mapped;
            if (jsonMap != null && jsonMap.TryGetValue(rawName, out mapped) && !string.IsNullOrEmpty(mapped))
                return mapped;

            string u = rawName.ToUpperInvariant();
            Match m;
            if ((m = Regex.Match(u, @"^NTT_BOXVUONG_(\d+)X(\d+)$")).Success)
                return string.Format("Hộp vuông / Pullbox {0}x{1}mm", m.Groups[1].Value, m.Groups[2].Value);
            if ((m = Regex.Match(u, @"^NTT_BOXCHIANGA_([1234L]+)_D(\d+)$")).Success)
                return string.Format("Hộp chia ngả V240 ({0} ngả) Ø{1}", m.Groups[1].Value, m.Groups[2].Value);
            if (u == "NTT_NAPBOX_V240LS")
                return "Nắp hộp chia ngả V240LS";
            if ((m = Regex.Match(u, @"^NTT_CO90_ONG_D(\d+)$")).Success)
                return "Co cong 90° ống cứng uPVC Ø" + m.Groups[1].Value;
            if ((m = Regex.Match(u, @"^NTT_CO45_ONG_D(\d+)$")).Success)
                return "Co lơi 45° ống cứng uPVC Ø" + m.Groups[1].Value;
            if ((m = Regex.Match(u, @"^NTT_TE_ONG_D(\d+)$")).Success)
                return "Tê kiểm tra ống cứng E246 Ø" + m.Groups[1].Value;
            if ((m = Regex.Match(u, @"^NTT_DAUNOIREN_D(\d+)$")).Success)
                return "Đầu nối ren vào hộp/TMC E258 Ø" + m.Groups[1].Value;
            if ((m = Regex.Match(u, @"^NTT_DAUNOIRUOTGA_D(\d+)$")).Success)
                return "Đầu nối ống ruột gà vào hộp/TMC Ø" + m.Groups[1].Value;
            if ((m = Regex.Match(u, @"^NTT_KEPONG_C_D(\d+)$")).Success)
                return "Kẹp giữ ống chữ C đế vít V280 Ø" + m.Groups[1].Value;
            if ((m = Regex.Match(u, @"^NTT_KEPONG_OMEGA_D(\d+)$")).Success)
                return "Kẹp giữ ống Omega 2 tai Ø" + m.Groups[1].Value;
            if ((m = Regex.Match(u, @"^NTT_MANGSONG_D(\d+)$")).Success)
                return "Măng sông nối trơn E242 Ø" + m.Groups[1].Value;
            if ((m = Regex.Match(u, @"^NTT_NOIGIAM_D(\d+)X(\d+)$")).Success)
                return string.Format("Cút thu nối giảm ống cứng Ø{0}/Ø{1}", m.Groups[1].Value, m.Groups[2].Value);
            if ((m = Regex.Match(u, @"^NTT_NOICUNGRUOTGA_D(\d+)$")).Success)
                return "Khớp nối ống cứng ↔ ruột gà Ø" + m.Groups[1].Value;
            if ((m = Regex.Match(u, @"^NTT_ONGCUNG_D(\d+)$")).Success)
                return "Ống điện cứng uPVC thẳng Ø" + m.Groups[1].Value;
            if ((m = Regex.Match(u, @"^NTT_RUOTGA_THANG_D(\d+)$")).Success)
                return "Ống ruột gà thẳng Ø" + m.Groups[1].Value;
            if ((m = Regex.Match(u, @"^NTT_RUOTGA_CONG90_D(\d+)$")).Success)
                return "Ống ruột gà cong 90° Ø" + m.Groups[1].Value;
            if ((m = Regex.Match(u, @"^NTT_RUOTGA_CONGS_D(\d+)$")).Success)
                return "Ống ruột gà cong chữ S Ø" + m.Groups[1].Value;

            return rawName.Replace("_", " ").Trim();
        }

        public static List<QuickBlockItem> GetLibraryBlocks(bool forceRefresh = false)
        {
            lock (_cacheLock)
            {
                if (!forceRefresh && _cachedLibraryItems != null)
                    return _cachedLibraryItems;

                List<QuickBlockItem> items = new List<QuickBlockItem>();
                string libRoot = GetLibraryRootPath();
                if (!Directory.Exists(libRoot))
                {
                    _cachedLibraryItems = items;
                    return items;
                }

                Dictionary<string, string> jsonMap = LoadFriendlyNamesFromJson(libRoot);
                string[] dwgFiles = Directory.GetFiles(libRoot, "*.dwg", SearchOption.AllDirectories);

                for (int i = 0; i < dwgFiles.Length; i++)
                {
                    string filePath = dwgFiles[i];
                    string rel = filePath.Substring(libRoot.Length).TrimStart('\\', '/');
                    string[] parts = rel.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 0) continue;

                    string topFolder = parts[0];
                    string topNorm = NormalizeSearchText(topFolder);
                    string cat = "ELEC";
                    string defLayer = "0";

                    if (topNorm.Contains("dien"))
                    {
                        cat = "ELEC";
                        defLayer = "MEP_ELEC_EQUIP";
                    }
                    else if (topNorm.Contains("dhkk") || topNorm.Contains("hvac"))
                    {
                        cat = "HVAC";
                        defLayer = "MEP_HVAC_EQUIP";
                    }
                    else if (topNorm.Contains("ctn") || topNorm.Contains("nuoc"))
                    {
                        cat = "CTN";
                        defLayer = "MEP_PLUMBING_EQUIP";
                    }
                    else if (topNorm.Contains("pccc") || topNorm.Contains("chua chay"))
                    {
                        cat = "PCCC";
                        defLayer = "MEP_PCCC_EQUIP";
                    }

                    string subCat = (parts.Length >= 3) ? parts[1] : topFolder;
                    string subNorm = NormalizeSearchText(subCat);
                    if (cat == "ELEC" && subNorm.Contains("ong thep"))
                    {
                        subCat = "Ống thép";
                        defLayer = ConduitService.LayerSteelFit;
                    }
                    else if (cat == "ELEC" && subNorm.Contains("ong dien"))
                    {
                        subCat = "Ống điện";
                        defLayer = ConduitService.LayerConduitFit;
                    }
                    else if (cat == "ELEC" && subNorm.Contains("thang mang"))
                    {
                        subCat = "Thang máng";
                        defLayer = "MEP_ELEC_TMC";
                    }
                    else if (cat == "ELEC" && subNorm.Contains("box"))
                    {
                        subCat = "Box & Tủ điện";
                        defLayer = "MEP_ELEC_PANEL";
                    }
                    else if (cat == "HVAC" && subNorm.Contains("ong gio 3d"))
                    {
                        subCat = "Ống gió 3D";
                        defLayer = "M-HVAC-SA";
                    }
                    else if (cat == "CTN")
                    {
                        if (subNorm.Contains("upvc"))
                        {
                            subCat = "Ống & PK uPVC Tiền Phong";
                            defLayer = PlumbingService.LayerDrainage;
                        }
                        else if (subNorm.Contains("ppr"))
                        {
                            subCat = "Ống & PK PPR Tiền Phong";
                            defLayer = PlumbingService.LayerWaterSupply;
                        }
                        else if (subNorm.Contains("van") || subNorm.Contains("noimem"))
                        {
                            subCat = "Van, Nối mềm & PK Trạm";
                            defLayer = PlumbingService.LayerWaterSupply;
                        }
                        else
                        {
                            subCat = "Thiết bị vệ sinh & Trạm";
                            defLayer = PlumbingService.LayerPlumbingEquipment;
                        }
                    }

                    string blkName = Path.GetFileNameWithoutExtension(filePath);
                    string dispName = BuildFriendlyDisplayName(blkName, jsonMap);
                    if (subCat == "Ống điện")
                    {
                        string u = blkName.ToUpperInvariant();
                        if (u.Contains("RUOTGA")) defLayer = ConduitService.LayerConduitFlex;
                        else if (u.Contains("ONGCUNG")) defLayer = ConduitService.LayerConduitRigid;
                        else defLayer = ConduitService.LayerConduitFit;
                    }
                    else if (subCat == "Ống thép")
                    {
                        string u = blkName.ToUpperInvariant();
                        if (u.Contains("_FMC_")) defLayer = ConduitService.LayerSteelFmc;
                        else if (u.Contains("ONGTHANG") || u.Contains("_CO90_") || u.Contains("_CO45_")) defLayer = ConduitService.LayerSteelRigid;
                        else defLayer = ConduitService.LayerSteelFit;
                    }

                    string searchRaw = blkName + " " + dispName + " " + subCat + " " + cat;
                    items.Add(new QuickBlockItem
                    {
                        BlockName = blkName,
                        DisplayName = dispName,
                        Category = cat,
                        SubCategory = subCat,
                        FilePath = filePath,
                        IsFromDrawing = false,
                        DefaultLayer = defLayer,
                        SearchText = NormalizeSearchText(searchRaw)
                    });
                }

                // Tự động đồng bộ đủ 464 Block Hybrid 2D+3D HVAC (NTT-3D-...) vào Thư viện tìm nhanh
                try
                {
                    HashSet<string> existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < items.Count; i++) existingNames.Add(items[i].BlockName);

                    string root3D = Duct3DBlockLibraryService.Get3DLibraryRoot();
                    List<Duct3DBlockSpec> hvac3D = Duct3DBlockLibraryService.GetCatalog();
                    for (int i = 0; i < hvac3D.Count; i++)
                    {
                        Duct3DBlockSpec sp = hvac3D[i];
                        string fullPath = sp.GetFullDwgPath(root3D);
                        if (existingNames.Contains(sp.BlockName))
                        {
                            // Cập nhật tên hiển thị tiếng Việt đẹp cho file DWG đã quét
                            for (int j = 0; j < items.Count; j++)
                            {
                                if (string.Equals(items[j].BlockName, sp.BlockName, StringComparison.OrdinalIgnoreCase))
                                {
                                    items[j].DisplayName = sp.Description;
                                    items[j].SubCategory = "Ống gió 3D";
                                    items[j].SearchText = NormalizeSearchText(sp.BlockName + " " + sp.Description + " " + sp.Category + " ong gio 3d hvac quat van mieng gio");
                                    break;
                                }
                            }
                        }
                        else
                        {
                            items.Add(new QuickBlockItem
                            {
                                BlockName = sp.BlockName,
                                DisplayName = sp.Description,
                                Category = "HVAC",
                                SubCategory = "Ống gió 3D",
                                FilePath = fullPath,
                                IsFromDrawing = false,
                                DefaultLayer = "M-HVAC-SA",
                                SearchText = NormalizeSearchText(sp.BlockName + " " + sp.Description + " " + sp.Category + " ong gio 3d hvac quat van mieng gio")
                            });
                            existingNames.Add(sp.BlockName);
                        }
                    }
                }
                catch { }

                // Tự động đồng bộ đủ 473 Block CTN Hybrid 2D+3D BIM Fabrication LOD 400 (uPVC Tiền Phong, PPR, Van bi, Van 1 chiều, Nối mềm)
                try
                {
                    HashSet<string> existingCtn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < items.Count; i++) existingCtn.Add(items[i].BlockName);

                    string rootCtn = PlumbingService.GetPrimaryLibraryPath();
                    List<PlumbingLod400BlockSpec> ctnLod400 = PlumbingService.GetLod400Catalog();
                    for (int i = 0; i < ctnLod400.Count; i++)
                    {
                        PlumbingLod400BlockSpec sp = ctnLod400[i];
                        string fullPath = sp.GetFullDwgPath(rootCtn);
                        string searchFull = NormalizeSearchText(sp.BlockName + " " + sp.Description + " " + sp.SubCategory + " " + sp.Keywords + " ctn cap thoat nuoc lod400");

                        if (existingCtn.Contains(sp.BlockName))
                        {
                            for (int j = 0; j < items.Count; j++)
                            {
                                if (string.Equals(items[j].BlockName, sp.BlockName, StringComparison.OrdinalIgnoreCase))
                                {
                                    items[j].DisplayName = sp.Description;
                                    items[j].Category = "CTN";
                                    items[j].SubCategory = sp.SubCategory;
                                    items[j].DefaultLayer = sp.DefaultLayer;
                                    items[j].SearchText = searchFull;
                                    break;
                                }
                            }
                        }
                        else
                        {
                            items.Add(new QuickBlockItem
                            {
                                BlockName = sp.BlockName,
                                DisplayName = sp.Description,
                                Category = "CTN",
                                SubCategory = sp.SubCategory,
                                FilePath = fullPath,
                                IsFromDrawing = false,
                                DefaultLayer = sp.DefaultLayer,
                                SearchText = searchFull
                            });
                            existingCtn.Add(sp.BlockName);
                        }
                    }
                }
                catch { }

                items.Sort(delegate(QuickBlockItem a, QuickBlockItem b)
                {
                    int c1 = string.Compare(a.SubCategory, b.SubCategory, StringComparison.OrdinalIgnoreCase);
                    if (c1 != 0) return c1;
                    return string.Compare(a.BlockName, b.BlockName, StringComparison.OrdinalIgnoreCase);
                });

                _cachedLibraryItems = items;
                return _cachedLibraryItems;
            }
        }

        public static List<QuickBlockItem> GetCurrentDrawingBlocks(Document doc)
        {
            List<QuickBlockItem> list = new List<QuickBlockItem>();
            if (doc == null || doc.Database == null) return list;
            try
            {
                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                    foreach (ObjectId btrId in bt)
                    {
                        if (!btrId.IsValid || btrId.IsErased) continue;
                        BlockTableRecord btr = tr.GetObject(btrId, OpenMode.ForRead) as BlockTableRecord;
                        if (btr == null || btr.IsLayout || btr.IsAnonymous || btr.IsFromExternalReference) continue;
                        string bn = btr.Name;
                        if (string.IsNullOrEmpty(bn) || bn.StartsWith("*") || bn.StartsWith("_") || bn.StartsWith("$")) continue;
                        if (bn.StartsWith("A$C", StringComparison.OrdinalIgnoreCase) ||
                            bn.StartsWith("AVE_", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (bn.StartsWith("NTT_OngCungLien_", StringComparison.OrdinalIgnoreCase) ||
                            bn.StartsWith("NTT_RuotGaLien_", StringComparison.OrdinalIgnoreCase) ||
                            bn.StartsWith("NTT_OngLenXuong_", StringComparison.OrdinalIgnoreCase) ||
                            bn.StartsWith("NTT_DaZ_", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string disp = BuildFriendlyDisplayName(bn, null);
                        list.Add(new QuickBlockItem
                        {
                            BlockName = bn,
                            DisplayName = disp,
                            Category = "DRAWING",
                            SubCategory = "Trong bản vẽ",
                            FilePath = "",
                            IsFromDrawing = true,
                            DefaultLayer = "",
                            SearchText = NormalizeSearchText(bn + " " + disp + " ban ve drawing")
                        });
                    }
                    tr.Commit();
                }
                list.Sort(delegate(QuickBlockItem a, QuickBlockItem b)
                {
                    return string.Compare(a.BlockName, b.BlockName, StringComparison.OrdinalIgnoreCase);
                });
            }
            catch { }
            return list;
        }

        public static List<QuickBlockItem> FilterBlocks(
            List<QuickBlockItem> source,
            string categoryFilter,
            string subCategoryFilter,
            string query)
        {
            if (source == null) return new List<QuickBlockItem>();
            string qNorm = NormalizeSearchText(query);
            string[] tokens = string.IsNullOrEmpty(qNorm)
                ? new string[0]
                : qNorm.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            List<QuickBlockItem> res = new List<QuickBlockItem>();
            for (int i = 0; i < source.Count; i++)
            {
                QuickBlockItem it = source[i];
                if (!string.IsNullOrEmpty(categoryFilter) && categoryFilter != "ALL")
                {
                    if (!string.Equals(it.Category, categoryFilter, StringComparison.OrdinalIgnoreCase))
                        continue;
                }
                if (!string.IsNullOrEmpty(subCategoryFilter) && subCategoryFilter != "ALL")
                {
                    if (!string.Equals(it.SubCategory, subCategoryFilter, StringComparison.OrdinalIgnoreCase))
                        continue;
                }

                bool match = true;
                for (int t = 0; t < tokens.Length; t++)
                {
                    if (it.SearchText == null || it.SearchText.IndexOf(tokens[t], StringComparison.Ordinal) < 0)
                    {
                        match = false;
                        break;
                    }
                }
                if (match) res.Add(it);
            }
            return res;
        }

        #endregion

        #region Đọc Thumbnail DWG siêu nhanh (Header Binary Parser + Cache)

        public static void ClearThumbnailCache()
        {
            _thumbCache.Clear();
        }

        public static bool HasEmbeddedDwgThumbnail(string dwgFilePath)
        {
            if (string.IsNullOrEmpty(dwgFilePath) || !File.Exists(dwgFilePath)) return false;
            string sidecarPng = Path.ChangeExtension(dwgFilePath, ".png");
            if (!string.IsNullOrEmpty(sidecarPng) && File.Exists(sidecarPng)) return true;
            byte[] bytes = ExtractDwgThumbnailBytes(dwgFilePath);
            return bytes != null && bytes.Length > 32;
        }

        public static BitmapImage GetDwgThumbnail(string dwgFilePath)
        {
            if (string.IsNullOrEmpty(dwgFilePath) || !File.Exists(dwgFilePath)) return null;
            BitmapImage cached;
            if (_thumbCache.TryGetValue(dwgFilePath, out cached))
                return cached;

            BitmapImage img = null;
            try
            {
                // Ưu tiên ảnh PNG xem trước 2D+3D nằm cạnh file .dwg (VD: bộ 28 Block Solar LOD 450)
                string sidecarPng = Path.ChangeExtension(dwgFilePath, ".png");
                if (!string.IsNullOrEmpty(sidecarPng) && File.Exists(sidecarPng))
                {
                    byte[] pngBytes = File.ReadAllBytes(sidecarPng);
                    if (pngBytes != null && pngBytes.Length > 32)
                    {
                        using (MemoryStream ms = new MemoryStream(pngBytes))
                        {
                            BitmapImage bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.DecodePixelWidth = 360;
                            bmp.StreamSource = ms;
                            bmp.EndInit();
                            bmp.Freeze();
                            img = bmp;
                        }
                    }
                }

                if (img == null)
                {
                    byte[] imgBytes = ExtractDwgThumbnailBytes(dwgFilePath);
                    if (imgBytes != null && imgBytes.Length > 32)
                    {
                        using (MemoryStream ms = new MemoryStream(imgBytes))
                        {
                            BitmapImage bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.DecodePixelWidth = 220;
                            bmp.StreamSource = ms;
                            bmp.EndInit();
                            bmp.Freeze();
                            img = bmp;
                        }
                    }
                }
            }
            catch { img = null; }

            if (img != null)
                _thumbCache[dwgFilePath] = img;
            return img;
        }

        /// <summary>
        /// Dự phòng dựng ảnh 2D trực tiếp từ hình học ModelSpace của file DWG bằng Side Database (gọi trên Main Thread STA)
        /// khi file DWG không có ảnh bitmap nhúng (xóa sổ hoàn toàn thông báo "File DWG không có ảnh nhúng").
        /// </summary>
        public static BitmapImage RenderDwg2DGeometryThumbnailOnMainThread(string dwgFilePath)
        {
            if (string.IsNullOrEmpty(dwgFilePath)) return null;
            if (!File.Exists(dwgFilePath))
            {
                try
                {
                    string bnTry = Path.GetFileNameWithoutExtension(dwgFilePath);
                    PlumbingLod400BlockSpec ctnSp = PlumbingService.FindLod400SpecByName(bnTry);
                    if (ctnSp != null)
                    {
                        dwgFilePath = PlumbingService.EnsureSingleLod400SpecDwg(ctnSp);
                    }
                }
                catch { }
            }
            if (!File.Exists(dwgFilePath)) return null;
            BitmapImage cached;
            if (_thumbCache.TryGetValue(dwgFilePath, out cached) && cached != null)
                return cached;

            try
            {
                List<double[]> segs = new List<double[]>(); // x1, y1, x2, y2, aci
                List<double[]> circles = new List<double[]>(); // cx, cy, r, aci
                List<double[]> tris = new List<double[]>(); // x1,y1,x2,y2,x3,y3,aci
                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;

                using (Database sideDb = new Database(false, true))
                {
                    sideDb.ReadDwgFile(dwgFilePath, FileOpenMode.OpenForReadAndAllShare, true, "");
                    using (Transaction tr = sideDb.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(sideDb.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                        int count = 0;
                        foreach (ObjectId id in ms)
                        {
                            if (++count > 800) break;
                            Entity ent = tr.GetObject(id, OpenMode.ForRead, false) as Entity;
                            if (ent == null || ent.IsErased) continue;
                            if (string.Equals(ent.Layer, "NTT_3D_LOD300", StringComparison.OrdinalIgnoreCase)) continue;
                            if (ent is Solid3d) continue;
                            short aci = (short)ent.ColorIndex;
                            if (aci <= 0 || aci >= 256) aci = 4;

                            Line ln = ent as Line;
                            if (ln != null)
                            {
                                segs.Add(new double[] { ln.StartPoint.X, ln.StartPoint.Y, ln.EndPoint.X, ln.EndPoint.Y, aci });
                                UpdateMinMax(ln.StartPoint.X, ln.StartPoint.Y, ref minX, ref minY, ref maxX, ref maxY);
                                UpdateMinMax(ln.EndPoint.X, ln.EndPoint.Y, ref minX, ref minY, ref maxX, ref maxY);
                                continue;
                            }

                            Polyline pl = ent as Polyline;
                            if (pl != null && pl.NumberOfVertices >= 2)
                            {
                                int nv = pl.NumberOfVertices;
                                int segCount = pl.Closed ? nv : (nv - 1);
                                for (int i = 0; i < segCount; i++)
                                {
                                    Autodesk.AutoCAD.Geometry.Point2d p1 = pl.GetPoint2dAt(i);
                                    Autodesk.AutoCAD.Geometry.Point2d p2 = pl.GetPoint2dAt((i + 1) % nv);
                                    segs.Add(new double[] { p1.X, p1.Y, p2.X, p2.Y, aci });
                                    UpdateMinMax(p1.X, p1.Y, ref minX, ref minY, ref maxX, ref maxY);
                                    UpdateMinMax(p2.X, p2.Y, ref minX, ref minY, ref maxX, ref maxY);
                                }
                                continue;
                            }

                            Circle cir = ent as Circle;
                            if (cir != null && cir.Radius > 1e-3)
                            {
                                circles.Add(new double[] { cir.Center.X, cir.Center.Y, cir.Radius, aci });
                                UpdateMinMax(cir.Center.X - cir.Radius, cir.Center.Y - cir.Radius, ref minX, ref minY, ref maxX, ref maxY);
                                UpdateMinMax(cir.Center.X + cir.Radius, cir.Center.Y + cir.Radius, ref minX, ref minY, ref maxX, ref maxY);
                                continue;
                            }

                            Arc arc = ent as Arc;
                            if (arc != null && arc.Radius > 1e-3)
                            {
                                double a0 = arc.StartAngle;
                                double a1 = arc.EndAngle;
                                if (a1 < a0) a1 += 2.0 * Math.PI;
                                int nChord = 20;
                                double da = (a1 - a0) / nChord;
                                for (int k = 0; k < nChord; k++)
                                {
                                    double t0 = a0 + k * da;
                                    double t1 = a0 + (k + 1) * da;
                                    double x0 = arc.Center.X + arc.Radius * Math.Cos(t0);
                                    double y0 = arc.Center.Y + arc.Radius * Math.Sin(t0);
                                    double x1 = arc.Center.X + arc.Radius * Math.Cos(t1);
                                    double y1 = arc.Center.Y + arc.Radius * Math.Sin(t1);
                                    segs.Add(new double[] { x0, y0, x1, y1, aci });
                                    UpdateMinMax(x0, y0, ref minX, ref minY, ref maxX, ref maxY);
                                    UpdateMinMax(x1, y1, ref minX, ref minY, ref maxX, ref maxY);
                                }
                                continue;
                            }

                            Solid sol = ent as Solid;
                            if (sol != null)
                            {
                                Autodesk.AutoCAD.Geometry.Point3d p0 = sol.GetPointAt(0);
                                Autodesk.AutoCAD.Geometry.Point3d p1 = sol.GetPointAt(1);
                                Autodesk.AutoCAD.Geometry.Point3d p2 = sol.GetPointAt(2);
                                tris.Add(new double[] { p0.X, p0.Y, p1.X, p1.Y, p2.X, p2.Y, aci });
                                UpdateMinMax(p0.X, p0.Y, ref minX, ref minY, ref maxX, ref maxY);
                                UpdateMinMax(p1.X, p1.Y, ref minX, ref minY, ref maxX, ref maxY);
                                UpdateMinMax(p2.X, p2.Y, ref minX, ref minY, ref maxX, ref maxY);
                                continue;
                            }
                        }
                        tr.Commit();
                    }
                }

                if (minX >= maxX || minY >= maxY) return null;

                int imgW = 320, imgH = 220;
                double pad = 22.0;
                double spanX = Math.Max(1.0, maxX - minX);
                double spanY = Math.Max(1.0, maxY - minY);
                double sc = Math.Min((imgW - 2.0 * pad) / spanX, (imgH - 2.0 * pad) / spanY);
                double offX = (imgW - spanX * sc) * 0.5 - minX * sc;
                double offY = (imgH - spanY * sc) * 0.5 + maxY * sc;

                System.Windows.Media.DrawingVisual dv = new System.Windows.Media.DrawingVisual();
                using (System.Windows.Media.DrawingContext dc = dv.RenderOpen())
                {
                    dc.DrawRectangle(
                        new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(13, 17, 26)),
                        null, new System.Windows.Rect(0, 0, imgW, imgH));

                    for (int i = 0; i < tris.Count; i++)
                    {
                        double[] t = tris[i];
                        System.Windows.Media.Color c = AciToWpfColor((short)t[6]);
                        c.A = 95;
                        System.Windows.Media.StreamGeometry sg = new System.Windows.Media.StreamGeometry();
                        using (System.Windows.Media.StreamGeometryContext sgc = sg.Open())
                        {
                            sgc.BeginFigure(new System.Windows.Point(t[0] * sc + offX, offY - t[1] * sc), true, true);
                            sgc.LineTo(new System.Windows.Point(t[2] * sc + offX, offY - t[3] * sc), true, false);
                            sgc.LineTo(new System.Windows.Point(t[4] * sc + offX, offY - t[5] * sc), true, false);
                        }
                        sg.Freeze();
                        dc.DrawGeometry(new System.Windows.Media.SolidColorBrush(c), null, sg);
                    }

                    for (int i = 0; i < segs.Count; i++)
                    {
                        double[] s = segs[i];
                        System.Windows.Media.Pen pen = new System.Windows.Media.Pen(
                            new System.Windows.Media.SolidColorBrush(AciToWpfColor((short)s[4])), 1.4);
                        dc.DrawLine(pen,
                            new System.Windows.Point(s[0] * sc + offX, offY - s[1] * sc),
                            new System.Windows.Point(s[2] * sc + offX, offY - s[3] * sc));
                    }

                    for (int i = 0; i < circles.Count; i++)
                    {
                        double[] c = circles[i];
                        System.Windows.Media.Pen pen = new System.Windows.Media.Pen(
                            new System.Windows.Media.SolidColorBrush(AciToWpfColor((short)c[3])), 1.4);
                        dc.DrawEllipse(null, pen,
                            new System.Windows.Point(c[0] * sc + offX, offY - c[1] * sc),
                            c[2] * sc, c[2] * sc);
                    }
                }

                RenderTargetBitmap rtb = new RenderTargetBitmap(imgW, imgH, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                rtb.Render(dv);
                PngBitmapEncoder enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using (MemoryStream ms = new MemoryStream())
                {
                    enc.Save(ms);
                    ms.Position = 0;
                    BitmapImage bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    _thumbCache[dwgFilePath] = bmp;
                    return bmp;
                }
            }
            catch
            {
                return null;
            }
        }

        private static void UpdateMinMax(double x, double y, ref double minX, ref double minY, ref double maxX, ref double maxY)
        {
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }

        private static System.Windows.Media.Color AciToWpfColor(short aci)
        {
            switch (aci)
            {
                case 1: return System.Windows.Media.Color.FromRgb(239, 68, 68);
                case 2: return System.Windows.Media.Color.FromRgb(250, 204, 21);
                case 3: return System.Windows.Media.Color.FromRgb(34, 197, 94);
                case 4: return System.Windows.Media.Color.FromRgb(0, 229, 255);
                case 5: return System.Windows.Media.Color.FromRgb(59, 130, 246);
                case 6: return System.Windows.Media.Color.FromRgb(217, 70, 239);
                case 8:
                case 9: return System.Windows.Media.Color.FromRgb(148, 163, 184);
                case 30:
                case 40:
                case 42: return System.Windows.Media.Color.FromRgb(255, 145, 0);
                default: return System.Windows.Media.Color.FromRgb(226, 232, 240);
            }
        }

        private static byte[] ExtractDwgThumbnailBytes(string dwgPath)
        {
            try
            {
                using (FileStream fs = new FileStream(dwgPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length < 64) return null;
                    // Đọc tối đa 256KB đầu file để tìm sentinel ảnh thumbnail DWG
                    int scanLen = (int)Math.Min(fs.Length, 262144);
                    byte[] buf = new byte[scanLen];
                    int read = fs.Read(buf, 0, scanLen);
                    int sentinelIdx = FindBytePattern(buf, read, DwgThumbSentinel);

                    if (sentinelIdx < 0)
                    {
                        // Thử kiểm tra offset pointer chuẩn ở byte 13..16 (int32 little-endian)
                        int thumbOffset = BitConverter.ToInt32(buf, 13);
                        if (thumbOffset > 0 && thumbOffset < fs.Length - 32)
                        {
                            fs.Seek(thumbOffset, SeekOrigin.Begin);
                            byte[] hdr = new byte[32];
                            if (fs.Read(hdr, 0, 32) == 32 && FindBytePattern(hdr, 32, DwgThumbSentinel) == 0)
                            {
                                return ReadThumbnailFromStreamAfterSentinel(fs, thumbOffset + 16);
                            }
                        }
                        return null;
                    }

                    return ReadThumbnailFromStreamAfterSentinel(fs, sentinelIdx + 16);
                }
            }
            catch { return null; }
        }

        private static byte[] ReadThumbnailFromStreamAfterSentinel(FileStream fs, long posAfterSentinel)
        {
            fs.Seek(posAfterSentinel, SeekOrigin.Begin);
            using (BinaryReader br = new BinaryReader(fs, Encoding.Default, true))
            {
                int overallSize = br.ReadInt32();
                if (overallSize <= 0 || overallSize > 4 * 1024 * 1024) return null;
                byte numImages = br.ReadByte();
                if (numImages == 0 || numImages > 10) return null;

                int bmpStart = 0, bmpSize = 0;
                int pngStart = 0, pngSize = 0;
                for (int i = 0; i < numImages; i++)
                {
                    byte imgCode = br.ReadByte();
                    int imgStart = br.ReadInt32();
                    int imgSize = br.ReadInt32();
                    if (imgCode == 6 && imgSize > 32 && imgSize < 4 * 1024 * 1024)
                    {
                        pngStart = imgStart;
                        pngSize = imgSize;
                    }
                    else if (imgCode == 2 && imgSize > 40 && imgSize < 4 * 1024 * 1024)
                    {
                        bmpStart = imgStart;
                        bmpSize = imgSize;
                    }
                }

                if (pngStart > 0 && pngSize > 32 && pngStart + pngSize <= fs.Length)
                {
                    fs.Seek(pngStart, SeekOrigin.Begin);
                    return br.ReadBytes(pngSize);
                }

                if (bmpStart > 0 && bmpSize > 40 && bmpStart + bmpSize <= fs.Length)
                {
                    fs.Seek(bmpStart, SeekOrigin.Begin);
                    byte[] dib = br.ReadBytes(bmpSize);
                    if (dib.Length < 40) return null;

                    int headerSize = BitConverter.ToInt32(dib, 0);
                    short bitCount = BitConverter.ToInt16(dib, 14);
                    int clrUsed = BitConverter.ToInt32(dib, 32);
                    int paletteColors = (clrUsed > 0) ? clrUsed : ((bitCount <= 8) ? (1 << bitCount) : 0);
                    int pixelOffset = 14 + headerSize + paletteColors * 4;
                    int fileSize = 14 + dib.Length;

                    byte[] bmpFull = new byte[fileSize];
                    bmpFull[0] = (byte)'B';
                    bmpFull[1] = (byte)'M';
                    Array.Copy(BitConverter.GetBytes(fileSize), 0, bmpFull, 2, 4);
                    Array.Copy(BitConverter.GetBytes(pixelOffset), 0, bmpFull, 10, 4);
                    Array.Copy(dib, 0, bmpFull, 14, dib.Length);
                    return bmpFull;
                }
            }
            return null;
        }

        private static int FindBytePattern(byte[] haystack, int len, byte[] needle)
        {
            int limit = len - needle.Length;
            for (int i = 0; i <= limit; i++)
            {
                bool ok = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j]) { ok = false; break; }
                }
                if (ok) return i;
            }
            return -1;
        }

        #endregion

        #region Quản lý Block Gần Đây (Recent) & Chuyển tiếp AppDomain

        private static string GetRecentFilePath()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NTT_Tools");
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
            return Path.Combine(dir, "recent_blocks.txt");
        }

        public static List<QuickBlockItem> LoadRecentBlocks()
        {
            List<QuickBlockItem> list = new List<QuickBlockItem>();
            try
            {
                string path = GetRecentFilePath();
                if (!File.Exists(path)) return list;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string[] p = lines[i].Split('|');
                    if (p.Length < 6) continue;
                    bool isDwg = p[5] == "1";
                    if (!isDwg && !File.Exists(p[4])) continue;
                    list.Add(new QuickBlockItem
                    {
                        BlockName = p[0],
                        DisplayName = p[1],
                        Category = p[2],
                        SubCategory = p[3],
                        FilePath = p[4],
                        IsFromDrawing = isDwg,
                        DefaultLayer = (p.Length >= 7) ? p[6] : "",
                        SearchText = NormalizeSearchText(p[0] + " " + p[1] + " " + p[3])
                    });
                }
            }
            catch { }
            return list;
        }

        public static void RecordRecentBlock(QuickBlockItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.BlockName)) return;
            try
            {
                List<QuickBlockItem> recent = LoadRecentBlocks();
                recent.RemoveAll(delegate(QuickBlockItem x)
                {
                    return string.Equals(x.BlockName, item.BlockName, StringComparison.OrdinalIgnoreCase) &&
                           string.Equals(x.FilePath ?? "", item.FilePath ?? "", StringComparison.OrdinalIgnoreCase);
                });
                recent.Insert(0, item);
                if (recent.Count > 12) recent = recent.GetRange(0, 12);

                List<string> lines = new List<string>();
                for (int i = 0; i < recent.Count; i++)
                {
                    QuickBlockItem r = recent[i];
                    lines.Add(string.Format("{0}|{1}|{2}|{3}|{4}|{5}|{6}",
                        (r.BlockName ?? "").Replace("|", ""),
                        (r.DisplayName ?? "").Replace("|", ""),
                        (r.Category ?? "").Replace("|", ""),
                        (r.SubCategory ?? "").Replace("|", ""),
                        (r.FilePath ?? "").Replace("|", ""),
                        r.IsFromDrawing ? "1" : "0",
                        (r.DefaultLayer ?? "").Replace("|", "")));
                }
                File.WriteAllLines(GetRecentFilePath(), lines.ToArray(), new UTF8Encoding(true));
            }
            catch { }
        }

        public static void PublishPendingBlock(QuickBlockItem item)
        {
            if (item == null) return;
            string packed = string.Format("QBLK|{0}|{1}|{2}|{3}|{4}|{5}|{6}",
                (item.BlockName ?? "").Replace("|", ""),
                (item.DisplayName ?? "").Replace("|", ""),
                (item.Category ?? "").Replace("|", ""),
                (item.SubCategory ?? "").Replace("|", ""),
                (item.FilePath ?? "").Replace("|", ""),
                item.IsFromDrawing ? "1" : "0",
                (item.DefaultLayer ?? "").Replace("|", ""));
            try { AppDomain.CurrentDomain.SetData(PendingBlockSlot, packed); } catch { }
        }

        private const string PendingInsertOptsSlot = "NTT_QUICK_BLK_OPTS";

        public static void SetPendingInsertOptions(double rotDeg, string elevText, bool wallMounted = false)
        {
            try
            {
                string packed = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.##}|{1}|{2}",
                    rotDeg, (elevText ?? "Mặc định").Replace("|", "").Trim(), wallMounted ? "WALL" : "FLAT");
                AppDomain.CurrentDomain.SetData(PendingInsertOptsSlot, packed);
            }
            catch { }
        }

        private static void ReadPendingInsertOptions(out double rotDeg, out string elevText, out bool wallMounted)
        {
            rotDeg = 0.0;
            elevText = "Mặc định";
            wallMounted = false;
            try
            {
                string packed = AppDomain.CurrentDomain.GetData(PendingInsertOptsSlot) as string;
                if (string.IsNullOrEmpty(packed)) return;
                string[] p = packed.Split('|');
                double r;
                if (p.Length >= 1 && double.TryParse(p[0], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out r))
                    rotDeg = r;
                if (p.Length >= 2 && !string.IsNullOrWhiteSpace(p[1]))
                    elevText = p[1].Trim();
                if (p.Length >= 3 && string.Equals(p[2], "WALL", StringComparison.OrdinalIgnoreCase))
                    wallMounted = true;
            }
            catch { }
        }

        private static bool TryParseQuickElevationMm(string text, out double elevMm)
        {
            elevMm = 0.0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            if (s.IndexOf("mặc định", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("mac dinh", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.Equals("AUTO", StringComparison.OrdinalIgnoreCase))
                return false;

            bool isMm = s.EndsWith("mm", StringComparison.OrdinalIgnoreCase);
            bool isM = !isMm && s.EndsWith("m", StringComparison.OrdinalIgnoreCase);
            s = Regex.Replace(s, @"(?i)mm|m", "").Replace(",", ".").Trim();
            double val;
            if (!double.TryParse(s, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out val))
                return false;
            if (isMm) { elevMm = val; return true; }
            if (isM || Math.Abs(val) <= 50.0) { elevMm = val * 1000.0; return true; }
            elevMm = val;
            return true;
        }

        /// <summary>
        /// Kiểm tra xem tên block có phải là hộp box điện (hộp vuông, hộp tròn chia ngả, hộp kéo dây, đế âm, hộp thép...).
        /// </summary>
        public static bool IsAnyElectricalBoxBlock(string blockName)
        {
            if (string.IsNullOrEmpty(blockName)) return false;
            string up = blockName.Trim().ToUpperInvariant();
            if (up.EndsWith("_WALL")) up = up.Substring(0, up.Length - 5);
            return up.Contains("BOXVUONG") || up.Contains("BOXKEODAY") || up.Contains("BOXCHIANGA") ||
                   up.Contains("BOXTRON") || up.Contains("NAPBOX") || up.Contains("DEAM") ||
                   up.Contains("PULLBOX") || up.StartsWith("NTT-BOX-") || up.StartsWith("NTT-HOPCHIADIEN");
        }

        /// <summary>
        /// Tạo/lấy Block 2D mặt đỉnh nhìn từ trên xuống (*_WALL) cho mọi dạng hộp box khi gắn tường:
        /// 2 viền chữ nhật đồng tâm (W × Sâu) + vòng tròn đột lỗ tâm + 3 điểm DBPoint (OSNAP NODE) tại tâm & 2 cạnh bên.
        /// </summary>
        public static ObjectId EnsureWallMountedBoxBlock(Database db, Transaction tr, string baseBlockName, ObjectId baseBtrId)
        {
            if (db == null || tr == null || string.IsNullOrEmpty(baseBlockName)) return baseBtrId;
            string cleanBase = baseBlockName.EndsWith("_WALL", StringComparison.OrdinalIgnoreCase)
                ? baseBlockName.Substring(0, baseBlockName.Length - 5)
                : baseBlockName;
            string wallName = cleanBase + "_WALL";

            BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (bt.Has(wallName)) return bt[wallName];

            // Xác định kích thước W × Sâu (mm) từ tên block hoặc extents gốc
            double w = 100.0, dOrig = 100.0;
            bool parsed = false;
            Match m2 = Regex.Match(cleanBase.ToUpperInvariant(), @"(\d{2,3})\s*[X×]\s*(\d{2,3})");
            if (m2.Success)
            {
                double pw, pd;
                if (double.TryParse(m2.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out pw) &&
                    double.TryParse(m2.Groups[2].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out pd) &&
                    pw >= 40.0 && pd >= 40.0)
                {
                    w = pw; dOrig = pd; parsed = true;
                }
            }
            if (!parsed && !baseBtrId.IsNull)
            {
                try
                {
                    BlockTableRecord baseBtr = tr.GetObject(baseBtrId, OpenMode.ForRead) as BlockTableRecord;
                    if (baseBtr != null)
                    {
                        double mnX = double.MaxValue, mxX = double.MinValue, mnY = double.MaxValue, mxY = double.MinValue;
                        bool ok = false;
                        foreach (ObjectId eid in baseBtr)
                        {
                            Entity e = tr.GetObject(eid, OpenMode.ForRead) as Entity;
                            if (e == null || !e.Visible || e is DBText || e is MText || e is DBPoint || e is AttributeDefinition) continue;
                            try
                            {
                                Extents3d ex = e.GeometricExtents;
                                if (ex.MinPoint.X < mnX) mnX = ex.MinPoint.X;
                                if (ex.MaxPoint.X > mxX) mxX = ex.MaxPoint.X;
                                if (ex.MinPoint.Y < mnY) mnY = ex.MinPoint.Y;
                                if (ex.MaxPoint.Y > mxY) mxY = ex.MaxPoint.Y;
                                ok = true;
                            }
                            catch { }
                        }
                        if (ok && mxX > mnX + 15.0 && mxY > mnY + 15.0)
                        {
                            w = Math.Max(55.0, Math.Min(400.0, mxX - mnX));
                            dOrig = Math.Max(55.0, Math.Min(400.0, mxY - mnY));
                        }
                    }
                }
                catch { }
            }
            double depth = Math.Max(48.0, Math.Min(130.0, Math.Min(w, dOrig) * 0.55));
            double hw = w * 0.5, hd = depth * 0.5;
            double wallThk = Math.Max(2.5, Math.Min(5.0, depth * 0.07));
            double rHole = Math.Max(8.0, Math.Min(12.5, depth * 0.27));

            bt.UpgradeOpen();
            BlockTableRecord btr = new BlockTableRecord();
            btr.Name = wallName;
            btr.Origin = Point3d.Origin;
            ObjectId wallBtrId = bt.Add(btr);
            tr.AddNewlyCreatedDBObject(btr, true);

            // 1. Viền ngoài đỉnh hộp (W × Sâu)
            Polyline outer = new Polyline(4);
            outer.AddVertexAt(0, new Point2d(-hw, -hd), 0, 0, 0);
            outer.AddVertexAt(1, new Point2d(hw, -hd), 0, 0, 0);
            outer.AddVertexAt(2, new Point2d(hw, hd), 0, 0, 0);
            outer.AddVertexAt(3, new Point2d(-hw, hd), 0, 0, 0);
            outer.Closed = true;
            outer.Layer = "0";
            outer.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByLayer, 256);
            btr.AppendEntity(outer);
            tr.AddNewlyCreatedDBObject(outer, true);

            // 2. Viền trong thể hiện chiều dày thành hộp
            double iw = Math.Max(5.0, hw - wallThk);
            double id = Math.Max(5.0, hd - wallThk);
            Polyline inner = new Polyline(4);
            inner.AddVertexAt(0, new Point2d(-iw, -id), 0, 0, 0);
            inner.AddVertexAt(1, new Point2d(iw, -id), 0, 0, 0);
            inner.AddVertexAt(2, new Point2d(iw, id), 0, 0, 0);
            inner.AddVertexAt(3, new Point2d(-iw, id), 0, 0, 0);
            inner.Closed = true;
            inner.Layer = "0";
            inner.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByLayer, 256);
            btr.AppendEntity(inner);
            tr.AddNewlyCreatedDBObject(inner, true);

            // 3. Vòng tròn lỗ đột ống ở chính giữa mặt đỉnh
            Circle hole = new Circle(Point3d.Origin, Vector3d.ZAxis, rHole);
            hole.Layer = "0";
            hole.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByLayer, 256);
            btr.AppendEntity(hole);
            tr.AddNewlyCreatedDBObject(hole, true);

            // 4. Duy nhất 1 điểm DBPoint (OSNAP NODE) ngay tâm lỗ đột trên đỉnh hộp để ống từ trên cắm thẳng xuống
            DBPoint pt = new DBPoint(Point3d.Origin);
            pt.Layer = "0";
            pt.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByLayer, 256);
            btr.AppendEntity(pt);
            tr.AddNewlyCreatedDBObject(pt, true);

            return wallBtrId;
        }

        private static void StampBlock3DElevationXData(Database db, Transaction tr, Entity ent, bool hasElev, double elevMm, bool wallMounted)
        {
            if (db == null || tr == null || ent == null) return;
            if (!hasElev && !wallMounted) return;
            try
            {
                RegAppTable rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
                if (!rat.Has(Mep3DExtractorService.RegAppMep3D))
                {
                    rat.UpgradeOpen();
                    RegAppTableRecord rec = new RegAppTableRecord();
                    rec.Name = Mep3DExtractorService.RegAppMep3D;
                    rat.Add(rec);
                    tr.AddNewlyCreatedDBObject(rec, true);
                }
                string elTok = hasElev ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.##}", elevMm) : "AUTO";
                string payload = wallMounted ? ("M3D|" + elTok + "|WALL") : ("M3D|" + elTok);
                using (ResultBuffer rb = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, Mep3DExtractorService.RegAppMep3D),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, payload)))
                {
                    ent.XData = rb;
                }
            }
            catch { }
        }

        public static QuickBlockItem PeekPendingBlock()
        {
            try
            {
                string raw = AppDomain.CurrentDomain.GetData(PendingBlockSlot) as string;
                if (string.IsNullOrEmpty(raw) || !raw.StartsWith("QBLK|")) return null;
                string[] p = raw.Split('|');
                if (p.Length < 7) return null;
                return new QuickBlockItem
                {
                    BlockName = p[1],
                    DisplayName = p[2],
                    Category = p[3],
                    SubCategory = p[4],
                    FilePath = p[5],
                    IsFromDrawing = p[6] == "1",
                    DefaultLayer = (p.Length >= 8) ? p[7] : ""
                };
            }
            catch { return null; }
        }

        #endregion

        #region Nạp & Chèn Block Thông Minh Vào AutoCAD

        private static ObjectId EnsureBlockLoadedSafe(Database db, QuickBlockItem item)
        {
            if (db == null || item == null || string.IsNullOrEmpty(item.BlockName)) return ObjectId.Null;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                if (bt.Has(item.BlockName))
                {
                    ObjectId existing = bt[item.BlockName];
                    tr.Commit();
                    return existing;
                }
                tr.Commit();
            }

            if (!item.IsFromDrawing && !string.IsNullOrEmpty(item.BlockName) && item.BlockName.StartsWith("NTT-3D-", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(item.FilePath) || !File.Exists(item.FilePath))
                {
                    Duct3DBlockSpec sp3d = HvacLod300MeshBuilder.FindSpecByBlockName(item.BlockName);
                    if (sp3d != null)
                    {
                        item.FilePath = Duct3DBlockLibraryService.EnsureSingleSpecDwg(sp3d);
                    }
                    else
                    {
                        PlumbingLod400BlockSpec spCtn = PlumbingService.FindLod400SpecByName(item.BlockName);
                        if (spCtn != null)
                        {
                            item.FilePath = PlumbingService.EnsureSingleLod400SpecDwg(spCtn);
                        }
                    }
                }
            }
            if (item.IsFromDrawing || string.IsNullOrEmpty(item.FilePath) || !File.Exists(item.FilePath))
                return ObjectId.Null;

            try
            {
                using (Database srcDb = new Database(false, true))
                {
                    srcDb.ReadDwgFile(item.FilePath, FileOpenMode.OpenForReadAndAllShare, true, "");
                    srcDb.CloseInput(true);

                    bool hasSameNamedBtr = false;
                    ObjectId srcBtrId = ObjectId.Null;
                    using (Transaction srcTr = srcDb.TransactionManager.StartTransaction())
                    {
                        BlockTable srcBt = (BlockTable)srcTr.GetObject(srcDb.BlockTableId, OpenMode.ForRead);
                        if (srcBt.Has(item.BlockName))
                        {
                            hasSameNamedBtr = true;
                            srcBtrId = srcBt[item.BlockName];
                        }
                        srcTr.Commit();
                    }

                    if (hasSameNamedBtr && !srcBtrId.IsNull)
                    {
                        // Chống lỗi eSelfReference bằng WblockCloneObjects
                        ObjectIdCollection ids = new ObjectIdCollection();
                        ids.Add(srcBtrId);
                        IdMapping idMap = new IdMapping();
                        srcDb.WblockCloneObjects(ids, db.BlockTableId, idMap, DuplicateRecordCloning.Ignore, false);
                    }
                    else
                    {
                        db.Insert(item.BlockName, srcDb, true);
                    }
                }

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    ObjectId res = bt.Has(item.BlockName) ? bt[item.BlockName] : ObjectId.Null;
                    tr.Commit();
                    return res;
                }
            }
            catch
            {
                return ObjectId.Null;
            }
        }

        private static void EnsureLayerSimple(Database db, Transaction tr, string layerName)
        {
            if (string.IsNullOrEmpty(layerName) || layerName == "0") return;
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (!lt.Has(layerName))
            {
                lt.UpgradeOpen();
                LayerTableRecord ltr = new LayerTableRecord();
                ltr.Name = layerName;
                ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, 7);
                lt.Add(ltr);
                tr.AddNewlyCreatedDBObject(ltr, true);
            }
        }

        public static void InsertBlockInteractive(Document doc, QuickBlockItem item)
        {
            if (doc == null || item == null) return;
            try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch { }
            Editor ed = doc.Editor;
            Database db = doc.Database;

            ObjectId btrId;
            using (DocumentLock dl = doc.LockDocument())
            {
                btrId = EnsureBlockLoadedSafe(db, item);
            }
            if (btrId.IsNull)
            {
                ed.WriteMessage(string.Format("\n[TÌM BLOCK] Không thể nạp Block '{0}' từ thư viện!\n", item.BlockName));
                return;
            }

            RecordRecentBlock(item);

            string upperBn = item.BlockName.ToUpperInvariant();
            bool isSquareBox = upperBn.StartsWith("NTT_BOXVUONG_");
            Match mConn = Regex.Match(upperBn, @"^NTT_(DAUNOIREN|DAUNOIRUOTGA)_D(\d+)$");
            bool isSmartConduitConn = mConn.Success;
            bool isFlexConn = isSmartConduitConn && (mConn.Groups[1].Value == "DAUNOIRUOTGA");
            int connDiam = 20;
            if (isSmartConduitConn) int.TryParse(mConn.Groups[2].Value, out connDiam);

            // Nếu là Hộp vuông -> tự bổ sung điểm Point OSNAP NODE trên 4 cạnh ngay khi nạp
            if (isSquareBox)
            {
                using (DocumentLock dl = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTableRecord boxBtr = tr.GetObject(btrId, OpenMode.ForRead) as BlockTableRecord;
                    if (boxBtr != null)
                    {
                        double mnX = double.MaxValue, mxX = double.MinValue, mnY = double.MaxValue, mxY = double.MinValue;
                        bool okB = false;
                        foreach (ObjectId eid in boxBtr)
                        {
                            Entity eBox = tr.GetObject(eid, OpenMode.ForRead) as Entity;
                            if (eBox == null || !eBox.Visible || eBox is DBText || eBox is MText || eBox is DBPoint || eBox is AttributeDefinition) continue;
                            try
                            {
                                Extents3d ex = eBox.GeometricExtents;
                                if (ex.MinPoint.X < mnX) mnX = ex.MinPoint.X;
                                if (ex.MaxPoint.X > mxX) mxX = ex.MaxPoint.X;
                                if (ex.MinPoint.Y < mnY) mnY = ex.MinPoint.Y;
                                if (ex.MaxPoint.Y > mxY) mxY = ex.MaxPoint.Y;
                                okB = true;
                            }
                            catch { }
                        }
                        if (okB && mxX > mnX + 20.0 && mxY > mnY + 20.0)
                            ConduitService.EnsureSquareBoxNodePointsInBtr(db, tr, btrId, mnX, mxX, mnY, mxY);
                    }
                    tr.Commit();
                }
            }

            List<ConduitService.CachedTmcSegment> tmcSegs = isSmartConduitConn ? ConduitService.ScanAllTmcSegments(db) : null;
            List<ConduitService.CachedSquareBox> sqBoxes = isSmartConduitConn ? ConduitService.ScanAllSquareBoxes(db, true) : null;

            double scale = 1.0;
            double rotDeg;
            string elevText;
            bool wallMounted;
            ReadPendingInsertOptions(out rotDeg, out elevText, out wallMounted);
            double customElevMm;
            bool hasCustomElev = TryParseQuickElevationMm(elevText, out customElevMm);
            bool mirrorX = false;
            bool useCurrentLayer = string.IsNullOrEmpty(item.DefaultLayer);

            PointMonitorEventHandler snapMonitor = null;
            if (isSmartConduitConn && ((tmcSegs != null && tmcSegs.Count > 0) || (sqBoxes != null && sqBoxes.Count > 0)))
            {
                snapMonitor = delegate(object sender, PointMonitorEventArgs e)
                {
                    try
                    {
                        if (e == null || e.Context == null || !e.Context.PointComputed) return;
                        ConduitParams previewP = new ConduitParams
                        {
                            Kind = isFlexConn ? ConduitKind.Flex : ConduitKind.Rigid,
                            DiameterMm = connDiam
                        };
                        ConduitService.DetectedBoxPortHit bHit = ConduitService.FindBestSquareBoxPortHit(sqBoxes, e.Context.ComputedPoint, connDiam);
                        if (bHit != null)
                        {
                            ConduitService.DrawSquareBoxPortSnapOverlay(e.Context.DrawContext, bHit, previewP);
                            return;
                        }
                        ConduitService.DetectedTmcEdgeHit tHit = ConduitService.FindBestTmcEdgeHit(tmcSegs, e.Context.ComputedPoint);
                        if (tHit != null)
                        {
                            ConduitService.DrawTmcEdgeSnapMarker(e.Context.DrawContext, tHit, previewP);
                        }
                    }
                    catch { }
                };
                ed.PointMonitor += snapMonitor;
            }

            try
            {
                while (true)
                {
                    string layDesc = useCurrentLayer ? "Hiện hành" : item.DefaultLayer;
                    string elDesc = hasCustomElev
                        ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:+0.00;-0.00;+0.00}m", customElevMm / 1000.0)
                        : "Mặc định";
                    PromptPointOptions ppo = new PromptPointOptions(string.Format(
                        "\n[CHÈN BLOCK: {0} | Góc={1:0.#}° | {2} | EL={3} | Scale={4:0.##} | Layer={5}] Click điểm đặt (ESC thoát) [Xoay90/Dung/Xoay/CaoDo/Scale/Mirror/Layer]: ",
                        item.DisplayName, rotDeg, wallMounted ? "ĐỨNG-TƯỜNG" : "NGANG-TRẦN", elDesc, scale, layDesc));
                    ppo.Keywords.Add("Xoay90");
                    ppo.Keywords.Add("Dung");
                    ppo.Keywords.Add("Xoay");
                    ppo.Keywords.Add("CaoDo");
                    ppo.Keywords.Add("Scale");
                    ppo.Keywords.Add("Mirror");
                    ppo.Keywords.Add("Layer");

                    PromptPointResult ppr = ed.GetPoint(ppo);
                    if (ppr.Status == PromptStatus.Keyword)
                    {
                        string kw = ppr.StringResult.ToUpperInvariant();
                        if (kw == "XOAY90")
                        {
                            rotDeg = (rotDeg + 90.0) % 360.0;
                            ed.WriteMessage(string.Format("\n[CHÈN BLOCK] Đã xoay nhanh +90° → Góc hiện tại = {0:0.#}°.", rotDeg));
                        }
                        else if (kw == "DUNG")
                        {
                            wallMounted = !wallMounted;
                            ed.WriteMessage(wallMounted
                                ? "\n[CHÈN BLOCK] Đã chuyển sang chế độ DỰNG ĐỨNG (Gắn tường — 2D mặt đỉnh hộp + 3D dựng đứng 90°)."
                                : "\n[CHÈN BLOCK] Đã chuyển về chế độ NẰM NGANG (Gắn trần mặc định).");
                        }
                        else if (kw == "CAODO")
                        {
                            PromptStringOptions pso = new PromptStringOptions("\nNhập cao độ EL mới (VD: +3.20m, +1.50m, hoặc gõ MD về mặc định): ");
                            pso.AllowSpaces = true;
                            PromptResult prs = ed.GetString(pso);
                            if (prs.Status == PromptStatus.OK)
                            {
                                string inp = (prs.StringResult ?? "").Trim();
                                if (string.IsNullOrEmpty(inp) || inp.Equals("MD", StringComparison.OrdinalIgnoreCase))
                                {
                                    hasCustomElev = false;
                                    elevText = "Mặc định";
                                    ed.WriteMessage("\n[CHÈN BLOCK] Đã đặt cao độ về Mặc định (theo chuẩn TCVN).");
                                }
                                else if (TryParseQuickElevationMm(inp, out customElevMm))
                                {
                                    hasCustomElev = true;
                                    elevText = inp;
                                    ed.WriteMessage(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                        "\n[CHÈN BLOCK] Đã chọn cao độ EL = {0:+0.00;-0.00;+0.00}m.", customElevMm / 1000.0));
                                }
                                else
                                {
                                    ed.WriteMessage("\n[CHÈN BLOCK] Cao độ không hợp lệ — giữ nguyên giá trị cũ.");
                                }
                            }
                        }
                        else if (kw == "SCALE")
                        {
                            PromptDoubleOptions pdo = new PromptDoubleOptions("\nNhập tỷ lệ Scale mới (> 0): ");
                            pdo.DefaultValue = scale;
                            pdo.AllowNegative = false;
                            pdo.AllowZero = false;
                            PromptDoubleResult pdr = ed.GetDouble(pdo);
                            if (pdr.Status == PromptStatus.OK && pdr.Value > 0.001) scale = pdr.Value;
                        }
                        else if (kw == "XOAY")
                        {
                            PromptDoubleOptions pdo = new PromptDoubleOptions("\nNhập góc xoay mặc định (độ): ");
                            pdo.DefaultValue = rotDeg;
                            PromptDoubleResult pdr = ed.GetDouble(pdo);
                            if (pdr.Status == PromptStatus.OK) rotDeg = pdr.Value;
                        }
                        else if (kw == "MIRROR")
                        {
                            mirrorX = !mirrorX;
                            ed.WriteMessage(mirrorX ? "\n[CHÈN BLOCK] Đã BẬT lật gương ngang (Mirror X)." : "\n[CHÈN BLOCK] Đã TẮT lật gương.");
                        }
                        else if (kw == "LAYER")
                        {
                            useCurrentLayer = !useCurrentLayer;
                            ed.WriteMessage(useCurrentLayer
                                ? "\n[CHÈN BLOCK] Chuyển sang dùng Layer hiện hành của bản vẽ."
                                : string.Format("\n[CHÈN BLOCK] Chuyển sang dùng Layer kỹ thuật chuẩn ({0}).", item.DefaultLayer));
                        }
                        continue;
                    }
                    if (ppr.Status != PromptStatus.OK) break;

                    Point3d posWcs = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);

                    // Đầu nối E258 / Ruột gà: tự hút 1-Click vào cổng Hộp Vuông hoặc mép TMC!
                    if (isSmartConduitConn)
                    {
                        ConduitParams connP = new ConduitParams
                        {
                            Kind = isFlexConn ? ConduitKind.Flex : ConduitKind.Rigid,
                            DiameterMm = connDiam
                        };
                        ConduitService.DetectedBoxPortHit bHit = ConduitService.FindBestSquareBoxPortHit(sqBoxes, posWcs, connDiam);
                        if (bHit != null)
                        {
                            ConduitService.InsertSquareBoxPortConnector(doc, bHit, connP, null);
                            ed.WriteMessage(string.Format("\n[CHÈN BLOCK] Đã tự hút cổng {0}/{1} trên Hộp Vuông {2} & chèn {3}!",
                                bHit.PortIndex + 1, bHit.PortCount, bHit.BoxName, item.BlockName));
                            continue;
                        }
                        ConduitService.DetectedTmcEdgeHit tHit = ConduitService.FindBestTmcEdgeHit(tmcSegs, posWcs);
                        if (tHit != null)
                        {
                            ConduitService.InsertTmcEdgeConnector(doc, tHit, connP, null);
                            ed.WriteMessage(string.Format("\n[CHÈN BLOCK] Đã tự hút mép TMC (W={0:F0}mm) & chèn {1}!",
                                tHit.MainWidth, item.BlockName));
                            continue;
                        }
                    }

                    double finalRot = rotDeg * Math.PI / 180.0;
                    PromptPointOptions ppoDir = new PromptPointOptions(string.Format(
                        "\n[CHÈN BLOCK] Click hướng xoay (ENTER giữ góc {0:0.#}°): ", rotDeg));
                    ppoDir.UseBasePoint = true;
                    ppoDir.BasePoint = ppr.Value;
                    ppoDir.AllowNone = true;
                    PromptPointResult prDir = ed.GetPoint(ppoDir);
                    if (prDir.Status == PromptStatus.Cancel) break;
                    if (prDir.Status == PromptStatus.OK)
                    {
                        Point3d dirWcs = prDir.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                        Vector3d v = dirWcs - posWcs;
                        if (v.Length > 1.0) finalRot = Math.Atan2(v.Y, v.X);
                    }

                    using (DocumentLock dl = doc.LockDocument())
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                        ObjectId targetBtrId = btrId;
                        bool useWallTopBlock = wallMounted && IsAnyElectricalBoxBlock(item.BlockName);
                        if (useWallTopBlock)
                        {
                            targetBtrId = EnsureWallMountedBoxBlock(db, tr, item.BlockName, btrId);
                        }

                        BlockReference br = new BlockReference(posWcs, targetBtrId);
                        br.Rotation = finalRot;
                        double scaleY = (wallMounted && !useWallTopBlock) ? (scale * 0.55) : scale;
                        br.ScaleFactors = new Scale3d(mirrorX ? -scale : scale, scaleY, scale);
                        if (!useCurrentLayer && !string.IsNullOrEmpty(item.DefaultLayer))
                        {
                            EnsureLayerSimple(db, tr, item.DefaultLayer);
                            br.Layer = item.DefaultLayer;
                        }
                        ms.AppendEntity(br);
                        tr.AddNewlyCreatedDBObject(br, true);

                        if (hasCustomElev || wallMounted)
                        {
                            StampBlock3DElevationXData(db, tr, br, hasCustomElev, customElevMm, wallMounted);
                        }

                        // Sao chép AttributeDefinition nếu Block có thuộc tính
                        BlockTableRecord btrDef = tr.GetObject(btrId, OpenMode.ForRead) as BlockTableRecord;
                        if (btrDef != null && btrDef.HasAttributeDefinitions)
                        {
                            foreach (ObjectId attId in btrDef)
                            {
                                AttributeDefinition attDef = tr.GetObject(attId, OpenMode.ForRead) as AttributeDefinition;
                                if (attDef != null && !attDef.Constant)
                                {
                                    AttributeReference attRef = new AttributeReference();
                                    attRef.SetAttributeFromBlock(attDef, br.BlockTransform);
                                    br.AttributeCollection.AppendAttribute(attRef);
                                    tr.AddNewlyCreatedDBObject(attRef, true);
                                }
                            }
                        }

                        tr.Commit();
                    }
                    ed.WriteMessage(string.Format("\n[CHÈN BLOCK] Đã chèn '{0}' thành công!", item.BlockName));
                }
            }
            finally
            {
                if (snapMonitor != null)
                {
                    try { ed.PointMonitor -= snapMonitor; } catch { }
                }
            }
        }

        #endregion

        #region Tạo & Nhúng Ảnh Thumbnail 2D Tự Động Vào File DWG (Side Database - Không Mở Cửa Sổ CAD)

        private struct RenderSeg2d
        {
            public double X1, Y1, X2, Y2;
            public int Argb;
        }

        private struct RenderPoly2d
        {
            public double[] Xs;
            public double[] Ys;
            public int Argb;
        }

        public class ThumbnailBatchResult
        {
            public int TotalFiles;
            public int AlreadyHadThumb;
            public int UpdatedCount;
            public int FailedCount;
            public List<string> Errors = new List<string>();
        }

        private static int ResolveEntityArgb(Entity ent, Transaction tr, Dictionary<ObjectId, int> layerColorCache, int inheritedArgb)
        {
            try
            {
                Color c = ent.Color;
                if (c.IsByLayer)
                {
                    int lc;
                    if (!layerColorCache.TryGetValue(ent.LayerId, out lc))
                    {
                        LayerTableRecord ltr = tr.GetObject(ent.LayerId, OpenMode.ForRead) as LayerTableRecord;
                        lc = NormalizeColorForDarkBg(ltr != null ? ltr.Color : Color.FromColorIndex(ColorMethod.ByAci, 7));
                        layerColorCache[ent.LayerId] = lc;
                    }
                    return lc;
                }
                if (c.IsByBlock)
                {
                    return inheritedArgb;
                }
                return NormalizeColorForDarkBg(c);
            }
            catch
            {
                return Gdi.Color.FromArgb(235, 240, 248).ToArgb();
            }
        }

        private static int NormalizeColorForDarkBg(Color acColor)
        {
            if (acColor == null) return Gdi.Color.FromArgb(235, 240, 248).ToArgb();
            if (acColor.IsByAci && acColor.ColorIndex == 7)
                return Gdi.Color.FromArgb(240, 244, 250).ToArgb();

            Gdi.Color rgb = acColor.ColorValue;
            int r = rgb.R, g = rgb.G, b = rgb.B;
            if (r < 45 && g < 45 && b < 45)
                return Gdi.Color.FromArgb(235, 240, 248).ToArgb();
            if (r < 40 && g < 40 && b > 180)
                return Gdi.Color.FromArgb(80, 165, 255).ToArgb();
            return Gdi.Color.FromArgb(r, g, b).ToArgb();
        }

        private static void AddSeg(List<RenderSeg2d> segs, Point3d a, Point3d b, int argb)
        {
            if (double.IsNaN(a.X) || double.IsNaN(a.Y) || double.IsNaN(b.X) || double.IsNaN(b.Y)) return;
            if (double.IsInfinity(a.X) || double.IsInfinity(a.Y) || double.IsInfinity(b.X) || double.IsInfinity(b.Y)) return;
            segs.Add(new RenderSeg2d { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Argb = argb });
        }

        private static void SampleCurveSegments(Curve curve, Matrix3d xf, int argb, int steps, List<RenderSeg2d> segs)
        {
            if (curve == null || steps < 2) return;
            try
            {
                double sp = curve.StartParam;
                double ep = curve.EndParam;
                if (Math.Abs(ep - sp) < 1e-9) return;
                Point3d prev = curve.GetPointAtParameter(sp).TransformBy(xf);
                for (int i = 1; i <= steps; i++)
                {
                    double prm = sp + (ep - sp) * i / steps;
                    Point3d cur = curve.GetPointAtParameter(prm).TransformBy(xf);
                    AddSeg(segs, prev, cur, argb);
                    prev = cur;
                }
            }
            catch { }
        }

        private static void SampleArc2dPoints(CircularArc2d arc, Matrix3d xf, int argb, List<RenderSeg2d> segs)
        {
            if (arc == null) return;
            try
            {
                double sweep = Math.Abs(arc.EndAngle - arc.StartAngle);
                int steps = Math.Max(8, Math.Min(32, (int)Math.Ceiling(sweep / (Math.PI / 18.0))));
                Point2d[] pts = arc.GetSamplePoints(steps + 1);
                if (pts == null || pts.Length < 2) return;
                Point3d prev = new Point3d(pts[0].X, pts[0].Y, 0.0).TransformBy(xf);
                for (int i = 1; i < pts.Length; i++)
                {
                    Point3d cur = new Point3d(pts[i].X, pts[i].Y, 0.0).TransformBy(xf);
                    AddSeg(segs, prev, cur, argb);
                    prev = cur;
                }
            }
            catch { }
        }

        private static void CollectEntityGeometry(
            Entity ent,
            Transaction tr,
            Matrix3d xf,
            Dictionary<ObjectId, int> layerColorCache,
            int inheritedArgb,
            int depth,
            List<RenderSeg2d> segs,
            List<RenderPoly2d> fills)
        {
            if (ent == null || !ent.Visible || depth > 6) return;
            if (ent is DBPoint || ent is Xline || ent is Ray || ent is Wipeout) return;

            AttributeDefinition attDef = ent as AttributeDefinition;
            if (attDef != null)
            {
                if (attDef.Invisible) return;
            }

            int argb = ResolveEntityArgb(ent, tr, layerColorCache, inheritedArgb);

            BlockReference br = ent as BlockReference;
            if (br != null)
            {
                try
                {
                    BlockTableRecord btr = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (btr != null && !btr.IsLayout)
                    {
                        Matrix3d childXf = xf * br.BlockTransform;
                        foreach (ObjectId cid in btr)
                        {
                            if (!cid.IsValid || cid.IsErased) continue;
                            Entity childEnt = tr.GetObject(cid, OpenMode.ForRead) as Entity;
                            if (childEnt != null)
                                CollectEntityGeometry(childEnt, tr, childXf, layerColorCache, argb, depth + 1, segs, fills);
                        }
                    }
                }
                catch { }
                return;
            }

            Line ln = ent as Line;
            if (ln != null)
            {
                AddSeg(segs, ln.StartPoint.TransformBy(xf), ln.EndPoint.TransformBy(xf), argb);
                return;
            }

            Polyline pl = ent as Polyline;
            if (pl != null)
            {
                int nv = pl.NumberOfVertices;
                int segCnt = pl.Closed ? nv : (nv - 1);
                for (int i = 0; i < segCnt; i++)
                {
                    try
                    {
                        SegmentType st = pl.GetSegmentType(i);
                        if (st == SegmentType.Arc)
                        {
                            CircularArc3d arc3 = pl.GetArcSegmentAt(i);
                            if (arc3 != null)
                            {
                                double sweep = Math.Abs(arc3.EndAngle - arc3.StartAngle);
                                int steps = Math.Max(8, Math.Min(32, (int)Math.Ceiling(sweep / (Math.PI / 18.0))));
                                PointOnCurve3d[] pts = arc3.GetSamplePoints(steps + 1);
                                if (pts != null && pts.Length >= 2)
                                {
                                    Point3d prev = pts[0].Point.TransformBy(xf);
                                    for (int k = 1; k < pts.Length; k++)
                                    {
                                        Point3d cur = pts[k].Point.TransformBy(xf);
                                        AddSeg(segs, prev, cur, argb);
                                        prev = cur;
                                    }
                                }
                            }
                        }
                        else
                        {
                            Point3d a = pl.GetPoint3dAt(i).TransformBy(xf);
                            Point3d b = pl.GetPoint3dAt((i + 1) % nv).TransformBy(xf);
                            AddSeg(segs, a, b, argb);
                        }
                    }
                    catch { }
                }
                return;
            }

            Polyline2d pl2 = ent as Polyline2d;
            if (pl2 != null)
            {
                try
                {
                    List<Point3d> vpts = new List<Point3d>();
                    foreach (ObjectId vid in pl2)
                    {
                        Vertex2d v = tr.GetObject(vid, OpenMode.ForRead) as Vertex2d;
                        if (v != null) vpts.Add(v.Position.TransformBy(xf));
                    }
                    int sc = pl2.Closed ? vpts.Count : (vpts.Count - 1);
                    for (int i = 0; i < sc; i++)
                        AddSeg(segs, vpts[i], vpts[(i + 1) % vpts.Count], argb);
                }
                catch { }
                return;
            }

            Circle cir = ent as Circle;
            if (cir != null)
            {
                SampleCurveSegments(cir, xf, argb, 48, segs);
                return;
            }

            Arc arc = ent as Arc;
            if (arc != null)
            {
                double sweep = arc.TotalAngle;
                int steps = Math.Max(10, Math.Min(36, (int)Math.Ceiling(sweep / (Math.PI / 18.0))));
                SampleCurveSegments(arc, xf, argb, steps, segs);
                return;
            }

            Ellipse el = ent as Ellipse;
            if (el != null)
            {
                SampleCurveSegments(el, xf, argb, 48, segs);
                return;
            }

            Spline sp = ent as Spline;
            if (sp != null)
            {
                SampleCurveSegments(sp, xf, argb, 36, segs);
                return;
            }

            Solid sol = ent as Solid;
            if (sol != null)
            {
                try
                {
                    Point3d p0 = sol.GetPointAt(0).TransformBy(xf);
                    Point3d p1 = sol.GetPointAt(1).TransformBy(xf);
                    Point3d p2 = sol.GetPointAt(2).TransformBy(xf);
                    Point3d p3 = sol.GetPointAt(3).TransformBy(xf);
                    // AcDbSolid lưu thứ tự hình nơ (0,1,3,2)
                    fills.Add(new RenderPoly2d
                    {
                        Xs = new double[] { p0.X, p1.X, p3.X, p2.X },
                        Ys = new double[] { p0.Y, p1.Y, p3.Y, p2.Y },
                        Argb = argb
                    });
                    AddSeg(segs, p0, p1, argb);
                    AddSeg(segs, p1, p3, argb);
                    AddSeg(segs, p3, p2, argb);
                    AddSeg(segs, p2, p0, argb);
                }
                catch { }
                return;
            }

            Hatch hat = ent as Hatch;
            if (hat != null)
            {
                try
                {
                    int nLoops = hat.NumberOfLoops;
                    for (int li = 0; li < nLoops; li++)
                    {
                        HatchLoop loop = hat.GetLoopAt(li);
                        if (loop == null) continue;
                        if (loop.IsPolyline && loop.Polyline != null && loop.Polyline.Count >= 2)
                        {
                            BulgeVertexCollection bvc = loop.Polyline;
                            for (int i = 0; i < bvc.Count; i++)
                            {
                                Point2d a2 = bvc[i].Vertex;
                                Point2d b2 = bvc[(i + 1) % bvc.Count].Vertex;
                                double bulge = bvc[i].Bulge;
                                if (Math.Abs(bulge) > 1e-5)
                                {
                                    SampleArc2dPoints(new CircularArc2d(a2, b2, bulge, false), xf, argb, segs);
                                }
                                else
                                {
                                    AddSeg(segs, new Point3d(a2.X, a2.Y, 0.0).TransformBy(xf), new Point3d(b2.X, b2.Y, 0.0).TransformBy(xf), argb);
                                }
                            }
                        }
                        else if (loop.Curves != null)
                        {
                            foreach (Curve2d c2 in loop.Curves)
                            {
                                if (c2 == null) continue;
                                Point2d[] pts = c2.GetSamplePoints(16);
                                if (pts == null || pts.Length < 2) continue;
                                Point3d prev = new Point3d(pts[0].X, pts[0].Y, 0.0).TransformBy(xf);
                                for (int k = 1; k < pts.Length; k++)
                                {
                                    Point3d cur = new Point3d(pts[k].X, pts[k].Y, 0.0).TransformBy(xf);
                                    AddSeg(segs, prev, cur, argb);
                                    prev = cur;
                                }
                            }
                        }
                    }
                }
                catch { }
                return;
            }

            // Fallback Explode an toàn cho MLine, Region, Dimension, Leader...
            if (ent is Mline || ent is Dimension || ent is Leader || ent is MLeader || ent is Region)
            {
                try
                {
                    DBObjectCollection exploded = new DBObjectCollection();
                    ent.Explode(exploded);
                    for (int i = 0; i < exploded.Count; i++)
                    {
                        Entity sub = exploded[i] as Entity;
                        if (sub != null)
                            CollectEntityGeometry(sub, tr, xf, layerColorCache, argb, depth + 1, segs, fills);
                        if (exploded[i] != null) exploded[i].Dispose();
                    }
                }
                catch { }
            }
        }

        private static Gdi.Bitmap RenderDwgDatabaseToThumbnailBitmap(Database sideDb, string blockNameHint, int width, int height)
        {
            List<RenderSeg2d> segs = new List<RenderSeg2d>(512);
            List<RenderPoly2d> fills = new List<RenderPoly2d>(32);
            Dictionary<ObjectId, int> layerColorCache = new Dictionary<ObjectId, int>();
            int defaultWhite = Gdi.Color.FromArgb(240, 244, 250).ToArgb();

            using (Transaction tr = sideDb.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(sideDb.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId oid in ms)
                {
                    if (!oid.IsValid || oid.IsErased) continue;
                    Entity ent = tr.GetObject(oid, OpenMode.ForRead) as Entity;
                    if (ent != null)
                        CollectEntityGeometry(ent, tr, Matrix3d.Identity, layerColorCache, defaultWhite, 0, segs, fills);
                }

                // Fallback: nếu ModelSpace trống thì đọc trực tiếp BlockTableRecord trùng tên file
                if (segs.Count == 0 && fills.Count == 0 && !string.IsNullOrEmpty(blockNameHint) && bt.Has(blockNameHint))
                {
                    BlockTableRecord namedBtr = tr.GetObject(bt[blockNameHint], OpenMode.ForRead) as BlockTableRecord;
                    if (namedBtr != null && !namedBtr.IsLayout)
                    {
                        foreach (ObjectId oid in namedBtr)
                        {
                            if (!oid.IsValid || oid.IsErased) continue;
                            Entity ent = tr.GetObject(oid, OpenMode.ForRead) as Entity;
                            if (ent != null)
                                CollectEntityGeometry(ent, tr, Matrix3d.Identity, layerColorCache, defaultWhite, 0, segs, fills);
                        }
                    }
                }
                tr.Commit();
            }

            if (segs.Count == 0 && fills.Count == 0) return null;

            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i < segs.Count; i++)
            {
                RenderSeg2d s = segs[i];
                if (s.X1 < minX) minX = s.X1; if (s.X1 > maxX) maxX = s.X1;
                if (s.Y1 < minY) minY = s.Y1; if (s.Y1 > maxY) maxY = s.Y1;
                if (s.X2 < minX) minX = s.X2; if (s.X2 > maxX) maxX = s.X2;
                if (s.Y2 < minY) minY = s.Y2; if (s.Y2 > maxY) maxY = s.Y2;
            }
            for (int i = 0; i < fills.Count; i++)
            {
                RenderPoly2d fp = fills[i];
                for (int k = 0; k < fp.Xs.Length; k++)
                {
                    if (fp.Xs[k] < minX) minX = fp.Xs[k]; if (fp.Xs[k] > maxX) maxX = fp.Xs[k];
                    if (fp.Ys[k] < minY) minY = fp.Ys[k]; if (fp.Ys[k] > maxY) maxY = fp.Ys[k];
                }
            }

            double w = maxX - minX;
            double h = maxY - minY;
            if (w < 1e-4 && h < 1e-4) return null;
            if (w < 1e-4) { minX -= h * 0.5; maxX += h * 0.5; w = h; }
            if (h < 1e-4) { minY -= w * 0.5; maxY += w * 0.5; h = w; }

            double padX = width * 0.08;
            double padY = height * 0.10;
            double availW = width - 2.0 * padX;
            double availH = height - 2.0 * padY;
            double scale = Math.Min(availW / w, availH / h);
            double drawW = w * scale;
            double drawH = h * scale;
            double offX = (width - drawW) * 0.5;
            double offY = (height - drawH) * 0.5;

            Gdi.Bitmap bmp = new Gdi.Bitmap(width, height, GdiImg.PixelFormat.Format24bppRgb);
            Dictionary<int, Gdi.Pen> penCache = new Dictionary<int, Gdi.Pen>();
            Dictionary<int, Gdi.SolidBrush> brushCache = new Dictionary<int, Gdi.SolidBrush>();
            try
            {
                using (Gdi.Graphics g = Gdi.Graphics.FromImage(bmp))
                {
                    g.Clear(Gdi.Color.Black);
                    g.SmoothingMode = Gdi2D.SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = Gdi2D.PixelOffsetMode.HighQuality;

                    for (int i = 0; i < fills.Count; i++)
                    {
                        RenderPoly2d fp = fills[i];
                        Gdi.PointF[] pts = new Gdi.PointF[fp.Xs.Length];
                        for (int k = 0; k < fp.Xs.Length; k++)
                        {
                            float sx = (float)(offX + (fp.Xs[k] - minX) * scale);
                            float sy = (float)(height - offY - (fp.Ys[k] - minY) * scale);
                            pts[k] = new Gdi.PointF(sx, sy);
                        }
                        Gdi.SolidBrush brFill;
                        if (!brushCache.TryGetValue(fp.Argb, out brFill))
                        {
                            Gdi.Color baseC = Gdi.Color.FromArgb(fp.Argb);
                            brFill = new Gdi.SolidBrush(Gdi.Color.FromArgb(140, baseC.R, baseC.G, baseC.B));
                            brushCache[fp.Argb] = brFill;
                        }
                        g.FillPolygon(brFill, pts);
                    }

                    for (int i = 0; i < segs.Count; i++)
                    {
                        RenderSeg2d s = segs[i];
                        float x1 = (float)(offX + (s.X1 - minX) * scale);
                        float y1 = (float)(height - offY - (s.Y1 - minY) * scale);
                        float x2 = (float)(offX + (s.X2 - minX) * scale);
                        float y2 = (float)(height - offY - (s.Y2 - minY) * scale);
                        if (Math.Abs(x2 - x1) < 0.15f && Math.Abs(y2 - y1) < 0.15f) continue;

                        Gdi.Pen pen;
                        if (!penCache.TryGetValue(s.Argb, out pen))
                        {
                            pen = new Gdi.Pen(Gdi.Color.FromArgb(s.Argb), 1.35f);
                            pen.StartCap = Gdi2D.LineCap.Round;
                            pen.EndCap = Gdi2D.LineCap.Round;
                            penCache[s.Argb] = pen;
                        }
                        g.DrawLine(pen, x1, y1, x2, y2);
                    }
                }
                return bmp;
            }
            catch
            {
                bmp.Dispose();
                return null;
            }
            finally
            {
                foreach (Gdi.Pen p in penCache.Values) p.Dispose();
                foreach (Gdi.SolidBrush b in brushCache.Values) b.Dispose();
            }
        }

        public static bool EmbedThumbnailIntoDwgFile(string dwgPath, out string errorMsg)
        {
            errorMsg = "";
            if (string.IsNullOrEmpty(dwgPath) || !File.Exists(dwgPath))
            {
                errorMsg = "Không tìm thấy file DWG.";
                return false;
            }

            string tmpPath = dwgPath + ".ntt_thumb_tmp.dwg";
            try
            {
                if (File.Exists(tmpPath)) File.Delete(tmpPath);
                using (Database sideDb = new Database(false, true))
                {
                    sideDb.ReadDwgFile(dwgPath, FileOpenMode.OpenForReadAndAllShare, true, "");
                    sideDb.CloseInput(true);

                    string blkHint = Path.GetFileNameWithoutExtension(dwgPath);
                    using (Gdi.Bitmap bmp = RenderDwgDatabaseToThumbnailBitmap(sideDb, blkHint, 256, 160))
                    {
                        if (bmp == null)
                        {
                            errorMsg = "File DWG không có hình học 2D hiển thị.";
                            return false;
                        }
                        sideDb.ThumbnailBitmap = bmp;
                        DwgVersion saveVer = sideDb.OriginalFileVersion;
                        if (saveVer == DwgVersion.Unknown) saveVer = DwgVersion.Current;
                        sideDb.SaveAs(tmpPath, saveVer);
                    }
                }

                if (!File.Exists(tmpPath) || !HasEmbeddedDwgThumbnail(tmpPath))
                {
                    if (File.Exists(tmpPath)) File.Delete(tmpPath);
                    errorMsg = "SaveAs không ghi được header ảnh nhúng.";
                    return false;
                }

                File.Copy(tmpPath, dwgPath, true);
                File.Delete(tmpPath);
                return true;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                errorMsg = ex.Message;
                return false;
            }
        }

        public static ThumbnailBatchResult GenerateMissingNttThumbnails(string rootDir, string searchPattern, bool onlyMissing, Action<string> logCallback)
        {
            ThumbnailBatchResult res = new ThumbnailBatchResult();
            if (string.IsNullOrEmpty(rootDir) || !Directory.Exists(rootDir)) return res;

            string pattern = string.IsNullOrEmpty(searchPattern) ? "NTT*.dwg" : searchPattern;
            string[] files = Directory.GetFiles(rootDir, pattern, SearchOption.AllDirectories);
            res.TotalFiles = files.Length;

            for (int i = 0; i < files.Length; i++)
            {
                string f = files[i];
                if (f.EndsWith(".ntt_thumb_tmp.dwg", StringComparison.OrdinalIgnoreCase)) continue;
                if (onlyMissing && HasEmbeddedDwgThumbnail(f))
                {
                    res.AlreadyHadThumb++;
                    continue;
                }

                string err;
                if (EmbedThumbnailIntoDwgFile(f, out err))
                {
                    res.UpdatedCount++;
                }
                else
                {
                    res.FailedCount++;
                    res.Errors.Add(Path.GetFileName(f) + ": " + err);
                }

                if (logCallback != null && ((res.UpdatedCount + res.FailedCount) % 50 == 0))
                {
                    logCallback(string.Format("[NTTTHUMB] Tiến độ: {0}/{1} (Đã nhúng: {2}, Lỗi: {3})",
                        i + 1, files.Length, res.UpdatedCount, res.FailedCount));
                }
            }

            _thumbCache.Clear();
            return res;
        }

        /// <summary>
        /// Quét toàn bộ Block thiết bị VRV (Dàn nóng & Dàn lạnh) trên bản vẽ Drawing1,
        /// chuẩn hóa tên tiền tố NTT-VRV-ODU-* / NTT-VRV-IDU-* và Wblock xuất nguyên bản 2D vào Thư Viện\DHKK\VRV DAIKIN\.
        /// </summary>
        public static int ExportDrawingVrvBlocksToLibrary(Document doc, string targetDir1, string targetDir2, string reportPath)
        {
            if (doc == null) return 0;
            Editor ed = doc.Editor;
            string docFile = Path.GetFileName(doc.Name ?? "");
            if (docFile.IndexOf("Drawing1", StringComparison.OrdinalIgnoreCase) < 0)
            {
                ed.WriteMessage(string.Format("\n[NTTEXPORTVRVLIB] TỪ CHỐI: Bản vẽ đang mở là '{0}' (chỉ khóa cứng chạy trên Drawing1)!\n", docFile));
                return 0;
            }

            Directory.CreateDirectory(targetDir1);
            if (!string.IsNullOrEmpty(targetDir2)) Directory.CreateDirectory(targetDir2);

            Database db = doc.Database;
            System.Text.StringBuilder report = new System.Text.StringBuilder();
            int exported = 0;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                // 1. Gom tất cả Text/MText làm nhãn nhận diện cho các Dynamic Block *U*
                List<Tuple<Point3d, string>> labels = new List<Tuple<Point3d, string>>();
                foreach (ObjectId id in ms)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    Entity e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    DBText dt = e as DBText;
                    if (dt != null && !string.IsNullOrWhiteSpace(dt.TextString))
                        labels.Add(Tuple.Create(dt.Position, dt.TextString.Trim()));
                    MText mt = e as MText;
                    if (mt != null && !string.IsNullOrWhiteSpace(mt.Text))
                        labels.Add(Tuple.Create(mt.Location, mt.Text.Replace("\r", " ").Replace("\n", " ").Trim()));
                }

                // 2. Quét mọi BlockReference trên Drawing1
                HashSet<string> exportedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (ObjectId id in ms)
                {
                    if (!id.IsValid || id.IsErased) continue;
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null) continue;

                    string effName = br.Name ?? "";
                    try
                    {
                        if (br.IsDynamicBlock && !br.DynamicBlockTableRecord.IsNull)
                        {
                            BlockTableRecord dynBtr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                            if (dynBtr != null && !string.IsNullOrEmpty(dynBtr.Name)) effName = dynBtr.Name;
                        }
                    }
                    catch { }

                    Extents3d ext;
                    try { ext = br.GeometricExtents; } catch { continue; }
                    double w = Math.Round(ext.MaxPoint.X - ext.MinPoint.X, 0);
                    double d = Math.Round(ext.MaxPoint.Y - ext.MinPoint.Y, 0);
                    if (w < 100.0 || d < 100.0) continue;
                    Point3d center = new Point3d(0.5 * (ext.MinPoint.X + ext.MaxPoint.X), 0.5 * (ext.MinPoint.Y + ext.MaxPoint.Y), 0.0);

                    // Tìm nhãn gần nhất (trong bán kính 2500mm) nếu tên block là *U* hoặc để làm rõ model
                    string nearLbl = "";
                    double bestDist = 2500.0;
                    for (int li = 0; li < labels.Count; li++)
                    {
                        double dist = labels[li].Item1.DistanceTo(center);
                        if (dist < bestDist)
                        {
                            string txt = labels[li].Item2;
                            if (txt.Length >= 3 && txt.Length <= 40 &&
                                (txt.IndexOf("RX", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 txt.IndexOf("FX", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 txt.IndexOf("VRV", StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                bestDist = dist;
                                nearLbl = txt;
                            }
                        }
                    }

                    string rawModel = (effName.StartsWith("*") || effName.Length < 3) ? nearLbl : effName;
                    if (string.IsNullOrWhiteSpace(rawModel)) rawModel = string.Format("UNIT_{0:0}x{1:0}", w, d);
                    if (rawModel.StartsWith("NTT-VRV4-", StringComparison.OrdinalIgnoreCase)) continue; // Đã có trong VRV IV

                    string up = (rawModel + " " + nearLbl).ToUpperInvariant();
                    bool isIndoor = up.Contains("FXFQ") || up.Contains("FXZQ") || up.Contains("FXCQ") ||
                                    up.Contains("FXHQ") || up.Contains("FXSQ") || up.Contains("FXDQ") ||
                                    up.Contains("FXMQ") || up.Contains("FXAQ") || up.Contains("VRV_IN") ||
                                    up.Contains("IDU") || (center.Y < 16000.0 && d > 900.0);
                    string role = isIndoor ? "IDU" : "ODU";

                    // Chuẩn hóa tên file hợp lệ Windows
                    string cleanModel = Regex.Replace(rawModel, @"^NTT[-_]?|^AC_VRV_IN[-_]?|^VRV[-_]?", "", RegexOptions.IgnoreCase);
                    cleanModel = cleanModel.Replace("~", "-").Replace(" ", "-");
                    cleanModel = Regex.Replace(cleanModel, @"[^A-Za-z0-9\-_]", "");
                    cleanModel = Regex.Replace(cleanModel, @"-{2,}", "-").Trim('-', '_');
                    if (string.IsNullOrEmpty(cleanModel)) cleanModel = isIndoor ? "FXSQ" : "RXYQ";

                    string finalName = string.Format("NTT-VRV-{0}-{1}-{2:0}x{3:0}", role, cleanModel, w, d);
                    if (!exportedNames.Add(finalName)) continue;

                    try
                    {
                        // Nổ tạm 1 bản sao của BlockReference thành các đối tượng 2D nguyên bản, dịch về tâm (0,0) rồi Wblock
                        DBObjectCollection exploded = new DBObjectCollection();
                        br.Explode(exploded);
                        if (exploded.Count == 0) continue;

                        Matrix3d toOrigin = Matrix3d.Displacement(Point3d.Origin - center);
                        Database prevDb = HostApplicationServices.WorkingDatabase;
                        using (Database outDb = new Database(true, true))
                        {
                            HostApplicationServices.WorkingDatabase = outDb;
                            try
                            {
                                using (Transaction oTr = outDb.TransactionManager.StartTransaction())
                                {
                                    BlockTable oBt = (BlockTable)oTr.GetObject(outDb.BlockTableId, OpenMode.ForRead);
                                    BlockTableRecord oMs = (BlockTableRecord)oTr.GetObject(oBt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                                    foreach (DBObject obj in exploded)
                                    {
                                        Entity ent = obj as Entity;
                                        if (ent == null) continue;
                                        try
                                        {
                                            ent.TransformBy(toOrigin);
                                            ent.Layer = "0";
                                            ent.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByLayer, 256);
                                            oMs.AppendEntity(ent);
                                            oTr.AddNewlyCreatedDBObject(ent, true);
                                        }
                                        catch { }
                                    }
                                    oTr.Commit();
                                }
                                string p1 = Path.Combine(targetDir1, finalName + ".dwg");
                                outDb.SaveAs(p1, DwgVersion.AC1027);
                                if (!string.IsNullOrEmpty(targetDir2))
                                    File.Copy(p1, Path.Combine(targetDir2, finalName + ".dwg"), true);
                                exported++;
                                report.AppendLine(string.Format("{0} | {1} | {2:0}x{3:0} | src={4}", role, finalName, w, d, effName));
                            }
                            finally
                            {
                                HostApplicationServices.WorkingDatabase = prevDb;
                            }
                        }
                    }
                    catch (System.Exception ex)
                    {
                        report.AppendLine("ERR " + finalName + ": " + ex.Message);
                    }
                }
                tr.Commit();
            }

            if (!string.IsNullOrEmpty(reportPath))
            {
                try { File.WriteAllText(reportPath, report.ToString(), new System.Text.UTF8Encoding(true)); } catch { }
            }
            ed.WriteMessage(string.Format("\n[NTTEXPORTVRVLIB] Đã quét Drawing1 & xuất thành công {0} Block VRV tiền tố NTT- vào: {1}\n", exported, targetDir1));
            return exported;
        }

        #endregion
    }
}
