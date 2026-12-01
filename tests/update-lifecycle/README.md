# Update lifecycle regression

Đây là harness .NET Framework 4.8 độc lập cho `UpdateQuiesceCoordinator`. Nó không khởi động WinForms, không truy cập camera/PLC/SQLite và không cần build application. Các ca kiểm tra request lặp, chờ drain trước `ReadyToExit`, timeout có abort rồi retry thật, và queue stop/resume tuần tự. QueueHost là mô hình đồng bộ hóa deterministic; chưa thay thế smoke test FMain/FDashboard trên WinForms host.

Chạy sau khi CEO cấp build/test slot:

```powershell
msbuild .\tests\update-lifecycle\UpdateLifecycleRegression.csproj /t:Rebuild /p:Configuration=Release
.\tests\update-lifecycle\bin\Release\UpdateLifecycleRegression.exe
```

Artifact phải được đặt ngoài repo khi chạy kiểm thử tích hợp đầy đủ.
