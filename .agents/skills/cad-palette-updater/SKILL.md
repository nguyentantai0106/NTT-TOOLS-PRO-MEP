---
name: cad-palette-updater
description: Tự động biên dịch Release x64 (0 lỗi) và triển khai trực tiếp vào 1 file chính & 1 bundle duy nhất (TaiAiAddin.dll) cho Add-in AutoCAD (C# 5 / WPF), không tạo file Hot tạm. Sử dụng sau mỗi lần thêm nút bấm, sửa giao diện Palette, thêm lệnh CAD hoặc chỉnh sửa Service.
---

# Kỹ Năng Biên Dịch & Triển Khai 1 File Chính Duy Nhất (`TaiAiAddin.dll`)

Quy chuẩn biên dịch sạch, không xả file rác, chỉ duy trì **1 file chính & 1 bundle duy nhất** khớp 100% `PackageContents.xml`.

---

## 1. Quy Trình 1 File Chính & 1 Bundle Duy Nhất (Bắt Buộc)

Sau mỗi lần sửa mã nguồn `.cs` / `.xaml`:
1. Đảm bảo mọi file vừa sửa được lưu ở định dạng **UTF-8 with BOM**.
2. Chạy script `.agents\skills\cad-palette-updater\scripts\reload_palette.ps1`:
   - Biên dịch `Release|x64` **1 lần duy nhất** bằng `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe` (0 lỗi) ra `TaiAiAddin\bin\x64\Release\TaiAiAddin.dll`.
   - **Safe-Copy** trực tiếp vào đúng **1 bundle duy nhất**:
     `%APPDATA%\Autodesk\ApplicationPlugins\TaiAiAddin.bundle\Contents\Windows\TaiAiAddin.dll`
     (nếu file đang bị AutoCAD khóa, tự đổi tên sang `.<guid>.old` rồi ghi đè file mới, đồng thời tự dọn sạch các file `*.old` đã nhả khóa).
3. Người dùng làm mới giao diện trực tiếp bằng nút **🔄** trên Palette (`NTTRELOAD`, giữ nguyên Tab, `Expander` và thông số qua `AppDomain`), hoặc mở lại AutoCAD để nạp sạch bản chính mới nhất.

### Cấm Tuyệt Đối
- **CẤM** tạo file tạm `TaiAiAddin_Hot_*.dll` trong dự án hay trong `%TEMP%\TaiAiHot\`.
- **CẤM** tạo thêm thư mục `TaiAiAddin.bundle` trùng trong thư mục mã nguồn dự án hoặc copy thêm `Contents\TaiAiAddin.dll`.
- **CẤM** thêm `<Target Name="AfterBuild">` tự copy DLL/thư mục `Thư Viện\` trong `TaiAiAddin.csproj`.

---

## 2. Ràng Buộc Chuỗi Công Cụ & XAML Bắt Buộc

- **MSBuild (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe`):** Sử dụng trình biên dịch **C# 5** (`dotnet` SDK không cài trên máy).
  - **CẤM** cú pháp C# 6+: không dùng `$""` (dùng `string.Format`), không dùng `out var`, `is Type name`, `?.`, tuples.
  - AutoCAD `Vector3d` **không có** `Vector3d.Zero` → luôn dùng `new Vector3d(0, 0, 0)`.
- **PowerShell 5.1:** Không hỗ trợ toán tử `&&` → luôn dùng `; if ($LASTEXITCODE -eq 0) { ... }`.
- **Kiểm chứng XAML `StaticResource`:** Trước khi gán `Style="{StaticResource ...}"` cho nút/control mới trong `TaiAiPaletteControl.xaml`, bắt buộc kiểm tra đúng tên Style đang tồn tại (VD: `FluidConfigButtonStyle`, `PrimaryCyanButtonStyle`) để tránh lỗi runtime `StaticResourceExtension`.
- **Mã hóa file:** Bắt buộc lưu mọi file `.cs`, `.xaml`, `.md`, `.ps1` ở định dạng **UTF-8 with BOM**.
