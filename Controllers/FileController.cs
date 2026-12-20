using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using VMS.FileApi.Security;
using VMS.FileApi.Services;

namespace VMS.FileApi.Controllers;

/// <summary>
/// Tải lên / tải về file qua HTTP thay cho FTP.
/// <list type="bullet">
/// <item>GetFileResult / WriteFileResult: GIỮ NGUYÊN định dạng của HISLINK_API cũ (JSON + base64) để phần mềm đang gọi không phải sửa.</item>
/// <item>download / upload: cách mới, truyền thẳng file (không base64) → nhẹ và nhanh hơn, nên dùng cho client mới.</item>
/// </list>
/// Mọi đường dẫn là TƯƠNG ĐỐI với thư mục gốc của nhóm (FileGroup) trong cấu hình; không đọc / ghi được ra ngoài.
/// </summary>
[ApiController]
[Route("api/File")]
public class FileController : ControllerBase
{
    private static readonly FileExtensionContentTypeProvider LoaiNoiDung = new();

    private readonly KhoFile _kho;
    private readonly QuyenTruyCap _quyen;
    private readonly ILogger<FileController> _logger;

    public FileController(KhoFile kho, QuyenTruyCap quyen, ILogger<FileController> logger)
    {
        _kho = kho;
        _quyen = quyen;
        _logger = logger;
    }

    // =============================== Tương thích API cũ ===============================

    /// <summary>
    /// Đọc file (API cũ). Body: { "FileGroup": "DATA", "FilePath": "26041744/abc.pdf" }.
    /// Trả: { "IsSuccess": true, "Messge": "", "data": { "fileByte": "&lt;base64&gt;", "fileName": "abc.pdf" } }.
    /// </summary>
    [HttpPost("GetFileResult")]
    public async Task<IActionResult> GetFileResult([FromBody] YeuCauDocFile? yc, CancellationToken ct)
    {
        if (!KiemTraQuyen(yc?.FileGroup, ghi: false, out var nguoiGoi, out var tuChoi))
            return tuChoi!;
        if (!_kho.ThuGhep(yc?.FileGroup, null, yc?.FilePath, out var d, out var loi))
            return Ok(KetQuaFile.Loi(loi, new DuLieuFile()));

        var info = new FileInfo(d!.DayDu);
        if (!info.Exists)
        {
            _logger.LogInformation("{NguoiGoi} đọc {Nhom}/{DuongDan}: không có file", nguoiGoi!.Ten, d.Nhom, d.TuongDoi);
            return Ok(KetQuaFile.Loi("Không tồn tại File Results", new DuLieuFile()));
        }
        if (info.Length > _kho.GioiHanByte)
            return Ok(KetQuaFile.Loi("File vượt quá dung lượng cho phép.", new DuLieuFile()));

        try
        {
            var bytes = await System.IO.File.ReadAllBytesAsync(d.DayDu, ct);
            _logger.LogInformation("{NguoiGoi} đọc {Nhom}/{DuongDan} ({Byte} byte)", nguoiGoi!.Ten, d.Nhom, d.TuongDoi, bytes.Length);
            return Ok(KetQuaFile.ThanhCong(new DuLieuFile { fileByte = bytes, fileName = info.Name }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Lỗi đọc file {Nhom}/{DuongDan}", d.Nhom, d.TuongDoi);
            return Ok(KetQuaFile.Loi("Không đọc được file, vui lòng thử lại.", new DuLieuFile()));
        }
    }

    /// <summary>
    /// Ghi file (API cũ). Body: { "FileGroup": "DATA", "FilePath": "26041744", "FileName": "abc.pdf", "FileBase64": "..." }.
    /// FilePath là THƯ MỤC (tương đối), FileName là tên file — giống API cũ.
    /// </summary>
    [HttpPost("WriteFileResult")]
    public async Task<IActionResult> WriteFileResult([FromBody] YeuCauGhiFile? yc, CancellationToken ct)
    {
        // Trả lại thông tin đã gửi (như API cũ) nhưng bỏ nội dung file cho nhẹ
        var tomTat = new YeuCauGhiFile { FileGroup = yc?.FileGroup, FilePath = yc?.FilePath, FileName = yc?.FileName };

        if (!KiemTraQuyen(yc?.FileGroup, ghi: true, out var nguoiGoi, out var tuChoi))
            return tuChoi!;
        if (string.IsNullOrWhiteSpace(yc?.FileName) || Path.GetFileName(yc.FileName.Trim()) != yc.FileName.Trim())
            return Ok(KetQuaFile.Loi("Tên file không hợp lệ.", tomTat));
        if (string.IsNullOrWhiteSpace(yc.FileBase64))
            return Ok(KetQuaFile.Loi("Thiếu nội dung file (FileBase64).", tomTat));
        if (!_kho.ThuGhep(yc.FileGroup, yc.FilePath, yc.FileName, out var d, out var loi))
            return Ok(KetQuaFile.Loi(loi, tomTat));

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(yc.FileBase64);
        }
        catch (FormatException)
        {
            return Ok(KetQuaFile.Loi("FileBase64 không đúng định dạng base64.", tomTat));
        }

        var kq = await GhiAsync(d!, new MemoryStream(bytes, writable: false), nguoiGoi!, ct);
        return Ok(kq is null ? KetQuaFile.ThanhCong(tomTat) : KetQuaFile.Loi(kq, tomTat));
    }

    // =============================== Cách mới (truyền thẳng file) ===============================

    /// <summary>Tải file về: GET api/File/download?nhom=DATA&amp;duongDan=26041744/abc.pdf (hỗ trợ tải tiếp / Range).</summary>
    [HttpGet("download")]
    public IActionResult Download([FromQuery] string? nhom, [FromQuery] string? duongDan)
    {
        if (!KiemTraQuyen(nhom, ghi: false, out var nguoiGoi, out var tuChoi))
            return tuChoi!;
        if (!_kho.ThuGhep(nhom, null, duongDan, out var d, out var loi))
            return BadRequest(KetQuaFile.Loi(loi, (object?)null));

        var info = new FileInfo(d!.DayDu);
        if (!info.Exists)
            return NotFound(KetQuaFile.Loi("Không tồn tại file.", (object?)null));
        if (info.Length > _kho.GioiHanByte)
            return BadRequest(KetQuaFile.Loi("File vượt quá dung lượng cho phép.", (object?)null));

        _logger.LogInformation("{NguoiGoi} tải {Nhom}/{DuongDan} ({Byte} byte)", nguoiGoi!.Ten, d.Nhom, d.TuongDoi, info.Length);
        Response.Headers.CacheControl = "private, no-store";
        var loai = LoaiNoiDung.TryGetContentType(info.Name, out var ct) ? ct : "application/octet-stream";
        return PhysicalFile(d.DayDu, loai, info.Name, enableRangeProcessing: true);
    }

    /// <summary>
    /// Tải file lên (multipart/form-data): nhom = "DATA", thuMuc = "26041744" (tương đối, có thể trống), file = nội dung.
    /// Tên file lấy theo file gửi lên, hoặc trường tenFile nếu muốn đặt tên khác.
    /// </summary>
    [HttpPost("upload")]
    public async Task<IActionResult> Upload([FromForm] string? nhom, [FromForm] string? thuMuc, [FromForm] string? tenFile, IFormFile? file, CancellationToken ct)
    {
        if (!KiemTraQuyen(nhom, ghi: true, out var nguoiGoi, out var tuChoi))
            return tuChoi!;
        if (file is null || file.Length == 0)
            return BadRequest(KetQuaFile.Loi("Thiếu file.", (object?)null));

        var ten = string.IsNullOrWhiteSpace(tenFile) ? Path.GetFileName(file.FileName) : tenFile.Trim();
        if (string.IsNullOrWhiteSpace(ten) || Path.GetFileName(ten) != ten)
            return BadRequest(KetQuaFile.Loi("Tên file không hợp lệ.", (object?)null));
        if (!_kho.ThuGhep(nhom, thuMuc, ten, out var d, out var loi))
            return BadRequest(KetQuaFile.Loi(loi, (object?)null));

        await using var luong = file.OpenReadStream();
        var kq = await GhiAsync(d!, luong, nguoiGoi!, ct);
        return kq is null
            ? Ok(KetQuaFile.ThanhCong(new { nhom = d!.Nhom, duongDan = d.TuongDoi, kichThuoc = file.Length }))
            : BadRequest(KetQuaFile.Loi(kq, (object?)null));
    }

    /// <summary>Kiểm tra file có tồn tại: GET api/File/ton-tai?nhom=DATA&amp;duongDan=26041744/abc.pdf.</summary>
    [HttpGet("ton-tai")]
    public IActionResult TonTai([FromQuery] string? nhom, [FromQuery] string? duongDan)
    {
        if (!KiemTraQuyen(nhom, ghi: false, out _, out var tuChoi))
            return tuChoi!;
        if (!_kho.ThuGhep(nhom, null, duongDan, out var d, out var loi))
            return BadRequest(KetQuaFile.Loi(loi, (object?)null));

        var info = new FileInfo(d!.DayDu);
        return Ok(KetQuaFile.ThanhCong(new { tonTai = info.Exists, kichThuoc = info.Exists ? info.Length : 0 }));
    }

    // =============================== Dùng chung ===============================

    /// <summary>Không có quyền → 401 (chưa xác thực) / 403 (sai nhóm hoặc không được ghi).</summary>
    private bool KiemTraQuyen(string? nhom, bool ghi, out NguoiGoi? nguoiGoi, out IActionResult? tuChoi)
    {
        nguoiGoi = _quyen.XacDinh(HttpContext);
        tuChoi = null;
        if (nguoiGoi is null)
        {
            _logger.LogWarning("Từ chối {Ip}: thiếu / sai khoá API hoặc IP không được phép", HttpContext.Connection.RemoteIpAddress);
            tuChoi = StatusCode(StatusCodes.Status401Unauthorized, KetQuaFile.Loi("Không có quyền truy cập.", (object?)null));
            return false;
        }

        var n = _kho.NhomHoacMacDinh(nhom);
        if (!nguoiGoi.DuocDungNhom(n) || (ghi && !nguoiGoi.Ghi))
        {
            _logger.LogWarning("Từ chối {NguoiGoi}: không có quyền {HanhDong} nhóm {Nhom}", nguoiGoi.Ten, ghi ? "ghi" : "đọc", n);
            tuChoi = StatusCode(StatusCodes.Status403Forbidden, KetQuaFile.Loi("Không có quyền với nhóm file này.", (object?)null));
            return false;
        }
        return true;
    }

    /// <returns>null = ghi thành công; khác null = câu báo lỗi.</returns>
    private async Task<string?> GhiAsync(DuongDanHopLe d, Stream noiDung, NguoiGoi nguoiGoi, CancellationToken ct)
    {
        if (!_kho.ChoGhiDe && System.IO.File.Exists(d.DayDu))
            return "File đã tồn tại.";
        try
        {
            await _kho.GhiAsync(d, noiDung, ct);
            _logger.LogInformation("{NguoiGoi} ghi {Nhom}/{DuongDan}", nguoiGoi.Ten, d.Nhom, d.TuongDoi);
            return null;
        }
        catch (FileQuaLonException ex)
        {
            return ex.Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Lỗi ghi file {Nhom}/{DuongDan}", d.Nhom, d.TuongDoi);
            return "Không ghi được file, vui lòng thử lại.";
        }
    }
}

// ---------- Model: giữ đúng tên thuộc tính của HISLINK_API (kể cả "Messge", "data", "fileByte") ----------
#pragma warning disable IDE1006 // tên thuộc tính viết thường để khớp API cũ

public class YeuCauDocFile
{
    public string? FileGroup { get; set; }
    public string? FilePath { get; set; }
}

public class YeuCauGhiFile
{
    public string? FileGroup { get; set; }
    public string? FilePath { get; set; }
    public string? FileName { get; set; }
    public string? FileBase64 { get; set; }
}

public class DuLieuFile
{
    public byte[]? fileByte { get; set; }
    public string? fileName { get; set; }
}

public class KetQuaFile
{
    public bool IsSuccess { get; set; }
    public string Messge { get; set; } = string.Empty;
    public object? data { get; set; }

    public static KetQuaFile ThanhCong(object? data) => new() { IsSuccess = true, data = data };
    public static KetQuaFile Loi(string thongBao, object? data) => new() { IsSuccess = false, Messge = thongBao, data = data };
}
#pragma warning restore IDE1006
