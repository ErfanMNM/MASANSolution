# Regression RenderOrderInfo và ownership lựa chọn PO

Fixture .NET Framework 4.8 x64 trích nguyên văn source PPOInfo đã pin SHA256. Current bao gồm `RenderOrderInfo`, `ValidateDatabaseFile(DataTable PO, string selectedOrder)` và các field `IsRender`, `_renderLock`, `_validatedOrderNo`. Nếu có `RenderOrderInfoCore`, runner chỉ trích helper đúng whitelist `private void RenderOrderInfoCore()` hoặc `private void RenderOrderInfoCore(string selectedOrder)`; signature khác bị từ chối. Không thay body production bằng quyết định giả.

Chỉ chạy sau khi CEO cấp slot build/test toàn repo. Runner kiểm tra `BUILD-SLOT.md` phải HELD với owner khớp `--slot-owner`, cùng mô tả quyền đã cấp ở `--grant`. Pin SHA được xác minh trước extraction; source và fixture phải giữ nguyên hash sau khi chạy. Mọi source sinh ra, obj/bin, log và kết quả nằm trong thư mục artifact mới ngoài checkout. Không build project reference hoặc restore NuGet, không mở app/DB/mạng/camera/PLC.

Current có 18 ca: normal, MES lỗi, ngày lưu sai định dạng, exception ở từng 10 biên capture Invoke/MES/history/date Invoke/date setter/validation/count/publish Invoke/update/counter scheduling, validation false, count false và ba lịch đổi lựa chọn PO tại history/count/trước publish UI. Các biên kiểm tra flag đang bận và lifecycle render lock thực đang giữ; khi thoát hoặc exception, flag phải về false. Injection phải giữ nguyên exception object. Lời gọi MES/history/validation/count dùng PO đã capture dù UI chuyển lựa chọn; UI/date của lựa chọn mới không bị ghi đè và `_validatedOrderNo` chỉ được công bố sau update hợp lệ.

MES, history, DB-file result, UI Invoke/logger, code count, UI update và scheduling counter là adapter giả. `ValidateDatabaseFile` current là phương thức production trích nguyên văn; chỉ kết quả `Check_Database_File` được giả. Chưa kiểm chứng WinForms message pump, deadlock của dispatcher thật, công việc counter bất đồng bộ hoặc lắp ghép UI toàn ứng dụng. Fixture dùng các lịch đổi lựa chọn có kiểm soát trong adapter; không chứng nhận mọi lịch đa luồng.

Optional baseline dành riêng cho snapshot trước render lock/selected-PO contract. Baseline chạy 10 ca cổ, trong đó 8 expected defect về flag và 2 ca control; `product_pass_count` luôn bằng 0. Nó dùng adapter void-validation cổ. Snapshot đã có `_renderLock` hoặc bool validation mới bị từ chối làm baseline cổ; không đánh đồng baseline với current đã đạt.

Lệnh dưới đây chỉ chuẩn bị, không phải bằng chứng đã chạy. Lấy hash sau khi owner PO hoàn tất mọi sửa và source freeze mới; nếu source có delta thì dùng hash mới, không nới kiểm tra SHA:

```powershell
$renderSource = 'C:\Users\THUC\source\repos\ErfanMNM\MASANSolution\MASAN-SERIALIZATION\Views\ProductionInfo\PPOInfo.cs'
$renderExpectedSha = (Get-FileHash -LiteralPath $renderSource -Algorithm SHA256).Hash
python -X utf8 'C:\Users\THUC\source\repos\ErfanMNM\MASANSolution\tests\pipeline-regression\run_render_flag_regression.py' --expected-source-sha $renderExpectedSha --artifacts 'C:\Users\THUC\source\repos\ErfanMNM\MASANSolution-coordination\nt-new-audit-20261130\artifacts\render-current-<nhãn-mới>' --coordination 'C:\Users\THUC\source\repos\ErfanMNM\MASANSolution-coordination\nt-new-audit-20261130' --slot-owner 'CEO' --grant '<mô tả cấp slot thực tế>'
```

MSBuild mặc định là `C:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe`; dùng `--msbuild` nếu CEO xác minh compiler khác. Có thể thêm `--baseline-source` và `--expected-baseline-sha` cùng nhau cho snapshot cổ hợp lệ. Sau chạy, đọc `summary.json`, `current/metadata.json`, `current/results.json`, `build.log`, `run.log`. Metadata ghi hash từng method/field, span nguồn, source/fixture/executable hash, lệnh và exit code thực.

Tại source được rà lúc soạn fixture, capture Invoke sau `IsRender=true` còn nằm trước `try`; ca `capture-invoke-throws` phải báo lỗi cleanup và không được đổi thành expected pass. Owner PO/CEO cần xử lý production sau khi các phép đo đang chạy kết thúc. Chưa có kết quả build/test của fixture này.
