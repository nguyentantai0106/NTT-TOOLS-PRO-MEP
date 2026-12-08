---
name: cad-hvac-smacna-duct-bim3d
description: Quy chuẩn kỹ thuật, hình học BKVN/SMACNA, bẫy API & kiến trúc 504 Block Hybrid 2D+3D LOD 400 (tiền tố NTT-3D-...) cho phân hệ Ống Gió HVAC (VOG, VON, VOM, VPK, VOPL, BOQOG, TAOKHO3D, OG3D, TB3D) và đồng bộ BIM 3D MEP STUDIO.
---

# Quy Chuẩn Phân Hệ Ống Gió SMACNA & 504 Block Hybrid 2D+3D LOD 400

Áp dụng khi làm việc với các file của phân hệ Ống Gió & Thiết bị HVAC trong `TaiAiAddin`:
- `Models\DuctSmacnaModels.cs`
- `Services\DuctBlockLibraryService.cs`, `Services\DuctDrawingService.cs`, `Services\DuctBoqService.cs`
- `Services\Duct3DBlockLibraryService.cs`, `Services\Duct3DBuilderService.cs`, `Services\HvacLod300MeshBuilder.cs`
- Tích hợp `Mep3DExtractorService.cs`, `Mep3DWebExportService.cs`, `QuickBlockLibraryService.cs`, `QuickBlockSearchDialog.xaml(.cs)`

---

## 1. Bảng Màu 4+1 Hệ Gió & Đồ Họa 2D Shopdrawing Sạch Chuẩn Mẫu

| Hệ thống | Tiền tố nhãn | Layer CAD | Màu ACI | Màu Hex (BIM 3D) |
| :--- | :---: | :--- | :---: | :---: |
| **Gió cấp lạnh** | `SAD` | `M-HVAC-SA` | `4` (Cyan) | `#00E5FF` |
| **Gió hồi FCU** | `RAD` | `M-HVAC-RA` | `30` (Cam) | `#FF9100` |
| **Gió tươi** | `FAD` | `M-HVAC-FA` | `3` (Xanh lá) | `#00E676` |
| **Gió thải** | `EAD` | `M-HVAC-EA` | `1` (Đỏ) | `#FF5252` |
| **Hút khói / Tăng áp** | `SEAD` | `M-HVAC-SEA` | `6` (Tím) | `#E879F9` |

- **Đồ họa thân ống 2D siêu sạch:** Chỉ 2 nét thành ống + vạch bích phẳng vừa khít mép ống (`-500..+500`). **Cấm** vẽ dấu X chéo hoặc đường tim đỏ đè lên thân ống làm rối mắt.
- **Nhãn kích thước (`SAD-500x250`):** Đặt thoáng phía trên thành ống (`BottomCenter`, cách mép `+90mm`). **Cấm** bật `MText.BackgroundFill = true` vì gây ô chữ nhật trắng xóa che mất chữ trên một số cấu hình viewport AutoCAD.

---

## 2. Bẫy Kỹ Thuật Live Jig `VOG`, `VON`, `VOM`

1. **Tách riêng `ElbowIds` & `StraightIds` trong `VOG`:**
   - Khi người dùng bẻ góc tiếp theo (25°..125°), chỉ xóa và vẽ lại `prevRec.StraightIds` để cắt ngắn đốt thẳng trước — **tuyệt đối giữ nguyên `prevRec.ElbowIds`** (Co 90°/45° hoặc Gót giày đầu đoạn). Chỉ xóa cả 2 khi bấm `[U]` Undo.
2. **Cấm `ScaleY < 0` cho Co 90°/45° chứa `Arc`:**
   - Rẽ trái (`cross >= 0`): chèn tại `vertex - uIn * setback`, góc `atan2(uIn.Y, uIn.X)`, `ScaleFactors = (+s, +s, 1)`.
   - Rẽ phải (`cross < 0`): chèn tại `vertex + uOut * setback`, góc `atan2(-uOut.Y, -uOut.X)`, `ScaleFactors = (+s, +s, 1)`.
3. **Khóa cứng đồng tâm $H$ cho mọi nhánh rẽ (`VOG`, `VON`, `VOM` từ ống chính):**
   - Khóa chiều cao / đường kính nhánh không bao giờ vượt $H_{\text{chính}}$: $H_{\text{nhánh}} \le H_{\text{chính}}$.
   - Căn tâm nhánh trùng tuyệt đối với tâm $H$ của ống chính:
     $$BOP_{\text{nhánh}} = BOP_{\text{chính}} + \frac{H_{\text{chính}} - H_{\text{nhánh}}}{2}$$
4. **Ống gió mềm `VOM` tự do 360° Live gân xoắn:**
   - `FlexDuctLiveJig` phải gọi `BuildSmoothFlexCenterline` + `ResamplePolylineByStep` ngay trong `WorldDraw` để hiển thị trực tiếp gân xoắn lượn sóng 60 FPS theo con trỏ chuột.
   - Bắt `PromptStatus.None` qua cờ `FinishedByEnter = true` để `Enter`/`Space` hoàn tất, `ESC` hủy bỏ, click chuột tạo thêm góc 360°, `[F]` đảo chiều vát gót giày, `[U]` Undo, `[D]` đổi `ØD`.
   - Bắt buộc lưu chuỗi điểm đường cong vào XData **`NTT_HVAC_FLEX_PTS`** để `Mep3DExtractorService` dựng đúng hình ống mềm uốn cong 360° trên BIM 3D Studio (không bị duỗi thẳng).

---

## 3. Quy Chuẩn Bộ 40 Block Gót Giày Mẫu BKVN & Tự Động "Loại Ống Nào → Gót Đó"

- **Ánh xạ tự động (`ResolveMatchingShoeTapSpec`):**
  - Ống chính Vuông → Ống mềm `VOM` / Nhánh Tròn: **`NTT-3D-SHOETAP-VOM-D*`** (Vuông–Tròn 45°).
  - Ống chính Vuông → Nhánh Vuông: **`NTT-3D-SHOETAP-RECT-*`** (Vuông–Vuông 45°).
  - Ống chính Tròn → Ống mềm / Nhánh bất kỳ: **`NTT-3D-SADDLE45-D*-D*`** (Yên ngựa Tròn–Tròn 45°).
- **Hình học chuẩn mẫu BKVN (cấm ghép hộp bậc thang):**
  - Cổ bám ống chính `50mm` + **4 tai bích gấp phẳng cắt khuyết góc** (`24mm`).
  - Thân vát chéo 45° phẳng lì bằng `Solid3d.Extrude` (AutoCAD) / `ExtrudeGeometry` (Vuông–Vuông) hoặc **Loft 24 múi Vuông sang Tròn hội tụ về 4 góc vuông** (Vuông–Tròn).
  - Cổ đầu ra `50–55mm`: gắn **khung bích TDC 4 góc bu-lông** (Vuông–Vuông) hoặc **2 gân tăng cứng `Duct Beads`** chống tuột đai siết (Vuông–Tròn).

---

## 4. Kiến Trúc 504 Block Hybrid 2D+3D (`NTT-3D-...`) & BIM 3D MEP STUDIO LOD 400

- **Tiền tố bắt buộc:** 100% file trong `Thư Viện\DHKK\Ong gio 3D\` (9 thư mục con: `01_OngGio_Chuan` → `09_GotGiay_CoTrich`) đều mang tiền tố **`NTT-3D-...`**.
- **Hybrid 2D + 3D trong cùng 1 Block DWG:**
  - Lớp 2D Shopdrawing trên `Layer "0"` (`Z = 0`, `Color ByBlock`).
  - Lớp 3D `Solid3d` trên `Layer "NTT_3D_LOD300"` (`Z = 0..H`, `Color ByBlock`) → bật/tắt 1-click qua `NTT3DLAYER` để in 2D không bao giờ lẫn nét 3D.
- **Thư viện Tìm & Chèn Nhanh (`QuickBlockSearchDialog`):**
  - `QuickBlockLibraryService.GetLibraryRootPath()` ưu tiên `D:\01. NGUYEN TAN TAI\CODING AI\00.BAI 1_TOOLS\Thư Viện` trước AppData, tự nạp đủ 504 Block và tự sinh `.dwg` tức thì nếu chưa chạy `TAOKHO3D`.
  - Chip lọc `🧊 Ống Gió 3D` tự bật chế độ xem trước **3D xoay 360°** (`Viewport3D` + `HvacLod300MeshBuilder`).
- **Chuẩn LOD 400 trên BIM 3D MEP STUDIO (`Mep3DWebExportService.cs` & `Mep3DExtractorService.cs`):**
  - Thân ống chữ nhật bắt buộc gọi **`geo.toNonIndexed()` trước `computeVertexNormals()`** để 4 mặt tôn vuông thành sắc cạnh (không bị bóng tròn).
  - Gắn **2 khung bích TDC 30mm áp sát 2 đầu mỗi đốt & mỗi Co** + 4 ke góc bu-lông + kẹp bích TDC giữa cạnh + gân tăng cứng `Cross-Break` trên mặt trên.
  - **Côn thu (`REDUCER`):** truyền đủ `w2` (`BranchWidthMm`) & `h2` (`EndHeightMm`) để dựng khối vát 4 mặt thật từ `(W1, H1)` sang `(W2, H2)` khít bích 2 đầu, không bậc thang.
  - **Đồng bộ 2 chiều `Push EL` / `Nâng +100` / `Hạ -100`:** Ghi ngược `BopMm` vào XData `NTT_HVAC_DUCT` trong AutoCAD; bỏ qua đối tượng có `NTT_HVAC_3D_SYNC` để tránh hiển thị trùng 2 lần.
  - **Lưu ý khi cập nhật hình học Block DWG:** Định nghĩa Block cũ đã tồn tại trong `BlockTable` của bản vẽ đang mở sẽ không tự bị ghi đè — cần test trên bản vẽ mới (`Ctrl+N`) hoặc `PURGE` block cũ trước.
