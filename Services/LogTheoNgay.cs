using System.Text;

namespace VMS.FileApi.Services;

/// <summary>
/// Ghi log ra file, mỗi ngày một file: logs/fileapi-yyyy-MM-dd.log (cạnh chương trình). Mức log theo mục "Logging:LogLevel".
/// Cấu hình (không bắt buộc): "Logging:File:ThuMuc" (mặc định "logs"), "Logging:File:SoNgayGiu" (mặc định 30; 0 = giữ mãi).
/// Ghi log lỗi (thiếu quyền, đầy đĩa...) thì bỏ qua, không làm hỏng yêu cầu đang xử lý.
/// </summary>
[ProviderAlias("File")]
public sealed class LogTheoNgayProvider : ILoggerProvider
{
    private const string TienTo = "fileapi-";
    private readonly object _khoa = new();
    private readonly string _thuMuc;
    private readonly int _soNgayGiu;
    private StreamWriter? _file;
    private DateOnly _ngay;

    public LogTheoNgayProvider(IConfiguration cauHinh)
    {
        var thuMuc = cauHinh["Logging:File:ThuMuc"];
        _thuMuc = Path.Combine(AppContext.BaseDirectory, string.IsNullOrWhiteSpace(thuMuc) ? "logs" : thuMuc);
        _soNgayGiu = cauHinh.GetValue("Logging:File:SoNgayGiu", 30);
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
        lock (_khoa) { _file?.Dispose(); _file = null; }
    }

    private void Ghi(DateTime luc, string noiDung)
    {
        lock (_khoa)
        {
            try
            {
                var ngay = DateOnly.FromDateTime(luc);
                if (_file is null || ngay != _ngay)
                {
                    _file?.Dispose();
                    _file = null;
                    Directory.CreateDirectory(_thuMuc);
                    var duongDan = Path.Combine(_thuMuc, $"{TienTo}{ngay:yyyy-MM-dd}.log");
                    // FileShare.ReadWrite: mở xem được lúc đang chạy; hai tiến trình chồng nhau khi IIS tái tạo app pool cũng không lỗi.
                    var luong = new FileStream(duongDan, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    _file = new StreamWriter(luong, new UTF8Encoding(true)) { AutoFlush = true };
                    _ngay = ngay;
                    XoaFileCu(ngay);
                }
                _file.Write(noiDung);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _file = null; // lần sau mở lại
            }
        }
    }

    private void XoaFileCu(DateOnly homNay)
    {
        if (_soNgayGiu <= 0) return;
        foreach (var f in Directory.EnumerateFiles(_thuMuc, TienTo + "*.log"))
        {
            var ten = Path.GetFileNameWithoutExtension(f)[TienTo.Length..];
            if (DateOnly.TryParseExact(ten, "yyyy-MM-dd", out var ngay) && ngay <= homNay.AddDays(-_soNgayGiu))
                File.Delete(f);
        }
    }

    private sealed class Logger(LogTheoNgayProvider chu, string nhom) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var luc = DateTime.Now;
            var muc = logLevel switch
            {
                LogLevel.Critical => "CRIT", LogLevel.Error => "ERROR", LogLevel.Warning => "WARN",
                LogLevel.Information => "INFO", _ => "DEBUG",
            };
            var dong = $"{luc:HH:mm:ss.fff} [{muc}] {nhom}: {formatter(state, exception)}{Environment.NewLine}";
            if (exception is not null) dong += exception + Environment.NewLine;
            chu.Ghi(luc, dong);
        }
    }
}
