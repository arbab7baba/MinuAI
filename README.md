# MinuAI Pro

نرم‌افزار دسکتاپ ویندوز ۶۴ بیتی (`.NET 10` + `WebView2` + `Kestrel` داخلی روی `127.0.0.1`) با رابط کاربری کاملاً دوزبانه (**فارسی RTL / انگلیسی LTR**).

## ساختار پروژه
- `src/MinuAI.Core` — درگاه محلی سازگار با OpenAI/Anthropic، مسیریابی با `failover`، ذخیره‌سازی SQLite، رمزنگاری `DPAPI` (`Vault`)، مدیریت چند حساب گوگل/جیمیل با OAuth 2.0 + PKCE (`GoogleAccounts`) و حفاظت از اسرار خروجی (`SecretScrubber`).
- `src/MinuAI.Agent` — حلقه‌ی عامل، ابزارهای فایل و ترمینال، `checkpoint`/`diff` و عملیات گیت محلی (`GitStatus`).
- `src/MinuAI.Computer` — اسکرین‌شات و کنترل ماوس/کیبورد واقعی با تأیید مرحله‌ای و توقف فوری.
- `src/MinuAI.Tools` — اسناد (`docx`، `xlsx`، `pptx`، `pdf`)، کنترل مرورگرهای Chromium از طریق CDP (`CdpClient`)، اتصال‌دهنده‌های HTTP رمزنگاری‌شده با DPAPI (`ConnectorStore`)، MCP، مهارت‌ها و زمان‌بندی.
- `src/MinuAI.Desktop` — برنامه‌ی دسکتاپ و API محلی با محافظ CSRF (`X-MinuAI: 1`) و اندپوینت‌های حساب گوگل (`/admin/api/google/*`).
- `src/MinuAI.Ui` — رابط وب داخلی دوزبانه (`app.js` / `i18n.js`).
- `src/MinuAI.LicenseServer` / `MinuAI.LicenseTool` / `MinuAI.Setup` / `MinuAI.Uninstall` — اجزای اختیاری نصب و لایسنس تجاری (در بیلد رایگان غیرفعال هستند).
- `tests/MinuAI.Tests` — مجموعه‌ی تست‌های واحد و یکپارچه (**۱۳۶ تست** پس از افزودن تست‌های `GoogleAccountTests`).

## پیش‌نیازها و اجرا از سورس
- Windows 10/11 (x64)
- .NET 10 SDK
- `git` (اختیاری، برای قابلیت‌های گیت در Cowork)

```powershell
dotnet build MinuAI.slnx -c Release
dotnet test MinuAI.slnx -c Release
```

### ساخت خروجی تک‌فایل (نسخه رایگان بدون نیاز به فعال‌سازی)
ساخت پیش‌فرض (بدون `-p:Commercial=true`) نسخه‌ی رایگان است و هیچ لایسنس یا فعال‌سازی نیاز ندارد:
```powershell
dotnet publish src\MinuAI.Desktop\MinuAI.Desktop.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -o dist-single
```

## ورود آنلاین با چند حساب گوگل / جیمیل
برنامه از ورود واقعی **OAuth 2.0 (Authorization Code + PKCE S256)** پشتیبانی می‌کند:
- توکن‌های `access_token`، `refresh_token` و در صورت وجود `client_secret` با Windows DPAPI در `google-accounts.json` رمزنگاری می‌شوند.
- از چند حساب گوگل به‌صورت هم‌زمان پشتیبانی می‌شود و می‌توان بین آن‌ها سوئیچ کرد یا حساب‌ها را حذف نمود.
- هیچ Client ID یا کلید جعلی درون مخزن قرار ندارد؛ کاربر باید یک **Desktop App OAuth Client ID** واقعی از Google Cloud Console بسازد و از طریق متغیر محیطی `MINUAI_GOOGLE_CLIENT_ID` یا اندپوینت `POST /admin/api/google/config` ثبت کند.
- اندپوینت‌های محلی: `GET /admin/api/google/accounts`، `POST /admin/api/google/config`، `POST /admin/api/google/login`، `POST /admin/api/google/switch` و `DELETE /admin/api/google/accounts/{id}`.

## بازنشانی رمز عبور داشبورد
رمز عبور فقط به‌صورت محلی (PBKDF2 با ۲۱۰ هزار تکرار) در `state.json` ذخیره می‌شود و بین نسخه‌ی رایگان و تجاری مشترک است. برای پاک کردن رمز (بدون حذف ارائه‌دهنده، کلیدها و گفتگوها):

```powershell
Reset-Password.cmd
```

یا مستقیم:

```powershell
MinuAI.exe --reset-password
```

## محدودیت‌های شفاف
- قابلیت‌های تولید تصویر و جستجوی وب نیازمند کلید کاربر هستند.
- کنترل مرورگر روی مرورگرهای خانواده‌ی Chromium نصب‌شده (از طریق CDP) کار می‌کند و Firefox پشتیبانی نمی‌شود.
- ورودی صوتی محلی با SAPI ویندوز است؛ تشخیص گفتار فارسی نیاز به نصب بسته‌ی گفتار فارسی ویندوز دارد.
- کلیدهای خصوصی امضای لایسنس، گواهی `.pfx` و فایل‌های اجرایی منتشرشده در این مخزن قرار داده نمی‌شوند.

## امنیت
جزئیات سیاست امنیت و گزارش آسیب‌پذیری در فایل `SECURITY.md` آمده است.
