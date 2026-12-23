using Microsoft.AspNetCore.Http.Features;
using Microsoft.OpenApi;
using VMS.FileApi.Options;
using VMS.FileApi.Security;
using VMS.FileApi.Services;

var builder = WebApplication.CreateBuilder(args);

// Chạy được cả 3 cách: dòng lệnh, IIS, Windows Service (sc create ...)
builder.Host.UseWindowsService(o => o.ServiceName = "VMS.FileApi");

// Log ra file theo ngày (logs/fileapi-yyyy-MM-dd.log), ngoài console / Event Viewer mặc định
builder.Services.AddSingleton<ILoggerProvider, LogTheoNgayProvider>();

builder.Services.Configure<FileApiOptions>(builder.Configuration.GetSection(FileApiOptions.SectionName));
var cauHinh = builder.Configuration.GetSection(FileApiOptions.SectionName).Get<FileApiOptions>() ?? new FileApiOptions();

// Giới hạn kích thước request: file tối đa + phần phình ra khi gửi base64 (~4/3) + dư 1 MB
var gioiHanRequest = (long)(Math.Max(1, cauHinh.DungLuongToiDaMB) * 1024L * 1024L * 1.4) + 1024 * 1024;
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = gioiHanRequest);
builder.Services.Configure<FormOptions>(f => f.MultipartBodyLengthLimit = gioiHanRequest);

builder.Services.AddSingleton<KhoFile>();
builder.Services.AddSingleton<QuyenTruyCap>();
builder.Services
    .AddControllers()
    // Giữ nguyên tên thuộc tính (IsSuccess, Messge, data...) như HISLINK_API để client cũ đọc được
    .AddJsonOptions(o => o.JsonSerializerOptions.PropertyNamingPolicy = null);

// Trang /swagger để thử API: bật khi chạy Development (F5 trong VS) hoặc EnableSwagger = true
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new OpenApiInfo { Title = "VMS.FileApi", Version = "v1", Description = "Tải lên / tải về file thay cho FTP" });

    var xml = Path.Combine(AppContext.BaseDirectory, "VMS.FileApi.xml");
    if (File.Exists(xml)) o.IncludeXmlComments(xml);

    // Nút "Authorize": nhập khoá API một lần, Swagger tự gửi header X-Api-Key cho mọi lần thử
    o.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Name = QuyenTruyCap.HeaderKhoa,
        Type = SecuritySchemeType.ApiKey,
        In = ParameterLocation.Header,
        Description = "Khoá trong FileApi:Khoa. Gọi từ máy có IP trong FileApi:IpChoPhep thì bỏ trống cũng được.",
    });
    o.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("ApiKey", document)] = [],
    });
});

var app = builder.Build();

if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("EnableSwagger"))
{
    app.UseSwagger();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/swagger/v1/swagger.json", "VMS.FileApi v1"));
}

if (cauHinh.Khoa.All(k => string.IsNullOrWhiteSpace(k.Khoa)) && cauHinh.IpChoPhep.Count == 0)
    app.Logger.LogWarning("Chưa cấu hình khoá API (FileApi:Khoa) hay IP được phép (FileApi:IpChoPhep): mọi yêu cầu đọc / ghi sẽ bị từ chối.");
foreach (var (nhom, thuMuc) in cauHinh.Nhom)
    if (!string.IsNullOrWhiteSpace(thuMuc) && !Directory.Exists(thuMuc))
        app.Logger.LogWarning("Thư mục của nhóm {Nhom} không tồn tại: {ThuMuc}", nhom, thuMuc);

app.MapControllers();

// Kiểm tra API còn sống (không cần khoá, không lộ thông tin)
app.MapGet("/health", () => Results.Text("OK"));

app.Run();
