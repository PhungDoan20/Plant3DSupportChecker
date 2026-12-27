# Hướng dẫn sử dụng Plant3DSupportChecker (v2.0.0)

*(Tài liệu đối chiếu trực tiếp với mã nguồn `SupportCheckControl.cs`, `FrameCheckWorkspaceControl.cs`, `SupportCheckPalette.cs`, `FrameCheckModels.cs`, `FrameCheckEngine.cs`, `ClashMarkerService.cs` và `PluginEntry.cs`)*

---

## 1. Giới thiệu & Cài đặt

**Plant3DSupportChecker v2.0.0** là plugin .NET (`x64`) cho **AutoCAD Plant 3D 2026 (`.NET 8.0`)** và **AutoCAD Plant 3D 2027 (`.NET 10.0`)** cung cấp bộ **3 công cụ kiểm tra toàn diện** cho hệ thống Pipe Support và kết cấu thép phụ trợ (*Auxiliary Support Steel*) trên cùng một giao diện dockable **3 Tab (`PaletteSet`)**:

1. **Tab 1 — `1. Support → Structure`**: Kiểm tra toàn bộ **Pipe Support** có đang nằm lên trên thanh Structure theo phương đứng `-Z` hay không (hỗ trợ cả Structure trong Current DWG và XREF).
2. **Tab 2 — `2. Structure → Frame (Liên kết)`**: Kiểm tra toàn bộ thanh **Structure phụ trợ** trong bản vẽ hiện tại có đang **liên kết với Khung Frame** (nằm trong các file **XREF** dựng bằng `3DSolid` / `Block` lồng nhau) hay không — hỗ trợ cả **liên kết trực tiếp** lẫn **liên kết gián tiếp qua cụm/chuỗi thép phụ** bằng thuật toán đồ thị **BFS**.
3. **Tab 3 — `3. Structure ↔ Frame (Va chạm)`**: Phát hiện các thanh **Structure phụ trợ bị đâm xuyên / va chạm cứng (Hard Clash)** vào khối `3DSolid` / `Block` của Khung Frame XREF vượt quá dung sai `Clash Tol (mm)`, tách biệt rõ ràng giữa **chạm mặt khít để liên kết** và **đâm xuyên gây clash**, đo **độ sâu xuyên thấu (mm)** và **thể tích va chạm (cm³)**, kèm **Zoom sát điểm va chạm** và **3D Clash Marker tạm thời (`TransientManager`)** không làm bẩn file DWG.

### Cách nạp vào Plant 3D

| Cách nạp | Hướng dẫn |
|---|---|
| **Cách 1: `NETLOAD` trực tiếp** | Gõ lệnh `NETLOAD` trên Plant 3D:<br>• **Plant 3D 2026 (`.NET 8.0`):** chọn `src\Plant3DSupportChecker\bin\Release\net8.0-windows\Plant3DSupportChecker.dll`<br>• **Plant 3D 2027 (`.NET 10.0`):** chọn `src\Plant3DSupportChecker\bin\Release\net10.0-windows\Plant3DSupportChecker.dll` |
| **Cách 2: Tự động nạp qua `.bundle` (khuyên dùng)** | Copy thư mục `dist\Plant3DSupportChecker.bundle` (hoặc giải nén `dist\Plant3DSupportChecker.bundle.zip`) vào `%APPDATA%\Autodesk\ApplicationPlugins\`, hoặc chạy:<br>`powershell -ExecutionPolicy Bypass -File "packaging\deploy-bundle.ps1" -Configuration Release -InstallToAppData`<br>Sau đó khởi động lại Plant 3D — gói v2.0.0 tự động chọn đúng DLL cho 2026 (`R25.1`) hoặc 2027 (`R26.0`). |

---

## 2. Danh sách lệnh AutoCAD & Giao diện 3 Tab

| Lệnh | Chức năng |
|---|---|
| `CHECKSUPPORT` | Mở cửa sổ **Kiểm tra Support & Khung Frame** (không tự quét ngay, tự động tải danh sách XREF đang gắn). |
| `CHECKSUPPORT_SCAN` | Mở cửa sổ kiểm tra, chuyển về **Tab 1 (`Support → Structure`)** và **tự động chạy quét toàn bộ** ngay lập tức. |
| `CHECKSUPPORT_CLOSE` | Ẩn/đóng cửa sổ kiểm tra và **tự động xóa sạch 3D Clash Marker** trên viewport. |

> **Lưu ý về PaletteSet 3 Tab:**
> - Bảng kiểm tra chạy song song (**modeless**), kích thước khởi tạo `840×600` (tối thiểu `520×460`), có thể dock trái/phải/dưới màn hình để vừa xem danh sách lỗi vừa xoay model, kéo sửa support/thanh thép.
> - **Tab 2** và **Tab 3** **dùng chung một thanh cấu hình Khung Frame XREF và một nút `Quét Liên kết & Va chạm`**: chỉ cần quét **1 lần duy nhất**, plugin sẽ tự động tính toán và đổ đồng thời kết quả cho cả Tab 2 (Liên kết) lẫn Tab 3 (Va chạm), tiết kiệm ~50% thời gian xử lý 3D Solid.
> - Khi bạn chuyển sang bản vẽ khác (`DocumentActivated`), đóng PaletteSet, quét lại hoặc bấm **Xóa Marker**, toàn bộ **3D Marker tạm thời** đều tự động được dọn sạch và danh sách XREF tự làm mới theo bản vẽ đang mở.

---

## 3. Tab 1 — `1. Support → Structure` (Kiểm tra Support tựa lên Structure)

### 3.1. Thông số cấu hình Tab 1

#### Hàng 1: Nút chức năng chính & Dung sai theo phương đứng (`-Z`)

| Thành phần | Giá trị mặc định (Miền giá trị) | Ý nghĩa & Cách hoạt động |
|---|---|---|
| **Quét toàn bộ** | Nút bấm | Quét tất cả Pipe Support trong `ModelSpace` hiện tại và đối chiếu với các thanh Structure (trong bản vẽ hiện tại và/hoặc XREF). |
| **Kiểm tra lại** | Nút bấm | Chỉ chạy kiểm tra lại các dòng Support đang được chọn trong bảng ngay sau khi bạn chỉnh sửa model. |
| **Gap Tol (mm)** | `10.0` (`0.0 – 500.0`, bước `1.0`) | **Dung sai hở phía dưới:** Khoảng hở tối đa cho phép giữa đáy Support (`supMinZ`) và mặt trên thanh Structure bên dưới (`hở ≤ Gap Tol` → **Đạt**; `hở > Gap Tol` → **Thiếu Structure**). |
| **Embed Tol (mm)** | `25.0` (`0.0 – 500.0`, bước `5.0`) | **Dung sai ăn sâu / lún vào thép:** Độ sâu tối đa đáy Support được phép lún xuống mặt trên cánh dầm mà vẫn tính là đang tựa lên thanh đó. Vùng thăm dò `-Z` là `Z ∈ [supMinZ - GapTol, supMinZ + EmbedTol]`. |
| **Dò dưới (mm)** | `1000` (`50 – 5000`, bước `100`) | **Tầm dò thanh thép gần nhất bên dưới:** Chỉ chạy cho các support bị báo *Thiếu Structure* để đo khoảng hở thực tế tới thanh thép gần nhất (không làm thay đổi kết luận Đạt/Lỗi). |

*(Hai tham số nội bộ tối ưu sẵn trong `CheckOptions.cs`: `HorizontalToleranceMm = 2.0 mm` và `BottomBandHeightMm = 25.0 mm` để trích xuất đúng phần đế/chân support).*

#### Hàng 2 & 3: Phạm vi quét & Bộ lọc nâng cao Tab 1

| Thành phần | Mặc định | Ý nghĩa |
|---|---|---|
| **Quét cả XREF** | Bật (`✓`) | Quét thêm thanh kết cấu nằm trong toàn bộ XREF gắn trong bản vẽ (hỗ trợ XREF lồng nhau, xoay/dịch tọa độ và `XCLIP`). |
| **Plant 3D Structure** | Bật (`✓`) | Quét kết cấu gốc của AutoCAD Plant 3D (`AcPpDb3dStructureMember`, `StructurePlate`, `StructureGrating`, `StructureFooting`). |
| **Advance Steel** | Bật (`✓`) | Quét kết cấu từ Advance Steel (`AstBeam`, `AstPlate`, `AstGrating`, `AstConcrete*`...). |
| **3D Solid thường** | Bật (`✓`) | Quét thêm các khối `Solid3d` AutoCAD thông thường. |
| **Bỏ qua Layer ẩn/đóng băng** | Bật (`✓`) | Bỏ qua đối tượng nằm trên layer đang `Off` hoặc `Frozen` (kể cả `XrefName\|LayerName`). |
| **Lọc Layer thép** | Trống *(tất cả)* | Lọc Layer Structure theo từ khóa con (phân cách bằng `,`, `;` hoặc `\|`, VD: `STR, STEEL`). |
| **Loại trừ Support** | Trống *(không loại)* | Bỏ qua các Support có Layer hoặc Tag/Mô tả chứa từ khóa (VD: `HANGER, SPRING, ROD`). |

### 3.2. Các cột bảng kết quả & Điều hướng Tab 1

- **9 cột hiển thị:** `Trạng thái`, `Handle`, `Tag / Mô tả`, `Layer`, `Đáy Z (mm)`, `Hở dưới (mm)`, `Thanh thép dưới`, `Nguồn (DWG/XREF)`, `Ghi chú`.
- **Điều hướng:** Lọc mặc định `Chỉ thiếu Structure` + tìm kiếm nhanh + **Zoom & Select** (hoặc double-click / Enter) + **◀ Trước / Tiếp ▶** + **Xuất CSV** (UTF-8 BOM, gồm thêm tọa độ `WCS_X`, `WCS_Y`).

---

## 4. Cấu hình chung cho Tab 2 & Tab 3 (Khung Frame XREF)

### 4.1. Khung chọn file XREF Khung Frame (`CheckedListBox`)

Phân định vai trò đối tượng cho bài toán Structure ↔ Khung Frame:
- **Structure phụ trợ (*Auxiliary Steel*):** Toàn bộ thanh thép kết cấu nằm trong **`ModelSpace` của bản vẽ hiện tại** (không lấy từ XREF).
- **Khung Frame (*Main Frame*):** Toàn bộ khối **`3DSolid`** và **`Block` lồng nhau** (cộng thêm Plant 3D/Advance Steel nếu có) nằm trong các **file XREF được bạn tích chọn** trong danh sách `Khung Frame XREF`.

| Thành phần | Chức năng |
|---|---|
| **Danh sách XREF (`CheckedListBox`)** | Liệt kê toàn bộ file XREF đang gắn trong bản vẽ hiện tại (chỉ cần click 1 lần để tích/bỏ tích). Các XREF đang bị Unload hoặc chưa Resolve sẽ hiển thị nhãn trạng thái rõ ràng để bạn nhận biết. |
| **Làm mới XREF** | Quét lại bảng XREF của bản vẽ hiện tại (dùng ngay sau khi bạn vừa `XREF` Attach / Reload / Detach file khung chính mà không cần đóng bảng). Giữ nguyên trạng thái tích chọn của các XREF đã chọn trước đó. |
| **Chọn tất / Bỏ chọn** | Tích chọn nhanh toàn bộ hoặc bỏ chọn toàn bộ danh sách XREF. |

> **Mẹo quan trọng:** Chỉ tích chọn các file XREF chứa **Khung Frame kết cấu chính** (VD: `MAIN-FRAME`, `STR-RACK-01`). Không tích các file XREF Piping/Equipment để tránh nhận nhầm bồn bể/đường ống là khung kết cấu và giúp tốc độ quét nhanh nhất.

### 4.2. Thông số kiểm tra Liên kết & Va chạm

| Thành phần | Giá trị mặc định (Miền giá trị) | Ý nghĩa & Cách hoạt động |
|---|---|---|
| **Quét Liên kết & Va chạm** | Nút chính (xanh) | Chạy **1 lượt quét duy nhất** cho cả Tab 2 (Liên kết Structure → Frame) và Tab 3 (Va chạm Structure ↔ Frame). |
| **Kiểm tra lại** | Nút bấm | Chỉ kiểm tra lại các thanh Structure đang được chọn trên bảng hiện hành (Tab 2 hoặc Tab 3) sau khi bạn vừa kéo/cắt sửa thanh thép trên model, tự động cập nhật đồng bộ cả hai bảng và xóa 3D Marker cũ. |
| **Connect Tol (mm)** | `5.0` (`0.0 – 200.0`, bước `1.0`) | **Dung sai liên kết (khoảng hở tối đa vẫn tính là chạm):** Khoảng hở lớn nhất cho phép giữa thanh Structure và Khung Frame (hoặc giữa 2 thanh thép phụ với nhau) để được xem là **có liên kết**. Plugin sử dụng thuật toán dịch chuyển vi mô 6 hướng (`±X, ±Y, ±Z` theo `Connect Tol`) kết hợp `Solid3d.CheckInterference` nên phát hiện chính xác cả các mối nối chạm mặt khít (`gap = 0 mm`) lẫn hở nhỏ trong dung sai. |
| **Clash Tol (mm)** | `2.0` (`0.0 – 200.0`, bước `0.5`) | **Dung sai va chạm xuyên thấu:** Độ sâu đâm xuyên tối thiểu giữa thanh Structure và phần tử Khung Frame để bị đánh dấu là **Va chạm cứng (Hard Clash)**. Phần mềm cắt giao khối thực (`BoolIntersect`) để đo độ sâu xuyên thấu `min(dx, dy, dz)` và thể tích phần giao (`MinClashVolume = 10.0 mm³`):<br>• Nếu `độ sâu xuyên > Clash Tol` **VÀ** `thể tích ≥ 10 mm³` → báo **Va chạm (Hard Clash)** ở Tab 3.<br>• Nếu chỉ chạm mặt khít hoặc lún rất nhẹ (`≤ Clash Tol`) → tính là **Liên kết khít** ở Tab 2 và **KHÔNG báo va chạm giả** ở Tab 3! |
| **Liên kết gián tiếp qua cụm thép** | Bật (`✓`) | Kích hoạt thuật toán đồ thị **BFS (Breadth-First Search)** để lần theo chuỗi nối giữa các thanh thép phụ trợ:<br>• Thanh chạm thẳng vào Khung Frame → `Liên kết trực tiếp` (`0 bậc`).<br>• Thanh hàn vào thanh phụ khác, và thanh đó nối về Khung Frame (VD: xà ngang đỡ ống hàn vào 2 trụ đứng → 2 trụ đứng hàn vào dầm Frame chữ H/L) → `Liên kết gián tiếp` (`1 bậc`, `2 bậc`...).<br>• Cụm nhiều thanh phụ hàn với nhau nhưng **không thanh nào chạm Khung Frame** → toàn bộ cụm bị báo đỏ **`Chưa liên kết Frame`**.<br>• Nếu tắt checkbox này: chỉ các thanh chạm trực tiếp Khung Frame mới đạt. |
| **Plant 3D Structure** | Bật (`✓`) | Bao gồm thanh Structure Plant 3D trong `ModelSpace` hiện tại vào danh sách cần kiểm tra. |
| **Advance Steel** | Bật (`✓`) | Bao gồm thanh thép Advance Steel trong `ModelSpace` hiện tại vào danh sách cần kiểm tra. |
| **3D Solid thường** | Bật (`✓`) | Bao gồm khối `Solid3d` thường trong `ModelSpace` hiện tại (nên kết hợp ô *Lọc Layer Structure* nếu bản vẽ có nhiều Solid3d không phải thép phụ). |
| **Bỏ qua Layer ẩn/đóng băng** | Bật (`✓`) | Bỏ qua cả Structure lẫn phần tử Frame XREF nằm trên Layer đang `Off` hoặc `Frozen`. |
| **Hiện Marker 3D va chạm** | Bật (`✓`) | Tự động vẽ **3D Clash Marker** tạm thời (`TransientManager`) tại vùng giao cắt khi bấm **Zoom điểm va chạm** ở Tab 3. Tắt checkbox này sẽ lập tức ẩn/xóa marker hiện tại. |
| **Lọc Layer Structure** | Trống *(tất cả)* | Lọc các thanh Structure phụ trợ trong bản vẽ hiện tại theo từ khóa tên Layer (phân cách bằng `,`, `;` hoặc `\|`, VD: `STR, AUX`). |
| **Lọc Layer Frame** | Trống *(tất cả)* | Lọc các phần tử thuộc Khung Frame XREF theo từ khóa tên Layer (VD: `FRAME, MAIN, COL`). |

---

## 5. Tab 2 — `2. Structure → Frame (Liên kết)`

### 5.1. Thanh KPI & Bộ lọc Tab 2

- **KPI:** `Tổng Structure`, `Chưa liên kết` (đỏ), `Trực tiếp` (xanh lá), `Gián tiếp` (xanh lam), `Cảnh báo` (vàng cam), `Va chạm (Tab 3)` (tím — giúp bạn biết ngay số clash phát hiện ở Tab 3 mà chưa cần chuyển tab), cùng link `⚠ N cảnh báo quét (xem)` nếu có XREF Unload hoặc thép ở chế độ Line.
- **Bộ lọc hiển thị:** Mặc định là **`Chỉ chưa liên kết Frame`** để tập trung sửa ngay các thanh bị lơ lửng; có thể đổi sang `Tất cả`, `Chỉ Trực tiếp`, `Chỉ Gián tiếp`, hoặc `Chỉ Cảnh báo`.
- **Nút điều hướng:** `Zoom & Select` (double-click hoặc Enter), `◀ Trước`, `Tiếp ▶`, `Xuất CSV`.

### 5.2. Ý nghĩa 9 cột trong bảng kết quả Tab 2 & Màu sắc

| STT | Tên cột | Ý nghĩa |
|---|---|---|
| 1 | **Trạng thái** | Kết luận liên kết: `Chưa liên kết Frame`, `Trực tiếp (Đạt)`, `Gián tiếp (Đạt)`, hoặc `Cảnh báo (Kiểm tra tay)`. |
| 2 | **Handle** | Mã định danh hex của thanh Structure phụ trợ trong DWG hiện tại. |
| 3 | **Thanh Structure** | Tên/tiết diện thanh thép phụ trợ (VD: `L75x75x6`, `C150`, `3D Solid`). |
| 4 | **Layer** | Tên Layer chứa thanh Structure phụ trợ. |
| 5 | **Số bậc (Hops)** | Độ dài đường nối ngắn nhất về Khung Frame:<br>• `0 (Trực tiếp)` = chạm trực tiếp Khung Frame.<br>• `1 thanh phụ`, `2 thanh phụ`... = truyền lực gián tiếp qua `1`, `2`... thanh thép phụ.<br>• `-` = không có đường nối nào tới Khung Frame. |
| 6 | **Khung Frame liên kết** | Tên phần tử Khung Frame (hoặc đường dẫn Block lồng nhau, VD: `Block: MAIN_COL`) mà thanh này neo vào (trực tiếp hoặc thông qua chuỗi thép phụ). |
| 7 | **File XREF** | Tên file XREF chứa Khung Frame neo vào. |
| 8 | **Chuỗi liên kết** | Mô tả rõ đường dẫn liên thông BFS (VD: `Trực tiếp → MAIN_COL` hoặc `Qua 1 thanh (Handle 3A2F) → FRAME-01`). |
| 9 | **Ghi chú** | Giải thích chi tiết trạng thái hoặc cảnh báo hình học (nếu có). |

**Quy ước màu dòng Tab 2:**
- **Hồng nhạt / chữ đỏ đậm:** `Chưa liên kết Frame` (thanh thép hoặc cả cụm thép đang bị lơ lửng/hở vượt `Connect Tol`).
- **Xanh lá nhạt / chữ xanh đậm:** `Trực tiếp` (chạm thẳng vào Khung Frame).
- **Xanh lam nhạt / chữ xanh dương đậm:** `Gián tiếp` (nối về Khung Frame thông qua cụm/chuỗi thép phụ).
- **Vàng nhạt / chữ nâu cam:** `Cảnh báo` (thanh thép ở chế độ Line/Symbol hoặc lỗi dựng Solid3d phải fallback AABB — cần kiểm tra trực quan).

---

## 6. Tab 3 — `3. Structure ↔ Frame (Va chạm)`

### 6.1. Cơ chế 3D Clash Marker (`TransientManager`)

Khi bạn bấm **Zoom điểm va chạm** (hoặc **double-click** một dòng va chạm, hoặc bấm **◀ Trước / Tiếp ▶**) trong khi bật checkbox **Hiện Marker 3D va chạm**:
- Plugin zoom 3D giữ nguyên góc nhìn Isometric/Perspective hiện tại vào đúng **vùng đâm xuyên `ClashBoxWcs`** (khung tối thiểu `800 mm` để thấy rõ giao điểm giữa thanh thép phụ và dầm/cột Khung Frame), đồng thời **chọn sẵn thanh Structure (`SetImpliedSelection`)**.
- Plugin vẽ **hộp khung dây màu đỏ (`ColorIndex = 1`)** bao quanh đúng vùng va chạm kèm **chữ thập tâm 3D màu vàng (`ColorIndex = 2`)** bằng `Autodesk.AutoCAD.GraphicsInterface.TransientManager` (`DirectTopmost`):
  - **Không ghi bất kỳ đối tượng nào vào database DWG**, không sinh lệnh Undo, không bao giờ lưu nhầm rác vào file bản vẽ.
  - Tự động xóa khi bấm nút **Xóa Marker**, bỏ tích *Hiện Marker 3D va chạm*, quét lại, kiểm tra lại, chuyển bản vẽ hoặc đóng PaletteSet.

### 6.2. Thanh KPI, Nút thao tác & 10 cột bảng kết quả Tab 3

- **KPI:** `Tổng va chạm`, `Va chạm cứng (Hard Clash)`, `Cảnh báo hình học`, `Thanh Structure bị clash`, `Phần tử Frame đã quét`.
- **Nút thao tác:**
  - **Zoom điểm va chạm** *(đỏ — mặc định khi double-click / Enter / ◀ Trước / Tiếp ▶)*: Zoom sát điểm đâm xuyên + hiện 3D Marker + chọn sẵn thanh Structure.
  - **Zoom thanh thép** *(xanh lá)*: Zoom bao quát toàn bộ chiều dài thanh Structure bị va chạm để dễ nhìn tổng thể và kéo cắt.
  - **Xóa Marker**: Xóa ngay toàn bộ 3D Marker tạm thời trên viewport.
  - **Xuất CSV**: Xuất toàn bộ (hoặc kết quả đang lọc) ra file CSV UTF-8 BOM gồm thêm tọa độ tâm va chạm `TamVaCham_X`, `TamVaCham_Y`, `TamVaCham_Z`.

| STT | Tên cột | Ý nghĩa |
|---|---|---|
| 1 | **Mức độ** | `Va chạm` [đỏ] hoặc `Cảnh báo hình học` [vàng] (khi `BoolIntersect` gặp lỗi dựng hình học và fallback theo phần giao AABB). |
| 2 | **Handle** | Mã Handle hex của thanh Structure phụ trợ gây va chạm. |
| 3 | **Thanh Structure** | Tên/tiết diện thanh Structure phụ trợ. |
| 4 | **Layer** | Layer của thanh Structure phụ trợ. |
| 5 | **Độ sâu xuyên (mm)** | Bề dày/độ sâu xuyên thấu nhỏ nhất `min(dx, dy, dz)` của khối giao cắt `BoolIntersect`, quy đổi chính xác sang `mm`. |
| 6 | **Thể tích (cm³)** | Thể tích thực của phần đâm xuyên (`MassProperties.Volume`), quy đổi sang `cm³`. |
| 7 | **Phần tử Frame (Block/Solid)** | Tên khối `3DSolid` hoặc đường dẫn `Block` lồng nhau bên trong XREF Khung Frame bị đâm xuyên (VD: `Block: MAIN_COL > 3D Solid`). |
| 8 | **File XREF** | Tên file XREF chứa phần tử Khung Frame bị va chạm. |
| 9 | **Layer Frame** | Layer thực tế của phần tử Khung Frame trong XREF. |
| 10 | **Ghi chú** | Thông tin bổ sung về va chạm hoặc cảnh báo fallback. |

---

## 7. Quy trình làm việc chuẩn & Bộ thông số khuyến nghị

### Quy trình kiểm tra trọn gói 3 bước (v2.0.0)
1. **Bước 1 (Tab 1 — Support → Structure):** Chạy `CHECKSUPPORT_SCAN` (hoặc bấm *Quét toàn bộ* ở Tab 1) → xử lý dứt điểm các Pipe Support chưa có thanh Structure đỡ phía dưới.
2. **Bước 2 (Tab 2 — Structure → Frame Liên kết):** Chuyển sang Tab 2 → tích chọn đúng file **XREF Khung Frame** trong danh sách XREF → bấm **Quét Liên kết & Va chạm** → lọc `Chỉ chưa liên kết Frame` → dùng `◀ Trước / Tiếp ▶` kéo các thanh Structure bị hở/lơ lửng chạm vào Khung Frame hoặc nối vào cụm thép phụ → bấm **Kiểm tra lại** xác nhận chuyển xanh.
3. **Bước 3 (Tab 3 — Structure ↔ Frame Va chạm):** Chuyển sang Tab 3 (kết quả đã có sẵn từ lượt quét Bước 2!) → double-click từng dòng va chạm để zoom sát điểm đâm xuyên kèm **3D Marker đỏ** → cắt ngắn/dịch chuyển thanh Structure phụ khỏi khối Frame → bấm **Kiểm tra lại** để xác nhận hết clash → bấm **Xuất CSV** lưu biên bản QA/QC.

### Bộ thông số khuyến nghị cho Tab 2 & Tab 3

| Tình huống dự án | Connect Tol (mm) | Clash Tol (mm) | Liên kết gián tiếp (BFS) | Lưu ý cài đặt thêm |
|---|---|---|---|---|
| **Dự án Pipe Rack / Skid tiêu chuẩn (khuyên dùng)** | `5.0` | `2.0` | Bật (`✓`) | Tích chọn đúng XREF Khung Frame; bật `Bỏ qua Layer ẩn/đóng băng` (`✓`) và `Hiện Marker 3D va chạm` (`✓`). |
| **Kiểm tra chi tiết chế tạo / bản vẽ Shop (dung sai chặt)** | `2.0 – 3.0` | `1.0` | Bật (`✓`) | Bắt mọi khe hở nhỏ và mọi điểm ăn lẹm > 1 mm vào kết cấu chính. |
| **Kiểm tra nhanh mô hình sơ bộ (Concept / FEED)** | `10.0 – 15.0` | `5.0` | Bật (`✓`) | Giảm cảnh báo với các khe hở dựng hình sơ bộ; chỉ báo các va chạm sâu > 5 mm. |
| **Chỉ kiểm tra các thanh bắt buộc hàn trực tiếp lên Khung Frame** | `5.0` | `2.0` | **Tắt** (`☐`) | Tắt BFS khi bạn muốn phát hiện mọi thanh không gắn trực tiếp lên khung chính. |
| **Bản vẽ có nhiều thiết bị / ống dựng bằng 3D Solid** | `5.0` | `2.0` | Bật (`✓`) | Nhập từ khóa layer thép phụ (VD: `STR, AUX`) vào **Lọc Layer Structure** và/hoặc từ khóa layer khung chính (VD: `FRAME, MAIN`) vào **Lọc Layer Frame**, hoặc bỏ tích **3D Solid thường** nếu thép phụ hoàn toàn là Plant 3D Structure / Advance Steel. |
