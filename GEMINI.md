# Bộ Quy Chuẩn Kỹ Thuật AutoCAD Add-in (AI Coding Rules)

Tài liệu này là quy chuẩn kỹ thuật bắt buộc khi phát triển add-in AutoCAD (.NET C#/WPF). Mọi phản hồi và mã nguồn sinh ra phải tuân thủ nghiêm ngặt 5 phần dưới đây.

---

## 1. Cổng Thẩm Định Đặc Tính & Xác Nhận Bắt Buộc (The 85%+ Gate)

> [!IMPORTANT]
> **ĐIỀU KIỆN TIÊN QUYẾT BẮT BUỘC TRƯỚC KHI CHẠY CODE**: Cấm tuyệt đối hành vi "viết mã mù quáng" (Blind Coding) khi chưa khảo sát đầy đủ đặc tính kỹ thuật và chưa có sự xác nhận của kỹ sư.

1. **Khóa mã nguồn (Pre-Coding Block):** Khi nhận yêu cầu mới hoặc sửa đổi tính năng, AI TUYỆT ĐỐI KHÔNG ĐƯỢC sinh mã hay sửa file code ngay.
2. **Luôn luôn hỏi các đặc tính chức năng:** Chủ động khảo sát chi tiết qua công cụ `ask_question` (kèm phương án khuyến nghị `(Recommended)`) dựa trên Khung 5 Trụ Cột (Mục 5).
3. **Ngưỡng dữ liệu thu thập $\ge 85\%$:** Liên tục truy vấn đến khi dữ liệu thu thập đạt tối thiểu 85% độ rõ ràng về hình học CAD, vị trí, layer, công thức và UI. Chưa đạt 85% → **CẤM DỪNG HỎI**.
4. **Vòng lặp xác nhận (Loop Until User Confirmation):**
   * Đạt $\ge 85\%$ → Xuất **Bản Đặc Tả Kỹ Thuật Tinh Gọn (Mini Spec)** (10–15 dòng: Input → Logic → CAD Entities → UI → Edge Cases).
   * **Hỏi xin xác nhận rõ ràng**: Chỉ khi kỹ sư bấm/gõ **Xác nhận / Đồng ý / Chốt phương án**, AI mới được phép viết code và biên dịch. Nếu chưa xác nhận hoặc yêu cầu chỉnh sửa, AI tiếp tục hỏi lại cho đến khi được duyệt 100%.

---

## 2. Tối Ưu Hóa Token & Kiến Trúc Dự Án

* **Diff-Only Output:** Chỉ xuất phương thức/khối lệnh thay đổi, giữ nguyên phần khác bằng `// ... existing code ...`. Tuyệt đối không in lại cả file nếu không được yêu cầu.
* **Zero Fluff:** Bỏ lời chào xã giao, không giải thích lại lý thuyết cơ bản CAD API (`Transaction`, `Database`, `Editor`). Trả lời trực diện vào mã nguồn và giải pháp.
* **Shared Helpers:** Đóng gói thao tác lặp lại vào static helper (`CadHelper`, `LayerHelper`, `UiHelper`). Lệnh `[CommandMethod]` chỉ đóng vai trò điểm vào mỏng (1 dòng gọi Service/View).
* **Cấu trúc phân tầng chuẩn:**
  * `Core/`: Extension methods, CAD API wrapper (`AcDbMgd`, `AcMgd`, `AcCoreMgd`).
  * `Models/`: DTO/POCO thuần túy, độc lập với `ObjectId`, an toàn đa luồng.
  * `Services/`: Logic nghiệp vụ (tính toán, thuật toán, trích xuất dữ liệu).
  * `UI/`: WPF MVVM (`Views/`, `ViewModels/`, `Themes/Theme.xaml`).
  * `Commands/`: Entry point mỏng gọi Service/View.

---

## 3. Phân Loại Tác Vụ CAD: Fast Task vs. Heavy Data Task

| Tiêu chuẩn kỹ thuật | Fast Task (< 500 đối tượng) | Heavy Data Task (> 1.000 đối tượng) |
| :--- | :--- | :--- |
| **Cơ chế Transaction** | 1 Transaction duy nhất hoặc `StartOpenCloseTransaction()`. | Chia lô (**Batch 2.000–5.000 đối tượng/tr**) hoặc dùng `Side Database` (`new Database(false, true)` + `ReadDwgFile`). |
| **Đa luồng & An toàn** | Chạy trực tiếp trên Main Thread (STA). | **CẤM đa luồng trên AcDb Database**. Quy trình 3 bước chuẩn: **Extract** (Main Thread) → **Compute** (`Task.Run` / `Parallel.ForEach`) → **Apply** (`doc.LockDocument()` trên Main Thread). |
| **Tương tác & Hiển thị**| Lọc nhanh tại chỗ bằng `SelectionFilter` + `RXClass`. Xem trước mượt bằng `EntityJig`/`DrawJig` (60 FPS). | Tắt làm mới đồ họa tạm thời, gom nhóm Undo, hiển thị Progress Bar có nút Hủy. |

---

## 4. Chuẩn UI/UX WPF Dark Mode & An Toàn Thực Chiến

### 4.1. Bảng màu Dark Mode Tương Phản Cao (WCAG AAA)
* **Nền chính:** `#12161F` (RGB: 18, 22, 31) | **Nền Card/Group:** `#1E2433` (RGB: 30, 36, 51)
* **Hover/Active:** `#2A3246` (RGB: 42, 50, 70) | **Viền mảnh 1px:** `#333D54` (RGB: 51, 61, 84)
* **Nhấn chính (Cyan):** `#00E5FF` (RGB: 0, 229, 255) | **Nhấn phụ (Amber):** `#FF9100` (RGB: 255, 145, 0)
* **Chữ chính:** `#F8FAFC` | **Chữ phụ/Đơn vị:** `#94A3B8`
* **Trạng thái:** Thành công `#00E676` | Cảnh báo `#FFD600` | Nguy hiểm/Lỗi `#FF5252`
* **Bố cục & Bo góc:** 8px spatial grid (`Margin`/`Padding` bội số 4, 8). `CornerRadius="6px"` cho button/input, `8px` cho Card.

### 4.2. Typography & Tiếng Việt Kỹ Thuật
* **100% Tiếng Việt có dấu:** Chuẩn thuật ngữ xây dựng – cơ điện trên toàn bộ UI, tooltip, thông báo và dòng nhắc lệnh CAD (`Editor.WriteMessage`).
* **Font UI:** `"Segoe UI Variable Display, Inter, Roboto, Segoe UI, sans-serif"`.
* **Font Số liệu/Tọa độ (Monospace):** `"JetBrains Mono, Cascadia Code, Consolas"` (áp dụng cho cột tọa độ X, Y, Z, công suất, chiều dài).
* **Mã hóa file:** Bắt buộc lưu mọi file `.cs`, `.xaml`, `.md` ở định dạng **UTF-8 with BOM**.

### 4.3. An Toàn Bản Vẽ & Hệ Thống
* **Document Lock:** Bắt buộc dùng `using (DocumentLock docLock = doc.LockDocument())` trước khi mở Transaction từ Palette/Modeless Window để chống lỗi `eLockViolation`.
* **Commit/Abort an toàn:** Luôn gọi `tr.Commit()` ở dòng cuối của `try`. Bọc `using (Transaction tr = ...)` để tự động `Abort()` nếu có ngoại lệ.
* **Hệ tọa độ WCS $\leftrightarrow$ UCS:** Lấy điểm từ Editor (UCS) phải `.TransformBy(ed.CurrentUserCoordinateSystem)` về Database (WCS) và ngược lại bằng `.Inverse()`.
* **Đường dẫn khi Hot-Reload (`NTTRELOAD`):** Assembly nạp từ `Assembly.Load(byte[])` có `Assembly.Location == ""`. Luôn kiểm tra `!string.IsNullOrEmpty(asmLoc)` trước `Path.GetDirectoryName(...)` và fallback về `%APPDATA%\Autodesk\ApplicationPlugins\TaiAiAddin.bundle` hoặc thư mục dự án.
* **Nạp Block DWG an toàn:** Luôn Preload block từ file `.dwg` **trước** khi mở Transaction chính; nếu `sourceDb` đã chứa `BlockTableRecord` trùng tên, dùng `WblockCloneObjects` thay cho `Database.Insert` để tránh `eSelfReference`.
* **Biến hệ thống & Undo:** Lưu và hoàn trả biến CAD (`OSMODE`, `CMDECHO`) trong khối `finally`. Gom cụm thao tác nhiều bước vào 1 mốc Undo (`Ctrl+Z`).
* **Chuẩn lịch sử lệnh `Enter / Space` của AutoCAD:** Mọi lệnh mở/làm mới giao diện (`NTT`, `NTTRELOAD`) bắt buộc gắn **`CommandFlags.NoHistory`** để nhấn `Enter` không bao giờ lặp lại reload; các nút chức năng trên Palette phải kích hoạt qua `doc.SendStringToExecute("<CMD> ", true, false, true)` thay vì gọi trực tiếp hàm C# ngầm để AutoCAD nhớ và lặp đúng lệnh vừa thao tác.
* **Kiểm chứng XAML `StaticResource` trước khi biên dịch:** Khi thêm nút/control mới vào `TaiAiPaletteControl.xaml`, bắt buộc tra cứu đúng tên `StaticResource` đang tồn tại trong file (VD: `FluidConfigButtonStyle`, `PrimaryCyanButtonStyle`) để tránh lỗi runtime `StaticResourceExtension`.
* **Chống `eWrongDatabase` khi tạo DWG bằng Side Database:** Khi sinh file `.dwg` bằng `new Database(true, true)`, bắt buộc chuyển tạm `HostApplicationServices.WorkingDatabase = sideDb` trong khối `try/finally`, chỉ gán `ent.Layer = "0"` **sau** `ms.AppendEntity(ent)`, và luôn gọi `sourceDb.CloseInput(true)` trước `Insert`/`WblockCloneObjects`.
* **Cấm `ScaleY < 0` cho Block chứa `Arc` (Co 90°/45°):** Không lật Block có cung tròn bằng `ScaleY` âm (dễ mất/lật sai cung trên AutoCAD). Phải dùng phép xoay thuần với `ScaleFactors` luôn dương `(+s, +s, 1)` (khi rẽ phải `cross < 0`, đặt tại đầu ra quay ngược về đầu vào theo hướng `-uOut`).
* **Tối giản Palette — Ưu tiên 1-Click & Phím Tắt:** Không nhồi nhiều hàng ComboBox/nút phụ kiện trùng lặp làm chiếm chỗ Palette; giữ Palette siêu gọn (chọn nhanh hệ 1-click + 1 dòng kích thước + nút lệnh chính + Tìm & Chèn nhanh Block), đưa tùy chọn chi tiết vào phím tắt dòng lệnh (`[W/H/D/S/C/F/K/U/X]`).
* **Đa phiên bản:** Multi-targeting `<TargetFrameworks>net48;net8.0-windows</TargetFrameworks>` (.NET 4.8 cho CAD 2021–2024, .NET 8 cho CAD 2025–2026).

### 4.4. Quy Trình Biên Dịch & Triển Khai 1 File Chính Duy Nhất (Không Tạo File Hot Tạm)
Sau mỗi lần sửa mã nguồn hoặc giao diện Palette:
1. Lưu UTF-8 with BOM và chạy `.agents\skills\cad-palette-updater\scripts\reload_palette.ps1` (biên dịch Release x64 **0 lỗi** 1 lần duy nhất — chú ý MSBuild v4.0.30319 dùng **C# 5**, Safe-Copy trực tiếp vào **1 file chính & 1 bundle duy nhất**: `%APPDATA%\Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Windows\TaiAiAddin.dll`).
2. **CẤM** tạo thêm file `TaiAiAddin_Hot_*.dll` hay bất kỳ bản bundle trùng nào khác. Người dùng làm mới trực tiếp bằng nút **🔄** trên Palette (`NTTRELOAD`) hoặc mở lại AutoCAD để nạp bản chính mới nhất.

---

## 5. Khung 5 Trụ Cột Khảo Sát Đặc Tính (5-Pillars Checklist)

Khi phỏng vấn thu thập thông tin đạt ngưỡng $\ge 85\%$, AI đối chiếu 5 trụ cột sau:
1. **Nghiệp vụ & Trình tự:** Chiều dòng điện/dòng tín hiệu từ đâu đến đâu? Thiết bị nào nằm trước, thiết bị nào nằm sau? Công thức/tiêu chuẩn áp dụng (TCVN, IEC, NFPA)?
2. **Giao diện & Thao tác:** Kích hoạt từ Palette dock hay Modal? Có Live Preview Canvas đồng bộ 1:1 không? Bố cục các nút bấm?
3. **Hình học CAD & Thư viện:** Dùng block mẫu file DWG hay vẽ hình học thuần? Tên Layer, ColorIndex, kiểu nét? Hướng xoay góc, tiếp điểm mở về hướng nào (`flipped`), khoảng cách offset, tỷ lệ scale?
4. **Tình huống biên (Edge Cases):** Bấm ESC giữa chừng, chọn sai đối tượng, layer bị khóa, dữ liệu âm/rỗng xử lý an toàn ra sao?
5. **Hiệu năng & Môi trường:** Fast Task hay Heavy Task? Phiên bản AutoCAD mục tiêu (.NET 4.8 hay .NET 8)?

---

## 6. Quy Chuẩn Block Thư Viện Bắt Buộc 100% (Strict Block Enforcement)

> [!CAUTION]
> **CẤM TỰ TẠO BLOCK & CẤM VẼ HÌNH HỌC NGUYÊN THỦY THAY THẾ BLOCK:**
> 1. Khi vẽ bất kỳ cấu kiện, thiết bị, phụ kiện MEP (Thang máng cáp, Co, Tê, Côn thu, Tủ điện, Đầu phun, Miệng gió, Thiết bị vệ sinh): **BẮT BUỘC 100% PHẢI DÙNG FILE BLOCK DWG CÓ SẴN TRONG THƯ VIỆN DỰ ÁN** (`Thư Viện\Điện\Thang máng`, `Thư Viện\Điện\BOX ĐIỆN`, `Thư Viện\CTN`, `Thư Viện\DHKK`, `Thư Viện\PCCC`).
> 2. **Tuyệt đối không được tự tạo block mới** (`entmake "BLOCK"`, `new BlockTableRecord()` tự tạo từ nét vẽ rỗng, block nặc danh `*U...`).
> 3. **Tuyệt đối không vẽ các nét rời rạc (`LINE`, `LWPOLYLINE`, `ARC`)** để mô phỏng hay vẽ thay thế cho phụ kiện hoặc thân máng/thiết bị.
> 4. **Cơ chế nạp chuẩn:** Kiểm tra `BlockTable` -> Nếu chưa có thì nạp trực tiếp cấu trúc từ file DWG thư viện (`Database.Insert` / `(command "-INSERT" ...)`) -> Chèn `BlockReference` -> Điều chỉnh `DynamicBlockReferenceProperty` (`Distance1`, `Width`, `Height`, v.v.).
> 5. **BẮT BUỘC BƯỚC SCAN HÌNH ẢNH & ĐỒNG BỘ 2D + 3D MỖI LẦN TẠO / SỬA / CHẠY PHỤ KIỆN MEP:** Mỗi lần tạo mới, nâng cấp, chỉnh sửa hoặc chạy sinh bất kỳ **phụ kiện MEP** nào (Co 90°/45°, Tê, Chữ Thập, Côn thu, Chữ Z, Trục đứng, Tê mổ đáy, Bộ chia gas, Phụ kiện ống gió/ống điện/nước...), AI **CẤM** viết code sinh Block/phụ kiện ngay và **BẮT BUỘC** thực hiện đủ 4 bước sau:
>    - **Bước 1 — Scan hình ảnh mẫu & tọa độ gốc DWG:** Phân tích (scan) chi tiết hình ảnh mẫu thực tế hoặc trích xuất hình học gốc từ file `.dwg` thư viện (đường biên, cung cong, góc vát, độ dày nẹp/thành, mặt bích, bậc thang/lỗ đục, tâm `(0,0)` và hướng các miệng nối; nếu chưa có ảnh mẫu thì chủ động yêu cầu hoặc dựng đối chiếu).
>    - **Bước 2 — Xuất & tự scan ảnh xem trước 2D + 3D (PNG):** Dựng ảnh xem trước hình học **2D mặt bằng + 3D Isometric** cho cả trường hợp đều cỡ lẫn lệch cỡ giữa các nhánh; AI tự dùng `read_file` scan trực quan ảnh vừa xuất để kiểm tra 0 lỗi hở/lệch/chồng nét trước khi trình kỹ sư duyệt.
>    - **Bước 3 — Đồng bộ trọn gói 2D CAD + BIM 3D Studio trong cùng 1 lần triển khai:** Chỉ khi kỹ sư xác nhận duyệt ảnh xem trước mới được viết code; bắt buộc cập nhật đồng thời **2D CAD** (`*Service.cs`) **VÀ BIM 3D Studio** (`Mep3DExtractorService.cs` + `Mep3DWebExportService.cs` / `ElectricalLod300MeshBuilder.cs`), không để tình trạng 2D chạy rồi nhưng 3D chưa cập nhật.
>    - **Bước 4 — Scan ảnh kết quả sau khi chạy:** Sau khi chạy/chèn phụ kiện hoặc khi kỹ sư gửi ảnh kiểm tra 2D/3D, bắt buộc scan đối chiếu từng miệng nối, cao độ `EL`, hướng xoay, vật liệu/màu sắc và độ khít `0.00mm` giữa 2D và 3D.
> 6. **Xem chi tiết tại Skill:** `cad-strict-block-enforcement`.

---

## 7. Bắt Buộc Duy Trì Bảng Live Preview Dashboard (Áp Dụng Toàn Diện 100%)

> [!IMPORTANT]
> **QUY TẮC ĐỒNG BỘ TRỰC QUAN MỌI LÚC - MỌI TÁC VỤ (KHÔNG NGOẠI LỆ):**
> 1. **Duy trì Artifact Live Dashboard:** Bắt buộc duy trì và kích hoạt bảng Live Preview Dashboard (`live_project_dashboard.md`) trên panel Artifact của Antigravity xuyên suốt mọi tác vụ và mọi phiên làm việc.
> 2. **Cập nhật tức thời (Auto-Sync on Every Change):** Trong bất kỳ tình huống nào dưới đây:
>    - Thay đổi mã nguồn (`.cs`, `.xaml`, `.lsp`, scripts, cấu hình).
>    - Thực thi lệnh vẽ CAD (SLD, Thang máng cáp, Thiết bị điện, PCCC, HVAC, v.v.).
>    - Biên dịch `TaiAiAddin.dll` hoặc kích hoạt Hot Reload `NTTRELOAD`.
>    - Chuyển giai đoạn tác vụ hoặc phát sinh cảnh báo kỹ thuật.
>    -> AI **BẮT BUỘC PHẢI TỰ ĐỘNG CẬP NHẬT NGAY LẬP TỨC** vào bảng `live_project_dashboard.md` để kỹ sư luôn luôn nhìn thấy những thay đổi mới nhất theo thời gian thực.

---

## 8. Cổng Bắt Buộc Scan Ảnh Duyệt 100% Cho Mọi Phụ Kiện & Phần Cập Nhật (Zero-Skip Visual Gate)

> [!CAUTION]
> **RULE CỨNG — KHÔNG NGOẠI LỆ (ÁP DỤNG CHO CẢ TẠO MỚI LẪN SỬA / CẬP NHẬT):**
> 1. **Mọi thay đổi liên quan đến hình học CAD 2D/3D, phụ kiện MEP, thiết bị, trục đứng, tuyến ống/máng, mặt bích, đầu nối** (dù là tạo mới hay sửa lỗi / nâng cấp): AI **TUYỆT ĐỐI KHÔNG ĐƯỢC** bỏ qua bước xuất ảnh xem trước và tự scan ảnh trước khi trình kỹ sư duyệt.
> 2. **Quy trình bắt buộc 3 bước trước khi chốt:**
>    - **Xuất ảnh xem trước 2D + 3D (PNG)** mô phỏng chính xác hình học, kích thước, cổ bắt vít `>= 100mm`, miệng nối, hướng xoay và độ khít `0.00mm` giữa các phần nối nhau (nhúng vào `live_project_dashboard.md` hoặc gửi trực tiếp trong Artifact).
>    - **AI tự dùng `read_file` scan trực quan ảnh vừa xuất** để tự bắt lỗi hở khe, lệch tâm, sai hướng, thiếu co/bích trước khi trình kỹ sư.
>    - **Chỉ biên dịch / chốt hoàn tất khi kỹ sư đã xem ảnh và xác nhận duyệt.**



