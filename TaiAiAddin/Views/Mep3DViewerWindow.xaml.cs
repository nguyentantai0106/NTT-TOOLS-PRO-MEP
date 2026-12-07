using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Media3DMaterial = System.Windows.Media.Media3D.Material;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using TaiAiAddin.Models;
using TaiAiAddin.Services;

namespace TaiAiAddin.Views
{
    public partial class Mep3DViewerWindow : Window
    {
        private const double ScaleM = 0.001; // mm -> meters

        private static Mep3DViewerWindow _activeInstance;

        private Mep3DSceneSettings _settings;
        private Mep3DSceneData _scene;
        private bool _isXray = false;
        private bool _isUiReady = false;

        // Nhóm 3D theo từng hệ để bật/tắt tức thì (không phải dựng lại mesh)
        private readonly Dictionary<Mep3DSystem, Model3DGroup> _systemGroups = new Dictionary<Mep3DSystem, Model3DGroup>();
        private Model3DGroup _gridGroup;
        private Model3DGroup _archGroup;
        private Model3DGroup _ceilingGroup;
        private Model3DGroup _clashGroup;

        // Ánh xạ HitTest O(1) từ GeometryModel3D -> Mep3DItem
        private readonly Dictionary<GeometryModel3D, Mep3DItem> _modelToItem = new Dictionary<GeometryModel3D, Mep3DItem>();
        private readonly Dictionary<GeometryModel3D, Media3DMaterial> _originalMaterials = new Dictionary<GeometryModel3D, Media3DMaterial>();
        private readonly Dictionary<string, GeometryModel3D> _idToModel = new Dictionary<string, GeometryModel3D>();

        private GeometryModel3D _selectedModel;
        private Mep3DItem _selectedItem;
        private Mep3DClash _selectedClash;

        // Camera cầu (Orbit 360° chuẩn Z-up giống AutoCAD/Revit)
        private Point3D _camTarget = new Point3D(0, 0, 2.5);
        private double _camDistance = 18.0;
        private double _camYawRad = Math.PI * 0.25;   // góc xoay ngang quanh Z
        private double _camPitchRad = 0.55;           // góc nghiêng lên xuống

        // Trạng thái chuột kéo Orbit / Pan / Click-Pick
        private bool _isDragging = false;
        private bool _isPanning = false;
        private bool _hasMoved = false;
        private Point _mouseDownPos;
        private Point _lastMousePos;

        public Mep3DViewerWindow(Mep3DSceneSettings settings)
        {
            InitializeComponent();
            _settings = settings ?? new Mep3DSceneSettings();
            _isUiReady = true;

            txtCeilingM.Text = (_settings.CeilingHeightMm / 1000.0).ToString("0.00", CultureInfo.InvariantCulture);
            txtClashTol.Text = _settings.ClashToleranceMm.ToString("0", CultureInfo.InvariantCulture);

            this.Closed += delegate (object s, EventArgs e)
            {
                if (_activeInstance == this) _activeInstance = null;
            };
        }

        public static void ShowOrRefresh(Mep3DSceneSettings settings, List<ObjectId> selectedIds)
        {
            if (_activeInstance == null || !_activeInstance.IsLoaded)
            {
                _activeInstance = new Mep3DViewerWindow(settings);
                try
                {
                    IntPtr acadHwnd = Autodesk.AutoCAD.ApplicationServices.Application.MainWindow.Handle;
                    new System.Windows.Interop.WindowInteropHelper(_activeInstance).Owner = acadHwnd;
                }
                catch { }
                _activeInstance.Show();
            }
            else
            {
                if (settings != null) _activeInstance._settings = settings;
                if (_activeInstance.WindowState == WindowState.Minimized)
                    _activeInstance.WindowState = WindowState.Normal;
                _activeInstance.Activate();
            }

            _activeInstance.LoadFromActiveCad(selectedIds);
        }

        #region Tải dữ liệu từ CAD -> Compute Clash nền -> Dựng 3D

        public void LoadFromActiveCad(List<ObjectId> selectedIds)
        {
            try
            {
                ReadQuickSettingsFromUi();
                txtStatusBar.Text = "Đang trích xuất 5 hệ MEP & nền 2D từ AutoCAD...";

                // Bước 1: Extract (Main Thread - cực nhanh, chỉ đọc POCO)
                Mep3DSceneData extracted = Mep3DExtractorService.ExtractSceneFromActiveDocument(_settings, selectedIds);
                _scene = extracted;

                // Bước 2: Compute Clash trên background thread (an toàn 100% trên POCO)
                txtStatusBar.Text = "Đang kiểm tra va chạm 3D (Clash Detection)...";
                Task.Run(delegate ()
                {
                    List<Mep3DClash> clashes = Mep3DExtractorService.DetectClashes(extracted);
                    extracted.Clashes = clashes;

                    this.Dispatcher.BeginInvoke(new Action(delegate ()
                    {
                        if (_scene != extracted) return;
                        RebuildFull3DScene(true);
                    }));
                });
            }
            catch (Exception ex)
            {
                txtStatusBar.Text = "Lỗi tải dữ liệu 3D: " + ex.Message;
            }
        }

        private void ReadQuickSettingsFromUi()
        {
            if (_settings == null) _settings = new Mep3DSceneSettings();
            double ceilM;
            if (double.TryParse((txtCeilingM.Text ?? "").Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out ceilM) && ceilM >= 1.5 && ceilM <= 20.0)
                _settings.CeilingHeightMm = ceilM * 1000.0;
            double tolMm;
            if (double.TryParse((txtClashTol.Text ?? "").Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out tolMm) && tolMm >= 0.0 && tolMm <= 500.0)
                _settings.ClashToleranceMm = tolMm;
        }

        private void RebuildFull3DScene(bool fitCamera)
        {
            ClearSelectedHighlight();
            _selectedItem = null;
            _selectedClash = null;
            UpdateInspectorUi(null);
            pnlClashDetail.Visibility = System.Windows.Visibility.Collapsed;

            // Giữ lại các nguồn sáng ban đầu (4 đèn đầu tiên trong worldGroup)
            while (worldGroup.Children.Count > 4)
            {
                worldGroup.Children.RemoveAt(worldGroup.Children.Count - 1);
            }

            _systemGroups.Clear();
            _modelToItem.Clear();
            _originalMaterials.Clear();
            _idToModel.Clear();

            if (_scene == null)
            {
                pnlEmptyNotice.Visibility = System.Windows.Visibility.Visible;
                return;
            }

            // Tạo các group theo hệ
            Mep3DSystem[] allSys = new Mep3DSystem[]
            {
                Mep3DSystem.CableTray, Mep3DSystem.ElectricalConduit, Mep3DSystem.ElectricalEquipment,
                Mep3DSystem.ElectricalAccessory, Mep3DSystem.HvacDuct, Mep3DSystem.HvacPipe,
                Mep3DSystem.FireProtection, Mep3DSystem.PlumbingSupply, Mep3DSystem.PlumbingDrain
            };
            for (int i = 0; i < allSys.Length; i++)
            {
                Model3DGroup grp = new Model3DGroup();
                _systemGroups[allSys[i]] = grp;
            }

            _gridGroup = new Model3DGroup();
            _archGroup = new Model3DGroup();
            _ceilingGroup = new Model3DGroup();
            _clashGroup = new Model3DGroup();

            // 1. Lưới tọa độ nền Z=0
            BuildFloorGridMesh(_gridGroup);

            // 2. Nền kiến trúc 2D (Z=0) — gộp thành 1 Mesh duy nhất để đạt 60 FPS
            BuildArch2DMesh(_archGroup);

            // 3. Mặt trần tham chiếu bán trong suốt
            BuildCeilingPlaneMesh(_ceilingGroup);

            // 4. Dựng 3D từng đối tượng MEP
            Dictionary<Mep3DSystem, int> counts = new Dictionary<Mep3DSystem, int>();
            for (int i = 0; i < allSys.Length; i++) counts[allSys[i]] = 0;

            for (int i = 0; i < _scene.Items.Count; i++)
            {
                Mep3DItem it = _scene.Items[i];
                if (!_systemGroups.ContainsKey(it.System)) continue;

                if (it.Shape == Mep3DShapeType.Lod300Assembly && it.LodKind != ElectricalLod300Kind.None)
                {
                    List<Lod300ColoredMesh> subMeshes = ElectricalLod300MeshBuilder.BuildWpfColoredMeshes(
                        it, _scene.OriginX, _scene.OriginY, _settings.CeilingHeightMm);
                    if (subMeshes.Count == 0) continue;

                    for (int sIdx = 0; sIdx < subMeshes.Count; sIdx++)
                    {
                        Lod300ColoredMesh sm = subMeshes[sIdx];
                        if (sm.Mesh == null || sm.Mesh.Positions.Count == 0) continue;
                        Color scol = ParseColorHex(sm.ColorHex, Mep3DItem.GetDefaultSystemColor(it.System));
                        Media3DMaterial smat = CreateItemMaterialEx(scol, _isXray, sm.IsEmissive);
                        GeometryModel3D gm = new GeometryModel3D(sm.Mesh, smat);
                        gm.BackMaterial = smat;
                        _systemGroups[it.System].Children.Add(gm);
                        _modelToItem[gm] = it;
                        _originalMaterials[gm] = smat;
                        if (sIdx == 0) _idToModel[it.Id] = gm;
                    }
                    counts[it.System] = counts[it.System] + 1;
                    continue;
                }

                MeshGeometry3D mesh = BuildItemMesh(it);
                if (mesh == null || mesh.Positions.Count == 0) continue;

                Color col = ParseColorHex(it.ColorHex, Mep3DItem.GetDefaultSystemColor(it.System));
                Media3DMaterial mat = CreateItemMaterial(col, _isXray);

                GeometryModel3D gmSingle = new GeometryModel3D(mesh, mat);
                gmSingle.BackMaterial = mat;

                _systemGroups[it.System].Children.Add(gmSingle);
                _modelToItem[gmSingle] = it;
                _originalMaterials[gmSingle] = mat;
                _idToModel[it.Id] = gmSingle;
                counts[it.System] = counts[it.System] + 1;
            }

            // 5. Dựng các khối cầu đỏ đánh dấu Điểm Va Chạm 3D
            BuildClashMarkers(_clashGroup);

            // Cập nhật số lượng trên bộ lọc
            lblCntTmc.Text = counts[Mep3DSystem.CableTray].ToString();
            lblCntConduit.Text = counts[Mep3DSystem.ElectricalConduit].ToString();
            lblCntElecEquip.Text = counts[Mep3DSystem.ElectricalEquipment].ToString();
            lblCntElecAcc.Text = counts[Mep3DSystem.ElectricalAccessory].ToString();
            lblCntDuct.Text = counts[Mep3DSystem.HvacDuct].ToString();
            lblCntHvacPipe.Text = counts[Mep3DSystem.HvacPipe].ToString();
            lblCntFire.Text = counts[Mep3DSystem.FireProtection].ToString();
            lblCntSupply.Text = counts[Mep3DSystem.PlumbingSupply].ToString();
            lblCntDrain.Text = counts[Mep3DSystem.PlumbingDrain].ToString();

            int clashCount = _scene.Clashes != null ? _scene.Clashes.Count : 0;
            txtClashHeader.Text = string.Format("⚠️ VA CHẠM 3D ({0})", clashCount);
            lstClashes.ItemsSource = _scene.Clashes;

            txtWindowHeader.Text = "NTT 3D MEP STUDIO — " + (string.IsNullOrEmpty(_scene.DrawingName) ? "Bản vẽ hiện hành" : _scene.DrawingName);
            txtSceneSummary.Text = string.Format(CultureInfo.InvariantCulture,
                "{0} đối tượng MEP • {1} nét nền 2D • {2} va chạm • Trần +{3:0.00}m",
                _scene.Items.Count, _scene.ArchLines.Count, clashCount, _settings.CeilingHeightMm / 1000.0);

            pnlEmptyNotice.Visibility = (_scene.Items.Count == 0 && _scene.ArchLines.Count == 0) ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

            // Gắn các group đang bật vào worldGroup
            ApplyVisibilityFilters();

            if (fitCamera) FitCameraToScene(true);

            txtStatusBar.Text = string.Format(CultureInfo.InvariantCulture,
                "Đã dựng xong {0} đối tượng 3D ({1} va chạm phát hiện). Lúc {2:HH:mm:ss}.",
                _scene.Items.Count, clashCount, DateTime.Now);
        }

        private void ApplyVisibilityFilters()
        {
            if (!_isUiReady || _scene == null) return;

            while (worldGroup.Children.Count > 4)
            {
                worldGroup.Children.RemoveAt(worldGroup.Children.Count - 1);
            }

            if (_gridGroup != null) worldGroup.Children.Add(_gridGroup);
            if (_archGroup != null && chkShowArch.IsChecked == true) worldGroup.Children.Add(_archGroup);

            AddGroupIfChecked(Mep3DSystem.CableTray, chkSysTmc);
            AddGroupIfChecked(Mep3DSystem.ElectricalConduit, chkSysConduit);
            AddGroupIfChecked(Mep3DSystem.ElectricalEquipment, chkSysElecEquip);
            AddGroupIfChecked(Mep3DSystem.ElectricalAccessory, chkSysElecAcc);
            AddGroupIfChecked(Mep3DSystem.HvacDuct, chkSysDuct);
            AddGroupIfChecked(Mep3DSystem.HvacPipe, chkSysHvacPipe);
            AddGroupIfChecked(Mep3DSystem.FireProtection, chkSysFire);
            AddGroupIfChecked(Mep3DSystem.PlumbingSupply, chkSysSupply);
            AddGroupIfChecked(Mep3DSystem.PlumbingDrain, chkSysDrain);

            if (_clashGroup != null && chkShowClashes.IsChecked == true) worldGroup.Children.Add(_clashGroup);
            if (_ceilingGroup != null && chkShowCeiling.IsChecked == true) worldGroup.Children.Add(_ceilingGroup);
        }

        private void AddGroupIfChecked(Mep3DSystem sys, CheckBox chk)
        {
            Model3DGroup grp;
            if (chk != null && chk.IsChecked == true && _systemGroups.TryGetValue(sys, out grp))
            {
                worldGroup.Children.Add(grp);
            }
        }

        #endregion

        #region Bộ sinh lưới 3D tối ưu (TMC chữ U/Thang, Ống tròn mượt, Ống gió, Nền 2D, Va chạm)

        private MeshGeometry3D BuildItemMesh(Mep3DItem it)
        {
            MeshGeometry3D mesh = new MeshGeometry3D();
            double ox = _scene.OriginX;
            double oy = _scene.OriginY;

            if (it.PathPoints != null && it.PathPoints.Count >= 2)
            {
                if (it.Shape == Mep3DShapeType.RoundPipe)
                {
                    double r = Math.Max(0.012, (it.DiameterMm * 0.5) * ScaleM);
                    int sides = it.DiameterMm >= 50.0 ? 12 : 8;
                    for (int i = 0; i < it.PathPoints.Count - 1; i++)
                    {
                        Point3D a = ToScenePt(it.PathPoints[i], ox, oy);
                        Point3D b = ToScenePt(it.PathPoints[i + 1], ox, oy);
                        if ((b - a).Length < 0.004) continue;
                        AddCylinderBetween(mesh, a, b, r, sides);
                        if (i > 0) AddOctaJoint(mesh, a, r * 1.06);
                    }
                }
                else if (it.Shape == Mep3DShapeType.RectChannel)
                {
                    double w = Math.Max(0.05, it.WidthMm * ScaleM);
                    double h = Math.Max(0.04, it.HeightMm * ScaleM);
                    double wallT = Math.Min(0.016, Math.Max(0.008, w * 0.06));
                    for (int i = 0; i < it.PathPoints.Count - 1; i++)
                    {
                        Point3D a = ToScenePt(it.PathPoints[i], ox, oy);
                        Point3D b = ToScenePt(it.PathPoints[i + 1], ox, oy);
                        Vector3D v = b - a;
                        double len = v.Length;
                        if (len < 0.01) continue;
                        Vector3D dir = v / len;
                        Vector3D side = new Vector3D(-dir.Y, dir.X, 0.0);
                        if (side.Length < 1e-6) side = new Vector3D(1, 0, 0);
                        side.Normalize();

                        // Thành trái & Thành phải của Máng / Thang cáp + mép gấp C-flange LOD300
                        Point3D leftA = a + side * (w * 0.5 - wallT * 0.5);
                        Point3D leftB = b + side * (w * 0.5 - wallT * 0.5);
                        Point3D rightA = a - side * (w * 0.5 - wallT * 0.5);
                        Point3D rightB = b - side * (w * 0.5 - wallT * 0.5);
                        AddSegmentPrism(mesh, leftA, leftB, side, wallT, h);
                        AddSegmentPrism(mesh, rightA, rightB, side, wallT, h);
                        // Mép gấp C-flange trên đỉnh thành máng
                        double flangeW = Math.Min(0.024, w * 0.12);
                        AddSegmentPrism(mesh, leftA - side * (flangeW * 0.4) + new Vector3D(0, 0, h - wallT),
                                              leftB - side * (flangeW * 0.4) + new Vector3D(0, 0, h - wallT), side, flangeW, wallT);
                        AddSegmentPrism(mesh, rightA + side * (flangeW * 0.4) + new Vector3D(0, 0, h - wallT),
                                              rightB + side * (flangeW * 0.4) + new Vector3D(0, 0, h - wallT), side, flangeW, wallT);

                        if (it.IsLadder)
                        {
                            // Bậc thang ngang đều mỗi 250mm
                            double step = 0.25;
                            int rungs = Math.Max(1, (int)(len / step));
                            for (int rIdx = 0; rIdx <= rungs; rIdx++)
                            {
                                double dist = (rIdx + 0.5) * (len / (rungs + 1));
                                Point3D rc = a + dir * dist;
                                AddSegmentPrism(mesh, rc - side * (w * 0.48), rc + side * (w * 0.48), dir, 0.025, 0.022);
                            }
                        }
                        else
                        {
                            // Đáy máng liền (Khay cáp / Máng cáp Trunking)
                            AddSegmentPrism(mesh, a, b, side, w, wallT);
                        }
                    }
                }
                else
                {
                    // Ống gió vuông / chữ nhật (RectBox dọc theo PathPoints)
                    double w = Math.Max(0.08, it.WidthMm * ScaleM);
                    double h = Math.Max(0.06, it.HeightMm * ScaleM);
                    for (int i = 0; i < it.PathPoints.Count - 1; i++)
                    {
                        Point3D a = ToScenePt(it.PathPoints[i], ox, oy);
                        Point3D b = ToScenePt(it.PathPoints[i + 1], ox, oy);
                        Vector3D v = b - a;
                        double len = v.Length;
                        if (len < 0.01) continue;
                        Vector3D dir = v / len;
                        Vector3D side = new Vector3D(-dir.Y, dir.X, 0.0);
                        if (side.Length < 1e-6) side = new Vector3D(1, 0, 0);
                        side.Normalize();
                        AddSegmentPrism(mesh, a, b, side, w, h);
                    }
                }
            }
            else if (it.Center != null)
            {
                Point3D c = ToScenePt(it.Center, ox, oy);
                double h = Math.Max(0.03, it.HeightMm * ScaleM);
                if (it.Shape == Mep3DShapeType.Cylinder)
                {
                    double r = Math.Max(0.006, (it.DiameterMm * 0.5) * ScaleM);
                    AddCylinderBetween(mesh, c, new Point3D(c.X, c.Y, c.Z + h), r, 12);
                }
                else
                {
                    double sx = Math.Max(0.05, it.WidthMm * ScaleM);
                    double sy = Math.Max(0.05, (it.DiameterMm > 10.0 ? it.DiameterMm : it.WidthMm) * ScaleM);
                    AddAxisBox(mesh, c.X - sx * 0.5, c.Y - sy * 0.5, c.Z, sx, sy, h);
                }
            }

            mesh.Freeze();
            return mesh;
        }

        private void BuildFloorGridMesh(Model3DGroup grp)
        {
            double spanX = Math.Max(8.0, (_scene.MaxX - _scene.MinX) * ScaleM);
            double spanY = Math.Max(8.0, (_scene.MaxY - _scene.MinY) * ScaleM);
            double half = Math.Max(spanX, spanY) * 0.72;
            double step = half > 30.0 ? 5.0 : (half > 12.0 ? 2.0 : 1.0);
            double lineW = Math.Max(0.012, half * 0.0014);

            MeshGeometry3D gridMesh = new MeshGeometry3D();
            double start = -Math.Ceiling(half / step) * step;
            double end = -start;

            for (double x = start; x <= end + 1e-4; x += step)
            {
                AddFlatRibbon(gridMesh, new Point3D(x, start, -0.015), new Point3D(x, end, -0.015), lineW);
            }
            for (double y = start; y <= end + 1e-4; y += step)
            {
                AddFlatRibbon(gridMesh, new Point3D(start, y, -0.015), new Point3D(end, y, -0.015), lineW);
            }
            gridMesh.Freeze();

            DiffuseMaterial mat = new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(110, 51, 65, 85)));
            mat.Freeze();
            GeometryModel3D gm = new GeometryModel3D(gridMesh, mat);
            gm.BackMaterial = mat;
            grp.Children.Add(gm);
        }

        private void BuildArch2DMesh(Model3DGroup grp)
        {
            if (_scene.ArchLines == null || _scene.ArchLines.Count == 0) return;

            double ox = _scene.OriginX;
            double oy = _scene.OriginY;
            double span = Math.Max(8.0, Math.Max(_scene.MaxX - _scene.MinX, _scene.MaxY - _scene.MinY) * ScaleM);
            double ribbonW = Math.Max(0.025, Math.Min(0.09, span * 0.0022));

            MeshGeometry3D mesh = new MeshGeometry3D();
            for (int i = 0; i < _scene.ArchLines.Count; i++)
            {
                Mep3DSegment seg = _scene.ArchLines[i];
                Point3D a = new Point3D((seg.Start.X - ox) * ScaleM, (seg.Start.Y - oy) * ScaleM, 0.002);
                Point3D b = new Point3D((seg.End.X - ox) * ScaleM, (seg.End.Y - oy) * ScaleM, 0.002);
                AddFlatRibbon(mesh, a, b, ribbonW);
            }
            mesh.Freeze();

            DiffuseMaterial mat = new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(200, 100, 116, 139)));
            mat.Freeze();
            GeometryModel3D gm = new GeometryModel3D(mesh, mat);
            gm.BackMaterial = mat;
            grp.Children.Add(gm);
        }

        private void BuildCeilingPlaneMesh(Model3DGroup grp)
        {
            double spanX = Math.Max(8.0, (_scene.MaxX - _scene.MinX) * ScaleM);
            double spanY = Math.Max(8.0, (_scene.MaxY - _scene.MinY) * ScaleM);
            double halfX = spanX * 0.6;
            double halfY = spanY * 0.6;
            double z = _settings.CeilingHeightMm * ScaleM;

            MeshGeometry3D mesh = new MeshGeometry3D();
            mesh.Positions.Add(new Point3D(-halfX, -halfY, z));
            mesh.Positions.Add(new Point3D(halfX, -halfY, z));
            mesh.Positions.Add(new Point3D(halfX, halfY, z));
            mesh.Positions.Add(new Point3D(-halfX, halfY, z));
            mesh.TriangleIndices.Add(0); mesh.TriangleIndices.Add(1); mesh.TriangleIndices.Add(2);
            mesh.TriangleIndices.Add(0); mesh.TriangleIndices.Add(2); mesh.TriangleIndices.Add(3);
            mesh.Freeze();

            DiffuseMaterial mat = new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(26, 56, 189, 248)));
            mat.Freeze();
            GeometryModel3D gm = new GeometryModel3D(mesh, mat);
            gm.BackMaterial = mat;
            grp.Children.Add(gm);
        }

        private void BuildClashMarkers(Model3DGroup grp)
        {
            if (_scene.Clashes == null || _scene.Clashes.Count == 0) return;
            double ox = _scene.OriginX;
            double oy = _scene.OriginY;

            MeshGeometry3D mesh = new MeshGeometry3D();
            for (int i = 0; i < _scene.Clashes.Count; i++)
            {
                Mep3DClash c = _scene.Clashes[i];
                if (c.Location == null) continue;
                Point3D p = ToScenePt(c.Location, ox, oy);
                AddOctaJoint(mesh, p, 0.16);
            }
            mesh.Freeze();

            MaterialGroup mg = new MaterialGroup();
            mg.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(225, 255, 45, 45))));
            mg.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(140, 255, 30, 30))));
            mg.Freeze();

            GeometryModel3D gm = new GeometryModel3D(mesh, mg);
            gm.BackMaterial = mg;
            grp.Children.Add(gm);
        }

        private static Point3D ToScenePt(Mep3DPoint p, double ox, double oy)
        {
            return new Point3D((p.X - ox) * ScaleM, (p.Y - oy) * ScaleM, p.Z * ScaleM);
        }

        private static void AddSegmentPrism(MeshGeometry3D mesh, Point3D a, Point3D b, Vector3D sideUnit, double width, double height)
        {
            Vector3D hs = sideUnit * (width * 0.5);
            Vector3D up = new Vector3D(0, 0, height);

            Point3D p0 = a - hs;
            Point3D p1 = a + hs;
            Point3D p2 = b + hs;
            Point3D p3 = b - hs;

            Point3D p4 = p0 + up;
            Point3D p5 = p1 + up;
            Point3D p6 = p2 + up;
            Point3D p7 = p3 + up;

            AddQuad(mesh, p0, p3, p2, p1); // bottom
            AddQuad(mesh, p4, p5, p6, p7); // top
            AddQuad(mesh, p0, p1, p5, p4); // start cap
            AddQuad(mesh, p2, p3, p7, p6); // end cap
            AddQuad(mesh, p1, p2, p6, p5); // left
            AddQuad(mesh, p3, p0, p4, p7); // right
        }

        private static void AddAxisBox(MeshGeometry3D mesh, double x, double y, double z, double sx, double sy, double sz)
        {
            Point3D p0 = new Point3D(x, y, z);
            Point3D p1 = new Point3D(x + sx, y, z);
            Point3D p2 = new Point3D(x + sx, y + sy, z);
            Point3D p3 = new Point3D(x, y + sy, z);
            Point3D p4 = new Point3D(x, y, z + sz);
            Point3D p5 = new Point3D(x + sx, y, z + sz);
            Point3D p6 = new Point3D(x + sx, y + sy, z + sz);
            Point3D p7 = new Point3D(x, y + sy, z + sz);

            AddQuad(mesh, p0, p3, p2, p1);
            AddQuad(mesh, p4, p5, p6, p7);
            AddQuad(mesh, p0, p1, p5, p4);
            AddQuad(mesh, p1, p2, p6, p5);
            AddQuad(mesh, p2, p3, p7, p6);
            AddQuad(mesh, p3, p0, p4, p7);
        }

        private static void AddCylinderBetween(MeshGeometry3D mesh, Point3D a, Point3D b, double radius, int sides)
        {
            Vector3D axis = b - a;
            double len = axis.Length;
            if (len < 1e-5) return;
            axis /= len;

            Vector3D refVec = Math.Abs(axis.Z) < 0.9 ? new Vector3D(0, 0, 1) : new Vector3D(1, 0, 0);
            Vector3D u = Vector3D.CrossProduct(axis, refVec);
            u.Normalize();
            Vector3D v = Vector3D.CrossProduct(axis, u);
            v.Normalize();

            int baseIdx = mesh.Positions.Count;
            for (int i = 0; i < sides; i++)
            {
                double ang = 2.0 * Math.PI * i / sides;
                Vector3D off = (u * Math.Cos(ang) + v * Math.Sin(ang)) * radius;
                mesh.Positions.Add(a + off);
                mesh.Positions.Add(b + off);
            }

            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                int a0 = baseIdx + i * 2;
                int b0 = baseIdx + i * 2 + 1;
                int a1 = baseIdx + next * 2;
                int b1 = baseIdx + next * 2 + 1;

                mesh.TriangleIndices.Add(a0); mesh.TriangleIndices.Add(a1); mesh.TriangleIndices.Add(b1);
                mesh.TriangleIndices.Add(a0); mesh.TriangleIndices.Add(b1); mesh.TriangleIndices.Add(b0);
            }
        }

        private static void AddOctaJoint(MeshGeometry3D mesh, Point3D c, double r)
        {
            int idx = mesh.Positions.Count;
            mesh.Positions.Add(new Point3D(c.X + r, c.Y, c.Z));
            mesh.Positions.Add(new Point3D(c.X - r, c.Y, c.Z));
            mesh.Positions.Add(new Point3D(c.X, c.Y + r, c.Z));
            mesh.Positions.Add(new Point3D(c.X, c.Y - r, c.Z));
            mesh.Positions.Add(new Point3D(c.X, c.Y, c.Z + r));
            mesh.Positions.Add(new Point3D(c.X, c.Y, c.Z - r));

            int[] tris = new int[]
            {
                0,2,4, 2,1,4, 1,3,4, 3,0,4,
                2,0,5, 1,2,5, 3,1,5, 0,3,5
            };
            for (int i = 0; i < tris.Length; i++) mesh.TriangleIndices.Add(idx + tris[i]);
        }

        private static void AddFlatRibbon(MeshGeometry3D mesh, Point3D a, Point3D b, double width)
        {
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-4) return;
            double nx = (-dy / len) * (width * 0.5);
            double ny = (dx / len) * (width * 0.5);

            AddQuad(mesh,
                new Point3D(a.X - nx, a.Y - ny, a.Z),
                new Point3D(a.X + nx, a.Y + ny, a.Z),
                new Point3D(b.X + nx, b.Y + ny, b.Z),
                new Point3D(b.X - nx, b.Y - ny, b.Z));
        }

        private static void AddQuad(MeshGeometry3D mesh, Point3D p0, Point3D p1, Point3D p2, Point3D p3)
        {
            int idx = mesh.Positions.Count;
            mesh.Positions.Add(p0);
            mesh.Positions.Add(p1);
            mesh.Positions.Add(p2);
            mesh.Positions.Add(p3);

            mesh.TriangleIndices.Add(idx); mesh.TriangleIndices.Add(idx + 1); mesh.TriangleIndices.Add(idx + 2);
            mesh.TriangleIndices.Add(idx); mesh.TriangleIndices.Add(idx + 2); mesh.TriangleIndices.Add(idx + 3);
        }

        private static Media3DMaterial CreateItemMaterial(Color col, bool xray)
        {
            return CreateItemMaterialEx(col, xray, false);
        }

        private static Media3DMaterial CreateItemMaterialEx(Color col, bool xray, bool isEmissive)
        {
            byte alpha = xray ? (byte)95 : (byte)255;
            Color c = Color.FromArgb(alpha, col.R, col.G, col.B);
            MaterialGroup mg = new MaterialGroup();
            mg.Children.Add(new DiffuseMaterial(new SolidColorBrush(c)));
            if (isEmissive && !xray)
            {
                mg.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(200, col.R, col.G, col.B))));
            }
            else if (!xray)
            {
                mg.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 42.0));
            }
            mg.Freeze();
            return mg;
        }

        private static Media3DMaterial CreateHighlightMaterial()
        {
            MaterialGroup mg = new MaterialGroup();
            mg.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(255, 255, 255))));
            mg.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(0, 229, 255))));
            mg.Freeze();
            return mg;
        }

        private static Color ParseColorHex(string hex, string fallbackHex)
        {
            string s = string.IsNullOrWhiteSpace(hex) ? fallbackHex : hex;
            try
            {
                return (Color)ColorConverter.ConvertFromString(s);
            }
            catch
            {
                return Color.FromRgb(0, 229, 255);
            }
        }

        #endregion

        #region Camera Orbit 360° / Pan / Zoom & HitTest chọn đối tượng 3D

        private void UpdateCamera()
        {
            double cp = Math.Cos(_camPitchRad);
            double sp = Math.Sin(_camPitchRad);
            double cy = Math.Cos(_camYawRad);
            double sy = Math.Sin(_camYawRad);

            double x = _camTarget.X + _camDistance * cp * cy;
            double y = _camTarget.Y + _camDistance * cp * sy;
            double z = _camTarget.Z + _camDistance * sp;

            mainCamera.Position = new Point3D(x, y, z);
            Vector3D look = _camTarget - mainCamera.Position;
            mainCamera.LookDirection = look;

            // Khi nhìn thẳng từ trên xuống (Top), dùng UpDirection=(0,1,0) để tránh gimbal lock
            if (Math.Abs(sp) > 0.985)
                mainCamera.UpDirection = new Vector3D(0, 1, 0);
            else
                mainCamera.UpDirection = new Vector3D(0, 0, 1);

            txtCameraInfo.Text = string.Format(CultureInfo.InvariantCulture,
                "Dist {0:0.0}m • Yaw {1:0}° • Pitch {2:0}°",
                _camDistance, (_camYawRad * 180.0 / Math.PI) % 360.0, _camPitchRad * 180.0 / Math.PI);
        }

        private void FitCameraToScene(bool iso)
        {
            double spanX = _scene != null ? Math.Max(4.0, (_scene.MaxX - _scene.MinX) * ScaleM) : 10.0;
            double spanY = _scene != null ? Math.Max(4.0, (_scene.MaxY - _scene.MinY) * ScaleM) : 10.0;
            double avgZ = _scene != null ? Math.Max(1.5, ((_scene.MinZ + _scene.MaxZ) * 0.5) * ScaleM) : 2.5;
            double span = Math.Max(spanX, spanY);

            _camTarget = new Point3D(0, 0, avgZ);
            _camDistance = Math.Max(4.5, span * 1.15);
            if (iso)
            {
                _camYawRad = -Math.PI * 0.25;
                _camPitchRad = 0.52;
            }
            UpdateCamera();
        }

        private void Viewport_MouseDown(object sender, MouseButtonEventArgs e)
        {
            UIElement el = sender as UIElement;
            if (el == null) return;
            _mouseDownPos = e.GetPosition(el);
            _lastMousePos = _mouseDownPos;
            _hasMoved = false;
            _isDragging = true;
            _isPanning = (e.ChangedButton == MouseButton.Middle) ||
                         (Keyboard.Modifiers == ModifierKeys.Shift && e.ChangedButton == MouseButton.Left);
            el.CaptureMouse();
        }

        private void Viewport_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDragging) return;
            UIElement el = sender as UIElement;
            if (el == null) return;
            Point cur = e.GetPosition(el);
            double dx = cur.X - _lastMousePos.X;
            double dy = cur.Y - _lastMousePos.Y;
            _lastMousePos = cur;

            if (Math.Abs(cur.X - _mouseDownPos.X) > 4.0 || Math.Abs(cur.Y - _mouseDownPos.Y) > 4.0)
                _hasMoved = true;

            if (_isPanning)
            {
                Vector3D look = mainCamera.LookDirection;
                look.Normalize();
                Vector3D right = Vector3D.CrossProduct(look, mainCamera.UpDirection);
                if (right.Length < 1e-6) right = new Vector3D(1, 0, 0);
                right.Normalize();
                Vector3D up = Vector3D.CrossProduct(right, look);
                up.Normalize();

                double panScale = _camDistance * 0.0014;
                _camTarget = _camTarget - right * (dx * panScale) + up * (dy * panScale);
                UpdateCamera();
            }
            else
            {
                _camYawRad -= dx * 0.0085;
                _camPitchRad += dy * 0.0085;
                if (_camPitchRad > 1.54) _camPitchRad = 1.54;
                if (_camPitchRad < -1.45) _camPitchRad = -1.45;
                UpdateCamera();
            }
        }

        private void Viewport_MouseUp(object sender, MouseButtonEventArgs e)
        {
            UIElement el = sender as UIElement;
            if (el != null && el.IsMouseCaptured) el.ReleaseMouseCapture();

            bool wasQuickLeftClick = _isDragging && !_hasMoved && e.ChangedButton == MouseButton.Left;
            _isDragging = false;
            _isPanning = false;

            if (wasQuickLeftClick)
            {
                Point pt = e.GetPosition(viewport3D);
                PickObjectAt(pt);
            }
        }

        private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            double factor = e.Delta > 0 ? 0.86 : 1.16;
            _camDistance = Math.Max(0.8, Math.Min(600.0, _camDistance * factor));
            UpdateCamera();
        }

        private void PickObjectAt(Point pt)
        {
            GeometryModel3D hitModel = null;
            VisualTreeHelper.HitTest(viewport3D, null, delegate (HitTestResult result)
            {
                RayMeshGeometry3DHitTestResult rayHit = result as RayMeshGeometry3DHitTestResult;
                if (rayHit != null)
                {
                    GeometryModel3D gm = rayHit.ModelHit as GeometryModel3D;
                    if (gm != null && _modelToItem.ContainsKey(gm))
                    {
                        hitModel = gm;
                        return HitTestResultBehavior.Stop;
                    }
                }
                return HitTestResultBehavior.Continue;
            }, new PointHitTestParameters(pt));

            ClearSelectedHighlight();
            if (hitModel != null && _modelToItem.ContainsKey(hitModel))
            {
                Mep3DItem item = _modelToItem[hitModel];
                _selectedModel = hitModel;
                _selectedItem = item;
                Media3DMaterial hi = CreateHighlightMaterial();
                hitModel.Material = hi;
                hitModel.BackMaterial = hi;
                UpdateInspectorUi(item);
                txtStatusBar.Text = string.Format("Đã chọn: {0} ({1}, {2}) — Handle {3}",
                    item.SubType, item.SizeSummary, item.ElevationDisplay, item.EntityHandle);
            }
            else
            {
                _selectedItem = null;
                UpdateInspectorUi(null);
            }
        }

        private void ClearSelectedHighlight()
        {
            if (_selectedModel != null && _originalMaterials.ContainsKey(_selectedModel))
            {
                Media3DMaterial orig = _originalMaterials[_selectedModel];
                _selectedModel.Material = orig;
                _selectedModel.BackMaterial = orig;
            }
            _selectedModel = null;
        }

        private void UpdateInspectorUi(Mep3DItem it)
        {
            if (it == null)
            {
                txtSelTitle.Text = "Chưa chọn đối tượng 3D";
                txtSelSystem.Text = "Click vào bất kỳ ống/máng nào trong khung 3D để xem chi tiết & đồng bộ về CAD.";
                txtSelSize.Text = "-";
                txtSelElev.Text = "-";
                txtSelLen.Text = "-";
                txtSelLayer.Text = "-";
                txtSelHandle.Text = "-";
                txtEditElev.Text = "+3.20m";
                txtEditElev.IsEnabled = false;
                btnApplyElev.IsEnabled = false;
                btnZoomCadEntity.IsEnabled = false;
                return;
            }

            txtSelTitle.Text = string.IsNullOrEmpty(it.SubType) ? it.SystemDisplayName : it.SubType;
            txtSelSystem.Text = it.SystemDisplayName + (it.HasExplicitElevation ? " (Đã có XData cao độ)" : " (Cao độ mặc định hệ)");
            txtSelSize.Text = it.SizeSummary;
            txtSelElev.Text = it.ElevationDisplay;
            txtSelLen.Text = it.LengthDisplay;
            txtSelLayer.Text = string.IsNullOrEmpty(it.LayerName) ? "-" : it.LayerName;
            txtSelHandle.Text = string.IsNullOrEmpty(it.EntityHandle) ? "-" : it.EntityHandle;
            txtEditElev.Text = it.ElevationDisplay;
            txtEditElev.IsEnabled = !string.IsNullOrEmpty(it.EntityHandle);
            btnApplyElev.IsEnabled = !string.IsNullOrEmpty(it.EntityHandle);
            btnZoomCadEntity.IsEnabled = !string.IsNullOrEmpty(it.EntityHandle);
        }

        #endregion

        #region Sự kiện Toolbar, Bộ lọc, Va chạm & Đồng bộ 2 chiều CAD

        private void BtnRefreshAll_Click(object sender, RoutedEventArgs e)
        {
            LoadFromActiveCad(null);
        }

        private void BtnScanSelection_Click(object sender, RoutedEventArgs e)
        {
            Document doc = Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                txtStatusBar.Text = "Không có bản vẽ AutoCAD nào đang mở.";
                return;
            }

            try
            {
                this.Topmost = false;
                try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch { }

                Editor ed = doc.Editor;
                PromptSelectionOptions pso = new PromptSelectionOptions();
                pso.MessageForAdding = "\n[NTT 3D] Quét chọn khu vực / các đối tượng MEP muốn dựng 3D: ";
                PromptSelectionResult psr = ed.GetSelection(pso);
                if (psr.Status == PromptStatus.OK && psr.Value != null && psr.Value.Count > 0)
                {
                    List<ObjectId> ids = new List<ObjectId>(psr.Value.GetObjectIds());
                    LoadFromActiveCad(ids);
                }
                else
                {
                    txtStatusBar.Text = "Đã hủy quét vùng chọn.";
                }
                this.Activate();
            }
            catch (Exception ex)
            {
                txtStatusBar.Text = "Lỗi chọn vùng CAD: " + ex.Message;
            }
        }

        private void BtnOpenWebGL_Click(object sender, RoutedEventArgs e)
        {
            if (_scene == null)
            {
                txtStatusBar.Text = "Chưa có dữ liệu 3D để xuất WebGL.";
                return;
            }
            string path = Mep3DWebExportService.ExportAndOpenWebGL(_scene);
            if (!string.IsNullOrEmpty(path))
            {
                txtStatusBar.Text = "Đã xuất & mở trình duyệt WebGL 3D (Three.js): " + path;
            }
        }

        private void BtnViewIso_Click(object sender, RoutedEventArgs e)
        {
            _camYawRad = -Math.PI * 0.25;
            _camPitchRad = 0.52;
            UpdateCamera();
        }

        private void BtnViewTop_Click(object sender, RoutedEventArgs e)
        {
            _camYawRad = -Math.PI * 0.5;
            _camPitchRad = 1.54;
            UpdateCamera();
        }

        private void BtnViewFront_Click(object sender, RoutedEventArgs e)
        {
            _camYawRad = -Math.PI * 0.5;
            _camPitchRad = 0.08;
            UpdateCamera();
        }

        private void BtnViewRight_Click(object sender, RoutedEventArgs e)
        {
            _camYawRad = 0.0;
            _camPitchRad = 0.08;
            UpdateCamera();
        }

        private void BtnViewFit_Click(object sender, RoutedEventArgs e)
        {
            FitCameraToScene(false);
        }

        private void BtnToggleXray_Click(object sender, RoutedEventArgs e)
        {
            _isXray = !_isXray;
            btnToggleXray.Background = _isXray
                ? new SolidColorBrush(Color.FromRgb(0, 229, 255))
                : new SolidColorBrush(Color.FromRgb(30, 36, 51));
            btnToggleXray.Foreground = _isXray
                ? new SolidColorBrush(Color.FromRgb(18, 22, 31))
                : new SolidColorBrush(Color.FromRgb(248, 250, 252));

            if (_scene != null) RebuildFull3DScene(false);
        }

        private void OnFilterChanged(object sender, RoutedEventArgs e)
        {
            ApplyVisibilityFilters();
        }

        private void BtnRecalcClash_Click(object sender, RoutedEventArgs e)
        {
            if (_scene == null) return;
            ReadQuickSettingsFromUi();
            _scene.Settings = _settings;

            Mep3DSceneData cur = _scene;
            txtStatusBar.Text = "Đang tính lại va chạm 3D & mặt trần...";
            Task.Run(delegate ()
            {
                List<Mep3DClash> clashes = Mep3DExtractorService.DetectClashes(cur);
                cur.Clashes = clashes;
                this.Dispatcher.BeginInvoke(new Action(delegate ()
                {
                    if (_scene != cur) return;
                    RebuildFull3DScene(false);
                }));
            });
        }

        private void LstClashes_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            Mep3DClash clash = lstClashes.SelectedItem as Mep3DClash;
            _selectedClash = clash;
            if (clash == null || clash.Location == null || _scene == null)
            {
                pnlClashDetail.Visibility = System.Windows.Visibility.Collapsed;
                return;
            }

            pnlClashDetail.Visibility = System.Windows.Visibility.Visible;
            txtClashDetailDesc.Text = string.Format(CultureInfo.InvariantCulture,
                "{0}\n• Đối tượng A: {1} (Handle {2})\n• Đối tượng B: {3} (Handle {4})\n• Độ giao cắt: ~{5:0} mm tại {6}",
                clash.SystemPair, clash.LabelA, clash.HandleA, clash.LabelB, clash.HandleB, clash.OverlapMm, clash.LocationText);

            // Bay Camera 3D thẳng tới điểm va chạm!
            Point3D p = ToScenePt(clash.Location, _scene.OriginX, _scene.OriginY);
            _camTarget = p;
            _camDistance = 3.2;
            _camPitchRad = 0.48;
            UpdateCamera();
            txtStatusBar.Text = "Camera đã bay tới Va chạm #" + clash.Index + " — " + clash.SystemPair;
        }

        private void BtnApplyElev_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedItem == null || string.IsNullOrEmpty(_selectedItem.EntityHandle)) return;

            double newElMm;
            if (!Mep3DExtractorService.TryParseElevationMm(txtEditElev.Text, out newElMm))
            {
                MessageBox.Show("Định dạng cao độ chưa hợp lệ. Ví dụ hợp lệ: +3.20m, 3.45, +2850mm.",
                    "NTT 3D MEP", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string msg;
            if (Mep3DExtractorService.UpdateEntityElevationInCad(_selectedItem.EntityHandle, newElMm, out msg))
            {
                // Cập nhật nóng ngay lập tức trên 3D & tính lại va chạm
                double deltaZ = newElMm - _selectedItem.ElevationMm;
                _selectedItem.ElevationMm = newElMm;
                _selectedItem.ElevationText = Mep3DExtractorService.FormatElevationText(newElMm);
                _selectedItem.HasExplicitElevation = true;
                if (_selectedItem.PathPoints != null)
                {
                    for (int i = 0; i < _selectedItem.PathPoints.Count; i++)
                        _selectedItem.PathPoints[i].Z = newElMm;
                }
                if (_selectedItem.Center != null)
                {
                    _selectedItem.Center.Z += deltaZ;
                }
                _selectedItem.MinZ += deltaZ;
                _selectedItem.MaxZ += deltaZ;

                string keepId = _selectedItem.Id;
                _scene.Clashes = Mep3DExtractorService.DetectClashes(_scene);
                RebuildFull3DScene(false);

                // Chọn lại đúng đối tượng vừa sửa
                GeometryModel3D gm;
                if (_idToModel.TryGetValue(keepId, out gm))
                {
                    _selectedModel = gm;
                    _selectedItem = _modelToItem[gm];
                    Media3DMaterial hi = CreateHighlightMaterial();
                    gm.Material = hi;
                    gm.BackMaterial = hi;
                    UpdateInspectorUi(_selectedItem);
                }

                txtStatusBar.Text = "✅ " + msg;
            }
            else
            {
                txtStatusBar.Text = "❌ " + msg;
            }
        }

        private void BtnZoomCadEntity_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedItem == null || string.IsNullOrEmpty(_selectedItem.EntityHandle)) return;
            if (Mep3DExtractorService.ZoomToEntityByHandle(_selectedItem.EntityHandle))
            {
                txtStatusBar.Text = "Đã Zoom & Chọn đối tượng Handle " + _selectedItem.EntityHandle + " trên AutoCAD.";
            }
            else
            {
                txtStatusBar.Text = "Không tìm thấy đối tượng trên bản vẽ AutoCAD hiện tại.";
            }
        }

        private void BtnZoomCadClash_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedClash == null || _selectedClash.Location == null) return;
            if (Mep3DExtractorService.ZoomToPointInCad(_selectedClash.Location.X, _selectedClash.Location.Y, 900.0))
            {
                txtStatusBar.Text = "Đã Zoom AutoCAD tới đúng điểm Va chạm #" + _selectedClash.Index + ".";
            }
        }

        #endregion
    }
}
