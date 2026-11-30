# Regression gán mã thùng

Chỉ chạy sau khi CEO cấp slot build/test toàn repo. Runner yêu cầu `BUILD-SLOT.md` có `State: HELD` và `Owner` khớp chính xác `--slot-owner`, kèm mô tả cấp slot ở `--grant`. Các tham số này ghi nhận quyền đã cấp; không tự cấp quyền. Chế độ mặc định `current` chạy source hiện tại, không cần snapshot cũ từ máy khác.

```powershell
python -X utf8 'C:\Users\THUC\source\repos\ErfanMNM\MASANSolution\tests\pipeline-regression\carton\run_carton_regression.py' --mode current --artifacts 'C:\Users\THUC\source\repos\ErfanMNM\MASANSolution-coordination\nt-new-audit-20261130\artifacts\carton-current-<nhãn-mới>' --coordination 'C:\Users\THUC\source\repos\ErfanMNM\MASANSolution-coordination\nt-new-audit-20261130' --slot-owner 'CEO' --grant '<mô tả cấp slot thực tế>' --msbuild '<đường dẫn MSBuild.exe thực tế>'
```

Nếu MSBuild có trên `PATH`, có thể bỏ `--msbuild`. `--mode before` hoặc `--mode both` cần `--before-source` trỏ snapshot có hai phương thức cũ, chưa có `TryAssignCartonCode`. Snapshot HEAD `ac2f162` đã chứa helper atomic nên không dùng làm baseline cổ này. Runner không checkout hoặc thay đổi source để tạo baseline.

Runner trích nguyên văn `HandScan02_Process`, `HandScan01_Process`, `TryAssignCartonCode` và `TryParseCartonScan` từ `PCartonDashboard.cs`, cùng DTO thùng và `SnapshotCarton` từ `Globals.cs`. Helper parser phải có đúng signature `private static bool TryParseCartonScan(string data, out string lane, out string code)`. Harness gọi helper thực qua reflection; không chép lại quyết định parse hoặc gán mã.

Các nhóm current kiểm tra parity hai lane, snapshot giữ nguyên owner, tranh chấp cùng mã ở hai lane, chuyển PO sau admission, chuyển Saving/Editing/Loading, target không tồn tại/sai owner/đã có mã. Bổ sung kiểm tra null/rỗng/whitespace/`"0"` ở cả hai đầu vào quét và helper gán trực tiếp; chúng phải giữ nguyên trạng thái thùng và không enqueue. Parser từ chối lane lạ, thiếu/thừa delimiter, thiếu mã, mã sentinel; gói hợp lệ SC1/SC2 giữ lane và trim mã. Tổng current: 12 nhóm, mỗi nhóm có thể bao gồm nhiều input; không xem số input hoặc rerun là số nhóm mới.

Fixture hai lane dùng logger giả để đồng bộ admission. Dictionary giả chỉ chèn barrier cho hai reader không giữ lifecycle lock, tái hiện race có thể xảy ra của source cũ. Chế độ before phải tái hiện hai assignment/hai record cho cùng mã (hai expected defect theo parity); đây là bằng chứng lỗi, không phải kết quả sản phẩm đạt chuẩn.

Artifact, source sinh ra và output biên dịch nằm ngoài checkout. Summary ghi source SHA256, source trích xuất SHA256, lệnh, exit code, log build/run và kết quả từng nhóm. Không reference project ứng dụng, không mở app, DB, serial/TCP, mạng hoặc PLC. Test parser gọi trực tiếp helper; chưa kiểm chứng lắp ghép TCP stream, callback TCP, WinForms message pump, camera quang học hay vòng đời cơ khí đầy đủ. Parent sở hữu build ứng dụng và manifest cuối. Việc soạn fixture không được coi là đã chạy test.
