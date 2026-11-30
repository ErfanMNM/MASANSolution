# Desktop regression fixtures

Run only with the coordinator's shared build/test slot. No application entrypoint is launched.

```
MSBuild.exe tests\desktop\DesktopRegression.csproj /t:Build /p:Configuration=Release /p:Platform=x64 /m:1 /nr:false
tests\desktop\bin\Release\DesktopRegression.exe
python -X utf8 tests\desktop\sql_regression.py
```

The C# executable source-links real TCP, audit-log, audit model and chart code. TCP binds ephemeral IPv4 loopback ports only; audit/chart fixtures use a unique temporary directory. It checks audit Code roundtrip and draining 1000 accepted entries on Dispose, relative paths, event timestamps, literal regex replacement, TCP connect idempotence, receive encoding, send, EOF reconnect after a throwing subscriber, explicit disconnect, explicit reconnect, and container disposal without an event subscriber. The TCP layer intentionally exposes raw chunks, not application frames.

Before compilation, `prepare_sources.py` extracts unchanged production row-loop bodies from all three legacy loaders and `Send1Data` from both printer variants. SHA256 values identify the source files in the generated fixture. Tests execute those exact statements with in-memory DataTables/dictionaries, a fake printer sender and a no-op UI counter. They cover millisecond timestamps above Int32 range, camera dictionary routing, resumed print offset and end bounds. They do not execute the WinForms loaders' database queries, printer network I/O or UI event callback. The DATA_PRINTING event offset is compile/source-reviewed only.

The Python suite executes the **actual SQL strings extracted from production methods** in SQLite `:memory:` databases. It checks all three legacy activation UPDATEs, failed-versus-successful status persistence, production-log count and quoted scan values. It does not execute the WinForms methods or their hardcoded DB paths, so it does not prove UI, queue lifetime, routing, PO switch or PLC behavior.

Neither fixture accesses a production database, real PLC, camera, serial port, AWS or printer. These are regression fixtures, not the 200000-code pipeline benchmark (owned separately by QA).


## ROUND2 final regression coverage

Checkpoint NT-NEW hiện đăng ký 30 nhóm C#: 28 nhóm trước delta FINT-01 và hai nhóm mới về rollback/checked persistence, cùng 4 test SQL Python riêng. CEO báo 28/28 đạt trước delta FINT-01; hai nhóm mới chưa chạy tại source freeze cuối. Chỉ build/run khi CEO cấp build/test slot toàn repo.

ROUND2 links or extracts unchanged production decisions for recipe CS isolation; temp-directory PO paths/AWS DB routing/JSON history/status case/atomic import; nullable audit fields/shift/concurrent queues; CSV quote/CR/LF roundtrip and rollback in both printer imports; random-key capacity; hourly chart grouping; final PDF type/hash and forced-failure stream cleanup; managed COM event ownership/prefix checks; scanner init/selection/cleanup; PLC statistics address-to-index mapping; chart token/legacy JSON injection, app-relative paths and temp-file cleanup.

Native COM lifetime uses the real COMPortEmulator class with an internal fake connection factory. It checks per-open readers, delayed stale reader isolation, Close from callbacks, a blocked UI-like subscriber, factory retry, write errors and idempotent disposal; no kernel COM call is invoked. Named-pipe/loopback tests cover silent-peer outgoing data, bidirectional traffic, reopen, actual delegate removal, stale callback suppression, event-only buffering, observer exceptions, partial TCP bind rollback, EOF cancellation, concurrent replacement and rebinding released ports.

Simulator tests execute exact CameraInstance/CameraSimulatorCore class extraction with ephemeral loopback listeners, temp CSVs and fake blocked writers. They prove quoted/header first-column handling, old-listener cleanup isolation, queued-send generation checks, client-list concurrency and sends off the calling thread. They do not construct the form, start a real camera, read production data or certify UI rendering. Header handling is explicit in the UI; it no longer guesses whether an alphanumeric first code is a header.

The linked/extracted boundaries are deliberate: no PLC writes, real serial/registry/PnP operations, printer ACK semantics, vendor scanner implementation, WebView2 rendering or production network/database/cloud access are certified. The separate QA owner performs the main 200000-code ingress benchmark.

## Bổ sung rà soát NT-NEW ngày 30/11/2026

Đã soạn thêm sáu nhóm C#; chưa chạy tại thời điểm source freeze phòng hạ tầng. Nhóm lookup PO link nguyên `DatabaseHelper.cs`, dùng JSON tạm có PO, mảng log `logs_*.json`, null và metadata. Ba nhóm cấu hình/recipe trích nguyên thân hàm `PSettings`/`PLCSetting` và enum trạng thái production. Hai nhóm audit dùng trực tiếp `LogHelper<TAction>` với hai enum riêng, đọc DB trước `Dispose`, ghi tiếp sau `FlushAll`, gọi Dispose lặp, kiểm hàng rào khi queue rỗng nhưng write SQLite còn bị khóa, và kiểm đường fallback khi INSERT lỗi. Extractor ghi SHA256 input vào header fixture lúc build.

Các nhóm mới kiểm quyền `sa` ở handler và khi đổi user; từ chối Save/Reset khi state chưa hoàn tất hoặc còn pending work, bao gồm `Ready` có `totalCount=20`/`carton_Packing_Count=20` khi thử pack 12/48 và Duo mode; loại trừ đổi PO đồng thời; tách lịch sử/tên recipe camera sau khỏi camera trước; reload `{Lane1,Lane2}` và schema phẳng cũ; phục hồi đúng lực reject khi xóa recipe trước. UI, `AppConfigs.Save/SetDefault` và `Globals` trong fixture là boundary giả; file recipe và SQLite log nằm trong thư mục tạm. Không khởi chạy app, đọc cấu hình thật, hay giao tiếp PLC/cloud.

`SpT.Logs.LogFlushRegistry.FlushAll()` chụp logger đã đăng ký rồi chèn barrier FIFO ở từng logger. Khi trả về thành công, những entry đã enqueue trước barrier đã được ghi SQLite hoặc file fallback. Flush không đóng logger; entry nhận sau barrier cần một lần flush sau. Worker fault hoặc cả SQLite/fallback đều lỗi được báo exception thay vì chờ barrier vô hạn. Không móc `ProcessExit` ngầm.

Lệnh chạy vẫn là bộ lệnh ở đầu tài liệu; chỉ CEO đang giữ build/test slot được thực thi. Không dùng số nhóm dự kiến làm kết quả đã đạt.

## Delta FINT-01 — lỗi lưu cấu hình

`PSettings` chụp các property cấu hình trước mutation, khôi phục chúng nếu setter/SaveChecked/SetDefault ném lỗi; Reset vẫn chỉ đổi defaults trong RAM như contract trước đó. Nếu khôi phục property cũng lỗi, handler nhận AggregateException thay vì báo thành công.

`AppConfigs.SaveChecked()` yêu cầu SunnyUI serialize vào tên tạm GUID cùng thư mục, kiểm tra file tồn tại/không rỗng, rồi dùng `File.Replace` cho file chính đã tồn tại hoặc `File.Move` cho lần tạo đầu. Metadata IL của SunnyUI 3.8.6 cho thấy Save(path) có thể nuốt lỗi I/O và xóa/move đích được truyền vào; API mới chỉ truyền đích tạm cho thư viện, nên file cấu hình chính chỉ được thay ở bước checked publication. Đây không phải sửa DLL toàn cục.

Hai nhóm mới chạy nguyên helper transaction và checked file publication trích từ source: Save ném lỗi sau mutation; setter thứ hai lỗi sau khi property trước đã đổi; Reset đổi defaults dở rồi lỗi; serializer không tạo file (mô phỏng lỗi bị SunnyUI nuốt); serializer ghi tạm dở rồi lỗi; destination bị khóa; replace/move thành công; handler rollback RAM khi checked persistence lỗi. File operations là thật trên tempdir Windows; boundary serializer là fake để không mở MessageBox hoặc đọc/ghi cấu hình thật. Chưa thực thi thư viện SunnyUI Save trên app thực, không chứng nhận power loss/fsync. Thư viện có thể để lại tên tạm nội bộ của nó sau I/O lỗi; file chính không được truyền cho base Save.
