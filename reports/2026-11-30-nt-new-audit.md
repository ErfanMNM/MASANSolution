# Rà soát luồng sản xuất NT-NEW — 30/11/2026

Phạm vi: chọn PO, chuẩn bị/phục hồi dữ liệu, camera chính/phụ, carton, gửi PLC, cấu hình/recipe, lưu log và service PO. Toàn bộ kiểm thử dùng mô phỏng hoặc dữ liệu tạm trên máy phát triển; chưa vận hành camera/PLC/cloud thật. Nhịp kiểm tra theo yêu cầu là 100 ms/sản phẩm, tương đương 600 sản phẩm/phút.

## Thay đổi chính

- Chặn chuyển PO/thoát ứng dụng khi còn work; serialize render, dọn cờ khi lỗi UI và revalidate dữ liệu trước Ready.
- Khởi tạo lại schema phụ khi cần, tạo thư mục log và refill đúng nội dung bộ mã thay vì chỉ so số lượng.
- Từ chối read PLC lỗi/null/short và ACK sai ID/quá hạn; bảo vệ biên thùng đầy/resume, mã thùng/owner và parser scanner.
- Kiểm quyền/state trước đổi cấu hình, rollback RAM khi lỗi, ghi file tạm rồi thay file cấu hình chính; sửa namespace/giá trị recipe CS/Duo.
- Flush log bằng sentinel FIFO trước thoát, kể cả entry đã dequeue nhưng còn đang ghi; lỗi storage được báo về caller.
- Chặn SQL null/rỗng trước native sqlite3; kiểm và chuẩn hóa quantity trước cấp mã PO.
- Bổ sung mô hình [dây chuyền Three.js độc lập](../simulations/conveyor-3d/README.md), có lỗi giả lập, backlog PLC và hai làn đóng thùng.

## Kết quả tại checkpoint đã kiểm chứng

Không cộng dồn rerun hoặc cộng các đơn vị khác nhau thành một tổng.

| Bộ kiểm tra | Kết quả |
| --- | --- |
| Workflow chọn PO → sản xuất/dừng/hoàn tất, render và shutdown lỗi/thử lại | 55/55 |
| ProductionHelper compiled với SQLite/temp DB, 200.000 mã mỗi DB | 102/102 checks |
| Camera/PLC production-extracted với boundary giả | 42/42 scenario |
| RenderFlag / carton-scanner / VIP / views | 18/18 / 12/12 nhóm / 8/8 / 9/9 nhóm |
| Desktop, config/recipe/log và transport | 30/30 nhóm |
| Runtime / Python SQL / Node service | 10/10 nhóm / 4/4 / 37/37 |
| JavaScript syntax | 34 file và 34 script không lỗi |
| Build | MASAN Release/Debug x64, QR-MASAN-01/TestApp Release x64 thành công |
| Mô hình 3D | 5/5 nhóm logic, 13 nhóm tương tác trình duyệt, không có pageErrors |

Các harness production-extracted compile thân method thực với UI/DAO/driver giả; chúng không chạy nguyên GUI production. Storage dùng implementation đã compile và SQLite thật trong thư mục tạm. Xem README từng bộ tại `tests/` để biết biên và lệnh chạy; các runner yêu cầu thư mục artifact riêng và quyền giữ build/test slot.

Lượt paced 600 sản phẩm/60 giây: Main600+Sub600 đều Pass, 0 missing/repeated/busy/error/failed-send, 25 thùng đủ24 sản phẩm. Cross-PO/read/Write giả được tiêm2ms mỗi biên. Thời gian từ callback nhận dữ liệu đến hàm gửi PLC trả về:

| Camera | p50 | p95 | p99 | Max |
| --- | ---: | ---: | ---: | ---: |
| Main | 5,5554 ms | 6,5536 ms | 7,8870 ms | 18,7572 ms |
| Sub | 5,5597 ms | 6,6820 ms | 7,4914 ms | 12,8328 ms |

**Lượt paced này tắt chờ ACK timeout.** Các case ACK bật riêng có trong suite42; các percentile trên không chứng nhận throughput khi bật timeout, ACK thật hay tác động cơ khí. Persistence queue trong camera harness chỉ enqueue/giữ, không có consumer ghi đĩa. Tải burst/lookup/transport chậm tích backlog; lock SQLite riêng có thể khiến truy vấn khoảng330ms.

## Kiểm tra bổ sung timeout — chưa sửa trong checkpoint này

- Timer ACK chỉ bắt đầu sau Write và không hủy ReadInt32 đồng bộ. Probe đặt50ms với hai lượt Read150ms trả Error sau khoảng301ms; Write150ms với ACK ngay vẫnPass sau150ms.
- Live ACK loop dùng Sleep1ms cố định, không áp dụng cấu hình polling; cờ log timeout không được đọc trong vòng ACK live.
- Timeout0/âm bị clamp ngầm thành1ms; thiếu validation/ngưỡng trên rõ ràng.
- ACK pending giữ Subbusy: probe10 chai/100ms, timeout500ms, status5 liên tục cho8 busy-reject và2timeout. Đây là tải pending có chủ ý theo chính sách hiện tại; mẫu20chai/100ms ACK ngay đạt20/20, không suy ra mọi trường hợp bật timeout đều lỗi.
- Status999 vẫn được Pass nếu ID đúng. Cần bảng status và route PLC/Duo thực tế trước khi chọn whitelist hoặc đổi mapping.

Probe bổ sung có12 scenario gồm1warmup, không có lỗi ngoài hành vi dự kiến; chỉ characterization qua assembly benchmark đã pin, không phải chứng nhận an toàn thiết kế. Không tự giảm timeout500ms xuống100ms chỉ vì nhịp100ms/sản phẩm: nhịp cấp và cửa sổ ACK là hai thông số cần hợp đồng thiết bị.

## Giới hạn còn lại

TCP stream chưa được chứng nhận reassembly do thiếu contract terminator/length; nguồn ACK PLC1 khi write PLC2 và tập status hợp lệ cần đối chiếu chương trình PLC. Driver receive timeout hiện1000ms có thể vượt timeout ứng dụng. Chưa kiểm DLL serializer cấu hình trên app thật, fsync/mất điện, toàn bộ GUI hoặc mọi handler legacy của solution.

FlushAll chỉ bảo đảm log trước sentinel của mỗi logger; producer/logger/entry phát sinh sau snapshot nằm ngoài hàng rào. Không khẳng định mọi log đến thời điểm process bị kill đều durable. Mô hình 3D có quy tắc riêng, không dùng animation để chứng minh SLA của production.
