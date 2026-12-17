# HƯNG TRÍ — Add-in Bốc Khối Lượng Dự Thầu & Chuẩn Hóa HTS/VCS

Add-in AutoCAD độc lập (`.NET Framework 4.8`, chạy mượt AutoCAD **2021 – 2024**), **không cần cài HTSD**, chuyên dùng cho kỹ sư dự thầu bóc khối lượng các bản vẽ vẽ bằng **`MLINE` (`ML`)**, **`Rectangle`**, **hình đa giác phụ kiện** và **tuyến ống đơn** kèm Text kích thước `W×H` / `DN` / `Ø`, đồng thời chuyển đổi về đúng định dạng chuẩn **Htools / VCS**.

---

## 1. Cách Cài Đặt (1 Click — Tự Động Nạp Khi Mở AutoCAD)

1. Đóng AutoCAD (nếu đang mở).
2. Vào thư mục `dist/` và nhấp đúp chạy file **`CaiDat_HungTri_BKL.bat`**.
3. Mở lại AutoCAD → thấy dòng thông báo `[HƯNG TRÍ ... đã nạp thành công!]`.
4. Gõ lệnh **`HTBKL`** (hoặc **`HUNGTRI_BKL`**) → Hộp thoại **Panel nổi (Modeless)** gắn Logo HƯNG TRÍ hiện lên.
   - Bạn có thể vừa zoom/pan/chỉnh sửa trên màn hình CAD, vừa thao tác song song trên hộp thoại, kéo nổi tự do hoặc neo (dock) sang cạnh trái/phải.

*(Hoặc nếu muốn nạp thủ công không cần cài: gõ lệnh `NETLOAD` trong AutoCAD và chọn file `dist\HungTri.BklAddin.dll`.)*

---

## 2. Quy Trình Sử Dụng 4 Bước

1. **Chọn Hệ & Vật tư:** Chọn hệ (`HVAC`, `Chiller`, `PCCC`, `TMC`, `CTN`, hoặc `Khác`) → chọn hoặc tự gõ loại vật tư → kiểm tra tên **Layer đích HTS/VCS** và checkbox **Tắt Layer gốc sau khi chuyển**.
2. **Chọn Layer bản vẽ dự thầu:** Tick Layer trong danh sách hoặc bấm **`Pick mẫu CAD`** để click thẳng vào nét vẽ trên màn hình. Có thể chọn phạm vi **Toàn bản vẽ** hoặc **Khoanh vùng (Pick vùng CAD)**.
3. **Bấm `▶ QUÉT & BÓC KL` & Kiểm lỗi QA:**
   - Hệ thống tự đo chiều dài, bề rộng `W`, phân loại đoạn thẳng / cút / côn thu / tê / đa giác dị hình, bắt Text `W×H` / `DN` / `Ø` gần nhất và tự lan truyền cho các đoạn nối tiếp.
   - Chuyển sang Tab **`Chi tiết & QA lỗi`**: lọc các dòng cảnh báo vàng/đỏ, **double-click dòng bất kỳ để AutoCAD tự Zoom tới đối tượng**, gõ sửa trực tiếp quy cách trên ô hoặc chọn nhiều dòng bấm **`Gán cho các dòng chọn`**.
4. **Chuyển chuẩn HTS/VCS & Cộng dồn Giỏ Tổng:**
   - Bấm **`⚡ CHUYỂN CHUẨN HTS/VCS`**: Tạo đối tượng chuẩn trên Layer đích riêng (giữ nguyên nét gốc an toàn, tự tắt Layer gốc để **VCS của Htools** đọc không bị trùng):
     - **HVAC / Hút khói:** Block `{Prefix}-OG-{W}x{H} L{len}`, `{Prefix}-OG-D{D} L{len}`, phụ kiện `HTS-CO-...`, `HTS-CON-...`, `HTS-TE-...`.
     - **TMC (Thang / Máng cáp / Trunking):** Block V2 `HTS-MANGCAP-W..-H..-L..`, `HTS-THANGCAP-...`, `HTS-TRUNKING-...` + phụ kiện.
     - **Chiller / PCCC / CTN:** `MLINE` mang `MlineStyle = DNxxx / Dxxx` với `Scale = D` + Block phụ kiện `HTS-ELB90 / TEE / RED`.
   - Bấm **`+ LƯU VÀO GIỎ TỔNG`** để cộng dồn nhiều hệ (`HVAC + Chiller + PCCC + TMC...`) → qua Tab **`Giỏ BKL Tổng Hợp`** xuất **1 file Excel (`.xlsx`)** & **Bảng CAD** tổng hợp mang tiêu đề **HƯNG TRÍ**.
