namespace VMS.FileApi.Options;

/// <summary>Mục "FileApi" trong appsettings.json.</summary>
public class FileApiOptions
{
    public const string SectionName = "FileApi";

    /// <summary>
    /// Nhóm file → thư mục gốc trên máy chủ này. Mọi đường dẫn gửi lên đều TƯƠNG ĐỐI với thư mục gốc của nhóm,
    /// không đọc / ghi được ra ngoài. Vd { "DATA": "D:/VMS/emr_attachmentfiles", "XN": "D:/VMS/lis_result" }.
    /// </summary>
    public Dictionary<string, string> Nhom { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Nhóm dùng khi client không gửi FileGroup (giống API cũ: mặc định DATA).</summary>
    public string NhomMacDinh { get; set; } = "DATA";

    /// <summary>Các khoá API (gửi trong header X-Api-Key). Mỗi khoá có quyền riêng.</summary>
    public List<KhoaApiOptions> Khoa { get; set; } = [];

    /// <summary>
    /// IP / dải IP được gọi KHÔNG cần khoá, toàn quyền đọc + ghi (cho phần mềm HIS cũ chưa gửi được khoá).
    /// Vd ["192.168.10.0/24", "127.0.0.1"]. Để trống = bắt buộc mọi client gửi khoá.
    /// </summary>
    public List<string> IpChoPhep { get; set; } = [];

    /// <summary>Chỉ cho đọc / ghi các đuôi file này.</summary>
    public List<string> DuoiFile { get; set; } = [".pdf", ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".doc", ".docx", ".xls", ".xlsx", ".xml", ".txt", ".zip"];

    /// <summary>Dung lượng tối đa 1 file (MB), áp cho cả đọc và ghi.</summary>
    public int DungLuongToiDaMB { get; set; } = 50;

    /// <summary>true = ghi trùng tên thì ghi đè (như API cũ); false = báo lỗi.</summary>
    public bool ChoGhiDe { get; set; } = true;
}

public class KhoaApiOptions
{
    /// <summary>Tên gợi nhớ để ghi log, vd "web-tracuu", "his-winforms".</summary>
    public string Ten { get; set; } = string.Empty;

    /// <summary>Chuỗi khoá, nên dài ≥ 32 ký tự ngẫu nhiên. Trống = khoá bị bỏ qua.</summary>
    public string Khoa { get; set; } = string.Empty;

    /// <summary>true = được ghi (upload); false = chỉ đọc (download).</summary>
    public bool Ghi { get; set; }

    /// <summary>Các nhóm được dùng; trống hoặc có "*" = mọi nhóm.</summary>
    public List<string> Nhom { get; set; } = [];
}
