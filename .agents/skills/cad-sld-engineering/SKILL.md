---
name: cad-sld-engineering
description: >-
  Quy chuẩn thiết kế Sơ đồ nguyên lý (SLD) tủ điện, quét ngược SLD từ AutoCAD (Cột Dọc & Hàng Ngang),
  phân loại tự động Tủ 1 Pha (220V) / 3 Pha (380V) theo CB Tổng, bố trí đo lường/đèn báo pha và
  ghi nhớ tọa độ 2 chiều cho add-in TaiAiAddin. Kích hoạt khi làm việc với ElectricalDrawingService,
  PanelTreeDrawerService, PanelStorageService hoặc ElectricalPanelDialog.
---

# Kỹ Thuật SLD Tủ Điện & Quét Ngược CAD (`TaiAiAddin`)

Skill này đóng gói các quy trình và bẫy kỹ thuật đã được kiểm chứng cho hệ thống Sơ đồ nguyên lý tủ điện trong `TaiAiAddin`.

---

## 1. Quy Trình Quét Ngược SLD Từ AutoCAD (`ScanPanelFromCadSelection`)

Khi trích xuất `ElectricalPanel` từ tập `ObjectId[]` được kỹ sư quét chọn trên AutoCAD:

1. **Tâm hình học cho Text xoay $90^\circ$ (`ExtractTextsFromEntity`):**
   * Đối với `DBText` và `MText` xoay dọc (tên tải `ODU-GF-01`, cáp `Cu//PVC...`), điểm chèn `.Position` / `.Location` bị lệch khỏi tâm cột. Luôn lấy tâm `GeometricExtents`:
     `(ext.MinPoint + ext.MaxPoint) / 2.0` (sau `.TransformBy(parentTransform)`).
   * Không áp giới hạn cứng chiều cao chữ `< 50mm` khi tính `H = Math.Max(h, extMinDim)` để thuật toán thích ứng với mọi tỷ lệ bản vẽ (`1:1`, `1:10`, `1:100`).

2. **Nhận diện hướng Sơ đồ trước khi gom cụm:**
   * Lọc các mã mạch chuẩn (`IsStrictCircuitTagToken`: `C01`, `P1`, `L1`..., tách biệt với `"SPARE"`).
   * Nếu $\ge 2$ mã mạch hoặc $\ge 2$ text cáp xoay dọc cùng nằm trên một dải $Y$ ngang qua nhiều cột $X$ $\rightarrow$ **Sơ đồ Cột Dọc (`Layout Basic`)**.
   * Tuyệt đối không gom theo hàng ngang (`|ΔY| <= 3.6mm`) trước khi kiểm tra hướng sơ đồ, tránh gom nhầm các dòng ngang của bảng đứng thành nhiều lộ giả (`MCB`, `Cu//PVC...`, `P8`, `SPARE`).

3. **Ghép thông số CB xếp chồng theo tỷ lệ cột `colW`:**
   * Các bản vẽ thực tế thường tách thông số CB thành 3 dòng xếp chồng (VD: `"MCB"` / `"2P-10kA"` / `"63A"`).
   * Tính bước cột trung vị `colW` từ khoảng cách $X$ giữa các cột liền kề, sau đó dùng `ReconstructBreakerAt(anchor, allTexts, colW)` để ghép 3 dòng theo dải tương đối `colW` (bán kính ngang `0.44 * colW`, dải dọc `+0.18 * colW` đến `-0.78 * colW`).

4. **Phân loại Hệ Tủ `1 Pha (220V)` / `3 Pha (380V)` từ CB Tổng:**
   * Tách `breakerBands` thành hàng **CB nhánh** (nhiều lộ ngay trên dải cáp) và hàng **CB Tổng** (nằm cao hơn hàng CB nhánh $> 0.55 \cdot colW$).
   * Nếu CB Tổng chứa `1P`, `2P` hoặc `1P+N` $\rightarrow$ set `PanelPhaseSystem = PhaseType.SinglePhase`, `VoltageV = 220.0`, đưa toàn bộ tải về `1P`.
   * Nếu CB Tổng chứa `3P`, `4P` hoặc `3P+N` $\rightarrow$ set `PanelPhaseSystem = PhaseType.ThreePhase`, `VoltageV = 380.0`.
   * Đọc kèm hệ số `(Ksd = ...)` / `(Kđt = ...)` ở góc trên tủ và cáp nguồn tổng.

5. **Bảo toàn dữ liệu gốc sau `CalculatePanel`:**
   * Trước khi gọi `calc.CalculatePanel(resultPanel)`, lưu lại `CircuitNumber`, `BreakerSpec`, `BreakerType`, `CableSpec` gốc; sau khi tính dòng $I_{tt}$ và sụt áp $\Delta U\%$, khôi phục lại 100% các giá trị gốc từ bản vẽ CAD (không để tự động đổi `P1..P9` thành `C01..C09` hoặc ghi đè cỡ CB/Cáp thực tế).

---

## 2. Bố Trí Cụm Đo Lường & Đèn Báo Pha (South / Basic)

* **Thứ tự từ thanh cái ra đầu vào (South Horizontal):** `BUSBAR` $\rightarrow$ `Đèn 1 (Sau CB)` $\rightarrow$ `Dao CB Tổng` $\rightarrow$ `PM & CT (Trước CB)` $\rightarrow$ `Đèn 2 (Trước CB)` $\rightarrow$ `ĐẦU VÀO`.
* **Kích thước Đèn báo pha dọc (`FUSE + R-Y-B`):** Giới hạn bán kính đèn `r = 1.65mm` để cụm đèn nằm gọn trong khoang đo lường và không đè lên nhánh công tắc cuối cùng phía trên.

---

## 3. Ghi Nhớ Vị Trí 2 Chiều (Multi-Layer Position Memory)

1. **Group không khóa chọn lẻ:** Tạo `Group` với `Selectable = false` để nhóm tủ mà kỹ sư vẫn `MOVE` / chỉnh sửa từng phần tử riêng lẻ trên CAD.
2. **Định danh bằng XData `ANCHOR` & `ROLE`:** Gắn tag vai trò lên từng cụm chính (`MAIN_BREAKER`, `PM`, `LAMPS`, `LOAD_CB_i`,...) thông qua `PanelStorageService.AttachAnchorAndRoleXData`.
3. **Đồng bộ ngược trước khi vẽ lại (`UpdateSingleLineDiagram`):** Luôn gọi `PanelStorageService.SyncLivePositionsFromCad` đọc tọa độ thực tế (offset `MOVE` trên CAD) cập nhật ngược vào mô hình trước khi xóa và vẽ lại sơ đồ.
4. **Lưu trữ kép bền vững:** Đồng bộ `Xrecord` trong NOD của file `.dwg` kèm bản sao `%APPDATA%\TaiAiAddin\Panels\*.dat`.
