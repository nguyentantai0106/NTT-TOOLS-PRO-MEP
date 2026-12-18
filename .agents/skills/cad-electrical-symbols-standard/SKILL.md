---
name: cad-electrical-symbols-standard
description: Bộ quy chuẩn vĩnh viễn 32 ký hiệu bản vẽ điện AutoCAD (Dây dẫn & dòng điện, Ổ cắm & Công tắc mặt bằng, Quạt/Chuông/Điều hòa/NL/LAN/TV/Camera, Thiết bị đóng cắt & bảo vệ MCB/RCBO/Tủ điện/Nối đất). Bắt buộc tuân thủ khi vẽ, tạo Block DWG hoặc hiển thị Preview 2D cho mọi chức năng Hệ Điện (SLD, Chiếu sáng, Ổ cắm, Điện nhẹ).
---

# Quy Chuẩn Vĩnh Viễn 32 Ký Hiệu Bản Vẽ Điện AutoCAD

> [!IMPORTANT]
> Toàn bộ mã nguồn vẽ 2D CAD, sinh Block DWG thư viện (`Thư Viện\Điện\BOX ĐIỆN`) và Live Preview 2D trong **NTT TOOLS PRO MEP** bắt buộc tuân thủ đúng hình học các ký hiệu chuẩn dưới đây (đã được kỹ sư chốt làm quy chuẩn vĩnh viễn).

---

## 1. Ký Hiệu Dây Dẫn & Dòng Điện (Sơ đồ nguyên lý & Mặt bằng dây)

| STT | Tên ký hiệu | Hình học chuẩn AutoCAD | Ghi chú ứng dụng |
| :--- | :--- | :--- | :--- |
| 1 | **Dòng một chiều (DC)** | 1 nét thẳng ngang `───` | Mạch nguồn DC / Solar / Điều khiển |
| 2 | **Dòng xoay chiều (AC)** | Nét lượn sóng hình sin `∿` | Nguồn xoay chiều 1P 220V / 3P 380V |
| 3 | **Dây pha** | Chữ `A`, `B`, `C` đặt ở đầu nét thẳng | Ký hiệu từng pha L1/L2/L3 |
| 4 | **Dây trung tính** | Chữ `O` (hoặc `N`) đặt ở đầu nét thẳng | Dây trung tính |
| 5 | **Cực dương, âm** | Dấu `+` và dấu `−` | Cực tính DC / Solar / Ắc quy |
| 6 | **Hai dây chéo nhau** | Hai nét cắt vuông góc `+` **KHÔNG có chấm tròn** | Cắt nhau nhưng **không nối điện** |
| 7 | **Hai dây nối nhau** | Hai nét giao nhau có **chấm tròn đặc** (`Solid/Donut`) tại giao điểm | Có đấu nối điện tại giao điểm |
| 8 | **Mạch điện nhiều dây (3/4/5 dây)** | Nét dây chính có **các gạch chéo ngắn** (`///`) cắt qua: **số gạch chéo = số dây** | 2 gạch = 2 dây, 3 gạch = 3 dây (1P+N+PE), 4 gạch = 3P+PE, 5 gạch = 3P+N+PE |

---

## 2. Ký Hiệu Ổ Cắm & Công Tắc Trên Mặt Bằng Điện

> **Quy ước mặt tường:** Vạch xám nền là **mặt tường** (`Y = 0` cục bộ); nửa vòng tròn ổ cắm luôn **áp sát mặt tường** và hướng nhô vào **trong phòng** (`+Y`).

| STT | Tên ký hiệu | Hình học chuẩn AutoCAD | Block DWG / Ghi chú |
| :--- | :--- | :--- | :--- |
| 9 | **Ổ cắm đơn** | **Nửa vòng tròn áp sát tường** + **1 vạch thẳng** nhô ra từ đỉnh vòm | `NTT-OCam-Don3Cuc-70x120.dwg` |
| 10 | **Ổ cắm đôi** | **Nửa vòng tròn áp sát tường** + **2 vạch thẳng song song** nhô ra từ đỉnh vòm | `NTT-OCam-Doi3Cuc-70x120.dwg` (số vạch = số ổ trên một mặt) |
| 11 | **Ổ cắm tiếp địa (3 cực)** | Nửa vòng tròn áp sát tường + vạch thẳng + **1 vạch ngang** ở đỉnh vòm chỉ cực tiếp địa | Bắt buộc có vạch ngang tiếp địa cho mọi ổ cắm 3 chấu / công nghiệp |
| 12 | **Ổ cắm 3 Pha 5 dây / 4 dây** | Nửa vòng tròn tiếp địa áp sát tường + **3 vạch pha** (hoặc ký hiệu `3P-5D` / `3P-4D` + dòng `16A/32A/63A`) | `NTT-OCam-3P5Day-32A.dwg`, `NTT-OCam-3P4Day-32A.dwg` |
| 13 | **Công tắc 1 cực** | Vòng tròn nhỏ tại tâm + 1 nhánh xiên 45° + **1 vạch móc ngắn** ở đầu nhánh | `NTT-CongTac-1Hat-70x120.dwg` |
| 14 | **Công tắc 2 cực** | Vòng tròn nhỏ + nhánh xiên 45° + **2 vạch móc ngắn** ở đầu nhánh | Cắt cùng lúc 2 dây (`L+N`), VD: công tắc 20A/FCU/bình nóng lạnh |
| 15 | **Công tắc 3 cực** | Vòng tròn nhỏ + nhánh xiên 45° + **3 vạch móc ngắn** ở đầu nhánh | Cắt cùng lúc 3 dây |
| 16 | **Công tắc 2 chiều** | Vòng tròn nhỏ ở giữa + **2 nhánh móc ngược chiều nhau** (đối xứng 180°) | `NTT-CongTac-2Chieu-70x120.dwg` (cầu thang, đầu giường) |
| 17 | **Công tắc nhiều phím (2/3 hạt)** | Ký hiệu công tắc 1 cực + **chữ số (`2`, `3`)** ghi ngay bên cạnh ký hiệu | `NTT-CongTac-2Hat-70x120.dwg`, `NTT-CongTac-3Hat-70x120.dwg` |

---

## 3. Ký Hiệu Quạt, Chuông & Thiết Bị Điện Khác

| STT | Tên ký hiệu | Hình học chuẩn AutoCAD | Ghi chú ứng dụng |
| :--- | :--- | :--- | :--- |
| 18 | **Quạt (sơ đồ nguyên lý)** | **Hai tam giác đối đỉnh** (hình nơ) | Dùng trên SĐNL / bảng chú giải |
| 19 | **Quạt (mặt bằng)** | **Vòng tròn chia 3 cánh** (3 bán kính cách nhau 120°) | Quạt trần, quạt hút, quạt treo tường |
| 20 | **Chuông điện** | **Hình vòm bán nguyệt** đặt trên 1 nét ngang + 1 chân đứng xuống | Chuông cửa / chuông báo |
| 21 | **Điều hòa / FCU** | **Khung chữ nhật** ghi chữ **`ĐH`** (hoặc **`FCU`** kèm công suất BTU / dòng 20A) | `NTT-OCam-FCU-20A.dwg` |
| 22 | **Bình nóng lạnh** | **Vòng tròn** ghi chữ **`NL`** bên trong | Cấp điện riêng + công tắc 2 cực 20A / RCBO |
| 23 | **Ổ mạng Internet (LAN)** | **Nửa vòng tròn ổ cắm áp tường** + 1 vạch + chữ **`LAN`** bên cạnh | `NTT-OMang-RJ45-Don-70x120.dwg` / `Doi` |
| 24 | **Ổ truyền hình (TV)** | **Nửa vòng tròn ổ cắm áp tường** + 1 vạch + chữ **`TV`** bên cạnh | `NTT-ODienNhe-TV-70x120.dwg` |
| 25 | **Camera an ninh** | **Hình chữ nhật thân máy** + **hình thang ống kính** chỉ hướng quay | Bố trí CCTV mặt bằng |

---

## 4. Ký Hiệu Thiết Bị Đóng Cắt & Bảo Vệ Điện (Sơ Đồ Nguyên Lý Tủ Điện)

| STT | Tên ký hiệu | Hình học chuẩn AutoCAD | Ghi chú ứng dụng |
| :--- | :--- | :--- | :--- |
| 26 | **Cầu dao 2 cực** | **2 lưỡi dao đóng cắt** song song nối bằng **nét đứt ngang** | Cắt đồng thời 2 cực (1P+N) |
| 27 | **Cầu dao 3 cực** | **3 lưỡi dao đóng cắt** song song nối bằng **nét đứt ngang** | Nguồn 3 pha (3P) |
| 28 | **Cầu chì** | **Hình chữ nhật** có **nét dây dẫn chạy xuyên qua** chính giữa | Bảo vệ quá dòng / mạch đo lường |
| 29 | **Aptomat (MCB / MCCB)** | Tiếp điểm đóng cắt có **dấu nhân (`×`)** ở đầu tiếp điểm động | Tự ngắt quá tải & ngắn mạch |
| 30 | **Chống giật (RCBO / ELCB / RCCB)** | Ký hiệu **Aptomat (`×`)** nối nét đứt sang **hộp chữ nhật ghi `IΔ`** | Bắt buộc cho lộ ổ cắm 1P/3P (`30mA`) & bình nóng lạnh |
| 31 | **Tủ điện** | **Hình chữ nhật chia chéo**, **tô đen đặc 1 nửa tam giác** | Tủ MSB, DB, DB-Tầng, DB-Căn hộ |
| 32 | **Công tơ điện** | **Hình vuông** ghi chữ **`kWh`** ở giữa | Đặt ở đầu nguồn đo đếm điện năng |
| 33 | **Nối đất (Tiếp địa)** | Nét thẳng đứng + **3 vạch ngang ngắn dần** từ trên xuống dưới | Cọc & dây tiếp địa PE |
