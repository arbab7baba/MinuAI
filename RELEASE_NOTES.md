# MinuAI Pro — نسخه رایگان `v1.0.0-free`

## فارسی

**MinuAI Pro** یک دستیار دسکتاپ بومی برای ویندوز ۶۴ بیتی است که روی `.NET 10`، `WebView2` و سرویس محلی `Kestrel` (`127.0.0.1`) اجرا می‌شود و رابط کاربری کاملاً دوزبانه (**فارسی راست‌به‌چپ / انگلیسی چپ‌به‌راست**) دارد.

این انتشار، **نسخه‌ی رایگان (Community)** است و برای اجرا به **هیچ لایسنس یا فعال‌سازی نیاز ندارد**.

### ویژگی‌های کلیدی
- **ورود آنلاین با چند حساب گوگل / جیمیل**: پیاده‌سازی واقعی `OAuth 2.0 (Authorization Code + PKCE S256)` با امکان افزودن چند حساب، سوئیچ سریع بین آن‌ها و حذف حساب‌ها؛ توکن‌ها فقط به‌صورت محلی با **Windows DPAPI** رمزنگاری می‌شوند.
- **حریم خصوصی و امنیت محلی**: رمزنگاری اسرار و هدرهای اتصال‌دهنده‌ها با **DPAPI**، محافظ CSRF محلی (`X-MinuAI: 1`) و ماژول `SecretScrubber` برای پاک‌سازی کلیدهای حساس پیش از ارسال پیام‌ها و خروجی ابزارها به مدل‌های راه دور.
- **ابزارهای واقعی توسعه و Cowork**: بررسی وضعیت، تفاوت (`diff`)، شاخه‌ها، ساخت `commit` و بازگردانی فایل‌ها با گیت محلی.
- **اسناد و کنترل مرورگر**: تولید و کار با فایل‌های `docx`، `xlsx`، `pptx`، `pdf` و کنترل مرورگرهای خانواده‌ی Chromium از طریق **CDP** (تب‌ها، اسکرین‌شات و انتظار بارگذاری).
- **مجموعه تست تأییدشده**: اجرای موفق **۱۳۶ تست از ۱۳۶ تست** واحد و یکپارچه روی `.NET 10`.

### نصب و اجرای سریع
1. فایل تک‌فایل اجرایی نسخه‌ی رایگان را از بخش **Assets** همین انتشار دانلود کنید و روی **Windows 10/11 (x64)** اجرا نمایید.
2. برای اتصال به حساب‌های گوگل/جیمیل، یک **Desktop App OAuth Client ID** در **Google Cloud Console** بسازید و در تب **تنظیمات ← حساب‌های گوگل** وارد و ذخیره کنید (یا متغیر محیطی `MINUAI_GOOGLE_CLIENT_ID` را تنظیم نمایید).
3. برای ساخت از سورس:
   ```powershell
   dotnet test MinuAI.slnx -c Release
   dotnet publish src\MinuAI.Desktop\MinuAI.Desktop.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -o dist-single
   ```

### محدودیت‌های شفاف
- برای قابلیت‌های جستجوی وب و تولید تصویر، وارد کردن کلید API شخصی کاربر لازم است.
- کنترل مرورگر روی مرورگرهای خانواده‌ی Chromium (از طریق CDP) کار می‌کند و Firefox پشتیبانی نمی‌شود.
- ورودی صوتی محلی با SAPI ویندوز است؛ تشخیص گفتار فارسی نیاز به نصب بسته‌ی گفتار فارسی ویندوز دارد.

---

## English

**MinuAI Pro** is a native 64-bit Windows desktop AI assistant built on `.NET 10`, `WebView2`, and a local `Kestrel` server (`127.0.0.1`), featuring a fully bilingual (**Persian RTL / English LTR**) interface.

This release is the **Free (Community) Edition** — **no license key or activation required**.

### Highlights
- **Multi-Account Google / Gmail Login**: Real `OAuth 2.0 (Authorization Code + PKCE S256)` sign-in supporting multiple accounts, quick switching, and removal. Tokens are encrypted locally on disk with **Windows DPAPI**.
- **Local Security & Privacy**: DPAPI-encrypted connector headers (`ConnectorStore`), local CSRF guard (`X-MinuAI: 1`), and `SecretScrubber` redacting common API keys, JWTs, Bearer tokens, and PEM keys before outbound model requests.
- **Built-in Git & Cowork Tools**: Local `diff`, branch listing/checkout, `commit`, and file restore directly from the app.
- **Documents & Browser Automation**: Support for `docx`, `xlsx`, `pptx`, `pdf` generation and **Chromium CDP** browser control (tabs, screenshots, load wait).
- **Verified Build**: **136 / 136 tests passing** on `.NET 10`.

### Quick Start
1. Download the single-file free executable from the **Assets** section on **Windows 10/11 (x64)** and run it.
2. To enable online Gmail sign-in, create a **Desktop App OAuth Client ID** in **Google Cloud Console** and enter it under **Settings → Google accounts** (or set `MINUAI_GOOGLE_CLIENT_ID`).
3. Build from source:
   ```powershell
   dotnet test MinuAI.slnx -c Release
   dotnet publish src\MinuAI.Desktop\MinuAI.Desktop.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -o dist-single
   ```

### Transparent Limitations
- Web search and image generation require the user's own API keys.
- Browser automation works with Chromium-based browsers via CDP (Firefox is not supported).
- Local voice input uses Windows SAPI; Persian speech recognition requires the Windows Persian speech pack.
