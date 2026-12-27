# Plant3DSupportChecker (v2.0.0)

**Plugin AutoCAD Plant 3D 2026 (`.NET 8.0`) & 2027 (`.NET 10.0`) — Kiểm tra vị trí Pipe Support, Liên kết & Va chạm giữa Structure và Khung Frame (XREF)**

*(Drafted with NVIDIA NIM `nvidia/nemotron-3.5-lightning-30b-a3b` and verified against the project source)*

---

## Tính năng chính / Key Features

Giao diện **WinForms `PaletteSet` 3 Tab** chạy song song (modeless) trên viewport 3D:

### Tab 1: `1. Support → Structure`
- Kiểm tra toàn bộ Pipe Support (`AcPpDb3dSupport`) trong `ModelSpace` có đang nằm lên trên thanh Structure theo phương `-Z` trong khoảng `Gap Tol` / `Embed Tol` (`mm`) hay không.
- Hỗ trợ quét Structure trong **cả bản vẽ hiện tại và file XREF lồng nhau** (`Plant 3D Structure`, `Advance Steel`, `3D Solid`, nhận diện `XCLIP` & layer ẩn/đóng băng).
- Tách vùng đáy support (`BottomBandHeightMm`) tránh bị phình footprint từ phần kẹp ống trên cao, đo khoảng hở dọc thực tế bên dưới bằng binary-search probe.
- Hỗ trợ **Zoom & Select 3D** (giữ nguyên góc nhìn Isometric/Perspective), **Kiểm tra lại (Re-check)** từng dòng sau khi sửa, và **Xuất CSV (UTF-8 BOM)**.

### Tab 2: `2. Structure → Frame (Liên kết)`
- Chọn đúng file **XREF Khung Frame** (dựng bằng `3DSolid` & `Block` lồng nhau) qua `CheckedListBox`.
- Kiểm tra từng thanh Structure phụ trợ trong bản vẽ hiện tại có liên kết **trực tiếp** hoặc **gián tiếp qua chuỗi/cụm thép phụ (thuật toán đồ thị BFS)** với Khung Frame hay không trong `Connect Tol (mm)` (dùng `CheckInterference` + 6 hướng dịch chuyển nhỏ `±X, ±Y, ±Z`).

### Tab 3: `3. Structure ↔ Frame (Va chạm / Clash)`
- Phát hiện va chạm xuyên thấu thực sự (**Hard Clash**) giữa Structure phụ trợ và Khung Frame XREF bằng `Solid3d.BooleanOperation(BoolIntersect)` + `MassProperties.Volume`, tách biệt hoàn toàn với chạm mặt khít (`Clash Tol mm`).
- Hiển thị **Độ sâu xuyên (mm)**, **Thể tích va chạm (cm³)**, tên Block/Solid của Frame, **Zoom thẳng tới điểm va chạm** và vẽ **3D Marker tạm thời** qua `TransientManager` (không ghi vào file DWG).

---

## Lệnh AutoCAD / Commands

| Lệnh | Chức năng |
|---|---|
| `CHECKSUPPORT` | Mở cửa sổ kiểm tra 3 Tab (`PaletteSet`). |
| `CHECKSUPPORT_SCAN` | Mở cửa sổ và tự động quét Tab 1 (`Support → Structure`) ngay. |
| `CHECKSUPPORT_CLOSE` | Đóng cửa sổ kiểm tra và tự động xóa 3D Clash Marker. |

---

## Yêu cầu & Biên dịch / Prerequisites & Build

- **Runtime:** AutoCAD Plant 3D 2026 (`.NET 8.0`, x64) hoặc AutoCAD Plant 3D 2027 (`.NET 10.0`, x64)
- **Build:** `.NET 10 SDK` (hoặc `.NET 8 SDK` nếu chỉ build `net8.0-windows`); tự động tải `AutoCAD.NET 25.1.0` (`net8.0-windows`) và `AutoCAD.NET 26.0.0` (`net10.0-windows`) qua NuGet — không phụ thuộc đường dẫn cài đặt cục bộ.

```powershell
# Build cả 2 target (Plant 3D 2026 net8.0 + Plant 3D 2027 net10.0)
dotnet build Plant3DSupportChecker.sln -c Release

# Chạy toàn bộ 38 unit tests xUnit trên cả .NET 8.0 và .NET 10.0
dotnet test tests\Plant3DSupportChecker.Tests\Plant3DSupportChecker.Tests.csproj -c Release --no-build

# Đóng gói .bundle đa phiên bản (và tùy chọn cài tự động vào %APPDATA%\Autodesk\ApplicationPlugins)
powershell -ExecutionPolicy Bypass -File packaging\deploy-bundle.ps1 -Configuration Release -CreateZip -InstallToAppData
```

### Nạp nhanh bằng `NETLOAD`
- **Plant 3D 2026 (`.NET 8.0`):** `src\Plant3DSupportChecker\bin\Release\net8.0-windows\Plant3DSupportChecker.dll`
- **Plant 3D 2027 (`.NET 10.0`):** `src\Plant3DSupportChecker\bin\Release\net10.0-windows\Plant3DSupportChecker.dll`

---

## Cấu trúc dự án / Project Structure

```text
├── Plant3DSupportChecker.sln
├── src/Plant3DSupportChecker/
│   ├── Plant3DSupportChecker.csproj       # Multi-target net8.0-windows & net10.0-windows
│   ├── PluginEntry.cs                     # CHECKSUPPORT / CHECKSUPPORT_SCAN / CHECKSUPPORT_CLOSE
│   ├── Core/                              # Pure C# geometry, SpatialGrid2D, CheckPolicy, BFS Solver, CSV
│   ├── Models/                            # CheckOptions, Support/Structure/Frame results & summaries
│   ├── Services/                          # RxClassInspector, DrawingCollector, SolidGeometryHelper,
│   │                                      # SolidPairAnalyzer, SupportCheckEngine, FrameCheckEngine,
│   │                                      # ClashMarkerService, ViewNavigationService
│   └── UI/                                # SupportCheckControl, FrameCheckWorkspaceControl, SupportCheckPalette
├── tests/Plant3DSupportChecker.Tests/     # 38 xUnit tests (net8.0 & net10.0)
├── packaging/                             # PackageContents.xml (v2.0.0) & deploy-bundle.ps1
└── docs/HUONG_DAN_SU_DUNG.md              # Tài liệu hướng dẫn chi tiết tiếng Việt
```

---

## Tài liệu / Documentation

Xem hướng dẫn cài đặt, giải thích đầy đủ toàn bộ thông số và quy trình sử dụng chi tiết tại [docs/HUONG_DAN_SU_DUNG.md](docs/HUONG_DAN_SU_DUNG.md).
