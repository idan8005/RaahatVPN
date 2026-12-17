# گزارش تحویل — راحت VPN 0.0.3

## محتویات واقعی بسته

- `src/RaahatVPN/`: پروژهٔ کامل WPF و کد C# برنامه
- `Services/VpnGateService.cs`: دریافت و پردازش فهرست VPN Gate
- `Services/ProbeService.cs`: بررسی TCP/ICMP
- `Services/OpenVpnService.cs`: اتصال، مدیریت پروفایل و قطع اتصال OpenVPN
- `Services/UpdateService.cs`: بررسی GitHub Release و SHA-256
- `scripts/Setup-GitHub.ps1`: ساخت مخزن و push نسخهٔ اولیه
- `scripts/Build-Local.ps1`: ساخت برنامه و نصب‌کننده روی ویندوز
- `scripts/Publish-Release.ps1`: انتشار نسخه‌های بعدی
- `.github/workflows/`: CI و انتشار Release
- `installer/RaahatVPN.iss`: تعریف نصب‌کننده Inno Setup
- `Assets/`: لوگو و آیکن

## آزمون‌هایی که در این محیط انجام شد

- ساختار XML فایل پروژه، App.xaml، MainWindow.xaml و app.manifest با XML parser معتبر بود.
- دو فایل GitHub Actions با YAML parser قابل‌خواندن بودند.
- توازن براکت‌های فایل‌های C# و تطابق نام event handlerهای XAML با متدهای code-behind به‌صورت ایستا بررسی شد.
- وجود فایل‌های اصلی و مسیرهای ارجاع‌شده در README و اسکریپت‌ها بررسی شد.
- فایل‌های PNG و ICO باز و شناسایی شدند.

## آزمون‌هایی که انجام نشده‌اند

- کامپایل واقعی .NET/WPF: SDK .NET 11 در محیط اجرا نصب نبود؛ بررسی ایستای بالا جایگزین کامپایل نیست.
- اجرای نصب‌کننده Inno Setup: کامپایلر Inno Setup در دسترس نبود.
- اجرای OpenVPN و handshake واقعی: به Windows، درایور شبکه و یک سرور رایگان فعال نیاز دارد.
- انتشار در حساب GitHub: اتصال GitHub مخزن قابل‌دسترسی نشان نداد؛ اسکریپت Setup-GitHub.ps1 برای اجرای کاربر در Windows آماده شده است.

بنابراین این بسته سورس کامل و ابزار ساخت دارد، اما EXE یا Setup از پیش کامپایل‌شده نیست. GitHub Actions پس از راه‌اندازی مخزن، ساخت واقعی را روی Windows انجام می‌دهد.
