# VMS.FileApi — API tải lên / tải về file thay cho FTP

API nhỏ, chỉ có 1 controller. Nó đọc và ghi file trên ổ đĩa của máy chủ chứa file (vd `D:\VMS\emr_attachmentfiles`),
để các máy bị chặn FTP vẫn lấy và đẩy file được qua HTTP.

- **Tương thích API cũ (HISLINK_API):** `POST api/File/GetFileResult` và `POST api/File/WriteFileResult` giữ nguyên định dạng
  JSON + base64 (`IsSuccess`, `Messge`, `data.fileByte`...). Phần mềm đang gọi API cũ chỉ cần đổi địa chỉ, và gửi thêm khoá
  nếu không nằm trong danh sách IP được phép.
- **Cách mới, nhẹ hơn:**
  - `GET api/File/download`: trả thẳng file, không base64.
  - `POST api/File/upload`: gửi file dạng multipart.
  - `GET api/File/ton-tai`: kiểm tra file có tồn tại không.
- `GET /health`: trả `OK`, dùng để kiểm tra API còn chạy.

## Bảo mật (khác API cũ)

| | API cũ | VMS.FileApi |
|---|---|---|
| Xác thực | Không | Khoá `X-Api-Key` (mỗi khoá có quyền đọc/ghi, nhóm riêng) hoặc IP trong danh sách |
| `..\` trong đường dẫn | Đọc/ghi được ra ngoài thư mục | Từ chối; luôn kiểm tra kết quả nằm trong thư mục gốc |
| Đuôi file | Mọi loại | Chỉ các đuôi trong `DuoiFile` |
| Dung lượng | Không giới hạn | `DungLuongToiDaMB` (mặc định 50 MB) |
| Ghi file | Ghi trực tiếp (dễ để lại file hỏng) | Ghi file tạm rồi đổi tên (không bao giờ có file ghi dở) |
| Thông báo lỗi | Trả `ex.Message` (lộ đường dẫn nội bộ) | Câu chung chung, chi tiết chỉ ghi vào log |
| Log | — | Ghi ai đọc / ghi file nào |

## Cấu hình (`appsettings.json`)

```jsonc
"FileApi": {
  "Nhom": { "DATA": "D:/VMS/emr_attachmentfiles", "XN": "", "CDHA": "" },
  "NhomMacDinh": "DATA",
  "Khoa": [
    { "Ten": "web-tracuu", "Khoa": "<khoá 1>", "Ghi": false, "Nhom": [ "DATA" ] },
    { "Ten": "his",        "Khoa": "<khoá 2>", "Ghi": true,  "Nhom": [ "*" ] }
  ],
  "IpChoPhep": [],           // vd [ "192.168.10.0/24" ] cho máy HIS cũ chưa gửi được khoá
  "DuoiFile": [ ".pdf", ".jpg", ... ],
  "DungLuongToiDaMB": 50,
  "ChoGhiDe": true
}
```

- **Sinh khoá ngẫu nhiên:** chạy lệnh PowerShell sau, mỗi lần ra 1 khoá:
  `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))`
- Chưa có khoá nào và `IpChoPhep` trống thì **mọi yêu cầu đều bị từ chối**. Đây là chủ đích, để mặc định luôn an toàn.
- Gửi khoá sai thì bị từ chối luôn, kể cả khi máy đó nằm trong `IpChoPhep`.
- Muốn thêm nhóm (vd `ANH`) thì thêm dòng vào `Nhom`, không phải sửa code.

## Build & dựng

Cần .NET 10 SDK để build. Trên máy chủ cần **ASP.NET Core 10 Hosting Bundle** (nếu dựng IIS) hoặc ASP.NET Core 10 Runtime.

```powershell
dotnet publish -c Release -o D:\Publish\VMS.FileApi
```

### Cách 1: IIS
1. Tạo Site (hoặc Application) trỏ tới `D:\Publish\VMS.FileApi`. Application Pool chọn **No Managed Code**.
2. Cấp quyền **Modify** trên thư mục file (vd `D:\VMS\emr_attachmentfiles`) cho tài khoản App Pool
   (`IIS AppPool\<tên pool>`). Nếu chỉ cần tải về thì quyền **Read** là đủ.
3. `web.config` đã nâng giới hạn request lên 100 MB. Nếu đổi `DungLuongToiDaMB` thì sửa cả
   `maxAllowedContentLength` (≈ MB × 1.4 × 1048576).

### Cách 2: Windows Service (không cần IIS)
```powershell
sc.exe create VMS.FileApi binPath= "D:\Publish\VMS.FileApi\VMS.FileApi.exe" start= auto
sc.exe start VMS.FileApi
```
Cổng lấy theo `Urls` trong appsettings (mặc định `http://0.0.0.0:5080`). Nhớ mở cổng này trên Windows Firewall cho các máy cần gọi.

### Kiểm tra
```powershell
Invoke-RestMethod http://<máy chủ>:5080/health
Invoke-WebRequest "http://<máy chủ>:5080/api/File/download?nhom=DATA&duongDan=26041744/abc.pdf" -Headers @{ "X-Api-Key" = "<khoá>" } -OutFile abc.pdf
```

## Web tra cứu dùng API này

Trong `appsettings.json` của web tra cứu (`KetQuaCls:KhoFile`):
```json
"GiayTo": { "Loai": "Api", "Url": "http://192.168.10.2:5080/api/File", "Nhom": "DATA", "ApiKey": "<khoá web-tracuu>" }
```

## Lưu ý
- Chỉ nên mở API trong mạng LAN / VPN. Nếu phải mở ra internet thì bắt buộc dùng HTTPS (gắn chứng chỉ trên IIS)
  và chỉ dùng khoá, không dùng `IpChoPhep`.
- Không ghi khoá thật vào mã nguồn hay kho git. Đặt khoá trong `appsettings.Production.json` trên máy chủ, hoặc biến môi trường
  `FileApi__Khoa__0__Khoa`.

## Log

Mỗi ngày một file `logs/fileapi-yyyy-MM-dd.log` cạnh chương trình, giữ 30 ngày. Lỗi ghi / đọc file có kèm lỗi gốc của Windows.
Tài khoản chạy chương trình (App Pool IIS / Windows Service) phải có quyền ghi vào thư mục `logs`; không có quyền thì API vẫn chạy nhưng không có log.
Đổi thư mục hoặc số ngày giữ (0 = giữ mãi) trong `appsettings.json`:

```json
"Logging": { "File": { "ThuMuc": "logs", "SoNgayGiu": 30 } }
```
