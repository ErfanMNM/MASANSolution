# Kế hoạch kiểm tra ứng dụng 3D

Chỉ kiểm tra ứng dụng minh họa trong thư mục này, không chạy hệ thống sản xuất.

| Tính năng / trạng thái | Kiểm tra chức năng | Kiểm tra hình ảnh / bằng chứng |
| --- | --- | --- |
| Mở trang và scene | Không lỗi module/WebGL; đúng phiên bản Three.js 0.170.0 | Ảnh desktop ban đầu: băng tải, chai, hai camera, PLC, bộ loại, hai thùng |
| Chạy / tạm dừng / đặt lại | Click thật; bộ đếm tăng, đóng băng và trở về 0; mặc định 100 ms, PLC 30 ms | Ảnh đang chạy, trạng thái nút và số liệu |
| Khoảng cách cấp chai | Range bằng phím; 100 ms = 600 chai/phút; chỉnh và trả về | Nhãn hiện giá trị đúng |
| Tốc độ 0,25× đến 4× | Select thật; chu kỳ mô phỏng tăng theo tốc độ, pause vẫn đứng | Nhãn chọn dễ đọc |
| Camera chính lỗi / mã trùng / mất ACK PLC | Click từng lỗi; chai kế tiếp áp dụng một lần; reject tăng; mất ACK không treo tuyến | Nhật ký có lý do, chai đỏ vào khay |
| PLC 100 ms / trên 100 ms | Kiểm tra biên ACK; độ trễ 300–500 ms gây pending, deadline loại an toàn; giảm độ trễ và đặt lại phục hồi | Ảnh cảnh báo backlog và bộ đếm pending |
| Đóng thùng 24 chai, hai làn | Chạy đủ 48 chai đạt; counts và lane fill khớp | Thùng và tiến trình A/B nhìn rõ |
| Góc toàn cảnh / từ trên / cận PLC | Click mỗi preset và quay lại; kéo orbit, wheel zoom | Ảnh góc nhìn đổi, vật thể không mất |
| Responsive | Desktop 1440×1000, mobile 390×844; không tràn ngang | Ảnh desktop/mobile và kiểm tra viewport |
| Tính nhất quán | produced = placed + rejects + inflight; cartons×24 + laneA + laneB = placed | Kiểm tra mô hình độc lập và UI sau tương tác |
| Thăm dò ngoài luồng | Chèn nhiều lỗi khi pause; reset trong backlog; tăng tốc rồi đổi latency; thu nhỏ cửa sổ | Không trạng thái cũ rò sau reset, không nhãn cắt/đè |

Khi chạy kiểm tra, lưu kết quả vào `qa-model-results.json`, `qa-browser-results.json` và ảnh chụp cục bộ theo bảng trên. Các output này không được đưa vào Git; repository chỉ chứa mã nguồn kiểm tra mô hình và kế hoạch kiểm tra giao diện.
