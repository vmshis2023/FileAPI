using Microsoft.Extensions.Options;
using VMS.FileApi.Options;

namespace VMS.FileApi.Services;

/// <summary>Đường dẫn đã kiểm tra: chắc chắn nằm trong thư mục gốc của nhóm và đúng đuôi file cho phép.</summary>
public sealed record DuongDanHopLe(string Nhom, string TuongDoi, string DayDu);

/// <summary>Đọc / ghi file trong thư mục gốc của từng nhóm. Mọi kiểm tra an toàn đường dẫn nằm ở đây.</summary>
public class KhoFile
{
    private readonly IOptionsMonitor<FileApiOptions> _options;

    public KhoFile(IOptionsMonitor<FileApiOptions> options) => _options = options;

    private FileApiOptions O => _options.CurrentValue;

    public long GioiHanByte => Math.Max(1, O.DungLuongToiDaMB) * 1024L * 1024L;

    public string NhomHoacMacDinh(string? nhom) => string.IsNullOrWhiteSpace(nhom) ? O.NhomMacDinh : nhom.Trim();

    /// <summary>
    /// Ghép thư mục gốc của nhóm với đường dẫn tương đối, từ chối nếu:
    /// nhóm chưa cấu hình, có "..", ":" (ổ đĩa / luồng dữ liệu ẩn NTFS), đường dẫn tuyệt đối,
    /// kết quả nằm ngoài thư mục gốc, hoặc đuôi file không được phép.
    /// </summary>
    public bool ThuGhep(string? nhom, string? thuMuc, string? tenFile, out DuongDanHopLe? kq, out string loi)
    {
        kq = null;
        var n = NhomHoacMacDinh(nhom);
        if (!O.Nhom.TryGetValue(n, out var goc) || string.IsNullOrWhiteSpace(goc))
        {
            loi = $"Nhóm file '{n}' chưa được cấu hình.";
            return false;
        }

        var thanhPhan = new List<string>();
        foreach (var phan in new[] { thuMuc, tenFile })
        {
            if (string.IsNullOrWhiteSpace(phan)) continue;
            foreach (var p in phan.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (p is "." or ".." || p.Contains(':') || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                {
                    loi = "Đường dẫn không hợp lệ.";
                    return false;
                }
                thanhPhan.Add(p);
            }
        }
        if (thanhPhan.Count == 0)
        {
            loi = "Thiếu đường dẫn file.";
            return false;
        }

        var duoi = Path.GetExtension(thanhPhan[^1]);
        if (!O.DuoiFile.Any(d => string.Equals(d.StartsWith('.') ? d : "." + d, duoi, StringComparison.OrdinalIgnoreCase)))
        {
            loi = $"Không cho phép loại file '{duoi}'.";
            return false;
        }

        var gocDayDu = Path.GetFullPath(goc.Trim());
        var gocCoDau = gocDayDu.EndsWith(Path.DirectorySeparatorChar) ? gocDayDu : gocDayDu + Path.DirectorySeparatorChar;
        var dayDu = Path.GetFullPath(Path.Combine([gocDayDu, .. thanhPhan]));
        if (!dayDu.StartsWith(gocCoDau, StringComparison.OrdinalIgnoreCase))
        {
            loi = "Đường dẫn không hợp lệ.";
            return false;
        }

        kq = new DuongDanHopLe(n, string.Join('/', thanhPhan), dayDu);
        loi = string.Empty;
        return true;
    }

    /// <summary>Ghi an toàn: ghi ra file tạm cùng thư mục rồi đổi tên → không bao giờ để lại file ghi dở.</summary>
    public async Task GhiAsync(DuongDanHopLe d, Stream noiDung, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(d.DayDu)!);
        var tam = d.DayDu + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var f = new FileStream(tam, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await CopyGioiHanAsync(noiDung, f, GioiHanByte, ct);
            }
            File.Move(tam, d.DayDu, overwrite: O.ChoGhiDe);
        }
        finally
        {
            if (File.Exists(tam)) File.Delete(tam);
        }
    }

    public bool ChoGhiDe => O.ChoGhiDe;

    private static async Task CopyGioiHanAsync(Stream nguon, Stream dich, long gioiHan, CancellationToken ct)
    {
        var buf = new byte[81920];
        long tong = 0;
        int doc;
        while ((doc = await nguon.ReadAsync(buf, ct)) > 0)
        {
            tong += doc;
            if (tong > gioiHan) throw new FileQuaLonException();
            await dich.WriteAsync(buf.AsMemory(0, doc), ct);
        }
    }
}

public class FileQuaLonException : Exception
{
    public FileQuaLonException() : base("File vượt quá dung lượng cho phép.") { }
}
