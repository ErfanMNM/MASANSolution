# Benchmark camera đến PLC trong sandbox

Bộ đo biên dịch các method production được trích xuất nguyên nội dung: callbacks Main/Sub, dispatch Task/BackgroundWorker, phân loại, chuyển thùng, counter, enqueue, `Send_To_PLC` và `Send_To_PLC_2`. Không tham chiếu assembly ứng dụng hoặc chạy initializer; không mở DB, socket hay thiết bị thật.

Chỉ chạy sau source freeze và theo build/test slot do CEO giữ. Mọi source sinh ra, obj/bin, fixture, CSV/JSON/log phải nằm ngoài repo trong thư mục mới.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\camera-pipeline\run-benchmark.ps1 `
  -Coordination 'C:\Users\THUC\source\repos\ErfanMNM\MASANSolution-coordination\nt-new-audit-20261130' `
  -SlotOwner CEO `
  -Artifacts 'C:\Users\THUC\source\repos\ErfanMNM\MASANSolution-coordination\nt-new-audit-20261130\artifacts\camera-current-UNIQUE' `
  -Mode current
```

Runner yêu cầu `BUILD-SLOT.md` có `State: HELD` và `Owner:` trùng chính xác `SlotOwner` được cấp. Không còn ID/máy/baseline lịch sử mặc định. Muốn baseline phải chỉ định `-BaselineRef` có trong repo và `-Mode baseline|both`; phiên bản baseline phải tương thích seam hiện hành, không tự fallback. `-CompileOnly` chỉ build; `-Smoke` chạy correctness, bỏ tải lớn. CEO chọn thư mục UNIQUE khác cho mỗi lần.

Cần Python, .NET SDK MSBuild/Roslyn và .NET Framework 4.8 runtime/targeting pack sẵn có. Không tải NuGet. Watchdog 300 giây chỉ dừng đúng executable do runner tạo. `execution.json` ghi exit/log; không suy diễn thành công khi thiếu exit code. Mã 0: current đạt; 2: assertion current lỗi; 3 từ executable: lỗi harness. Kết quả smoke không thay thế số đo full.

## Ý nghĩa số đo

Mọi duration dùng Stopwatch monotonic, đơn vị ms, percentile nearest rank p50/p95/p99/max; phân nhóm overall, Main/Sub và outcome. `events.csv` giữ raw ticks và số sự kiện từng callback.

- `ingressToPrePlcMs`: từ entry callback sandbox đến entry hàm gửi production, trước driver Write.
- `prePlcToSendReturnMs`: thời gian trong hàm gửi production, gồm parse, fake Write đồng bộ và logging/catch khi có lỗi.
- `ingressToSendReturnMs`: từ callback đến giá trị trả về thật true/false của hàm gửi production.
- `ingressToTerminalMs`: đến hết worker hoặc nhánh xử lý inline; có thể gồm ACK polling, enqueue/counter/UI sau gửi.
- `schedulingWaitMs`, `serializationWaitMs`, `processToPrePlcMs`: tách dispatch, tuần tự hóa và xử lý trước gửi; FIFO Main hiện được thực hiện bằng task chain nên thời gian chờ chain chủ yếu nằm ở schedulingWait.
- `sendReturned`, `sendSucceeded`, `sendFailed` và mỗi dòng `sendReturnCount`: kiểm tra bảo toàn entry/return. Write ném lỗi phải đi qua catch production và trả false.

**Send-return là hoàn tất hàm gửi trên host với fake transport; không phải ACK của PLC, hoàn tất mạng thật, thao tác reject cơ khí hoặc camera quang học đến PLC.** ACK là logic đọc/poll sau send trong `CameraSub_Process`; ACK timeout vẫn có thể có send-return true. Không có SLA dây chuyền được giả định.

## Workload và regression

Fixture ghi/đọc lại đúng 200000 mã giả duy nhất, xác minh hash/count/round-trip; Main/Sub dùng DTO riêng. Tạo fixture và warmup nằm ngoài camera timing. Tải full gồm Main 200000 callback, steady/burst, slow UI/cross-PO/read/transport Main và Sub, hai camera đồng thời và race trùng mã. Busy Sub được reject Error inline theo contract hiện tại; báo riêng tỷ lệ/kết quả, không coi là mất sự kiện hay FIFO.

Full current thêm `paced-100ms-600-products-per-minute`: 600 sản phẩm trong cửa sổ 60 giây (100ms/sp), Main rồi Sub cùng mã sau transit giả lập cố định 100ms, không chờ Main xong. Cross-PO/read/Write mỗi biên tiêm 2ms; pack24 phải có 25 thùng đủ và 0 sản phẩm ở thùng hiện tại. `cadence.json` ghi missing/duplicate/busy/error/failedSend, `ingressToSendReturnOver100Ms` theo camera, peak outstanding và sampled production pending. `keptPaceObserved` đòi hỏi mọi sản phẩm Pass, bảo toàn record/carton và hàm gửi trả về trước lịch sản phẩm tiếp theo. Đây là so sánh nhịp được yêu cầu, **không khẳng định SLA/hardware**. Percentile Main/Sub và queue backlog đọc tại `summary.json` trong cùng scenario. Smoke bỏ lượt chạy 60 giây này.

Smoke/full cùng kiểm tra null/rỗng/FAIL/notfound, duplicate/bypass, cross-PO, route single/duo, failed Write và Write exception. Case send-return giữ Write delay cho Main/Sub pass/invalid/duplicate/busy; stale PO có gate riêng và delay. Có assertion duration không bỏ qua delay và mỗi send có đúng một return.

Regression mới kiểm tra read PLC ban đầu lỗi/null/thiếu dữ liệu; ACK đổi ID, lỗi/thiếu dữ liệu, status timeout, trả sau deadline; không được nhận sản phẩm vào thùng. Carton thiếu/rỗng/whitespace/sai PO, cartonPack<=0, count âm/quá pack, thiếu thùng kế tiếp lúc đầy đều fail closed. Case đầy thùng -> Pause -> quét thùng mới -> Running phải chuyển làn và gán chai tiếp theo vào thùng mới đúng một lần.

Guard PO lấy actual `PPOInfo.TryEnterEditing`, actual `HasPendingWork` và bảy queue; kiểm tra snapshot owner và retry sau drain. Case stale cố tình vượt guard sandbox để kiểm tra defense in depth, không mô phỏng một chuyển PO được UI cho phép.

## Biên đo và bằng chứng

`extraction.json` giữ nguyên source member, hash trước/sau instrumentation, hash input và generated source. Probe chỉ quan sát entry/process/result/record/return; return bool đi qua observer trả lại đúng giá trị. Cả hai hàm gửi production được compile, chỉ `OMRON_PLC.plc.ReadInt32/Write` là fake. Không thay decision body bằng bản sao tự viết.

Cross-PO, UI và PLC có delay/result được tiêm. Không đo SQLite thực, WinForms message pump, framing TCP, driver HslCommunication/network, DB consumer/disk hay cloud. Queue persistence được giữ lại không consume, nên memory/queue peak không phải steady state sản xuất. Working set/GC gồm fixture; latency bắt đầu sau nạp fixture. Pending và queue depth được sample 100ms/cuối drain nên có thể bỏ qua đỉnh ngắn.

Đọc `source-before.json`, `source-after.json`, `run.json`, `execution.json`, `environment.json`, `suite.json` và từng `summary.json`/`events.csv`. Source drift làm mất giá trị checkpoint final; không cộng rerun thành test mới, không dùng benchmark sandbox để khẳng định tốc độ dây chuyền thật.
