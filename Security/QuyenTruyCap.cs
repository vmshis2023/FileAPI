using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using VMS.FileApi.Options;

namespace VMS.FileApi.Security;

/// <summary>Ai đang gọi và được làm gì: xác định bằng khoá API (header X-Api-Key) hoặc IP nằm trong danh sách cho phép.</summary>
public sealed record NguoiGoi(string Ten, bool Ghi, IReadOnlyCollection<string> Nhom)
{
    public bool DuocDungNhom(string nhom) => Nhom.Count == 0 || Nhom.Contains("*") || Nhom.Contains(nhom, StringComparer.OrdinalIgnoreCase);
}

public class QuyenTruyCap
{
    public const string HeaderKhoa = "X-Api-Key";

    private readonly IOptionsMonitor<FileApiOptions> _options;

    public QuyenTruyCap(IOptionsMonitor<FileApiOptions> options) => _options = options;

    /// <returns>null = không có quyền.</returns>
    public NguoiGoi? XacDinh(HttpContext http)
    {
        var o = _options.CurrentValue;

        var khoa = http.Request.Headers[HeaderKhoa].ToString().Trim();
        if (khoa.Length > 0)
        {
            var guiLen = Encoding.UTF8.GetBytes(khoa);
            foreach (var k in o.Khoa)
            {
                if (string.IsNullOrWhiteSpace(k.Khoa)) continue;
                // So sánh thời gian cố định, tránh dò khoá theo thời gian phản hồi
                if (CryptographicOperations.FixedTimeEquals(guiLen, Encoding.UTF8.GetBytes(k.Khoa.Trim())))
                    return new NguoiGoi(string.IsNullOrWhiteSpace(k.Ten) ? "khoa" : k.Ten, k.Ghi, k.Nhom);
            }
            // Gửi khoá sai thì không xét tiếp IP (tránh nhầm là đã xác thực)
            return null;
        }

        var ip = http.Connection.RemoteIpAddress;
        if (ip is not null && TrongDanhSachIp(ip, o.IpChoPhep))
            return new NguoiGoi($"ip:{ip}", Ghi: true, Nhom: []);

        return null;
    }

    private static bool TrongDanhSachIp(IPAddress ip, IEnumerable<string> danhSach)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        foreach (var muc in danhSach)
        {
            var s = muc.Trim();
            if (s.Length == 0) continue;
            if (s.Contains('/'))
            {
                if (IPNetwork.TryParse(s, out var mang) && mang.Contains(ip)) return true;
            }
            else if (IPAddress.TryParse(s, out var mot) && mot.Equals(ip))
            {
                return true;
            }
        }
        return false;
    }
}
