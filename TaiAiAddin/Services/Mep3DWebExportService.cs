using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using TaiAiAddin.Models;

namespace TaiAiAddin.Services
{
    public static class Mep3DWebExportService
    {
        public static string BuildSceneJson(Mep3DSceneData scene)
        {
            if (scene == null) scene = new Mep3DSceneData();
            double ox = scene.OriginX;
            double oy = scene.OriginY;
            double inv = 0.001; // mm -> meters

            List<Dictionary<string, object>> items = new List<Dictionary<string, object>>();
            if (scene.Items != null)
            {
                for (int i = 0; i < scene.Items.Count; i++)
                {
                    Mep3DItem it = scene.Items[i];
                    Dictionary<string, object> obj = new Dictionary<string, object>();
                    obj["id"] = it.Id;
                    obj["handle"] = it.EntityHandle ?? "";
                    obj["sys"] = (int)it.System;
                    obj["sysName"] = it.SystemDisplayName;
                    obj["shape"] = (int)it.Shape;
                    obj["sub"] = it.SubType ?? "";
                    obj["layer"] = it.LayerName ?? "";
                    obj["block"] = it.BlockName ?? "";
                    obj["color"] = string.IsNullOrEmpty(it.ColorHex) ? Mep3DItem.GetDefaultSystemColor(it.System) : it.ColorHex;
                    if (!string.IsNullOrEmpty(it.HvacSystemCode)) obj["hsys"] = it.HvacSystemCode;
                    if (!string.IsNullOrEmpty(it.TeeSpecRaw)) obj["teeSpec"] = it.TeeSpecRaw;
                    obj["w"] = Math.Round(it.WidthMm * inv, 4);
                    obj["dep"] = Math.Round((it.DepthMm > 0.1 ? it.DepthMm : it.WidthMm) * inv, 4);
                    obj["h"] = Math.Round(it.HeightMm * inv, 4);
                    obj["d"] = Math.Round(it.DiameterMm * inv, 4);
                    if (it.BranchWidthMm > 1.0) obj["w2"] = Math.Round(it.BranchWidthMm * inv, 4);
                    if (it.EndHeightMm > 1.0) obj["h2"] = Math.Round(it.EndHeightMm * inv, 4);
                    obj["el"] = Math.Round(it.ElevationMm * inv, 3);
                    obj["elMm"] = Math.Round(it.ElevationMm, 1);
                    obj["elTxt"] = it.ElevationDisplay;
                    obj["sizeTxt"] = it.SizeSummary;
                    obj["lenTxt"] = it.LengthDisplay;
                    obj["ladder"] = it.IsLadder;
                    obj["tray"] = it.IsTrayPerforated;
                    obj["flex"] = it.IsFlexible;
                    obj["steel"] = it.IsSteel;
                    obj["wall"] = it.IsWallMounted;
                    obj["matTag"] = it.MaterialTag ?? "";
                    obj["matCol"] = it.MaterialColorHex ?? "";
                    obj["lod"] = (int)it.LodKind;

                    if (it.FootprintPoly != null && it.FootprintPoly.Count >= 3)
                    {
                        List<double[]> polyPts = new List<double[]>();
                        for (int k = 0; k < it.FootprintPoly.Count; k++)
                        {
                            Mep3DPoint fp = it.FootprintPoly[k];
                            polyPts.Add(new double[]
                            {
                                Math.Round((fp.X - ox) * inv, 4),
                                Math.Round((fp.Y - oy) * inv, 4),
                                Math.Round(fp.Z * inv, 4)
                            });
                        }
                        obj["poly"] = polyPts;
                        if (it.OpenPortEdges != null && it.OpenPortEdges.Count > 0)
                            obj["openEdges"] = it.OpenPortEdges;
                        if (it.BranchWidthMm > 1.0)
                            obj["bw"] = Math.Round(it.BranchWidthMm * inv, 4);
                        if (it.LodKind == ElectricalLod300Kind.TrayCross && !string.IsNullOrEmpty(it.CrossWidthsRaw))
                        {
                            string[] cwParts = it.CrossWidthsRaw.Split('|');
                            if (cwParts.Length >= 4)
                            {
                                double cw0, cw1, cw2, cw3;
                                if (double.TryParse(cwParts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out cw0) &&
                                    double.TryParse(cwParts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out cw1) &&
                                    double.TryParse(cwParts[2], NumberStyles.Any, CultureInfo.InvariantCulture, out cw2) &&
                                    double.TryParse(cwParts[3], NumberStyles.Any, CultureInfo.InvariantCulture, out cw3))
                                {
                                    obj["crossW"] = new double[]
                                    {
                                        Math.Round(cw0 * inv, 4),
                                        Math.Round(cw1 * inv, 4),
                                        Math.Round(cw2 * inv, 4),
                                        Math.Round(cw3 * inv, 4)
                                    };
                                }
                            }
                        }
                    }

                    if (it.PathPoints != null && it.PathPoints.Count >= 2)
                    {
                        List<double[]> pts = new List<double[]>();
                        for (int k = 0; k < it.PathPoints.Count; k++)
                        {
                            Mep3DPoint p = it.PathPoints[k];
                            pts.Add(new double[]
                            {
                                Math.Round((p.X - ox) * inv, 4),
                                Math.Round((p.Y - oy) * inv, 4),
                                Math.Round(p.Z * inv, 4)
                            });
                        }
                        obj["pts"] = pts;
                    }
                    if (it.Center != null)
                    {
                        obj["center"] = new double[]
                        {
                            Math.Round((it.Center.X - ox) * inv, 4),
                            Math.Round((it.Center.Y - oy) * inv, 4),
                            Math.Round(it.Center.Z * inv, 4)
                        };
                        obj["rot"] = Math.Round(it.RotationRad, 4);
                        if (it.ScaleY < 0.0) obj["sy"] = -1;
                    }
                    if (Math.Abs(it.RollDeg) > 0.1) obj["rollDeg"] = Math.Round(it.RollDeg, 1);
                    List<Lod300Part> lodParts = null;
                    if (it.Shape == Mep3DShapeType.Lod300Assembly && it.LodKind != ElectricalLod300Kind.None)
                    {
                        double ceilMm = scene.Settings != null ? scene.Settings.CeilingHeightMm : 3600.0;
                        lodParts = ElectricalLod300MeshBuilder.BuildParts(it, ceilMm);
                    }
                    else if (it.System == Mep3DSystem.HvacDuct && it.Center != null && !string.IsNullOrEmpty(it.BlockName))
                    {
                        lodParts = HvacLod300MeshBuilder.BuildPartsByBlockName(it.BlockName);
                    }
                    else if ((it.System == Mep3DSystem.PlumbingSupply || it.System == Mep3DSystem.PlumbingDrain) &&
                             it.Center != null && !string.IsNullOrEmpty(it.BlockName))
                    {
                        lodParts = PlumbingService.BuildLod400PreviewPartsByBlockName(it.BlockName);
                    }
                    if (lodParts != null && lodParts.Count > 0)
                    {
                        List<Dictionary<string, object>> pList = new List<Dictionary<string, object>>();
                        for (int pIdx = 0; pIdx < lodParts.Count; pIdx++)
                        {
                            Lod300Part lp = lodParts[pIdx];
                            Dictionary<string, object> pd = new Dictionary<string, object>();
                            pd["t"] = (int)lp.Type;
                            pd["c"] = lp.ColorHex ?? "#CBD5E1";
                            pd["em"] = lp.IsEmissive;
                            pd["x"] = Math.Round(lp.LocalX, 4);
                            pd["y"] = Math.Round(lp.LocalY, 4);
                            pd["z"] = Math.Round(lp.LocalZ, 4);
                            if (lp.Type == Lod300PrimType.Box)
                            {
                                pd["sx"] = Math.Round(lp.SizeX, 4);
                                pd["sy"] = Math.Round(lp.SizeY, 4);
                                pd["sz"] = Math.Round(lp.SizeZ, 4);
                            }
                            else if (lp.Type == Lod300PrimType.TorusXY)
                            {
                                pd["R"] = Math.Round(lp.SizeX, 4);
                                pd["a0"] = Math.Round(lp.SizeY, 4);
                                pd["arc"] = Math.Round(lp.SizeZ, 4);
                                pd["r"] = Math.Round(lp.Radius, 4);
                            }
                            else
                            {
                                pd["ex"] = Math.Round(lp.EndX, 4);
                                pd["ey"] = Math.Round(lp.EndY, 4);
                                pd["ez"] = Math.Round(lp.EndZ, 4);
                                pd["r"] = Math.Round(lp.Radius, 4);
                            }
                            pList.Add(pd);
                        }
                        obj["parts"] = pList;
                    }
                    items.Add(obj);
                }
            }

            List<double[]> arch = new List<double[]>();
            if (scene.ArchLines != null)
            {
                int limit = Math.Min(scene.ArchLines.Count, 5500);
                for (int i = 0; i < limit; i++)
                {
                    Mep3DSegment s = scene.ArchLines[i];
                    arch.Add(new double[]
                    {
                        Math.Round((s.Start.X - ox) * inv, 3),
                        Math.Round((s.Start.Y - oy) * inv, 3),
                        Math.Round((s.End.X - ox) * inv, 3),
                        Math.Round((s.End.Y - oy) * inv, 3)
                    });
                }
            }

            List<Dictionary<string, object>> clashes = new List<Dictionary<string, object>>();
            if (scene.Clashes != null)
            {
                for (int i = 0; i < scene.Clashes.Count; i++)
                {
                    Mep3DClash c = scene.Clashes[i];
                    Dictionary<string, object> co = new Dictionary<string, object>();
                    co["idx"] = c.Index;
                    co["pair"] = c.SystemPair;
                    co["text"] = c.Summary;
                    co["cadX"] = Math.Round(c.Location != null ? c.Location.X : 0.0, 1);
                    co["cadY"] = Math.Round(c.Location != null ? c.Location.Y : 0.0, 1);
                    co["pos"] = new double[]
                    {
                        Math.Round(((c.Location != null ? c.Location.X : ox) - ox) * inv, 3),
                        Math.Round(((c.Location != null ? c.Location.Y : oy) - oy) * inv, 3),
                        Math.Round((c.Location != null ? c.Location.Z : 3000.0) * inv, 3)
                    };
                    clashes.Add(co);
                }
            }

            Dictionary<string, object> root = new Dictionary<string, object>();
            root["drawing"] = scene.DrawingName ?? "NTT BIM 3D MEP";
            root["ceiling"] = Math.Round((scene.Settings != null ? scene.Settings.CeilingHeightMm : 3600.0) * inv, 3);
            root["spanX"] = Math.Round(Math.Max(6000.0, scene.MaxX - scene.MinX) * inv, 2);
            root["spanY"] = Math.Round(Math.Max(6000.0, scene.MaxY - scene.MinY) * inv, 2);
            root["originX"] = Math.Round(ox, 1);
            root["originY"] = Math.Round(oy, 1);
            root["items"] = items;
            root["arch"] = arch;
            root["clashes"] = clashes;

            // Đồng bộ 2 chiều cài đặt Máng cáp LIVE từ Palette Add-in sang BIM 3D Studio
            CableTrayParams actTmc = CableTrayService.GetCurrentTmcSettings();
            if (actTmc != null)
            {
                double actElMm = 3200.0;
                if (!string.IsNullOrEmpty(actTmc.ElevationText))
                    CableTrayService.TryParseElevationMm(actTmc.ElevationText, out actElMm);
                Dictionary<string, object> tmcCfg = new Dictionary<string, object>();
                tmcCfg["type"] = actTmc.Type == CableTrayType.Ladder ? "Ladder" : (actTmc.Type == CableTrayType.Tray ? "Perforated" : "Trunking");
                tmcCfg["w"] = Math.Round(actTmc.WidthMm, 0);
                tmcCfg["h"] = Math.Round(actTmc.HeightMm, 0);
                tmcCfg["elMm"] = Math.Round(actElMm, 0);
                tmcCfg["insertSupports"] = actTmc.InsertSupports;
                tmcCfg["supportSpacingM"] = Math.Round(actTmc.SupportSpacingM > 0.1 ? actTmc.SupportSpacingM : 1.5, 2);
                tmcCfg["material"] = (int)actTmc.Material;
                tmcCfg["fittingStyle"] = (int)actTmc.RiserStyle;
                root["tmcSettings"] = tmcCfg;
            }

            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            return ser.Serialize(root);
        }

        public static string ExportAndOpenWebGL(Mep3DSceneData scene)
        {
            if (scene == null) return null;
            string dir = Path.Combine(Path.GetTempPath(), "NTT_MEP_3D_Viewer");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string safeName = string.IsNullOrWhiteSpace(scene.DrawingName) ? "MEP_Model" : Path.GetFileNameWithoutExtension(scene.DrawingName);
            foreach (char c in Path.GetInvalidFileNameChars()) safeName = safeName.Replace(c, '_');
            string htmlPath = Path.Combine(dir, string.Format("NTT_BIM_3D_{0}.html", safeName));
            string jsonData = BuildSceneJson(scene);
            File.WriteAllText(htmlPath, BuildStudioHtml(scene.DrawingName ?? "NTT BIM 3D Studio", jsonData, false), new UTF8Encoding(true));
            try { Process.Start(new ProcessStartInfo { FileName = htmlPath, UseShellExecute = true }); } catch { }
            return htmlPath;
        }

        public static string BuildStudioHtml(string title, string embeddedJsonOrNull, bool isLiveCadConnected)
        {
            StringBuilder sb = new StringBuilder(49152);
            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html lang=\"vi\" translate=\"no\" class=\"notranslate\">");
            sb.AppendLine("<head>");
            sb.AppendLine("<meta charset=\"UTF-8\"/>");
            sb.AppendLine("<meta name=\"google\" content=\"notranslate\"/>");
            sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\"/>");
            sb.AppendLine("<title>NTT TOOLS PRO — BIM 3D MEP STUDIO</title>");
            sb.AppendLine("<style>");
            sb.AppendLine(":root{--chrome:#f3f5f8;--ribbon:#fafbfc;--border:#d0d7de;--border-dark:#b8c2cc;--text:#1e293b;--muted:#64748b;--hover:#e5f1fb;--active-bg:#d6e9fa;--active-bd:#2b7cd3;--accent:#0284c7;--orange:#f97316;--vp-bg:#ffffff;}");
            sb.AppendLine("body.dark{--chrome:#000000;--ribbon:#0a0a0a;--border:#1e1e1e;--border-dark:#2a2a2a;--text:#ffffff;--muted:#a0a0a0;--hover:#141414;--active-bg:#071c26;--active-bd:#00e5ff;--accent:#00e5ff;--orange:#38bdf8;--vp-bg:#000000;}");
            sb.AppendLine("body.dark .app-ico{background:linear-gradient(135deg,#00e5ff 0%,#3b82f6 38%,#a855f7 72%,#f59e0b 100%);color:#000;box-shadow:0 0 10px rgba(0,229,255,0.55);}");
            sb.AppendLine("body.dark .rbtn:hover,body.dark .rsm:hover,body.dark .qbtn:hover,body.dark .prop-btn:hover,body.dark .vp-act:hover{background:#141414;border-color:#00e5ff;box-shadow:0 0 10px rgba(0,229,255,0.45),inset 0 0 6px rgba(59,130,246,0.22);}");
            sb.AppendLine("body.dark .rbtn.active,body.dark .rsm.active,body.dark .sb-btn.on{background:rgba(0,229,255,0.12);border-color:#00e5ff;color:#00e5ff;box-shadow:0 0 10px rgba(0,229,255,0.35),inset 0 0 6px rgba(59,130,246,0.18);}");
            sb.AppendLine("body.dark .rtab.active{background:#0a0a0a;border-top:2px solid #00e5ff;color:#00e5ff;box-shadow:0 -2px 10px rgba(0,229,255,0.3);}");
            sb.AppendLine("body.dark .dtab.active{color:#00e5ff;border-bottom-color:#00e5ff;text-shadow:0 0 8px rgba(0,229,255,0.5);}");
            sb.AppendLine("body.dark #vp-pill{background:rgba(10,10,10,0.88);border:1px solid #1e1e1e;color:#e2e8f0;box-shadow:0 0 12px rgba(0,229,255,0.12);}");
            sb.AppendLine("body.dark #dock-right{background:#0a0a0a;border-left:1px solid #1e1e1e;}");
            sb.AppendLine("body.dark .prop-input{background:#000000;border-color:#1e1e1e;color:#ffffff;} body.dark .prop-input:focus{border-color:#00e5ff;box-shadow:0 0 8px rgba(0,229,255,0.35);}");
            sb.AppendLine("*{box-sizing:border-box;margin:0;padding:0;font-family:'Segoe UI',Tahoma,sans-serif;user-select:none;}");
            sb.AppendLine("html,body{width:100%;height:100%;overflow:hidden;background:var(--chrome);color:var(--text);display:flex;flex-direction:column;}");

            // 1. Quick Access Bar
            sb.AppendLine("#qbar{height:28px;background:var(--chrome);border-bottom:1px solid var(--border);display:flex;align-items:center;justify-content:space-between;padding:0 10px;font-size:11.5px;flex-shrink:0;}");
            sb.AppendLine(".qleft{display:flex;align-items:center;gap:6px;} .app-ico{display:inline-flex;align-items:center;gap:4px;background:#080c14;border:1px solid #00e5ff;color:#00e5ff;font-weight:800;font-size:10px;padding:1px 6px;border-radius:4px;}");
            sb.AppendLine(".qbtn{background:transparent;border:1px solid transparent;border-radius:3px;padding:2px 6px;font-size:11px;color:var(--text);cursor:pointer;} .qbtn:hover{background:var(--hover);border-color:var(--border);}");
            sb.AppendLine(".qtitle{font-weight:600;color:var(--text);font-size:11.5px;}");
            sb.AppendLine("#txtSearch{height:20px;width:190px;border:1px solid var(--border);border-radius:10px;padding:0 9px;font-size:11px;background:var(--vp-bg);color:var(--text);outline:none;}");
            sb.AppendLine("#txtSearch:focus{border-color:var(--active-bd);}");

            // 2. Ribbon Tabs
            sb.AppendLine("#rtabs{height:26px;background:var(--chrome);border-bottom:1px solid var(--border);display:flex;align-items:flex-end;padding:0 8px;gap:2px;flex-shrink:0;}");
            sb.AppendLine(".rtab{padding:4px 12px 5px;font-size:11.5px;color:var(--text);cursor:pointer;border:1px solid transparent;border-bottom:none;border-radius:3px 3px 0 0;background:transparent;}");
            sb.AppendLine(".rtab:hover{background:var(--hover);} .rtab.active{background:var(--ribbon);border-color:var(--border);font-weight:600;position:relative;top:1px;padding-bottom:6px;}");

            // 3. Ribbon Panels
            sb.AppendLine("#rbody{height:76px;background:var(--ribbon);border-bottom:1px solid var(--border-dark);display:flex;align-items:stretch;padding:3px 6px;gap:0;overflow-x:auto;flex-shrink:0;}");
            sb.AppendLine(".rpanel{display:flex;flex-direction:column;justify-content:space-between;padding:2px 8px 1px;border-right:1px solid var(--border);flex-shrink:0;}");
            sb.AppendLine(".rp-btns{display:flex;align-items:center;gap:3px;flex:1;}");
            sb.AppendLine(".rp-title{font-size:9.5px;color:var(--muted);text-align:center;line-height:1.1;margin-top:2px;}");
            sb.AppendLine(".rbtn{display:flex;flex-direction:column;align-items:center;justify-content:center;min-width:48px;height:54px;padding:3px 6px;border:1px solid transparent;border-radius:4px;background:transparent;color:var(--text);cursor:pointer;gap:2px;position:relative;}");
            sb.AppendLine(".rbtn:hover{background:var(--hover);border-color:var(--active-bd);} .rbtn.active{background:var(--active-bg);border-color:var(--active-bd);}");
            sb.AppendLine(".rbtn .ico{font-size:18px;line-height:1;} .rbtn .lbl{font-size:10px;line-height:1.15;text-align:center;white-space:nowrap;}");
            sb.AppendLine(".rcol{display:flex;flex-direction:column;gap:2px;}");
            sb.AppendLine(".rsm{display:flex;align-items:center;gap:4px;height:17px;padding:0 6px;border:1px solid transparent;border-radius:3px;background:transparent;color:var(--text);font-size:10.5px;cursor:pointer;white-space:nowrap;}");
            sb.AppendLine(".rsm:hover{background:var(--hover);border-color:var(--active-bd);} .rsm.active{background:var(--active-bg);border-color:var(--active-bd);font-weight:600;}");
            sb.AppendLine(".rbadge{position:absolute;top:1px;right:1px;background:var(--orange);color:#fff;font-size:8.5px;font-weight:800;padding:0 4px;border-radius:8px;font-family:Consolas,monospace;}");

            // 4. Main Workspace (Viewport + Right Dockable Properties)
            sb.AppendLine("#main{flex:1;display:flex;min-height:0;position:relative;}");
            sb.AppendLine("#vp-col{flex:1;display:flex;flex-direction:column;min-width:0;position:relative;}");
            sb.AppendLine("#vp-hdr{height:21px;background:var(--chrome);border-bottom:1px solid var(--border);display:flex;align-items:center;justify-content:space-between;padding:0 8px;font-size:11px;color:var(--text);flex-shrink:0;}");
            sb.AppendLine("#vp-host{flex:1;position:relative;overflow:hidden;background:var(--vp-bg);}");
            sb.AppendLine("#vp-canvas-wrap{position:absolute;inset:0;}");

            // Top-left dark viewport status banner (giống hệt ảnh mẫu!)
            sb.AppendLine("#vp-pill{position:absolute;top:6px;left:8px;background:rgba(15,23,42,0.86);color:#e2e8f0;font-family:Consolas,monospace;font-size:10.5px;padding:3px 9px;border-radius:3px;z-index:12;pointer-events:none;border:1px solid rgba(148,163,184,0.3);}");
            sb.AppendLine("#measure-hud{position:absolute;top:34px;left:8px;background:rgba(255,247,237,0.96);color:#c2410c;border:1px solid #fb923c;font-family:Consolas,monospace;font-size:11.5px;font-weight:700;padding:4px 10px;border-radius:4px;z-index:15;display:none;}");

            // Bottom-left floating CAD Live buttons (giống hệt ảnh mẫu!)
            sb.AppendLine("#vp-bottom-left{position:absolute;bottom:8px;left:8px;display:flex;align-items:center;gap:6px;z-index:14;}");
            sb.AppendLine(".vp-act{height:24px;padding:0 10px;border-radius:3px;font-size:10.5px;font-weight:700;cursor:pointer;border:1px solid var(--border-dark);background:#ffffff;color:#1e293b;box-shadow:0 1px 3px rgba(0,0,0,0.12);}");
            sb.AppendLine("body.dark .vp-act{background:#0a0a0a;color:#ffffff;border-color:#1e1e1e;} .vp-act:hover{border-color:var(--active-bd);color:var(--accent);}");
            sb.AppendLine(".vp-act.orange{background:#f97316;border-color:#ea580c;color:#ffffff;} .vp-act.orange:hover{background:#ea580c;color:#ffffff;}");

            // ViewCube 3D top-right inside viewport
            sb.AppendLine("#viewcube-wrap{position:absolute;top:6px;right:8px;width:152px;height:166px;z-index:16;}");
            sb.AppendLine("#vc-canvas{width:152px;height:152px;display:block;cursor:grab;} #vc-canvas:active{cursor:grabbing;}");
            sb.AppendLine(".vc-mini{position:absolute;top:2px;width:22px;height:22px;padding:0;display:flex;align-items:center;justify-content:center;border-radius:4px;font-size:11px;background:var(--ribbon);border:1px solid var(--border);color:var(--text);cursor:pointer;opacity:0.88;}");
            sb.AppendLine(".vc-mini:hover{opacity:1;border-color:var(--active-bd);color:var(--accent);}");
            sb.AppendLine("#vc-label{position:absolute;bottom:0;left:50%;transform:translateX(-50%);font-size:9.5px;font-weight:700;color:var(--accent);background:var(--ribbon);border:1px solid var(--border);border-radius:4px;padding:1px 6px;white-space:nowrap;opacity:0;transition:opacity .15s;pointer-events:none;}");

            // Right Dockable Properties Panel
            sb.AppendLine("#dock-right{width:268px;background:var(--ribbon);border-left:1px solid var(--border-dark);display:flex;flex-direction:column;flex-shrink:0;transition:width .16s;}");
            sb.AppendLine("#dock-right.collapsed{width:28px;} #dock-right.collapsed .dock-body,#dock-right.collapsed .dock-tabs{display:none;}");
            sb.AppendLine(".dock-hdr{height:21px;background:var(--chrome);border-bottom:1px solid var(--border);display:flex;align-items:center;justify-content:space-between;padding:0 6px;font-size:11px;font-weight:600;}");
            sb.AppendLine(".dock-tabs{display:flex;border-bottom:1px solid var(--border);background:var(--chrome);}");
            sb.AppendLine(".dtab{flex:1;text-align:center;padding:5px 2px;font-size:10.5px;cursor:pointer;border-bottom:2px solid transparent;color:var(--muted);font-weight:600;}");
            sb.AppendLine(".dtab.active{color:var(--accent);border-bottom-color:var(--accent);background:var(--ribbon);}");
            sb.AppendLine(".dock-body{flex:1;overflow-y:auto;padding:8px 10px;font-size:11px;}");
            sb.AppendLine(".kv{display:flex;justify-content:space-between;padding:4px 0;border-bottom:1px solid var(--border);gap:6px;}");
            sb.AppendLine(".kv span:first-child{color:var(--muted);} .kv span:last-child{font-family:Consolas,monospace;font-weight:600;color:var(--text);text-align:right;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;max-width:155px;}");
            sb.AppendLine(".sec-hd{font-size:10px;font-weight:800;color:var(--accent);margin:8px 0 5px;text-transform:uppercase;letter-spacing:.4px;}");
            sb.AppendLine(".sys-row{display:flex;align-items:center;justify-content:space-between;padding:4px 0;border-bottom:1px solid rgba(148,163,184,0.25);}");
            sb.AppendLine(".sys-row label{display:flex;align-items:center;gap:6px;cursor:pointer;} .dot{width:10px;height:10px;border-radius:2px;border:1px solid rgba(0,0,0,0.2);display:inline-block;}");
            sb.AppendLine(".cnt{font-family:Consolas,monospace;font-size:10.5px;color:var(--muted);}");
            sb.AppendLine(".prop-input{width:100%;height:26px;border:1px solid var(--border-dark);border-radius:4px;padding:0 7px;font-family:Consolas,monospace;font-size:11.5px;background:var(--vp-bg);color:var(--text);}");
            sb.AppendLine(".prop-btn{height:26px;padding:0 9px;border:1px solid var(--border-dark);border-radius:4px;background:var(--chrome);color:var(--text);font-size:11px;font-weight:600;cursor:pointer;}");
            sb.AppendLine(".prop-btn:hover{background:var(--hover);border-color:var(--active-bd);color:var(--accent);}");
            sb.AppendLine(".prop-btn.prim{background:#0284c7;border-color:#0369a1;color:#fff;} .prop-btn.prim:hover{background:#0369a1;color:#fff;}");
            sb.AppendLine(".clash-item{padding:6px;margin-bottom:5px;border:1px solid rgba(239,68,68,0.45);background:rgba(239,68,68,0.09);border-radius:4px;cursor:pointer;font-size:10.5px;line-height:1.35;}");
            sb.AppendLine(".clash-item:hover{background:rgba(239,68,68,0.2);}");

            // 5. Bottom Model Tab + Command Line + CAD Status Bar
            sb.AppendLine("#model-bar{height:22px;background:var(--chrome);border-top:1px solid var(--border);display:flex;align-items:center;padding:0 6px;gap:2px;flex-shrink:0;}");
            sb.AppendLine(".mtab{padding:2px 10px;font-size:10.5px;border:1px solid transparent;border-top:none;cursor:pointer;color:var(--muted);}");
            sb.AppendLine(".mtab.active{background:var(--vp-bg);color:var(--text);font-weight:700;border-color:var(--border);border-radius:0 0 3px 3px;}");
            sb.AppendLine("#cmdline{height:44px;background:var(--vp-bg);border-top:1px solid var(--border);display:flex;flex-direction:column;flex-shrink:0;}");
            sb.AppendLine("#cmd-log{flex:1;overflow:hidden;padding:2px 8px;font-family:Consolas,monospace;font-size:10.5px;color:var(--muted);white-space:nowrap;text-overflow:ellipsis;}");
            sb.AppendLine("#cmd-row{height:22px;border-top:1px solid var(--border);display:flex;align-items:center;padding:0 8px;gap:6px;background:var(--chrome);}");
            sb.AppendLine("#cmd-in{flex:1;height:18px;border:none;background:transparent;color:var(--text);font-family:Consolas,monospace;font-size:11px;outline:none;}");
            sb.AppendLine("#statusbar{height:24px;background:var(--chrome);border-top:1px solid var(--border-dark);display:flex;align-items:center;justify-content:space-between;padding:0 8px;font-size:10.5px;flex-shrink:0;}");
            sb.AppendLine(".sb-grp{display:flex;align-items:center;gap:4px;}");
            sb.AppendLine(".sb-coord{font-family:Consolas,monospace;font-size:10.5px;min-width:210px;color:var(--text);}");
            sb.AppendLine(".sb-btn{height:18px;padding:0 7px;border:1px solid var(--border);border-radius:2px;background:var(--ribbon);color:var(--text);font-size:10px;font-weight:600;cursor:pointer;}");
            sb.AppendLine(".sb-btn.on{background:#dbeafe;border-color:#2563eb;color:#1d4ed8;} body.dark .sb-btn.on{background:#1e3a5f;border-color:#38bdf8;color:#38bdf8;}");
            sb.AppendLine(".sb-live{display:inline-flex;align-items:center;gap:4px;font-family:Consolas,monospace;font-size:10px;padding:0 6px;}");
            sb.AppendLine(".led{width:7px;height:7px;border-radius:50%;background:#16a34a;display:inline-block;} .led.off{background:#94a3b8;}");
            sb.AppendLine("</style>");
            sb.AppendLine("</head>");
            sb.AppendLine("<body translate=\"no\">");

            // === 1. QUICK ACCESS BAR ===
            sb.AppendLine("<div id=\"qbar\">");
            sb.AppendLine("  <div class=\"qleft\">");
            string logoUri = CadHelper.GetEmbeddedLogoDataUri();
            string logoImg = string.IsNullOrEmpty(logoUri) ? "" : ("<img src=\"" + logoUri + "\" style=\"height:14px;width:14px;object-fit:contain;vertical-align:middle;\"/>");
            sb.AppendLine("    <span class=\"app-ico\">" + logoImg + "3D</span>");
            if (isLiveCadConnected)
            {
                sb.AppendLine("    <button class=\"qbtn\" onclick=\"refreshFromCad()\" title=\"Đồng bộ mới nhất từ AutoCAD\">🔄 Reload</button>");
                sb.AppendLine("    <button class=\"qbtn\" onclick=\"undoInCad()\" title=\"Hoàn tác AutoCAD (Ctrl+Z)\">↩ Undo</button>");
                sb.AppendLine("    <button class=\"qbtn\" onclick=\"redoInCad()\" title=\"Làm lại AutoCAD (Ctrl+Y)\">↪ Redo</button>");
            }
            sb.AppendLine("    <button class=\"qbtn\" onclick=\"fitAll(true)\" title=\"Thu phóng toàn cảnh\">🎯 Fit</button>");
            sb.AppendLine("    <button class=\"qbtn\" onclick=\"capturePng()\" title=\"Chụp ảnh HD PNG\">📸 Chụp HD</button>");
            sb.AppendLine("    <button class=\"qbtn\" onclick=\"toggleDock()\" title=\"Bật/Tắt Panel Thuộc tính bên phải\">📋 Palette</button>");
            sb.AppendLine("  </div>");
            sb.AppendLine("  <div class=\"qtitle\" id=\"hdrTitle\">NTT TOOLS PRO — BIM 3D MEP STUDIO (LOD400)</div>");
            sb.AppendLine("  <div class=\"qleft\">");
            sb.AppendLine("    <input id=\"txtSearch\" type=\"text\" placeholder=\"Tìm Layer / Block / Handle...\"/>");
            sb.AppendLine("    <button class=\"qbtn\" id=\"btnTheme\" onclick=\"toggleTheme()\">🌙 Nền Tối</button>");
            sb.AppendLine("  </div>");
            sb.AppendLine("</div>");

            // === 2. RIBBON TABS ===
            sb.AppendLine("<div id=\"rtabs\">");
            sb.AppendLine("  <div class=\"rtab active\" data-tab=\"home\" onclick=\"switchRibbon('home')\">Home</div>");
            sb.AppendLine("  <div class=\"rtab\" data-tab=\"elec\" onclick=\"switchRibbon('elec')\">Điện</div>");
            sb.AppendLine("  <div class=\"rtab\" data-tab=\"hvac\" onclick=\"switchRibbon('hvac')\">HVAC</div>");
            sb.AppendLine("  <div class=\"rtab\" data-tab=\"plumb\" onclick=\"switchRibbon('plumb')\">Nước</div>");
            sb.AppendLine("  <div class=\"rtab\" data-tab=\"pccc\" onclick=\"switchRibbon('pccc')\">PCCC</div>");
            sb.AppendLine("  <div class=\"rtab\" data-tab=\"arch\" onclick=\"switchRibbon('arch')\">Kiến trúc</div>");
            sb.AppendLine("  <div class=\"rtab\" data-tab=\"clash\" onclick=\"switchRibbon('clash')\">3D &amp; Clash</div>");
            sb.AppendLine("</div>");

            // === 3. RIBBON BODY (MỌI NÚT ĐỀU CHẠY THẬT 100%) ===
            sb.AppendLine("<div id=\"rbody\"></div>");

            // === 4. MAIN WORKSPACE ===
            sb.AppendLine("<div id=\"main\">");
            sb.AppendLine("  <div id=\"vp-col\">");
            sb.AppendLine("    <div id=\"vp-hdr\"><span>▾ Viewport — <span id=\"hdrSub\" style=\"color:var(--muted);\">Đang tải...</span></span><span id=\"vp-style-lbl\" style=\"font-family:Consolas,monospace;color:var(--accent);\">Realistic PBR</span></div>");
            sb.AppendLine("    <div id=\"vp-host\">");
            sb.AppendLine("      <div id=\"vp-canvas-wrap\"></div>");
            sb.AppendLine("      <div id=\"vp-pill\">3D SOLID VIEW [PERSP] (Kéo Trái: Orbit | Click: Chọn | Đúp: Phóng cận | Phải/Giữa: Pan | Cuộn: Zoom)</div>");
            sb.AppendLine("      <div id=\"measure-hud\">📏 Đo 3D: Click điểm 1 trên ống/máng...</div>");
            sb.AppendLine("      <div id=\"tmc-draw-bar\" style=\"display:none;position:absolute;top:40px;left:10px;z-index:25;background:rgba(15,23,42,0.94);border:1px solid #00E5FF;border-radius:8px;padding:7px 10px;color:#F8FAFC;font-size:11px;box-shadow:0 6px 20px rgba(0,0,0,0.45);align-items:center;gap:6px;flex-wrap:wrap;\">");
            sb.AppendLine("        <span style=\"font-weight:700;color:#00E5FF;\">🛠️ VẼ TMC 3D</span>");
            sb.AppendLine("        <select id=\"tmcType\" onchange=\"syncTmcSettingsToCad();rebuildTmcPreview();\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 5px;font-size:11px;\"><option value=\"Trunking\">Máng cáp</option><option value=\"Ladder\">Thang cáp</option><option value=\"Perforated\">Khay đục lỗ</option></select>");
            sb.AppendLine("        <span style=\"color:#94A3B8;\">W:</span><select id=\"tmcW\" onchange=\"clampTmcH('tmcW','tmcH');syncTmcSettingsToCad();rebuildTmcPreview();\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 4px;font-size:11px;\"><option value=\"50\">50</option><option value=\"100\">100</option><option value=\"150\">150</option><option value=\"200\">200</option><option value=\"300\" selected>300</option><option value=\"400\">400</option><option value=\"500\">500</option><option value=\"600\">600</option><option value=\"800\">800</option><option value=\"1000\">1000</option></select>");
            sb.AppendLine("        <span style=\"color:#94A3B8;\">H:</span><select id=\"tmcH\" onchange=\"clampTmcH('tmcW','tmcH');syncTmcSettingsToCad();rebuildTmcPreview();\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 4px;font-size:11px;\"><option value=\"50\">50</option><option value=\"75\">75</option><option value=\"100\" selected>100</option><option value=\"150\">150</option><option value=\"200\">200</option></select>");
            sb.AppendLine("        <span style=\"color:#94A3B8;\">EL:</span><input id=\"tmcEl\" value=\"+3200mm\" onchange=\"onTmcElChanged();syncTmcSettingsToCad();\" style=\"width:72px;background:#0F172A;color:#00E5FF;border:1px solid #334155;border-radius:4px;padding:2px 5px;font-family:Consolas,monospace;font-size:11px;\"/>");
            sb.AppendLine("        <button onclick=\"nudgeTmcDrawEl(-100)\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 6px;cursor:pointer;\">-100</button>");
            sb.AppendLine("        <button onclick=\"nudgeTmcDrawEl(100)\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 6px;cursor:pointer;\">+100</button>");
            sb.AppendLine("        <label style=\"display:inline-flex;align-items:center;gap:3px;color:#00E676;cursor:pointer;font-weight:600;\" title=\"Đồng bộ Bật/Tắt Lồng treo / Giá đỡ với Add-in (Tự tắt khi lật áp tường 90°/270°)\"><input id=\"tmcSup\" type=\"checkbox\" checked onchange=\"syncTmcSettingsToCad()\"/>Giá đỡ</label>");
            sb.AppendLine("        <input id=\"tmcSupSp\" value=\"1.5\" onchange=\"syncTmcSettingsToCad()\" style=\"width:36px;background:#0F172A;color:#00E676;border:1px solid #334155;border-radius:4px;padding:2px 3px;font-family:Consolas,monospace;font-size:11px;text-align:center;\" title=\"Bước giá đỡ (m)\"/>");
            sb.AppendLine("        <select id=\"tmcMat\" onchange=\"syncTmcSettingsToCad()\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 4px;font-size:11px;\" title=\"Vật liệu TMC (đồng bộ Add-in)\"><option value=\"0\">Sơn tĩnh điện</option><option value=\"1\" selected>Tôn mạ kẽm</option><option value=\"2\">Nhúng nóng HDG</option></select>");
            sb.AppendLine("        <select id=\"tmcStyle\" onchange=\"syncTmcSettingsToCad()\" style=\"background:#1E2433;color:#fbbf24;border:1px solid #334155;border-radius:4px;padding:2px 4px;font-size:11px;\" title=\"Kiểu Co/Tê (đồng bộ Add-in)\"><option value=\"0\" selected>Vát 45°</option><option value=\"1\">Vuông 90°</option><option value=\"2\">Bo tròn R150</option></select>");
            sb.AppendLine("        <button id=\"btnTmcOrtho\" onclick=\"toggleTmcOrtho()\" style=\"background:#0284c7;color:#fff;border:1px solid #38bdf8;border-radius:4px;padding:2px 7px;cursor:pointer;font-weight:600;\">Ortho 90°</button>");
            sb.AppendLine("        <button id=\"btnTmcVert\" onclick=\"toggleTmcVertical()\" style=\"background:#334155;color:#F8FAFC;border:1px solid #475569;border-radius:4px;padding:2px 7px;cursor:pointer;font-weight:600;\" title=\"Kéo trục đứng lên/xuống theo trục Z bằng chuột (Phím V)\">↕ Trục đứng (V)</button>");
            sb.AppendLine("        <button id=\"btnTmcRot\" onclick=\"rotateTmcVert90()\" style=\"background:#334155;color:#F8FAFC;border:1px solid #475569;border-radius:4px;padding:2px 7px;cursor:pointer;font-weight:600;\" title=\"Lật thân máng ngang 90° (hoặc xoay trục đứng khi đang bật V) — Phím R\">↻ Lật 0° (R)</button>");
            sb.AppendLine("        <button onclick=\"undoTmcPt()\" style=\"background:#334155;color:#F8FAFC;border:1px solid #475569;border-radius:4px;padding:2px 7px;cursor:pointer;\">↩ Undo</button>");
            sb.AppendLine("        <button onclick=\"commitTmcDraw()\" style=\"background:#16a34a;color:#fff;border:none;border-radius:4px;padding:3px 9px;cursor:pointer;font-weight:700;\">✓ Hoàn tất (Enter)</button>");
            sb.AppendLine("        <button onclick=\"cancelTmcDraw()\" style=\"background:#dc2626;color:#fff;border:none;border-radius:4px;padding:3px 8px;cursor:pointer;font-weight:600;\">✕ Hủy</button>");
            sb.AppendLine("      </div>");
            sb.AppendLine("      <div id=\"duct-draw-bar\" style=\"display:none;position:absolute;top:40px;left:10px;z-index:25;background:rgba(15,23,42,0.94);border:1px solid #38bdf8;border-radius:8px;padding:7px 10px;color:#F8FAFC;font-size:11px;box-shadow:0 6px 20px rgba(0,0,0,0.45);align-items:center;gap:6px;flex-wrap:wrap;\">");
            sb.AppendLine("        <span style=\"font-weight:700;color:#38bdf8;\">🌀 VẼ ỐNG GIÓ 3D</span>");
            sb.AppendLine("        <select id=\"ductKind\" onchange=\"onDuctKindChanged();rebuildDuctPreview();\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 5px;font-size:11px;\"><option value=\"Rect\">Vuông (W×H)</option><option value=\"Round\">Tròn (ØD)</option><option value=\"Flex\">Mềm Flex (ØD)</option></select>");
            sb.AppendLine("        <select id=\"ductSys\" onchange=\"rebuildDuctPreview()\" style=\"background:#1E2433;color:#00E5FF;border:1px solid #334155;border-radius:4px;padding:2px 5px;font-size:11px;font-weight:700;\"><option value=\"SA\">SA (Cấp)</option><option value=\"RA\">RA (Hồi)</option><option value=\"FA\">FA (Tươi)</option><option value=\"EA\">EA (Thải)</option><option value=\"SEA\">SEA (Khói)</option></select>");
            sb.AppendLine("        <span id=\"ductRectWrap\" style=\"display:inline-flex;align-items:center;gap:4px;\"><span style=\"color:#94A3B8;\">W:</span><select id=\"ductW\" onchange=\"rebuildDuctPreview()\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 4px;font-size:11px;\"><option value=\"200\">200</option><option value=\"250\">250</option><option value=\"300\">300</option><option value=\"400\" selected>400</option><option value=\"500\">500</option><option value=\"600\">600</option><option value=\"800\">800</option><option value=\"1000\">1000</option></select><span style=\"color:#94A3B8;\">H:</span><select id=\"ductH\" onchange=\"rebuildDuctPreview()\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 4px;font-size:11px;\"><option value=\"150\">150</option><option value=\"200\">200</option><option value=\"250\" selected>250</option><option value=\"300\">300</option><option value=\"350\">350</option><option value=\"400\">400</option></select><select id=\"ductElbowStyle\" style=\"background:#1E2433;color:#38bdf8;border:1px solid #334155;border-radius:4px;padding:2px 4px;font-size:11px;\" title=\"Kiểu Co 90° cho ống gió vuông\"><option value=\"Radius\" selected>Co bo tròn</option><option value=\"SquareVanes\">Co vuông có lá</option></select></span>");
            sb.AppendLine("        <span id=\"ductDiaWrap\" style=\"display:none;align-items:center;gap:4px;\"><span style=\"color:#94A3B8;\">Ø:</span><select id=\"ductD\" onchange=\"rebuildDuctPreview()\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 4px;font-size:11px;\"><option value=\"100\">100</option><option value=\"125\">125</option><option value=\"150\">150</option><option value=\"200\" selected>200</option><option value=\"250\">250</option><option value=\"300\">300</option><option value=\"350\">350</option><option value=\"400\">400</option></select></span>");
            sb.AppendLine("        <span style=\"color:#94A3B8;\">EL:</span><input id=\"ductEl\" value=\"+3000mm\" onchange=\"onDuctElChanged()\" style=\"width:72px;background:#0F172A;color:#00E5FF;border:1px solid #334155;border-radius:4px;padding:2px 5px;font-family:Consolas,monospace;font-size:11px;\"/>");
            sb.AppendLine("        <button onclick=\"nudgeDuctDrawEl(-100)\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 6px;cursor:pointer;\">-100</button>");
            sb.AppendLine("        <button onclick=\"nudgeDuctDrawEl(100)\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 6px;cursor:pointer;\">+100</button>");
            sb.AppendLine("        <button id=\"btnDuctOrtho\" onclick=\"toggleDuctOrtho()\" style=\"background:#0284c7;color:#fff;border:1px solid #38bdf8;border-radius:4px;padding:2px 7px;cursor:pointer;font-weight:600;\">Ortho 90°</button>");
            sb.AppendLine("        <button id=\"btnDuctVert\" onclick=\"toggleDuctVertical()\" style=\"background:#334155;color:#F8FAFC;border:1px solid #475569;border-radius:4px;padding:2px 7px;cursor:pointer;font-weight:600;\" title=\"Kéo trục đứng ống gió theo trục Z (Phím V)\">↕ Trục đứng (V)</button>");
            sb.AppendLine("        <button onclick=\"undoDuctPt()\" style=\"background:#334155;color:#F8FAFC;border:1px solid #475569;border-radius:4px;padding:2px 7px;cursor:pointer;\">↩ Undo</button>");
            sb.AppendLine("        <button onclick=\"commitDuctDraw()\" style=\"background:#16a34a;color:#fff;border:none;border-radius:4px;padding:3px 9px;cursor:pointer;font-weight:700;\">✓ Hoàn tất (Enter)</button>");
            sb.AppendLine("        <button onclick=\"cancelDuctDraw()\" style=\"background:#dc2626;color:#fff;border:none;border-radius:4px;padding:3px 8px;cursor:pointer;font-weight:600;\">✕ Hủy</button>");
            sb.AppendLine("      </div>");
            sb.AppendLine("      <div id=\"conduit-draw-bar\" style=\"display:none;position:absolute;top:40px;left:10px;z-index:25;background:rgba(15,23,42,0.94);border:1px solid #facc15;border-radius:8px;padding:7px 10px;color:#F8FAFC;font-size:11px;box-shadow:0 6px 20px rgba(0,0,0,0.45);align-items:center;gap:6px;flex-wrap:wrap;\">");
            sb.AppendLine("        <span style=\"font-weight:700;color:#facc15;\">🔌 VẼ ỐNG ĐIỆN 3D</span>");
            sb.AppendLine("        <select id=\"conduitType\" onchange=\"rebuildConduitPreview()\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 5px;font-size:11px;\"><option value=\"PvcRigid\">Ống cứng uPVC</option><option value=\"PvcFlex\">Ruột gà uPVC (3D tự do)</option><option value=\"SteelEmt\">Ống thép EMT/IMC</option><option value=\"SteelFmc\">Ruột gà lõi thép FMC (3D)</option></select>");
            sb.AppendLine("        <span style=\"color:#94A3B8;\">Ø:</span><select id=\"conduitD\" onchange=\"rebuildConduitPreview()\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 4px;font-size:11px;\"><option value=\"16\">D16</option><option value=\"20\" selected>D20</option><option value=\"25\">D25</option><option value=\"32\">D32</option><option value=\"40\">D40</option><option value=\"50\">D50</option></select>");
            sb.AppendLine("        <span style=\"color:#94A3B8;\">EL:</span><input id=\"conduitEl\" value=\"+3200mm\" onchange=\"onConduitElChanged()\" style=\"width:72px;background:#0F172A;color:#facc15;border:1px solid #334155;border-radius:4px;padding:2px 5px;font-family:Consolas,monospace;font-size:11px;\"/>");
            sb.AppendLine("        <button onclick=\"nudgeConduitDrawEl(-100)\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 6px;cursor:pointer;\">-100</button>");
            sb.AppendLine("        <button onclick=\"nudgeConduitDrawEl(100)\" style=\"background:#1E2433;color:#F8FAFC;border:1px solid #334155;border-radius:4px;padding:2px 6px;cursor:pointer;\">+100</button>");
            sb.AppendLine("        <button id=\"btnConduitOrtho\" onclick=\"toggleConduitOrtho()\" style=\"background:#0284c7;color:#fff;border:1px solid #38bdf8;border-radius:4px;padding:2px 7px;cursor:pointer;font-weight:600;\">Ortho 90°</button>");
            sb.AppendLine("        <button id=\"btnConduitVert\" onclick=\"toggleConduitVertical()\" style=\"background:#334155;color:#F8FAFC;border:1px solid #475569;border-radius:4px;padding:2px 7px;cursor:pointer;font-weight:600;\" title=\"Kéo trục đứng ống điện theo trục Z (Phím V)\">↕ Trục đứng (V)</button>");
            sb.AppendLine("        <button onclick=\"undoConduitPt()\" style=\"background:#334155;color:#F8FAFC;border:1px solid #475569;border-radius:4px;padding:2px 7px;cursor:pointer;\">↩ Undo</button>");
            sb.AppendLine("        <button onclick=\"commitConduitDraw()\" style=\"background:#16a34a;color:#fff;border:none;border-radius:4px;padding:3px 9px;cursor:pointer;font-weight:700;\">✓ Hoàn tất (Enter)</button>");
            sb.AppendLine("        <button onclick=\"cancelConduitDraw()\" style=\"background:#dc2626;color:#fff;border:none;border-radius:4px;padding:3px 8px;cursor:pointer;font-weight:600;\">✕ Hủy</button>");
            sb.AppendLine("      </div>");
            sb.AppendLine("      <div id=\"tmc-len-badge\" style=\"display:none;position:fixed;pointer-events:none;z-index:30;background:rgba(15,23,42,0.92);color:#00E5FF;border:1px solid #00E5FF;border-radius:4px;padding:2px 7px;font-family:Consolas,monospace;font-size:11px;white-space:nowrap;\"></div>");

            // Khối ViewCube 3D đa chiều Tiếng Việt chuẩn AutoCAD
            sb.AppendLine("      <div id=\"viewcube-wrap\">");
            sb.AppendLine("        <button class=\"vc-mini\" style=\"left:2px;\" title=\"Góc nhìn chuẩn (Home ISO)\" onclick=\"fitAll(true)\">🏠</button>");
            sb.AppendLine("        <button class=\"vc-mini\" style=\"right:26px;\" title=\"Xoay trái 90°\" onclick=\"rotateView90(-1)\">↺</button>");
            sb.AppendLine("        <button class=\"vc-mini\" style=\"right:2px;\" title=\"Xoay phải 90°\" onclick=\"rotateView90(1)\">↻</button>");
            sb.AppendLine("        <canvas id=\"vc-canvas\"></canvas>");
            sb.AppendLine("        <div id=\"vc-label\"></div>");
            sb.AppendLine("      </div>");

            // Nút nổi dưới trái giống hệt ảnh mẫu!
            sb.AppendLine("      <div id=\"vp-bottom-left\">");
            if (isLiveCadConnected)
            {
                sb.AppendLine("        <button class=\"vp-act\" onclick=\"syncViewToCad()\" title=\"Phóng vùng nhìn 3D hiện tại sang Viewport AutoCAD\">VIEW -&gt; AUTOCAD</button>");
                sb.AppendLine("        <button class=\"vp-act orange\" id=\"btnFloatReload\" onclick=\"refreshFromCad()\" title=\"Kéo lại toàn bộ đối tượng mới nhất từ AutoCAD\">RELOAD AUTOCAD (0)</button>");
            }
            sb.AppendLine("      </div>");
            sb.AppendLine("    </div>");
            sb.AppendLine("  </div>");

            // Right Dockable Properties / Layers / Clash Panel
            sb.AppendLine("  <div id=\"dock-right\">");
            sb.AppendLine("    <div class=\"dock-hdr\"><span id=\"dockTitle\">Thuộc tính &amp; Hệ MEP</span><button class=\"qbtn\" style=\"padding:0 4px;\" onclick=\"toggleDock()\" title=\"Thu gọn/Mở rộng\">»</button></div>");
            sb.AppendLine("    <div class=\"dock-tabs\">");
            sb.AppendLine("      <div class=\"dtab active\" id=\"dtProp\" onclick=\"switchDockTab('prop')\">Thuộc tính</div>");
            sb.AppendLine("      <div class=\"dtab\" id=\"dtLayer\" onclick=\"switchDockTab('layer')\">Hệ &amp; Layer</div>");
            sb.AppendLine("      <div class=\"dtab\" id=\"dtClash\" onclick=\"switchDockTab('clash')\">Va chạm (0)</div>");
            sb.AppendLine("    </div>");
            sb.AppendLine("    <div class=\"dock-body\" id=\"paneProp\">");
            sb.AppendLine("      <div id=\"propEmpty\" style=\"color:var(--muted);line-height:1.45;\">Chưa chọn đối tượng nào.<br/>• <b>Click trái</b> lên ống/máng/tủ điện để xem thông số &amp; chỉnh Cao độ.<br/>• <b>Double-Click</b> để bay cận cảnh soi chi tiết LOD400.</div>");
            sb.AppendLine("      <div id=\"propFilled\" style=\"display:none;\">");
            sb.AppendLine("        <div style=\"font-weight:700;font-size:12px;color:var(--accent);margin-bottom:6px;\" id=\"inspTitle\"></div>");
            sb.AppendLine("        <div id=\"inspBody\"></div>");
            if (isLiveCadConnected)
            {
                sb.AppendLine("        <div class=\"sec-hd\">Chỉnh sửa 3D &amp; Push AutoCAD</div>");
                sb.AppendLine("        <div style=\"display:flex;gap:4px;margin-bottom:5px;\"><input class=\"prop-input\" id=\"txtInspElev\" value=\"+3200mm\"/><button class=\"prop-btn prim\" onclick=\"saveElevToCad()\">Push EL</button></div>");
                sb.AppendLine("        <div style=\"display:grid;grid-template-columns:repeat(3,1fr);gap:4px;margin-bottom:6px;\">");
                sb.AppendLine("          <button class=\"prop-btn\" onclick=\"nudgeElev(100)\">⬆ +100</button>");
                sb.AppendLine("          <button class=\"prop-btn\" onclick=\"nudgeElev(-100)\">⬇ -100</button>");
                sb.AppendLine("          <button class=\"prop-btn\" onclick=\"rotateSelectedInCad(90)\" title=\"Xoay 90° (Ở góc nhìn mặt đứng trên thanh máng sẽ tự động lật mặt cắt 90°)\">↻ 90°</button>");
                sb.AppendLine("          <button class=\"prop-btn prim\" id=\"btnMove3D\" onclick=\"toggleMoveMode()\" title=\"Lệnh M: Di chuyển 3D theo 3 trục X/Y/Z hoặc gõ khoảng cách mm (Phím M)\">✥ Move [M]</button>");
                sb.AppendLine("          <button class=\"prop-btn\" onclick=\"rollSelectedInCad(90)\" title=\"Lật mặt cắt máng/trunking 90° quanh trục thân (Ngửa lên / Áp tường / Úp xuống)\">⟳ Lật 90°</button>");
                sb.AppendLine("          <button class=\"prop-btn\" onclick=\"toggleWallMountInCad()\" title=\"Dựng đứng 90° (Gắn tường — 2D mặt đỉnh hộp) / Hạ ngang (Gắn trần)\">↕ Đứng</button>");
                sb.AppendLine("          <button class=\"prop-btn prim\" style=\"grid-column:span 3;background:#d97706;border-color:#f59e0b;\" onclick=\"startWallConnect()\" title=\"Phím N: Chọn máng 1 -> bấm N -> click máng 2 áp tường để tự nối Tê đứng (giữa thân) hoặc Co vuông áp tường (góc L)\">🔗 Nối Tê / Co áp tường [N]</button>");
                sb.AppendLine("          <button class=\"prop-btn\" style=\"grid-column:span 3;color:#ef4444;border-color:rgba(239,68,68,0.45);\" onclick=\"deleteSelectedInCad()\" title=\"Xóa đối tượng này trên AutoCAD (Phím Delete, Ctrl+Z hoàn tác)\">🗑️ Xóa đối tượng (Del)</button>");
                sb.AppendLine("        </div>");
                sb.AppendLine("        <button class=\"prop-btn\" style=\"width:100%;\" onclick=\"zoomSelectedInCad()\">🎯 Zoom &amp; Chọn trên AutoCAD</button>");
                sb.AppendLine("        <div id=\"panelConnectBox\" style=\"display:none;margin-top:8px;padding-top:6px;border-top:1px dashed var(--border-dark);\">");
                sb.AppendLine("          <div class=\"sec-hd\" style=\"margin-top:0;color:#0ea5e9;\">⚡ Nối Tủ Điện → Máng Chính</div>");
                sb.AppendLine("          <select id=\"selPanelEntry\" class=\"prop-input\" style=\"margin-bottom:4px;\"><option value=\"top\">⬇ Vào ĐỈNH tủ</option><option value=\"bottom\">⬆ Vào ĐÁY tủ (sát tường)</option></select>");
                sb.AppendLine("          <div style=\"display:grid;grid-template-columns:1.3fr 1fr 0.85fr;gap:4px;margin-bottom:5px;\">");
                sb.AppendLine("            <select id=\"selPanelTrayType\" class=\"prop-input\" style=\"padding:0 3px;\"><option value=\"Trunking\">Máng</option><option value=\"Ladder\">Thang</option><option value=\"Perforated\">Khay</option></select>");
                sb.AppendLine("            <select id=\"selPanelTrayW\" onchange=\"clampTmcH('selPanelTrayW','selPanelTrayH');\" class=\"prop-input\" style=\"padding:0 3px;\"><option value=\"50\">50</option><option value=\"100\">100</option><option value=\"150\">150</option><option value=\"200\" selected>200</option><option value=\"300\">300</option><option value=\"400\">400</option><option value=\"500\">500</option></select>");
                sb.AppendLine("            <select id=\"selPanelTrayH\" onchange=\"clampTmcH('selPanelTrayW','selPanelTrayH');\" class=\"prop-input\" style=\"padding:0 3px;\"><option value=\"50\">H50</option><option value=\"75\">H75</option><option value=\"100\" selected>H100</option><option value=\"150\">H150</option></select>");
                sb.AppendLine("          </div>");
                sb.AppendLine("          <button class=\"prop-btn prim\" id=\"btnPanelConnect\" style=\"width:100%;\" onclick=\"startPanelConnect()\">⚡ Nối Tủ → Máng (Click Máng chính)</button>");
                sb.AppendLine("        </div>");
                sb.AppendLine("        <div id=\"hvacConnectBox\" style=\"display:none;margin-top:8px;padding-top:6px;border-top:1px dashed var(--border-dark);\">");
                sb.AppendLine("          <div class=\"sec-hd\" style=\"margin-top:0;color:#06b6d4;\">🌀 Nối FCU / Miệng Gió → Ống Chính</div>");
                sb.AppendLine("          <div style=\"display:grid;grid-template-columns:1.4fr 1fr;gap:4px;margin-bottom:5px;\">");
                sb.AppendLine("            <select id=\"selHvacConnKind\" class=\"prop-input\" style=\"padding:0 3px;\"><option value=\"Flex\">Ống mềm Flex</option><option value=\"Round\">Ống tròn Ø</option><option value=\"Rect\">Ống vuông</option></select>");
                sb.AppendLine("            <select id=\"selHvacConnDia\" class=\"prop-input\" style=\"padding:0 3px;\"><option value=\"150\">Ø150</option><option value=\"200\" selected>Ø200</option><option value=\"250\">Ø250</option><option value=\"300\">Ø300</option></select>");
                sb.AppendLine("          </div>");
                sb.AppendLine("          <button class=\"prop-btn prim\" style=\"width:100%;\" onclick=\"startHvacConnect()\">⚡ Nối Thiết Bị → Ống Chính</button>");
                sb.AppendLine("        </div>");
                sb.AppendLine("        <div id=\"conduitConnectBox\" style=\"display:none;margin-top:8px;padding-top:6px;border-top:1px dashed var(--border-dark);\">");
                sb.AppendLine("          <div class=\"sec-hd\" style=\"margin-top:0;color:#eab308;\">🔌 Nối Ống Điện → Máng / Ống Chính</div>");
                sb.AppendLine("          <div style=\"display:grid;grid-template-columns:1.5fr 1fr;gap:4px;margin-bottom:5px;\">");
                sb.AppendLine("            <select id=\"selConduitConnType\" class=\"prop-input\" style=\"padding:0 3px;\"><option value=\"PvcRigid\">uPVC cứng</option><option value=\"PvcFlex\">Ruột gà uPVC</option><option value=\"SteelEmt\">Thép EMT</option><option value=\"SteelFmc\">Ruột gà FMC</option></select>");
                sb.AppendLine("            <select id=\"selConduitConnD\" class=\"prop-input\" style=\"padding:0 3px;\"><option value=\"16\">D16</option><option value=\"20\" selected>D20</option><option value=\"25\">D25</option><option value=\"32\">D32</option></select>");
                sb.AppendLine("          </div>");
                sb.AppendLine("          <button class=\"prop-btn prim\" style=\"width:100%;\" onclick=\"startConduitConnect()\">🔌 Nối Ống Điện → Máng/Ống</button>");
                sb.AppendLine("        </div>");
            }
            sb.AppendLine("      </div>");
            sb.AppendLine("    </div>");
            sb.AppendLine("    <div class=\"dock-body\" id=\"paneLayer\" style=\"display:none;\">");
            sb.AppendLine("      <div class=\"sec-hd\" style=\"margin-top:0;\">Bộ lọc 5 Hệ MEP &amp; LOD400</div>");
            sb.AppendLine("      <div id=\"sys-toggles\"></div>");
            sb.AppendLine("      <div class=\"sec-hd\">Cắt mặt cắt &amp; Độ nổi ống</div>");
            sb.AppendLine("      <div style=\"margin-bottom:8px;\"><div style=\"display:flex;justify-content:space-between;\"><span>✂️ Cắt cao độ Z</span><span class=\"cnt\" id=\"lblClipZ\">Tắt</span></div><input type=\"range\" id=\"rngClipZ\" min=\"0.2\" max=\"6.0\" step=\"0.05\" value=\"6.0\" style=\"width:100%;accent-color:#0284c7;\"/></div>");
            sb.AppendLine("      <div><div style=\"display:flex;justify-content:space-between;\"><span>🔎 Phóng nổi ống nhỏ</span><span class=\"cnt\" id=\"lblPipeScale\">1.0× (1:1)</span></div><input type=\"range\" id=\"rngPipeScale\" min=\"1.0\" max=\"2.2\" step=\"0.1\" value=\"1.0\" style=\"width:100%;accent-color:#0284c7;\"/></div>");
            sb.AppendLine("    </div>");
            sb.AppendLine("    <div class=\"dock-body\" id=\"paneClash\" style=\"display:none;\">");
            sb.AppendLine("      <div style=\"color:var(--muted);margin-bottom:6px;font-size:10.5px;\">Click 1 dòng để Camera bay tới điểm đụng &amp; Zoom AutoCAD:</div>");
            sb.AppendLine("      <div id=\"clash-list\"></div>");
            sb.AppendLine("    </div>");
            sb.AppendLine("  </div>");
            sb.AppendLine("</div>");

            // === 5. MODEL TAB + COMMAND LINE + CAD STATUS BAR ===
            sb.AppendLine("<div id=\"model-bar\"><div class=\"mtab active\">Model</div><div class=\"mtab\" onclick=\"switchDockTab('clash')\">Clash Report</div></div>");
            sb.AppendLine("<div id=\"cmdline\">");
            sb.AppendLine("  <div id=\"cmd-log\">[NTT BIM 3D] Sẵn sàng. Gõ lệnh nhanh: RELOAD, ISO, TOP, FRONT, FIT, ORTHO, PERSP, MEASURE, CLASH, DARK, LIGHT...</div>");
            sb.AppendLine("  <div id=\"cmd-row\"><span style=\"font-weight:700;font-size:10.5px;color:var(--accent);\">Command:</span><input id=\"cmd-in\" type=\"text\" placeholder=\"Nhập lệnh rồi bấm Enter (VD: TOP, ORTHO, RELOAD, EL +3.40)...\"/></div>");
            sb.AppendLine("</div>");
            sb.AppendLine("<div id=\"statusbar\">");
            sb.AppendLine("  <div class=\"sb-grp\">");
            sb.AppendLine("    <span class=\"sb-coord\" id=\"sbCoord\">X 0.00   Y 0.00   Z 0.00</span>");
            sb.AppendLine("    <button class=\"sb-btn\" id=\"sbOrtho\" onclick=\"toggleProjection()\">PERSP</button>");
            sb.AppendLine("    <button class=\"sb-btn on\" id=\"sbGrid\" onclick=\"toggleGrid()\">GRID</button>");
            sb.AppendLine("    <button class=\"sb-btn on\" id=\"sbEdges\" onclick=\"toggleEdges()\">EDGES</button>");
            sb.AppendLine("    <button class=\"sb-btn on\" id=\"sbLid\" onclick=\"toggleLid()\">NẮP TMC</button>");
            sb.AppendLine("    <button class=\"sb-btn on\" id=\"sbOrbit\">3D ORBIT</button>");
            sb.AppendLine("    <button class=\"sb-btn on\" id=\"sbZoom\" onclick=\"cycleZoomSpeed()\" title=\"Tốc độ lăn chuột Zoom (bấm để đổi 1.5x / 3x / 5x / 8x)\">ZOOM 3x</button>");
            sb.AppendLine("    <span class=\"sb-live\"><span class=\"led" + (isLiveCadConnected ? "" : " off") + "\" id=\"sbLed\"></span><span id=\"sbConn\">" + (isLiveCadConnected ? "CONNECT ACAD" : "OFFLINE HTML") + "</span></span>");
            sb.AppendLine("  </div>");
            sb.AppendLine("  <div class=\"sb-grp\"><span class=\"cnt\" id=\"sbFps\">60.0 FPS</span></div>");
            sb.AppendLine("</div>");

            sb.AppendLine("<script>");
            sb.AppendLine("window.IS_LIVE_CAD = " + (isLiveCadConnected ? "true" : "false") + ";");
            sb.AppendLine("window.INITIAL_DATA = " + (string.IsNullOrEmpty(embeddedJsonOrNull) ? "null" : embeddedJsonOrNull) + ";");
            sb.AppendLine("</script>");

            sb.AppendLine("<script type=\"importmap\">{\"imports\":{\"three\":\"https://unpkg.com/three@0.160.0/build/three.module.js\",\"three/addons/\":\"https://unpkg.com/three@0.160.0/examples/jsm/\"}}</script>");
            sb.AppendLine("<script type=\"module\">");
            sb.AppendLine("import * as THREE from 'three';");
            sb.AppendLine("import { OrbitControls } from 'three/addons/controls/OrbitControls.js';");
            sb.AppendLine("import { RoomEnvironment } from 'three/addons/environments/RoomEnvironment.js';");

            // Setup Renderer inside #vp-canvas-wrap
            sb.AppendLine("const vpWrap = document.getElementById('vp-canvas-wrap');");
            sb.AppendLine("const scene = new THREE.Scene(); scene.background = new THREE.Color(0x000000);");
            sb.AppendLine("let isOrtho = false;");
            sb.AppendLine("const perspCam = new THREE.PerspectiveCamera(40, 1, 0.03, 1500);");
            sb.AppendLine("const orthoCam = new THREE.OrthographicCamera(-10, 10, 10, -10, -500, 1500);");
            sb.AppendLine("let camera = perspCam;");

            sb.AppendLine("const renderer = new THREE.WebGLRenderer({antialias:true, preserveDrawingBuffer:true, powerPreference:'high-performance'});");
            sb.AppendLine("renderer.setPixelRatio(Math.min(devicePixelRatio, 2));");
            sb.AppendLine("renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFSoftShadowMap;");
            sb.AppendLine("renderer.toneMapping = THREE.ACESFilmicToneMapping; renderer.toneMappingExposure = 1.06;");
            sb.AppendLine("renderer.localClippingEnabled = true;");
            sb.AppendLine("vpWrap.appendChild(renderer.domElement);");

            sb.AppendLine("const pmrem = new THREE.PMREMGenerator(renderer);");
            sb.AppendLine("scene.environment = pmrem.fromScene(new RoomEnvironment(), 0.04).texture;");
            sb.AppendLine("const hemiLight = new THREE.HemisphereLight(0xffffff, 0x94a3b8, 1.05); scene.add(hemiLight);");
            sb.AppendLine("const keyLight = new THREE.DirectionalLight(0xffffff, 1.45); keyLight.position.set(18, 28, 20); keyLight.castShadow = true;");
            sb.AppendLine("keyLight.shadow.mapSize.set(2048, 2048); keyLight.shadow.bias = -0.0004; keyLight.shadow.normalBias = 0.02; scene.add(keyLight);");
            sb.AppendLine("const rimLight = new THREE.DirectionalLight(0xbae6fd, 0.55); rimLight.position.set(-20, 14, -18); scene.add(rimLight);");

            sb.AppendLine("const clipPlaneZ = new THREE.Plane(new THREE.Vector3(0, -1, 0), 999); renderer.clippingPlanes = [clipPlaneZ];");
            sb.AppendLine("const zoomSteps = [1.5, 3.2, 5.0, 8.0];");
            sb.AppendLine("let zoomIdx = 1; try{ const sv = parseInt(localStorage.getItem('ntt_3d_zoom_idx')||'1',10); if(!isNaN(sv) && sv>=0 && sv<zoomSteps.length) zoomIdx=sv; }catch(e){}");
            sb.AppendLine("function applyControlsZoom(){ if(!controls) return; controls.zoomSpeed = zoomSteps[zoomIdx]; controls.zoomToCursor = true; const b=document.getElementById('sbZoom'); if(b){ const v=zoomSteps[zoomIdx]; b.textContent='ZOOM '+(v===3.2?'3':v)+'x'; } }");
            sb.AppendLine("window.cycleZoomSpeed = () => { zoomIdx = (zoomIdx + 1) % zoomSteps.length; try{ localStorage.setItem('ntt_3d_zoom_idx', String(zoomIdx)); }catch(e){} applyControlsZoom(); logCmd('Tốc độ lăn chuột Zoom: ' + zoomSteps[zoomIdx] + 'x'); };");
            sb.AppendLine("let controls = new OrbitControls(camera, renderer.domElement); controls.enableDamping = true; controls.dampingFactor = 0.07; controls.maxDistance = 400; applyControlsZoom();");

            sb.AppendLine("function resizeViewport(){");
            sb.AppendLine("  const w = Math.max(100, vpWrap.clientWidth), h = Math.max(100, vpWrap.clientHeight);");
            sb.AppendLine("  renderer.setSize(w, h, false); renderer.domElement.style.width = w+'px'; renderer.domElement.style.height = h+'px';");
            sb.AppendLine("  const asp = w / h; perspCam.aspect = asp; perspCam.updateProjectionMatrix();");
            sb.AppendLine("  const dist = Math.max(1.0, camera.position.distanceTo(controls.target)); const halfH = dist * Math.tan(THREE.MathUtils.degToRad(perspCam.fov*0.5));");
            sb.AppendLine("  orthoCam.left = -halfH*asp; orthoCam.right = halfH*asp; orthoCam.top = halfH; orthoCam.bottom = -halfH; orthoCam.updateProjectionMatrix();");
            sb.AppendLine("}");

            sb.AppendLine("let flyAnim = null;");
            sb.AppendLine("function smoothFlyTo(pos, target){ flyAnim = {p0:camera.position.clone(), p1:pos.clone(), t0:controls.target.clone(), t1:target.clone(), a:0}; }");
            sb.AppendLine("function logCmd(msg){ document.getElementById('cmd-log').textContent = '[' + new Date().toLocaleTimeString('vi-VN') + '] ' + msg; }");

            // State
            sb.AppendLine("let DATA = null; let isDark = true; let visualStyle = 'realistic'; let showEdges = true; let showLid = true; let showGrid = true; let pipeScale = 1.0; let autoSyncTimer = null;");
            sb.AppendLine("let rootWorld = new THREE.Group(); scene.add(rootWorld); let gridObj = null;");
            sb.AppendLine("const groups = {}; const hvacGroups = {}; const pickables = []; const edgeLines = []; const lidMeshes = []; const pipeNodes = []; const styleTargets = [];");
            sb.AppendLine("let selectedItem = null; let selectedMesh = null; let savedEmissive = null; let currentRibbon = 'home';");
            sb.AppendLine("const hvacSubDefs = [['SA','SAD Cấp','#00E5FF'],['RA','RAD Hồi','#FF9100'],['FA','FAD Tươi','#00E676'],['EA','EAD Thải','#FF5252'],['SEA','SEAD Khói','#E879F9']];");
            sb.AppendLine("const sysDefs = [[0,'Thang Máng Cáp (TMC)','#94a3b8'],[1,'Ống Điện & Ống Thép','#f97316'],[8,'Tủ Điện & Thiết Bị (LOD400)','#cbd5e1'],[9,'Phụ Kiện Ống (LOD400)','#64748b'],[2,'Ống Gió ĐHKK','#38bdf8'],[3,'Ống Đồng & Nước Ngưng','#d97706'],[4,'Phòng Cháy Chữa Cháy','#dc2626'],[5,'Cấp Nước (CTN)','#2563eb'],[6,'Thoát Nước (CTN)','#10b981'],[7,'Nền Kiến Trúc 2D (Z=0)','#64748b'],[10,'Mặt Trần Tham Chiếu','#38bdf8'],[11,'Điểm Va Chạm (Clash)','#ef4444']];");

            // Dynamic Ribbon Renderer (7 Tabs — mọi nút chạy thật!)
            sb.AppendLine("function renderRibbon(){");
            sb.AppendLine("  const cnt = DATA && DATA.items ? DATA.items.length : 0; const cc = DATA && DATA.clashes ? DATA.clashes.length : 0;");
            sb.AppendLine("  const r = document.getElementById('rbody');");
            sb.AppendLine("  if(currentRibbon === 'home'){");
            sb.AppendLine("    r.innerHTML = `");
            sb.AppendLine("      <div class='rpanel'><div class='rp-btns'>");
            sb.AppendLine("        <button class='rbtn ${isSysOn(0)?'active':''}' onclick='toggleSys(0)'><span class='ico'>🪜</span><span class='lbl'>Tray 3D</span></button>");
            sb.AppendLine("        <button class='rbtn ${isSysOn(1)?'active':''}' onclick='toggleSys(1)'><span class='ico'>⚡</span><span class='lbl'>Ống Điện</span></button>");
            sb.AppendLine("        <button class='rbtn ${isSysOn(8)?'active':''}' onclick='toggleSys(8)'><span class='ico'>🗄️</span><span class='lbl'>Tủ &amp; TB</span></button>");
            sb.AppendLine("        <button class='rbtn ${isSysOn(2)?'active':''}' onclick='toggleSys(2)'><span class='ico'>🌀</span><span class='lbl'>Duct 3D</span></button>");
            sb.AppendLine("        <button class='rbtn ${isSysOn(4)?'active':''}' onclick='toggleSys(4)'><span class='ico'>🔥</span><span class='lbl'>PCCC 3D</span></button>");
            sb.AppendLine("        <button class='rbtn ${isSysOn(5)||isSysOn(6)?'active':''}' onclick='togglePlumb()'><span class='ico'>💧</span><span class='lbl'>Nước 3D</span></button>");
            sb.AppendLine("      </div><div class='rp-title'>3D MEP &amp; BIM</div></div>");
            sb.AppendLine("      <div class='rpanel'><div class='rp-btns'>");
            sb.AppendLine("        <button class='rbtn' onclick='nudgeElev(100)' title='Nâng cao độ đối tượng đang chọn +100mm và lưu AutoCAD'><span class='ico'>⬆️</span><span class='lbl'>Nâng +100</span></button>");
            sb.AppendLine("        <button class='rbtn' onclick='nudgeElev(-100)' title='Hạ cao độ đối tượng đang chọn -100mm và lưu AutoCAD'><span class='ico'>⬇️</span><span class='lbl'>Hạ -100</span></button>");
            sb.AppendLine("        <button class='rbtn' onclick='rotateSelectedInCad(90)' title='Xoay Block đang chọn 90° trên AutoCAD'><span class='ico'>🔄</span><span class='lbl'>Xoay Block</span></button>");
            sb.AppendLine("        <button class='rbtn' onclick='toggleWallMountInCad()' title='Dựng đứng 90° (Gắn tường — 2D mặt đỉnh hộp) / Hạ ngang (Gắn trần)'><span class='ico'>↕️</span><span class='lbl'>Dựng Đứng</span></button>");
            sb.AppendLine("      </div><div class='rp-title'>Modify 3D</div></div>");
            sb.AppendLine("      <div class='rpanel'><div class='rp-btns'>");
            sb.AppendLine("        <button class='rbtn active' onclick='fitAll(true)'><span class='ico'>🌐</span><span class='lbl'>3D Orbit</span></button>");
            sb.AppendLine("        <button class='rbtn' onclick='fitAll(true)'><span class='ico'>⛶</span><span class='lbl'>Extents</span></button>");
            sb.AppendLine("        <button class='rbtn ${isOrtho?'active':''}' onclick='toggleProjection()'><span class='ico'>📐</span><span class='lbl'>${isOrtho?'ORTHO':'PERSP'}</span></button>");
            sb.AppendLine("      </div><div class='rp-title'>3D View</div></div>");
            sb.AppendLine("      <div class='rpanel'><div class='rp-btns'>");
            sb.AppendLine("        <button class='rbtn' onclick='refreshFromCad()'><span class='rbadge'>${cnt}</span><span class='ico'>🔁</span><span class='lbl'>RELOAD CAD</span></button>");
            sb.AppendLine("        <button class='rbtn ${autoSyncTimer?'active':''}' onclick='toggleAutoSync()'><span class='ico'>⚡</span><span class='lbl'>Auto Sync</span></button>");
            sb.AppendLine("        <button class='rbtn' onclick='syncViewToCad()'><span class='ico'>🎯</span><span class='lbl'>View→CAD</span></button>");
            sb.AppendLine("        <button class='rbtn' onclick='saveElevToCad()'><span class='ico'>💾</span><span class='lbl'>Push EL</span></button>");
            sb.AppendLine("      </div><div class='rp-title'>AutoCAD Live</div></div>");
            sb.AppendLine("      <div class='rpanel'><div class='rp-btns'><div class='rcol'>");
            sb.AppendLine("        <button class='rsm ${visualStyle==='realistic'?'active':''}' onclick=\"setVisualStyle('realistic')\">✨ Realistic PBR</button>");
            sb.AppendLine("        <button class='rsm ${visualStyle==='bim'?'active':''}' onclick=\"setVisualStyle('bim')\">🎨 Màu Hệ BIM</button>");
            sb.AppendLine("        <button class='rsm ${visualStyle==='hidden'?'active':''}' onclick=\"setVisualStyle('hidden')\">📐 Hidden Line</button>");
            sb.AppendLine("      </div><div class='rcol'>");
            sb.AppendLine("        <button class='rsm ${visualStyle==='xray'?'active':''}' onclick=\"setVisualStyle('xray')\">👁 X-Ray</button>");
            sb.AppendLine("        <button class='rsm ${showEdges?'active':''}' onclick='toggleEdges()'>✏️ Viền CAD</button>");
            sb.AppendLine("        <button class='rsm ${showLid?'active':''}' onclick='toggleLid()'>📦 Nắp TMC</button>");
            sb.AppendLine("      </div></div><div class='rp-title'>Visual Style</div></div>");
            sb.AppendLine("      <div class='rpanel'><div class='rp-btns'>");
            sb.AppendLine("        <button class='rbtn ${measureMode?'active':''}' onclick='toggleMeasure()'><span class='ico'>📏</span><span class='lbl'>Đo 3D</span></button>");
            sb.AppendLine("        <button class='rbtn' onclick=\"switchDockTab('clash')\"><span class='rbadge' style='background:#dc2626;'>${cc}</span><span class='ico'>⚠️</span><span class='lbl'>Va chạm</span></button>");
            sb.AppendLine("        <button class='rbtn' onclick='capturePng()'><span class='ico'>📸</span><span class='lbl'>Chụp HD</span></button>");
            sb.AppendLine("      </div><div class='rp-title'>BIM Inspect</div></div>`;");
            sb.AppendLine("  } else if(currentRibbon === 'elec'){");
            sb.AppendLine("    r.innerHTML = `<div class='rpanel'><div class='rp-btns'>");
            sb.AppendLine("      <button class='rbtn ${(typeof tmcDraw!==\"undefined\"&&tmcDraw.active)?\"active\":\"\"}' onclick='toggleTmcDraw()' title='Vẽ trực tiếp Thang Máng Cáp trên không gian 3D & đồng bộ 2D AutoCAD (Lệnh: TMC)'><span class='ico'>🛠️</span><span class='lbl'>Vẽ TMC 3D</span></button>");
            sb.AppendLine("      <button class='rbtn ${(typeof conduitDraw!==\"undefined\"&&conduitDraw.active)?\"active\":\"\"}' onclick='toggleConduitDraw()' title='Vẽ trực tiếp Ống Điện (uPVC / Ruột gà / EMT / FMC) trên 3D & đồng bộ 2D AutoCAD (Lệnh: OD)'><span class='ico'>🔌</span><span class='lbl'>Vẽ Ống Điện 3D</span></button>");
            sb.AppendLine("      <button class='rbtn' onclick='isolateSystems([0,1,8,9,7])'><span class='ico'>⚡</span><span class='lbl'>Cô lập Điện</span></button>");
            sb.AppendLine("      <button class='rbtn' onclick='showAllSystems()'><span class='ico'>👁️</span><span class='lbl'>Hiện tất cả</span></button>");
            sb.AppendLine("      <button class='rbtn ${isSysOn(0)?'active':''}' onclick='toggleSys(0)'><span class='ico'>🪜</span><span class='lbl'>Thang Máng</span></button>");
            sb.AppendLine("      <button class='rbtn ${isSysOn(1)?'active':''}' onclick='toggleSys(1)'><span class='ico'>🔌</span><span class='lbl'>Ống Điện</span></button>");
            sb.AppendLine("      <button class='rbtn ${isSysOn(8)?'active':''}' onclick='toggleSys(8)'><span class='ico'>🗄️</span><span class='lbl'>Tủ &amp; Đèn</span></button>");
            sb.AppendLine("      <button class='rbtn ${isSysOn(9)?'active':''}' onclick='toggleSys(9)'><span class='ico'>🔩</span><span class='lbl'>Phụ Kiện</span></button>");
            sb.AppendLine("      <button class='rbtn ${showLid?'active':''}' onclick='toggleLid()'><span class='ico'>📦</span><span class='lbl'>Nắp Trunking</span></button>");
            sb.AppendLine("    </div><div class='rp-title'>Hệ Điện LOD400</div></div>");
            sb.AppendLine("    <div class='rpanel'><div class='rp-btns'>");
            sb.AppendLine("      <button class='rbtn ${pipeScale<=1.05?'active':''}' onclick='applyPipeScale(1.0);renderRibbon()'><span class='ico'>1×</span><span class='lbl'>Chuẩn 1:1</span></button>");
            sb.AppendLine("      <button class='rbtn ${pipeScale>1.3&&pipeScale<1.8?'active':''}' onclick='applyPipeScale(1.5);renderRibbon()'><span class='ico'>1.5×</span><span class='lbl'>Nổi vừa</span></button>");
            sb.AppendLine("      <button class='rbtn ${pipeScale>=1.8?'active':''}' onclick='applyPipeScale(2.0);renderRibbon()'><span class='ico'>2×</span><span class='lbl'>Nổi rõ</span></button>");
            sb.AppendLine("    </div><div class='rp-title'>Phóng nổi ống nhỏ</div></div>`;");
            sb.AppendLine("  } else if(currentRibbon === 'hvac'){");
            sb.AppendLine("    const subBtns = hvacSubDefs.map(h => `<button class='rbtn ${isHvacSubOn(h[0])?'active':''}' onclick=\"toggleHvacSys('${h[0]}')\" title='Bật/Tắt hệ ${h[1]}'><span class='ico' style='display:inline-block;width:16px;height:16px;border-radius:4px;background:${h[2]};border:1px solid rgba(15,23,42,0.35);margin-bottom:2px;'></span><span class='lbl'>${h[1]}</span></button>`).join('');");
            sb.AppendLine("    r.innerHTML = `<div class='rpanel'><div class='rp-btns'><button class='rbtn ${(typeof ductDraw!==\"undefined\"&&ductDraw.active)?\"active\":\"\"}' onclick='toggleDuctDraw()' title='Vẽ trực tiếp Ống Gió Vuông/Tròn/Mềm trên 3D & đồng bộ 2D AutoCAD (Lệnh: OG)'><span class='ico'>🌀</span><span class='lbl'>Vẽ Ống Gió 3D</span></button><button class='rbtn' onclick='isolateSystems([2,3,7])'><span class='ico'>❄️</span><span class='lbl'>Cô lập ĐHKK</span></button><button class='rbtn' onclick='showAllSystems()'><span class='ico'>👁️</span><span class='lbl'>Hiện tất cả</span></button><button class='rbtn ${isSysOn(2)?'active':''}' onclick='toggleSys(2)'><span class='ico'>🌀</span><span class='lbl'>Ống Gió</span></button><button class='rbtn ${isSysOn(3)?'active':''}' onclick='toggleSys(3)'><span class='ico'>🟠</span><span class='lbl'>Ống Đồng</span></button></div><div class='rp-title'>Điều Hòa &amp; Thông Gió</div></div><div class='rpanel'><div class='rp-btns'>${subBtns}</div><div class='rp-title'>Phân Hệ Ống Gió (Màu Hệ)</div></div>`;");
            sb.AppendLine("  } else if(currentRibbon === 'plumb'){");
            sb.AppendLine("    r.innerHTML = `<div class='rpanel'><div class='rp-btns'><button class='rbtn' onclick='isolateSystems([5,6,7])'><span class='ico'>💧</span><span class='lbl'>Cô lập CTN</span></button><button class='rbtn' onclick='showAllSystems()'><span class='ico'>👁️</span><span class='lbl'>Hiện tất cả</span></button><button class='rbtn ${isSysOn(5)?'active':''}' onclick='toggleSys(5)'><span class='ico'>🔵</span><span class='lbl'>Cấp Nước</span></button><button class='rbtn ${isSysOn(6)?'active':''}' onclick='toggleSys(6)'><span class='ico'>🟢</span><span class='lbl'>Thoát Nước</span></button></div><div class='rp-title'>Cấp Thoát Nước</div></div>`;");
            sb.AppendLine("  } else if(currentRibbon === 'pccc'){");
            sb.AppendLine("    r.innerHTML = `<div class='rpanel'><div class='rp-btns'><button class='rbtn' onclick='isolateSystems([4,7])'><span class='ico'>🔥</span><span class='lbl'>Cô lập PCCC</span></button><button class='rbtn' onclick='showAllSystems()'><span class='ico'>👁️</span><span class='lbl'>Hiện tất cả</span></button><button class='rbtn ${isSysOn(4)?'active':''}' onclick='toggleSys(4)'><span class='ico'>🚨</span><span class='lbl'>Ống &amp; Đầu phun</span></button></div><div class='rp-title'>Phòng Cháy Chữa Cháy</div></div>`;");
            sb.AppendLine("  } else if(currentRibbon === 'arch'){");
            sb.AppendLine("    r.innerHTML = `<div class='rpanel'><div class='rp-btns'><button class='rbtn ${isSysOn(7)?'active':''}' onclick='toggleSys(7)'><span class='ico'>📐</span><span class='lbl'>Nền 2D Z=0</span></button><button class='rbtn ${isSysOn(10)?'active':''}' onclick='toggleSys(10)'><span class='ico'>⬜</span><span class='lbl'>Mặt Trần</span></button><button class='rbtn ${showGrid?'active':''}' onclick='toggleGrid()'><span class='ico'>#</span><span class='lbl'>Lưới Grid</span></button><button class='rbtn' onclick=\"switchDockTab('layer')\"><span class='ico'>✂️</span><span class='lbl'>Cắt Trần Z</span></button></div><div class='rp-title'>Kiến Trúc &amp; Tham Chiếu</div></div>`;");
            sb.AppendLine("  } else {");
            sb.AppendLine("    r.innerHTML = `<div class='rpanel'><div class='rp-btns'><button class='rbtn' onclick=\"switchDockTab('clash')\"><span class='rbadge' style='background:#dc2626;'>${cc}</span><span class='ico'>⚠️</span><span class='lbl'>DS Va chạm</span></button><button class='rbtn ${isSysOn(11)?'active':''}' onclick='toggleSys(11)'><span class='ico'>🔴</span><span class='lbl'>Điểm Đỏ</span></button><button class='rbtn ${measureMode?'active':''}' onclick='toggleMeasure()'><span class='ico'>📏</span><span class='lbl'>Đo 3D</span></button><button class='rbtn' onclick='capturePng()'><span class='ico'>📸</span><span class='lbl'>Chụp HD</span></button><button class='rbtn' onclick='toggleTheme()'><span class='ico'>${isDark?'☀️':'🌙'}</span><span class='lbl'>${isDark?'Nền Sáng':'Nền Tối'}</span></button></div><div class='rp-title'>Kiểm Tra Va Chạm &amp; Xuất Báo Cáo</div></div>`;");
            sb.AppendLine("  }");
            sb.AppendLine("}");
            sb.AppendLine("window.switchRibbon = tab => { currentRibbon = tab; document.querySelectorAll('.rtab').forEach(el => el.classList.toggle('active', el.dataset.tab === tab)); renderRibbon(); };");
            sb.AppendLine("window.switchDockTab = tab => { document.getElementById('dock-right').classList.remove('collapsed'); ['prop','layer','clash'].forEach(t => { document.getElementById('dt'+t[0].toUpperCase()+t.slice(1)).classList.toggle('active', t===tab); document.getElementById('pane'+t[0].toUpperCase()+t.slice(1)).style.display = t===tab ? 'block' : 'none'; }); };");
            sb.AppendLine("window.toggleDock = () => { document.getElementById('dock-right').classList.toggle('collapsed'); setTimeout(resizeViewport, 180); };");

            sb.AppendLine("function isSysOn(id){ return groups[id] ? groups[id].visible : true; }");
            sb.AppendLine("function isHvacSubOn(code){ return isSysOn(2) && (hvacGroups[code] ? hvacGroups[code].visible : true); }");
            sb.AppendLine("window.toggleHvacSys = code => { if(!hvacGroups[code]) return; if(!isSysOn(2)){ groups[2].visible = true; const cb = document.querySelector(\"input[data-s='2']\"); if(cb) cb.checked = true; hvacGroups[code].visible = true; } else { hvacGroups[code].visible = !hvacGroups[code].visible; } renderRibbon(); const def = hvacSubDefs.find(x=>x[0]===code); logCmd((hvacGroups[code].visible?'Hiện ':'Ẩn ') + (def ? def[1] : code)); };");
            sb.AppendLine("window.toggleSys = id => { if(!groups[id]) return; groups[id].visible = !groups[id].visible; const cb = document.querySelector(`input[data-s='${id}']`); if(cb) cb.checked = groups[id].visible; renderRibbon(); };");
            sb.AppendLine("window.togglePlumb = () => { const on = !(isSysOn(5)||isSysOn(6)); [5,6].forEach(id => { if(groups[id]) groups[id].visible = on; const cb=document.querySelector(`input[data-s='${id}']`); if(cb) cb.checked=on; }); renderRibbon(); };");
            sb.AppendLine("window.isolateSystems = ids => { sysDefs.forEach(s => { const on = ids.includes(s[0]); if(groups[s[0]]) groups[s[0]].visible = on; const cb=document.querySelector(`input[data-s='${s[0]}']`); if(cb) cb.checked=on; }); renderRibbon(); logCmd('Đã cô lập nhóm hệ đã chọn.'); };");
            sb.AppendLine("window.showAllSystems = () => { sysDefs.forEach(s => { if(groups[s[0]]) groups[s[0]].visible = true; const cb=document.querySelector(`input[data-s='${s[0]}']`); if(cb) cb.checked=true; }); hvacSubDefs.forEach(h => { if(hvacGroups[h[0]]) hvacGroups[h[0]].visible = true; }); renderRibbon(); logCmd('Đã hiển thị lại toàn bộ hệ MEP.'); };");

            // Perspective <-> Orthographic toggle
            sb.AppendLine("window.toggleProjection = () => {");
            sb.AppendLine("  const pos = camera.position.clone(), tgt = controls.target.clone();");
            sb.AppendLine("  isOrtho = !isOrtho; camera = isOrtho ? orthoCam : perspCam;");
            sb.AppendLine("  camera.position.copy(pos); resizeViewport();");
            sb.AppendLine("  controls.dispose(); controls = new OrbitControls(camera, renderer.domElement); controls.enableDamping = true; controls.dampingFactor = 0.07; controls.maxDistance = 400; applyControlsZoom(); controls.target.copy(tgt); controls.update();");
            sb.AppendLine("  document.getElementById('sbOrtho').textContent = isOrtho ? 'ORTHO' : 'PERSP';");
            sb.AppendLine("  document.getElementById('sbOrtho').classList.toggle('on', isOrtho);");
            sb.AppendLine("  document.getElementById('vp-pill').textContent = `3D SOLID VIEW [${isOrtho?'ORTHO':'PERSP'}] (Kéo Trái: Orbit | Click: Chọn | Đúp: Phóng cận | Phải/Giữa: Pan | Cuộn: Zoom)`;");
            sb.AppendLine("  renderRibbon(); logCmd('Chuyển Camera sang chế độ ' + (isOrtho ? 'Trực giao (ORTHO)' : 'Phối cảnh (PERSP)'));");
            sb.AppendLine("};");

            sb.AppendLine("function applyThemeColors(){");
            sb.AppendLine("  document.body.classList.toggle('dark', isDark);");
            sb.AppendLine("  scene.background = new THREE.Color(isDark ? 0x000000 : 0xffffff);");
            sb.AppendLine("  hemiLight.intensity = isDark ? 0.80 : 1.08;");
            sb.AppendLine("  if(gridObj && gridObj.material){ gridObj.material.opacity = isDark ? 0.18 : 0.35; }");
            sb.AppendLine("  document.getElementById('btnTheme').textContent = isDark ? '☀️ Nền Sáng' : '🌙 Nền Tối';");
            sb.AppendLine("  edgeLines.forEach(e => { e.material.color.setHex(isDark ? 0x0f172a : 0x1e293b); e.material.opacity = (visualStyle==='hidden') ? 0.85 : (isDark ? 0.50 : 0.34); });");
            sb.AppendLine("}");

            // Realistic vs BIM material factory (LOD350-400)
            sb.AppendLine("function getHvacMetallicSpec(it){ return {color: (it && it.color) ? it.color : '#00E5FF', metalness:0.42, roughness:0.30}; }");
            sb.AppendLine("function getRealisticSpec(it){");
            sb.AppendLine("  if(it.sys === 0){");
            sb.AppendLine("    if(it.matTag === 'STD') return {color: it.matCol || '#cbd5e1', metalness:0.14, roughness:0.42};");
            sb.AppendLine("    if(it.matTag === 'HDG') return {color:'#94a3b8', metalness:0.62, roughness:0.54};");
            sb.AppendLine("    return {color: it.ladder ? '#bcc7d4' : (it.tray ? '#c4ceda' : '#cfd8e3'), metalness:0.82, roughness:0.25};");
            sb.AppendLine("  }");
            sb.AppendLine("  if(it.sys === 1){ if(it.steel) return {color: it.flex ? '#475569' : '#cbd5e1', metalness: it.flex ? 0.4 : 0.84, roughness: it.flex ? 0.55 : 0.24}; return {color: it.flex ? '#e2e8f0' : '#f1f5f9', metalness:0.06, roughness:0.22}; }");
            sb.AppendLine("  if(it.sys === 2) return getHvacMetallicSpec(it);");
            sb.AppendLine("  if(it.sys === 3) return {color: (it.sub||'').includes('ngưng') ? '#e2e8f0' : '#d97706', metalness:(it.sub||'').includes('ngưng')?0.08:0.86, roughness:0.24};");
            sb.AppendLine("  if(it.sys === 4) return {color:'#dc2626', metalness:0.25, roughness:0.26};");
            sb.AppendLine("  if(it.sys === 5) return {color:'#2563eb', metalness:0.12, roughness:0.28};");
            sb.AppendLine("  if(it.sys === 6) return {color:'#059669', metalness:0.10, roughness:0.32};");
            sb.AppendLine("  return {color: it.color || '#cbd5e1', metalness:0.45, roughness:0.35};");
            sb.AppendLine("}");

            sb.AppendLine("function makeTrackedMat(realSpec, bimHex, isEmissive){");
            sb.AppendLine("  const mat = new THREE.MeshStandardMaterial({color:realSpec.color, metalness:realSpec.metalness, roughness:realSpec.roughness, side:THREE.DoubleSide});");
            sb.AppendLine("  if(isEmissive){ mat.emissive = new THREE.Color(realSpec.color); mat.emissiveIntensity = 0.75; }");
            sb.AppendLine("  styleTargets.push({mat, realSpec, bimHex: bimHex || realSpec.color, isEmissive:!!isEmissive}); return mat;");
            sb.AppendLine("}");
            sb.AppendLine("function addCadEdges(mesh){ const eg=new THREE.EdgesGeometry(mesh.geometry, 26); const line=new THREE.LineSegments(eg, new THREE.LineBasicMaterial({color:0x1e293b, transparent:true, opacity:0.34})); line.visible=showEdges; mesh.add(line); edgeLines.push(line); }");
            sb.AppendLine("function makeStadiumPathRot(cx, cy, L, W, ang){ const p=new THREE.Path(); const r=Math.min(L,W)*0.48, hl=Math.max(0.001, L*0.5-r), cA=Math.cos(ang), sA=Math.sin(ang); const pts=[]; for(let k=0;k<=6;k++){ const a=-Math.PI*0.5+Math.PI*(k/6); pts.push([hl+Math.cos(a)*r, Math.sin(a)*r]); } for(let k=0;k<=6;k++){ const a=Math.PI*0.5+Math.PI*(k/6); pts.push([-hl+Math.cos(a)*r, Math.sin(a)*r]); } pts.forEach((q,i)=>{ const rx=cx+q[0]*cA-q[1]*sA, ry=cy+q[0]*sA+q[1]*cA; if(i===0) p.moveTo(rx,ry); else p.lineTo(rx,ry); }); p.closePath(); return p; }");
            sb.AppendLine("function makeStadiumPath(cx, cy, L, W){ const p=new THREE.Path(); const r=Math.min(L,W)*0.48, hl=Math.max(0.001, L*0.5-r); p.moveTo(cx-hl, cy-r); p.lineTo(cx+hl, cy-r); p.absarc(cx+hl, cy, r, -Math.PI*0.5, Math.PI*0.5, false); p.lineTo(cx-hl, cy+r); p.absarc(-hl+cx, cy, r, Math.PI*0.5, Math.PI*1.5, false); return p; }");
            sb.AppendLine("function makePerforatedPlateGeo(len, wid, depth, lip, holeLen, holeWid, pitch){ const s=new THREE.Shape(); const hL=len*0.5, hW=wid*0.5; s.moveTo(-hL,-hW); s.lineTo(hL,-hW); s.lineTo(hL,hW); s.lineTo(-hL,hW); s.closePath(); const spanW=Math.max(0.02, wid-lip*2), cols=Math.max(1, Math.min(6, Math.floor(wid/0.075))); const effPitch=Math.max(pitch, len/60); for(let x=-hL+0.05; x<=hL-0.05; x+=effPitch){ for(let c=0;c<cols;c++){ const y=(cols===1)?0:(-spanW*0.5+(c+0.5)*(spanW/cols)); if(Math.abs(y)+holeWid*0.5 < hW-0.005 && Math.abs(x)+holeLen*0.5 < hL-0.005) s.holes.push(makeStadiumPath(x, y, holeLen, holeWid)); } } const geo=new THREE.ExtrudeGeometry(s, {depth:depth, bevelEnabled:false, curveSegments:5}); geo.translate(0, 0, -depth*0.5); return geo; }");
            sb.AppendLine("function makeStadiumSlotGeo(sx, sy, sz){ const shape=new THREE.Shape(); const flatAxis = (sy <= sx && sy <= sz) ? 'Y' : ((sz <= sx && sz <= sy) ? 'Z' : 'X'); let L, W, D; if(flatAxis==='Y'){ L=sx; W=sz; D=sy; } else if(flatAxis==='Z'){ L=sy; W=sx; D=sz; } else { L=sy; W=sz; D=sx; } const r=Math.min(L,W)*0.48, hl=Math.max(0.001, L*0.5-r), hw=r; shape.moveTo(-hl, -hw); shape.lineTo(hl, -hw); shape.absarc(hl, 0, r, -Math.PI*0.5, Math.PI*0.5, false); shape.lineTo(-hl, hw); shape.absarc(-hl, 0, r, Math.PI*0.5, Math.PI*1.5, false); const geo=new THREE.ExtrudeGeometry(shape, {depth:D, bevelEnabled:false, curveSegments:8}); geo.translate(0, 0, -D*0.5); if(flatAxis==='Y'){ geo.rotateX(Math.PI*0.5); } else if(flatAxis==='Z'){ geo.rotateZ(Math.PI*0.5); } else { geo.rotateY(Math.PI*0.5); } return geo; }");

            // Swept Hollow Thin-Walled U-Channel C-Flange Builder (Exact Mitered Perpendicular H on 45°/90° Slopes + Optional 90° Roll!)
            sb.AppendLine("function buildSweptProfileGeo(pts3D, profile2D, closed, rollRad, rollCy){");
            sb.AppendLine("  const nPts = pts3D.length, nProf = profile2D.length; if(nPts<2||nProf<2) return null;");
            sb.AppendLine("  let profUse = profile2D;");
            sb.AppendLine("  if(rollRad && Math.abs(rollRad)>0.001){ const cR=Math.cos(rollRad), sR=Math.sin(rollRad), cy=rollCy||0; profUse=profile2D.map(pt=>{ const u=pt[0], v=pt[1]-cy; return [u*cR - v*sR, cy + u*sR + v*cR]; }); }");
            sb.AppendLine("  const positions=[], indices=[], worldUp=new THREE.Vector3(0,1,0);");
            sb.AppendLine("  let hasSlope = false;");
            sb.AppendLine("  for(let i=0;i<nPts-1;i++){ if(Math.abs(pts3D[i+1].y - pts3D[i].y) > 0.002){ hasSlope = true; break; } }");
            sb.AppendLine("  if(!hasSlope){");
            sb.AppendLine("    const tangents=[];");
            sb.AppendLine("    for(let i=0;i<nPts;i++){ let t; if(i===0) t=new THREE.Vector3().subVectors(pts3D[1],pts3D[0]).normalize(); else if(i===nPts-1) t=new THREE.Vector3().subVectors(pts3D[nPts-1],pts3D[nPts-2]).normalize(); else { const t1=new THREE.Vector3().subVectors(pts3D[i],pts3D[i-1]).normalize(), t2=new THREE.Vector3().subVectors(pts3D[i+1],pts3D[i]).normalize(); t=t1.add(t2).normalize(); if(t.lengthSq()<1e-5) t=t2; } tangents.push(t); }");
            sb.AppendLine("    for(let i=0;i<nPts;i++){ const p=pts3D[i], right=new THREE.Vector3().crossVectors(tangents[i], worldUp).normalize(); for(let j=0;j<nProf;j++){ const u=profUse[j][0], v=profUse[j][1]; positions.push(p.x+right.x*u, p.y+v, p.z+right.z*u); } }");
            sb.AppendLine("  } else {");
            sb.AppendLine("    // Tuyến có dốc 45° / đứng 90°: tính pháp tuyến vuông góc sUp = cross(right, sDir) + hệ số miter 1/cos(theta/2) để chiều cao thành H luôn đủ 100%!");
            sb.AppendLine("    let hDir = new THREE.Vector3(pts3D[nPts-1].x - pts3D[0].x, 0, pts3D[nPts-1].z - pts3D[0].z);");
            sb.AppendLine("    if(hDir.lengthSq() < 1e-6){ for(let i=0;i<nPts-1;i++){ const d=new THREE.Vector3(pts3D[i+1].x-pts3D[i].x,0,pts3D[i+1].z-pts3D[i].z); if(d.lengthSq()>1e-6){ hDir=d; break; } } }");
            sb.AppendLine("    const right = hDir.lengthSq() > 1e-6 ? new THREE.Vector3().crossVectors(hDir.normalize(), worldUp).normalize() : new THREE.Vector3(0,0,1);");
            sb.AppendLine("    const segUps = [];");
            sb.AppendLine("    for(let i=0;i<nPts-1;i++){ const sd=new THREE.Vector3().subVectors(pts3D[i+1], pts3D[i]); if(sd.lengthSq()<1e-8) segUps.push(worldUp.clone()); else segUps.push(new THREE.Vector3().crossVectors(right, sd.normalize()).normalize()); }");
            sb.AppendLine("    for(let i=0;i<nPts;i++){");
            sb.AppendLine("      const p = pts3D[i]; let mUp;");
            sb.AppendLine("      if(i===0) mUp = segUps[0].clone();");
            sb.AppendLine("      else if(i===nPts-1) mUp = segUps[nPts-2].clone();");
            sb.AppendLine("      else { const u1=segUps[i-1], u2=segUps[i], bis=new THREE.Vector3().addVectors(u1,u2); if(bis.lengthSq()<1e-6) mUp=u2.clone(); else { bis.normalize(); const cosH=Math.max(0.35, bis.dot(u2)); mUp=bis.multiplyScalar(1.0/cosH); } }");
            sb.AppendLine("      for(let j=0;j<nProf;j++){ const u=profUse[j][0], v=profUse[j][1]; positions.push(p.x + right.x*u + mUp.x*v, p.y + mUp.y*v, p.z + right.z*u + mUp.z*v); }");
            sb.AppendLine("    }");
            sb.AppendLine("  }");
            sb.AppendLine("  const segCount = closed ? nProf : nProf-1;");
            sb.AppendLine("  for(let i=0;i<nPts-1;i++){ for(let j=0;j<segCount;j++){ const jn=(j+1)%nProf, a=i*nProf+j, b=i*nProf+jn, c=(i+1)*nProf+jn, d=(i+1)*nProf+j; indices.push(a,b,c, a,c,d); } }");
            sb.AppendLine("  const geo=new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(positions,3)); geo.setIndex(indices); geo.computeVertexNormals(); return geo;");
            sb.AppendLine("}");

            sb.AppendLine("function buildTrayVerticalTee(it, g, toV){");
            sb.AppendLine("  const pts = (it.pts||[]).map(toV); if(pts.length < 4) return;");
            sb.AppendLine("  const pLeft = pts[0], pMid = pts[1], pRight = pts[2], pBot = pts[3];");
            sb.AppendLine("  const w = Math.max(0.04, it.w||0.3), h = Math.max(0.03, it.h||0.1), hw = w*0.5, t = Math.max(0.003, Math.min(0.006, w*0.015)), lip = Math.min(0.022, w*0.11);");
            sb.AppendLine("  const mainMat = makeTrackedMat(getRealisticSpec(it), it.color, false);");
            sb.AppendLine("  const darkSlotMat = makeTrackedMat({color:'#1e293b', metalness:0.15, roughness:0.88}, '#0f172a', false);");
            sb.AppendLine("  const spanV = new THREE.Vector3(pRight.x - pLeft.x, 0, pRight.z - pLeft.z);");
            sb.AppendLine("  const halfL = Math.max(h * 1.6, spanV.length() * 0.5);");
            sb.AppendLine("  const fwd = spanV.clone().normalize();");
            sb.AppendLine("  const up = new THREE.Vector3(0, 1, 0);");
            sb.AppendLine("  const right = new THREE.Vector3().crossVectors(fwd, up).normalize();");
            sb.AppendLine("  const absDz = Math.max(h * 1.25, Math.abs(pMid.y - pBot.y));");
            sb.AppendLine("  const dropHalf = 0.5 * h;");
            sb.AppendLine("  const slopeLen = Math.min(h, Math.max(0.03, halfL - dropHalf - 0.02));");
            sb.AppendLine("  const sOut = dropHalf + slopeLen;");
            sb.AppendLine("  const yNeck = -slopeLen;");
            sb.AppendLine("  function addPrism2D(poly2d, px0, px1, mat){");
            sb.AppendLine("    const n = poly2d.length; if(n < 3) return;");
            sb.AppendLine("    const contour = poly2d.map(q => new THREE.Vector2(q[0], q[1]));");
            sb.AppendLine("    const tris = THREE.ShapeUtils.triangulateShape(contour, []);");
            sb.AppendLine("    const pos = [], idx = [];");
            sb.AppendLine("    for(let i=0;i<n;i++){ const v=pMid.clone().addScaledVector(fwd,poly2d[i][0]).addScaledVector(up,poly2d[i][1]).addScaledVector(right,px0); pos.push(v.x,v.y,v.z); }");
            sb.AppendLine("    for(let i=0;i<n;i++){ const v=pMid.clone().addScaledVector(fwd,poly2d[i][0]).addScaledVector(up,poly2d[i][1]).addScaledVector(right,px1); pos.push(v.x,v.y,v.z); }");
            sb.AppendLine("    tris.forEach(tr => { idx.push(tr[0], tr[1], tr[2]); idx.push(n+tr[0], n+tr[2], n+tr[1]); });");
            sb.AppendLine("    for(let i=0;i<n;i++){ const j=(i+1)%n; idx.push(i,j,n+j, i,n+j,n+i); }");
            sb.AppendLine("    const geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(pos,3)); geo.setIndex(idx); geo.computeVertexNormals();");
            sb.AppendLine("    const m = new THREE.Mesh(geo, mat); m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m);");
            sb.AppendLine("  }");
            sb.AppendLine("  // 1. Hai thành bên chữ T vát 45° chuẩn mẫu Thịnh Phát + mép C-lip");
            sb.AppendLine("  const sidePoly = [[-halfL,h],[halfL,h],[halfL,0],[sOut,0],[dropHalf,yNeck],[dropHalf,-absDz],[-dropHalf,-absDz],[-dropHalf,yNeck],[-sOut,0],[-halfL,0]];");
            sb.AppendLine("  addPrism2D(sidePoly, -hw, -hw+t, mainMat);");
            sb.AppendLine("  addPrism2D(sidePoly, hw-t, hw, mainMat);");
            sb.AppendLine("  const lipPoly = [[-halfL,h],[halfL,h],[halfL,h-t],[-halfL,h-t]];");
            sb.AppendLine("  addPrism2D(lipPoly, -hw+t, -hw+lip, mainMat);");
            sb.AppendLine("  addPrism2D(lipPoly, hw-lip, hw-t, mainMat);");
            sb.AppendLine("  // Mép gập C-lip liên tục chạy dọc biên dưới + vát 45° + cổ đứng nối khít với trục đứng");
            sb.AppendLine("  const leftBotLip = [[-halfL,0],[-sOut,0],[-dropHalf,yNeck],[-dropHalf,-absDz],[-dropHalf+t,-absDz],[-dropHalf+t,yNeck+t*0.42],[-sOut+t*0.42,t],[-halfL,t]];");
            sb.AppendLine("  const rightBotLip = [[halfL,t],[sOut-t*0.42,t],[dropHalf-t,yNeck+t*0.42],[dropHalf-t,-absDz],[dropHalf,-absDz],[dropHalf,yNeck],[sOut,0],[halfL,0]];");
            sb.AppendLine("  addPrism2D(leftBotLip, -hw+t, -hw+lip, mainMat);");
            sb.AppendLine("  addPrism2D(leftBotLip, hw-lip, hw-t, mainMat);");
            sb.AppendLine("  addPrism2D(rightBotLip, -hw+t, -hw+lip, mainMat);");
            sb.AppendLine("  addPrism2D(rightBotLip, hw-lip, hw-t, mainMat);");
            sb.AppendLine("  if(it.ladder){");
            sb.AppendLine("    const rungGeo = new THREE.BoxGeometry(w-t*2, 0.022, 0.028);");
            sb.AppendLine("    const back = new THREE.Vector3().crossVectors(right, up).normalize();");
            sb.AppendLine("    const hBasis = new THREE.Matrix4().makeBasis(right, up, back); const hq = new THREE.Quaternion().setFromRotationMatrix(hBasis);");
            sb.AppendLine("    const vBasis = new THREE.Matrix4().makeBasis(right, fwd, up); const vq = new THREE.Quaternion().setFromRotationMatrix(vBasis);");
            sb.AppendLine("    const rMats = [];");
            sb.AppendLine("    [-halfL+0.04, halfL-0.04].forEach(s => { rMats.push(new THREE.Matrix4().compose(pMid.clone().addScaledVector(fwd,s).addScaledVector(up,0.014), hq, new THREE.Vector3(1,1,1))); });");
            sb.AppendLine("    for(let d=slopeLen+0.12; d<=absDz-0.06; d+=0.25){ rMats.push(new THREE.Matrix4().compose(pMid.clone().addScaledVector(up,-d).addScaledVector(fwd,-dropHalf+0.014), vq, new THREE.Vector3(1,1,1))); }");
            sb.AppendLine("    if(rMats.length){ const inst=new THREE.InstancedMesh(rungGeo,mainMat,rMats.length); rMats.forEach((m,i)=>inst.setMatrixAt(i,m)); inst.castShadow=true; inst.userData=it; g.add(inst); }");
            sb.AppendLine("  } else {");
            sb.AppendLine("    // 2. Hai tấm đáy ngang + 2 mặt vát 45° đổ vào lỗ mổ đáy + 2 vách trục đứng xuống Z2");
            sb.AppendLine("    const leftChute = [[-halfL,t],[-sOut,t],[-dropHalf,yNeck+t],[-dropHalf,-absDz],[-dropHalf-t,-absDz],[-dropHalf-t,yNeck],[-sOut-t*0.4,0],[-halfL,0]];");
            sb.AppendLine("    const rightChute = [[halfL,0],[sOut+t*0.4,0],[dropHalf+t,yNeck],[dropHalf+t,-absDz],[dropHalf,-absDz],[dropHalf,yNeck+t],[sOut,t],[halfL,t]];");
            sb.AppendLine("    addPrism2D(leftChute, -hw+t, hw-t, mainMat);");
            sb.AppendLine("    addPrism2D(rightChute, -hw+t, hw-t, mainMat);");
            sb.AppendLine("    if(!it.tray){");
            sb.AppendLine("      const lidPoly = [[-halfL,h+0.004],[halfL,h+0.004],[halfL,h-0.004],[-halfL,h-0.004]];");
            sb.AppendLine("      const lidMat = makeTrackedMat({color:'#d8e1eb',metalness:0.74,roughness:0.24}, it.color, false);");
            sb.AppendLine("      const n = lidPoly.length, pos = [], idx = [];");
            sb.AppendLine("      for(let i=0;i<n;i++){ const v=pMid.clone().addScaledVector(fwd,lidPoly[i][0]).addScaledVector(up,lidPoly[i][1]).addScaledVector(right,-hw-0.002); pos.push(v.x,v.y,v.z); }");
            sb.AppendLine("      for(let i=0;i<n;i++){ const v=pMid.clone().addScaledVector(fwd,lidPoly[i][0]).addScaledVector(up,lidPoly[i][1]).addScaledVector(right,hw+0.002); pos.push(v.x,v.y,v.z); }");
            sb.AppendLine("      idx.push(0,1,2, 0,2,3, 4,6,5, 4,7,6); for(let i=0;i<n;i++){ const j=(i+1)%n; idx.push(i,j,n+j, i,n+j,n+i); }");
            sb.AppendLine("      const lgeo = new THREE.BufferGeometry(); lgeo.setAttribute('position', new THREE.Float32BufferAttribute(pos,3)); lgeo.setIndex(idx); lgeo.computeVertexNormals();");
            sb.AppendLine("      const lm = new THREE.Mesh(lgeo, lidMat); lm.visible=showLid; lm.castShadow=true; lm.userData=it; addCadEdges(lm); g.add(lm); lidMeshes.push(lm); pickables.push(lm);");
            sb.AppendLine("    }");
            sb.AppendLine("    if(it.tray){");
            sb.AppendLine("      // Tê mổ đáy khay cáp: thay 2 đoạn đáy phẳng & thân rơi đứng bằng tấm đục lỗ xuyên thấu thật (không vẽ ô đen giả)!");
            sb.AppendLine("      const flatL = Math.max(0.04, halfL - sOut), flatMid = (halfL + sOut) * 0.5, plateW = Math.max(0.035, w - t*2);");
            sb.AppendLine("      const hRotM = new THREE.Matrix4().makeBasis(fwd, right.clone().negate(), up);");
            sb.AppendLine("      [-flatMid, flatMid].forEach(s => { const pg=makePerforatedPlateGeo(flatL, plateW, t, lip, 0.036, Math.min(0.018, w*0.14), 0.11); const pm=new THREE.Mesh(pg, mainMat); pm.quaternion.setFromRotationMatrix(hRotM); pm.position.copy(pMid).addScaledVector(fwd, s).addScaledVector(up, t*0.5); pm.castShadow=true; pm.userData=it; g.add(pm); });");
            sb.AppendLine("    }");
            sb.AppendLine("  }");
            sb.AppendLine("}");
            sb.AppendLine("");
            sb.AppendLine("function buildTrayVerticalShaft(it, g, toV){");
            sb.AppendLine("  const pts = (it.pts||[]).map(toV); if(pts.length < 3) return;");
            sb.AppendLine("  const pTop = pts[0], pBot = pts[1], pRef = pts[2];");
            sb.AppendLine("  const w = Math.max(0.04, it.w||0.3), h = Math.max(0.03, it.h||0.1), hw = w*0.5, hh = h*0.5, t = Math.max(0.003, Math.min(0.006, w*0.015)), lip = Math.min(0.022, w*0.11);");
            sb.AppendLine("  const mainMat = makeTrackedMat(getRealisticSpec(it), it.color, false);");
            sb.AppendLine("  const darkSlotMat = makeTrackedMat({color:'#1e293b', metalness:0.15, roughness:0.88}, '#0f172a', false);");
            sb.AppendLine("  const fwd = new THREE.Vector3(pRef.x - pTop.x, 0, pRef.z - pTop.z); if(fwd.length() < 1e-4) fwd.set(1,0,0); else fwd.normalize();");
            sb.AppendLine("  const up = new THREE.Vector3(0, 1, 0);");
            sb.AppendLine("  const right = new THREE.Vector3().crossVectors(fwd, up).normalize();");
            sb.AppendLine("  const vLen = Math.max(0.05, Math.abs(pTop.y - pBot.y));");
            sb.AppendLine("  const yHi = Math.max(pTop.y, pBot.y), yLo = Math.min(pTop.y, pBot.y);");
            sb.AppendLine("  function sweepVertical(prof){");
            sb.AppendLine("    const m = prof.length; if(m < 3) return null;");
            sb.AppendLine("    const pos = [], idx = [];");
            sb.AppendLine("    [yLo, yHi].forEach(yy => { for(let j=0;j<m;j++){ const px=prof[j][0], pz=prof[j][1]-hh; const v=new THREE.Vector3(pTop.x, yy, pTop.z).addScaledVector(right,px).addScaledVector(fwd,pz); pos.push(v.x,v.y,v.z); } });");
            sb.AppendLine("    for(let j=0;j<m;j++){ const jn=(j+1)%m; idx.push(j,m+jn,jn, j,m+j,m+jn); }");
            sb.AppendLine("    const geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(pos,3)); geo.setIndex(idx); geo.computeVertexNormals(); return geo;");
            sb.AppendLine("  }");
            sb.AppendLine("  if(it.ladder){");
            sb.AppendLine("    const leftC=[[-hw+lip,t],[-hw,t],[-hw,h],[-hw+lip,h],[-hw+lip,h-t],[-hw+t,h-t],[-hw+t,t],[-hw+lip,t]];");
            sb.AppendLine("    const rightC=[[hw-lip,t],[hw,t],[hw,h],[hw-lip,h],[hw-lip,h-t],[hw-t,h-t],[hw-t,t],[hw-lip,t]];");
            sb.AppendLine("    [leftC,rightC].forEach(prof=>{ const geo=sweepVertical(prof); if(!geo) return; const m=new THREE.Mesh(geo,mainMat); m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m); });");
            sb.AppendLine("    const rungGeo = new THREE.BoxGeometry(w-t*2, 0.028, 0.022);");
            sb.AppendLine("    const back = new THREE.Vector3().crossVectors(right, up).normalize();");
            sb.AppendLine("    const basis = new THREE.Matrix4().makeBasis(right, up, back); const q = new THREE.Quaternion().setFromRotationMatrix(basis);");
            sb.AppendLine("    const rMats = []; for(let d=0.12; d<=vLen-0.06; d+=0.25){ const p=new THREE.Vector3(pTop.x, yHi-d, pTop.z).addScaledVector(fwd, -hh+0.014); rMats.push(new THREE.Matrix4().compose(p, q, new THREE.Vector3(1,1,1))); }");
            sb.AppendLine("    if(rMats.length){ const inst=new THREE.InstancedMesh(rungGeo,mainMat,rMats.length); rMats.forEach((m,i)=>inst.setMatrixAt(i,m)); inst.castShadow=true; inst.userData=it; g.add(inst); }");
            sb.AppendLine("  } else if(it.tray){");
            sb.AppendLine("    // KHAY CÁP ĐỘT LỖ XUYÊN THẤU THẬT (Shape.holes bo tròn 2 đầu — nhìn xuyên thấu cả 2 mặt!)");
            sb.AppendLine("    const leftC=[[-hw+lip,0],[-hw,0],[-hw,h],[-hw+lip,h],[-hw+lip,h-t],[-hw+t,h-t],[-hw+t,t],[-hw+lip,t]];");
            sb.AppendLine("    const rightC=[[hw-lip,0],[hw,0],[hw,h],[hw-lip,h],[hw-lip,h-t],[hw-t,h-t],[hw-t,t],[hw-lip,t]];");
            sb.AppendLine("    [leftC,rightC].forEach(prof=>{ const geo=sweepVertical(prof); if(!geo) return; const m=new THREE.Mesh(geo,mainMat); m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m); });");
            sb.AppendLine("    const plateGeo=makePerforatedPlateGeo(vLen, Math.max(0.04, w-t*2), t, lip, 0.044, Math.min(0.020, w*0.14), 0.13);");
            sb.AppendLine("    const backDir=new THREE.Vector3().crossVectors(up, right).normalize();");
            sb.AppendLine("    const pm=new THREE.Mesh(plateGeo, mainMat); pm.quaternion.setFromRotationMatrix(new THREE.Matrix4().makeBasis(up, right, backDir)); pm.position.set(pTop.x, (yLo+yHi)*0.5, pTop.z).addScaledVector(fwd, -hh+t*0.5); pm.castShadow=true; pm.receiveShadow=true; pm.userData=it; g.add(pm); pickables.push(pm);");
            sb.AppendLine("  } else {");
            sb.AppendLine("    const uProf=[[-hw+lip,h-t],[-hw+lip,h],[-hw,h],[-hw,0],[hw,0],[hw,h],[hw-lip,h],[hw-lip,h-t],[hw-t,h-t],[hw-t,t],[-hw+t,t],[-hw+t,h-t]];");
            sb.AppendLine("    const geo=sweepVertical(uProf); if(geo){ const m=new THREE.Mesh(geo,mainMat); m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m); }");
            sb.AppendLine("    const lidProf=[[-hw-0.002,h-0.008],[-hw-0.002,h+0.004],[hw+0.002,h+0.004],[hw+0.002,h-0.008]]; const lgeo=sweepVertical(lidProf); if(lgeo){ const lm=new THREE.Mesh(lgeo, makeTrackedMat({color:'#d8e1eb',metalness:0.74,roughness:0.24}, it.color, false)); lm.visible=showLid; lm.castShadow=true; lm.userData=it; addCadEdges(lm); g.add(lm); lidMeshes.push(lm); pickables.push(lm); }");
            sb.AppendLine("  }");
            sb.AppendLine("}");
            sb.AppendLine("");
            sb.AppendLine("function buildTrayWallFitting(it, g, toV){");
            sb.AppendLine("  if(!it.pts || it.pts.length < 3) return;");
            sb.AppendLine("  const pC = toV(it.pts[0]), pBr = toV(it.pts[1]), pBk = toV(it.pts[2]);");
            sb.AppendLine("  const isTee = (it.lod === 44), elbowUp = (pBk.y >= pC.y);");
            sb.AppendLine("  const wM = Math.max(0.05, it.w || 0.3), wB = Math.max(0.05, it.w2 || wM), h = Math.max(0.04, it.h || 0.1);");
            sb.AppendLine("  const hwM = wM * 0.5, hwB = wB * 0.5, hh = h * 0.5, t = Math.max(0.004, Math.min(0.007, wM*0.018));");
            sb.AppendLine("  const uBr = new THREE.Vector3(pBr.x - pC.x, 0, pBr.z - pC.z); if(uBr.lengthSq()<1e-5) uBr.set(1,0,0); else uBr.normalize();");
            sb.AppendLine("  const uUp = new THREE.Vector3(0, 1, 0);");
            sb.AppendLine("  // Hệ trục luôn thuận phải (det = +1): uZ = cross(uBr, uUp) để quaternion không bao giờ lật ngược 90°/180°!");
            sb.AppendLine("  const uZ = new THREE.Vector3().crossVectors(uBr, uUp).normalize();");
            sb.AppendLine("  const rawOut = new THREE.Vector3(pBk.x - pC.x, 0, pBk.z - pC.z);");
            sb.AppendLine("  const flipBack = (rawOut.lengthSq() > 1e-5 && uZ.dot(rawOut) < 0);");
            sb.AppendLine("  const bn = (it.block || '').toUpperCase();");
            sb.AppendLine("  const isSq = !isTee || bn.indexOf('_SQ') >= 0;");
            sb.AppendLine("  const isCurv = isTee && bn.indexOf('_R150') >= 0;");
            sb.AppendLine("  const ch = isTee ? (isSq ? 0 : (isCurv ? 0.15 : 0.10)) : 0;");
            sb.AppendLine("  const col = 0.10, brOut = hwM + ch + col, defHalfV = hwB + ch + col;");
            sb.AppendLine("  let halfVTop = defHalfV, halfVBot = defHalfV;");
            sb.AppendLine("  if(it.pts.length >= 4){ const pL = toV(it.pts[3]); const ht = Math.abs(pL.x - pC.x), hb = Math.abs(pC.z - pL.z); if(ht > hwB + 0.01) halfVTop = Math.min(defHalfV, ht); if(hb > hwB + 0.01) halfVBot = Math.min(defHalfV, hb); }");
            sb.AppendLine("  const chTop = Math.min(ch, Math.max(0, halfVTop - hwB - 0.01)), chBot = Math.min(ch, Math.max(0, halfVBot - hwB - 0.01));");
            sb.AppendLine("  const poly = [], openEdges = new Set();");
            sb.AppendLine("  if(isTee){");
            sb.AppendLine("    openEdges.add(0); poly.push([-hwM, halfVTop], [hwM, halfVTop]);");
            sb.AppendLine("    if(isCurv && chTop>0.01){ for(let k=0;k<=8;k++){ const a=Math.PI+(Math.PI*0.5)*(k/8); poly.push([hwM+chTop+Math.cos(a)*chTop, hwB+chTop+Math.sin(a)*chTop]); } }");
            sb.AppendLine("    else if(chTop>0.005){ poly.push([hwM, hwB+chTop], [hwM+chTop, hwB]); }");
            sb.AppendLine("    else { poly.push([hwM, hwB]); }");
            sb.AppendLine("    openEdges.add(poly.length); poly.push([brOut, hwB], [brOut, -hwB]);");
            sb.AppendLine("    if(isCurv && chBot>0.01){ for(let k=0;k<=8;k++){ const a=Math.PI*0.5+(Math.PI*0.5)*(k/8); poly.push([hwM+chBot+Math.cos(a)*chBot, -hwB-chBot+Math.sin(a)*chBot]); } }");
            sb.AppendLine("    else if(chBot>0.005){ poly.push([hwM+chBot, -hwB], [hwM, -hwB-chBot]); }");
            sb.AppendLine("    else { poly.push([hwM, -hwB]); }");
            sb.AppendLine("    openEdges.add(poly.length); poly.push([hwM, -halfVBot], [-hwM, -halfVBot]);");
            sb.AppendLine("  } else if(elbowUp){");
            sb.AppendLine("    openEdges.add(0); poly.push([-hwM, halfVTop], [hwM, halfVTop], [hwM, hwB]);");
            sb.AppendLine("    openEdges.add(poly.length); poly.push([brOut, hwB], [brOut, -hwB], [-hwM, -hwB]);");
            sb.AppendLine("  } else {");
            sb.AppendLine("    poly.push([-hwM, hwB]); openEdges.add(1); poly.push([brOut, hwB], [brOut, -hwB], [hwM, -hwB]);");
            sb.AppendLine("    openEdges.add(poly.length); poly.push([hwM, -halfVBot], [-hwM, -halfVBot]);");
            sb.AppendLine("  }");
            sb.AppendLine("  const mainMat = makeTrackedMat(getRealisticSpec(it), it.color, false);");
            sb.AppendLine("  const grp = new THREE.Group();");
            sb.AppendLine("  const basis = new THREE.Matrix4().makeBasis(uBr, uUp, uZ);");
            sb.AppendLine("  grp.quaternion.setFromRotationMatrix(basis);");
            sb.AppendLine("  // Tâm đứng đặt tại pC.y + h/2 khớp 0.00mm với tâm máng ngang lật 90° (rollCy = h/2)!");
            sb.AppendLine("  grp.position.set(pC.x, pC.y + hh, pC.z);");
            sb.AppendLine("  // 1. Tấm đáy (áp tường) mỏng dày t — nếu là Khay cáp (it.tray) thì đục lỗ xuyên thấu thật bằng Shape.holes!");
            sb.AppendLine("  const lip = Math.min(0.022, Math.min(wM, wB) * 0.11);");
            sb.AppendLine("  const shp = new THREE.Shape(); poly.forEach((q,i)=>{ if(i===0) shp.moveTo(q[0],q[1]); else shp.lineTo(q[0],q[1]); }); shp.closePath();");
            sb.AppendLine("  if(it.tray){ const spanW=Math.max(0.04,wM-lip*2), cols=Math.max(2,Math.min(6,Math.floor(wM/0.075))), hwHole=Math.min(0.020,wM*0.14); const ySlotMin=isTee?(-halfVBot+0.07):(elbowUp?(-hwB+0.05):(-halfVBot+0.07)); const ySlotMax=isTee?(halfVTop-0.07):(elbowUp?(halfVTop-0.07):(hwB-0.05)); for(let yy=ySlotMin; yy<=ySlotMax; yy+=0.12){ for(let c=0;c<cols;c++){ const xx=-spanW*0.5+(c+0.5)*(spanW/cols); shp.holes.push(makeStadiumPath(xx, yy, hwHole, 0.042)); } } }");
            sb.AppendLine("  const backGeo = new THREE.ExtrudeGeometry(shp, {depth:t, bevelEnabled:false, curveSegments:5});");
            sb.AppendLine("  const bm = new THREE.Mesh(backGeo, mainMat); bm.position.z = flipBack ? (hh - t) : (-hh); bm.castShadow=true; bm.receiveShadow=true; bm.userData=it; addCadEdges(bm); grp.add(bm); pickables.push(bm);");
            sb.AppendLine("  // 2. Các thành bên chữ U dày t (dịch vào trong t/2 khít 0.00mm) + Mép gấp C-lip (lip) mặt hở giống 100% thân máng!");
            sb.AppendLine("  const zOpen = flipBack ? (-hh + t * 0.5) : (hh - t * 0.5);");
            sb.AppendLine("  for(let i=0;i<poly.length;i++){");
            sb.AppendLine("    if(openEdges.has(i)) continue;");
            sb.AppendLine("    const a=poly[i], b=poly[(i+1)%poly.length]; const dx=b[0]-a[0], dy=b[1]-a[1], l=Math.hypot(dx,dy); if(l<0.004) continue;");
            sb.AppendLine("    const nx=dy/l, ny=-dx/l, ang=Math.atan2(dy,dx);");
            sb.AppendLine("    const wm=new THREE.Mesh(new THREE.BoxGeometry(l, t, h), mainMat); wm.position.set((a[0]+b[0])*0.5 + nx*t*0.5, (a[1]+b[1])*0.5 + ny*t*0.5, 0); wm.rotation.z=ang; wm.castShadow=true; wm.receiveShadow=true; wm.userData=it; addCadEdges(wm); grp.add(wm); pickables.push(wm);");
            sb.AppendLine("    const lm2=new THREE.Mesh(new THREE.BoxGeometry(l, lip, t), mainMat); lm2.position.set((a[0]+b[0])*0.5 + nx*lip*0.5, (a[1]+b[1])*0.5 + ny*lip*0.5, zOpen); lm2.rotation.z=ang; lm2.castShadow=true; lm2.receiveShadow=true; lm2.userData=it; addCadEdges(lm2); grp.add(lm2); pickables.push(lm2);");
            sb.AppendLine("  }");
            sb.AppendLine("  // 3. Nắp đậy nếu là Máng cáp (Trunking)");
            sb.AppendLine("  if(!it.tray && !it.ladder){ const lidGeo = new THREE.ExtrudeGeometry(shp, {depth:0.005, bevelEnabled:false}); const lm = new THREE.Mesh(lidGeo, makeTrackedMat({color:'#d8e1eb',metalness:0.74,roughness:0.24}, it.color, false)); lm.position.z = flipBack ? (-hh - 0.004) : (hh - 0.001); lm.visible=showLid; lm.castShadow=true; lm.userData=it; addCadEdges(lm); grp.add(lm); lidMeshes.push(lm); pickables.push(lm); }");
            sb.AppendLine("  g.add(grp);");
            sb.AppendLine("}");
            sb.AppendLine("");
            sb.AppendLine("function buildTrayRiserHorizOrCross(it, g, toV){");
            sb.AppendLine("  if(!it.pts || it.pts.length < 3) return;");
            sb.AppendLine("  const pC = toV(it.pts[0]), pBr = toV(it.pts[1]), pBk = toV(it.pts[2]);");
            sb.AppendLine("  const isCross = (it.lod === 47);");
            sb.AppendLine("  const wM = Math.max(0.05, it.w || 0.3), wB = Math.max(0.05, it.w2 || wM), h = Math.max(0.04, it.h || 0.1);");
            sb.AppendLine("  const hwM = wM*0.5, hwB = wB*0.5, hh = h*0.5, col = 0.10, t = Math.max(0.004, Math.min(0.006, wM*0.015)), lip = Math.min(0.022, Math.min(wM, wB)*0.11);");
            sb.AppendLine("  const uBr = new THREE.Vector3(pBr.x-pC.x, 0, pBr.z-pC.z); if(uBr.lengthSq()<1e-5) uBr.set(1,0,0); else uBr.normalize();");
            sb.AppendLine("  const up = new THREE.Vector3(0,1,0);");
            sb.AppendLine("  // Hệ trục thuận phải: X = uBr (hướng nhánh ngang), Y = up (đứng), Z = uSide = cross(uBr, up) (bề rộng W)");
            sb.AppendLine("  const uSide = new THREE.Vector3().crossVectors(uBr, up).normalize();");
            sb.AppendLine("  const mainMat = makeTrackedMat(getRealisticSpec(it), it.color, false);");
            sb.AppendLine("  const grp = new THREE.Group();");
            sb.AppendLine("  grp.quaternion.setFromRotationMatrix(new THREE.Matrix4().makeBasis(uBr, up, uSide));");
            sb.AppendLine("  grp.position.set(pC.x, pC.y, pC.z);");
            sb.AppendLine("  const arm = hh + col, bev = Math.min(0.048, col * 0.48);");
            sb.AppendLine("  // 1. Thành bên liền khối có vát góc 45° mượt mà (0 chồng mặt, 0 Z-fighting!)");
            sb.AppendLine("  const sideShp = new THREE.Shape();");
            sb.AppendLine("  if(isCross){");
            sb.AppendLine("    sideShp.moveTo(-hh, h+col); sideShp.lineTo(hh, h+col); sideShp.lineTo(hh, h+bev); sideShp.lineTo(hh+bev, h); sideShp.lineTo(arm, h); sideShp.lineTo(arm, 0); sideShp.lineTo(hh+bev, 0); sideShp.lineTo(hh, -bev); sideShp.lineTo(hh, -col); sideShp.lineTo(-hh, -col); sideShp.lineTo(-hh, -bev); sideShp.lineTo(-hh-bev, 0); sideShp.lineTo(-arm, 0); sideShp.lineTo(-arm, h); sideShp.lineTo(-hh-bev, h); sideShp.lineTo(-hh, h+bev); sideShp.closePath();");
            sb.AppendLine("  } else {");
            sb.AppendLine("    sideShp.moveTo(-hh, h+col); sideShp.lineTo(hh, h+col); sideShp.lineTo(hh, h+bev); sideShp.lineTo(hh+bev, h); sideShp.lineTo(arm, h); sideShp.lineTo(arm, 0); sideShp.lineTo(hh+bev, 0); sideShp.lineTo(hh, -bev); sideShp.lineTo(hh, -col); sideShp.lineTo(-hh, -col); sideShp.closePath();");
            sb.AppendLine("  }");
            sb.AppendLine("  const swGeo = new THREE.ExtrudeGeometry(sideShp, {depth:t, bevelEnabled:false});");
            sb.AppendLine("  [-hwB, hwB - t].forEach(zz=>{ const m=new THREE.Mesh(swGeo, mainMat); m.position.z=zz; m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); grp.add(m); pickables.push(m); });");
            sb.AppendLine("  const uOpen = new THREE.Vector3(pBk.x-pC.x, 0, pBk.z-pC.z);");
            sb.AppendLine("  const backIsOpen = (uOpen.lengthSq() > 1e-5 && uBr.dot(uOpen) < 0);");
            sb.AppendLine("  // 2. Tấm lưng đứng (-hh): CHỈ vẽ khi mặt -uBr là lưng kín; nếu nhánh đâm ra sau lưng (-uOpen) thì mặt -uBr là mặt hở -> để trống + thêm 2 mép gấp C-lip!");
            sb.AppendLine("  if(!isCross && !backIsOpen){");
            sb.AppendLine("    const backM = new THREE.Mesh(new THREE.BoxGeometry(t, h+col*2, wM), mainMat); backM.position.set(-hh+t*0.5, h*0.5, 0); backM.castShadow=true; backM.receiveShadow=true; backM.userData=it; addCadEdges(backM); grp.add(backM); pickables.push(backM);");
            sb.AppendLine("  } else if(!isCross && backIsOpen){");
            sb.AppendLine("    [-hwB+lip*0.5, hwB-lip*0.5].forEach(zz=>{ const lOpen=new THREE.Mesh(new THREE.BoxGeometry(t, h+col*2, lip), mainMat); lOpen.position.set(-hh+t*0.5, h*0.5, zz); lOpen.userData=it; grp.add(lOpen); });");
            sb.AppendLine("  }");
            sb.AppendLine("  // Đáy ngang nhánh + đoạn vát đáy 45° (mặt dưới liên tục mượt mà)");
            sb.AppendLine("  const bLen = isCross ? (arm*2) : (arm - hh - bev);");
            sb.AppendLine("  const bMidX = isCross ? 0 : (hh + bev + bLen*0.5);");
            sb.AppendLine("  const botM = new THREE.Mesh(new THREE.BoxGeometry(bLen, t, wB), mainMat); botM.position.set(bMidX, t*0.5, 0); botM.castShadow=true; botM.receiveShadow=true; botM.userData=it; addCadEdges(botM); grp.add(botM); pickables.push(botM);");
            sb.AppendLine("  // Tấm vát đáy 45° nối nhánh ngang vào cổ đứng dưới (dài bev*sqrt(2))");
            sb.AppendLine("  const bDiag = bev * Math.SQRT2;");
            sb.AppendLine("  const addBevel = (cx, cy, ang) => { const bm=new THREE.Mesh(new THREE.BoxGeometry(bDiag, t, wB), mainMat); bm.position.set(cx, cy, 0); bm.rotation.z=ang; bm.castShadow=true; bm.receiveShadow=true; bm.userData=it; addCadEdges(bm); grp.add(bm); pickables.push(bm); };");
            sb.AppendLine("  addBevel(hh + bev*0.5, -bev*0.5, Math.PI*0.25);");
            sb.AppendLine("  if(isCross) addBevel(-hh - bev*0.5, -bev*0.5, -Math.PI*0.25);");
            sb.AppendLine("  // 3. Mép gấp C-lip trên nhánh ngang & đóng kín lưng cổ đứng trên/dưới khi nhánh đâm ra sau lưng (backIsOpen)!");
            sb.AppendLine("  if(!isCross && backIsOpen){");
            sb.AppendLine("    const bTopCol=new THREE.Mesh(new THREE.BoxGeometry(t, col-bev, wB), mainMat); bTopCol.position.set(hh-t*0.5, h+bev+(col-bev)*0.5, 0); bTopCol.castShadow=true; bTopCol.receiveShadow=true; bTopCol.userData=it; addCadEdges(bTopCol); grp.add(bTopCol); pickables.push(bTopCol);");
            sb.AppendLine("    const bBotCol=new THREE.Mesh(new THREE.BoxGeometry(t, col-bev, wB), mainMat); bBotCol.position.set(hh-t*0.5, -bev-(col-bev)*0.5, 0); bBotCol.castShadow=true; bBotCol.receiveShadow=true; bBotCol.userData=it; addCadEdges(bBotCol); grp.add(bBotCol); pickables.push(bBotCol);");
            sb.AppendLine("  }");
            sb.AppendLine("  [-hwB+lip*0.5, hwB-lip*0.5].forEach(zz=>{");
            sb.AppendLine("    const lH=new THREE.Mesh(new THREE.BoxGeometry(bLen, t, lip), mainMat); lH.position.set(bMidX, h-t*0.5, zz); lH.userData=it; grp.add(lH);");
            sb.AppendLine("    if(isCross || !backIsOpen){");
            sb.AppendLine("      const lT=new THREE.Mesh(new THREE.BoxGeometry(t, col-bev, lip), mainMat); lT.position.set(hh-t*0.5, h+bev+(col-bev)*0.5, zz); lT.userData=it; grp.add(lT);");
            sb.AppendLine("      const lB=new THREE.Mesh(new THREE.BoxGeometry(t, col-bev, lip), mainMat); lB.position.set(hh-t*0.5, -bev-(col-bev)*0.5, zz); lB.userData=it; grp.add(lB);");
            sb.AppendLine("    }");
            sb.AppendLine("    const lDiagT=new THREE.Mesh(new THREE.BoxGeometry(bDiag, t, lip), mainMat); lDiagT.position.set(hh+bev*0.5, h+bev*0.5, zz); lDiagT.rotation.z=-Math.PI*0.25; lDiagT.userData=it; grp.add(lDiagT);");
            sb.AppendLine("  });");
            sb.AppendLine("  // 4. Nắp đậy nếu là Máng cáp (Trunking)");
            sb.AppendLine("  if(!it.tray && !it.ladder){ const lidMat=makeTrackedMat({color:'#d8e1eb',metalness:0.74,roughness:0.24}, it.color, false); const lTop=new THREE.Mesh(new THREE.BoxGeometry(bLen, 0.005, wB+0.004), lidMat); lTop.position.set(bMidX, h+0.002, 0); lTop.visible=showLid; lTop.userData=it; addCadEdges(lTop); grp.add(lTop); lidMeshes.push(lTop); pickables.push(lTop); const lBevelT=new THREE.Mesh(new THREE.BoxGeometry(bDiag, 0.005, wB+0.004), lidMat); lBevelT.position.set(hh+bev*0.5, h+bev*0.5, 0); lBevelT.rotation.z=-Math.PI*0.25; lBevelT.visible=showLid; lBevelT.userData=it; addCadEdges(lBevelT); grp.add(lBevelT); lidMeshes.push(lBevelT); pickables.push(lBevelT); }");
            sb.AppendLine("  g.add(grp);");
            sb.AppendLine("}");
            sb.AppendLine("");
            sb.AppendLine("function buildTrayRiser(it, g, toV){");
            sb.AppendLine("  const pts = (it.pts||[]).map(toV); if(pts.length < 3) return;");
            sb.AppendLine("  const pPort = pts[0], pShaft = pts[1], pEnd = pts[2];");
            sb.AppendLine("  const w = Math.max(0.04, it.w||0.3), h = Math.max(0.03, it.h||0.1), hw = w*0.5, t = Math.max(0.003, Math.min(0.006, w*0.015)), lip = Math.min(0.022, w*0.11);");
            sb.AppendLine("  const mainMat = makeTrackedMat(getRealisticSpec(it), it.color, false);");
            sb.AppendLine("  const darkSlotMat = makeTrackedMat({color:'#1e293b', metalness:0.15, roughness:0.88}, '#0f172a', false);");
            sb.AppendLine("  const horV = new THREE.Vector3(pShaft.x - pPort.x, 0, pShaft.z - pPort.z);");
            sb.AppendLine("  const horLen = Math.max(h * 1.1, horV.length());");
            sb.AppendLine("  const fwd = horV.clone().normalize();");
            sb.AppendLine("  const up = new THREE.Vector3(0, 1, 0);");
            sb.AppendLine("  const right = new THREE.Vector3().crossVectors(fwd, up).normalize();");
            sb.AppendLine("  const dz = pEnd.y - pShaft.y; const signY = dz >= 0 ? 1 : -1; const absDz = Math.max(h * 0.9, Math.abs(dz));");
            sb.AppendLine("  // Nhận diện kiểu Co Đứng từ tên Block: _SQ (Vuông 90° không vát), _R150 (Bo cong), mặc định Miter45 (Vát 45°)");
            sb.AppendLine("  const bUp = String(it.block || '').toUpperCase();");
            sb.AppendLine("  const isSquare = bUp.indexOf('_SQ') >= 0;");
            sb.AppendLine("  const isCurved = !isSquare && (bUp.indexOf('_R150') >= 0 || bUp.indexOf('_CURVED') >= 0);");
            sb.AppendLine("  const xIn2 = Math.max(0.02, horLen - 0.5 * h);");
            sb.AppendLine("  const xOut2 = horLen + 0.5 * h;");
            sb.AppendLine("  const diagIn = isSquare ? 0 : Math.min(0.5 * h, xIn2 * 0.5);");
            sb.AppendLine("  const xIn1 = isSquare ? xIn2 : Math.max(0.01, xIn2 - diagIn);");
            sb.AppendLine("  const xOut1 = xIn2;");
            sb.AppendLine("  const hasExit = pts.length >= 4;");
            sb.AppendLine("  const pExit = hasExit ? pts[3] : null;");
            sb.AppendLine("  const exitS = hasExit ? Math.max(xOut2 + diagIn + 0.02, new THREE.Vector3(pExit.x - pPort.x, 0, pExit.z - pPort.z).dot(fwd)) : xOut2;");
            sb.AppendLine("  let stations;");
            sb.AppendLine("  if(isSquare){");
            sb.AppendLine("    if(signY > 0){");
            sb.AppendLine("      stations = [ { bs: 0, by: 0, ts: 0, ty: h }, { bs: xOut2, by: 0, ts: xIn2, ty: h } ];");
            sb.AppendLine("      if(hasExit && absDz > h * 1.4){ stations.push({ bs: xOut2, by: absDz, ts: xIn2, ty: absDz + h }); stations.push({ bs: exitS, by: absDz, ts: exitS, ty: absDz + h }); }");
            sb.AppendLine("      else { stations.push({ bs: xOut2, by: absDz, ts: xIn2, ty: absDz }); }");
            sb.AppendLine("    } else {");
            sb.AppendLine("      stations = [ { bs: 0, by: 0, ts: 0, ty: h }, { bs: xIn2, by: 0, ts: xOut2, ty: h } ];");
            sb.AppendLine("      if(hasExit && absDz > h * 1.4){ stations.push({ bs: xIn2, by: -absDz, ts: xOut2, ty: -absDz + h }); stations.push({ bs: exitS, by: -absDz, ts: exitS, ty: -absDz + h }); }");
            sb.AppendLine("      else { stations.push({ bs: xIn2, by: -absDz, ts: xOut2, ty: -absDz }); }");
            sb.AppendLine("    }");
            sb.AppendLine("  } else if(isCurved){");
            sb.AppendLine("    const maxRVert = (signY > 0) ? Math.max(0.02, absDz - h - 0.01) : Math.max(0.02, absDz - 0.01);");
            sb.AppendLine("    const rIn = Math.min(0.15, Math.max(0.02, xIn2 - 0.02), maxRVert), rOut = rIn + h, cS = xIn2 - rIn, segs = 10;");
            sb.AppendLine("    stations = [ { bs: 0, by: 0, ts: 0, ty: h } ];");
            sb.AppendLine("    if(signY > 0){");
            sb.AppendLine("      for(let k=0;k<=segs;k++){ const a=(Math.PI*0.5)*(k/segs); stations.push({ bs: cS+rOut*Math.sin(a), by: (h+rIn)-rOut*Math.cos(a), ts: cS+rIn*Math.sin(a), ty: (h+rIn)-rIn*Math.cos(a) }); }");
            sb.AppendLine("      if(hasExit && absDz > h + rIn * 2.0){");
            sb.AppendLine("        const cS2 = xOut2 + rIn, cY2 = absDz - rIn;");
            sb.AppendLine("        for(let k=0;k<=segs;k++){ const a=(Math.PI*0.5)*(k/segs); stations.push({ bs: cS2-rIn*Math.cos(a), by: cY2+rIn*Math.sin(a), ts: cS2-rOut*Math.cos(a), ty: cY2+rOut*Math.sin(a) }); }");
            sb.AppendLine("        stations.push({ bs: exitS, by: absDz, ts: exitS, ty: absDz + h });");
            sb.AppendLine("      } else { stations.push({ bs: xOut2, by: absDz, ts: xIn2, ty: absDz }); }");
            sb.AppendLine("    } else {");
            sb.AppendLine("      for(let k=0;k<=segs;k++){ const a=(Math.PI*0.5)*(k/segs); stations.push({ bs: cS+rIn*Math.sin(a), by: -rIn+rIn*Math.cos(a), ts: cS+rOut*Math.sin(a), ty: -rIn+rOut*Math.cos(a) }); }");
            sb.AppendLine("      if(hasExit && absDz > h + rIn * 2.0){");
            sb.AppendLine("        const cS2 = xOut2 + rIn, cY2 = -absDz + h + rIn;");
            sb.AppendLine("        for(let k=0;k<=segs;k++){ const a=(Math.PI*0.5)*(k/segs); stations.push({ bs: cS2-rOut*Math.cos(a), by: cY2-rOut*Math.sin(a), ts: cS2-rIn*Math.cos(a), ty: cY2-rIn*Math.sin(a) }); }");
            sb.AppendLine("        stations.push({ bs: exitS, by: -absDz, ts: exitS, ty: -absDz + h });");
            sb.AppendLine("      } else { stations.push({ bs: xIn2, by: -absDz, ts: xOut2, ty: -absDz }); }");
            sb.AppendLine("    }");
            sb.AppendLine("  } else if(signY > 0){");
            sb.AppendLine("    // Co Lên: đáy ngang -> vát 45° lên (+h,+h) -> đứng lên absDz (+ Co ra ngang 45° nếu có tuyến tiếp theo ở Z2)");
            sb.AppendLine("    stations = [");
            sb.AppendLine("      { bs: 0,     by: 0,     ts: 0,     ty: h },");
            sb.AppendLine("      { bs: xOut1, by: 0,     ts: xIn1,  ty: h },");
            sb.AppendLine("      { bs: xOut2, by: h,     ts: xIn2,  ty: h + diagIn }");
            sb.AppendLine("    ];");
            sb.AppendLine("    if(hasExit && absDz > h * 2.2){");
            sb.AppendLine("      stations.push({ bs: xOut2,          by: absDz - diagIn, ts: xIn2,  ty: absDz });");
            sb.AppendLine("      stations.push({ bs: xOut2 + diagIn, by: absDz,          ts: xOut2, ty: absDz + h });");
            sb.AppendLine("      stations.push({ bs: exitS,          by: absDz,          ts: exitS, ty: absDz + h });");
            sb.AppendLine("    } else {");
            sb.AppendLine("      stations.push({ bs: xOut2, by: absDz, ts: xIn2, ty: absDz });");
            sb.AppendLine("    }");
            sb.AppendLine("  } else {");
            sb.AppendLine("    // Co Xuống: đối xứng đứng (+ Co ra ngang 45° ở đáy nếu có tuyến tiếp theo ở Z2)");
            sb.AppendLine("    stations = [");
            sb.AppendLine("      { bs: 0,     by: 0,       ts: 0,     ty: h },");
            sb.AppendLine("      { bs: xIn1,  by: 0,       ts: xOut1, ty: h },");
            sb.AppendLine("      { bs: xIn2,  by: -diagIn, ts: xOut2, ty: 0 }");
            sb.AppendLine("    ];");
            sb.AppendLine("    if(hasExit && absDz > h * 2.2){");
            sb.AppendLine("      stations.push({ bs: xIn2,  by: -absDz + h, ts: xOut2,          ty: -absDz + h + diagIn });");
            sb.AppendLine("      stations.push({ bs: xOut2, by: -absDz,     ts: xOut2 + diagIn, ty: -absDz + h });");
            sb.AppendLine("      stations.push({ bs: exitS, by: -absDz,     ts: exitS,          ty: -absDz + h });");
            sb.AppendLine("    } else {");
            sb.AppendLine("      stations.push({ bs: xIn2, by: -absDz, ts: xOut2, ty: -absDz });");
            sb.AppendLine("    }");
            sb.AppendLine("  }");
            sb.AppendLine("  function sweepMiter(prof){");
            sb.AppendLine("    const m = prof.length, n = stations.length; if(n < 2 || m < 3) return null;");
            sb.AppendLine("    const pos = [], idx = [];");
            sb.AppendLine("    for(let i=0;i<n;i++){ const st=stations[i]; for(let j=0;j<m;j++){ const px=prof[j][0], f=prof[j][1]/h; const s=st.bs+(st.ts-st.bs)*f, y=st.by+(st.ty-st.by)*f; const v=pPort.clone().addScaledVector(right,px).addScaledVector(fwd,s).addScaledVector(up,y); pos.push(v.x,v.y,v.z); } }");
            sb.AppendLine("    for(let i=0;i<n-1;i++){ const b0=i*m, b1=(i+1)*m; for(let j=0;j<m;j++){ const jn=(j+1)%m; idx.push(b0+j,b1+jn,b0+jn, b0+j,b1+j,b1+jn); } }");
            sb.AppendLine("    const geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(pos,3)); geo.setIndex(idx); geo.computeVertexNormals(); return geo;");
            sb.AppendLine("  }");
            sb.AppendLine("  const uShaft = fwd.clone().multiplyScalar(-signY);");
            sb.AppendLine("  const backS = signY > 0 ? xOut2 : xIn2;");
            sb.AppendLine("  const pBackBase = pPort.clone().addScaledVector(fwd, backS);");
            sb.AppendLine("  const vStart = signY > 0 ? (h + diagIn) : diagIn;");
            sb.AppendLine("  const vEndStop = hasExit ? (h + diagIn) : 0;");
            sb.AppendLine("  const vLen = Math.max(0, absDz - vStart - vEndStop);");
            sb.AppendLine("  const leadLen = Math.max(0, xIn1);");
            sb.AppendLine("  if(it.ladder){");
            sb.AppendLine("    const leftC=[[-hw+lip,t],[-hw,t],[-hw,h],[-hw+lip,h],[-hw+lip,h-t],[-hw+t,h-t],[-hw+t,t],[-hw+lip,t]];");
            sb.AppendLine("    const rightC=[[hw-lip,t],[hw,t],[hw,h],[hw-lip,h],[hw-lip,h-t],[hw-t,h-t],[hw-t,t],[hw-lip,t]];");
            sb.AppendLine("    [leftC,rightC].forEach(prof=>{ const geo=sweepMiter(prof); if(!geo) return; const m=new THREE.Mesh(geo,mainMat); m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m); });");
            sb.AppendLine("    const rungGeo = new THREE.BoxGeometry(w-t*2, 0.028, 0.022);");
            sb.AppendLine("    const back = new THREE.Vector3().crossVectors(right, up).normalize();");
            sb.AppendLine("    const basis = new THREE.Matrix4().makeBasis(right, up, back); const q = new THREE.Quaternion().setFromRotationMatrix(basis);");
            sb.AppendLine("    const hBasis = new THREE.Matrix4().makeBasis(right, fwd, up); const hq = new THREE.Quaternion().setFromRotationMatrix(hBasis);");
            sb.AppendLine("    const rMats = [];");
            sb.AppendLine("    for(let d=0.10; d<=leadLen-0.02; d+=0.25){ const p=pPort.clone().addScaledVector(fwd, d).addScaledVector(up, 0.014); rMats.push(new THREE.Matrix4().compose(p, hq, new THREE.Vector3(1,1,1))); }");
            sb.AppendLine("    for(let d=0.12; d<=vLen-0.06; d+=0.25){ const p=pBackBase.clone().addScaledVector(up, signY*(vStart+d)).addScaledVector(uShaft, 0.014); rMats.push(new THREE.Matrix4().compose(p, q, new THREE.Vector3(1,1,1))); }");
            sb.AppendLine("    if(rMats.length){ const inst=new THREE.InstancedMesh(rungGeo,mainMat,rMats.length); rMats.forEach((m,i)=>inst.setMatrixAt(i,m)); inst.castShadow=true; inst.userData=it; g.add(inst); }");
            sb.AppendLine("  } else if(it.tray){");
            sb.AppendLine("    // CO ĐỨNG KHAY CÁP ĐỘT LỖ XUYÊN THẤU THẬT (2 thành bên chữ C + tấm đáy ngang & lưng đứng đục lỗ xuyên thấu!)");
            sb.AppendLine("    const leftC=[[-hw+lip,0],[-hw,0],[-hw,h],[-hw+lip,h],[-hw+lip,h-t],[-hw+t,h-t],[-hw+t,t],[-hw+lip,t]];");
            sb.AppendLine("    const rightC=[[hw-lip,0],[hw,0],[hw,h],[hw-lip,h],[hw-lip,h-t],[hw-t,h-t],[hw-t,t],[hw-lip,t]];");
            sb.AppendLine("    [leftC,rightC].forEach(prof=>{ const geo=sweepMiter(prof); if(!geo) return; const m=new THREE.Mesh(geo,mainMat); m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m); });");
            sb.AppendLine("    const plateW=Math.max(0.04, w-t*2), hW=Math.min(0.020, w*0.14);");
            sb.AppendLine("    // Dựng tấm đáy đục lỗ xuyên thấu bám sát 0.00mm theo đúng từng phân đoạn stations (hỗ trợ hoàn hảo cả Vát 45°, Vuông 90° lẫn Bo tròn R150!)");
            sb.AppendLine("    for(let si=0; si<stations.length-1; si++){");
            sb.AppendLine("      const st0=stations[si], st1=stations[si+1];");
            sb.AppendLine("      const pA=pPort.clone().addScaledVector(fwd, st0.bs).addScaledVector(up, st0.by);");
            sb.AppendLine("      const pB=pPort.clone().addScaledVector(fwd, st1.bs).addScaledVector(up, st1.by);");
            sb.AppendLine("      const sv=new THREE.Vector3().subVectors(pB, pA), sL=sv.length(); if(sL<0.002) continue;");
            sb.AppendLine("      const sDir=sv.clone().normalize(), sNrm=new THREE.Vector3().crossVectors(right, sDir).normalize();");
            sb.AppendLine("      const sGeo=(sL>=0.045)?makePerforatedPlateGeo(sL, plateW, t, lip, Math.min(0.040, sL*0.55), hW, 0.13):new THREE.BoxGeometry(sL+0.001, plateW, t);");
            sb.AppendLine("      const sm=new THREE.Mesh(sGeo, mainMat); sm.quaternion.setFromRotationMatrix(new THREE.Matrix4().makeBasis(sDir, right.clone().negate(), sNrm));");
            sb.AppendLine("      sm.position.lerpVectors(pA, pB, 0.5).addScaledVector(sNrm, t*0.5); sm.castShadow=true; sm.receiveShadow=true; sm.userData=it; g.add(sm); pickables.push(sm);");
            sb.AppendLine("    }");
            sb.AppendLine("  } else {");
            sb.AppendLine("    const uProf=[[-hw+lip,h-t],[-hw+lip,h],[-hw,h],[-hw,0],[hw,0],[hw,h],[hw-lip,h],[hw-lip,h-t],[hw-t,h-t],[hw-t,t],[-hw+t,t],[-hw+t,h-t]];");
            sb.AppendLine("    const geo=sweepMiter(uProf); if(geo){ const m=new THREE.Mesh(geo,mainMat); m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m); }");
            sb.AppendLine("    const lidProf=[[-hw-0.002,h-0.008],[-hw-0.002,h+0.004],[hw+0.002,h+0.004],[hw+0.002,h-0.008]]; const lgeo=sweepMiter(lidProf); if(lgeo){ const lm=new THREE.Mesh(lgeo, makeTrackedMat({color:'#d8e1eb',metalness:0.74,roughness:0.24}, it.color, false)); lm.visible=showLid; lm.castShadow=true; lm.userData=it; addCadEdges(lm); g.add(lm); lidMeshes.push(lm); pickables.push(lm); }");
            sb.AppendLine("  }");
            sb.AppendLine("}");
            sb.AppendLine("");
            sb.AppendLine("function buildTrayRun(it, g, toV){");
            sb.AppendLine("  const pts = it.pts.map(toV); if(pts.length < 2) return;");
            sb.AppendLine("  const w = Math.max(0.04, it.w||0.3), h = Math.max(0.03, it.h||0.1), hw = w*0.5, t = Math.max(0.003, Math.min(0.006, w*0.015)), lip = Math.min(0.022, w*0.11);");
            sb.AppendLine("  const mainMat = makeTrackedMat(getRealisticSpec(it), it.color, false);");
            sb.AppendLine("  // Côn thu đồng tâm / lệch trái / lệch phải & Nối giảm chiều cao H (NTT_Reducer / NTT_ReducerL / NTT_ReducerR / NTT_ReducerH): cổ thẳng -> vát mượt W1->W2 & H1->H2 phẳng đáy BOP + đục lỗ xuyên thấu thật!");
            sb.AppendLine("  if(pts.length===2 && ((it.h2 && Math.abs(it.h2-h)>0.004) || (it.w2 && Math.abs(it.w2-w)>0.004))){");
            sb.AppendLine("    const a=pts[0], b=pts[1], dv=new THREE.Vector3().subVectors(b,a), len=dv.length(); if(len<0.04) return;");
            sb.AppendLine("    const w2=(it.w2&&it.w2>0.04)?it.w2:w, h2=(it.h2&&it.h2>0.03)?it.h2:h, yaw=Math.atan2(-dv.z,dv.x);");
            sb.AppendLine("    const col1=(len>0.26)?0.10:Math.min(0.05, len*0.23), col2=(len>0.26)?0.10:Math.min(0.05, len*0.23);");
            sb.AppendLine("    const bRedU=String(it.block||'').toUpperCase();");
            sb.AppendLine("    // Trong Three.js local (+X đi tới, -Z là mép Trái CAD +Y, +Z là mép Phải CAD -Y):");
            sb.AppendLine("    // REDUCERL_ giữ thẳng mép Trái (-Z = -w/2 -> tâm dịch -(w-w2)/2); REDUCERR_ giữ thẳng mép Phải (+Z = +w/2 -> tâm dịch +(w-w2)/2)");
            sb.AppendLine("    const eccZ=(bRedU.indexOf('REDUCERL_')>=0)?(-(w-w2)*0.5):((bRedU.indexOf('REDUCERR_')>=0)?((w-w2)*0.5):0);");
            sb.AppendLine("    const xs=[0, col1, len-col2, len], hs=[h, h, h2, h2];");
            sb.AppendLine("    const zLs=[-w*0.5, -w*0.5, eccZ-w2*0.5, eccZ-w2*0.5];");
            sb.AppendLine("    const zRs=[ w*0.5,  w*0.5, eccZ+w2*0.5, eccZ+w2*0.5];");
            sb.AppendLine("    const posArr=[], lidArr=[];");
            sb.AppendLine("    function addQ(arr,p0,p1,p2,p3){ arr.push(...p0,...p1,...p2, ...p0,...p2,...p3); }");
            sb.AppendLine("    for(let s=0;s<3;s++){");
            sb.AppendLine("      const x0=xs[s], x1=xs[s+1], zL0=zLs[s], zR0=zRs[s], zL1=zLs[s+1], zR1=zRs[s+1], y0=hs[s], y1=hs[s+1];");
            sb.AppendLine("      const lp0=Math.min(lip, (zR0-zL0)*0.21), lp1=Math.min(lip, (zR1-zL1)*0.21);");
            sb.AppendLine("      // 1. Đáy: Trunking có đáy liền (0..t); Khay cáp (it.tray) đục lỗ xuyên thấu thật bằng Shape.holes ở dưới; Thang cáp (Ladder) có 2 mép gấp C-lip");
            sb.AppendLine("      if(!it.ladder && !it.tray){");
            sb.AppendLine("        addQ(posArr, [x0,0,zL0],[x0,0,zR0],[x1,0,zR1],[x1,0,zL1]);");
            sb.AppendLine("        addQ(posArr, [x0,t,zR0-t],[x0,t,zL0+t],[x1,t,zL1+t],[x1,t,zR1-t]);");
            sb.AppendLine("      } else if(it.ladder){");
            sb.AppendLine("        addQ(posArr, [x0,0,zR0-lp0],[x0,0,zR0],[x1,0,zR1],[x1,0,zR1-lp1]);");
            sb.AppendLine("        addQ(posArr, [x0,t,zR0],[x0,t,zR0-lp0],[x1,t,zR1-lp1],[x1,t,zR1]);");
            sb.AppendLine("        addQ(posArr, [x0,0,zL0],[x0,0,zL0+lp0],[x1,0,zL1+lp1],[x1,0,zL1]);");
            sb.AppendLine("        addQ(posArr, [x0,t,zL0+lp0],[x0,t,zL0],[x1,t,zL1],[x1,t,zL1+lp1]);");
            sb.AppendLine("      }");
            sb.AppendLine("      // 2. Thành bên PHẢI (+Z): Mặt ngoài + Mặt trong + Mép gấp C-lip trên");
            sb.AppendLine("      addQ(posArr, [x0,0,zR0],[x0,y0,zR0],[x1,y1,zR1],[x1,0,zR1]);");
            sb.AppendLine("      addQ(posArr, [x0,y0-t,zR0-t],[x0,t,zR0-t],[x1,t,zR1-t],[x1,y1-t,zR1-t]);");
            sb.AppendLine("      addQ(posArr, [x0,y0,zR0],[x0,y0,zR0-lp0],[x1,y1,zR1-lp1],[x1,y1,zR1]);");
            sb.AppendLine("      addQ(posArr, [x0,y0-t,zR0-lp0],[x0,y0-t,zR0-t],[x1,y1-t,zR1-t],[x1,y1-t,zR1-lp1]);");
            sb.AppendLine("      addQ(posArr, [x0,y0,zR0-lp0],[x0,y0-t,zR0-lp0],[x1,y1-t,zR1-lp1],[x1,y1,zR1-lp1]);");
            sb.AppendLine("      // 3. Thành bên TRÁI (-Z): Mặt ngoài + Mặt trong + Mép gấp C-lip trên");
            sb.AppendLine("      addQ(posArr, [x0,0,zL0],[x1,0,zL1],[x1,y1,zL1],[x0,y0,zL0]);");
            sb.AppendLine("      addQ(posArr, [x0,t,zL0+t],[x0,y0-t,zL0+t],[x1,y1-t,zL1+t],[x1,t,zL1+t]);");
            sb.AppendLine("      addQ(posArr, [x0,y0,zL0+lp0],[x0,y0,zL0],[x1,y1,zL1],[x1,y1,zL1+lp1]);");
            sb.AppendLine("      addQ(posArr, [x0,y0-t,zL0+t],[x0,y0-t,zL0+lp0],[x1,y1-t,zL1+lp1],[x1,y1-t,zL1+t]);");
            sb.AppendLine("      addQ(posArr, [x0,y0-t,zL0+lp0],[x0,y0,zL0+lp0],[x1,y1,zL1+lp1],[x1,y1-t,zL1+lp1]);");
            sb.AppendLine("      // 4. Nắp đậy 3 đoạn vát (dành cho Trunking)");
            sb.AppendLine("      addQ(lidArr, [x0,y0+0.004,zL0-0.002],[x0,y0+0.004,zR0+0.002],[x1,y1+0.004,zR1+0.002],[x1,y1+0.004,zL1-0.002]);");
            sb.AppendLine("      addQ(lidArr, [x0,y0-0.005,zR0+0.002],[x0,y0+0.004,zR0+0.002],[x1,y1+0.004,zR1+0.002],[x1,y1-0.005,zR1+0.002]);");
            sb.AppendLine("      addQ(lidArr, [x0,y0+0.004,zL0-0.002],[x0,y0-0.005,zL0-0.002],[x1,y1-0.005,zL1-0.002],[x1,y1+0.004,zL1-0.002]);");
            sb.AppendLine("    }");
            sb.AppendLine("    const bGeo=new THREE.BufferGeometry(); bGeo.setAttribute('position', new THREE.Float32BufferAttribute(posArr,3)); bGeo.computeVertexNormals();");
            sb.AppendLine("    const bm=new THREE.Mesh(bGeo,mainMat); bm.position.copy(a); bm.rotation.y=yaw; bm.castShadow=true; bm.receiveShadow=true; bm.userData=it; addCadEdges(bm); g.add(bm); pickables.push(bm);");
            sb.AppendLine("    // Bậc thang ngang ở giữa nếu là Thang cáp (Ladder)");
            sb.AppendLine("    if(it.ladder){ const midW=(w+w2)*0.5, midZ=eccZ*0.5; const rg=new THREE.Mesh(new THREE.BoxGeometry(0.028, 0.022, Math.max(0.04, midW-t*2)), mainMat); const dirN=dv.clone().normalize(), rightN=new THREE.Vector3().crossVectors(dirN,new THREE.Vector3(0,1,0)).normalize(); const midP=new THREE.Vector3().lerpVectors(a,b,0.5).addScaledVector(rightN, midZ); rg.position.set(midP.x, midP.y+0.014, midP.z); rg.rotation.y=yaw; rg.castShadow=true; rg.userData=it; g.add(rg); }");
            sb.AppendLine("    // Tấm đáy ĐỤC LỖ XUYÊN THẤU THẬT (Shape.holes + ExtrudeGeometry) bám chính xác cả Đồng tâm / Lệch trái / Lệch phải (Shape sy = -z)!");
            sb.AppendLine("    if(it.tray){ const bShp=new THREE.Shape(); const syL0=-(zLs[0]+t*0.5), syR0=-(zRs[0]-t*0.5), syL1=-(zLs[2]+t*0.5), syR1=-(zRs[2]-t*0.5); bShp.moveTo(0,syR0); bShp.lineTo(col1,syR0); bShp.lineTo(len-col2,syR1); bShp.lineTo(len,syR1); bShp.lineTo(len,syL1); bShp.lineTo(len-col2,syL1); bShp.lineTo(col1,syL0); bShp.lineTo(0,syL0); bShp.closePath(); const yRangeAt=(xx)=>{ if(xx<=col1) return [syR0,syL0]; if(xx>=len-col2) return [syR1,syL1]; const f=(xx-col1)/Math.max(0.001, len-col1-col2); return [syR0+(syR1-syR0)*f, syL0+(syL1-syL0)*f]; }; const holeL=Math.min(0.040, len*0.18); [0.18, 0.50, 0.82].forEach(frac=>{ const hx=len*frac; const rA=yRangeAt(hx-holeL*0.5), rB=yRangeAt(hx+holeL*0.5); const yMin=Math.max(rA[0],rB[0]), yMax=Math.min(rA[1],rB[1]); const curW=yMax-yMin; if(curW<0.025) return; const effLip=Math.min(lip, curW*0.18), usableW=curW-effLip*2-0.010; if(usableW<0.012) return; const cols=Math.max(1, Math.min(6, Math.floor(curW/0.075))); const holeW=Math.min(0.018, usableW/(cols*1.45)); if(holeW<0.006) return; const yMid=(yMin+yMax)*0.5; for(let c=0;c<cols;c++){ const hy=(cols===1)?yMid:(yMid-usableW*0.5+(c+0.5)*(usableW/cols)); if(hy-holeW*0.5>yMin+0.005 && hy+holeW*0.5<yMax-0.005) bShp.holes.push(makeStadiumPath(hx, hy, holeL, holeW)); } }); const bPlateGeo=new THREE.ExtrudeGeometry(bShp, {depth:t, bevelEnabled:false, curveSegments:5}); bPlateGeo.rotateX(-Math.PI*0.5); const bpm=new THREE.Mesh(bPlateGeo, mainMat); bpm.position.copy(a); bpm.rotation.y=yaw; bpm.castShadow=true; bpm.receiveShadow=true; bpm.userData=it; addCadEdges(bpm); g.add(bpm); pickables.push(bpm); }");
            sb.AppendLine("    if(!it.ladder && !it.tray){ const lGeo=new THREE.BufferGeometry(); lGeo.setAttribute('position', new THREE.Float32BufferAttribute(lidArr,3)); lGeo.computeVertexNormals(); const lm=new THREE.Mesh(lGeo, makeTrackedMat({color:'#d8e1eb',metalness:0.74,roughness:0.24}, it.color, false)); lm.position.copy(a); lm.rotation.y=yaw; lm.visible=showLid; lm.castShadow=true; lm.userData=it; addCadEdges(lm); g.add(lm); lidMeshes.push(lm); pickables.push(lm); }");
            sb.AppendLine("    return;");
            sb.AppendLine("  }");
            sb.AppendLine("  const spliceMat = makeTrackedMat({color:'#7d8b99', metalness:0.85, roughness:0.30}, '#0284c7', false);");
            sb.AppendLine("  const darkSlotMat = makeTrackedMat({color:'#1e293b', metalness:0.15, roughness:0.88}, '#0f172a', false);");
            sb.AppendLine("  if(it.ladder){");
            sb.AppendLine("    const leftC=[[-hw+lip,t],[-hw,t],[-hw,h],[-hw+lip,h],[-hw+lip,h-t],[-hw+t,h-t],[-hw+t,t],[-hw+lip,t]];");
            sb.AppendLine("    const rightC=[[hw-lip,t],[hw,t],[hw,h],[hw-lip,h],[hw-lip,h-t],[hw-t,h-t],[hw-t,t],[hw-lip,t]];");
            sb.AppendLine("    const rollRad = ((it.rollDeg || 0) * Math.PI) / 180;");
            sb.AppendLine("    [leftC,rightC].forEach(prof=>{ const geo=buildSweptProfileGeo(pts,prof,false,rollRad,h*0.5); if(!geo) return; const m=new THREE.Mesh(geo,mainMat); m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m); });");
            sb.AppendLine("  } else if(it.tray){");
            sb.AppendLine("    // KHAY CÁP ĐỘT LỖ XUYÊN THẤU THẬT (2 thành bên chữ C + tấm đáy đục lỗ xuyên thấu bằng Shape.holes!)");
            sb.AppendLine("    const rollRad = ((it.rollDeg || 0) * Math.PI) / 180;");
            sb.AppendLine("    const leftC=[[-hw+lip,0],[-hw,0],[-hw,h],[-hw+lip,h],[-hw+lip,h-t],[-hw+t,h-t],[-hw+t,t],[-hw+lip,t]];");
            sb.AppendLine("    const rightC=[[hw-lip,0],[hw,0],[hw,h],[hw-lip,h],[hw-lip,h-t],[hw-t,h-t],[hw-t,t],[hw-lip,t]];");
            sb.AppendLine("    [leftC,rightC].forEach(prof=>{ const geo=buildSweptProfileGeo(pts,prof,false,rollRad,h*0.5); if(!geo) return; const m=new THREE.Mesh(geo,mainMat); m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m); });");
            sb.AppendLine("  } else {");
            sb.AppendLine("    const rollRad = ((it.rollDeg || 0) * Math.PI) / 180;");
            sb.AppendLine("    const uProf=[[-hw+lip,h-t],[-hw+lip,h],[-hw,h],[-hw,0],[hw,0],[hw,h],[hw-lip,h],[hw-lip,h-t],[hw-t,h-t],[hw-t,t],[-hw+t,t],[-hw+t,h-t]];");
            sb.AppendLine("    const geo=buildSweptProfileGeo(pts,uProf,true,rollRad,h*0.5); if(geo){ const m=new THREE.Mesh(geo,mainMat); m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m); }");
            sb.AppendLine("    const lidProf=[[-hw-0.002,h-0.008],[-hw-0.002,h+0.004],[hw+0.002,h+0.004],[hw+0.002,h-0.008]]; const lgeo=buildSweptProfileGeo(pts,lidProf,false,rollRad,h*0.5); if(lgeo){ const lm=new THREE.Mesh(lgeo, makeTrackedMat({color:'#d8e1eb',metalness:0.74,roughness:0.24}, it.color, false)); lm.visible=showLid; lm.castShadow=true; lm.userData=it; addCadEdges(lm); g.add(lm); lidMeshes.push(lm); pickables.push(lm); }");
            sb.AppendLine("  }");
            sb.AppendLine("  let accDist=0, nextRung=0.14, nextSlot=0.09, nextSplice=2.5;");
            sb.AppendLine("  const rungGeo = it.ladder ? new THREE.BoxGeometry(0.028, 0.022, w-t*2) : null;");
            sb.AppendLine("  const slotGeo = it.tray ? makeStadiumSlotGeo(0.044, t+0.005, Math.min(0.022, w*0.16)) : null;");
            sb.AppendLine("  const spliceGeo = new THREE.BoxGeometry(0.09, h*0.68, 0.004);");
            sb.AppendLine("  const rungMats=[], slotMats=[], up=new THREE.Vector3(0,1,0);");
            sb.AppendLine("  const rRad = ((it.rollDeg || 0) * Math.PI) / 180, cR = Math.cos(rRad), sR = Math.sin(rRad);");
            sb.AppendLine("  for(let i=0;i<pts.length-1;i++){");
            sb.AppendLine("    const a=pts[i], b=pts[i+1], segV=new THREE.Vector3().subVectors(b,a), segL=segV.length(); if(segL<0.005) continue;");
            sb.AppendLine("    const dir=segV.clone().normalize(), yaw=Math.atan2(-dir.z,dir.x);");
            sb.AppendLine("    const right=(Math.abs(dir.y)<0.99)?new THREE.Vector3().crossVectors(dir,up).normalize():new THREE.Vector3(0,0,1);");
            sb.AppendLine("    // Hệ trục trực chuẩn (dir, segUp, right) đúng 100% cho mọi đoạn dốc 45° / Z-offset / trục đứng / lật áp tường — KHÔNG BAO GIỜ xoắn lệch tấm đáy!");
            sb.AppendLine("    const segUp=new THREE.Vector3().crossVectors(right,dir).normalize();");
            sb.AppendLine("    const rRight = right.clone().multiplyScalar(cR).addScaledVector(segUp, sR);");
            sb.AppendLine("    const rUp = right.clone().multiplyScalar(-sR).addScaledVector(segUp, cR);");
            sb.AppendLine("    const qSeg = new THREE.Quaternion().setFromRotationMatrix(new THREE.Matrix4().makeBasis(dir, rUp, rRight));");
            sb.AppendLine("    if(it.ladder){ while(nextRung<=accDist+segL){ const p=new THREE.Vector3().lerpVectors(a,b,(nextRung-accDist)/segL); const rp=p.clone().addScaledVector(segUp,h*0.5).addScaledVector(rUp, 0.014-h*0.5); rungMats.push(new THREE.Matrix4().compose(rp, qSeg, new THREE.Vector3(1,1,1))); nextRung+=0.25; } }");
            sb.AppendLine("    if(it.tray){ const pGeo=makePerforatedPlateGeo(segL, Math.max(0.04, w-t*2), t, lip, 0.044, Math.min(0.020, w*0.14), 0.13); const midP=new THREE.Vector3().lerpVectors(a,b,0.5); const pm=new THREE.Mesh(pGeo, mainMat); pm.quaternion.setFromRotationMatrix(new THREE.Matrix4().makeBasis(dir, rRight.clone().negate(), rUp)); pm.position.copy(midP).addScaledVector(segUp, h*0.5).addScaledVector(rUp, t*0.5-h*0.5); pm.castShadow=true; pm.receiveShadow=true; pm.userData=it; g.add(pm); pickables.push(pm); }");
            sb.AppendLine("    while(nextSplice<=accDist+segL-0.18){ const p=new THREE.Vector3().lerpVectors(a,b,(nextSplice-accDist)/segL); [-1,1].forEach(s=>{ const sm=new THREE.Mesh(spliceGeo,spliceMat); sm.position.copy(p).addScaledVector(segUp,h*0.5).addScaledVector(rRight,s*(hw+0.002)); sm.quaternion.copy(qSeg); sm.userData=it; g.add(sm); }); nextSplice+=2.5; }");
            sb.AppendLine("    accDist+=segL;");
            sb.AppendLine("  }");
            sb.AppendLine("  if(rungMats.length){ const inst=new THREE.InstancedMesh(rungGeo,mainMat,rungMats.length); rungMats.forEach((m,i)=>inst.setMatrixAt(i,m)); inst.castShadow=true; inst.userData=it; g.add(inst); }");
            sb.AppendLine("  if(slotMats.length){ const inst=new THREE.InstancedMesh(slotGeo,darkSlotMat,slotMats.length); slotMats.forEach((m,i)=>inst.setMatrixAt(i,m)); inst.userData=it; g.add(inst); }");
            sb.AppendLine("}");
            sb.AppendLine("");
            sb.AppendLine("function ptInPoly2D(px, pz, poly){");
            sb.AppendLine("  let inside = false;");
            sb.AppendLine("  for(let i=0, j=poly.length-1; i<poly.length; j=i++){");
            sb.AppendLine("    const xi=poly[i].x, zi=poly[i].z, xj=poly[j].x, zj=poly[j].z;");
            sb.AppendLine("    if(((zi>pz)!==(zj>pz)) && (px < (xj-xi)*(pz-zi)/(zj-zi+1e-9)+xi)) inside = !inside;");
            sb.AppendLine("  } return inside;");
            sb.AppendLine("}");
            sb.AppendLine("function distPtToSeg2D(px, pz, ax, az, bx, bz){");
            sb.AppendLine("  const vx=bx-ax, vz=bz-az, wx=px-ax, wz=pz-az, d2=vx*vx+vz*vz;");
            sb.AppendLine("  let t = d2>1e-9 ? (wx*vx+wz*vz)/d2 : 0; t = Math.max(0, Math.min(1, t));");
            sb.AppendLine("  return Math.hypot(px-(ax+t*vx), pz-(az+t*vz));");
            sb.AppendLine("}");
            sb.AppendLine("function buildPolySlabGeo(pts3D, yBot, yTop){");
            sb.AppendLine("  const n = pts3D.length; if(n < 3) return null;");
            sb.AppendLine("  const contour = pts3D.map(v => new THREE.Vector2(v.x, v.z));");
            sb.AppendLine("  const tris = THREE.ShapeUtils.triangulateShape(contour, []);");
            sb.AppendLine("  const pos = [], idx = [];");
            sb.AppendLine("  for(let i=0;i<n;i++) pos.push(pts3D[i].x, yBot, pts3D[i].z);");
            sb.AppendLine("  for(let i=0;i<n;i++) pos.push(pts3D[i].x, yTop, pts3D[i].z);");
            sb.AppendLine("  tris.forEach(tr => { idx.push(tr[0], tr[2], tr[1]); idx.push(n+tr[0], n+tr[1], n+tr[2]); });");
            sb.AppendLine("  for(let i=0;i<n;i++){ const j=(i+1)%n; idx.push(i,j,n+j, i,n+j,n+i); }");
            sb.AppendLine("  const geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(pos,3)); geo.setIndex(idx); geo.computeVertexNormals(); return geo;");
            sb.AppendLine("}");
            sb.AppendLine("function buildTrayFittingPoly(it, g, toV){");
            sb.AppendLine("  const raw = (it.poly||[]).map(toV); const n = raw.length; if(n < 3) return;");
            sb.AppendLine("  const w = Math.max(0.06, it.w||0.3), h = Math.max(0.04, it.h||0.1), t = Math.max(0.003, Math.min(0.006, w*0.015)), lip = Math.min(0.022, w*0.11);");
            sb.AppendLine("  const y0 = raw[0].y;");
            sb.AppendLine("  let area2 = 0; for(let i=0;i<n;i++){ const j=(i+1)%n; area2 += raw[i].x*raw[j].z - raw[j].x*raw[i].z; }");
            sb.AppendLine("  const sign = area2 >= 0 ? 1 : -1;");
            sb.AppendLine("  const openSet = new Set(it.openEdges || []);");
            sb.AppendLine("  const mainMat = makeTrackedMat(getRealisticSpec(it), it.color, false);");
            sb.AppendLine("  const darkSlotMat = makeTrackedMat({color:'#1e293b', metalness:0.15, roughness:0.88}, '#0f172a', false);");
            sb.AppendLine("  const polyCCW = area2 >= 0 ? raw : raw.slice().reverse();");
            sb.AppendLine("  if(!it.ladder && !it.tray){");
            sb.AppendLine("    const bGeo = buildPolySlabGeo(polyCCW, y0, y0 + t);");
            sb.AppendLine("    if(bGeo){ const bm=new THREE.Mesh(bGeo,mainMat); bm.castShadow=true; bm.receiveShadow=true; bm.userData=it; addCadEdges(bm); g.add(bm); pickables.push(bm); }");
            sb.AppendLine("    const lGeo = buildPolySlabGeo(polyCCW, y0 + h - 0.004, y0 + h + 0.004);");
            sb.AppendLine("    if(lGeo){ const lm=new THREE.Mesh(lGeo, makeTrackedMat({color:'#d8e1eb',metalness:0.74,roughness:0.24}, it.color, false)); lm.visible=showLid; lm.castShadow=true; lm.userData=it; addCadEdges(lm); g.add(lm); lidMeshes.push(lm); pickables.push(lm); }");
            sb.AppendLine("  }");
            sb.AppendLine("  const inN = [];");
            sb.AppendLine("  for(let i=0;i<n;i++){ const j=(i+1)%n, tx=raw[j].x-raw[i].x, tz=raw[j].z-raw[i].z, L=Math.hypot(tx,tz)||1; inN.push({x:(-tz/L)*sign, z:(tx/L)*sign}); }");
            sb.AppendLine("  function getMiterOffset(k, dist){");
            sb.AppendLine("    const prev=(k-1+n)%n, cPrev=!openSet.has(prev), cCurr=!openSet.has(k);");
            sb.AppendLine("    let mx=0, mz=0;");
            sb.AppendLine("    if(cPrev && cCurr){ const d=1+(inN[prev].x*inN[k].x+inN[prev].z*inN[k].z); const s = d>0.35 ? dist/d : dist; mx=(inN[prev].x+inN[k].x)*s; mz=(inN[prev].z+inN[k].z)*s; }");
            sb.AppendLine("    else if(cCurr){ mx=inN[k].x*dist; mz=inN[k].z*dist; }");
            sb.AppendLine("    else if(cPrev){ mx=inN[prev].x*dist; mz=inN[prev].z*dist; }");
            sb.AppendLine("    return {x:raw[k].x+mx, z:raw[k].z+mz};");
            sb.AppendLine("  }");
            sb.AppendLine("  const pos=[], idx=[];");
            sb.AppendLine("  function addWallQuad(ax,az,ay, bx,bz,by, cx,cz,cy, dx,dz,dy){ const k=pos.length/3; pos.push(ax,ay,az, bx,by,bz, cx,cy,cz, dx,dy,dz); idx.push(k,k+1,k+2, k,k+2,k+3); }");
            sb.AppendLine("  const yB = it.ladder ? y0+t : y0;");
            sb.AppendLine("  for(let i=0;i<n;i++){");
            sb.AppendLine("    if(openSet.has(i)) continue;");
            sb.AppendLine("    const j=(i+1)%n;");
            sb.AppendLine("    const p0=raw[i], p1=raw[j], q0=getMiterOffset(i,t), q1=getMiterOffset(j,t), l0=getMiterOffset(i,lip), l1=getMiterOffset(j,lip);");
            sb.AppendLine("    addWallQuad(p0.x,p0.z,yB, p1.x,p1.z,yB, p1.x,p1.z,y0+h, p0.x,p0.z,y0+h);");
            sb.AppendLine("    addWallQuad(q0.x,q0.z,y0+h-t, q1.x,q1.z,y0+h-t, q1.x,q1.z,y0+t, q0.x,q0.z,y0+t);");
            sb.AppendLine("    addWallQuad(p0.x,p0.z,y0+h, p1.x,p1.z,y0+h, l1.x,l1.z,y0+h, l0.x,l0.z,y0+h);");
            sb.AppendLine("    addWallQuad(l0.x,l0.z,y0+h, l1.x,l1.z,y0+h, l1.x,l1.z,y0+h-t, l0.x,l0.z,y0+h-t);");
            sb.AppendLine("    if(it.ladder) addWallQuad(q0.x,q0.z,yB, q1.x,q1.z,yB, l1.x,l1.z,yB, l0.x,l0.z,yB);");
            sb.AppendLine("  }");
            sb.AppendLine("  if(pos.length){");
            sb.AppendLine("    const wGeo=new THREE.BufferGeometry(); wGeo.setAttribute('position', new THREE.Float32BufferAttribute(pos,3)); wGeo.setIndex(idx); wGeo.computeVertexNormals();");
            sb.AppendLine("    const wm=new THREE.Mesh(wGeo,mainMat); wm.castShadow=true; wm.receiveShadow=true; wm.userData=it; addCadEdges(wm); g.add(wm); pickables.push(wm);");
            sb.AppendLine("  }");
            sb.AppendLine("  if(it.tray || it.ladder){");
            sb.AppendLine("    let minX=1e9, maxX=-1e9, minZ=1e9, maxZ=-1e9; raw.forEach(v=>{ minX=Math.min(minX,v.x); maxX=Math.max(maxX,v.x); minZ=Math.min(minZ,v.z); maxZ=Math.max(maxZ,v.z); });");
            sb.AppendLine("    const pts3 = (it.pts||[]).map(toV), up=new THREE.Vector3(0,1,0);");
            sb.AppendLine("    const itemsMats = [];");
            sb.AppendLine("    const itemGeo = it.ladder ? new THREE.BoxGeometry(0.028, 0.020, Math.max(0.05, w-t*2.4)) : new THREE.BoxGeometry(0.042, 0.006, Math.min(0.022, w*0.16));");
            sb.AppendLine("    const cols = Math.max(2, Math.min(6, Math.floor(w/0.075)));");
            sb.AppendLine("    const stepA = it.ladder ? 0.22 : 0.13;");
            sb.AppendLine("    const margin = it.ladder ? (t+0.025) : (lip+0.022);");
            sb.AppendLine("    const placedPts = [];");
            sb.AppendLine("    function tooClose(px, pz, dMin){ for(let k=0;k<placedPts.length;k++){ if(Math.hypot(px-placedPts[k][0], pz-placedPts[k][1]) < dMin) return true; } return false; }");
            sb.AppendLine("    function nearClosedWall(px, pz, m){ for(let i=0;i<n;i++){ if(openSet.has(i)) continue; const j=(i+1)%n; if(distPtToSeg2D(px,pz,raw[i].x,raw[i].z,raw[j].x,raw[j].z) < m) return true; } return false; }");
            sb.AppendLine("    const baseRungSpan = Math.max(0.04, w - t*2.4);");
            sb.AppendLine("    function clipRungSpan(cx, cz, rx, rz, maxR){");
            sb.AppendLine("      let tPos = 1e9, tNeg = 1e9;");
            sb.AppendLine("      for(let i=0;i<n;i++){");
            sb.AppendLine("        const j=(i+1)%n, ax=raw[i].x, az=raw[i].z, bx=raw[j].x, bz=raw[j].z;");
            sb.AppendLine("        const sx=bx-ax, sz=bz-az, den=rx*sz - rz*sx; if(Math.abs(den)<1e-7) continue;");
            sb.AppendLine("        const qpx=ax-cx, qpz=az-cz, tt=(qpx*sz - qpz*sx)/den, uu=(qpx*rz - qpz*rx)/den;");
            sb.AppendLine("        if(uu>=-0.02 && uu<=1.02){ if(tt>0.01 && tt<tPos) tPos=tt; if(tt<-0.01 && -tt<tNeg) tNeg=-tt; }");
            sb.AppendLine("      }");
            sb.AppendLine("      if(tPos>maxR || tNeg>maxR) return null;");
            sb.AppendLine("      const span = (tPos + tNeg) - t*2.2; if(span < 0.04) return null;");
            sb.AppendLine("      return { off: (tPos - tNeg)*0.5, span: span };");
            sb.AppendLine("    }");
            sb.AppendLine("    const trayHoles = [];");
            sb.AppendLine("    const isBranchFit = (pts3.length===5 || pts3.length===7);");
            sb.AppendLine("    if(!isBranchFit && pts3.length>=2){");
            sb.AppendLine("      // Co cong / Co vát 90° & 45° / Côn thu (CẢ Thang cáp lẫn Khay cáp): rải liên tục dọc theo tổng chiều dài cung cong!");
            sb.AppendLine("      let totalL = 0; for(let si=0; si<pts3.length-1; si++){ totalL += pts3[si].distanceTo(pts3[si+1]); }");
            sb.AppendLine("      const targetPitch = it.ladder ? 0.17 : 0.12;");
            sb.AppendLine("      const nSteps = Math.max(2, Math.round(totalL / targetPitch));");
            sb.AppendLine("      const stepR = totalL / (nSteps + 1);");
            sb.AppendLine("      let acc = 0, nextS = stepR;");
            sb.AppendLine("      const segColsC = Math.max(1, Math.min(6, Math.floor(w/0.075)));");
            sb.AppendLine("      const spanWC = Math.max(0.03, w - lip*2);");
            sb.AppendLine("      for(let si=0; si<pts3.length-1; si++){");
            sb.AppendLine("        const a=pts3[si], b=pts3[si+1], dv=new THREE.Vector3().subVectors(b,a), sl=dv.length(); if(sl<0.005) continue;");
            sb.AppendLine("        const dir=dv.clone().normalize(), yaw=Math.atan2(-dir.z,dir.x), right=new THREE.Vector3().crossVectors(dir,up).normalize();");
            sb.AppendLine("        while(nextS <= acc + sl && nextS <= totalL - 0.035){");
            sb.AppendLine("          const frac = Math.max(0, Math.min(1, (nextS - acc) / sl));");
            sb.AppendLine("          const cp = new THREE.Vector3().lerpVectors(a, b, frac);");
            sb.AppendLine("          if(it.ladder){");
            sb.AppendLine("            if(ptInPoly2D(cp.x, cp.z, raw)){");
            sb.AppendLine("              const cl = clipRungSpan(cp.x, cp.z, right.x, right.z, Math.max(w, it.bw||w)*0.95);");
            sb.AppendLine("              if(cl){ const rPos=cp.clone().addScaledVector(right, cl.off); itemsMats.push(new THREE.Matrix4().compose(new THREE.Vector3(rPos.x, y0+0.014, rPos.z), new THREE.Quaternion().setFromAxisAngle(up, yaw), new THREE.Vector3(1, 1, cl.span/baseRungSpan))); }");
            sb.AppendLine("            }");
            sb.AppendLine("          } else {");
            sb.AppendLine("            for(let c=0; c<segColsC; c++){");
            sb.AppendLine("              const off = (segColsC===1) ? 0 : (-spanWC*0.5 + (c+0.5)*(spanWC/segColsC));");
            sb.AppendLine("              const sp = cp.clone().addScaledVector(right, off);");
            sb.AppendLine("              if(ptInPoly2D(sp.x, sp.z, raw) && !nearClosedWall(sp.x, sp.z, margin+0.012) && !tooClose(sp.x, sp.z, 0.052)){");
            sb.AppendLine("                placedPts.push([sp.x, sp.z]);");
            sb.AppendLine("                trayHoles.push({x:sp.x, y:-sp.z, ang:yaw, L:0.042, W:Math.min(0.020, w*0.14)});");
            sb.AppendLine("              }");
            sb.AppendLine("            }");
            sb.AppendLine("          }");
            sb.AppendLine("          nextS += stepR;");
            sb.AppendLine("        }");
            sb.AppendLine("        acc += sl;");
            sb.AppendLine("      }");
            sb.AppendLine("    } else {");
            sb.AppendLine("      for(let si=0; si<pts3.length-1; si++){");
            sb.AppendLine("        if((si===2 && pts3.length===5) || ((si===2 || si===4) && pts3.length===7)) continue;");
            sb.AppendLine("        let segW = w;");
            sb.AppendLine("        if(it.crossW && it.crossW.length===4 && pts3.length===7){ segW = (si===0 ? it.crossW[0] : (si===1 ? it.crossW[1] : (si===3 ? it.crossW[2] : it.crossW[3]))); }");
            sb.AppendLine("        else if(si===pts3.length-2 && it.bw>0.05){ segW = it.bw; }");
            sb.AppendLine("        const segCols = Math.max(1, Math.min(6, Math.floor(segW/0.075)));");
            sb.AppendLine("        const rungScaleZ = Math.max(0.04, segW - t*2.4) / baseRungSpan;");
            sb.AppendLine("        const a=pts3[si], b=pts3[si+1], dv=new THREE.Vector3().subVectors(b,a), sl=dv.length(); if(sl<0.04) continue;");
            sb.AppendLine("        const dir=dv.clone().normalize(), yaw=Math.atan2(-dir.z,dir.x), right=new THREE.Vector3().crossVectors(dir,up).normalize();");
            sb.AppendLine("        const sStart = it.ladder ? Math.min(0.09, sl*0.45) : stepA*0.6;");
            sb.AppendLine("        for(let s=sStart; s<=sl-0.04; s+=stepA){");
            sb.AppendLine("          const cp=new THREE.Vector3().lerpVectors(a,b,s/sl);");
            sb.AppendLine("          if(it.ladder){ if(ptInPoly2D(cp.x,cp.z,raw) && !nearClosedWall(cp.x,cp.z,t+0.025) && !tooClose(cp.x,cp.z,0.14)){ placedPts.push([cp.x,cp.z]); const cl=clipRungSpan(cp.x,cp.z,right.x,right.z,segW*0.75); const scZ=cl?(cl.span/baseRungSpan):rungScaleZ; const rp=cl?cp.clone().addScaledVector(right,cl.off):cp; itemsMats.push(new THREE.Matrix4().compose(new THREE.Vector3(rp.x,y0+0.014,rp.z), new THREE.Quaternion().setFromAxisAngle(up,yaw), new THREE.Vector3(1,1,scZ))); } }");
            sb.AppendLine("          else { const spanW = Math.max(0.03, segW - lip*2); for(let c=0;c<segCols;c++){ const off = (segCols===1)?0:(-spanW*0.5 + (c+0.5)*(spanW/segCols)); const sp=cp.clone().addScaledVector(right, off); if(ptInPoly2D(sp.x,sp.z,raw) && !nearClosedWall(sp.x,sp.z,margin+0.012) && !tooClose(sp.x,sp.z,0.055)){ placedPts.push([sp.x,sp.z]); trayHoles.push({x:sp.x, y:-sp.z, ang:yaw, L:0.042, W:Math.min(0.020, segW*0.14)}); } } }");
            sb.AppendLine("        }");
            sb.AppendLine("      }");
            sb.AppendLine("    }");
            sb.AppendLine("    if(it.ladder && itemsMats.length){ const inst=new THREE.InstancedMesh(itemGeo, mainMat, itemsMats.length); itemsMats.forEach((m,i)=>inst.setMatrixAt(i,m)); inst.castShadow=true; inst.userData=it; g.add(inst); }");
            sb.AppendLine("    if(it.tray){ const bShp=new THREE.Shape(); polyCCW.forEach((v,i)=>{ if(i===0) bShp.moveTo(v.x,-v.z); else bShp.lineTo(v.x,-v.z); }); bShp.closePath(); trayHoles.forEach(hl=>{ bShp.holes.push(makeStadiumPathRot(hl.x, hl.y, hl.L, hl.W, hl.ang)); }); const bGeo=new THREE.ExtrudeGeometry(bShp, {depth:t, bevelEnabled:false, curveSegments:5}); bGeo.rotateX(-Math.PI*0.5); bGeo.translate(0, y0, 0); const bm=new THREE.Mesh(bGeo, mainMat); bm.castShadow=true; bm.receiveShadow=true; bm.userData=it; addCadEdges(bm); g.add(bm); pickables.push(bm); }");
            sb.AppendLine("  }");
            sb.AppendLine("}");

            sb.AppendLine("function buildSmoothTubeGeo(pts, r, radSegs){");
            sb.AppendLine("  const clean=[pts[0]]; for(let i=1;i<pts.length;i++){ if(pts[i].distanceTo(clean[clean.length-1])>0.0005) clean.push(pts[i]); }");
            sb.AppendLine("  if(clean.length<2) return null;");
            sb.AppendLine("  const n=clean.length, tans=[], nrms=[], bins=[];");
            sb.AppendLine("  for(let i=0;i<n;i++){");
            sb.AppendLine("    let t;");
            sb.AppendLine("    if(i===0) t=new THREE.Vector3().subVectors(clean[1],clean[0]).normalize();");
            sb.AppendLine("    else if(i===n-1) t=new THREE.Vector3().subVectors(clean[n-1],clean[n-2]).normalize();");
            sb.AppendLine("    else { const t0=new THREE.Vector3().subVectors(clean[i],clean[i-1]).normalize(), t1=new THREE.Vector3().subVectors(clean[i+1],clean[i]).normalize(); t=t0.add(t1); if(t.lengthSq()<1e-6) t=t1; else t.normalize(); }");
            sb.AppendLine("    tans.push(t);");
            sb.AppendLine("  }");
            sb.AppendLine("  let n0=Math.abs(tans[0].y)<0.9?new THREE.Vector3(0,1,0):new THREE.Vector3(1,0,0);");
            sb.AppendLine("  let b0=new THREE.Vector3().crossVectors(tans[0], n0).normalize(); n0=new THREE.Vector3().crossVectors(b0, tans[0]).normalize();");
            sb.AppendLine("  nrms.push(n0); bins.push(b0);");
            sb.AppendLine("  for(let i=1;i<n;i++){");
            sb.AppendLine("    const q=new THREE.Quaternion().setFromUnitVectors(tans[i-1], tans[i]);");
            sb.AppendLine("    const ni=nrms[i-1].clone().applyQuaternion(q).normalize();");
            sb.AppendLine("    const bi=new THREE.Vector3().crossVectors(tans[i], ni).normalize();");
            sb.AppendLine("    nrms.push(ni); bins.push(bi);");
            sb.AppendLine("  }");
            sb.AppendLine("  const pos=[], nrm=[], idx=[], rs=radSegs||24;");
            sb.AppendLine("  for(let i=0;i<n;i++){");
            sb.AppendLine("    const p=clean[i], ni=nrms[i], bi=bins[i];");
            sb.AppendLine("    for(let j=0;j<=rs;j++){");
            sb.AppendLine("      const a=(j/rs)*Math.PI*2, ca=Math.cos(a), sa=Math.sin(a);");
            sb.AppendLine("      const nx=ni.x*ca+bi.x*sa, ny=ni.y*ca+bi.y*sa, nz=ni.z*ca+bi.z*sa;");
            sb.AppendLine("      pos.push(p.x+nx*r, p.y+ny*r, p.z+nz*r); nrm.push(nx, ny, nz);");
            sb.AppendLine("    }");
            sb.AppendLine("  }");
            sb.AppendLine("  const stride=rs+1;");
            sb.AppendLine("  for(let i=0;i<n-1;i++){ for(let j=0;j<rs;j++){ const a=i*stride+j, b=(i+1)*stride+j, c=(i+1)*stride+j+1, d=i*stride+j+1; idx.push(a,d,b, b,d,c); } }");
            sb.AppendLine("  const geo=new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(pos,3)); geo.setAttribute('normal', new THREE.Float32BufferAttribute(nrm,3)); geo.setIndex(idx);");
            sb.AppendLine("  return geo;");
            sb.AppendLine("}");
            sb.AppendLine("function buildPipeRun(it, g, toV){");
            sb.AppendLine("  let pts=it.pts.map(toV); if(pts.length<2) return; const r=Math.max(0.008,(it.d||0.02)*0.5), mat=makeTrackedMat(getRealisticSpec(it), it.color, false), holder=new THREE.Group(), up=new THREE.Vector3(0,1,0);");
            sb.AppendLine("  if(it.flex && pts.length>=3){ const crv=new THREE.CatmullRomCurve3(pts); pts=crv.getPoints(Math.max(24, pts.length*12)); }");
            sb.AppendLine("  if(pts.length>=3){");
            sb.AppendLine("    const tGeo=buildSmoothTubeGeo(pts, r, 24);");
            sb.AppendLine("    if(tGeo){ const m=new THREE.Mesh(tGeo, mat); m.castShadow=true; m.receiveShadow=true; m.userData=it; holder.add(m); pickables.push(m); }");
            sb.AppendLine("    if(it.flex){ const flexRings=[], ringGeo=new THREE.TorusGeometry(r*1.12, Math.max(0.0022,r*0.18), 6, 16); for(let i=0;i<pts.length-1;i++){ const a=pts[i], b=pts[i+1], dv=new THREE.Vector3().subVectors(b,a), len=dv.length(); if(len<0.003) continue; const dir=dv.clone().normalize(), qR=new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0,0,1), dir); for(let dp=0.015;dp<len;dp+=0.026) flexRings.push(new THREE.Matrix4().compose(a.clone().addScaledVector(dir,dp), qR, new THREE.Vector3(1,1,1))); } if(flexRings.length){ const inst=new THREE.InstancedMesh(ringGeo,mat,flexRings.length); flexRings.forEach((m,i)=>inst.setMatrixAt(i,m)); holder.add(inst); } }");
            sb.AppendLine("    g.add(holder); return;");
            sb.AppendLine("  }");
            sb.AppendLine("  const flexRings=[], ringGeo=it.flex?new THREE.TorusGeometry(r*1.12, Math.max(0.0022,r*0.18), 6, 14):null;");
            sb.AppendLine("  for(let i=0;i<pts.length-1;i++){");
            sb.AppendLine("    const a=pts[i], b=pts[i+1], dv=new THREE.Vector3().subVectors(b,a), len=dv.length(); if(len<0.003) continue; const dir=dv.clone().normalize();");
            sb.AppendLine("    const seg=new THREE.Mesh(new THREE.CylinderGeometry(r,r,len,22), mat); seg.position.addVectors(a,b).multiplyScalar(0.5); seg.quaternion.setFromUnitVectors(up,dir); seg.castShadow=true; seg.userData=it; holder.add(seg); pickables.push(seg); pipeNodes.push({mesh:seg,isPipe:true});");
            sb.AppendLine("    if(it.flex){ const qR=new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0,0,1), dir); for(let dp=0.02;dp<len-0.01;dp+=0.026) flexRings.push(new THREE.Matrix4().compose(a.clone().addScaledVector(dir,dp), qR, new THREE.Vector3(1,1,1))); }");
            sb.AppendLine("  }");
            sb.AppendLine("  if(flexRings.length){ const inst=new THREE.InstancedMesh(ringGeo,mat,flexRings.length); flexRings.forEach((m,i)=>inst.setMatrixAt(i,m)); holder.add(inst); }");
            sb.AppendLine("  g.add(holder);");
            sb.AppendLine("}");

            sb.AppendLine("function createTdcFlangeGroup(fw, fh, flgMat, boltMat, xOff, addBolts){");
            sb.AppendLine("  const fg=new THREE.Group(), lip=0.028, thk=0.018, hw=fw*0.5, hh=fh*0.5;");
            sb.AppendLine("  const tB=new THREE.Mesh(new THREE.BoxGeometry(thk,lip,fw+lip*2),flgMat); tB.position.set(xOff,hh+lip*0.5,0); fg.add(tB);");
            sb.AppendLine("  const bB=new THREE.Mesh(new THREE.BoxGeometry(thk,lip,fw+lip*2),flgMat); bB.position.set(xOff,-hh-lip*0.5,0); fg.add(bB);");
            sb.AppendLine("  const lB=new THREE.Mesh(new THREE.BoxGeometry(thk,fh,lip),flgMat); lB.position.set(xOff,0,hw+lip*0.5); fg.add(lB);");
            sb.AppendLine("  const rB=new THREE.Mesh(new THREE.BoxGeometry(thk,fh,lip),flgMat); rB.position.set(xOff,0,-hw-lip*0.5); fg.add(rB);");
            sb.AppendLine("  if(addBolts && boltMat){ [[-1,-1],[1,-1],[-1,1],[1,1]].forEach(c=>{ const k=new THREE.Mesh(new THREE.BoxGeometry(thk+0.006,0.034,0.034),boltMat); k.position.set(xOff,c[0]*(hh+lip*0.48),c[1]*(hw+lip*0.48)); fg.add(k); }); if(fw>=0.38){ const cl=new THREE.Mesh(new THREE.BoxGeometry(thk+0.008,0.022,0.045),boltMat); cl.position.set(xOff,hh+lip*0.6,0); fg.add(cl); } }");
            sb.AppendLine("  return fg;");
            sb.AppendLine("}");
            sb.AppendLine("function buildDuctRun(it, g, toV){");
            sb.AppendLine("  const pts=it.pts.map(toV); if(pts.length<2) return;");
            sb.AppendLine("  const w1=Math.max(0.08,it.w||0.4), h1=Math.max(0.06,it.h||0.25);");
            sb.AppendLine("  const w2=(it.w2 && it.w2>0.05)?it.w2:w1, h2=(it.h2 && it.h2>0.05)?it.h2:h1;");
            sb.AppendLine("  const isTaper=(Math.abs(w2-w1)>0.005 || Math.abs(h2-h1)>0.005) && pts.length===2;");
            sb.AppendLine("  const mat=makeTrackedMat(getHvacMetallicSpec(it), it.color, false);");
            sb.AppendLine("  const flgMat=makeTrackedMat({color:'#64748b',metalness:0.86,roughness:0.22}, '#334155', false);");
            sb.AppendLine("  const boltMat=makeTrackedMat({color:'#334155',metalness:0.92,roughness:0.18}, '#1e293b', false);");
            sb.AppendLine("  function addTdcFlange(pos, yaw, fw, fh, dirSign){ const fg=createTdcFlangeGroup(fw, fh, flgMat, boltMat, dirSign*0.009, true); fg.position.set(pos.x, pos.y+fh*0.5, pos.z); fg.rotation.y=yaw; g.add(fg); }");
            sb.AppendLine("  if(isTaper){");
            sb.AppendLine("    const a=pts[0], b=pts[1], dv=new THREE.Vector3().subVectors(b,a), len=dv.length(); if(len<0.02) return;");
            sb.AppendLine("    const yaw=Math.atan2(-dv.z,dv.x), col=Math.min(0.04,len*0.14);");
            sb.AppendLine("    const bn=(it.block||'').toUpperCase();");
            sb.AppendLine("    const zShift=(bn.endsWith('-L')||bn.includes('LEFT'))?-0.5*(w1-w2):((bn.endsWith('-R')||bn.includes('RIGHT'))?0.5*(w1-w2):0);");
            sb.AppendLine("    const yShift=0.5*(h1-h2);");
            sb.AppendLine("    const xs=[0, col, len-col, len], ws=[w1, w1, w2, w2], hs=[h1, h1, h2, h2], zs=[0, 0, zShift, zShift], ys=[0, 0, yShift, yShift];");
            sb.AppendLine("    const posArr=[];");
            sb.AppendLine("    function ring(xi, yi, zi, wi, hi){ return [[xi,yi,zi-wi*0.5],[xi,yi,zi+wi*0.5],[xi,yi+hi,zi+wi*0.5],[xi,yi+hi,zi-wi*0.5]]; }");
            sb.AppendLine("    for(let s=0;s<3;s++){");
            sb.AppendLine("      const r0=ring(xs[s],ys[s],zs[s],ws[s],hs[s]), r1=ring(xs[s+1],ys[s+1],zs[s+1],ws[s+1],hs[s+1]);");
            sb.AppendLine("      for(let f=0;f<4;f++){ const fn=(f+1)%4; const p0=r0[f],p1=r0[fn],p2=r1[fn],p3=r1[f]; posArr.push(...p0,...p1,...p2, ...p0,...p2,...p3); }");
            sb.AppendLine("    }");
            sb.AppendLine("    const tGeo=new THREE.BufferGeometry(); tGeo.setAttribute('position', new THREE.Float32BufferAttribute(posArr,3)); tGeo.computeVertexNormals();");
            sb.AppendLine("    const m=new THREE.Mesh(tGeo,mat); m.position.copy(a); m.rotation.y=yaw; m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m);");
            sb.AppendLine("    const bOut=new THREE.Vector3(a.x+len*Math.cos(yaw)+zShift*Math.sin(yaw), a.y+yShift, a.z-len*Math.sin(yaw)+zShift*Math.cos(yaw));");
            sb.AppendLine("    addTdcFlange(a, yaw, w1, h1, 1); addTdcFlange(bOut, yaw, w2, h2, -1);");
            sb.AppendLine("    return;");
            sb.AppendLine("  }");
            sb.AppendLine("  if(pts.length===2 && Math.abs(pts[1].y - pts[0].y) > 0.02){");
            sb.AppendLine("    const a=pts[0], b=pts[1], dv=new THREE.Vector3().subVectors(b,a), len=dv.length(); if(len<0.02) return;");
            sb.AppendLine("    const u=dv.clone().normalize(), hL=Math.max(0.001, Math.hypot(u.x, u.z));");
            sb.AppendLine("    const vRight=new THREE.Vector3(-u.z/hL, 0, u.x/hL), vUp=new THREE.Vector3().crossVectors(vRight, u).normalize();");
            sb.AppendLine("    const basis=new THREE.Matrix4().makeBasis(u, vUp, vRight), quat=new THREE.Quaternion().setFromRotationMatrix(basis);");
            sb.AppendLine("    const mid=new THREE.Vector3().addVectors(a,b).multiplyScalar(0.5).add(new THREE.Vector3(0, h1*0.5, 0));");
            sb.AppendLine("    const m=new THREE.Mesh(new THREE.BoxGeometry(len, h1, w1), mat); m.position.copy(mid); m.quaternion.copy(quat); m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m);");
            sb.AppendLine("    [0, 1].forEach(endIdx=>{ const fg=createTdcFlangeGroup(w1, h1, flgMat, boltMat, endIdx===0?0.009:-0.009, false); fg.position.copy((endIdx===0?a:b).clone().add(new THREE.Vector3(0, h1*0.5, 0))); fg.quaternion.copy(quat); g.add(fg); });");
            sb.AppendLine("    return;");
            sb.AppendLine("  }");
            sb.AppendLine("  let geo=buildSweptProfileGeo(pts,[[-w1*0.5,0],[w1*0.5,0],[w1*0.5,h1],[-w1*0.5,h1]],true);");
            sb.AppendLine("  if(geo){ geo=geo.toNonIndexed(); geo.computeVertexNormals(); const m=new THREE.Mesh(geo,mat); m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m); }");
            sb.AppendLine("  const d0=new THREE.Vector3().subVectors(pts[1],pts[0]); if(d0.length()>0.0002) addTdcFlange(pts[0], Math.atan2(-d0.z,d0.x), w1, h1, 1);");
            sb.AppendLine("  const dn=new THREE.Vector3().subVectors(pts[pts.length-1],pts[pts.length-2]); if(dn.length()>0.0002) addTdcFlange(pts[pts.length-1], Math.atan2(-dn.z,dn.x), w1, h1, -1);");
            sb.AppendLine("  // Gân tăng cứng Cross-Break mảnh trên mặt trên mỗi đốt thẳng chuẩn LOD400");
            sb.AppendLine("  if(pts.length===2){ const dv=new THREE.Vector3().subVectors(pts[1],pts[0]), len=dv.length(); if(len>0.35 && w1>=0.25){");
            sb.AppendLine("    const yaw=Math.atan2(-dv.z,dv.x), mid=new THREE.Vector3().addVectors(pts[0],pts[1]).multiplyScalar(0.5);");
            sb.AppendLine("    const diag=Math.hypot(len-0.08, w1-0.06), ang=Math.atan2(w1-0.06, len-0.08);");
            sb.AppendLine("    [-ang, ang].forEach(a=>{ const rib=new THREE.Mesh(new THREE.BoxGeometry(diag,0.003,0.004),flgMat); rib.position.set(mid.x,mid.y+h1+0.0015,mid.z); rib.rotation.y=yaw+a; g.add(rib); });");
            sb.AppendLine("  }}");
            sb.AppendLine("}");

            sb.AppendLine("function buildRect2Round3D(it, g, toV){");
            sb.AppendLine("  const c=toV(it.center), w1=Math.max(0.12, it.w||0.4), h1=Math.max(0.10, it.h||0.25), dOut=Math.max(0.08, it.w2||Math.min(w1,h1)), len=Math.max(0.18, it.dep||0.26);");
            sb.AppendLine("  const mat=makeTrackedMat(getHvacMetallicSpec(it), it.color, false);");
            sb.AppendLine("  const flgMat=makeTrackedMat({color:'#64748b',metalness:0.86,roughness:0.20}, '#334155', false);");
            sb.AppendLine("  const boltMat=makeTrackedMat({color:'#334155',metalness:0.92,roughness:0.18}, '#1e293b', false);");
            sb.AppendLine("  const holder=new THREE.Group(); holder.position.copy(c); holder.rotation.y=(it.rot||0);");
            sb.AppendLine("  const lip=0.028, thk=0.018, colOut=Math.min(0.055, len*0.26), xLoftEnd=len-colOut, rOut=dOut*0.5, cy=h1*0.5, hw=w1*0.5;");
            sb.AppendLine("  // 1. Mặt bích TDC vuông 4 ke góc tại x=0");
            sb.AppendLine("  const flg0=createTdcFlangeGroup(w1, h1, flgMat, boltMat, thk*0.5, true); flg0.position.set(0, cy, 0); holder.add(flg0);");
            sb.AppendLine("  // 2. Thân Loft 24 múi hội tụ 4 góc vuông (0..xLoftEnd) sang vòng tròn ØD");
            sb.AppendLine("  const segs=24, posArr=[], corners=[[hw,h1],[-hw,h1],[-hw,0],[hw,0]];");
            sb.AppendLine("  for(let i=0;i<segs;i++){");
            sb.AppendLine("    const a0=(i/segs)*Math.PI*2, a1=((i+1)/segs)*Math.PI*2;");
            sb.AppendLine("    const q0=Math.floor(((a0%(Math.PI*2))+Math.PI*2)/(Math.PI*0.5))%4, q1=Math.floor(((a1%(Math.PI*2))+Math.PI*2)/(Math.PI*0.5))%4;");
            sb.AppendLine("    const c0=corners[q0], c1=corners[q1];");
            sb.AppendLine("    const p0=[thk, c0[1], c0[0]], p1=[thk, c1[1], c1[0]], p2=[xLoftEnd, cy+rOut*Math.sin(a1), rOut*Math.cos(a1)], p3=[xLoftEnd, cy+rOut*Math.sin(a0), rOut*Math.cos(a0)];");
            sb.AppendLine("    posArr.push(...p0,...p1,...p2, ...p0,...p2,...p3);");
            sb.AppendLine("  }");
            sb.AppendLine("  const lGeo=new THREE.BufferGeometry(); lGeo.setAttribute('position', new THREE.Float32BufferAttribute(posArr,3)); lGeo.computeVertexNormals();");
            sb.AppendLine("  const lMesh=new THREE.Mesh(lGeo, mat); lMesh.castShadow=true; lMesh.receiveShadow=true; lMesh.userData=it; addCadEdges(lMesh); holder.add(lMesh); pickables.push(lMesh);");
            sb.AppendLine("  // 3. Cổ tròn đầu ra + 2 gân Duct Beads chống tuột đai siết");
            sb.AppendLine("  const col=new THREE.Mesh(new THREE.CylinderGeometry(rOut, rOut, colOut, 24), mat); col.rotation.z=-Math.PI/2; col.position.set(xLoftEnd+colOut*0.5, cy, 0); col.castShadow=true; col.userData=it; holder.add(col); pickables.push(col);");
            sb.AppendLine("  [0.35, 0.78].forEach(f=>{ const bd=new THREE.Mesh(new THREE.TorusGeometry(rOut+0.004, 0.005, 8, 24), flgMat); bd.rotation.y=Math.PI/2; bd.position.set(xLoftEnd+colOut*f, cy, 0); holder.add(bd); });");
            sb.AppendLine("  g.add(holder);");
            sb.AppendLine("}");
            sb.AppendLine("function buildVerticalDuctElbow3D(it, g, toV){");
            sb.AppendLine("  const tk=(it.teeSpec||'').split('|'); if(tk.length<11) return;");
            sb.AppendLine("  const isRnd=(tk[2]==='R'), w=Math.max(0.08, it.w||0.4), h=Math.max(0.08, it.h||0.25);");
            sb.AppendLine("  const u1=new THREE.Vector3(parseFloat(tk[3]), parseFloat(tk[5]), -parseFloat(tk[4])).normalize();");
            sb.AppendLine("  const u2=new THREE.Vector3(parseFloat(tk[6]), parseFloat(tk[8]), -parseFloat(tk[7])).normalize();");
            sb.AppendLine("  const rIn=Math.max(0.06, (parseFloat(tk[9])||80)/1000), rMid=rIn+h*0.5;");
            sb.AppendLine("  const dot=Math.max(-0.999, Math.min(0.999, u1.dot(u2))), turnAng=Math.acos(dot); if(turnAng<0.12) return;");
            sb.AppendLine("  const sb=rMid*Math.tan(turnAng*0.5);");
            sb.AppendLine("  const c=toV(it.center), V=new THREE.Vector3(c.x, c.y+h*0.5, c.z);");
            sb.AppendLine("  const P1=V.clone().addScaledVector(u1, -sb), P2=V.clone().addScaledVector(u2, sb);");
            sb.AppendLine("  const n1=u2.clone().addScaledVector(u1, -dot).normalize();");
            sb.AppendLine("  const O=P1.clone().addScaledVector(n1, rMid);");
            sb.AppendLine("  const wAxis=new THREE.Vector3().crossVectors(u1, n1).normalize();");
            sb.AppendLine("  const mat=makeTrackedMat(getHvacMetallicSpec(it), it.color, false);");
            sb.AppendLine("  const flgMat=makeTrackedMat({color:'#64748b',metalness:0.86,roughness:0.22}, '#334155', false);");
            sb.AppendLine("  const segs=16, holder=new THREE.Group();");
            sb.AppendLine("  if(isRnd){");
            sb.AppendLine("    const pts=[]; for(let s=0;s<=segs;s++){ const a=turnAng*s/segs; const rad=n1.clone().multiplyScalar(-Math.cos(a)).addScaledVector(u1, Math.sin(a)); pts.push(O.clone().addScaledVector(rad, rMid)); }");
            sb.AppendLine("    const crv=new THREE.CatmullRomCurve3(pts), mesh=new THREE.Mesh(new THREE.TubeGeometry(crv, segs, w*0.5, 20, false), mat);");
            sb.AppendLine("    mesh.castShadow=true; mesh.receiveShadow=true; mesh.userData=it; holder.add(mesh); pickables.push(mesh);");
            sb.AppendLine("  } else {");
            sb.AppendLine("    const posArr=[], hw=w*0.5, rOut=rIn+h;");
            sb.AppendLine("    function ringAt(a){ const rad=n1.clone().multiplyScalar(-Math.cos(a)).addScaledVector(u1, Math.sin(a)); const pI=O.clone().addScaledVector(rad, rIn), pO=O.clone().addScaledVector(rad, rOut); return [pI.clone().addScaledVector(wAxis,-hw), pI.clone().addScaledVector(wAxis,hw), pO.clone().addScaledVector(wAxis,hw), pO.clone().addScaledVector(wAxis,-hw)]; }");
            sb.AppendLine("    for(let s=0;s<segs;s++){ const r0=ringAt(turnAng*s/segs), r1=ringAt(turnAng*(s+1)/segs); for(let f=0;f<4;f++){ const fn=(f+1)%4; const a=r0[f],b=r0[fn],d=r1[fn],e=r1[f]; posArr.push(a.x,a.y,a.z, b.x,b.y,b.z, d.x,d.y,d.z, a.x,a.y,a.z, d.x,d.y,d.z, e.x,e.y,e.z); } }");
            sb.AppendLine("    const eGeo=new THREE.BufferGeometry(); eGeo.setAttribute('position', new THREE.Float32BufferAttribute(posArr,3)); eGeo.computeVertexNormals();");
            sb.AppendLine("    const mesh=new THREE.Mesh(eGeo, mat); mesh.castShadow=true; mesh.receiveShadow=true; mesh.userData=it; addCadEdges(mesh); holder.add(mesh); pickables.push(mesh);");
            sb.AppendLine("    // 2 khung bích TDC áp khít 2 mặt đầu 0° và turnAng");
            sb.AppendLine("    [[P1, u1], [P2, u2]].forEach(fd=>{ const fg=createTdcFlangeGroup(w, h, flgMat, null, 0, false); const axU=fd[1], axV=new THREE.Vector3().crossVectors(wAxis, axU).normalize(); fg.position.copy(fd[0]); fg.quaternion.setFromRotationMatrix(new THREE.Matrix4().makeBasis(axU, axV, wAxis)); holder.add(fg); });");
            sb.AppendLine("  }");
            sb.AppendLine("  g.add(holder);");
            sb.AppendLine("}");
            sb.AppendLine("function buildParametricTee3D(it, g, toV){");
            sb.AppendLine("  const tk=(it.teeSpec||'').split('|'); if(tk.length<14 || tk[0]!=='V1') return;");
            sb.AppendLine("  const st=parseInt(tk[1],10)||1, w1=(+tk[2]||500)*0.001, h1=(+tk[3]||250)*0.001, w2=(+tk[4]||300)*0.001, h2=(+tk[5]||250)*0.001, w3=(+tk[6]||250)*0.001, h3=(+tk[7]||200)*0.001;");
            sb.AppendLine("  const R=(+tk[8]||150)*0.001, col=(+tk[9]||60)*0.001, mainL=(+tk[10]||500)*0.001, brL=(+tk[11]||250)*0.001, align=parseInt(tk[12],10)||0, flip=(tk[13]==='1');");
            sb.AppendLine("  const c=toV(it.center), mat=makeTrackedMat(getHvacMetallicSpec(it), it.color, false);");
            sb.AppendLine("  const flgMat=makeTrackedMat({color:'#64748b',metalness:0.86,roughness:0.22}, '#334155', false);");
            sb.AppendLine("  const boltMat=makeTrackedMat({color:'#334155',metalness:0.92,roughness:0.18}, '#1e293b', false);");
            sb.AppendLine("  const holder=new THREE.Group(); holder.position.copy(c); holder.rotation.y=(it.rot||0);");
            sb.AppendLine("  const zOff = bh => (align===1 ? 0 : (align===2 ? Math.max(0,h1-bh) : Math.max(0,(h1-bh)*0.5)));");
            sb.AppendLine("  function sampleArc(cx,cy,rad,a0,a1,n){ const a=[]; for(let i=0;i<=n;i++){ const t=a0+(a1-a0)*i/n; a.push([cx+rad*Math.cos(t), cy+rad*Math.sin(t)]); } return a; }");
            sb.AppendLine("  function sampleCubic(p0,p1,p2,p3,n){ const a=[]; for(let i=0;i<=n;i++){ const t=i/n, m=1-t; a.push([m*m*m*p0[0]+3*m*m*t*p1[0]+3*m*t*t*p2[0]+t*t*t*p3[0], m*m*m*p0[1]+3*m*m*t*p1[1]+3*m*t*t*p2[1]+t*t*t*p3[1]]); } return a; }");
            sb.AppendLine("  function addExtruded(pts, bh, zb){");
            sb.AppendLine("    if(pts.length<3) return; const sh=new THREE.Shape(); sh.moveTo(pts[0][0],pts[0][1]); for(let i=1;i<pts.length;i++) sh.lineTo(pts[i][0],pts[i][1]); sh.closePath();");
            sb.AppendLine("    const geo=new THREE.ExtrudeGeometry(sh,{depth:bh,bevelEnabled:false}); geo.rotateX(-Math.PI/2);");
            sb.AppendLine("    const m=new THREE.Mesh(geo.toNonIndexed(),mat); m.geometry.computeVertexNormals(); m.position.y=zb; m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); holder.add(m); pickables.push(m);");
            sb.AppendLine("  }");
            sb.AppendLine("  function addFlangeX(xPos, yCtr, zb, fw, fh){");
            sb.AppendLine("    const lip=0.028, thk=0.018, zC=-yCtr, yC=zb+fh*0.5;");
            sb.AppendLine("    const tB=new THREE.Mesh(new THREE.BoxGeometry(thk,lip,fw+lip*2),flgMat); tB.position.set(xPos,zb+fh+lip*0.5,zC); holder.add(tB);");
            sb.AppendLine("    const bB=new THREE.Mesh(new THREE.BoxGeometry(thk,lip,fw+lip*2),flgMat); bB.position.set(xPos,zb-lip*0.5,zC); holder.add(bB);");
            sb.AppendLine("    const lB=new THREE.Mesh(new THREE.BoxGeometry(thk,fh,lip),flgMat); lB.position.set(xPos,yC,zC+fw*0.5+lip*0.5); holder.add(lB);");
            sb.AppendLine("    const rB=new THREE.Mesh(new THREE.BoxGeometry(thk,fh,lip),flgMat); rB.position.set(xPos,yC,zC-fw*0.5-lip*0.5); holder.add(rB);");
            sb.AppendLine("    [[-1,-1],[1,-1],[-1,1],[1,1]].forEach(cc=>{ const k=new THREE.Mesh(new THREE.BoxGeometry(thk+0.006,0.032,0.032),boltMat); k.position.set(xPos,yC+cc[0]*(fh*0.5+lip*0.48),zC+cc[1]*(fw*0.5+lip*0.48)); holder.add(k); });");
            sb.AppendLine("  }");
            sb.AppendLine("  function addFlangeY(xCtr, yPos, zb, fw, fh){");
            sb.AppendLine("    const lip=0.028, thk=0.018, zO=-yPos, yC=zb+fh*0.5;");
            sb.AppendLine("    const tB=new THREE.Mesh(new THREE.BoxGeometry(fw+lip*2,lip,thk),flgMat); tB.position.set(xCtr,zb+fh+lip*0.5,zO); holder.add(tB);");
            sb.AppendLine("    const bB=new THREE.Mesh(new THREE.BoxGeometry(fw+lip*2,lip,thk),flgMat); bB.position.set(xCtr,zb-lip*0.5,zO); holder.add(bB);");
            sb.AppendLine("    const lB=new THREE.Mesh(new THREE.BoxGeometry(lip,fh,thk),flgMat); lB.position.set(xCtr-fw*0.5-lip*0.5,yC,zO); holder.add(lB);");
            sb.AppendLine("    const rB=new THREE.Mesh(new THREE.BoxGeometry(lip,fh,thk),flgMat); rB.position.set(xCtr+fw*0.5+lip*0.5,yC,zO); holder.add(rB);");
            sb.AppendLine("    [[-1,-1],[1,-1],[-1,1],[1,1]].forEach(cc=>{ const k=new THREE.Mesh(new THREE.BoxGeometry(0.032,0.032,thk+0.006),boltMat); k.position.set(xCtr+cc[1]*(fw*0.5+lip*0.48),yC+cc[0]*(fh*0.5+lip*0.48),zO); holder.add(k); });");
            sb.AppendLine("  }");
            sb.AppendLine("  if(st===1){");
            sb.AppendLine("    const hw1=w1*0.5, ySplit=-hw1+w1*(w2/Math.max(0.01,w2+w3)), yOutR=-(hw1+R+col), yOutL=+(hw1+R+col);");
            sb.AppendLine("    addExtruded([[0,-hw1],[col,-hw1],[col,hw1],[0,hw1]], h1, 0);");
            sb.AppendLine("    const rIn=sampleArc(col,-hw1-R,R,Math.PI*0.5,0,14), rOut=sampleCubic([col,ySplit],[col+(R+w2)*0.62,ySplit],[col+R+w2,-hw1-R+(ySplit+hw1+R)*0.45],[col+R+w2,-hw1-R],14);");
            sb.AppendLine("    addExtruded([[col,-hw1],...rIn,[col+R,yOutR],[col+R+w2,yOutR],...rOut.slice().reverse()], h2, zOff(h2));");
            sb.AppendLine("    const lIn=sampleArc(col,hw1+R,R,-Math.PI*0.5,0,14), lOut=sampleCubic([col,ySplit],[col+(R+w3)*0.62,ySplit],[col+R+w3,hw1+R-(hw1+R-ySplit)*0.45],[col+R+w3,hw1+R],14);");
            sb.AppendLine("    addExtruded([[col,ySplit],...lOut,[col+R+w3,yOutL],[col+R,yOutL],...lIn.slice().reverse()], h3, zOff(h3));");
            sb.AppendLine("    addFlangeX(0.009, 0, 0, w1, h1); addFlangeY(col+R+w2*0.5, yOutR+0.009, zOff(h2), w2, h2); addFlangeY(col+R+w3*0.5, yOutL-0.009, zOff(h3), w3, h3);");
            sb.AppendLine("  } else if(st===2){");
            sb.AppendLine("    const hw1=w1*0.5, sgn=flip?-1:1, rOut=R+w3, cx=col, yBack=-sgn*hw1, yBr1=sgn*hw1, yBr2=yBack+sgn*w2, cy=yBr1+sgn*R, yOut3=cy+sgn*col;");
            sb.AppendLine("    const dy=Math.abs(cy-yBr2), ratio=Math.max(0,Math.min(0.97,dy/Math.max(0.01,rOut))), dxHit=Math.sqrt(Math.max(0.0001,rOut*rOut-(ratio*rOut)*(ratio*rOut)));");
            sb.AppendLine("    const mL=Math.max(mainL, Math.max(cx+rOut+col, cx+dxHit+0.18)), aHit=-sgn*Math.asin(ratio);");
            sb.AppendLine("    const arcIn=sampleArc(cx,cy,R,sgn>0?-Math.PI*0.5:Math.PI*0.5,0,20), arcOut=sampleArc(cx,cy,rOut,0,aHit,20);");
            sb.AppendLine("    addExtruded([[0,yBack],[mL,yBack],[mL,yBr2],...arcOut.slice().reverse(),[cx+rOut,yOut3],[cx+R,yOut3],...arcIn.slice().reverse(),[0,yBr1]], h1, 0);");
            sb.AppendLine("    addFlangeX(0.009, 0, 0, w1, h1); addFlangeX(mL-0.009, 0.5*(yBack+yBr2), zOff(h2), w2, h2); addFlangeY(cx+R+w3*0.5, yOut3-sgn*0.009, zOff(h3), w3, h3);");
            sb.AppendLine("  } else {");
            sb.AppendLine("    const r1=w1*0.5, r2=w2*0.5, r3=w3*0.5, sgn=flip?-1:1, x0=col+r1*0.65+r3*0.65, c45=0.70710678, s45=sgn*0.70710678;");
            sb.AppendLine("    const mCyl=new THREE.Mesh(new THREE.CylinderGeometry(r2,r1,mainL,28),mat); mCyl.rotation.z=-Math.PI/2; mCyl.position.set(mainL*0.5,r1,0); mCyl.castShadow=true; mCyl.userData=it; holder.add(mCyl); pickables.push(mCyl);");
            sb.AppendLine("    const bCyl=new THREE.Mesh(new THREE.CylinderGeometry(r3,r3,brL,24),mat); bCyl.rotation.z=-Math.PI/2; bCyl.rotation.y=sgn*Math.PI*0.25; bCyl.position.set(x0+c45*brL*0.5,r1,-s45*brL*0.5); bCyl.castShadow=true; bCyl.userData=it; holder.add(bCyl); pickables.push(bCyl);");
            sb.AppendLine("    const bd1=new THREE.Mesh(new THREE.TorusGeometry(r1+0.004,0.005,8,28),flgMat); bd1.rotation.y=Math.PI/2; bd1.position.set(col*0.5,r1,0); holder.add(bd1);");
            sb.AppendLine("    const bd2=new THREE.Mesh(new THREE.TorusGeometry(r2+0.004,0.005,8,28),flgMat); bd2.rotation.y=Math.PI/2; bd2.position.set(mainL-col*0.5,r1,0); holder.add(bd2);");
            sb.AppendLine("    const bd3=new THREE.Mesh(new THREE.TorusGeometry(r3+0.004,0.005,8,24),flgMat); bd3.rotation.y=Math.PI/2+sgn*Math.PI*0.25; bd3.position.set(x0+c45*(brL-col*0.5),r1,-s45*(brL-col*0.5)); holder.add(bd3);");
            sb.AppendLine("  }");
            sb.AppendLine("  g.add(holder);");
            sb.AppendLine("}");
            sb.AppendLine("function buildSquareElbow90(it, g, toV){");
            sb.AppendLine("  const c=toV(it.center), w=Math.max(0.10,it.w||0.4), h=Math.max(0.08,it.h||0.25), th=Math.max(0.05,it.dep||0.10);");
            sb.AppendLine("  const hw=w*0.5, sb=th+hw;");
            sb.AppendLine("  const mat=makeTrackedMat(getHvacMetallicSpec(it), it.color, false);");
            sb.AppendLine("  const flgMat=makeTrackedMat({color:'#64748b',metalness:0.86,roughness:0.22}, '#334155', false);");
            sb.AppendLine("  const boltMat=makeTrackedMat({color:'#334155',metalness:0.92,roughness:0.18}, '#1e293b', false);");
            sb.AppendLine("  const holder=new THREE.Group(); holder.position.copy(c); holder.rotation.y=(it.rot||0);");
            sb.AppendLine("  // 1. Thân Co vuông 90° góc sắc chữ L (L = L' = 100mm)");
            sb.AppendLine("  const shape=new THREE.Shape();");
            sb.AppendLine("  shape.moveTo(0, -hw); shape.lineTo(th+w, -hw); shape.lineTo(th+w, sb); shape.lineTo(th, sb); shape.lineTo(th, hw); shape.lineTo(0, hw); shape.closePath();");
            sb.AppendLine("  const extGeo=new THREE.ExtrudeGeometry(shape, {depth:h, bevelEnabled:false}); extGeo.rotateX(-Math.PI/2);");
            sb.AppendLine("  const body=new THREE.Mesh(extGeo.toNonIndexed(), mat); body.geometry.computeVertexNormals(); body.castShadow=true; body.receiveShadow=true; body.userData=it; addCadEdges(body); holder.add(body); pickables.push(body);");
            sb.AppendLine("  // 2. Hai mặt bích TDC + 4 ke góc bu-lông áp khít 100% đầu vào & đầu ra");
            sb.AppendLine("  const lip=0.030, thk=0.018;");
            sb.AppendLine("  function addInletFlange(){");
            sb.AppendLine("    const xO=thk*0.5;");
            sb.AppendLine("    const tB=new THREE.Mesh(new THREE.BoxGeometry(thk,lip,w+lip*2),flgMat); tB.position.set(xO,h+lip*0.5,0); holder.add(tB);");
            sb.AppendLine("    const bB=new THREE.Mesh(new THREE.BoxGeometry(thk,lip,w+lip*2),flgMat); bB.position.set(xO,-lip*0.5,0); holder.add(bB);");
            sb.AppendLine("    const lB=new THREE.Mesh(new THREE.BoxGeometry(thk,h,lip),flgMat); lB.position.set(xO,h*0.5,hw+lip*0.5); holder.add(lB);");
            sb.AppendLine("    const rB=new THREE.Mesh(new THREE.BoxGeometry(thk,h,lip),flgMat); rB.position.set(xO,h*0.5,-hw-lip*0.5); holder.add(rB);");
            sb.AppendLine("    [[-1,-1],[1,-1],[-1,1],[1,1]].forEach(cc=>{ const k=new THREE.Mesh(new THREE.BoxGeometry(thk+0.006,0.034,0.034),boltMat); k.position.set(xO,h*0.5+cc[0]*(h*0.5+lip*0.48),cc[1]*(hw+lip*0.48)); holder.add(k); });");
            sb.AppendLine("  }");
            sb.AppendLine("  function addOutletFlange(){");
            sb.AppendLine("    const zO=-(sb-thk*0.5);");
            sb.AppendLine("    const tB=new THREE.Mesh(new THREE.BoxGeometry(w+lip*2,lip,thk),flgMat); tB.position.set(sb,h+lip*0.5,zO); holder.add(tB);");
            sb.AppendLine("    const bB=new THREE.Mesh(new THREE.BoxGeometry(w+lip*2,lip,thk),flgMat); bB.position.set(sb,-lip*0.5,zO); holder.add(bB);");
            sb.AppendLine("    const lB=new THREE.Mesh(new THREE.BoxGeometry(lip,h,thk),flgMat); lB.position.set(th-lip*0.5,h*0.5,zO); holder.add(lB);");
            sb.AppendLine("    const rB=new THREE.Mesh(new THREE.BoxGeometry(lip,h,thk),flgMat); rB.position.set(th+w+lip*0.5,h*0.5,zO); holder.add(rB);");
            sb.AppendLine("    [[-1,-1],[1,-1],[-1,1],[1,1]].forEach(cc=>{ const k=new THREE.Mesh(new THREE.BoxGeometry(0.034,0.034,thk+0.006),boltMat); k.position.set(sb+cc[1]*(hw+lip*0.48),h*0.5+cc[0]*(h*0.5+lip*0.48),zO); holder.add(k); });");
            sb.AppendLine("  }");
            sb.AppendLine("  addInletFlange(); addOutletFlange();");
            sb.AppendLine("  // 3. Hàng lá hướng dòng cong 3D (3..9 lá) dọc đường chéo 45° bên trong co");
            sb.AppendLine("  const vc=Math.max(3, Math.min(9, Math.round(w/0.09)));");
            sb.AppendLine("  const rV=Math.max(0.032, Math.min(0.072, (w/(vc+1))*0.92)), vThk=0.005, invS2=0.70710678;");
            sb.AppendLine("  for(let vi=1; vi<=vc; vi++){");
            sb.AppendLine("    const tk=vi/(vc+1), mx=th+tk*w, my=hw-tk*w, cx=mx-rV*invS2, cy=my+rV*invS2;");
            sb.AppendLine("    const vs=new THREE.Shape(); const segs=8;");
            sb.AppendLine("    for(let s=0; s<=segs; s++){ const a=-Math.PI*0.5+(Math.PI*0.5)*s/segs; const px=cx+rV*Math.cos(a), py=cy+rV*Math.sin(a); if(s===0) vs.moveTo(px,py); else vs.lineTo(px,py); }");
            sb.AppendLine("    for(let s=segs; s>=0; s--){ const a=-Math.PI*0.5+(Math.PI*0.5)*s/segs; vs.lineTo(cx+(rV-vThk)*Math.cos(a), cy+(rV-vThk)*Math.sin(a)); }");
            sb.AppendLine("    vs.closePath();");
            sb.AppendLine("    const vg=new THREE.ExtrudeGeometry(vs, {depth:h*0.96, bevelEnabled:false}); vg.rotateX(-Math.PI/2);");
            sb.AppendLine("    const vm=new THREE.Mesh(vg, flgMat); vm.position.y=h*0.02; vm.userData=it; holder.add(vm);");
            sb.AppendLine("  }");
            sb.AppendLine("  g.add(holder);");
            sb.AppendLine("}");
            sb.AppendLine("function getSolarPvTexture(){");
            sb.AppendLine("  if(window._pvCellTex) return window._pvCellTex;");
            sb.AppendLine("  const cv=document.createElement('canvas'); cv.width=512; cv.height=1024; const ctx=cv.getContext('2d');");
            sb.AppendLine("  ctx.fillStyle='#0d2247'; ctx.fillRect(0,0,512,1024);");
            sb.AppendLine("  const cols=6, rows=12, cw=512/cols, ch=1024/rows;");
            sb.AppendLine("  for(let r=0;r<rows;r++){ for(let c=0;c<cols;c++){");
            sb.AppendLine("    ctx.fillStyle=((r+c)%2===0)?'#133163':'#102b57'; ctx.fillRect(c*cw+3,r*ch+3,cw-6,ch-6);");
            sb.AppendLine("    ctx.strokeStyle='rgba(140,195,255,0.38)'; ctx.lineWidth=1;");
            sb.AppendLine("    for(let b=1;b<=4;b++){ ctx.beginPath(); ctx.moveTo(c*cw+b*cw/5,r*ch+3); ctx.lineTo(c*cw+b*cw/5,(r+1)*ch-3); ctx.stroke(); }");
            sb.AppendLine("  }}");
            sb.AppendLine("  ctx.fillStyle='#dbe4ee'; ctx.fillRect(0,506,512,12);");
            sb.AppendLine("  const tex=new THREE.CanvasTexture(cv); tex.anisotropy=8; window._pvCellTex=tex; return tex;");
            sb.AppendLine("}");
            sb.AppendLine("function buildSolarLod450(it, g, toV){");
            sb.AppendLine("  const c=toV(it.center), w=Math.max(0.04,it.w||1.134), d=Math.max(0.04,it.dep||2.278), h=Math.max(0.02,it.h||0.035);");
            sb.AppendLine("  const bUp=(it.block||'').toUpperCase();");
            sb.AppendLine("  const root=new THREE.Group(); root.position.copy(c); root.rotation.y=(it.rot||0);");
            sb.AppendLine("  const addB=(sx,sy,sz,x,y,z,col,met,rough,parent)=>{ const m=new THREE.Mesh(new THREE.BoxGeometry(sx,sy,sz), new THREE.MeshStandardMaterial({color:col,metalness:met,roughness:rough})); m.position.set(x,y,z); m.castShadow=true; m.receiveShadow=true; m.userData=it; (parent||root).add(m); pickables.push(m); return m; };");
            sb.AppendLine("  if(bUp.indexOf('-PV-')>=0){");
            sb.AppendLine("    const pvH=Math.min(0.045, Math.max(0.025, h));");
            sb.AppendLine("    const tm=bUp.match(/(\\d+)DEG/); const tiltRad=(tm?parseFloat(tm[1]):0)*Math.PI/180;");
            sb.AppendLine("    const pvG=new THREE.Group(); const projD=d*Math.cos(tiltRad);");
            sb.AppendLine("    pvG.position.set(0, 0, projD*0.5); pvG.rotation.x=tiltRad;");
            sb.AppendLine("    const local=new THREE.Group(); local.position.set(0, 0, -d*0.5); pvG.add(local);");
            sb.AppendLine("    const fw=0.028;");
            sb.AppendLine("    addB(fw,pvH,d, -w*0.5+fw*0.5,pvH*0.5,0, 0xd0dae6,0.75,0.28, local);");
            sb.AppendLine("    addB(fw,pvH,d,  w*0.5-fw*0.5,pvH*0.5,0, 0xd0dae6,0.75,0.28, local);");
            sb.AppendLine("    addB(w-fw*2,pvH,fw, 0,pvH*0.5,-d*0.5+fw*0.5, 0xd0dae6,0.75,0.28, local);");
            sb.AppendLine("    addB(w-fw*2,pvH,fw, 0,pvH*0.5, d*0.5-fw*0.5, 0xd0dae6,0.75,0.28, local);");
            sb.AppendLine("    const gMat=new THREE.MeshStandardMaterial({map:getSolarPvTexture(),metalness:0.35,roughness:0.16});");
            sb.AppendLine("    const gm=new THREE.Mesh(new THREE.BoxGeometry(w-fw*1.9,0.006,d-fw*1.9), gMat); gm.position.set(0,pvH-0.004,0); gm.castShadow=true; gm.receiveShadow=true; gm.userData=it; local.add(gm); pickables.push(gm);");
            sb.AppendLine("    addB(w-fw*1.9,0.004,d-fw*1.9, 0,pvH-0.01,0, 0xebf0f5,0.1,0.7, local);");
            sb.AppendLine("    [-0.14,0,0.14].forEach(jx=>addB(0.062,0.022,0.048, jx,pvH-0.022,-d*0.18, 0x20242c,0.2,0.6, local));");
            sb.AppendLine("    root.add(pvG); g.add(root); return;");
            sb.AppendLine("  }");
            sb.AppendLine("  if(bUp.indexOf('-INV-')>=0){");
            sb.AppendLine("    const finD=Math.min(0.045,d*0.22), bodyD=d-finD;");
            sb.AppendLine("    addB(w,h,bodyD, 0,h*0.5,-finD*0.5, 0xe6ecf4,0.35,0.35);");
            sb.AppendLine("    addB(w+0.004,h*0.14,0.008, 0,h*0.84,d*0.5-finD+0.003, 0xff9100,0.2,0.4);");
            sb.AppendLine("    addB(w*0.34,h*0.18,0.006, 0,h*0.56,d*0.5-finD+0.004, 0x0e1c2c,0.2,0.2);");
            sb.AppendLine("    addB(0.048,0.048,0.024, -w*0.31,h*0.22,d*0.5-finD+0.012, 0xdc2828,0.2,0.4);");
            sb.AppendLine("    const nf=Math.max(6,Math.floor(w/0.055)); for(let i=0;i<nf;i++){ addB(0.01,h*0.92,finD, -w*0.46+w*0.92*i/(nf-1),h*0.5,-d*0.5+finD*0.5, 0x9ba6b4,0.75,0.3); }");
            sb.AppendLine("    const nm=Math.max(4,Math.floor(w/0.095)); for(let i=0;i<nm;i++){ const cm=new THREE.Mesh(new THREE.CylinderGeometry(0.01,0.01,0.036,12), new THREE.MeshStandardMaterial({color:0x262c36,roughness:0.5})); cm.position.set(-w*0.32+w*0.55*i/(nm-1),-0.018,0); cm.userData=it; root.add(cm); pickables.push(cm); }");
            sb.AppendLine("    g.add(root); return;");
            sb.AppendLine("  }");
            sb.AppendLine("  if(bUp.indexOf('-BALLAST-')>=0){");
            sb.AppendLine("    addB(0.22,0.1,d*0.85, -w*0.36,0.05,0, 0x98a0aa,0.05,0.9); addB(0.22,0.1,d*0.85, w*0.36,0.05,0, 0x98a0aa,0.05,0.9);");
            sb.AppendLine("    [-w*0.36,w*0.36].forEach(lx=>{ addB(0.045,0.46,0.045, lx,0.33,-d*0.36, 0xcdd7e4,0.75,0.3); addB(0.045,0.1,0.045, lx,0.15,d*0.36, 0xcdd7e4,0.75,0.3); });");
            sb.AppendLine("    g.add(root); return;");
            sb.AppendLine("  }");
            sb.AppendLine("  if(bUp.indexOf('-BESS-RACK-')>=0){");
            sb.AppendLine("    addB(w,h,d, 0,h*0.5,0, 0x2a3240,0.4,0.45);");
            sb.AppendLine("    for(let u=0;u<5;u++){ const uy=0.22+u*0.28; addB(w-0.06,0.2,0.01, 0,uy,d*0.5+0.005, 0x3a4658,0.4,0.4); addB(0.12,0.016,0.008, -w*0.32,uy,d*0.5+0.011, 0x00dc78,0.1,0.2); }");
            sb.AppendLine("    g.add(root); return;");
            sb.AppendLine("  }");
            sb.AppendLine("  if(bUp.indexOf('-CABINET-AC-')>=0){");
            sb.AppendLine("    addB(w,0.1,d, 0,0.05,0, 0x202630,0.4,0.5); addB(w,h-0.1,d, 0,0.1+(h-0.1)*0.5,0, 0xc6ceda,0.45,0.35);");
            sb.AppendLine("    addB(0.036,0.036,0.014, -0.12,h-0.16,d*0.5+0.007, 0xe12a2a,0.1,0.2); addB(0.036,0.036,0.014, 0,h-0.16,d*0.5+0.007, 0xffd600,0.1,0.2); addB(0.036,0.036,0.014, 0.12,h-0.16,d*0.5+0.007, 0x00b4ff,0.1,0.2);");
            sb.AppendLine("    g.add(root); return;");
            sb.AppendLine("  }");
            sb.AppendLine("  if(bUp.indexOf('-ISOLATOR-')>=0){");
            sb.AppendLine("    addB(w,h,d, 0,h*0.5,0, 0xc6ceda,0.3,0.4); addB(0.058,0.058,0.01, 0,h*0.5,d*0.5+0.005, 0xffd600,0.1,0.4); addB(0.018,0.046,0.022, 0,h*0.5,d*0.5+0.016, 0xe12a2a,0.1,0.4);");
            sb.AppendLine("    g.add(root); return;");
            sb.AppendLine("  }");
            sb.AppendLine("  // Combiner DC / BESS Wall / Rail / Clamp / L-Foot / Kliplok");
            sb.AppendLine("  const col=(bUp.indexOf('-BESS-')>=0)?0xebf0f6:0xcdd7e4;");
            sb.AppendLine("  addB(w,h,d, 0,h*0.5,0, col,0.55,0.35);");
            sb.AppendLine("  if(bUp.indexOf('-BESS-')>=0) addB(w*0.65,0.022,0.008, 0,h*0.75,d*0.5+0.004, 0x00dc78,0.1,0.2);");
            sb.AppendLine("  if(bUp.indexOf('-COMBINER-')>=0) addB(0.11,0.1,0.006, 0,h*0.62,d*0.5+0.004, 0xffd600,0.1,0.4);");
            sb.AppendLine("  g.add(root);");
            sb.AppendLine("}");
            sb.AppendLine("function buildShoeTap45(it, g, toV){");
            sb.AppendLine("  const c=toV(it.center), w=Math.max(0.1,it.w||0.2), h=Math.max(0.1,it.h||0.25), neck=Math.max(0.18,it.dep||Math.max(0.22,w*0.85));");
            sb.AppendLine("  const sgn=it.wall?-1:1;");
            sb.AppendLine("  const bUp=(it.block||'').toUpperCase();");
            sb.AppendLine("  const isRectOut=(bUp.indexOf('SHOETAP-RECT')>=0);");
            sb.AppendLine("  const hasVcd=(bUp.indexOf('VCD')>=0);");
            sb.AppendLine("  const mat=makeTrackedMat(getHvacMetallicSpec(it), it.color, false);");
            sb.AppendLine("  const flgMat=makeTrackedMat({color:'#64748b',metalness:0.86,roughness:0.20}, '#334155', false);");
            sb.AppendLine("  const boltMat=makeTrackedMat({color:'#334155',metalness:0.92,roughness:0.18}, '#1e293b', false);");
            sb.AppendLine("  const redMat=makeTrackedMat({color:'#ef4444',metalness:0.35,roughness:0.35}, '#ef4444', false);");
            sb.AppendLine("  const holder=new THREE.Group(); holder.position.copy(c); holder.rotation.y=(it.rot||0);");
            sb.AppendLine("  // Tỷ lệ chuẩn bản vẽ mẫu BKVN: cổ bám ống 50mm, cổ ra 50mm, vát 45°");
            sb.AppendLine("  const colBase=Math.min(0.05, neck*0.22), colOut=Math.min(0.055, neck*0.26);");
            sb.AppendLine("  const slopeLen=Math.max(0.06, neck-colBase-colOut);");
            sb.AppendLine("  const xMin=-0.5*w - slopeLen, xMax=0.5*w, baseW=xMax-xMin, baseCtrX=0.5*(xMin+xMax);");
            sb.AppendLine("  // 4 tai bích gấp phẳng cắt khuyết 4 góc đặc trưng (mẫu BKVN)");
            sb.AppendLine("  const tab=0.024, tThk=0.008, zTab=-sgn*0.004;");
            sb.AppendLine("  const tabTop=new THREE.Mesh(new THREE.BoxGeometry(baseW-0.006, tab, tThk), flgMat); tabTop.position.set(baseCtrX, h+tab*0.5, zTab); holder.add(tabTop);");
            sb.AppendLine("  const tabBot=new THREE.Mesh(new THREE.BoxGeometry(baseW-0.006, tab, tThk), flgMat); tabBot.position.set(baseCtrX, -tab*0.5, zTab); holder.add(tabBot);");
            sb.AppendLine("  const tabLft=new THREE.Mesh(new THREE.BoxGeometry(tab, h-0.006, tThk), flgMat); tabLft.position.set(xMin-tab*0.5, h*0.5, zTab); holder.add(tabLft);");
            sb.AppendLine("  const tabRgt=new THREE.Mesh(new THREE.BoxGeometry(tab, h-0.006, tThk), flgMat); tabRgt.position.set(xMax+tab*0.5, h*0.5, zTab); holder.add(tabRgt);");
            sb.AppendLine("  if(isRectOut){");
            sb.AppendLine("    // CHÂN RẼ VUÔNG - VUÔNG (BKVN): cổ 50mm -> vát 45° -> cổ 50mm -> bích TDC 4 ke góc");
            sb.AppendLine("    const shape=new THREE.Shape();");
            sb.AppendLine("    shape.moveTo(xMin, 0); shape.lineTo(xMax, 0); shape.lineTo(xMax, sgn*neck); shape.lineTo(-0.5*w, sgn*neck); shape.lineTo(-0.5*w, sgn*(neck-colOut)); shape.lineTo(xMin, sgn*colBase); shape.closePath();");
            sb.AppendLine("    const extGeo=new THREE.ExtrudeGeometry(shape, {depth:h, bevelEnabled:false}); extGeo.rotateX(-Math.PI/2);");
            sb.AppendLine("    const body=new THREE.Mesh(extGeo.toNonIndexed(), mat); body.geometry.computeVertexNormals(); body.castShadow=true; body.receiveShadow=true; body.userData=it; addCadEdges(body); holder.add(body); pickables.push(body);");
            sb.AppendLine("    const lip=0.028, thk=0.018, zOut=-sgn*(neck-thk*0.5);");
            sb.AppendLine("    const tB=new THREE.Mesh(new THREE.BoxGeometry(w+lip*2,lip,thk),flgMat); tB.position.set(0,h+lip*0.5,zOut); holder.add(tB);");
            sb.AppendLine("    const bB=new THREE.Mesh(new THREE.BoxGeometry(w+lip*2,lip,thk),flgMat); bB.position.set(0,-lip*0.5,zOut); holder.add(bB);");
            sb.AppendLine("    const lB=new THREE.Mesh(new THREE.BoxGeometry(lip,h,thk),flgMat); lB.position.set(-w*0.5-lip*0.5,h*0.5,zOut); holder.add(lB);");
            sb.AppendLine("    const rB=new THREE.Mesh(new THREE.BoxGeometry(lip,h,thk),flgMat); rB.position.set(w*0.5+lip*0.5,h*0.5,zOut); holder.add(rB);");
            sb.AppendLine("    [[-1,-1],[1,-1],[-1,1],[1,1]].forEach(cc=>{ const k=new THREE.Mesh(new THREE.BoxGeometry(0.032,0.032,thk+0.006),boltMat); k.position.set(cc[0]*(w*0.5+lip*0.48),h*0.5+cc[1]*(h*0.5+lip*0.48),zOut); holder.add(k); });");
            sb.AppendLine("  } else {");
            sb.AppendLine("    // CHÂN RẼ VUÔNG - TRÒN (BKVN ẢNH 1): cổ vuông 30mm -> Loft Vuông sang Tròn 24 múi hội tụ 4 góc -> cổ tròn 55mm + 2 gân Duct Beads");
            sb.AppendLine("    const rOut=w*0.5, cy=h*0.5, z0=0, zBase=-sgn*0.028, zLoftEnd=-sgn*(neck-colOut), zEnd=-sgn*neck;");
            sb.AppendLine("    // 1. Cổ đế vuông bám ống chính");
            sb.AppendLine("    const baseCol=new THREE.Mesh(new THREE.BoxGeometry(baseW, h, 0.028), mat); baseCol.position.set(baseCtrX, cy, zBase*0.5); baseCol.castShadow=true; addCadEdges(baseCol); holder.add(baseCol);");
            sb.AppendLine("    // 2. Thân chuyển tiếp Loft từ 4 góc chữ nhật (xMin..xMax, 0..h) sang vòng tròn (cx=0, cy, rOut)");
            sb.AppendLine("    const segs=24, posArr=[];");
            sb.AppendLine("    const corners=[[xMax,h],[xMin,h],[xMin,0],[xMax,0]];");
            sb.AppendLine("    for(let i=0;i<segs;i++){");
            sb.AppendLine("      const a0=(i/segs)*Math.PI*2, a1=((i+1)/segs)*Math.PI*2;");
            sb.AppendLine("      const q0=Math.floor(((a0%(Math.PI*2))+Math.PI*2)/(Math.PI*0.5))%4;");
            sb.AppendLine("      const q1=Math.floor(((a1%(Math.PI*2))+Math.PI*2)/(Math.PI*0.5))%4;");
            sb.AppendLine("      const c0=corners[q0], c1=corners[q1];");
            sb.AppendLine("      const p0=[c0[0], c0[1], zBase], p1=[c1[0], c1[1], zBase];");
            sb.AppendLine("      const p2=[rOut*Math.cos(a1), cy+rOut*Math.sin(a1), zLoftEnd];");
            sb.AppendLine("      const p3=[rOut*Math.cos(a0), cy+rOut*Math.sin(a0), zLoftEnd];");
            sb.AppendLine("      if(sgn>0){ posArr.push(...p0,...p2,...p1, ...p0,...p3,...p2); } else { posArr.push(...p0,...p1,...p2, ...p0,...p2,...p3); }");
            sb.AppendLine("    }");
            sb.AppendLine("    const loftGeo=new THREE.BufferGeometry(); loftGeo.setAttribute('position', new THREE.Float32BufferAttribute(posArr,3)); loftGeo.computeVertexNormals();");
            sb.AppendLine("    const loftMesh=new THREE.Mesh(loftGeo, mat); loftMesh.castShadow=true; loftMesh.receiveShadow=true; loftMesh.userData=it; addCadEdges(loftMesh); holder.add(loftMesh); pickables.push(loftMesh);");
            sb.AppendLine("    // 3. Cổ tròn đầu ra dài 55mm + 2 vòng gân tăng cứng Duct Beads chống tuột đai siết");
            sb.AppendLine("    const collar=new THREE.Mesh(new THREE.CylinderGeometry(rOut, rOut, colOut, 24), mat);");
            sb.AppendLine("    collar.rotation.x=Math.PI/2; collar.position.set(0, cy, 0.5*(zLoftEnd+zEnd)); collar.castShadow=true; collar.userData=it; holder.add(collar); pickables.push(collar);");
            sb.AppendLine("    [0.35, 0.78].forEach(f=>{ const bead=new THREE.Mesh(new THREE.TorusGeometry(rOut+0.004, 0.005, 8, 24), flgMat); bead.position.set(0, cy, zLoftEnd+(zEnd-zLoftEnd)*f); holder.add(bead); });");
            sb.AppendLine("    if(hasVcd){ const hdl=new THREE.Mesh(new THREE.BoxGeometry(0.11, 0.022, 0.022), redMat); hdl.position.set(rOut+0.055, cy, 0.5*(zLoftEnd+zEnd)); holder.add(hdl); }");
            sb.AppendLine("  }");
            sb.AppendLine("  g.add(holder);");
            sb.AppendLine("}");
            sb.AppendLine("const toV = p => new THREE.Vector3(p[0], p[2], -p[1]);");
            sb.AppendLine("function buildScene(data, doFit){");
            sb.AppendLine("  if(typeof applySyncedTmcSettings==='function') applySyncedTmcSettings(data);");
            sb.AppendLine("  const prevVis = {}; sysDefs.forEach(s => { if(groups[s[0]]) prevVis[s[0]] = groups[s[0]].visible; });");
            sb.AppendLine("  const prevHvacVis = {}; hvacSubDefs.forEach(h => { if(hvacGroups[h[0]]) prevHvacVis[h[0]] = hvacGroups[h[0]].visible; });");
            sb.AppendLine("  DATA = data; scene.remove(rootWorld); rootWorld = new THREE.Group(); scene.add(rootWorld);");
            sb.AppendLine("  pickables.length=0; edgeLines.length=0; lidMeshes.length=0; pipeNodes.length=0; styleTargets.length=0;");
            sb.AppendLine("  sysDefs.forEach(s => { const g=new THREE.Group(); if(prevVis[s[0]]===false) g.visible=false; rootWorld.add(g); groups[s[0]]=g; });");
            sb.AppendLine("  hvacSubDefs.forEach(h => { const hg=new THREE.Group(); if(prevHvacVis[h[0]]===false) hg.visible=false; groups[2].add(hg); hvacGroups[h[0]]=hg; });");

            sb.AppendLine("  const span = Math.max(data.spanX||10, data.spanY||10, 10);");
            sb.AppendLine("  keyLight.shadow.camera.left=-span*0.8; keyLight.shadow.camera.right=span*0.8; keyLight.shadow.camera.top=span*0.8; keyLight.shadow.camera.bottom=-span*0.8; keyLight.shadow.camera.far=span*6; keyLight.shadow.camera.updateProjectionMatrix();");

            sb.AppendLine("  const floor = new THREE.Mesh(new THREE.PlaneGeometry(span*1.8, span*1.8), new THREE.ShadowMaterial({opacity:0.16})); floor.rotation.x=-Math.PI/2; floor.position.y=-0.002; floor.receiveShadow=true; rootWorld.add(floor);");
            sb.AppendLine("  gridObj = new THREE.GridHelper(span*1.5, Math.min(60, Math.max(20, Math.round(span*1.5))), 0x94a3b8, 0xdbe4ee); gridObj.material.opacity=0.35; gridObj.material.transparent=true; gridObj.visible=showGrid; rootWorld.add(gridObj);");
            sb.AppendLine("  const ceilMesh = new THREE.Mesh(new THREE.PlaneGeometry(span*1.2, span*1.2), new THREE.MeshBasicMaterial({color:0x0ea5e9, transparent:true, opacity:0.05, side:THREE.DoubleSide, depthWrite:false})); ceilMesh.rotation.x=-Math.PI/2; ceilMesh.position.y=data.ceiling||3.6; groups[10].add(ceilMesh);");

            sb.AppendLine("  if(data.arch && data.arch.length){ const pts=[]; data.arch.forEach(s=>{ pts.push(s[0],0.004,-s[1], s[2],0.004,-s[3]); }); const ag=new THREE.BufferGeometry(); ag.setAttribute('position', new THREE.Float32BufferAttribute(pts,3)); groups[7].add(new THREE.LineSegments(ag, new THREE.LineBasicMaterial({color:0x64748b, transparent:true, opacity:0.65}))); }");

            sb.AppendLine("  const sysCounts = {};");
            sb.AppendLine("  (data.items||[]).forEach(it => {");
            sb.AppendLine("    sysCounts[it.sys] = (sysCounts[it.sys]||0)+1; const g = (it.sys === 2 && hvacGroups[it.hsys || 'SA']) ? hvacGroups[it.hsys || 'SA'] : groups[it.sys]; if(!g) return;");
            sb.AppendLine("    if(it.teeSpec === 'RECT2ROUND' && it.center){ buildRect2Round3D(it,g,toV); return; }");
            sb.AppendLine("    if(it.teeSpec && it.teeSpec.startsWith('VELB|') && it.center){ buildVerticalDuctElbow3D(it,g,toV); return; }");
            sb.AppendLine("    if(it.teeSpec && it.teeSpec.startsWith('V1|') && it.center){ buildParametricTee3D(it,g,toV); return; }");
            sb.AppendLine("    if(it.block && (it.block.toUpperCase().indexOf('ELBOW90-SQ')>=0 || it.block.toUpperCase().indexOf('ELBOW90V-')>=0 || it.block.toUpperCase().indexOf('ELBOW90-VANE')>=0) && it.center){ buildSquareElbow90(it,g,toV); return; }");
            sb.AppendLine("    if(it.block && (it.block.toUpperCase().indexOf('SHOETAP')>=0 || it.block.toUpperCase().indexOf('SADDLE45')>=0) && it.center){ buildShoeTap45(it,g,toV); return; }");
            sb.AppendLine("    if(it.parts && it.parts.length && it.center){");
            sb.AppendLine("      const holder = new THREE.Group(); holder.position.copy(toV(it.center)); holder.rotation.y = (it.rot||0); if(it.sy && it.sy < 0) holder.scale.z = -1;");
            sb.AppendLine("      it.parts.forEach(p => {");
            sb.AppendLine("        const pUp = (p.c||'').toUpperCase();");
            sb.AppendLine("        const isSheetMetal = (pUp==='#CBD5E1'||pUp==='#94A3B8'||pUp==='#E2E8F0');");
            sb.AppendLine("        const isMetal = (isSheetMetal||pUp==='#64748B'||pUp==='#F59E0B');");
            sb.AppendLine("        const realSpec = (it.sys===2 && isSheetMetal && !p.em) ? getHvacMetallicSpec(it) : {color:p.c, metalness: isMetal?0.72:0.18, roughness: isMetal?0.28:0.35};");
            sb.AppendLine("        const pm = makeTrackedMat(realSpec, (it.sys===2 && isSheetMetal) ? (it.color||p.c) : p.c, p.em);");
            sb.AppendLine("        let m;");
            sb.AppendLine("        if(p.t===0){ m = new THREE.Mesh(new THREE.BoxGeometry(Math.max(0.003,p.sx), Math.max(0.003,p.sz), Math.max(0.003,p.sy)), pm); m.position.set(p.x, p.z, -p.y); }");
            sb.AppendLine("        else if(p.t===2){ m = new THREE.Mesh(new THREE.TorusGeometry(Math.max(0.004,p.R||0.02), Math.max(0.002,p.r||0.01), 20, 32, Math.abs(p.arc||Math.PI*0.5)), pm); m.position.set(p.x, p.z, -p.y); m.rotation.order='YXZ'; m.rotation.x=-Math.PI*0.5; m.rotation.y=(p.a0||0); }");
            sb.AppendLine("        else { const a=new THREE.Vector3(p.x,p.z,-p.y), b=new THREE.Vector3(p.ex,p.ez,-p.ey), dv=new THREE.Vector3().subVectors(b,a), l=dv.length(); if(l<0.002) return; m = new THREE.Mesh(new THREE.CylinderGeometry(Math.max(0.002,p.r), Math.max(0.002,p.r), l, 20), pm); m.position.addVectors(a,b).multiplyScalar(0.5); m.quaternion.setFromUnitVectors(new THREE.Vector3(0,1,0), dv.normalize()); }");
            sb.AppendLine("        m.castShadow=true; m.receiveShadow=true; m.userData=it; if(p.t===0 && (p.sx>0.06||p.sz>0.06)) addCadEdges(m); holder.add(m); pickables.push(m);");
            sb.AppendLine("      }); g.add(holder); return;");
            sb.AppendLine("    }");
            sb.AppendLine("    if((it.lod===46 || it.lod===47) && it.pts && it.pts.length >= 3 && it.shape===0){ buildTrayRiserHorizOrCross(it,g,toV); return; }");
            sb.AppendLine("    if((it.lod===44 || it.lod===45) && it.pts && it.pts.length >= 3 && it.shape===0){ buildTrayWallFitting(it,g,toV); return; }");
            sb.AppendLine("    if(it.lod===39 && it.pts && it.pts.length >= 3 && it.shape===0){ buildTrayVerticalShaft(it,g,toV); return; }");
            sb.AppendLine("    if(it.lod===38 && it.pts && it.pts.length >= 4 && it.shape===0){ buildTrayVerticalTee(it,g,toV); return; }");
            sb.AppendLine("    if((it.lod===36 || it.lod===37) && it.pts && it.pts.length >= 3 && it.shape===0){ buildTrayRiser(it,g,toV); return; }");
            sb.AppendLine("    if(it.poly && it.poly.length >= 3 && it.shape===0){ buildTrayFittingPoly(it,g,toV); return; }");
            sb.AppendLine("    if(it.pts && it.pts.length >= 2){ if(it.shape===0) buildTrayRun(it,g,toV); else if(it.shape===2) buildPipeRun(it,g,toV); else buildDuctRun(it,g,toV); return; }");
            sb.AppendLine("    if(it.block && it.block.toUpperCase().indexOf('SHOETAP')>=0 && it.center){ buildShoeTap45(it,g,toV); return; }");
            sb.AppendLine("    if(it.block && it.block.toUpperCase().indexOf('NTT-3D-SOLAR-')>=0 && it.center){ buildSolarLod450(it,g,toV); return; }");
            sb.AppendLine("    if(it.center){ const c=toV(it.center), h=Math.max(0.03,it.h||0.1), mat=makeTrackedMat(getRealisticSpec(it), it.color, false); const m=(it.shape===3)?new THREE.Mesh(new THREE.CylinderGeometry(Math.max(0.008,(it.d||it.w||0.06)*0.5),Math.max(0.008,(it.d||it.w||0.06)*0.5),h,20),mat):new THREE.Mesh(new THREE.BoxGeometry(Math.max(0.05,it.w||0.2),h,Math.max(0.05,it.dep||it.w||0.2)),mat); m.position.set(c.x,c.y+h*0.5,c.z); m.rotation.y=(it.rot||0); m.castShadow=true; m.receiveShadow=true; m.userData=it; addCadEdges(m); g.add(m); pickables.push(m); }");
            sb.AppendLine("  });");

            // Clashes
            sb.AppendLine("  const cList = document.getElementById('clash-list'); cList.innerHTML='';");
            sb.AppendLine("  const clashes = data.clashes || []; document.getElementById('dtClash').textContent = `Va chạm (${clashes.length})`;");
            sb.AppendLine("  if(!clashes.length) cList.innerHTML = '<div style=\"color:#16a34a;font-weight:600;padding:8px;\">✅ Không phát hiện va chạm 3D nào giữa các hệ MEP!</div>';");
            sb.AppendLine("  clashes.forEach(c => {");
            sb.AppendLine("    const p = toV(c.pos); const sp = new THREE.Mesh(new THREE.SphereGeometry(0.14,18,18), new THREE.MeshStandardMaterial({color:0xff2222, emissive:0xff0000, emissiveIntensity:0.8, transparent:true, opacity:0.85})); sp.position.copy(p); groups[11].add(sp);");
            sb.AppendLine("    const div = document.createElement('div'); div.className='clash-item'; div.innerHTML = `<b>${c.pair}</b><br/>${c.text}`;");
            sb.AppendLine("    div.onclick = () => { smoothFlyTo(new THREE.Vector3(p.x+1.6,p.y+1.2,p.z+1.6), p); if(window.IS_LIVE_CAD) fetch(`/api/zoompt?x=${c.cadX}&y=${c.cadY}`, {method:'POST'}); logCmd('Bay tới Va chạm #' + c.idx); }; cList.appendChild(div);");
            sb.AppendLine("  });");

            // System toggles in Right Dock
            sb.AppendLine("  const tog = document.getElementById('sys-toggles'); tog.innerHTML='';");
            sb.AppendLine("  sysDefs.forEach(s => { const cnt=(s[0]<=6||s[0]===8||s[0]===9)?(sysCounts[s[0]]||0):(s[0]===11?clashes.length:''); const row=document.createElement('div'); row.className='sys-row'; row.innerHTML=`<label><input type='checkbox' ${groups[s[0]].visible?'checked':''} data-s='${s[0]}'><span class='dot' style='background:${s[2]}'></span><span>${s[1]}</span></label><span class='cnt'>${cnt}</span>`; row.querySelector('input').onchange = e => { groups[s[0]].visible=e.target.checked; renderRibbon(); }; tog.appendChild(row); });");

            // Headers & Badges
            sb.AppendLine("  const nItems = (data.items||[]).length;");
            sb.AppendLine("  const maxH = Math.max(4.5, (data.ceiling||3.6)+1.2); const rng=document.getElementById('rngClipZ'); rng.max=maxH.toFixed(2); rng.value=maxH.toFixed(2); clipPlaneZ.constant=999; document.getElementById('lblClipZ').textContent='Tắt';");
            sb.AppendLine("  document.getElementById('hdrTitle').textContent = 'NTT TOOLS PRO — ' + (data.drawing||'BIM 3D Studio');");
            sb.AppendLine("  document.getElementById('hdrSub').textContent = `${nItems} đối tượng LOD400 • ${clashes.length} va chạm • Trần +${(data.ceiling||3.6).toFixed(2)}m`;");
            sb.AppendLine("  const fl = document.getElementById('btnFloatReload'); if(fl) fl.textContent = `RELOAD AUTOCAD (${nItems})`;");

            sb.AppendLine("  setVisualStyle(visualStyle); applyThemeColors(); applyPipeScale(pipeScale); renderRibbon();");
            sb.AppendLine("  if(doFit) fitAll(false);");
            sb.AppendLine("}");

            // Visual Style & Toggles
            sb.AppendLine("window.setVisualStyle = mode => {");
            sb.AppendLine("  visualStyle = mode;");
            sb.AppendLine("  document.getElementById('vp-style-lbl').textContent = mode==='realistic'?'Realistic PBR':mode==='bim'?'Màu Hệ BIM':mode==='hidden'?'Hidden Line':'X-Ray';");
            sb.AppendLine("  styleTargets.forEach(t => {");
            sb.AppendLine("    if(mode==='realistic'){ t.mat.color.set(t.realSpec.color); t.mat.metalness=t.realSpec.metalness; t.mat.roughness=t.realSpec.roughness; t.mat.transparent=false; t.mat.opacity=1; }");
            sb.AppendLine("    else if(mode==='bim'){ t.mat.color.set(t.bimHex); t.mat.metalness=0.22; t.mat.roughness=0.42; t.mat.transparent=false; t.mat.opacity=1; }");
            sb.AppendLine("    else if(mode==='hidden'){ t.mat.color.set(isDark?'#cbd5e1':'#ffffff'); t.mat.metalness=0; t.mat.roughness=0.92; t.mat.transparent=false; t.mat.opacity=1; }");
            sb.AppendLine("    else { t.mat.color.set(t.bimHex); t.mat.metalness=0.15; t.mat.roughness=0.4; t.mat.transparent=true; t.mat.opacity=0.28; }");
            sb.AppendLine("    t.mat.needsUpdate = true;");
            sb.AppendLine("  });");
            sb.AppendLine("  if(mode==='hidden') showEdges = true;");
            sb.AppendLine("  edgeLines.forEach(e => { e.visible = showEdges; e.material.opacity = (mode==='hidden')?0.88:(isDark?0.50:0.34); });");
            sb.AppendLine("  document.getElementById('sbEdges').classList.toggle('on', showEdges); renderRibbon();");
            sb.AppendLine("};");

            sb.AppendLine("window.toggleTheme = () => { isDark = !isDark; applyThemeColors(); if(visualStyle==='hidden') setVisualStyle('hidden'); renderRibbon(); };");
            sb.AppendLine("window.toggleEdges = () => { showEdges = !showEdges; document.getElementById('sbEdges').classList.toggle('on', showEdges); edgeLines.forEach(e=>e.visible=showEdges); renderRibbon(); };");
            sb.AppendLine("window.toggleLid = () => { showLid = !showLid; document.getElementById('sbLid').classList.toggle('on', showLid); lidMeshes.forEach(m=>m.visible=showLid); renderRibbon(); };");
            sb.AppendLine("window.toggleGrid = () => { showGrid = !showGrid; document.getElementById('sbGrid').classList.toggle('on', showGrid); if(gridObj) gridObj.visible=showGrid; renderRibbon(); };");
            sb.AppendLine("window.applyPipeScale = s => { pipeScale = s; document.getElementById('rngPipeScale').value=s; document.getElementById('lblPipeScale').textContent = s.toFixed(1)+'×'+(s<=1.01?' (1:1)':''); pipeNodes.forEach(p=>{ if(p.isPipe) p.mesh.scale.set(s,1,s); else if(p.isSphere) p.mesh.scale.set(s,s,s); }); };");
            sb.AppendLine("document.getElementById('rngPipeScale').oninput = e => applyPipeScale(parseFloat(e.target.value));");
            sb.AppendLine("document.getElementById('rngClipZ').oninput = e => { const v=parseFloat(e.target.value), mx=parseFloat(e.target.max); if(v>=mx-0.05){ clipPlaneZ.constant=999; document.getElementById('lblClipZ').textContent='Tắt'; } else { clipPlaneZ.constant=v; document.getElementById('lblClipZ').textContent='+'+v.toFixed(2)+'m'; } };");

            sb.AppendLine("window.fitAll = anim => { const span=Math.max(DATA?DATA.spanX:10, DATA?DATA.spanY:10, 8), d=span*0.85, p=new THREE.Vector3(d*0.68, d*0.54+1.5, d*0.68), t=new THREE.Vector3(0,2.2,0); if(anim) smoothFlyTo(p,t); else { camera.position.copy(p); controls.target.copy(t); resizeViewport(); } };");

            // Picking + Measure + Double-Click Fly-To + Live Coordinate Readout
            sb.AppendLine("const ray = new THREE.Raycaster(), mouse = new THREE.Vector2(), floorPlane = new THREE.Plane(new THREE.Vector3(0,1,0), 0), hitPtTmp = new THREE.Vector3();");
            sb.AppendLine("let measureMode = false, mPt1 = null, mGroup = new THREE.Group(); scene.add(mGroup);");
            sb.AppendLine("window.toggleMeasure = () => { measureMode=!measureMode; mPt1=null; mGroup.clear(); const h=document.getElementById('measure-hud'); h.style.display=measureMode?'block':'none'; h.textContent='📏 Đo 3D: Click điểm 1 trên ống/máng...'; renderRibbon(); };");

            // === 3D LIVE CABLE TRAY (TMC) DRAWING ENGINE ===
            sb.AppendLine("const tmcDraw = { active:false, ortho:true, verticalMode:false, vRotDeg:0, rollDeg:0, elMm:3200, pts:[], hoverPt:null, snapInfo:'', group:new THREE.Group(), planeGrid:null, ring:null, downX:0, downY:0, dragged:false };");
            sb.AppendLine("scene.add(tmcDraw.group);");
            sb.AppendLine("function parseElMm(str){ const m=String(str||'').replace(',','.').match(/[-+]?\\d+(?:\\.\\d+)?/); if(!m) return 3200; let v=parseFloat(m[0]); if(Math.abs(v)<40) v*=1000; return Math.round(v); }");
            sb.AppendLine("function fmtElM(mm){ const r=Math.round(mm); return (r>=0?'+':'')+r+'mm'; }");
            sb.AppendLine("function updateTmcVertBtn(){ const b=document.getElementById('btnTmcVert'); if(!b) return; b.style.background=tmcDraw.verticalMode?'#ea580c':'#334155'; b.style.borderColor=tmcDraw.verticalMode?'#fb923c':'#475569'; b.textContent=tmcDraw.verticalMode?'↕ Đang kéo Z (V)':'↕ Trục đứng (V)'; updateTmcRotBtn(); }");
            sb.AppendLine("function updateTmcRotBtn(){ const b=document.getElementById('btnTmcRot'); if(!b) return; const deg=tmcDraw.verticalMode?tmcDraw.vRotDeg:tmcDraw.rollDeg; b.textContent=(tmcDraw.verticalMode?'↻ Xoay ':'↻ Lật ')+deg+'° (R)'; b.style.background=deg>0?'#0284c7':'#334155'; b.style.borderColor=deg>0?'#38bdf8':'#475569'; }");
            sb.AppendLine("window.clampTmcH = (wId, hId) => { const wEl=document.getElementById(wId), hEl=document.getElementById(hId); if(!wEl||!hEl) return; const w=parseFloat(wEl.value)||100, h=parseFloat(hEl.value)||100; if(h>w){ const wStr=String(Math.round(w)); let found=false; for(let i=0;i<hEl.options.length;i++){ if(parseFloat(hEl.options[i].value)===Math.round(w)){ hEl.selectedIndex=i; found=true; break; } } if(!found){ const opt=document.createElement('option'); opt.value=wStr; opt.textContent=(hId==='selPanelTrayH'?'H':'')+wStr; hEl.insertBefore(opt, hEl.firstChild); hEl.value=wStr; } if(typeof logCmd==='function') logCmd('📏 Quy chuẩn H ≤ W: tự động bóp chiều cao H xuống '+wStr+'mm theo W='+wStr+'mm.'); } };");
            sb.AppendLine("function updateTmcWorkPlane(){ if(tmcDraw.planeGrid){ scene.remove(tmcDraw.planeGrid); tmcDraw.planeGrid=null; } if(!tmcDraw.active) return; const g=new THREE.GridHelper(60, 60, 0x00E5FF, 0x0284c7); g.position.y=tmcDraw.elMm/1000; g.material.opacity=0.22; g.material.transparent=true; scene.add(g); tmcDraw.planeGrid=g; }");
            sb.AppendLine("window.toggleTmcDraw = () => { if(tmcDraw.active){ cancelTmcDraw(); return; } if(!window.IS_LIVE_CAD){ logCmd('Chế độ vẽ TMC 3D cần kết nối Live AutoCAD (chạy lệnh NTT3D trong CAD).'); return; } if(measureMode) toggleMeasure(); tmcDraw.active=true; tmcDraw.verticalMode=false; tmcDraw.pts=[]; tmcDraw.hoverPt=null; tmcDraw.elMm=parseElMm(document.getElementById('tmcEl').value); document.getElementById('tmc-draw-bar').style.display='flex'; document.getElementById('vp-pill').textContent='🛠️ ĐANG VẼ TMC 3D (Click: Đặt điểm | Kéo Trái: Xoay 3D | Phải/Giữa: Pan | [V]: Trục Đứng Z | [R]: Xoay 90° | Enter: Xong | ESC: Hủy)'; controls.mouseButtons.LEFT=THREE.MOUSE.ROTATE; renderer.domElement.style.cursor='crosshair'; updateTmcVertBtn(); updateTmcWorkPlane(); renderRibbon(); logCmd('🛠️ Đã bật Vẽ TMC 3D (EL '+fmtElM(tmcDraw.elMm)+'). Click trái đặt điểm, kéo giữ chuột trái để xoay góc nhìn 3D thoải mái...'); };");
            sb.AppendLine("window.cancelTmcDraw = () => { tmcDraw.active=false; tmcDraw.verticalMode=false; tmcDraw.pts=[]; tmcDraw.hoverPt=null; tmcDraw.group.clear(); if(tmcDraw.planeGrid){ scene.remove(tmcDraw.planeGrid); tmcDraw.planeGrid=null; } document.getElementById('tmc-draw-bar').style.display='none'; document.getElementById('tmc-len-badge').style.display='none'; document.getElementById('vp-pill').textContent='3D SOLID VIEW [PERSP] (Kéo Trái: Orbit | Click: Chọn | Đúp: Phóng cận | Phải/Giữa: Pan | Cuộn: Zoom)'; controls.mouseButtons.LEFT=THREE.MOUSE.ROTATE; renderer.domElement.style.cursor='default'; updateTmcVertBtn(); renderRibbon(); logCmd('Đã thoát chế độ Vẽ TMC 3D.'); };");
            sb.AppendLine("window.toggleTmcOrtho = () => { tmcDraw.ortho=!tmcDraw.ortho; const b=document.getElementById('btnTmcOrtho'); b.style.background=tmcDraw.ortho?'#0284c7':'#334155'; b.textContent=tmcDraw.ortho?'Ortho 90°':'Tự do'; };");
            sb.AppendLine("window.toggleTmcVertical = () => { if(!tmcDraw.active) return; if(tmcDraw.pts.length===0){ logCmd('Hãy click chọn 1 điểm (X,Y) gốc trên lưới hoặc trên thân TMC trước khi bấm [V] kéo trục đứng.'); return; } tmcDraw.verticalMode=!tmcDraw.verticalMode; updateTmcVertBtn(); logCmd(tmcDraw.verticalMode?'↕ ĐÃ BẬT KÉO TRỤC ĐỨNG Z: Rê chuột lên/xuống để chọn cao độ đích, click trái chốt (bấm R xoay 90°).':'Đã quay lại vẽ ngang mặt phẳng EL '+fmtElM(tmcDraw.elMm)); };");
            sb.AppendLine("window.rotateTmcVert90 = () => { if(tmcDraw.verticalMode){ tmcDraw.vRotDeg=(tmcDraw.vRotDeg+90)%360; logCmd('↻ Đã xoay hướng lưng trục đứng sang góc '+tmcDraw.vRotDeg+'°.'); } else { tmcDraw.rollDeg=(tmcDraw.rollDeg+90)%360; const lbl=tmcDraw.rollDeg===0?'Ngửa lên (0°)':(tmcDraw.rollDeg===90?'Dựng đứng sang trái (90°)':(tmcDraw.rollDeg===180?'Úp xuống (180°)':'Dựng đứng sang phải (270°)')); logCmd('↻ Đã lật thân máng ngang: '+lbl); } updateTmcRotBtn(); rebuildTmcPreview(); };");
            sb.AppendLine("window.onTmcElChanged = () => { const newEl=parseElMm(document.getElementById('tmcEl').value); if(Math.abs(newEl-tmcDraw.elMm)<10) return; tmcDraw.elMm=newEl; document.getElementById('tmcEl').value=fmtElM(newEl); updateTmcWorkPlane(); if(tmcDraw.active && tmcDraw.pts.length>0){ const last=tmcDraw.pts[tmcDraw.pts.length-1]; tmcDraw.pts.push(new THREE.Vector3(last.x, newEl/1000, last.z)); rebuildTmcPreview(); logCmd('🪜 Đã tạo bước nhảy Riser sang EL '+fmtElM(newEl)+'. Click điểm tiếp theo hoặc Enter hoàn tất.'); } };");
            sb.AppendLine("window.nudgeTmcDrawEl = d => { const el=parseElMm(document.getElementById('tmcEl').value)+d; document.getElementById('tmcEl').value=fmtElM(el); onTmcElChanged(); };");
            sb.AppendLine("window.undoTmcPt = () => { tmcDraw.verticalMode=false; updateTmcVertBtn(); if(tmcDraw.pts.length>0){ tmcDraw.pts.pop(); if(tmcDraw.pts.length>0){ tmcDraw.elMm=Math.round(tmcDraw.pts[tmcDraw.pts.length-1].y*1000); document.getElementById('tmcEl').value=fmtElM(tmcDraw.elMm); updateTmcWorkPlane(); } rebuildTmcPreview(); logCmd('↩ Đã hoàn tác 1 điểm vẽ TMC 3D.'); } };");
            sb.AppendLine("function findTmcSnap(rawPt){ if(!DATA||!DATA.items) return null; let best=null, bestD=0.45; const curElMm=rawPt.y*1000; for(const it of DATA.items){ if(it.sys!==0||!it.pts||it.pts.length<2) continue; for(let i=0;i<it.pts.length;i++){ const p=it.pts[i], v=toV(p); if(Math.abs(p[2]*1000-curElMm)>300) continue; const d2=Math.hypot(v.x-rawPt.x, v.z-rawPt.z); if(d2<bestD){ bestD=d2; best={pt:v, kind:'ĐẦU MÚT', elMm:Math.round(p[2]*1000), item:it}; } } for(let i=0;i<it.pts.length-1;i++){ const p1=it.pts[i], p2=it.pts[i+1]; const a=toV(p1), b=toV(p2); const ab=new THREE.Vector3().subVectors(b,a), l2=ab.x*ab.x+ab.z*ab.z; if(l2<0.005) continue; const t=Math.max(0.02, Math.min(0.98, ((rawPt.x-a.x)*ab.x+(rawPt.z-a.z)*ab.z)/l2)); const pr=new THREE.Vector3(a.x+ab.x*t, a.y+ab.y*t, a.z+ab.z*t); if(Math.abs(pr.y*1000-curElMm)>300) continue; const d2=Math.hypot(pr.x-rawPt.x, pr.z-rawPt.z); if(d2<0.35 && d2<bestD){ bestD=d2; best={pt:pr, kind:'THÂN TÊ', elMm:Math.round(pr.y*1000), item:it}; } } } return best; }");
            sb.AppendLine("function raySnapExistingTmc(){ const snapMeshes=pickables.filter(m=>m.userData && (m.userData.sys===0 || m.userData.sys===8 || m.userData.lod===1 || m.userData.lod===2 || (m.userData.block||'').toUpperCase().includes('TUDIEN'))); if(!snapMeshes.length) return null; const hits=ray.intersectObjects(snapMeshes, false); if(!hits.length) return null; const h=hits[0], it=h.object.userData, hp=h.point; const isPanel=(it.sys===8 || it.lod===1 || it.lod===2 || (it.block||'').toUpperCase().includes('TUDIEN')); if(isPanel){ const bx=new THREE.Box3().setFromObject(h.object); const hM=(parseFloat(document.getElementById('tmcH').value)||100)/1000; const nearBot=Math.abs(hp.y-bx.min.y)<=Math.abs(hp.y-bx.max.y); const snapY=nearBot?Math.max(0.05, bx.min.y - hM - 0.02):(bx.max.y + 0.02); const elMm=Math.round(snapY*1000); return {pt:new THREE.Vector3(hp.x, snapY, hp.z), kind:nearBot?'DƯỚI ĐÁY TỦ':'TRÊN ĐỈNH TỦ', elMm, item:null}; } if(it.lod===39){ const elMm=Math.max(50, Math.round(hp.y*20)*50); return {pt:new THREE.Vector3(hp.x, elMm/1000, hp.z), kind:'MÉP MÁNG ĐỨNG', elMm, item:it}; } if(it.pts && it.pts.length>=2){ let bestEnd=null, bestEndD=0.42; for(let i=0;i<it.pts.length;i++){ const p=it.pts[i], v=toV(p), d=v.distanceTo(hp); if(d<bestEndD){ bestEndD=d; bestEnd={pt:v, kind:'MÉP ĐẦU MÚT', elMm:Math.round(p[2]*1000), item:it}; } } if(bestEnd) return bestEnd; let bestSeg=null, bestSegD=1e9; for(let i=0;i<it.pts.length-1;i++){ const a=toV(it.pts[i]), b=toV(it.pts[i+1]), ab=new THREE.Vector3().subVectors(b,a), l2=ab.lengthSq(); if(l2<1e-5) continue; const t=Math.max(0, Math.min(1, new THREE.Vector3().subVectors(hp,a).dot(ab)/l2)); const pr=a.clone().addScaledVector(ab, t); const d=pr.distanceTo(hp); if(d<bestSegD){ bestSegD=d; bestSeg={pt:pr, kind:'MÉP THÂN MÁNG', elMm:Math.round(pr.y*1000), item:it}; } } if(bestSeg) return bestSeg; } const elMm=Math.round(it.elMm!=null?it.elMm:(hp.y*1000)); return {pt:new THREE.Vector3(hp.x, elMm/1000, hp.z), kind:'MÉP PHỤ KIỆN', elMm, item:it}; }");
            sb.AppendLine("function inheritTmcFromExisting(it){ if(!it || it.sys!==0) return; const tVal=it.ladder?'Ladder':(it.tray?'Perforated':'Trunking'); const setSel=(id,val)=>{ const el=document.getElementById(id); if(!el||val==null) return; const sv=String(val); let found=false; for(let i=0;i<el.options.length;i++){ if(el.options[i].value===sv){ el.value=sv; found=true; break; } } if(!found && (id==='tmcW'||id==='tmcH')){ const o=document.createElement('option'); o.value=sv; o.textContent=sv; el.appendChild(o); el.value=sv; } }; setSel('tmcType', tVal); if(it.w && it.w>=0.04) setSel('tmcW', Math.round(it.w*1000)); if(it.h && it.h>=0.03) setSel('tmcH', Math.round(it.h*1000)); const mt=(it.matTag||'').toUpperCase(); if(mt==='HDG') setSel('tmcMat','2'); else if(mt==='GI'||mt==='ZN') setSel('tmcMat','1'); else if(mt==='STD') setSel('tmcMat','0'); }");
            sb.AppendLine("function compute3DCursorPt(state, e, elInputId, updatePlaneFn, raySnapFn, planeSnapFn, allowOrtho){");
            sb.AppendLine("  const r=renderer.domElement.getBoundingClientRect(); mouse.x=((e.clientX-r.left)/r.width)*2-1; mouse.y=-((e.clientY-r.top)/r.height)*2+1; ray.setFromCamera(mouse, camera);");
            sb.AppendLine("  if(state.verticalMode && state.pts.length>0){ const last=state.pts[state.pts.length-1]; const nrm=new THREE.Vector3(camera.position.x-last.x, 0, camera.position.z-last.z); if(nrm.lengthSq()<1e-4) nrm.set(0,0,1); else nrm.normalize(); const vp=new THREE.Plane().setFromNormalAndCoplanarPoint(nrm, last), hit=new THREE.Vector3(); if(!ray.ray.intersectPlane(vp, hit)) return null; state.snapInfo='TRỤC ĐỨNG Z'; return new THREE.Vector3(last.x, Math.max(0, Math.round(hit.y*20)/20), last.z); }");
            sb.AppendLine("  // CHỈ tự hút đổi cao độ EL ở Điểm 1 (pts.length===0); từ Điểm 2 trở đi KHÓA CHẶT cao độ ngang state.elMm (chống nhảy lên trời khi rê qua máng/tủ khác!)");
            sb.AppendLine("  const dSn=raySnapFn?raySnapFn():null;");
            sb.AppendLine("  if(dSn){");
            sb.AppendLine("    if(state.pts.length===0){ state.snapInfo=dSn.kind+' '+fmtElM(dSn.elMm); state.elMm=dSn.elMm; document.getElementById(elInputId).value=fmtElM(dSn.elMm); if(state===tmcDraw && dSn.item) inheritTmcFromExisting(dSn.item); updatePlaneFn(); return new THREE.Vector3(dSn.pt.x, state.elMm/1000, dSn.pt.z); }");
            sb.AppendLine("    if(Math.abs(dSn.elMm - state.elMm)<=200){ state.snapInfo=dSn.kind+' '+fmtElM(state.elMm); return new THREE.Vector3(dSn.pt.x, state.elMm/1000, dSn.pt.z); }");
            sb.AppendLine("  }");
            sb.AppendLine("  const camDir=new THREE.Vector3(); camera.getWorldDirection(camDir);");
            sb.AppendLine("  if(Math.abs(camDir.y)<0.22){ const refPt=state.pts.length>0?state.pts[state.pts.length-1]:new THREE.Vector3(0, state.elMm/1000, 0); const vpN=new THREE.Vector3(-camDir.x, 0, -camDir.z); if(vpN.lengthSq()<1e-4) vpN.set(0,0,1); else vpN.normalize(); const rawRight=new THREE.Vector3().crossVectors(new THREE.Vector3(0,1,0), vpN).normalize(); const vRight=(allowOrtho && state.ortho)?(Math.abs(rawRight.x)>=Math.abs(rawRight.z)?new THREE.Vector3(Math.sign(rawRight.x)||1,0,0):new THREE.Vector3(0,0,Math.sign(rawRight.z)||1)):rawRight; const vp=new THREE.Plane().setFromNormalAndCoplanarPoint(vpN, refPt), hit=new THREE.Vector3(); if(!ray.ray.intersectPlane(vp, hit)) return null; let out; if(state.pts.length>0){ const prev=state.pts[state.pts.length-1], du=new THREE.Vector3().subVectors(hit, prev).dot(vRight), rDu=Math.round(du*20)/20; out=prev.clone().addScaledVector(vRight, rDu); out.y=state.elMm/1000; state.snapInfo='NGANG KHÓA TRỤC '+fmtElM(state.elMm); } else { out=new THREE.Vector3(Math.round(hit.x*20)/20, Math.max(0.05, Math.round(hit.y*20)/20), Math.round(hit.z*20)/20); state.elMm=Math.round(out.y*1000); document.getElementById(elInputId).value=fmtElM(state.elMm); state.snapInfo='MẶT ĐỨNG '+fmtElM(state.elMm); } return out; }");
            sb.AppendLine("  const wp=new THREE.Plane(new THREE.Vector3(0,1,0), -state.elMm/1000), hit=new THREE.Vector3(); if(!ray.ray.intersectPlane(wp, hit)) return null;");
            sb.AppendLine("  const pSn=planeSnapFn?planeSnapFn(hit):null;");
            sb.AppendLine("  if(pSn && (state.pts.length===0 || Math.abs(pSn.elMm - state.elMm)<=200)){ state.snapInfo=pSn.kind+' '+fmtElM(state.pts.length===0?pSn.elMm:state.elMm); if(state.pts.length===0){ state.elMm=pSn.elMm; document.getElementById(elInputId).value=fmtElM(pSn.elMm); if(state===tmcDraw && pSn.item) inheritTmcFromExisting(pSn.item); updatePlaneFn(); } return new THREE.Vector3(pSn.pt.x, state.elMm/1000, pSn.pt.z); }");
            sb.AppendLine("  state.snapInfo=''; let out=new THREE.Vector3(Math.round(hit.x*20)/20, state.elMm/1000, Math.round(hit.z*20)/20);");
            sb.AppendLine("  if(state.pts.length>0 && allowOrtho && (state.ortho || e.shiftKey)){ const prev=state.pts[state.pts.length-1], dx=out.x-prev.x, dz=out.z-prev.z, len=Math.hypot(dx,dz); if(len>0.02){ const step=e.shiftKey?(Math.PI/4):(Math.PI/2), ang=Math.round(Math.atan2(dz,dx)/step)*step, rLen=Math.round(len*20)/20; out.x=prev.x+Math.cos(ang)*rLen; out.z=prev.z+Math.sin(ang)*rLen; } } return out;");
            sb.AppendLine("}");
            sb.AppendLine("function updateDrawBadge(state, e, pt){ const bd=document.getElementById('tmc-len-badge'); if(!pt){ bd.style.display='none'; return; } const ox=(DATA&&DATA.originX)||0, oy=(DATA&&DATA.originY)||0, curZmm=Math.round(pt.y*1000); document.getElementById('sbCoord').textContent=`X ${(ox+pt.x*1000).toFixed(0)}   Y ${(oy-pt.z*1000).toFixed(0)}   Z ${curZmm}`; let txt=fmtElM(curZmm); if(state.pts.length>0){ const prev=state.pts[state.pts.length-1]; if(state.verticalMode){ const dzMm=Math.round((pt.y-prev.y)*1000); txt=`↕ ΔZ = ${dzMm>=0?'+':''}${dzMm} mm | EL ${fmtElM(curZmm)}`; } else { txt=`L = ${Math.round(prev.distanceTo(pt)*1000)} mm | ${txt}`; } } if(state.snapInfo && !state.verticalMode) txt=`🧲 ${state.snapInfo} | `+txt; bd.textContent=txt; bd.style.left=(e.clientX+14)+'px'; bd.style.top=(e.clientY+14)+'px'; bd.style.display='block'; }");
            sb.AppendLine("function computeTmcCursorPt(e){ return compute3DCursorPt(tmcDraw, e, 'tmcEl', updateTmcWorkPlane, raySnapExistingTmc, findTmcSnap, true); }");
            sb.AppendLine("window.rebuildTmcPreview = () => { tmcDraw.group.clear(); if(!tmcDraw.active) return; const wM=(parseFloat(document.getElementById('tmcW').value)||300)/1000, hM=(parseFloat(document.getElementById('tmcH').value)||100)/1000; const ghostMat=new THREE.MeshStandardMaterial({color:0x00E5FF, transparent:true, opacity:0.62, roughness:0.35, metalness:0.4, side:THREE.DoubleSide}); const riserMat=new THREE.MeshStandardMaterial({color:0xFF9100, transparent:true, opacity:0.68, roughness:0.35, metalness:0.4}); const allPts=tmcDraw.pts.slice(); if(tmcDraw.hoverPt) allPts.push(tmcDraw.hoverPt); const vYaw=-tmcDraw.vRotDeg*Math.PI/180, rollRad=(tmcDraw.rollDeg||0)*Math.PI/180; const hw=wM*0.5, th=Math.max(0.012, Math.min(0.02, hM*0.14)); const uProf=[[-hw,hM],[-hw,0],[hw,0],[hw,hM],[hw-th,hM],[hw-th,th],[-hw+th,th],[-hw+th,hM]]; for(let i=0;i<allPts.length-1;i++){ const a=allPts[i], b=allPts[i+1], dv=new THREE.Vector3().subVectors(b,a), len=dv.length(); if(len<0.02) continue; const isVert=Math.abs(dv.y)>0.04 && Math.hypot(dv.x,dv.z)<0.05; if(isVert){ const m=new THREE.Mesh(new THREE.BoxGeometry(hM, Math.abs(dv.y), wM), riserMat); m.position.set(a.x, (a.y+b.y)*0.5, a.z); m.rotation.y=vYaw; tmcDraw.group.add(m); } else { const geo=buildSweptProfileGeo([a,b], uProf, true, rollRad, hM*0.5); if(geo){ const m=new THREE.Mesh(geo, ghostMat); tmcDraw.group.add(m); } else { const m=new THREE.Mesh(new THREE.BoxGeometry(len, hM, wM), ghostMat); m.position.set((a.x+b.x)*0.5, a.y+hM*0.5, (a.z+b.z)*0.5); m.rotation.y=Math.atan2(-dv.z, dv.x); tmcDraw.group.add(m); } } } allPts.forEach((p,idx)=>{ const sp=new THREE.Mesh(new THREE.SphereGeometry(idx===allPts.length-1?0.055:0.04, 12, 12), new THREE.MeshBasicMaterial({color:tmcDraw.snapInfo&&idx===allPts.length-1?0xFF9100:0x00E5FF})); sp.position.set(p.x, p.y+hM*0.5, p.z); tmcDraw.group.add(sp); }); };");
            sb.AppendLine("window.applySyncedTmcSettings = (data) => { const cfg=data&&data.tmcSettings; if(!cfg) return; const setSel=(id,val)=>{ const el=document.getElementById(id); if(!el||val==null) return; const sv=String(val); let found=false; for(let i=0;i<el.options.length;i++){ if(el.options[i].value===sv){ el.value=sv; found=true; break; } } if(!found && (id==='tmcW'||id==='tmcH')){ const o=document.createElement('option'); o.value=sv; o.textContent=sv; el.appendChild(o); el.value=sv; } }; setSel('tmcType', cfg.type); setSel('tmcW', cfg.w); setSel('tmcH', cfg.h); if(cfg.elMm!=null && !tmcDraw.active){ tmcDraw.elMm=cfg.elMm; const elIn=document.getElementById('tmcEl'); if(elIn) elIn.value=fmtElM(cfg.elMm); } const supCb=document.getElementById('tmcSup'); if(supCb && cfg.insertSupports!=null) supCb.checked=!!cfg.insertSupports; const supSp=document.getElementById('tmcSupSp'); if(supSp && cfg.supportSpacingM!=null) supSp.value=String(cfg.supportSpacingM); setSel('tmcMat', cfg.material); setSel('tmcStyle', cfg.fittingStyle); };");
            sb.AppendLine("window.syncTmcSettingsToCad = () => { if(!window.IS_LIVE_CAD) return; const payload={ type:document.getElementById('tmcType').value, w:parseFloat(document.getElementById('tmcW').value)||300, h:parseFloat(document.getElementById('tmcH').value)||100, elMm:parseElMm(document.getElementById('tmcEl').value), insertSupports:document.getElementById('tmcSup')?document.getElementById('tmcSup').checked:true, supportSpacingM:parseFloat(document.getElementById('tmcSupSp')?document.getElementById('tmcSupSp').value:'1.5')||1.5, material:parseInt(document.getElementById('tmcMat')?document.getElementById('tmcMat').value:'1')||0, fittingStyle:parseInt(document.getElementById('tmcStyle')?document.getElementById('tmcStyle').value:'0')||0 }; fetch('/api/sync_tmc_settings',{method:'POST', headers:{'Content-Type':'application/json'}, body:JSON.stringify(payload)}).catch(()=>{}); };");
            sb.AppendLine("const wallConnect = { active:false, item1:null };");
            sb.AppendLine("window.startWallConnect = () => { if(!window.IS_LIVE_CAD){ logCmd('Cần kết nối Live AutoCAD (NTT3D).'); return; } if(!selectedItem || !selectedItem.handle || selectedItem.sys!==0){ logCmd('⚠️ Hãy click chọn 1 đoạn Máng/Khay/Thang cáp (hoặc Trục đứng) trước khi bấm [N].'); return; } if(tmcDraw.active) cancelTmcDraw(); if(move3d.active) cancelMoveMode(); wallConnect.active=true; wallConnect.item1=selectedItem; document.getElementById('vp-pill').textContent='🔗 NỐI TÊ / CO ÁP TƯỜNG [N]: Click chọn đoạn Máng / Trục đứng thứ 2 để tự nối khít 0.00mm (ESC hủy)...'; renderer.domElement.style.cursor='crosshair'; logCmd('🔗 Đã chọn Máng 1 ('+(selectedItem.sub||selectedItem.block||selectedItem.handle)+') — Click chọn Máng 2 áp tường để tự nối Tê đứng / Co vuông...'); };");
            sb.AppendLine("window.cancelWallConnect = () => { if(!wallConnect.active) return; wallConnect.active=false; wallConnect.item1=null; document.getElementById('vp-pill').textContent='3D SOLID VIEW [PERSP] (Kéo Trái: Orbit | Click: Chọn | Đúp: Phóng cận | Phải/Giữa: Pan | Cuộn: Zoom)'; renderer.domElement.style.cursor='default'; logCmd('Đã hủy nối Tê/Co áp tường [N].'); };");
            sb.AppendLine("async function executeWallConnect(it1, it2){ if(!it1||!it2||!it1.handle||!it2.handle||it1.handle===it2.handle){ logCmd('⚠️ Hãy chọn 2 đoạn máng khác nhau.'); return; } logCmd('⏳ Đang tự nối phụ kiện áp tường [N] trên AutoCAD...'); try { const r=await fetch('/api/connect_wall_trays',{method:'POST', headers:{'Content-Type':'application/json'}, body:JSON.stringify({h1:it1.handle, h2:it2.handle})}); const res=await r.json(); logCmd(res.ok?('✅ '+res.msg):('❌ '+res.msg)); cancelWallConnect(); if(res.ok) await refreshFromCad(); } catch(ex){ logCmd('❌ Lỗi nối phụ kiện áp tường [N]: '+ex); cancelWallConnect(); } }");
            sb.AppendLine("window.commitTmcDraw = async () => { if(!tmcDraw.active) return; if(tmcDraw.pts.length<2){ logCmd('Cần click ít nhất 2 điểm để tạo tuyến TMC.'); return; } const ox=(DATA&&DATA.originX)||0, oy=(DATA&&DATA.originY)||0; const cadPts=tmcDraw.pts.map(p=>({x:Math.round(ox+p.x*1000), y:Math.round(oy-p.z*1000), z:Math.round(p.y*1000)})); const payload={type:document.getElementById('tmcType').value, w:parseFloat(document.getElementById('tmcW').value)||300, h:parseFloat(document.getElementById('tmcH').value)||100, vRotDeg:tmcDraw.vRotDeg, rollDeg:tmcDraw.rollDeg||0, insertSupports:document.getElementById('tmcSup')?document.getElementById('tmcSup').checked:true, supportSpacingM:parseFloat(document.getElementById('tmcSupSp')?document.getElementById('tmcSupSp').value:'1.5')||1.5, material:parseInt(document.getElementById('tmcMat')?document.getElementById('tmcMat').value:'1')||0, fittingStyle:parseInt(document.getElementById('tmcStyle')?document.getElementById('tmcStyle').value:'0')||0, pts:cadPts}; logCmd('⏳ Đang dựng Block TMC xuống AutoCAD ('+cadPts.length+' điểm)...'); try { const r=await fetch('/api/draw_tmc',{method:'POST', headers:{'Content-Type':'application/json'}, body:JSON.stringify(payload)}); const res=await r.json(); logCmd(res.ok?('✅ '+res.msg):('❌ '+res.msg)); cancelTmcDraw(); if(res.ok) await refreshFromCad(); } catch(ex){ logCmd('❌ Lỗi gửi tuyến TMC: '+ex); } };");
            sb.AppendLine("const panelConnect = { active:false, panel:null };");
            sb.AppendLine("window.startPanelConnect = () => { if(!window.IS_LIVE_CAD){ logCmd('Cần kết nối Live AutoCAD (chạy lệnh NTT3D).'); return; } if(!selectedItem || !selectedItem.center){ logCmd('Hãy chọn 1 Tủ điện trên 3D trước.'); return; } if(tmcDraw.active) cancelTmcDraw(); if(measureMode) toggleMeasure(); panelConnect.active=true; panelConnect.panel=selectedItem; document.getElementById('vp-pill').textContent='⚡ NỐI TỦ → MÁNG: Click chọn 1 đoạn Máng/Thang/Khay cáp chính trên 3D (ESC để hủy)...'; renderer.domElement.style.cursor='crosshair'; logCmd('⚡ Đang chờ chọn Máng chính để tự động nối vào '+(selectedItem.sub||selectedItem.block||'Tủ điện')+'...'); };");
            sb.AppendLine("window.cancelPanelConnect = () => { if(!panelConnect.active) return; panelConnect.active=false; panelConnect.panel=null; document.getElementById('vp-pill').textContent='3D SOLID VIEW [PERSP] (Kéo Trái: Orbit | Click: Chọn | Đúp: Phóng cận | Phải/Giữa: Pan | Cuộn: Zoom)'; renderer.domElement.style.cursor='default'; logCmd('Đã hủy chế độ Nối Tủ → Máng.'); };");
            sb.AppendLine("async function executePanelConnect(panel, tray){ const ox=(DATA&&DATA.originX)||0, oy=(DATA&&DATA.originY)||0; const cx=ox+panel.center[0]*1000, cy=oy+panel.center[1]*1000; const elPanel=Math.round(panel.elMm!=null?panel.elMm:(panel.center[2]*1000)); const panelH=Math.round((panel.h||2.0)*1000), panelD=Math.round((panel.dep||0.5)*1000), rot=panel.rot||0; const entry=document.getElementById('selPanelEntry').value, tType=document.getElementById('selPanelTrayType').value; const tW=parseFloat(document.getElementById('selPanelTrayW').value)||200, tH=parseFloat(document.getElementById('selPanelTrayH').value)||100; const uBackX=-Math.sin(rot), uBackY=Math.cos(rot); const offBack=panelD*0.5+tH*0.5+20, pBackX=cx+uBackX*offBack, pBackY=cy+uBackY*offBack; const tgtX=(entry==='bottom')?pBackX:cx, tgtY=(entry==='bottom')?pBackY:cy; let bestPm=null, bestD=1e18; for(let i=0;i<tray.pts.length-1;i++){ const a=tray.pts[i], b=tray.pts[i+1]; const ax=ox+a[0]*1000, ay=oy+a[1]*1000, az=a[2]*1000, bx=ox+b[0]*1000, by=oy+b[1]*1000, bz=b[2]*1000; const dx=bx-ax, dy=by-ay, l2=dx*dx+dy*dy; if(l2<100) continue; const t=Math.max(0.02, Math.min(0.98, ((tgtX-ax)*dx+(tgtY-ay)*dy)/l2)); const px=ax+dx*t, py=ay+dy*t, pz=az+(bz-az)*t; const d=Math.hypot(px-tgtX, py-tgtY); if(d<bestD){ bestD=d; bestPm={x:px, y:py, z:pz}; } } if(!bestPm){ logCmd('❌ Không xác định được đoạn máng chính hợp lệ.'); cancelPanelConnect(); return; } const zMain=Math.round(bestPm.z); const cadPts=[]; if(entry==='top'){ const zTop=elPanel+panelH; cadPts.push({x:Math.round(bestPm.x), y:Math.round(bestPm.y), z:zMain}); cadPts.push({x:Math.round(cx), y:Math.round(cy), z:zMain}); if(Math.abs(zMain-zTop)>=40) cadPts.push({x:Math.round(cx), y:Math.round(cy), z:Math.round(zTop)}); } else { const zBot=(elPanel<150)?50:Math.max(0, elPanel-tH-30); cadPts.push({x:Math.round(bestPm.x), y:Math.round(bestPm.y), z:zMain}); cadPts.push({x:Math.round(pBackX), y:Math.round(pBackY), z:zMain}); cadPts.push({x:Math.round(pBackX), y:Math.round(pBackY), z:Math.round(zBot)}); cadPts.push({x:Math.round(cx), y:Math.round(cy), z:Math.round(zBot)}); } const vRotDeg=Math.round(((rot*180/Math.PI)%360+360)%360); logCmd('⏳ Đang tự động vẽ tuyến nối Tủ ('+(entry==='top'?'Vào ĐỈNH':'Vào ĐÁY sát tường')+') → Máng chính...'); try { const r=await fetch('/api/draw_tmc',{method:'POST', headers:{'Content-Type':'application/json'}, body:JSON.stringify({type:tType, w:tW, h:tH, vRotDeg:vRotDeg, pts:cadPts})}); const res=await r.json(); logCmd(res.ok?('✅ '+res.msg):('❌ '+res.msg)); cancelPanelConnect(); if(res.ok) await refreshFromCad(); } catch(ex){ logCmd('❌ Lỗi nối Tủ → Máng: '+ex); cancelPanelConnect(); } }");
            sb.AppendLine("const ductDraw = { active:false, ortho:true, verticalMode:false, elMm:3000, pts:[], hoverPt:null, snapInfo:'', group:new THREE.Group(), planeGrid:null, downX:0, downY:0, dragged:false };");
            sb.AppendLine("scene.add(ductDraw.group);");
            sb.AppendLine("const ductSysCol = { SA:0x00E5FF, RA:0xFF9100, FA:0x00E676, EA:0xFF5252, SEA:0xE879F9 };");
            sb.AppendLine("window.onDuctKindChanged = () => { const k=document.getElementById('ductKind').value; document.getElementById('ductRectWrap').style.display=(k==='Rect')?'inline-flex':'none'; document.getElementById('ductDiaWrap').style.display=(k==='Rect')?'none':'inline-flex'; };");
            sb.AppendLine("function updateDuctVertBtn(){ const b=document.getElementById('btnDuctVert'); if(!b) return; b.style.background=ductDraw.verticalMode?'#ea580c':'#334155'; b.style.borderColor=ductDraw.verticalMode?'#fb923c':'#475569'; b.textContent=ductDraw.verticalMode?'↕ Đang kéo Z (V)':'↕ Trục đứng (V)'; }");
            sb.AppendLine("function updateDuctWorkPlane(){ if(ductDraw.planeGrid){ scene.remove(ductDraw.planeGrid); ductDraw.planeGrid=null; } if(!ductDraw.active) return; const g=new THREE.GridHelper(60, 60, 0x38bdf8, 0x0284c7); g.position.y=ductDraw.elMm/1000; g.material.opacity=0.22; g.material.transparent=true; scene.add(g); ductDraw.planeGrid=g; }");
            sb.AppendLine("window.toggleDuctDraw = () => { if(ductDraw.active){ cancelDuctDraw(); return; } if(!window.IS_LIVE_CAD){ logCmd('Chế độ vẽ Ống gió 3D cần kết nối Live AutoCAD (chạy lệnh NTT3D).'); return; } if(tmcDraw.active) cancelTmcDraw(); if(panelConnect.active) cancelPanelConnect(); if(hvacConnect.active) cancelHvacConnect(); if(measureMode) toggleMeasure(); ductDraw.active=true; ductDraw.verticalMode=false; ductDraw.pts=[]; ductDraw.hoverPt=null; ductDraw.elMm=parseElMm(document.getElementById('ductEl').value); document.getElementById('duct-draw-bar').style.display='flex'; document.getElementById('vp-pill').textContent='🌀 ĐANG VẼ ỐNG GIÓ 3D (Click: Đặt điểm | Kéo Trái: Xoay 3D | Phải/Giữa: Pan | [V]: Trục Đứng Z | Enter: Xong | ESC: Hủy)'; controls.mouseButtons.LEFT=THREE.MOUSE.ROTATE; renderer.domElement.style.cursor='crosshair'; onDuctKindChanged(); updateDuctVertBtn(); updateDuctWorkPlane(); renderRibbon(); logCmd('🌀 Đã bật Vẽ Ống Gió 3D (EL '+fmtElM(ductDraw.elMm)+'). Rê vào mép ống chính để tự hút cao độ & đồng tâm H...'); };");
            sb.AppendLine("window.cancelDuctDraw = () => { ductDraw.active=false; ductDraw.verticalMode=false; ductDraw.pts=[]; ductDraw.hoverPt=null; ductDraw.group.clear(); if(ductDraw.planeGrid){ scene.remove(ductDraw.planeGrid); ductDraw.planeGrid=null; } document.getElementById('duct-draw-bar').style.display='none'; document.getElementById('tmc-len-badge').style.display='none'; document.getElementById('vp-pill').textContent='3D SOLID VIEW [PERSP] (Kéo Trái: Orbit | Click: Chọn | Đúp: Phóng cận | Phải/Giữa: Pan | Cuộn: Zoom)'; controls.mouseButtons.LEFT=THREE.MOUSE.ROTATE; renderer.domElement.style.cursor='default'; updateDuctVertBtn(); renderRibbon(); logCmd('Đã thoát chế độ Vẽ Ống Gió 3D.'); };");
            sb.AppendLine("window.toggleDuctOrtho = () => { ductDraw.ortho=!ductDraw.ortho; const b=document.getElementById('btnDuctOrtho'); b.style.background=ductDraw.ortho?'#0284c7':'#334155'; b.textContent=ductDraw.ortho?'Ortho 90°':'Tự do'; };");
            sb.AppendLine("window.toggleDuctVertical = () => { if(!ductDraw.active) return; if(ductDraw.pts.length===0){ logCmd('Hãy click chọn 1 điểm gốc trước khi bấm [V] kéo trục đứng ống gió.'); return; } ductDraw.verticalMode=!ductDraw.verticalMode; updateDuctVertBtn(); logCmd(ductDraw.verticalMode?'↕ ĐÃ BẬT KÉO TRỤC ĐỨNG Z ỐNG GIÓ: Rê chuột lên/xuống để chọn cao độ đích, click trái chốt.':'Đã quay lại vẽ ngang mặt phẳng EL '+fmtElM(ductDraw.elMm)); };");
            sb.AppendLine("window.onDuctElChanged = () => { const newEl=parseElMm(document.getElementById('ductEl').value); if(Math.abs(newEl-ductDraw.elMm)<10) return; ductDraw.elMm=newEl; document.getElementById('ductEl').value=fmtElM(newEl); updateDuctWorkPlane(); if(ductDraw.active && ductDraw.pts.length>0){ const last=ductDraw.pts[ductDraw.pts.length-1]; ductDraw.pts.push(new THREE.Vector3(last.x, newEl/1000, last.z)); rebuildDuctPreview(); logCmd('🪜 Đã tạo trục đứng ống gió sang EL '+fmtElM(newEl)); } };");
            sb.AppendLine("window.nudgeDuctDrawEl = d => { const el=parseElMm(document.getElementById('ductEl').value)+d; document.getElementById('ductEl').value=fmtElM(el); onDuctElChanged(); };");
            sb.AppendLine("window.undoDuctPt = () => { ductDraw.verticalMode=false; updateDuctVertBtn(); if(ductDraw.pts.length>0){ ductDraw.pts.pop(); if(ductDraw.pts.length>0){ ductDraw.elMm=Math.round(ductDraw.pts[ductDraw.pts.length-1].y*1000); document.getElementById('ductEl').value=fmtElM(ductDraw.elMm); updateDuctWorkPlane(); } rebuildDuctPreview(); logCmd('↩ Đã hoàn tác 1 điểm vẽ Ống gió 3D.'); } };");
            sb.AppendLine("function raySnapExistingDuct(){ const dMeshes=pickables.filter(m=>m.userData && m.userData.sys===2 && m.userData.pts && m.userData.pts.length>=2); if(!dMeshes.length) return null; const hits=ray.intersectObjects(dMeshes, false); if(!hits.length) return null; const h=hits[0], it=h.object.userData, hp=h.point; const k=document.getElementById('ductKind').value; const brH=(k==='Rect')?(parseFloat(document.getElementById('ductH').value)||250):(parseFloat(document.getElementById('ductD').value)||200); const mainH=Math.round((it.h||it.d||0.25)*1000); const mainBop=Math.round(it.elMm!=null?it.elMm:(hp.y*1000)); const concBop=Math.round(mainBop + Math.max(0, mainH - brH)*0.5); let bestSeg=null, bestD=1e9; for(let i=0;i<it.pts.length-1;i++){ const a=toV(it.pts[i]), b=toV(it.pts[i+1]), ab=new THREE.Vector3().subVectors(b,a), l2=ab.lengthSq(); if(l2<1e-5) continue; const t=Math.max(0, Math.min(1, new THREE.Vector3().subVectors(hp,a).dot(ab)/l2)); const pr=a.clone().addScaledVector(ab, t); const d=pr.distanceTo(hp); if(d<bestD){ bestD=d; bestSeg=pr; } } const ptOut=bestSeg?new THREE.Vector3(bestSeg.x, concBop/1000, bestSeg.z):new THREE.Vector3(hp.x, concBop/1000, hp.z); return {pt:ptOut, kind:'ỐNG CHÍNH (ĐỒNG TÂM H)', elMm:concBop}; }");
            sb.AppendLine("function computeDuctCursorPt(e){ return compute3DCursorPt(ductDraw, e, 'ductEl', updateDuctWorkPlane, raySnapExistingDuct, null, document.getElementById('ductKind').value!=='Flex'); }");
            sb.AppendLine("window.rebuildDuctPreview = () => { ductDraw.group.clear(); if(!ductDraw.active) return; const k=document.getElementById('ductKind').value, sys=document.getElementById('ductSys').value; const col=ductSysCol[sys]||0x00E5FF; const wM=(k==='Rect'?(parseFloat(document.getElementById('ductW').value)||400):(parseFloat(document.getElementById('ductD').value)||200))/1000; const hM=(k==='Rect'?(parseFloat(document.getElementById('ductH').value)||250):(parseFloat(document.getElementById('ductD').value)||200))/1000; const gMat=new THREE.MeshStandardMaterial({color:col, transparent:true, opacity:0.55, roughness:0.35, metalness:0.4}); const rMat=new THREE.MeshStandardMaterial({color:0xFF9100, transparent:true, opacity:0.68, roughness:0.35, metalness:0.4}); const allPts=ductDraw.pts.slice(); if(ductDraw.hoverPt) allPts.push(ductDraw.hoverPt); if(k==='Flex' && allPts.length>=3){ const cPts=allPts.map(p=>new THREE.Vector3(p.x, p.y+hM*0.5, p.z)); const crv=new THREE.CatmullRomCurve3(cPts); const tm=new THREE.Mesh(new THREE.TubeGeometry(crv, Math.max(16, allPts.length*8), wM*0.5, 14, false), gMat); ductDraw.group.add(tm); } else { for(let i=0;i<allPts.length-1;i++){ const a=allPts[i], b=allPts[i+1], dv=new THREE.Vector3().subVectors(b,a), len=dv.length(); if(len<0.02) continue; const isVert=Math.abs(dv.y)>0.04 && Math.hypot(dv.x,dv.z)<0.05; const isSlope=Math.abs(dv.y)>0.04 && Math.hypot(dv.x,dv.z)>=0.05; if(k==='Rect'){ if(isVert){ const m=new THREE.Mesh(new THREE.BoxGeometry(wM, Math.abs(dv.y), hM), rMat); m.position.set(a.x, (a.y+b.y)*0.5, a.z); ductDraw.group.add(m); } else if(isSlope){ const u=dv.clone().normalize(), hL=Math.max(0.001,Math.hypot(u.x,u.z)), vR=new THREE.Vector3(-u.z/hL,0,u.x/hL), vU=new THREE.Vector3().crossVectors(vR,u).normalize(); const m=new THREE.Mesh(new THREE.BoxGeometry(len, hM, wM), rMat); m.position.set((a.x+b.x)*0.5, (a.y+b.y)*0.5+hM*0.5, (a.z+b.z)*0.5); m.quaternion.setFromRotationMatrix(new THREE.Matrix4().makeBasis(u, vU, vR)); ductDraw.group.add(m); } else { const m=new THREE.Mesh(new THREE.BoxGeometry(len, hM, wM), gMat); m.position.set((a.x+b.x)*0.5, a.y+hM*0.5, (a.z+b.z)*0.5); m.rotation.y=Math.atan2(-dv.z, dv.x); ductDraw.group.add(m); } } else { const m=new THREE.Mesh(new THREE.CylinderGeometry(wM*0.5, wM*0.5, len, 16), (isVert||isSlope)?rMat:gMat); m.position.set((a.x+b.x)*0.5, (a.y+b.y)*0.5+hM*0.5, (a.z+b.z)*0.5); m.quaternion.setFromUnitVectors(new THREE.Vector3(0,1,0), dv.clone().normalize()); ductDraw.group.add(m); } } } allPts.forEach((p,idx)=>{ const sp=new THREE.Mesh(new THREE.SphereGeometry(idx===allPts.length-1?0.06:0.045, 12, 12), new THREE.MeshBasicMaterial({color:ductDraw.snapInfo&&idx===allPts.length-1?0xFF9100:col})); sp.position.set(p.x, p.y+hM*0.5, p.z); ductDraw.group.add(sp); }); };");
            sb.AppendLine("window.commitDuctDraw = async () => { if(!ductDraw.active) return; if(ductDraw.pts.length<2){ logCmd('Cần click ít nhất 2 điểm để tạo tuyến Ống gió.'); return; } const ox=(DATA&&DATA.originX)||0, oy=(DATA&&DATA.originY)||0; const cadPts=ductDraw.pts.map(p=>({x:Math.round(ox+p.x*1000), y:Math.round(oy-p.z*1000), z:Math.round(p.y*1000)})); const payload={kind:document.getElementById('ductKind').value, sys:document.getElementById('ductSys').value, elbowStyle:document.getElementById('ductElbowStyle').value, w:parseFloat(document.getElementById('ductW').value)||400, h:parseFloat(document.getElementById('ductH').value)||250, d:parseFloat(document.getElementById('ductD').value)||200, pts:cadPts}; logCmd('⏳ Đang dựng Block Ống gió SMACNA xuống AutoCAD ('+cadPts.length+' điểm)...'); try { const r=await fetch('/api/draw_duct',{method:'POST', headers:{'Content-Type':'application/json'}, body:JSON.stringify(payload)}); const res=await r.json(); logCmd(res.ok?('✅ '+res.msg):('❌ '+res.msg)); cancelDuctDraw(); if(res.ok) await refreshFromCad(); } catch(ex){ logCmd('❌ Lỗi gửi tuyến Ống gió: '+ex); } };");
            sb.AppendLine("const hvacConnect = { active:false, equip:null };");
            sb.AppendLine("window.startHvacConnect = () => { if(!window.IS_LIVE_CAD){ logCmd('Cần kết nối Live AutoCAD (NTT3D).'); return; } if(!selectedItem || !selectedItem.center){ logCmd('Hãy chọn 1 FCU hoặc Miệng gió trước.'); return; } if(tmcDraw.active) cancelTmcDraw(); if(ductDraw.active) cancelDuctDraw(); if(panelConnect.active) cancelPanelConnect(); hvacConnect.active=true; hvacConnect.equip=selectedItem; document.getElementById('vp-pill').textContent='🌀 NỐI THIẾT BỊ HVAC → ỐNG CHÍNH: Click chọn 1 đoạn Ống gió chính trên 3D (ESC để hủy)...'; renderer.domElement.style.cursor='crosshair'; logCmd('🌀 Đang chờ click Ống gió chính để tự động nối vào '+(selectedItem.sub||selectedItem.block||'Thiết bị HVAC')+'...'); };");
            sb.AppendLine("window.cancelHvacConnect = () => { if(!hvacConnect.active) return; hvacConnect.active=false; hvacConnect.equip=null; document.getElementById('vp-pill').textContent='3D SOLID VIEW [PERSP] (Kéo Trái: Orbit | Click: Chọn | Đúp: Phóng cận | Phải/Giữa: Pan | Cuộn: Zoom)'; renderer.domElement.style.cursor='default'; logCmd('Đã hủy chế độ Nối Thiết bị HVAC → Ống chính.'); };");
            sb.AppendLine("async function executeHvacConnect(equip, duct){ const ox=(DATA&&DATA.originX)||0, oy=(DATA&&DATA.originY)||0; const cx=ox+equip.center[0]*1000, cy=oy+equip.center[1]*1000; const elEq=Math.round(equip.elMm!=null?equip.elMm:(equip.center[2]*1000)); const kind=document.getElementById('selHvacConnKind').value, dia=parseFloat(document.getElementById('selHvacConnDia').value)||200; const sys=duct.hsys||'SA'; let bestPm=null, bestD=1e18; for(let i=0;i<duct.pts.length-1;i++){ const a=duct.pts[i], b=duct.pts[i+1]; const ax=ox+a[0]*1000, ay=oy+a[1]*1000, az=a[2]*1000, bx=ox+b[0]*1000, by=oy+b[1]*1000, bz=b[2]*1000; const dx=bx-ax, dy=by-ay, l2=dx*dx+dy*dy; if(l2<100) continue; const t=Math.max(0.05, Math.min(0.95, ((cx-ax)*dx+(cy-ay)*dy)/l2)); const px=ax+dx*t, py=ay+dy*t, pz=az+(bz-az)*t; const d=Math.hypot(px-cx, py-cy); if(d<bestD){ bestD=d; bestPm={x:px, y:py, z:pz}; } } if(!bestPm){ logCmd('❌ Không xác định được đoạn ống gió chính hợp lệ.'); cancelHvacConnect(); return; } const mainH=Math.round((duct.h||duct.d||0.25)*1000); const zMain=Math.round(bestPm.z + Math.max(0, mainH - dia)*0.5); const cadPts=[]; if(kind==='Flex'){ const midX=Math.round((bestPm.x+cx)*0.5), midY=Math.round((bestPm.y+cy)*0.5), midZ=Math.round((zMain+elEq)*0.5+80); cadPts.push({x:Math.round(bestPm.x), y:Math.round(bestPm.y), z:zMain}); cadPts.push({x:midX, y:midY, z:midZ}); cadPts.push({x:Math.round(cx), y:Math.round(cy), z:elEq}); } else { cadPts.push({x:Math.round(bestPm.x), y:Math.round(bestPm.y), z:zMain}); cadPts.push({x:Math.round(cx), y:Math.round(cy), z:zMain}); if(Math.abs(zMain-elEq)>=40) cadPts.push({x:Math.round(cx), y:Math.round(cy), z:elEq}); } logCmd('⏳ Đang tự động nối Thiết bị HVAC → Ống gió chính ('+kind+' Ø'+dia+')...'); try { const r=await fetch('/api/draw_duct',{method:'POST', headers:{'Content-Type':'application/json'}, body:JSON.stringify({kind:kind, sys:sys, w:dia, h:dia, d:dia, pts:cadPts})}); const res=await r.json(); logCmd(res.ok?('✅ '+res.msg):('❌ '+res.msg)); cancelHvacConnect(); if(res.ok) await refreshFromCad(); } catch(ex){ logCmd('❌ Lỗi nối HVAC → Ống chính: '+ex); cancelHvacConnect(); } }");
            sb.AppendLine("const conduitDraw = { active:false, ortho:true, verticalMode:false, elMm:3200, pts:[], hoverPt:null, snapInfo:'', group:new THREE.Group(), planeGrid:null, downX:0, downY:0, dragged:false };");
            sb.AppendLine("scene.add(conduitDraw.group);");
            sb.AppendLine("const conduitColMap = { PvcRigid:0xfacc15, PvcFlex:0x22d3ee, SteelEmt:0x94a3b8, SteelFmc:0x38bdf8 };");
            sb.AppendLine("function isConduitFlexType(){ const t=document.getElementById('conduitType').value; return t==='PvcFlex'||t==='SteelFmc'; }");
            sb.AppendLine("function updateConduitVertBtn(){ const b=document.getElementById('btnConduitVert'); if(!b) return; b.style.background=conduitDraw.verticalMode?'#ea580c':'#334155'; b.style.borderColor=conduitDraw.verticalMode?'#fb923c':'#475569'; b.textContent=conduitDraw.verticalMode?'↕ Đang kéo Z (V)':'↕ Trục đứng (V)'; }");
            sb.AppendLine("function updateConduitWorkPlane(){ if(conduitDraw.planeGrid){ scene.remove(conduitDraw.planeGrid); conduitDraw.planeGrid=null; } if(!conduitDraw.active) return; const g=new THREE.GridHelper(60, 60, 0xfacc15, 0xca8a04); g.position.y=conduitDraw.elMm/1000; g.material.opacity=0.22; g.material.transparent=true; scene.add(g); conduitDraw.planeGrid=g; }");
            sb.AppendLine("window.toggleConduitDraw = () => { if(conduitDraw.active){ cancelConduitDraw(); return; } if(!window.IS_LIVE_CAD){ logCmd('Chế độ vẽ Ống điện 3D cần kết nối Live AutoCAD (chạy lệnh NTT3D).'); return; } if(tmcDraw.active) cancelTmcDraw(); if(ductDraw.active) cancelDuctDraw(); if(panelConnect.active) cancelPanelConnect(); if(hvacConnect.active) cancelHvacConnect(); if(conduitConnect.active) cancelConduitConnect(); if(measureMode) toggleMeasure(); conduitDraw.active=true; conduitDraw.verticalMode=false; conduitDraw.pts=[]; conduitDraw.hoverPt=null; conduitDraw.elMm=parseElMm(document.getElementById('conduitEl').value); document.getElementById('conduit-draw-bar').style.display='flex'; document.getElementById('vp-pill').textContent='🔌 ĐANG VẼ ỐNG ĐIỆN 3D (Click: Đặt điểm | Kéo Trái: Xoay 3D | Phải/Giữa: Pan | [V]: Trục Đứng Z | Enter: Xong | ESC: Hủy)'; controls.mouseButtons.LEFT=THREE.MOUSE.ROTATE; renderer.domElement.style.cursor='crosshair'; updateConduitVertBtn(); updateConduitWorkPlane(); renderRibbon(); logCmd('🔌 Đã bật Vẽ Ống Điện 3D (EL '+fmtElM(conduitDraw.elMm)+'). Rê vào mép Máng cáp hoặc Ống điện để tự hút cao độ EL...'); };");
            sb.AppendLine("window.cancelConduitDraw = () => { conduitDraw.active=false; conduitDraw.verticalMode=false; conduitDraw.pts=[]; conduitDraw.hoverPt=null; conduitDraw.group.clear(); if(conduitDraw.planeGrid){ scene.remove(conduitDraw.planeGrid); conduitDraw.planeGrid=null; } document.getElementById('conduit-draw-bar').style.display='none'; document.getElementById('tmc-len-badge').style.display='none'; document.getElementById('vp-pill').textContent='3D SOLID VIEW [PERSP] (Kéo Trái: Orbit | Click: Chọn | Đúp: Phóng cận | Phải/Giữa: Pan | Cuộn: Zoom)'; controls.mouseButtons.LEFT=THREE.MOUSE.ROTATE; renderer.domElement.style.cursor='default'; updateConduitVertBtn(); renderRibbon(); logCmd('Đã thoát chế độ Vẽ Ống Điện 3D.'); };");
            sb.AppendLine("window.toggleConduitOrtho = () => { conduitDraw.ortho=!conduitDraw.ortho; const b=document.getElementById('btnConduitOrtho'); b.style.background=conduitDraw.ortho?'#0284c7':'#334155'; b.textContent=conduitDraw.ortho?'Ortho 90°':'Tự do'; };");
            sb.AppendLine("window.toggleConduitVertical = () => { if(!conduitDraw.active) return; if(conduitDraw.pts.length===0){ logCmd('Hãy click chọn 1 điểm gốc trước khi bấm [V] kéo trục đứng ống điện.'); return; } conduitDraw.verticalMode=!conduitDraw.verticalMode; updateConduitVertBtn(); logCmd(conduitDraw.verticalMode?'↕ ĐÃ BẬT KÉO TRỤC ĐỨNG Z ỐNG ĐIỆN: Rê chuột lên/xuống để chọn cao độ đích, click trái chốt.':'Đã quay lại vẽ ngang mặt phẳng EL '+fmtElM(conduitDraw.elMm)); };");
            sb.AppendLine("window.onConduitElChanged = () => { const newEl=parseElMm(document.getElementById('conduitEl').value); if(Math.abs(newEl-conduitDraw.elMm)<10) return; conduitDraw.elMm=newEl; document.getElementById('conduitEl').value=fmtElM(newEl); updateConduitWorkPlane(); if(conduitDraw.active && conduitDraw.pts.length>0){ const last=conduitDraw.pts[conduitDraw.pts.length-1]; conduitDraw.pts.push(new THREE.Vector3(last.x, newEl/1000, last.z)); rebuildConduitPreview(); logCmd('🪜 Đã tạo trục đứng ống điện sang EL '+fmtElM(newEl)); } };");
            sb.AppendLine("window.nudgeConduitDrawEl = d => { const el=parseElMm(document.getElementById('conduitEl').value)+d; document.getElementById('conduitEl').value=fmtElM(el); onConduitElChanged(); };");
            sb.AppendLine("window.undoConduitPt = () => { conduitDraw.verticalMode=false; updateConduitVertBtn(); if(conduitDraw.pts.length>0){ conduitDraw.pts.pop(); if(conduitDraw.pts.length>0){ conduitDraw.elMm=Math.round(conduitDraw.pts[conduitDraw.pts.length-1].y*1000); document.getElementById('conduitEl').value=fmtElM(conduitDraw.elMm); updateConduitWorkPlane(); } rebuildConduitPreview(); logCmd('↩ Đã hoàn tác 1 điểm vẽ Ống điện 3D.'); } };");
            sb.AppendLine("function raySnapConduitTarget(){ const meshes=pickables.filter(m=>m.userData && (m.userData.sys===0 || m.userData.sys===1 || m.userData.sys===9)); if(!meshes.length) return null; const hits=ray.intersectObjects(meshes, false); if(!hits.length) return null; const h=hits[0], it=h.object.userData, hp=h.point; const kind=(it.sys===0)?'MÉP MÁNG TMC':((it.sys===9)?'CỔNG HỘP BOX':'THÂN ỐNG ĐIỆN'); const elMm=Math.round(it.elMm!=null?it.elMm:(hp.y*1000)); return {pt:new THREE.Vector3(hp.x, elMm/1000, hp.z), kind, elMm}; }");
            sb.AppendLine("function computeConduitCursorPt(e){ return compute3DCursorPt(conduitDraw, e, 'conduitEl', updateConduitWorkPlane, raySnapConduitTarget, null, !isConduitFlexType()); }");
            sb.AppendLine("window.rebuildConduitPreview = () => { conduitDraw.group.clear(); if(!conduitDraw.active) return; const tp=document.getElementById('conduitType').value, col=conduitColMap[tp]||0xfacc15; const rM=Math.max(0.015, ((parseFloat(document.getElementById('conduitD').value)||20)/1000)*0.5); const gMat=new THREE.MeshStandardMaterial({color:col, transparent:true, opacity:0.75, roughness:0.35, metalness:0.4}); const rMat=new THREE.MeshStandardMaterial({color:0xFF9100, transparent:true, opacity:0.8, roughness:0.35, metalness:0.4}); const allPts=conduitDraw.pts.slice(); if(conduitDraw.hoverPt) allPts.push(conduitDraw.hoverPt); if(isConduitFlexType() && allPts.length>=3){ const crv=new THREE.CatmullRomCurve3(allPts); const tm=new THREE.Mesh(new THREE.TubeGeometry(crv, Math.max(16, allPts.length*8), rM, 12, false), gMat); conduitDraw.group.add(tm); } else { for(let i=0;i<allPts.length-1;i++){ const a=allPts[i], b=allPts[i+1], dv=new THREE.Vector3().subVectors(b,a), len=dv.length(); if(len<0.01) continue; const isVert=Math.abs(dv.y)>0.04; const m=new THREE.Mesh(new THREE.CylinderGeometry(rM, rM, len, 14), isVert?rMat:gMat); m.position.set((a.x+b.x)*0.5, (a.y+b.y)*0.5, (a.z+b.z)*0.5); m.quaternion.setFromUnitVectors(new THREE.Vector3(0,1,0), dv.clone().normalize()); conduitDraw.group.add(m); } } allPts.forEach((p,idx)=>{ const sp=new THREE.Mesh(new THREE.SphereGeometry(idx===allPts.length-1?0.045:0.032, 10, 10), new THREE.MeshBasicMaterial({color:conduitDraw.snapInfo&&idx===allPts.length-1?0xFF9100:col})); sp.position.copy(p); conduitDraw.group.add(sp); }); };");
            sb.AppendLine("window.commitConduitDraw = async () => { if(!conduitDraw.active) return; if(conduitDraw.pts.length<2){ logCmd('Cần click ít nhất 2 điểm để tạo tuyến Ống điện.'); return; } const ox=(DATA&&DATA.originX)||0, oy=(DATA&&DATA.originY)||0; const cadPts=conduitDraw.pts.map(p=>({x:Math.round(ox+p.x*1000), y:Math.round(oy-p.z*1000), z:Math.round(p.y*1000)})); const payload={type:document.getElementById('conduitType').value, d:parseInt(document.getElementById('conduitD').value)||20, pts:cadPts}; logCmd('⏳ Đang dựng Block Ống điện xuống AutoCAD ('+cadPts.length+' điểm)...'); try { const r=await fetch('/api/draw_conduit',{method:'POST', headers:{'Content-Type':'application/json'}, body:JSON.stringify(payload)}); const res=await r.json(); logCmd(res.ok?('✅ '+res.msg):('❌ '+res.msg)); cancelConduitDraw(); if(res.ok) await refreshFromCad(); } catch(ex){ logCmd('❌ Lỗi gửi tuyến Ống điện: '+ex); } };");
            sb.AppendLine("const conduitConnect = { active:false, equip:null };");
            sb.AppendLine("window.startConduitConnect = () => { if(!window.IS_LIVE_CAD){ logCmd('Cần kết nối Live AutoCAD (NTT3D).'); return; } if(!selectedItem || !selectedItem.center){ logCmd('Hãy chọn 1 Đèn / Công tắc / Ổ cắm / Box / Tủ điện trước.'); return; } if(tmcDraw.active) cancelTmcDraw(); if(ductDraw.active) cancelDuctDraw(); if(conduitDraw.active) cancelConduitDraw(); if(panelConnect.active) cancelPanelConnect(); if(hvacConnect.active) cancelHvacConnect(); conduitConnect.active=true; conduitConnect.equip=selectedItem; document.getElementById('vp-pill').textContent='🔌 NỐI ỐNG ĐIỆN → MÁNG/ỐNG: Click chọn 1 đoạn Máng cáp hoặc Ống điện chính trên 3D (ESC để hủy)...'; renderer.domElement.style.cursor='crosshair'; logCmd('🔌 Đang chờ click Máng cáp hoặc Ống điện chính để tự động nối vào '+(selectedItem.sub||selectedItem.block||'Thiết bị điện')+'...'); };");
            sb.AppendLine("window.cancelConduitConnect = () => { if(!conduitConnect.active) return; conduitConnect.active=false; conduitConnect.equip=null; document.getElementById('vp-pill').textContent='3D SOLID VIEW [PERSP] (Kéo Trái: Orbit | Click: Chọn | Đúp: Phóng cận | Phải/Giữa: Pan | Cuộn: Zoom)'; renderer.domElement.style.cursor='default'; logCmd('Đã hủy chế độ Nối Ống điện → Máng/Ống.'); };");
            sb.AppendLine("async function executeConduitConnect(equip, target){ const ox=(DATA&&DATA.originX)||0, oy=(DATA&&DATA.originY)||0; const cx=ox+equip.center[0]*1000, cy=oy+equip.center[1]*1000; const elEq=Math.round(equip.elMm!=null?equip.elMm:(equip.center[2]*1000)); const cType=document.getElementById('selConduitConnType').value, cD=parseInt(document.getElementById('selConduitConnD').value)||20; let bestPm=null, bestD=1e18; for(let i=0;i<target.pts.length-1;i++){ const a=target.pts[i], b=target.pts[i+1]; const ax=ox+a[0]*1000, ay=oy+a[1]*1000, az=a[2]*1000, bx=ox+b[0]*1000, by=oy+b[1]*1000, bz=b[2]*1000; const dx=bx-ax, dy=by-ay, l2=dx*dx+dy*dy; if(l2<100) continue; const t=Math.max(0.03, Math.min(0.97, ((cx-ax)*dx+(cy-ay)*dy)/l2)); const px=ax+dx*t, py=ay+dy*t, pz=az+(bz-az)*t; const d=Math.hypot(px-cx, py-cy); if(d<bestD){ bestD=d; bestPm={x:px, y:py, z:pz}; } } if(!bestPm){ logCmd('❌ Không xác định được đoạn Máng/Ống điện chính hợp lệ.'); cancelConduitConnect(); return; } const zMain=Math.round(bestPm.z); const cadPts=[]; if(cType==='PvcFlex'||cType==='SteelFmc'){ cadPts.push({x:Math.round(bestPm.x), y:Math.round(bestPm.y), z:zMain}); cadPts.push({x:Math.round((bestPm.x+cx)*0.5), y:Math.round((bestPm.y+cy)*0.5), z:zMain}); cadPts.push({x:Math.round(cx), y:Math.round(cy), z:elEq}); } else { cadPts.push({x:Math.round(bestPm.x), y:Math.round(bestPm.y), z:zMain}); cadPts.push({x:Math.round(cx), y:Math.round(cy), z:zMain}); if(Math.abs(zMain-elEq)>=40) cadPts.push({x:Math.round(cx), y:Math.round(cy), z:elEq}); } logCmd('⏳ Đang tự động nối Ống điện ('+cType+' D'+cD+') → Máng/Ống chính...'); try { const r=await fetch('/api/draw_conduit',{method:'POST', headers:{'Content-Type':'application/json'}, body:JSON.stringify({type:cType, d:cD, pts:cadPts})}); const res=await r.json(); logCmd(res.ok?('✅ '+res.msg):('❌ '+res.msg)); cancelConduitConnect(); if(res.ok) await refreshFromCad(); } catch(ex){ logCmd('❌ Lỗi nối Ống điện: '+ex); cancelConduitConnect(); } }");
            // === LỆNH M (MOVE 3D 3-TRỤC X/Y/Z + GÕ KHOẢNG CÁCH MM ĐỒNG BỘ 2 CHIỀU AUTOCAD) ===
            sb.AppendLine("const move3d = { active:false, axis:'X', dragging:false, item:null, mesh:null, origCenter:null, origPos:null, dragStartVal:0, delta:new THREE.Vector3(), numBuf:'', gizmo:new THREE.Group(), handles:[] };");
            sb.AppendLine("scene.add(move3d.gizmo);");
            sb.AppendLine("function buildMoveGizmo(center){ move3d.gizmo.clear(); move3d.handles=[]; const axes=[['X',new THREE.Vector3(1,0,0),0xff5252],['Y',new THREE.Vector3(0,0,-1),0x00e676],['Z',new THREE.Vector3(0,1,0),0x38bdf8]]; const len=Math.max(0.45, Math.min(1.6, camera.position.distanceTo(center)*0.16)); axes.forEach(([ax,dir,col])=>{ const mat=new THREE.MeshBasicMaterial({color:col, depthTest:false}); const shaft=new THREE.Mesh(new THREE.CylinderGeometry(0.016,0.016,len,10), mat); shaft.position.copy(dir).multiplyScalar(len*0.5); shaft.quaternion.setFromUnitVectors(new THREE.Vector3(0,1,0), dir); shaft.userData={moveAxis:ax}; shaft.renderOrder=999; const cone=new THREE.Mesh(new THREE.ConeGeometry(0.048,0.14,12), mat); cone.position.copy(dir).multiplyScalar(len+0.07); cone.quaternion.setFromUnitVectors(new THREE.Vector3(0,1,0), dir); cone.userData={moveAxis:ax}; cone.renderOrder=999; move3d.gizmo.add(shaft, cone); move3d.handles.push(shaft, cone); }); move3d.gizmo.position.copy(center); }");
            sb.AppendLine("function updateMoveHud(){ const pill=document.getElementById('vp-pill'); const dx=Math.round(move3d.delta.x*1000), dy=Math.round(-move3d.delta.z*1000), dz=Math.round(move3d.delta.y*1000); const numTxt=move3d.numBuf?(' | Nhập: '+move3d.numBuf+' mm'):''; pill.textContent=`✥ MOVE [M] | Trục: ${move3d.axis} | ΔX=${dx} ΔY=${dy} ΔZ=${dz} mm${numTxt} (Kéo mũi tên / Bấm X,Y,Z / Gõ mm + Enter / ESC hủy)`; }");
            sb.AppendLine("window.toggleMoveMode = () => { if(move3d.active){ cancelMoveMode(); return; } if(!window.IS_LIVE_CAD){ logCmd('Lệnh M (Move 3D) cần kết nối Live AutoCAD (chạy NTT3D).'); return; } if(!selectedItem || !selectedMesh || !selectedItem.handle){ logCmd('⚠️ Hãy click chọn 1 đối tượng 3D trước rồi bấm phím M.'); return; } if(tmcDraw.active) cancelTmcDraw(); if(ductDraw.active) cancelDuctDraw(); if(conduitDraw.active) cancelConduitDraw(); const bx=new THREE.Box3().setFromObject(selectedMesh); const ctr=bx.getCenter(new THREE.Vector3()); move3d.active=true; move3d.axis='X'; move3d.dragging=false; move3d.item=selectedItem; move3d.mesh=selectedMesh; move3d.origCenter=ctr.clone(); move3d.origPos=selectedMesh.position.clone(); move3d.delta.set(0,0,0); move3d.numBuf=''; buildMoveGizmo(ctr); updateMoveHud(); logCmd('✥ MOVE [M]: Kéo mũi tên X (Đỏ) / Y (Xanh lá) / Z (Xanh dương), hoặc bấm X/Y/Z rồi gõ khoảng cách mm + Enter!'); };");
            sb.AppendLine("window.cancelMoveMode = () => { if(!move3d.active) return; if(move3d.mesh && move3d.origPos) move3d.mesh.position.copy(move3d.origPos); move3d.active=false; move3d.dragging=false; move3d.gizmo.clear(); move3d.handles=[]; move3d.numBuf=''; controls.enabled=true; document.getElementById('vp-pill').textContent='3D SOLID VIEW [PERSP] (Kéo Trái: Orbit | Click: Chọn | Đúp: Phóng cận | Phải/Giữa: Pan | Cuộn: Zoom)'; logCmd('Đã hủy lệnh Move [M].'); };");
            sb.AppendLine("async function commitMove3D(){ if(!move3d.active || !move3d.item) return; const dx=Math.round(move3d.delta.x*1000), dy=Math.round(-move3d.delta.z*1000), dz=Math.round(move3d.delta.y*1000); const h=move3d.item.handle, baseEl=Math.round(move3d.item.elMm!=null?move3d.item.elMm:((move3d.item.center?move3d.item.center[2]*1000:3200))); move3d.active=false; move3d.dragging=false; move3d.gizmo.clear(); move3d.handles=[]; move3d.numBuf=''; controls.enabled=true; document.getElementById('vp-pill').textContent='3D SOLID VIEW [PERSP] (Kéo Trái: Orbit | Click: Chọn | Đúp: Phóng cận | Phải/Giữa: Pan | Cuộn: Zoom)'; if(Math.abs(dx)<1 && Math.abs(dy)<1 && Math.abs(dz)<1){ logCmd('Không có thay đổi vị trí.'); return; } logCmd(`⏳ Đang Move Handle ${h} (ΔX=${dx}, ΔY=${dy}, ΔZ=${dz} mm) trên AutoCAD...`); try { const r=await fetch(`/api/move?handle=${encodeURIComponent(h)}&dx=${dx}&dy=${dy}&dz=${dz}&baseEl=${baseEl}`, {method:'POST'}); const res=await r.json(); logCmd(res.ok?('✅ '+res.msg):('❌ '+res.msg)); if(res.ok) await refreshFromCad(); } catch(ex){ logCmd('❌ Lỗi Move 3D: '+ex); } }");
            sb.AppendLine("function axisVec3(ax){ return ax==='X'?new THREE.Vector3(1,0,0):(ax==='Y'?new THREE.Vector3(0,0,-1):new THREE.Vector3(0,1,0)); }");
            sb.AppendLine("function projectRayToAxis(e, origin, axDir){ const r=renderer.domElement.getBoundingClientRect(); mouse.x=((e.clientX-r.left)/r.width)*2-1; mouse.y=-((e.clientY-r.top)/r.height)*2+1; ray.setFromCamera(mouse, camera); const camDir=new THREE.Vector3(); camera.getWorldDirection(camDir); const plN=new THREE.Vector3().crossVectors(axDir, new THREE.Vector3().crossVectors(camDir, axDir)); if(plN.lengthSq()<1e-5) plN.copy(camDir); plN.normalize(); const pl=new THREE.Plane().setFromNormalAndCoplanarPoint(plN, origin), hit=new THREE.Vector3(); if(!ray.ray.intersectPlane(pl, hit)) return null; return hit.sub(origin).dot(axDir); }");
            sb.AppendLine("let drawNumBuf = '';");
            sb.AppendLine("function applyTypedDrawLength(state, rebuildFn, elInputId, updatePlaneFn){ const mm=parseFloat(drawNumBuf); drawNumBuf=''; if(!isFinite(mm)||Math.abs(mm)<10||!state.pts.length||!state.hoverPt) return false; const prev=state.pts[state.pts.length-1], dv=new THREE.Vector3().subVectors(state.hoverPt, prev); if(dv.length()<0.005) return false; dv.normalize(); const np=prev.clone().addScaledVector(dv, mm/1000); state.pts.push(np); state.elMm=Math.round(np.y*1000); document.getElementById(elInputId).value=fmtElM(state.elMm); updatePlaneFn(); rebuildFn(); logCmd(`📏 Đã chốt đoạn dài ${Math.round(mm)} mm (EL ${fmtElM(state.elMm)}) — Kéo tiếp hoặc Chuột phải / Enter xong!`); return true; }");
            sb.AppendLine("window.addEventListener('keydown', e => { if(document.activeElement && (document.activeElement.tagName==='INPUT'||document.activeElement.tagName==='SELECT')) return; if((e.ctrlKey||e.metaKey) && !e.altKey){ const k=e.key.toLowerCase(); if(k==='z'){ e.preventDefault(); if(e.shiftKey){ if(window.IS_LIVE_CAD && !tmcDraw.active && !ductDraw.active && !conduitDraw.active) redoInCad(); } else { if(tmcDraw.active) undoTmcPt(); else if(ductDraw.active) undoDuctPt(); else if(conduitDraw.active) undoConduitPt(); else if(window.IS_LIVE_CAD) undoInCad(); } return; } if(k==='y'){ e.preventDefault(); if(window.IS_LIVE_CAD && !tmcDraw.active && !ductDraw.active && !conduitDraw.active) redoInCad(); return; } } if(move3d.active){ if(e.key==='Escape'){ e.preventDefault(); cancelMoveMode(); return; } if(e.key==='x'||e.key==='X'||e.key==='y'||e.key==='Y'||e.key==='z'||e.key==='Z'){ e.preventDefault(); move3d.axis=e.key.toUpperCase(); move3d.numBuf=''; updateMoveHud(); return; } if(/^[0-9.\\-]$/.test(e.key)){ e.preventDefault(); move3d.numBuf+=e.key; updateMoveHud(); return; } if(e.key==='Backspace'){ e.preventDefault(); move3d.numBuf=move3d.numBuf.slice(0,-1); updateMoveHud(); return; } if(e.key==='Enter'){ e.preventDefault(); if(move3d.numBuf){ const vMm=parseFloat(move3d.numBuf); if(isFinite(vMm)){ const dV=axisVec3(move3d.axis).multiplyScalar(vMm/1000); move3d.delta.copy(dV); if(move3d.mesh) move3d.mesh.position.copy(move3d.origPos).add(dV); } } commitMove3D(); return; } return; } if(wallConnect.active){ if(e.key==='Escape'){ e.preventDefault(); cancelWallConnect(); } return; } if(panelConnect.active){ if(e.key==='Escape'){ e.preventDefault(); cancelPanelConnect(); } return; } if(hvacConnect.active){ if(e.key==='Escape'){ e.preventDefault(); cancelHvacConnect(); } return; } if(conduitConnect.active){ if(e.key==='Escape'){ e.preventDefault(); cancelConduitConnect(); } return; } if(conduitDraw.active){ if(/^[0-9.]$/.test(e.key)){ e.preventDefault(); drawNumBuf+=e.key; logCmd('📏 Chiều dài nhập: '+drawNumBuf+' mm (Enter chốt)'); return; } if(e.key==='Enter'){ e.preventDefault(); if(drawNumBuf){ applyTypedDrawLength(conduitDraw, rebuildConduitPreview, 'conduitEl', updateConduitWorkPlane); return; } commitConduitDraw(); } else if(e.key==='Escape'){ e.preventDefault(); drawNumBuf=''; cancelConduitDraw(); } else if(e.key==='Backspace'){ e.preventDefault(); if(drawNumBuf){ drawNumBuf=drawNumBuf.slice(0,-1); return; } undoConduitPt(); } else if(e.key==='z'||e.key==='Z'){ e.preventDefault(); undoConduitPt(); } else if(e.key==='v'||e.key==='V'){ e.preventDefault(); toggleConduitVertical(); } return; } if(ductDraw.active){ if(/^[0-9.]$/.test(e.key)){ e.preventDefault(); drawNumBuf+=e.key; logCmd('📏 Chiều dài nhập: '+drawNumBuf+' mm (Enter chốt)'); return; } if(e.key==='Enter'){ e.preventDefault(); if(drawNumBuf){ applyTypedDrawLength(ductDraw, rebuildDuctPreview, 'ductEl', updateDuctWorkPlane); return; } commitDuctDraw(); } else if(e.key==='Escape'){ e.preventDefault(); drawNumBuf=''; cancelDuctDraw(); } else if(e.key==='Backspace'){ e.preventDefault(); if(drawNumBuf){ drawNumBuf=drawNumBuf.slice(0,-1); return; } undoDuctPt(); } else if(e.key==='z'||e.key==='Z'){ e.preventDefault(); undoDuctPt(); } else if(e.key==='v'||e.key==='V'){ e.preventDefault(); toggleDuctVertical(); } return; } if(tmcDraw.active){ if(/^[0-9.]$/.test(e.key)){ e.preventDefault(); drawNumBuf+=e.key; logCmd('📏 Chiều dài nhập: '+drawNumBuf+' mm (Enter chốt)'); return; } if(e.key==='Enter'){ e.preventDefault(); if(drawNumBuf){ applyTypedDrawLength(tmcDraw, rebuildTmcPreview, 'tmcEl', updateTmcWorkPlane); return; } commitTmcDraw(); } else if(e.key==='Escape'){ e.preventDefault(); drawNumBuf=''; cancelTmcDraw(); } else if(e.key==='Backspace'){ e.preventDefault(); if(drawNumBuf){ drawNumBuf=drawNumBuf.slice(0,-1); return; } undoTmcPt(); } else if(e.key==='z'||e.key==='Z'){ e.preventDefault(); undoTmcPt(); } else if(e.key==='v'||e.key==='V'){ e.preventDefault(); toggleTmcVertical(); } else if(e.key==='r'||e.key==='R'){ e.preventDefault(); rotateTmcVert90(); } return; } if((e.key==='m'||e.key==='M') && selectedItem && window.IS_LIVE_CAD){ e.preventDefault(); toggleMoveMode(); return; } if((e.key==='n'||e.key==='N') && selectedItem && window.IS_LIVE_CAD){ e.preventDefault(); startWallConnect(); return; } if(e.key==='Delete' && selectedItem && window.IS_LIVE_CAD){ e.preventDefault(); deleteSelectedInCad(); } });");

            sb.AppendLine("function rayPick(e){ const r=renderer.domElement.getBoundingClientRect(); mouse.x=((e.clientX-r.left)/r.width)*2-1; mouse.y=-((e.clientY-r.top)/r.height)*2+1; ray.setFromCamera(mouse, camera); return ray.intersectObjects(pickables, false); }");
            sb.AppendLine("let rDownX=0, rDownY=0;");
            sb.AppendLine("renderer.domElement.addEventListener('pointerdown', e => { if(e.button===2){ rDownX=e.clientX; rDownY=e.clientY; } if(move3d.active && e.button===0){ const r=renderer.domElement.getBoundingClientRect(); mouse.x=((e.clientX-r.left)/r.width)*2-1; mouse.y=-((e.clientY-r.top)/r.height)*2+1; ray.setFromCamera(mouse, camera); const gh=ray.intersectObjects(move3d.handles, false); if(gh.length){ move3d.axis=gh[0].object.userData.moveAxis; const sv=projectRayToAxis(e, move3d.origCenter, axisVec3(move3d.axis)); if(sv!==null){ move3d.dragging=true; move3d.dragStartVal=sv; controls.enabled=false; updateMoveHud(); return; } } } if(tmcDraw.active && e.button===0){ tmcDraw.downX=e.clientX; tmcDraw.downY=e.clientY; tmcDraw.dragged=false; } if(ductDraw.active && e.button===0){ ductDraw.downX=e.clientX; ductDraw.downY=e.clientY; ductDraw.dragged=false; } if(conduitDraw.active && e.button===0){ conduitDraw.downX=e.clientX; conduitDraw.downY=e.clientY; conduitDraw.dragged=false; } });");
            sb.AppendLine("renderer.domElement.addEventListener('pointerup', e => { if(move3d.active && move3d.dragging && e.button===0){ move3d.dragging=false; controls.enabled=true; commitMove3D(); return; } if(e.button===2 && Math.hypot(e.clientX-rDownX, e.clientY-rDownY)<5){ if(tmcDraw.active && tmcDraw.pts.length>=2){ commitTmcDraw(); } else if(ductDraw.active && ductDraw.pts.length>=2){ commitDuctDraw(); } else if(conduitDraw.active && conduitDraw.pts.length>=2){ commitConduitDraw(); } } });");
            sb.AppendLine("renderer.domElement.addEventListener('pointermove', e => { if(move3d.active && move3d.dragging){ const cv=projectRayToAxis(e, move3d.origCenter, axisVec3(move3d.axis)); if(cv!==null){ const dist=Math.round((cv-move3d.dragStartVal)*100)/100; const dV=axisVec3(move3d.axis).multiplyScalar(dist); move3d.delta.copy(dV); if(move3d.mesh) move3d.mesh.position.copy(move3d.origPos).add(dV); move3d.gizmo.position.copy(move3d.origCenter).add(dV); updateMoveHud(); } return; } const activeDraw = conduitDraw.active ? [conduitDraw, computeConduitCursorPt, rebuildConduitPreview] : (ductDraw.active ? [ductDraw, computeDuctCursorPt, rebuildDuctPreview] : (tmcDraw.active ? [tmcDraw, computeTmcCursorPt, rebuildTmcPreview] : null)); if(activeDraw){ const st=activeDraw[0]; if(e.buttons&1){ if(Math.hypot(e.clientX-st.downX, e.clientY-st.downY)>=6){ st.dragged=true; document.getElementById('tmc-len-badge').style.display='none'; return; } } const pt=activeDraw[1](e); st.hoverPt=pt; activeDraw[2](); updateDrawBadge(st, e, pt); return; } const r=renderer.domElement.getBoundingClientRect(); mouse.x=((e.clientX-r.left)/r.width)*2-1; mouse.y=-((e.clientY-r.top)/r.height)*2+1; ray.setFromCamera(mouse, camera); if(ray.ray.intersectPlane(floorPlane, hitPtTmp) && DATA){ const cx=((DATA.originX||0)+hitPtTmp.x*1000).toFixed(0), cy=((DATA.originY||0)-hitPtTmp.z*1000).toFixed(0); document.getElementById('sbCoord').textContent = `X ${cx}   Y ${cy}   Z ${(hitPtTmp.y*1000).toFixed(0)}`; } });");

            sb.AppendLine("renderer.domElement.addEventListener('click', e => {");
            sb.AppendLine("  if(tmcDraw.active){ if(tmcDraw.dragged || Math.hypot(e.clientX-tmcDraw.downX, e.clientY-tmcDraw.downY)>=6){ tmcDraw.dragged=false; return; } const pt=computeTmcCursorPt(e); if(pt){ if(tmcDraw.pts.length>0){ const prev=tmcDraw.pts[tmcDraw.pts.length-1]; if(Math.abs(pt.y-prev.y)>0.04 && Math.hypot(pt.x-prev.x, pt.z-prev.z)>0.05){ tmcDraw.pts.push(new THREE.Vector3(pt.x, prev.y, pt.z)); } } tmcDraw.pts.push(pt.clone()); tmcDraw.elMm=Math.round(pt.y*1000); document.getElementById('tmcEl').value=fmtElM(tmcDraw.elMm); updateTmcWorkPlane(); if(tmcDraw.verticalMode){ tmcDraw.verticalMode=false; updateTmcVertBtn(); logCmd(`↕ Đã chốt trục đứng tới EL ${fmtElM(tmcDraw.elMm)}. Kéo ngang tiếp hoặc nhấn Enter hoàn tất.`); } else { logCmd(`Điểm ${tmcDraw.pts.length}: EL ${fmtElM(tmcDraw.elMm)}${tmcDraw.snapInfo?' ('+tmcDraw.snapInfo+')':''} — Bấm [V] nếu muốn kéo trục đứng.`); } rebuildTmcPreview(); } return; }");
            sb.AppendLine("  if(conduitDraw.active){ if(conduitDraw.dragged || Math.hypot(e.clientX-conduitDraw.downX, e.clientY-conduitDraw.downY)>=6){ conduitDraw.dragged=false; return; } const pt=computeConduitCursorPt(e); if(pt){ const isSlopeView=(conduitDraw.snapInfo==='MẶT ĐỨNG'); if(conduitDraw.pts.length>0 && !isConduitFlexType() && !isSlopeView){ const prev=conduitDraw.pts[conduitDraw.pts.length-1]; if(Math.abs(pt.y-prev.y)>0.04 && Math.hypot(pt.x-prev.x, pt.z-prev.z)>0.05){ conduitDraw.pts.push(new THREE.Vector3(pt.x, prev.y, pt.z)); } } conduitDraw.pts.push(pt.clone()); conduitDraw.elMm=Math.round(pt.y*1000); document.getElementById('conduitEl').value=fmtElM(conduitDraw.elMm); updateConduitWorkPlane(); if(conduitDraw.verticalMode){ conduitDraw.verticalMode=false; updateConduitVertBtn(); logCmd(`↕ Đã chốt trục đứng ống điện tới EL ${fmtElM(conduitDraw.elMm)}.`); } else { logCmd(`Ống điện điểm ${conduitDraw.pts.length}: EL ${fmtElM(conduitDraw.elMm)}${conduitDraw.snapInfo?' ('+conduitDraw.snapInfo+')':''} — Bấm [V] kéo trục đứng hoặc Enter hoàn tất.`); } rebuildConduitPreview(); } return; }");
            sb.AppendLine("  if(conduitConnect.active){ const hits=rayPick(e); const ch=hits.find(h=>h.object && h.object.userData && (h.object.userData.sys===0 || h.object.userData.sys===1) && h.object.userData.pts && h.object.userData.pts.length>=2); if(!ch){ logCmd('⚠️ Hãy click đúng vào 1 đoạn Máng cáp hoặc Ống điện chính (hoặc nhấn ESC để hủy).'); return; } executeConduitConnect(conduitConnect.equip, ch.object.userData); return; }");
            sb.AppendLine("  if(ductDraw.active){ if(ductDraw.dragged || Math.hypot(e.clientX-ductDraw.downX, e.clientY-ductDraw.downY)>=6){ ductDraw.dragged=false; return; } const pt=computeDuctCursorPt(e); if(pt){ const k=document.getElementById('ductKind').value; const isSlopeView=(ductDraw.snapInfo==='MẶT ĐỨNG'); if(ductDraw.pts.length>0 && k!=='Flex' && !isSlopeView){ const prev=ductDraw.pts[ductDraw.pts.length-1]; if(Math.abs(pt.y-prev.y)>0.04 && Math.hypot(pt.x-prev.x, pt.z-prev.z)>0.05){ ductDraw.pts.push(new THREE.Vector3(pt.x, prev.y, pt.z)); } } ductDraw.pts.push(pt.clone()); ductDraw.elMm=Math.round(pt.y*1000); document.getElementById('ductEl').value=fmtElM(ductDraw.elMm); updateDuctWorkPlane(); if(ductDraw.verticalMode){ ductDraw.verticalMode=false; updateDuctVertBtn(); logCmd(`↕ Đã chốt trục đứng ống gió tới EL ${fmtElM(ductDraw.elMm)}.`); } else { logCmd(`Ống gió điểm ${ductDraw.pts.length}: EL ${fmtElM(ductDraw.elMm)}${ductDraw.snapInfo?' ('+ductDraw.snapInfo+')':''} — Bấm [V] kéo trục đứng hoặc giữ Shift vẽ góc 45°.`); } rebuildDuctPreview(); } return; }");
            sb.AppendLine("  if(hvacConnect.active){ const hits=rayPick(e); const dh=hits.find(h=>h.object && h.object.userData && h.object.userData.sys===2 && h.object.userData.pts && h.object.userData.pts.length>=2); if(!dh){ logCmd('⚠️ Hãy click đúng vào 1 đoạn Ống gió chính (hoặc nhấn ESC để hủy).'); return; } executeHvacConnect(hvacConnect.equip, dh.object.userData); return; }");
            sb.AppendLine("  if(wallConnect.active){ const hits=rayPick(e); const wh=hits.find(h=>h.object && h.object.userData && h.object.userData.sys===0 && h.object.userData.handle); if(!wh){ logCmd('⚠️ Hãy click đúng vào đoạn Máng / Trục đứng thứ 2 (hoặc ESC hủy).'); return; } executeWallConnect(wallConnect.item1, wh.object.userData); return; }");
            sb.AppendLine("  if(panelConnect.active){ const hits=rayPick(e); const th=hits.find(h=>h.object && h.object.userData && h.object.userData.sys===0 && h.object.userData.pts && h.object.userData.pts.length>=2); if(!th){ logCmd('⚠️ Hãy click đúng vào 1 đoạn Máng/Thang/Khay cáp chính (hoặc nhấn ESC để hủy).'); return; } executePanelConnect(panelConnect.panel, th.object.userData); return; }");
            sb.AppendLine("  const hits = rayPick(e); if(!hits.length) return;");
            sb.AppendLine("  if(measureMode){");
            sb.AppendLine("    const pt=hits[0].point.clone(); const mk=new THREE.Mesh(new THREE.SphereGeometry(0.035,12,12), new THREE.MeshBasicMaterial({color:0xf97316})); mk.position.copy(pt);");
            sb.AppendLine("    if(!mPt1){ mGroup.clear(); mPt1=pt; mGroup.add(mk); document.getElementById('measure-hud').textContent='📏 Đã chọn điểm 1 — Click điểm 2...'; }");
            sb.AppendLine("    else { mGroup.add(mk); mGroup.add(new THREE.Line(new THREE.BufferGeometry().setFromPoints([mPt1,pt]), new THREE.LineBasicMaterial({color:0xf97316}))); const d=mPt1.distanceTo(pt)*1000, dx=Math.abs(pt.x-mPt1.x)*1000, dy=Math.abs(pt.z-mPt1.z)*1000, dz=Math.abs(pt.y-mPt1.y)*1000; const txt=`📏 Khoảng cách: ${d.toFixed(0)} mm (ΔX=${dx.toFixed(0)} ΔY=${dy.toFixed(0)} ΔZ=${dz.toFixed(0)})`; document.getElementById('measure-hud').textContent=txt; logCmd(txt); mPt1=null; }");
            sb.AppendLine("    return;");
            sb.AppendLine("  }");
            sb.AppendLine("  selectHit(hits[0].object);");
            sb.AppendLine("});");

            sb.AppendLine("renderer.domElement.addEventListener('dblclick', e => {");
            sb.AppendLine("  const hits = rayPick(e); if(!hits.length) return; selectHit(hits[0].object);");
            sb.AppendLine("  const pt=hits[0].point.clone(), dir=new THREE.Vector3().subVectors(camera.position, pt).normalize();");
            sb.AppendLine("  smoothFlyTo(pt.clone().addScaledVector(dir, 1.35).add(new THREE.Vector3(0,0.35,0)), pt); logCmd('Phóng cận cảnh chi tiết LOD400.');");
            sb.AppendLine("});");

            sb.AppendLine("function selectHit(mesh){");
            sb.AppendLine("  if(selectedMesh && selectedMesh.material && savedEmissive!==null) selectedMesh.material.emissive.setHex(savedEmissive);");
            sb.AppendLine("  selectedMesh = mesh; selectedItem = mesh.userData;");
            sb.AppendLine("  if(mesh.material && mesh.material.emissive){ savedEmissive = mesh.material.emissive.getHex(); mesh.material.emissive.setHex(0x0284c7); }");
            sb.AppendLine("  const it = selectedItem; if(!it) return;");
            sb.AppendLine("  switchDockTab('prop'); document.getElementById('propEmpty').style.display='none'; document.getElementById('propFilled').style.display='block';");
            sb.AppendLine("  document.getElementById('inspTitle').textContent = it.sub || it.sysName;");
            sb.AppendLine("  document.getElementById('inspBody').innerHTML = `<div class='kv'><span>Hệ thống</span><span>${it.sysName}</span></div><div class='kv'><span>Kích thước</span><span>${it.sizeTxt}</span></div><div class='kv'><span>Cao độ (EL)</span><span style='color:#16a34a;'>${it.elTxt}</span></div><div class='kv'><span>Chiều dài</span><span>${it.lenTxt}</span></div><div class='kv'><span>Block</span><span>${it.block||'-'}</span></div><div class='kv'><span>Layer CAD</span><span>${it.layer||'-'}</span></div><div class='kv'><span>Handle</span><span>${it.handle||'-'}</span></div>`;");
            sb.AppendLine("  const elIn = document.getElementById('txtInspElev'); if(elIn) elIn.value = it.elTxt;");
            sb.AppendLine("  const pcBox = document.getElementById('panelConnectBox'); if(pcBox){ const isPanel = (it.sys===8 || it.lod===1 || it.lod===2 || (it.block||'').toUpperCase().includes('TUDIEN')); pcBox.style.display = (isPanel && it.center) ? 'block' : 'none'; }");
            sb.AppendLine("  const hvBox = document.getElementById('hvacConnectBox'); if(hvBox){ const bUp=(it.block||'').toUpperCase(), sLo=(it.sub||'').toLowerCase(); const isHvEq = (it.sys===2 && it.center && (bUp.includes('FCU')||bUp.includes('FXDQ')||bUp.includes('FXSQ')||bUp.includes('FXMQ')||bUp.includes('FBA')||bUp.includes('AHU')||bUp.includes('DIFF')||sLo.includes('miệng gió')||sLo.includes('fcu'))); hvBox.style.display = isHvEq ? 'block' : 'none'; }");
            sb.AppendLine("  const cdBox = document.getElementById('conduitConnectBox'); if(cdBox){ cdBox.style.display = ((it.sys===8 || it.sys===9) && it.center) ? 'block' : 'none'; }");
            sb.AppendLine("  logCmd(`Đã chọn: ${it.sub||it.sysName} (${it.sizeTxt}, ${it.elTxt}) Handle=${it.handle}`);");
            sb.AppendLine("}");

            // Search box in Quick Access Bar
            sb.AppendLine("document.getElementById('txtSearch').addEventListener('keydown', e => {");
            sb.AppendLine("  if(e.key !== 'Enter') return; const q = e.target.value.trim().toLowerCase(); if(!q) return;");
            sb.AppendLine("  const found = pickables.find(m => m.userData && ((m.userData.handle||'').toLowerCase().includes(q) || (m.userData.block||'').toLowerCase().includes(q) || (m.userData.layer||'').toLowerCase().includes(q) || (m.userData.sub||'').toLowerCase().includes(q)));");
            sb.AppendLine("  if(found){ selectHit(found); const box=new THREE.Box3().setFromObject(found); const c=box.getCenter(new THREE.Vector3()); smoothFlyTo(c.clone().add(new THREE.Vector3(1.5,1.2,1.5)), c); } else logCmd('Không tìm thấy đối tượng khớp: ' + q);");
            sb.AppendLine("});");

            // Command Line Handler
            sb.AppendLine("document.getElementById('cmd-in').addEventListener('keydown', e => {");
            sb.AppendLine("  if(e.key !== 'Enter') return; const raw = e.target.value.trim(); e.target.value=''; if(!raw) return;");
            sb.AppendLine("  const up = raw.toUpperCase();");
            sb.AppendLine("  if(up==='RELOAD' || up==='R') refreshFromCad();");
            sb.AppendLine("  else if(up==='FIT' || up==='Z' || up==='ZE' || up==='ISO') fitAll(true);");
            sb.AppendLine("  else if(up==='TOP' || up==='TREN') flyDir(0,1,0);");
            sb.AppendLine("  else if(up==='FRONT' || up==='TRUOC') flyDir(0,0,1);");
            sb.AppendLine("  else if(up==='RIGHT' || up==='PHAI') flyDir(1,0,0);");
            sb.AppendLine("  else if(up==='LEFT' || up==='TRAI') flyDir(-1,0,0);");
            sb.AppendLine("  else if(up==='ORTHO' && !isOrtho) toggleProjection();");
            sb.AppendLine("  else if(up==='PERSP' && isOrtho) toggleProjection();");
            sb.AppendLine("  else if(up==='MEASURE' || up==='DI') toggleMeasure();");
            sb.AppendLine("  else if(up==='TMC' || up==='VTMC') toggleTmcDraw();");
            sb.AppendLine("  else if(up==='OG' || up==='VOG' || up==='DUCT') toggleDuctDraw();");
            sb.AppendLine("  else if(up==='OD' || up==='VOD' || up==='CONDUIT') toggleConduitDraw();");
            sb.AppendLine("  else if(up==='M' || up==='MOVE') toggleMoveMode();");
            sb.AppendLine("  else if(up==='DEL' || up==='ERASE' || up==='DELETE') deleteSelectedInCad();");
            sb.AppendLine("  else if(up==='U' || up==='UNDO') undoInCad();");
            sb.AppendLine("  else if(up==='REDO') redoInCad();");
            sb.AppendLine("  else if(up==='CLASH') switchDockTab('clash');");
            sb.AppendLine("  else if(up==='XRAY') setVisualStyle('xray');");
            sb.AppendLine("  else if(up==='HIDDEN') setVisualStyle('hidden');");
            sb.AppendLine("  else if(up==='BIM') setVisualStyle('bim');");
            sb.AppendLine("  else if(up==='REAL' || up==='REALISTIC') setVisualStyle('realistic');");
            sb.AppendLine("  else if(up==='DARK'){ if(!isDark) toggleTheme(); } else if(up==='LIGHT'){ if(isDark) toggleTheme(); }");
            sb.AppendLine("  else if(up.startsWith('EL ') && selectedItem){ document.getElementById('txtInspElev').value = raw.substring(3).trim(); saveElevToCad(); }");
            sb.AppendLine("  else logCmd('Lệnh không nhận diện: ' + raw + ' (Hỗ trợ: RELOAD, ISO, TOP, FRONT, ORTHO, PERSP, MEASURE, CLASH, EL +3.20, DARK, LIGHT)');");
            sb.AppendLine("});");

            // 2-Way Live AutoCAD Bridge
            sb.AppendLine("window.capturePng = () => { renderer.render(scene, camera); const a=document.createElement('a'); a.download='NTT_BIM_3D_'+Date.now()+'.png'; a.href=renderer.domElement.toDataURL('image/png'); a.click(); logCmd('Đã xuất ảnh 3D HD PNG.'); };");
            sb.AppendLine("window.refreshFromCad = async () => { if(!window.IS_LIVE_CAD) return; logCmd('Đang kéo dữ liệu mới nhất từ AutoCAD...'); try { const hasOld=!!DATA, oldOx=(DATA&&DATA.originX)||0, oldOy=(DATA&&DATA.originY)||0; const r=await fetch('/api/scene?t='+Date.now()); const d=await r.json(); buildScene(d, false); if(hasOld && d){ const shiftX=(oldOx-(d.originX||0))*0.001, shiftZ=-(oldOy-(d.originY||0))*0.001; if(Math.hypot(shiftX,shiftZ)>0.001){ camera.position.x+=shiftX; camera.position.z+=shiftZ; controls.target.x+=shiftX; controls.target.z+=shiftZ; controls.update(); const maxSpan=Math.max(15,(d.spanX||10),(d.spanY||10))*2.5; if(controls.target.length()>maxSpan) fitAll(false); } } logCmd('Đã đồng bộ Live ' + (d.items?d.items.length:0) + ' đối tượng từ AutoCAD.'); } catch(ex){ logCmd('Mất kết nối AutoCAD: ' + ex); } };");
            sb.AppendLine("window.toggleAutoSync = () => { if(autoSyncTimer){ clearInterval(autoSyncTimer); autoSyncTimer=null; logCmd('Đã TẮT Auto Sync.'); } else { autoSyncTimer=setInterval(()=>refreshFromCad(), 3000); logCmd('Đã BẬT Auto Sync (tự đồng bộ AutoCAD mỗi 3 giây).'); } renderRibbon(); };");
            sb.AppendLine("window.syncViewToCad = async () => { if(!window.IS_LIVE_CAD || !DATA) return; const cx=(DATA.originX||0)+controls.target.x*1000, cy=(DATA.originY||0)-controls.target.z*1000, r=Math.max(800, camera.position.distanceTo(controls.target)*450); await fetch(`/api/zoompt?x=${cx.toFixed(0)}&y=${cy.toFixed(0)}&r=${r.toFixed(0)}`, {method:'POST'}); logCmd('Đã đồng bộ vùng nhìn 3D sang Viewport AutoCAD.'); };");
            sb.AppendLine("window.zoomSelectedInCad = async () => { if(!selectedItem||!selectedItem.handle) return; await fetch('/api/zoom?handle='+encodeURIComponent(selectedItem.handle),{method:'POST'}); logCmd('Đã Zoom & Chọn đối tượng Handle '+selectedItem.handle+' trên AutoCAD.'); };");
            sb.AppendLine("window.saveElevToCad = async () => { if(!selectedItem||!selectedItem.handle){ logCmd('Hãy chọn 1 đối tượng 3D trước khi Push cao độ EL.'); return; } const elVal=document.getElementById('txtInspElev').value; const r=await fetch('/api/elevation?handle='+encodeURIComponent(selectedItem.handle)+'&elev='+encodeURIComponent(elVal),{method:'POST'}); const res=await r.json(); logCmd(res.ok?('✅ '+res.msg):('❌ '+res.msg)); if(res.ok) await refreshFromCad(); };");
            sb.AppendLine("window.nudgeElev = async deltaMm => { if(!selectedItem||!selectedItem.handle){ logCmd('Hãy chọn 1 đối tượng 3D trước khi nâng/hạ cao độ.'); return; } const nextM = ((selectedItem.elMm||3200)+deltaMm)/1000; document.getElementById('txtInspElev').value = (nextM>=0?'+':'')+nextM.toFixed(2)+'m'; await saveElevToCad(); };");
            sb.AppendLine("window.rollSelectedInCad = async deg => { if(!selectedItem||!selectedItem.handle){ logCmd('Hãy chọn 1 thanh máng/trunking 3D trước khi lật mặt cắt.'); return; } const r=await fetch('/api/rotate?handle='+encodeURIComponent(selectedItem.handle)+'&deg='+deg+'&part=ROLL',{method:'POST'}); const res=await r.json(); logCmd(res.ok?('✅ '+res.msg):('❌ '+res.msg)); if(res.ok) await refreshFromCad(); };");
            sb.AppendLine("window.rotateSelectedInCad = async deg => { if(!selectedItem||!selectedItem.handle){ logCmd('Hãy chọn 1 Block 3D trước khi xoay.'); return; } const camDir=new THREE.Vector3(); camera.getWorldDirection(camDir); const isFrontSideView=(Math.abs(camDir.y)<0.35); const isStraightTray=(selectedItem.shape===0 && selectedItem.pts && selectedItem.pts.length>=2 && !selectedItem.lod); const part = (isFrontSideView && isStraightTray) ? 'ROLL' : ((selectedItem.lod===39) ? 'SHAFT' : ((selectedItem.lod===36||selectedItem.lod===37||selectedItem.lod===38) ? 'CO' : 'NORMAL')); const r=await fetch('/api/rotate?handle='+encodeURIComponent(selectedItem.handle)+'&deg='+deg+'&part='+part,{method:'POST'}); const res=await r.json(); logCmd(res.ok?('✅ '+res.msg):('❌ '+res.msg)); if(res.ok) await refreshFromCad(); };");
            sb.AppendLine("window.toggleWallMountInCad = async () => { if(!selectedItem||!selectedItem.handle){ logCmd('Hãy chọn 1 Block 3D trước khi dựng đứng/hạ ngang.'); return; } const r=await fetch('/api/mount?handle='+encodeURIComponent(selectedItem.handle),{method:'POST'}); const res=await r.json(); logCmd(res.ok?('✅ '+res.msg):('❌ '+res.msg)); if(res.ok) await refreshFromCad(); };");
            sb.AppendLine("window.deleteSelectedInCad = async () => { if(!selectedItem||!selectedItem.handle){ logCmd('Hãy chọn 1 đối tượng 3D trước khi xóa.'); return; } const h=selectedItem.handle, nm=selectedItem.sub||selectedItem.sysName; logCmd('⏳ Đang xóa '+nm+' (Handle '+h+') trên AutoCAD...'); try { const r=await fetch('/api/delete?handle='+encodeURIComponent(h),{method:'POST'}); const res=await r.json(); logCmd(res.ok?('🗑️ '+res.msg):('❌ '+res.msg)); if(res.ok){ selectedItem=null; selectedMesh=null; savedEmissive=null; document.getElementById('propFilled').style.display='none'; document.getElementById('propEmpty').style.display='block'; await refreshFromCad(); } } catch(ex){ logCmd('❌ Lỗi xóa đối tượng: '+ex); } };");
            sb.AppendLine("let isUndoing = false;");
            sb.AppendLine("window.undoInCad = async () => { if(!window.IS_LIVE_CAD || isUndoing) return; if(panelConnect.active) cancelPanelConnect(); isUndoing=true; logCmd('↩ Đang hoàn tác (Undo) trên AutoCAD...'); try { const r=await fetch('/api/undo',{method:'POST'}); const res=await r.json(); logCmd(res.ok?('↩ '+res.msg):('❌ '+res.msg)); if(res.ok){ selectedItem=null; selectedMesh=null; savedEmissive=null; document.getElementById('propFilled').style.display='none'; document.getElementById('propEmpty').style.display='block'; await new Promise(ok=>setTimeout(ok, 240)); await refreshFromCad(); } } catch(ex){ logCmd('❌ Lỗi Undo: '+ex); } finally { isUndoing=false; } };");
            sb.AppendLine("window.redoInCad = async () => { if(!window.IS_LIVE_CAD || isUndoing) return; if(panelConnect.active) cancelPanelConnect(); isUndoing=true; logCmd('↪ Đang làm lại (Redo) trên AutoCAD...'); try { const r=await fetch('/api/redo',{method:'POST'}); const res=await r.json(); logCmd(res.ok?('↪ '+res.msg):('❌ '+res.msg)); if(res.ok){ selectedItem=null; selectedMesh=null; savedEmissive=null; document.getElementById('propFilled').style.display='none'; document.getElementById('propEmpty').style.display='block'; await new Promise(ok=>setTimeout(ok, 240)); await refreshFromCad(); } } catch(ex){ logCmd('❌ Lỗi Redo: '+ex); } finally { isUndoing=false; } };");

            // === KHỐI VIEWCUBE 3D ĐA CHIỀU CHUẨN AUTOCAD (26 VÙNG TIẾNG VIỆT + LA BÀN B-Đ-N-T) ===
            sb.AppendLine("const vcCanvas = document.getElementById('vc-canvas'), vcLabel = document.getElementById('vc-label');");
            sb.AppendLine("const vcRenderer = new THREE.WebGLRenderer({canvas:vcCanvas, alpha:true, antialias:true}); vcRenderer.setSize(152,152,false); vcRenderer.setPixelRatio(Math.min(devicePixelRatio,2));");
            sb.AppendLine("const vcScene = new THREE.Scene(), vcCamera = new THREE.PerspectiveCamera(32,1,0.1,20);");
            sb.AppendLine("vcScene.add(new THREE.AmbientLight(0xffffff, 0.96)); const vcd1=new THREE.DirectionalLight(0xffffff,0.62); vcd1.position.set(3,5,4); vcScene.add(vcd1);");
            sb.AppendLine("function makeFaceTex(label){ const c=document.createElement('canvas'); c.width=256; c.height=256; const g=c.getContext('2d'); const grd=g.createLinearGradient(0,0,256,256); grd.addColorStop(0,'#f8fafc'); grd.addColorStop(1,'#cbd5e1'); g.fillStyle=grd; g.fillRect(0,0,256,256); g.strokeStyle='#64748b'; g.lineWidth=8; g.strokeRect(4,4,248,248); g.fillStyle='#0f172a'; g.font='800 54px Segoe UI, sans-serif'; g.textAlign='center'; g.textBaseline='middle'; g.fillText(label,128,132); const tx=new THREE.CanvasTexture(c); tx.anisotropy=4; return tx; }");
            sb.AppendLine("const vcGroup = new THREE.Group(); vcScene.add(vcGroup); const vcPickables=[];");
            sb.AppendLine("const faceTexMap = {'0,1,0':makeFaceTex('TRÊN'),'0,-1,0':makeFaceTex('DƯỚI'),'0,0,1':makeFaceTex('TRƯỚC'),'0,0,-1':makeFaceTex('SAU'),'-1,0,0':makeFaceTex('TRÁI'),'1,0,0':makeFaceTex('PHẢI')};");
            sb.AppendLine("const axisName = (ix,iy,iz)=>{ const p=[]; if(iy>0) p.push('TRÊN'); else if(iy<0) p.push('DƯỚI'); if(iz>0) p.push('TRƯỚC'); else if(iz<0) p.push('SAU'); if(ix<0) p.push('TRÁI'); else if(ix>0) p.push('PHẢI'); return p.join(' • '); };");
            sb.AppendLine("const core=0.64, bev=0.18, off=core*0.5+bev*0.5;");
            sb.AppendLine("for(let ix=-1;ix<=1;ix++){ for(let iy=-1;iy<=1;iy++){ for(let iz=-1;iz<=1;iz++){ const sum=Math.abs(ix)+Math.abs(iy)+Math.abs(iz); if(!sum) continue; const geo=new THREE.BoxGeometry(ix===0?core:bev, iy===0?core:bev, iz===0?core:bev); const key=`${ix},${iy},${iz}`; const baseCol=sum===1?0xffffff:(sum===2?0xdbe4ee:0xc5d2e0); const m=new THREE.Mesh(geo, new THREE.MeshStandardMaterial({color:baseCol, map:faceTexMap[key]||null, roughness:0.42, metalness:0.12})); m.position.set(ix*off,iy*off,iz*off); m.userData={dir:new THREE.Vector3(ix,iy,iz), label:axisName(ix,iy,iz), baseCol}; vcGroup.add(m); vcPickables.push(m); }}}");
            sb.AppendLine("vcGroup.add(new THREE.LineSegments(new THREE.EdgesGeometry(new THREE.BoxGeometry(1.004,1.004,1.004)), new THREE.LineBasicMaterial({color:0x334155, transparent:true, opacity:0.85})));");
            sb.AppendLine("function makeCompassTex(){ const c=document.createElement('canvas'); c.width=512; c.height=512; const g=c.getContext('2d'); g.clearRect(0,0,512,512); g.beginPath(); g.arc(256,256,222,0,Math.PI*2); g.strokeStyle='rgba(71,85,105,0.55)'; g.lineWidth=18; g.stroke(); g.beginPath(); g.arc(256,256,222,0,Math.PI*2); g.strokeStyle='rgba(255,255,255,0.7)'; g.lineWidth=4; g.stroke(); [['B',256,36,'#dc2626'],['N',256,478,'#334155'],['Đ',476,260,'#334155'],['T',36,260,'#334155']].forEach(d=>{ g.beginPath(); g.arc(d[1],d[2]-2,28,0,Math.PI*2); g.fillStyle='rgba(248,250,252,0.92)'; g.fill(); g.strokeStyle=d[3]; g.lineWidth=3; g.stroke(); g.fillStyle=d[3]; g.font='900 36px Segoe UI, sans-serif'; g.textAlign='center'; g.textBaseline='middle'; g.fillText(d[0],d[1],d[2]); }); const tx=new THREE.CanvasTexture(c); tx.anisotropy=4; return tx; }");
            sb.AppendLine("const compassPlane=new THREE.Mesh(new THREE.PlaneGeometry(1.92,1.92), new THREE.MeshBasicMaterial({map:makeCompassTex(), transparent:true, side:THREE.DoubleSide, depthWrite:false})); compassPlane.rotation.x=-Math.PI/2; compassPlane.position.y=-0.66; vcGroup.add(compassPlane);");

            sb.AppendLine("function flyDir(x,y,z){ const d=new THREE.Vector3(x,y,z).normalize(); if(Math.abs(d.y)>0.99){ d.z+=0.002; d.normalize(); } const curDist=Math.max(2.0, camera.position.distanceTo(controls.target)); smoothFlyTo(controls.target.clone().addScaledVector(d, curDist), controls.target.clone()); }");
            sb.AppendLine("const vcRay=new THREE.Raycaster(), vcMouse=new THREE.Vector2(); let vcHovered=null, vcDrag=false, vcMoved=false, vdx=0, vdy=0, vlx=0, vly=0;");
            sb.AppendLine("function vcPickAt(e){ const r=vcCanvas.getBoundingClientRect(); vcMouse.x=((e.clientX-r.left)/r.width)*2-1; vcMouse.y=-((e.clientY-r.top)/r.height)*2+1; vcRay.setFromCamera(vcMouse, vcCamera); const h=vcRay.intersectObjects(vcPickables,false); return h.length?h[0].object:null; }");
            sb.AppendLine("function setVcHover(o){ if(vcHovered===o) return; if(vcHovered){ vcHovered.material.color.setHex(vcHovered.userData.baseCol); vcHovered.material.emissive.setHex(0); } vcHovered=o; if(vcHovered){ vcHovered.material.color.setHex(0x38bdf8); vcHovered.material.emissive.setHex(0x0284c7); vcLabel.textContent=vcHovered.userData.label; vcLabel.style.opacity='1'; } else vcLabel.style.opacity='0'; }");
            sb.AppendLine("vcCanvas.addEventListener('pointerdown', e=>{ vcDrag=true; vcMoved=false; vdx=vlx=e.clientX; vdy=vly=e.clientY; vcCanvas.setPointerCapture(e.pointerId); });");
            sb.AppendLine("vcCanvas.addEventListener('pointermove', e=>{ if(vcDrag){ const dx=e.clientX-vlx, dy=e.clientY-vly; vlx=e.clientX; vly=e.clientY; if(Math.hypot(e.clientX-vdx,e.clientY-vdy)>4) vcMoved=true; if(vcMoved){ flyAnim=null; const ov=new THREE.Vector3().subVectors(camera.position, controls.target), sph=new THREE.Spherical().setFromVector3(ov); sph.theta-=dx*0.012; sph.phi=Math.max(0.04,Math.min(Math.PI-0.04,sph.phi-dy*0.012)); ov.setFromSpherical(sph); camera.position.copy(controls.target).add(ov); controls.update(); } return; } setVcHover(vcPickAt(e)); });");
            sb.AppendLine("vcCanvas.addEventListener('pointerleave', ()=>{ if(!vcDrag) setVcHover(null); });");
            sb.AppendLine("vcCanvas.addEventListener('pointerup', e=>{ if(vcDrag){ vcDrag=false; try{ vcCanvas.releasePointerCapture(e.pointerId); }catch(_){} } if(!vcMoved){ const hit=vcPickAt(e); if(hit){ flyDir(hit.userData.dir.x, hit.userData.dir.y, hit.userData.dir.z); logCmd('Góc nhìn: '+hit.userData.label); } } });");
            sb.AppendLine("window.rotateView90 = sign => { const ov=new THREE.Vector3().subVectors(camera.position, controls.target); ov.applyAxisAngle(new THREE.Vector3(0,1,0), sign*Math.PI*0.5); smoothFlyTo(controls.target.clone().add(ov), controls.target.clone()); };");

            // Boot + FPS Counter
            sb.AppendLine("resizeViewport(); addEventListener('resize', resizeViewport);");
            sb.AppendLine("if(window.INITIAL_DATA){ buildScene(window.INITIAL_DATA, true); } else if(window.IS_LIVE_CAD){ fetch('/api/scene').then(r=>r.json()).then(d=>buildScene(d, true)); }");
            sb.AppendLine("let frames=0, lastFpsT=performance.now();");
            sb.AppendLine("(function anim(now){ requestAnimationFrame(anim);");
            sb.AppendLine("  if(flyAnim){ flyAnim.a=Math.min(1,flyAnim.a+0.06); const k=1-Math.pow(1-flyAnim.a,3); camera.position.lerpVectors(flyAnim.p0,flyAnim.p1,k); controls.target.lerpVectors(flyAnim.t0,flyAnim.t1,k); if(flyAnim.a>=1) flyAnim=null; }");
            sb.AppendLine("  controls.update(); renderer.render(scene, camera);");
            sb.AppendLine("  const vDir=new THREE.Vector3().subVectors(camera.position, controls.target).normalize(); vcCamera.position.copy(vDir.multiplyScalar(3.55)); vcCamera.up.copy(camera.up); vcCamera.lookAt(0,0,0); vcRenderer.render(vcScene, vcCamera);");
            sb.AppendLine("  frames++; if(now - lastFpsT >= 600){ document.getElementById('sbFps').textContent = (frames*1000/(now-lastFpsT)).toFixed(1) + ' FPS'; frames=0; lastFpsT=now; }");
            sb.AppendLine("})(performance.now());");
            sb.AppendLine("</script>");
            sb.AppendLine("</body></html>");
            return sb.ToString();
        }
    }
}
