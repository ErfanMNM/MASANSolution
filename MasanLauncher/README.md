# MasanLauncher — UPD-04b

Skeleton net48/x64 dùng core MasanUpdater qua ProjectReference. CLI chỉ recovery rồi mở app; adapter tin cậy gọi Launcher.Run với callback prepare/backup/apply gói đã verify để chạy trial. Chưa nối downloader/UI/manifest vào CLI.

Run giữ mutex Global, chờ old PID cùng start UTC ticks thoát, recovery journal pending trước launch, truyền transaction/nonce/ready path qua environment. App ghi JSON TrialIdentity (TransactionId, Nonce, ProcessId, StartTicks) vào ready path bằng atomic rename sau khi thực sự sẵn sàng. Timeout cấu hình qua API (1–600000 ms), mặc định CLI 60 giây cho adapter tương lai. Crash/timeout dừng child và xác nhận exit trước rollback. Recovery dừng trial đúng PID/start/executable; intent chưa có PID hoặc Trial thiếu sidecar yêu cầu xác minh thủ công.

Yêu cầu host: ACL journal/staging/backup/marker chỉ cho tài khoản tin cậy; xác nhận tất cả instance app đã dừng trước Run (oldPid=0 chỉ dùng khi đã xác nhận không có app). Launcher không bảo vệ chống quản trị viên hay writer cùng quyền sửa journal. Core vẫn freeze, bao gồm các giới hạn durability/backup integrity hiện có; chưa nghiệm thu power-loss.

Harness.csproj tạo executable tự làm child thử nghiệm thật: ready/timeout/crash, kiểm nội dung payload sau commit/rollback. Fixture dùng payload tên GUID cạnh harness, journal/stage trong TEMP; không dùng app production. Chưa build/chạy vì slot thuộc CEO. QA chỉ chạy sau grant, lưu stdout/stderr và exit code. Cần thêm restart pending recovery, lock, mutex contention và crash-window tests trước nghiệm thu.

Lệnh dự kiến sau grant: MSBuild MasanLauncher/Harness.csproj /p:Configuration=Release, rồi chạy MasanLauncher.Harness.exe từ output đã cô lập. Không chạy cùng build khác. Exit CLI: 0 thành công, 1 trial rollback, 2 sai cú pháp, 3 lỗi/recovery bị chặn.

ACK: source UPD-04b dừng ghi tại checkpoint bàn giao; không commit/push/deploy.


## Siết path recovery sau finding P1

Validate kiểm cả journal đã deserialize: id/state/files, đường dẫn canonical, policy từng relative file, target/backup phải khớp chính xác root + relative path, stage/backup nằm dưới work root (thư mục journal do host chọn), không chồng install hoặc nhau. Kiểm reparse trên mọi ancestor hiện có của app/journal/sidecar/marker/temp/stage/backup/target. Kiểm lại trước load/save/marker read và rollback catch. Đây là kiểm tra đường dẫn theo thời điểm; ACL chặn writer không tin cậy vẫn bắt buộc để tránh TOCTOU, không tự chứng minh quyền ACL.

Harness bổ sung negative journal target/backup redirect, stage ngoài root, traversal, enum state sai và Trial intent PID=0 (mô phỏng trạng thái lưu trên đĩa trong crash window Start→Save PID). Case stale phát nonce sai và phải timeout/rollback. Các case chưa chạy. Chưa có fixture junction/reparse thực hoặc kill launcher đúng cửa sổ crash; cần grant để chạy và mở rộng. CLI applyVerified vẫn chưa nối theo giới hạn skeleton; không quảng bá CLI như update installer hoàn chỉnh.
