# HƯNG TRÍ — Add-in Bốc Khối Lượng Dự Thầu MEP (`HungTri_BKL_Addin`)

Add-in AutoCAD độc lập (`.NET Framework 4.8`, giao diện **WPF GPU-Accelerated Modeless**, hỗ trợ **AutoCAD 2019 – 2024** và cơ chế **Zero-Lock Hot-Reload**), thiết kế chuyên biệt cho kỹ sư dự thầu & shopdrawing MEP bóc tách khối lượng nhanh, chính xác và xuất bảng dự thầu chuẩn **HƯNG TRÍ**.

---

## Tính năng nổi bật

### 1. Hỗ trợ 3 chế độ nguồn bản vẽ độc lập
Chuyển nhanh ngay trên thanh tiêu đề giữa 3 chế độ, tách biệt hoàn toàn Layer và Block giữa các bộ công cụ:

- **`Htools`**:
  - Chỉ bóc các đối tượng có tiền tố **`HTS-` / `HTS_`** và block chuẩn `HTRI_BKL` theo đúng phân hệ MEP đang chọn.
  - **Đo trực tiếp chiều dài Block** (từ tên `Lxxxx`, Dynamic Block property, Attribute `LENGTH`/`L`, hoặc hình học thực tế bên trong Block) và **bỏ qua hoàn toàn đường `LINE`** thừa/tim.
  - Tự giải mã trục đứng & Đá Z theo hậu tố **`-Z-{Z1}-{Z2}`** (ví dụ `HTS-MANGCAP-L2-CO-LEN-W50-H50-Z-3500-1500` → `BOP +1.50→+3.50m`, `H = 2.00 m`) và tự sinh phụ kiện Co đứng / Lơi đứng.
- **`NTT Tools`**:
  - Tự động đồng bộ thư viện **Điện & DHKK** (~2.378 block từ `TaiAiAddin.bundle\Contents\Thư Viện\`).
  - **Thang / Máng / Khay cáp (`NTT_TMC_DATA`):** phân biệt rõ **Khay cáp**, **Thang cáp**, **Máng cáp Trunking**; tách riêng theo **Vật liệu** (`Sơn tĩnh điện STĐ`, `Tôn mạ kẽm TMK`, `Mạ kẽm nhúng nóng HDG`), **Màu sắc (`COL=#RRGGBB`)** và **Độ dày tôn (`1.5T`)**; gom tổng thân ngang + đoạn đứng/Đá Z về 1 dòng chuẩn giống tag bản vẽ (`Khay cáp 400Wx100Hx1.5T - STĐ`); đọc đủ phụ kiện 4 nhánh/3 nhánh (`Chữ thập khay cáp 400/200/400/100Wx100Hx1.5T - STĐ`, `Tê`, `Giảm`, `Co 90°/45°`) và tự sinh **Co đứng lên/xuống 90°**, **Lơi đứng lên/xuống 45°**, **Tê đứng**.
  - **Ống điện & Phụ kiện (`NTT_CONDUIT_DATA`):** đo chiều dài ống cứng uPVC, ruột gà PVC, ống thép EMT/IMC/FMC; đọc cao độ **`EL / BOP`** từ `CDT|...|+3.20m` và chênh cao trục đứng từ **`VERT_DROP|Z1:...|Z2:...`** / **`Z_OFFSET`**; tự gom chung ống ngang + ống lên xuống theo cỡ (`D20`, `D25`...) và tự sinh **Co 90° / Lơi 45°**; tự kéo kèm layer phụ kiện (`MEP_ELEC_CONDUIT_FIT`, `MEP_ELEC_TMC_GIA_DO`...).
  - **Ống đồng gas VRV & Nước ngưng (`NTT_HVAC_PIPE`):** đọc XData công suất `kW`, tự quy đổi theo **bảng 8 cấp Daikin VRV** (`Ø6.4/Ø12.7` → `Ø19.1/Ø41.3`) hoặc cỡ ống nước ngưng (`D27`–`D48`).
- **`Lips NAM`**:
  - Chuyên bóc bản vẽ 2D vẽ bằng Lisp Nam (`MLINE`, `LWPOLYLINE`, `Rectangle`, đa giác phụ kiện, `Line`/`Arc`) kết hợp bắt Text kích thước `W×H` / `DN` / `Ø` gần nhất và lan truyền kích thước tự động.

### 2. Tách biệt chặt theo từng phân hệ MEP & Bóc 3D / Trục đứng
- **Rule lọc Layer & Block theo hệ:** Đang ở hệ nào chỉ hiển thị và quét đúng Layer/đối tượng của hệ đó (`HVAC`, `Gas & Nước ngưng`, `Chiller`, `PCCC`, `Điện — TMC & Ống luồn dây`, `Điện — Chiếu sáng, Tủ điện, Ổ cắm & ELV`, `CTN`, `Khác`).
- **Hỗ trợ 3D & Cao độ:** Đọc trực tiếp `Polyline3d`, `Spline`, `Solid3d` và Block trục đứng; hiển thị cột **`EL / BOP`** và cột **`CAO ĐỘ H (m) *`** (cho phép sửa trực tiếp từng ô hoặc gán hàng loạt bằng cú pháp `H=2.8` ở nút *Gán chọn*).

### 3. Xuất Excel BOQ (`.xlsx`) & Bảng CAD chuẩn HƯNG TRÍ
- Không cần cài Microsoft Excel (xuất OpenXML `.xlsx` thuần .NET 4.8).
- **Mẫu BOQ riêng cho phân hệ Điện:**
  - Bỏ cột `DT tôn (m²)`, đặt cột **`ĐVT`** ngay sau cột **`KL`**, căn giữa chuẩn các cột `STT`, `Hệ thống` (`Hệ thống điện`), `Dày (mm)`, `KL`, `ĐVT`, `KL + HH`.
  - Bổ sung cột **`Diễn giải chi tiết`** liệt kê rõ từng đoạn và cao độ cộng gộp thành tổng (ví dụ: `= 2.49 (BOP +3.20m) + 3.30 (Đứng BOP +3.20→+6.50m) + 2.72 (BOP +6.50m)`).
- Hỗ trợ **Giỏ BKL Tổng Hợp** để cộng dồn nhiều hệ MEP trên nhiều vùng/bản vẽ trước khi xuất 1 file Excel hoặc 1 bảng CAD duy nhất.

---

## Cài đặt nhanh (1 Click)

1. Đóng AutoCAD (nếu đang mở).
2. Chạy tệp `dist\CaiDat_HungTri_BKL.bat` để cài đặt bundle vào `%APPDATA%\Autodesk\ApplicationPlugins\HungTri_BKL.bundle`.
3. Mở lại AutoCAD (2019 – 2024) và gõ lệnh:
   - **`HTBKL`** (hoặc **`HUNGTRI_BKL`**): Mở hộp thoại Panel nổi HƯNG TRÍ BKL.
   - **`HTBKL_RELOAD`**: Nạp nóng bản cập nhật mới ngay trong phiên AutoCAD đang mở.

---

## Biên dịch & Phát triển (Hot-Reload)

Yêu cầu: Windows x64, `.NET Framework 4.8` (`csc.exe`), và AutoCAD 2019 – 2024.

```powershell
# Biên dịch HungTri.BklCore.dll và tự đẩy Hot-Reload vào %APPDATA%\Autodesk\ApplicationPlugins\HungTri_BKL.bundle
powershell -ExecutionPolicy Bypass -File .\build.ps1

# Biên dịch lại cả Loader và Core DLL
powershell -ExecutionPolicy Bypass -File .\build.ps1 -RebuildLoader
```

Sau khi build xong, chỉ cần gõ `HTBKL_RELOAD` → `HTBKL` trong AutoCAD đang mở mà không cần khởi động lại.

---

## Cấu trúc dự án

```text
HungTri_BKL_Addin/
├── build.ps1                          # Script biên dịch csc.exe (.NET 4.8) & đẩy Hot-Reload
├── HUONG_DAN_CAI_DAT.md               # Hướng dẫn cài đặt & sử dụng 4 bước
├── loader/
│   └── HungTriLoader.cs               # Thin Loader nạp nóng không khóa file DLL
├── src/
│   ├── CoreEntry.cs                   # Điểm vào Core Assembly
│   ├── Core/
│   │   ├── Models.cs                  # Mô hình dữ liệu, phân hệ MEP, rule lọc Layer & 3 Tool Modes
│   │   ├── NttLibraryCatalog.cs       # Bộ nạp & lập chỉ mục thư viện NTT (Điện & DHKK)
│   │   ├── GeometryEngine.cs          # Động cơ bóc tách 2D/3D, XData NTT/Htools, tự sinh PK đứng
│   │   └── TextSizeParser.cs          # Bộ phân tích kích thước WxH / DN / Ø & tính diện tích tôn
│   ├── Export/
│   │   ├── SimpleXlsxWriter.cs        # Bộ xuất Excel .xlsx đa sheet chuẩn BOQ Hưng Trí
│   │   ├── CadActionsService.cs       # Pick vùng, Pick mẫu CAD, Zoom QA, xuất Bảng CAD
│   │   └── HtsVcsConverter.cs         # Chuyển đổi đối tượng về chuẩn HTS / VCS
│   └── UI/
│       ├── HungTriWpfWindow.cs        # Giao diện chính WPF Dark/Light Modeless
│       ├── WpfLayerPickerDialog.cs    # Hộp thoại chọn Layer lọc thông minh theo Tool & Hệ
│       └── WpfThemeAndIcons.cs        # Theme Linear/Fluent & bộ biểu tượng SVG
├── Resources/
│   └── hungtri_logo.png               # Logo Hưng Trí nhúng vào DLL
└── dist/
    ├── CaiDat_HungTri_BKL.bat         # Trình cài đặt 1-click
    ├── GoCaiDat_HungTri_BKL.bat       # Trình gỡ cài đặt
    └── HungTri_BKL.bundle/            # Gói AutoCAD ApplicationPlugins (2019–2024)
```
