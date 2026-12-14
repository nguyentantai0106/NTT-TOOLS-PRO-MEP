using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using TaiAiAddin.Models;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace TaiAiAddin.Services
{
    /// <summary>
    /// Bóc tách khối lượng (BOQ) tôn ống gió theo chuẩn SMACNA / TCVN 5687:2024,
    /// diện tích bảo ôn & đếm số lượng phụ kiện/van/ống mềm từ Metadata XData (NTT_HVAC_DUCT).
    /// Xuất đồng thời bảng CAD Table & file Excel (.csv UTF-8 BOM).
    /// </summary>
    public static class DuctBoqService
    {
        private class SheetMetalBucket
        {
            public string SystemCode;
            public string Shape;
            public double GaugeMm;
            public double StraightAreaM2;
            public double FittingAreaM2;
            public double StraightLenM;
            public double InsulAreaM2;
        }

        private class AccessoryBucket
        {
            public string SystemCode;
            public string PartType;
            public string SizeLabel;
            public int Count;
            public double TotalLenM;
        }

        public static void ExecuteExportDuctBoq()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            PromptKeywordOptions pkoScope = new PromptKeywordOptions("\n[NTT BOQOG] Phạm vi thống kê ống gió SMACNA [T-Toàn bản vẽ/C-Chọn vùng] <T>: ");
            pkoScope.Keywords.Add("T", "T", "T-Toàn bản vẽ");
            pkoScope.Keywords.Add("C", "C", "C-Chọn vùng");
            pkoScope.Keywords.Default = "T";
            pkoScope.AllowNone = true;
            PromptResult prScope = ed.GetKeywords(pkoScope);
            if (prScope.Status == PromptStatus.Cancel) return;
            bool selectManual = prScope.Status == PromptStatus.OK && prScope.StringResult.Equals("C", StringComparison.OrdinalIgnoreCase);

            List<ObjectId> scanIds = new List<ObjectId>();
            if (selectManual)
            {
                TypedValue[] flt = new TypedValue[] { new TypedValue((int)DxfCode.Start, "INSERT") };
                PromptSelectionResult psr = ed.GetSelection(new SelectionFilter(flt));
                if (psr.Status != PromptStatus.OK) return;
                scanIds.AddRange(psr.Value.GetObjectIds());
            }

            Dictionary<string, SheetMetalBucket> sheetMap = new Dictionary<string, SheetMetalBucket>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, AccessoryBucket> accMap = new Dictionary<string, AccessoryBucket>(StringComparer.OrdinalIgnoreCase);
            int totalBlocks = 0;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                if (!selectManual)
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    foreach (ObjectId id in ms)
                    {
                        scanIds.Add(id);
                    }
                }

                for (int i = 0; i < scanIds.Count; i++)
                {
                    BlockReference br = tr.GetObject(scanIds[i], OpenMode.ForRead) as BlockReference;
                    if (br == null) continue;
                    DuctMetadata meta = DuctMetadata.ReadFromEntity(br);
                    if (meta == null) continue;
                    totalBlocks++;

                    bool isStraight = string.Equals(meta.PartType, "STRAIGHT", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(meta.PartType, "RISER", StringComparison.OrdinalIgnoreCase);
                    bool isFlex = string.Equals(meta.PartType, "FLEX", StringComparison.OrdinalIgnoreCase);
                    bool isSheetPart = meta.AreaM2 > 0.0001 && !isFlex;

                    if (isSheetPart)
                    {
                        string key = string.Format("{0}|{1}|{2:0.00}", meta.SystemCode, meta.Shape, meta.GaugeMm);
                        SheetMetalBucket b;
                        if (!sheetMap.TryGetValue(key, out b))
                        {
                            b = new SheetMetalBucket
                            {
                                SystemCode = meta.SystemCode,
                                Shape = meta.Shape,
                                GaugeMm = meta.GaugeMm
                            };
                            sheetMap[key] = b;
                        }

                        if (isStraight)
                        {
                            b.StraightAreaM2 += meta.AreaM2;
                            b.StraightLenM += meta.LengthMm / 1000.0;
                        }
                        else
                        {
                            b.FittingAreaM2 += meta.AreaM2;
                        }
                        b.InsulAreaM2 += meta.InsulAreaM2;
                    }

                    if (!isStraight)
                    {
                        string sizeText = meta.Shape == "ROUND"
                            ? string.Format("Ø{0:0}", meta.W1)
                            : (meta.W2 > 0 && Math.Abs(meta.W2 - meta.W1) > 1.0
                                ? string.Format("{0:0}x{1:0}->{2:0}x{3:0}", meta.W1, meta.H1, meta.W2, meta.H2)
                                : string.Format("{0:0}x{1:0}", meta.W1, meta.H1));

                        string aKey = string.Format("{0}|{1}|{2}", meta.SystemCode, meta.PartType, sizeText);
                        AccessoryBucket ab;
                        if (!accMap.TryGetValue(aKey, out ab))
                        {
                            ab = new AccessoryBucket
                            {
                                SystemCode = meta.SystemCode,
                                PartType = meta.PartType,
                                SizeLabel = sizeText
                            };
                            accMap[aKey] = ab;
                        }
                        ab.Count++;
                        ab.TotalLenM += meta.LengthMm / 1000.0;
                    }
                }
                tr.Commit();
            }

            if (totalBlocks == 0)
            {
                ed.WriteMessage("\n[NTT BOQOG] Không tìm thấy Block ống gió SMACNA nào (XData NTT_HVAC_DUCT) trong phạm vi quét.\n");
                return;
            }

            List<SheetMetalBucket> sheetRows = sheetMap.Values
                .OrderBy(r => r.SystemCode)
                .ThenBy(r => r.Shape)
                .ThenBy(r => r.GaugeMm)
                .ToList();
            List<AccessoryBucket> accRows = accMap.Values
                .OrderBy(r => r.SystemCode)
                .ThenBy(r => r.PartType)
                .ThenBy(r => r.SizeLabel)
                .ToList();

            // 1. Xuất CSV Excel (UTF-8 with BOM)
            string csvPath = ExportCsvFile(doc, sheetRows, accRows);

            // 2. Đặt bảng thống kê CAD Table tại điểm chọn
            PromptPointOptions ppo = new PromptPointOptions("\nChọn vị trí đặt Bảng Thống Kê Khối Lượng Tôn Ống Gió SMACNA trên CAD (ESC để chỉ xuất Excel): ");
            PromptPointResult ppr = ed.GetPoint(ppo);
            if (ppr.Status == PromptStatus.OK)
            {
                Point3d insPt = ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                DrawCadBoqTable(doc, db, insPt, sheetRows, accRows);
            }

            double grandTotalM2 = sheetRows.Sum(r => r.StraightAreaM2 + r.FittingAreaM2 * 1.10);
            double grandInsulM2 = sheetRows.Sum(r => r.InsulAreaM2);
            double grandKg = sheetRows.Sum(r => (r.StraightAreaM2 + r.FittingAreaM2 * 1.10) * r.GaugeMm * 7.85);

            ed.WriteMessage(string.Format(
                "\n[NTT BOQOG] Đã thống kê {0} Block SMACNA | Tổng tôn: {1:0.00} m² ({2:0.0} kg) | Bảo ôn: {3:0.00} m² | Phụ kiện/Van: {4} chủng loại.\n" +
                "[NTT BOQOG] File Excel CSV: {5}\n",
                totalBlocks, grandTotalM2, grandKg, grandInsulM2, accRows.Count, csvPath));
        }

        private static string ExportCsvFile(Document doc, List<SheetMetalBucket> sheetRows, List<AccessoryBucket> accRows)
        {
            string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            try
            {
                if (!string.IsNullOrEmpty(doc.Name) && File.Exists(doc.Name))
                {
                    baseDir = Path.GetDirectoryName(doc.Name);
                }
            }
            catch { }

            string fileName = string.Format("BOQ_OngGio_SMACNA_{0}.csv", DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            string fullPath = Path.Combine(baseDir, fileName);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("BẢNG THỐNG KÊ KHỐI LƯỢNG TÔN ỐNG GIÓ & PHỤ KIỆN CHUẨN SMACNA / TCVN 5687:2024");
            sb.AppendLine("PHẦN 1: KHỐI LƯỢNG TÔN MẠ KẼM & BẢO ÔN");
            sb.AppendLine("Hệ thống,Hình dạng,Độ dày tôn (mm),Chiều dài thẳng (m),Diện tích thẳng (m²),Diện tích phụ kiện x1.10 (m²),Tổng diện tích tôn (m²),Khối lượng tôn (kg),Diện tích bảo ôn (m²)");

            double sumArea = 0.0;
            double sumKg = 0.0;
            double sumInsul = 0.0;

            for (int i = 0; i < sheetRows.Count; i++)
            {
                SheetMetalBucket r = sheetRows[i];
                double fitArea = r.FittingAreaM2 * 1.10;
                double totArea = r.StraightAreaM2 + fitArea;
                double kg = totArea * r.GaugeMm * 7.85;
                sumArea += totArea;
                sumKg += kg;
                sumInsul += r.InsulAreaM2;

                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0},{1},{2:0.00},{3:0.00},{4:0.00},{5:0.00},{6:0.00},{7:0.0},{8:0.00}",
                    r.SystemCode, r.Shape == "ROUND" ? "Tròn xoắn" : "Chữ nhật",
                    r.GaugeMm, r.StraightLenM, r.StraightAreaM2, fitArea, totArea, kg, r.InsulAreaM2));
            }

            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "TỔNG CỘNG,,,,,,{0:0.00},{1:0.0},{2:0.00}", sumArea, sumKg, sumInsul));
            sb.AppendLine();
            sb.AppendLine("PHẦN 2: THỐNG KÊ PHỤ KIỆN, VAN GIÓ & ỐNG MỀM");
            sb.AppendLine("Hệ thống,Chủng loại phụ kiện,Kích thước,Số lượng (Cái),Tổng chiều dài (m)");

            for (int i = 0; i < accRows.Count; i++)
            {
                AccessoryBucket a = accRows[i];
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3},{4:0.00}",
                    a.SystemCode, GetPartDisplayName(a.PartType), a.SizeLabel, a.Count, a.TotalLenM));
            }

            File.WriteAllText(fullPath, sb.ToString(), new UTF8Encoding(true));
            return fullPath;
        }

        private static void DrawCadBoqTable(Document doc, Database db, Point3d insPt, List<SheetMetalBucket> sheetRows, List<AccessoryBucket> accRows)
        {
            using (DocumentLock dl = doc.LockDocument())
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    int totalRows = 3 + sheetRows.Count + 2 + accRows.Count;
                    Table tb = new Table();
                    tb.TableStyle = db.Tablestyle;
                    tb.Position = insPt;
                    tb.SetSize(totalRows, 7);
                    tb.SetRowHeight(350.0);
                    tb.SetColumnWidth(1600.0);
                    tb.Columns[0].Width = 900.0;
                    tb.Columns[1].Width = 1700.0;
                    tb.Columns[2].Width = 1200.0;
                    tb.Columns[3].Width = 1400.0;
                    tb.Columns[4].Width = 1400.0;
                    tb.Columns[5].Width = 1400.0;
                    tb.Columns[6].Width = 1400.0;
                    tb.Layer = DuctBlockLibraryService.LayerText;

                    tb.Cells[0, 0].TextString = "BẢNG TỔNG HỢP KHỐI LƯỢNG ỐNG GIÓ SMACNA & PHỤ KIỆN (NTT TOOLS)";
                    tb.Cells[0, 0].TextHeight = 200.0;

                    string[] hdr1 = new string[] { "Hệ", "Dạng ống", "Tôn (mm)", "Thẳng (m²)", "Phụ kiện (m²)", "Tổng tôn (m²)", "Bảo ôn (m²)" };
                    for (int c = 0; c < hdr1.Length; c++)
                    {
                        tb.Cells[1, c].TextString = hdr1[c];
                        tb.Cells[1, c].TextHeight = 140.0;
                    }

                    int rIdx = 2;
                    double sumM2 = 0.0;
                    double sumIns = 0.0;
                    for (int i = 0; i < sheetRows.Count; i++)
                    {
                        SheetMetalBucket r = sheetRows[i];
                        double fit = r.FittingAreaM2 * 1.10;
                        double tot = r.StraightAreaM2 + fit;
                        sumM2 += tot;
                        sumIns += r.InsulAreaM2;

                        SetRow(tb, rIdx++, new string[]
                        {
                            r.SystemCode,
                            r.Shape == "ROUND" ? "Tròn xoắn" : "Chữ nhật",
                            string.Format("{0:0.00}", r.GaugeMm),
                            string.Format("{0:0.00}", r.StraightAreaM2),
                            string.Format("{0:0.00}", fit),
                            string.Format("{0:0.00}", tot),
                            string.Format("{0:0.00}", r.InsulAreaM2)
                        });
                    }

                    SetRow(tb, rIdx++, new string[]
                    {
                        "TỔNG", "", "", "", "",
                        string.Format("{0:0.00} m²", sumM2),
                        string.Format("{0:0.00} m²", sumIns)
                    });

                    // Phần 2: Phụ kiện & Van
                    tb.MergeCells(CellRange.Create(tb, rIdx, 0, rIdx, 6));
                    tb.Cells[rIdx, 0].TextString = "DANH MỤC PHỤ KIỆN, VAN GIÓ & ỐNG MỀM";
                    tb.Cells[rIdx, 0].TextHeight = 150.0;
                    rIdx++;

                    SetRow(tb, rIdx++, new string[] { "Hệ", "Chủng loại", "Kích thước", "SL (Cái)", "Dài (m)", "Ghi chú", "" });

                    for (int i = 0; i < accRows.Count; i++)
                    {
                        AccessoryBucket a = accRows[i];
                        SetRow(tb, rIdx++, new string[]
                        {
                            a.SystemCode,
                            GetPartDisplayName(a.PartType),
                            a.SizeLabel,
                            a.Count.ToString(),
                            a.TotalLenM > 0.01 ? string.Format("{0:0.00}", a.TotalLenM) : "-",
                            "SMACNA", ""
                        });
                    }

                    tb.GenerateLayout();
                    ms.AppendEntity(tb);
                    tr.AddNewlyCreatedDBObject(tb, true);
                    tr.Commit();
                }
            }
        }

        private static void SetRow(Table tb, int row, string[] vals)
        {
            for (int c = 0; c < vals.Length && c < tb.Columns.Count; c++)
            {
                tb.Cells[row, c].TextString = vals[c] ?? "";
                tb.Cells[row, c].TextHeight = 130.0;
                tb.Cells[row, c].Alignment = CellAlignment.MiddleCenter;
            }
        }

        private static string GetPartDisplayName(string partType)
        {
            switch ((partType ?? "").ToUpperInvariant())
            {
                case "ELBOW90": return "Co gió 90°";
                case "ELBOW45": return "Co gió 45°";
                case "VERT_ELBOW90": return "Co đứng 90°";
                case "VERT_ELBOW45": return "Co lơi đứng 45°";
                case "RISER": return "Ống gió trục đứng";
                case "REDUCER": return "Côn thu";
                case "SHOETAP": return "Gót giày rẽ nhánh 45°";
                case "TEE": return "Tê vuông 90°";
                case "WYE": return "Chạc Y 45°";
                case "RECT2ROUND": return "Chuyển vuông-tròn";
                case "OFFSET_Z": return "Co Z vượt dầm";
                case "ENDCAP": return "Nắp bịt đầu ống";
                case "FLEX": return "Ống mềm Flex";
                case "DAMPER_VCD": return "Van gió VCD";
                case "DAMPER_FD": return "Van chặn lửa FD";
                case "DAMPER_MFD": return "Van MFD Motor";
                case "DAMPER_RND": return "Van 1 chiều RND";
                case "CANVAS": return "Cổ bạt nối mềm";
                default: return partType;
            }
        }
    }
}
