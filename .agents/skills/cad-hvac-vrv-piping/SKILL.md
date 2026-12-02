---
name: cad-hvac-vrv-piping
description: Quy chuẩn kỹ thuật & bẫy API AutoCAD cho phân hệ ống đồng VRV Daikin (HvacService.cs, GasTrunkDragService.cs, GasGuideClusterDialog.cs): LWPOLYLINE liền mạch + 1 nhãn Text/đoạn, khóa chết tim PL nhánh gốc (lùi bộ chia 500mm + bo R=200mm), tự động nhận diện gốc Trục đứng, vẽ PL mồi bằng _.PLINE gốc + lệnh VG 2 chế độ, và kéo tuyến chính DTG (DrawJig 60 FPS + tự lật bộ chia + chống eDegenerateGeometry).
---

# Quy Chuẩn Kỹ Thuật Hệ Ống Đồng VRV Daikin (`TaiAiAddin`)

Áp dụng bắt buộc khi phát triển, bảo trì hoặc mở rộng tính năng ống đồng VRV trong `HvacService.cs`, `GasTrunkDragService.cs`, `GasGuideClusterDialog.cs`, `TaiAiPaletteControl.Hvac.cs` và `Commands.cs`.

---

## 1. Chuẩn Hình Học CAD & Ghi Chú Ống Đồng

1. **1 `LWPOLYLINE` liền mạch duy nhất / 1 đoạn hoặc 1 nhánh:**
   - Toàn bộ đoạn nhánh (từ cổng ra nhánh `NTT-BOCHIAGA` → `NODE_COPPER`) và mỗi đoạn trục chính giữa 2 bộ chia phải là **1 `LWPOLYLINE` nguyên khối** dùng `Bulge` (`sign * Math.Tan(turnAngle / 4.0)`) cho mọi cung bo. **Cấm** tách rời thành nhiều `Line` + `Arc`.
   - Gắn XData `NTT_HVAC_PIPE` (lưu công suất `kW`) lên mọi `LWPOLYLINE`.
2. **Đúng 1 nhãn `MText` duy nhất / 1 `LWPOLYLINE`:**
   - Đặt tại trung điểm đoạn thẳng dài nhất (`GetLongestStraightSegment`), định dạng gọn 8 cấp Daikin VRV (`Ø22.2/Ø9.5`).
   - Hướng chữ dễ đọc: ống ngang `0°` (offset lên trên), ống đứng `+90°` đọc từ dưới lên (offset sang trái). Nếu đoạn giữa 2 bộ chia ngắn (`< 3 × TextHeight`), tự tăng offset tránh đè block `NTT-BOCHIAGA`.
3. **Khóa chết 100% tim đường PL nhánh gốc (Zero `lateralShift`):**
   - **CẤM** dịch ngang đường PL nhánh của kỹ sư.
   - Chỉ dời bộ chia `NTT-BOCHIAGA` lùi về thượng nguồn **`500mm`** dọc `-uMain` (`refnetOutPt = projPt - uMain * 500.0`, `pIns = refnetOutPt - uMain * 452.671`).
   - Từ cổng nhánh `branchOutPt = refnetOutPt + perpDir * 122.834` kéo thẳng **`300mm`** rồi bo cung **`R = 200mm`** (tổng đúng `500mm`) nhập khít vào đúng tim PL nhánh gốc.
4. **RULE CỨNG BẮT BUỘC TOÀN HỆ THỐNG — Khoảng Cách Bộ Chia Gas (`MinRefnetToRefnetGapMm = 1000mm` / `MinRefnetToElbowGapMm = 500mm`):**
   - Áp dụng bắt buộc cho **MỌI thao tác vẽ & kéo** (`AutoRouteRefrigerantClusters`, lệnh `VG`, kéo dàn lạnh `ApplyPostMoveFcuFollow`, kéo bộ chia `ApplyPostMoveRefnetFollow`, và mọi tính năng HVAC viết sau này):
   - **Giữa 2 bộ chia `NTT-BOCHIAGA` liên tiếp trên cùng trục:** Đoạn ống thẳng từ đầu ra thẳng (`projPt`) của bộ chia trước đến đầu vào (`pIns`) của bộ chia sau **BẮT BUỘC $\ge 1000\text{ mm}$** (chuẩn thi công VRV Daikin + đủ khoảng đặt chữ `Ø.../Ø...`).
   - **Từ bộ chia đến góc cua 90° / Trục đứng:** Đoạn ống thẳng **BẮT BUỘC $\ge 500\text{ mm}$**.
   - **Kẹp cứng khi kéo:** Khi người dùng kéo dàn lạnh hoặc kéo bộ chia ép sát dưới giới hạn trên, bộ chia **tự động dừng kẹp cứng tại đúng mốc `1000mm` / `500mm`** (không bao giờ vi phạm), phần chênh lệch còn lại nhánh ống tự bẻ góc vuông bo cua vào đúng cổng dàn lạnh.
5. **Cấu trúc Block chuẩn (`Thư Viện\DHKK`):**
   - `NTT-BOCHIAGA.dwg`: Inlet `(0, 0)`, Straight Outlet `(452.671, 0)`, Branch Outlet `(452.671, ±122.834)`.
   - `NTT-TrucOngDong.dwg`: 5 Attribute (`TEN_TRUC`, `CONG_SUAT`, `ONG_HOI`, `ONG_LONG`, `TANG`), đặt trên layer AI `MEP_HVAC_AI_TRUC_DUNG` (ACI 4 Cyan).
   - Dàn lạnh VRV Daikin: cổng kết nối đọc từ `Polyline` trên layer `NODE_COPPER` qua `BlockTransform` (trả cả `portPt` và vector hướng ra `portOutDir`).
   - Layer đa cụm: `MEP_HVAC_ONG_DONG_GAS_CUM{N}` (nhận diện chung qua `IsGasPipeLayer(layer)` bắt đầu bằng `MEP_HVAC_ONG_DONG_GAS`).

---

## 2. Tự Động Nhận Diện Gốc Trục Đứng Bất Kể Hướng Vẽ PL

Trước khi tìm nhánh `junctions` và tính hướng `NTT-BOCHIAGA` trong `ExecuteRefrigerantFromPointLists`, luôn chạy `NormalizeRoutesToRiserOrigin`:
- Chỉ xét các tuyến gốc (2 đầu không nằm trên thân tuyến khác).
- Chấm điểm 2 đầu mút (`pts[0]` vs `pts[end]`):
  - Block Trục đứng / Dàn nóng (`TrucOngDong`, `DanNong`, `DN-`, `ODU`, `CDU`, `RXY`, `RXQ`, `REYQ`, `RXMQ`, `RXUQ`): **`+120`**
  - Hình tròn `Circle` (`15 ≤ R ≤ 650mm`, khoảng cách `≤ max(300, R + 200)`): **`+80`**
  - `Polyline` khép kín dạng tròn/donut nhỏ (`25–700mm`): **`+60`**
  - `MText` / `DBText` chứa `TRỤC / DÀN NÓNG / ODU` (`< 1000mm`): **`+40`**
  - Đối chứng Dàn lạnh (`INSERT` khác refnet/riser trong `< 500mm` hoặc khung bao): **`-60`**
- Nếu `scoreEnd > scoreStart` → gọi `pts.Reverse()` để dòng gas và hướng chĩa bộ chia luôn xuôi từ **Trục đứng → Dàn lạnh**.

---

## 3. Quy Trình PL Mồi Phân Cụm (`_.PLINE` Gốc) & Lệnh `VG`

1. **Vẽ PL mồi (`GasGuideClusterDialog` + `StartNativeGuidePlineForCluster`):**
   - Tạo & đặt `CLAYER = MEP_HVAC_PL_MOI_<TÊN_CỤM>` (màu riêng từng cụm), sau đó gọi thẳng **`_.PLINE`** gốc của AutoCAD để giữ 100% đặc tính gốc (Ortho F8, Polar F10, Otrack, Arc, Undo, hiện nét thật ngay từng cú click).
2. **Lệnh `VG` (`[CommandMethod("VG", CommandFlags.UsePickSet)]`):**
   - **Có quét chọn sẵn (PickFirst):** `RouteSelectedGuidePolylinesSmart` bỏ qua các ống gas đã vẽ sẵn (dùng làm ống gốc để tách nhánh), chỉ chuyển đổi các PL mồi trong tập chọn.
   - **Không chọn sẵn gì:** `RouteAllClusterGuidePolylines` gom toàn bộ `MEP_HVAC_PL_MOI_*` theo từng cụm, tự đọc `kW` dàn lạnh gần đầu nhánh (`< 500mm`, fallback `7.1 kW`), cộng dồn tải ngược về gốc, vẽ lên `MEP_HVAC_ONG_DONG_GAS_<TÊN_CỤM>`, **xóa sạch PL mồi** và trả `CLAYER` về `"0"`.

---

## 4. Kéo Tuyến Chính (`DTG` Live `DrawJig` & Auto-Follow `MOVE`/`STRETCH`)

1. **Chống lỗi `eDegenerateGeometry` trên `LWPOLYLINE`:**
   - Trong AutoCAD `.NET API`, `Polyline.RemoveVertexAt` trên `LWPOLYLINE` đã lưu trong Database **sẽ ném `eDegenerateGeometry`** nếu xóa xuống dưới 2 đỉnh.
   - **Quy tắc bắt buộc:** Khi tái tạo nhánh co dãn, luôn tạo `new Polyline()` sạch, thêm toàn bộ đỉnh/bulge mới, sao chép `Layer`, `Color` và `XData NTT_HVAC_PIPE`, thêm vào `ModelSpace` rồi `Erase()` đối tượng cũ trong cùng **1 Transaction / 1 mốc Undo (`Ctrl+Z`)**.
2. **Lấy phương trục chính trên `LWPOLYLINE` hình chữ L:**
   - Luôn dùng `GetClosestStraightSegmentToPoint(seedEnt, pickedWcs)` để lấy đúng phương phân đoạn kỹ sư vừa click chuột (không lấy mù đoạn dài nhất của toàn bộ L-Polyline nối từ Trục đứng).
3. **Tự động lật bộ chia gas `NTT-BOCHIAGA` theo hướng thuận lợi nhất:**
   - Dùng `GetOptimalRefnetSign(br, delta)` kiểm tra phía của `FixedEndPt` (Dàn lạnh) so với vị trí mới của trục chính; tự động lật `ScaleFactors = new Scale3d(1.0, optSign, 1.0)` ngay cả trong lúc rê chuột (`DrawJig` 60 FPS) lẫn khi chốt vị trí.
4. **Chống đệ quy Reactor:** Mọi thao tác cập nhật nội bộ trong `DTG` và `ApplyPostMoveFollow` phải bọc cờ `_isInternalUpdating = true` trong khối `try / finally`.

---

## 5. Né Đa FCU (`300mm`) & Cấm Nhánh Quay Ngược (`AutoRouteRefrigerantClusters`)

- **Sort gom cột FCU (`|ΔSpineS| ≤ 300mm`):** Luôn xếp **FCU gần trục chính đứng trước**, **FCU xa trục chính đứng sau**.
- **Kiểm tra va chạm đa FCU (`HasBlockingFcuAtS` + `FindClearBranchRouteS`):** Trước khi dựng đoạn đứng lên `u.PortPt` (cho cả nhánh bộ chia lẫn `tailPath`), quét toàn bộ khung bao của các FCU khác nằm chắn giữa trục chính và `u`. Nếu bị chắn, tự dịch tọa độ dọc sang mép né an toàn (`BoxMaxS + 300mm` thuận chiều trục chính), vượt qua nóc FCU chắn `+300mm` rồi mới bẻ ngang vào `PortPt`.
- **Cấm quay ngược đè trục chính:** `tailPath` luôn tiến thuận chiều tối thiểu `minTailTurnS = currS + 180mm` vượt qua đầu ra bộ chia cuối.

---

## 6. Auto-Follow Toàn Diện (`GasTrunkDragService.cs` — Mặc Định BẬT + `DocumentActivated`)

1. **Mặc định luôn BẬT (`IsChecked="True"`):** Tự động kích hoạt khi khởi động CAD và tự bám sang bản vẽ mới khi chuyển tab (`DocumentManager.DocumentActivated`).
2. **Kéo / Xoay / Lật Dàn Lạnh (`MOVE` / Grip / `ROTATE` / `MIRROR`):**
   - Lưu snapshot `BlockTransform` + `Extents3d` + `NODE_COPPER` (`HvacService.GetIndoorUnitGasPort`) trước lệnh; đối chiếu trực tiếp `BlockTransform` trong `OnCommandEnded` (không chỉ phụ thuộc `ObjectModified`).
   - Tự trượt bộ chia `NTT-BOCHIAGA` dọc trục chính theo chuẩn lùi **`500mm` (`300mm` thẳng + bo `R=200mm`)**, kẹp cứng biên **`1000mm` / `500mm`** (`GetRequiredTrunkGapMm`), tự co dãn 2 đoạn trục hai bên, tự lật `ScaleFactors.Y` nếu kéo băng qua trục chính và cập nhật nhãn `Ø.../Ø...`.
3. **Kéo Bộ Chia Gas (`ApplyPostMoveRefnetFollow`):**
   - Chiếu dịch chuyển lên tim trục `uMain` (kẹp cứng `1000mm` / `500mm`), khóa bộ chia bám đúng tim trục chính, co dãn nối liền 2 đoạn trục hai bên.
   - **Nhánh rẽ:** Đoạn hướng ngang chạy theo bộ chia, **đoạn hướng đứng giữ nguyên 100% tim cắm dàn lạnh** (bo `R=200mm`).
4. **Xóa Dàn Lạnh / Ống Gas (`ERASE` / `DELETE` — `ApplyPostEraseCleanupAndRecalc`):**
   - Quét trực tiếp `id.IsErased` trong `OnCommandEnded` (không chỉ dựa vào `ObjectErased`).
   - Xóa nhánh & nhãn đi kèm (khi xóa FCU) hoặc nhãn mồ côi (khi xóa ống).
   - **Phân biệt 3 cổng bộ chia (`rIns`, `rProj`, `rBranchOut` cách nhau `122.834mm`):** So sánh khoảng cách gần nhất với ngưỡng **`≤ 110mm`** (`dBrMin < dOutMin && dBrMin < dInMin`) để không bao giờ nhận nhầm đoạn trục chính là nhánh rẽ.
   - Xóa bộ chia dư (thiếu cổng nhánh hoặc thiếu cổng thẳng cuối tuyến), nối liền 2 đoạn trục (`MergeTwoTrunkPipesAcrossGap`) và gọi `HvacService.RecalculateRefrigerantNetworkFromRoot` tự tính lại cỡ ống `Ø.../Ø...` về tới Trục đứng không hỏi chọn.

---

## 7. Sơ Đồ Isometric 30° Hệ Nước Ngưng (`CondensateIsometricService.cs`)

- **2 chế độ chuẩn (`ISONN` / `ISONNMAU`):** Chiếu trục đo 30°/150°/90° (`X_iso = (x-y)cos30°`, `Y_iso = (x+y)sin30° + z`) lên bộ Layer `MEP_HVAC_ISO_NUOC_NGUNG*`.
- Hỗ trợ đủ 2 kiểu dàn lạnh (FCU xả trọng lực `P-Trap` + `Cleanout`; Cassette/VRV có bơm đẩy cao + `Cổ ngỗng 180°`) + `Tê Y 45°` + `Air Vent Ø27` + Trục đứng + Phễu thu sàn `Air-Gap ≥ 50mm` + Mốc cao độ & Bảng Ghi chú kỹ thuật.
