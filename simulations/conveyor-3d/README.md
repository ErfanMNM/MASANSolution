# Mô phỏng dây chuyền 3D

Ứng dụng minh họa độc lập bằng Three.js, chạy hoàn toàn cục bộ. Không kết nối camera, PLC, MES hoặc cơ sở dữ liệu thật; không tải mã nguồn từ repository sản xuất lúc chạy.

## Mở ứng dụng

Cần Python 3 để mở server cục bộ. Mở PowerShell trong thư mục `simulations/conveyor-3d` và chạy:

```powershell
python serve.py --port 8768
```

Sau đó mở [http://127.0.0.1:8768](http://127.0.0.1:8768) trong Chrome, Edge hoặc trình duyệt Codex có WebGL. Server chỉ bind `127.0.0.1` và chỉ phục vụ thư mục chứa `serve.py`. File `.js`/`.mjs` được gán MIME JavaScript rõ ràng để tránh cấu hình registry Windows nhận nhầm thành text/plain.

Chạy nền không hiện cửa sổ bằng `powershell -ExecutionPolicy Bypass -File .\start.ps1`; script lưu PID và log ngay trong thư mục ứng dụng. Không mở trực tiếp `index.html` bằng file:// vì trình duyệt chặn ES modules từ file cục bộ.

## Điều khiển

- **Chạy mô phỏng / Tạm dừng**: dừng đồng thời đồng hồ, sản phẩm và hàng đợi; tab bị ẩn cũng tự tạm dừng.
- **Đặt lại**: xóa số liệu, lỗi đã lên lịch, sản phẩm và backlog; trả về 100 ms/chai, PLC 30 ms, tốc độ 1×.
- **Khoảng cách cấp chai**: mặc định 100 ms tương ứng 600 chai/phút theo đồng hồ mô hình; chỉnh 50–500 ms.
- **Tốc độ mô phỏng**: 0,25×, 0,5×, 1×, 2× và 4×. Độ mượt hình ảnh phụ thuộc WebGL; tốc độ này không phải phép đo hiệu năng hệ thống thật.
- **Lỗi camera chính / Mã trùng / Mất ACK PLC**: xếp lỗi vào hàng đợi; mỗi click áp dụng đúng một lần cho chai được cấp kế tiếp. Có thể lên lịch khi đang dừng.
- **Độ trễ PLC**: 0–500 ms; áp dụng cho các lệnh mới. PLC xử lý nối tiếp, vì vậy thời gian chờ cũng nằm trong hạn ACK 100 ms. ACK đúng 100 ms được chấp nhận; quá hạn sẽ loại an toàn và ACK đến muộn không thể đổi kết quả.
- **Góc nhìn**: Toàn cảnh, Từ trên, Cận PLC; kéo để xoay và cuộn để zoom. Trên điện thoại: một ngón xoay, hai ngón thu phóng.

## Quy tắc mô hình

Đồng hồ bước cố định 5 ms, không có xác suất lỗi ngẫu nhiên. Camera chính đọc tại tuổi chai 600 ms, camera phụ tại 1100 ms; các mốc chuyển động được kéo dài để dễ quan sát, không đại diện latency đo được ở Task 1. Camera phụ xác nhận các sản phẩm có mã hợp lệ. Mỗi sản phẩm đều có lệnh PLC để quyết định đi thùng hoặc đi khay loại. Mất ACK được giả lập bằng một lệnh chiếm PLC ít nhất 250 ms, nên có thể làm các chai theo sau cũng trễ.

Chai được chấp nhận luân phiên vào A/B. Mỗi làn đủ 24 chai mới tăng bộ đếm thùng rồi bắt đầu thùng mới. Khay loại chỉ tăng khi chai thực sự tới khay. Vỏ thùng dự phòng ở cuối tuyến không nằm trong bộ đếm thùng mới.

Hai bất biến chính:

```text
Đã cấp = Đã vào thùng + Đã loại + Chai trên tuyến
Đã vào thùng = 24 × Thùng hoàn tất + Chai lẻ làn A + Chai lẻ làn B
```

**Chờ ACK PLC** gồm lệnh đang xử lý và lệnh xếp hàng, kể cả lệnh đã hết hạn nhưng PLC chưa xử lý xong. Vì vậy pending có thể lớn hơn số chai đang còn trên băng tải.

## Phiên bản và nguồn đã xác minh

Three.js khóa phiên bản **0.170.0 / r170**, giấy phép MIT, lưu trong `vendor/three.module.js`; OrbitControls được lấy từ cùng phiên bản, giấy phép ở `vendor/LICENSE.three.txt`. Đã kiểm tra metadata chính thức qua npm registry trả `name=three`, `version=0.170.0`, `license=MIT`; browser thực tế trả `THREE.REVISION=170`.

- [Metadata package 0.170.0 của npm](https://registry.npmjs.org/three/0.170.0)
- [Package của release r170 trong repository chính thức](https://github.com/mrdoob/three.js/blob/r170/package.json)
- [Tài liệu OrbitControls chính thức: import, xoay, zoom, cập nhật controls](https://threejs.org/docs/pages/OrbitControls.html)
- [OrbitControls nguồn chính thức r170](https://github.com/mrdoob/three.js/blob/r170/examples/jsm/controls/OrbitControls.js)

Các file vendor lấy qua đường dẫn jsDelivr khóa `three@0.170.0`; không dùng `latest`. Khi mở app không cần mạng Internet vì toàn bộ thư viện, texture hình học và giao diện đã ở cục bộ.

## Kiểm tra

```powershell
node qa-model.mjs
```

Lệnh trên cần Node.js và sinh `qa-model-results.json` cục bộ. Bộ kiểm tra mô hình có 5 nhóm; kế hoạch kiểm tra giao diện bằng trình duyệt ở [QA.md](QA.md).

Tại checkpoint ngày 30/11/2026, mô hình đạt 5/5 nhóm; giao diện đã được kiểm tra trong Chrome bằng Playwright với 13 nhóm tương tác và không có lỗi JavaScript. Ảnh, JSON kết quả, PID và log của lần chạy không được đưa vào repository; chúng được `.gitignore` loại trừ. Không cộng các kiểm tra minh họa này vào số test production của ứng dụng C#.

[Báo cáo rà soát và giới hạn kiểm thử](../../reports/2026-11-30-nt-new-audit.md).
