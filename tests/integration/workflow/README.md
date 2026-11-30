# Kiểm thử workflow PO bằng source production

**CHỈ MÔ PHỎNG.** Project .NET Framework 4.8 x64 này trích nguyên phương thức từ `PPOInfo.cs` và `FMain.cs`, biên dịch lại trong namespace fixture rồi thực thi các nhánh chọn PO → kiểm tra → lưu → Ready → yêu cầu chạy → dừng → đợi lưu → chạy tiếp. Các counter, enum, `TResult` và biểu thức `HasPendingWork` cũng được trích từ source, không chép lại thuật toán quyết định vào test.

UI controls, DAO/MES/SQLite, log, `LogFlushRegistry`, scheduler, cấu hình và process exit là boundary giả. Không tham chiếu application assembly, không gọi constructor hay entrypoint của ứng dụng, không khởi tạo `Globals` production, không mở WinForms, không đọc/ghi DB thật, không truy cập camera, PLC, mạng hoặc cloud. `Task.Run` được xếp hàng và thực hiện theo lệnh test; `Delay`/`Sleep` không chờ thời gian thật. Vì vậy bộ này kiểm tra logic/state, không đo độ trễ và không tái hiện mọi lịch luồng.

Khi production yêu cầu `Pushing_new_PO_to_PLC` hoặc `Pushing_continue_PO_to_PLC`, bộ test xác minh đúng quyết định rồi đưa tín hiệu hoàn tất khởi động từ boundary ngoài sang `Running`. Nó không kiểm tra ACK hay logic PLC; bộ camera/pipeline sở hữu phần đó. Nhịp mới theo chỉ thị CEO là khoảng **100 ms/sản phẩm = 10 sản phẩm/giây = 600 sản phẩm/phút**, thay mức 90 sản phẩm/phút trước đó. Đây là nhịp đầu vào, chưa phải SLA latency. Bộ workflow không đo pacing hoặc phần cứng.

Chạy **chỉ khi CEO giữ/cấp build/test slot**. Runner yêu cầu output mới ngoài repository, ghi nguồn/hash từng member vào `generated/extraction.json`, ghi thông tin build vào `provenance.json`, tách `bin`/`obj` và tạo `results.json`. Tên phương thức hoặc signature thay đổi sẽ dừng extraction/build để cập nhật fixture rõ ràng. Không có `ProjectReference`, không restore NuGet và không build application.

```powershell
.\tests\integration\workflow\run-workflow.ps1 `
  -ArtifactDirectory 'C:\Users\THUC\source\repos\ErfanMNM\MASANSolution-coordination\nt-new-audit-20261130\artifacts\po-workflow-current-01' `
  -BuildSlotGrant '<chỉ thị slot thực tế của CEO>' `
  -SourceCheckpoint '<HEAD và hash source đang frozen>'
```

Nếu MSBuild không được tìm thấy, truyền `-MsBuild '<đường dẫn MSBuild.exe đầy đủ>'`. Có thể truyền `-Python` và `-SourceRef`; mặc định đọc working tree hiện tại. Source cũ không có helper mới sẽ bị coi là drift, không tự bỏ qua ca test hoặc ghi thành kết quả pass.

Các nhóm kiểm tra:

- PO đầu tiên mở Editing và mở combobox; chọn/render thành công mới được lưu. Database/MES lỗi, render chưa xong, metadata thuộc PO cũ hoặc quantity không hợp lệ phải chặn lưu.
- Render thành công rồi render lại **cùng PO** bị lỗi MES/DB/count phải xóa readiness cũ. Exception khi capture lựa chọn phải trả cờ `IsRender` về false bằng `finally`.
- Số record không đọc được chặn đổi PO. Từng queue persistence/AWS/carton và camera request đã admission phải chặn đổi PO **trước khi reload combobox**.
- Pipeline lưu thật trong source chờ refill trước Save/Ready. Refill hay Save báo lỗi không được trở thành Ready.
- Lỗi/exception khi chuẩn bị và ứng dụng chưa sẵn sàng trả lại khả năng thử chạy. PO mới yêu cầu nhánh start mới; stop còn pending phải giữ Checking_Queue; hết pending mới Ready; record Pass đã lưu phải khôi phục counter và yêu cầu nhánh tiếp tục.
- Lưu ngày sản xuất thất bại giữ chế độ sửa và metadata cũ; thành công khóa lại trường ngày và trở về Ready.
- Nút đóng app phải chặn các trạng thái đang xử lý, từng queue và camera đã admission. Lúc idle phải khóa admission bằng state rồi enqueue closing log → flush → hủy main worker → process exit giả. Flush lỗi không được exit/cancel; state Ready phải được khôi phục để lần thử sau flush và đóng thành công.
- Nhánh đóng cửa sổ bình thường dùng seam gọi **nguyên `TryPrepareApplicationClose`** như handler FormClosing, không gọi constructor hoặc chạy event WinForms thật. Kiểm tra normal-close success không gọi Environment.Exit, còn flush failure/pending work phải từ chối. Bộ này không tuyên bố kiểm chứng wiring/event UI thật.

`LogFlushRegistry` giả chỉ ghi nhận các log đã được chấp nhận đến snapshot của lời gọi flush; producer sinh log sau snapshot nằm ngoài hợp đồng. Bộ workflow chứng minh thứ tự gọi và xử lý failure của FMain, không chứng minh persist file log thật hay hành vi registry production; owner hạ tầng kiểm tra phần đó bằng regression riêng.

Tại thời điểm bàn giao delta shutdown/render mới, các thay đổi này **chưa được chạy extraction, build hay test** vì slot thuộc CEO. Kết quả từ artifact workflow trước delta không xác nhận nguồn mới. Kết quả thực thi chỉ hợp lệ sau khi đối chiếu `extraction.json`, `provenance.json`, log và source checkpoint của lần chạy đó.
