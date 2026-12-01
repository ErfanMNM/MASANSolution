# MASAN updater protocol

Tài liệu này là contract giai đoạn đầu cho `MASAN-SERIALIZATION`. Nó không bật license online và không cho phép updater thay dữ liệu vận hành.

## Version và sản phẩm

- `productId`: `MASAN-SERIALIZATION`.
- Version phát hành dùng SemVer `MAJOR.MINOR.PATCH`; nguồn chuẩn là `AssemblyFileVersion` của binary phát hành.
- `AssemblyVersion`, `AssemblyFileVersion` và version hiển thị phải cùng giá trị trong một release. Metadata ClickOnce cũ không phải nguồn version của updater.
- MVP chỉ phát hành `win-x64`. Launcher phải chạy trên .NET Framework 4.8 và có bootstrap riêng.
- `channel` nhận `pilot` hoặc `stable`; channel không cấp quyền license.

## Manifest

Manifest JSON được canonicalize trước khi ký và có các trường:

```json
{
  "schemaVersion": 1,
  "productId": "MASAN-SERIALIZATION",
  "version": "2.0.1",
  "minLauncherVersion": "1.0.0",
  "channel": "pilot",
  "rid": "win-x64",
  "packageUrl": "https://updates.example.invalid/masan/2.0.1/win-x64.zip",
  "packageSize": 0,
  "packageSha256": "<64 lowercase hex characters>",
  "files": [
    { "path": "MASAN-SERIALIZATION.exe", "size": 0, "sha256": "<64 lowercase hex characters>" }
  ],
  "signature": "<base64 RSA-SHA256 signature>"
}
```

Validator phải từ chối:

- `schemaVersion`, `productId`, `version`, `channel`, `rid` không hợp lệ hoặc version thấp hơn bản đang chạy;
- đường dẫn tuyệt đối, `..`, dấu phân cách không chuẩn, duplicate path, symlink/reparse point và file ngoài allowlist;
- kích thước/hash package hoặc file không khớp;
- manifest không xác minh được bằng public key đã ghim.

Chữ ký dùng RSA-SHA256/PKCS#1 v1.5 với public key được nhúng trong app/launcher. Private key chỉ tồn tại trong môi trường release và không được commit, ghi log hoặc đưa vào package.

## Allowlist package

Package chỉ chứa executable, DLL và resource của application đã được chốt trong release manifest. Package không được chứa:

- `*.db`, `*.ini`, dữ liệu PO, log, recipe, license, credential hoặc private key;
- `Server_Service`, file tạm, cache và thư mục người dùng;
- launcher/bootstrap, trừ khi có migration bootstrap riêng được phê duyệt.

Các đường dẫn dữ liệu hiện tại như `C:\MasanSerialization_v2\...` phải tồn tại độc lập trước và sau cập nhật.

## Transaction và rollback

Launcher tải gói vào staging ngoài install directory, xác minh đầy đủ rồi mới ghi journal. Trạng thái journal:

`Prepared -> BackedUp -> Applied -> Trial -> Committed` hoặc `RolledBack`.

Mỗi file bị thay phải có backup và hash trước thay thế. Recovery lúc launcher khởi động phải xử lý mọi journal chưa ở trạng thái kết thúc. Bản mới chỉ commit khi app phát ready marker trong thời gian trial; timeout, crash, file lock hoặc marker sai đều rollback bản cũ.

## Lifecycle trước update

App phải chuyển qua `UpdateRequested -> Quiescing -> Draining -> ReadyToExit`. Sau khi khóa admission, app không được nhận PO/camera/PLC work mới; phải chờ `HasPendingWork` và completion của worker/queue, flush log/SQLite, ghi marker rồi mới giao launcher. `CancelAsync()` một mình không phải bằng chứng drain hoàn tất.

## Kênh phát hành

Mỗi release được build và ký một lần. Artifact đi qua `pilot`, được kiểm thử trên máy lab/dây chuyền rảnh, sau đó promote chính artifact đó sang `stable`; không build hoặc ký lại khi promote. Withdraw chỉ ngăn phát hành tiếp, không xóa dữ liệu trên máy khách.
