# UPD-05a — focused harness
Chưa build/test. Sau bàn giao và grant CEO, build với OutDir và IntermediateOutputPath ngoài repo, kiểm ProjectReference output riêng; chạy UpdateManifestClientRegression.exe tại output đó, thu log/exit/hash. Không dùng DB/app/UI production.

Harness không truy cập mạng: reject scheme không HTTPS trước request, parse JSON đã ký và kiểm product/RID/downgrade/minLauncher, malformed JSON. Còn thiếu test HTTPS với chứng thư lab hợp lệ cho timeout, chunked/oversize, redirect, TLS failure, cancellation và bad signature. Không cài bypass chứng thư toàn cục để test. Không khẳng định coverage transport đã pass.

Client yêu cầu caller cấp public key đã ghim, currentVersion chuẩn SemVer, launcherVersion và allowlist tường minh. Không tải package/cài/replace/license hay gọi lifecycle. Mặc định 15 giây, tối đa 120 giây cho network; đọc tối đa 1 MiB kể cả response không có Content-Length; reject redirects/compressed responses. Deadline network không preempt CPU parse/verify sau khi tải xong. Error code không chứa URL/token/exception text.
