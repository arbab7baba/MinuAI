MinuAI Pro 1.0.0 — نسخه تک‌فایل (ویندوز ۶۴ بیتی)
==============================================

اجرا
----
روی MinuAI.exe دوبار کلیک کنید. پنجره‌ی خود برنامه (WebView2) باز می‌شود و
در سینی سیستم هم می‌ماند. همان رابط روی آدرس زیر هم در دسترس است:
    http://127.0.0.1:20130
اگر این پورت اشغال باشد، تا ۱۲ پورت بعدی (20131 تا 20141) امتحان می‌شود.

بار اول یک رمز ورود تعیین می‌کنید. رمز فقط روی همین کامپیوتر و
به‌صورت هش PBKDF2 (۲۱۰هزار تکرار) ذخیره می‌شود.

آیکون و میانبر
--------------
آیکون اختصاصی MinuAI روی فایل اجرایی، پنجره‌ی برنامه، آیکن سینی سیستم و
فاوآیکن تب مرورگر ست شده است. میانبر «MinuAI» روی دسکتاپ و در منوی استارت
هم ساخته می‌شود؛ برای ساختن دوباره‌ی آن:
    powershell -ExecutionPolicy Bypass -File tools\make-shortcut.ps1
اگر آیکون فایل در Explorer قدیمی دیده شد، یک‌بار کش آیکون ویندوز را تازه کنید:
    ie4uinit.exe -show

نسخه تجاری (فروش)
-----------------
این پروژه دو بیلد می‌دهد:
  - نسخه رایگان/اجتماعی:  dist-single\MinuAI.exe  (بدون لایسنس)
  - نسخه تجاری:           dist-commercial\MinuAI-Setup-1.0.0.exe  (نصب‌کننده + لایسنس)

نصب نسخه تجاری:
  1) MinuAI-Setup-1.0.0.exe را اجرا کنید (یا بی‌صدا: --silent).
  2) برنامه در %LOCALAPPDATA%\Programs\MinuAI نصب می‌شود، میانبر دسکتاپ و
     منوی استارت ساخته می‌شود و در «افزودن یا حذف برنامه‌ها» ثبت می‌گردد.
  3) بار اول «شناسه دستگاه» را برای فروشنده بفرستید و کلید لایسنس بگیرید.
  4) کلید را در صفحه فعال‌سازی وارد کنید و شرایط استفاده را بپذیرید.
  حذف: از «افزودن یا حذف برنامه‌ها» یا Uninstall.exe داخل پوشه نصب.

ساختن بیلد تجاری:
    powershell -ExecutionPolicy Bypass -File tools\build-commercial.ps1

ساختن کلید امضا (یک‌بار، فقط روی سیستم فروشنده):
    powershell -ExecutionPolicy Bypass -File tools\new-license-key.ps1
  کلید عمومی چاپ‌شده را در src\MinuAI.Core\Licensing\LicensePublicKey.cs بگذارید
  و دوباره بیلد کنید. فایل private.pem را هرگز منتشر نکنید.

صدور لایسنس برای مشتری:
    powershell -ExecutionPolicy Bypass -File tools\issue-license.ps1 `
      -Customer "نام مشتری" -Machine "XXXX-XXXX-XXXX-XXXX" -Expires 2027-12-31
  بدون -Machine لایسنس به دستگاه خاصی مقید نمی‌شود؛ بدون -Expires دائمی است.

سرور لایسنس آنلاین (برای تست و فروش)
------------------------------------
اجرای سرور:
    $env:MINUAI_LICENSE_SIGNING_KEY = 'E:\GapGPT\MinuAI\tools\license-keys\private.pem'
    dotnet run --project src\MinuAI.LicenseServer
  پنل مدیریت:  http://127.0.0.1:20280/admin
  توکن مدیر در کنسول و در فایل admin-token.txt (داخل پوشه داده‌ی سرور) چاپ می‌شود.
  متغیرهای محیطی: MINUAI_LICENSE_PORT (پیش‌فرض 20280)، MINUAI_LICENSE_HOST
  (پیش‌فرض 0.0.0.0)، MINUAI_LICENSE_DATA، MINUAI_LICENSE_SIGNING_KEY،
  MINUAI_LICENSE_ADMIN_TOKEN.

فعال‌سازی در برنامه:
  در صفحه‌ی فعال‌سازی، زبانه‌ی «فعال‌سازی آنلاین» را بزنید، آدرس سرور (مثلاً
  http://127.0.0.1:20280) و کلید MINU-XXXX-... را وارد کنید. برنامه توکن
  امضاشده را از سرور می‌گیرد و ذخیره می‌کند. ورود کلید آفلاین هم مثل قبل کار می‌کند.
  در تنظیمات → لایسنس، دکمه‌ی «بررسی مجدد با سرور» وضعیت را از سرور می‌پرسد؛
  اگر فروشنده لایسنس را لغو کند برنامه قفل می‌شود و با بازگردانی دوباره باز می‌شود.
  برای استفاده‌ی واقعی، سرور را پشت HTTPS (nginx/IIS) بگذارید و توکن مدیر را
  غیرقابل حدس انتخاب کنید.

اجرای خودکار سرور با ویندوز:
  نسخه‌ی مستقل سرور در dist-license-server\MinuAI.LicenseServer.exe ساخته می‌شود
  (بدون نیاز به dotnet). برای اجرای خودکار هنگام ورود، یک تسک زمان‌بندی‌شده به نام
  «MinuAI License Server» ثبت شده است که tools\start-license-server.ps1 را بی‌صدا
  اجرا می‌کند. مشاهده/حذف تسک:
      Get-ScheduledTask -TaskName 'MinuAI License Server'
      Unregister-ScheduledTask -TaskName 'MinuAI License Server' -Confirm:$false
  اجرای دستی: powershell -ExecutionPolicy Bypass -File tools\start-license-server.ps1
  توقف: Get-Process MinuAI.LicenseServer | Stop-Process -Force
  (تسک هنگام ورود کاربر اجرا می‌شود؛ اجرا پیش از ورود نیاز به سرویس ویندوز و
   دسترسی Administrator دارد.)

امضای دیجیتال
-------------
همه‌ی فایل‌های اجرایی (برنامه، نصب‌کننده، حذف‌کننده، سرور لایسنس و ابزار فعال‌ساز)
با گواهی کد‌امضای MinuAI امضا می‌شوند:
  1) ساخت گواهی (یک‌بار): powershell -File tools\make-signing-cert.ps1
     خروجی: tools\signing\MinuAI-CodeSigning.pfx و .cer
  2) امضا: tools\build-commercial.ps1 خودش امضا می‌کند؛ برای فایل‌های تکی:
     powershell -File tools\sign-release.ps1 -Paths "dist-single\MinuAI.exe"
  3) اعتماد روی هر سیستم: گواهی .cer را در Trusted Root و Trusted Publisher
     همان کاربر نصب کنید تا ویندوز ناشر را معتبر بشناسد:
     certutil -addstore -user Root tools\signing\MinuAI-CodeSigning.cer
     certutil -addstore -user TrustedPublisher tools\signing\MinuAI-CodeSigning.cer
گواهی self-signed است؛ تا وقتی در سیستم مقصد اعتماد نشود، SmartScreen هشدار
«ناشر ناشناس» می‌دهد. برای توزیع عمومی باید گواهی Code Signing معتبر خریداری شود
و همان مسیر امضا با آن گواهی استفاده شود.

فراموشی رمز
-----------
1) برنامه را ببندید.
2) Reset-Password.cmd را اجرا کنید (یا: MinuAI.exe --reset-password).
   فقط رمز ورود پاک می‌شود؛ اتصال‌ها، مدل‌ها، کلیدها و گفتگوها می‌مانند.

کارهای انجام‌شده در این نسخه
---------------------------
- برنامه‌ی دسکتاپ واقعی: پنجره‌ی WebView2 + آیکن سینی سیستم + اجرای تک‌فایل.
- صفحه‌ی اول «گفتگو» است: فهرست گفتگوها در نوار کنار، انتخاب مدل، ارسال با Enter،
  دکمه‌ی توقف، کپی پیام و استریم واقعی (SSE).
- در گفتگو: تازه‌سازی پیام‌ها، کپی هر پیام و کپی کل گفتگو، درج پیام در ورودی،
  چسباندن از کلیپ‌بورد (متن یا تصویر) و کپی متن پیوست‌ها؛ پیوست هر نوع فایلی با
  انتخاب چندتایی، کشیدن‌ورهاکردن و Ctrl+V.
- تاریخچه‌ی گفتگوها در SQLite (WAL) ذخیره می‌شود؛ عنوان خودکار از اولین پیام.
- «وظیفه» (Cowork): هدف را به کارها تقسیم می‌کند (Planner)، هر کار را با حلقه‌ی
  واقعی ابزار اجرا می‌کند (Worker)، نتیجه را بازبینی می‌کند (Reviewer) و گزارش
  نهایی می‌نویسد. اجرای موازی با سقف قابل تنظیم و دکمه‌ی توقف فوری.
  صفحه‌ی وظیفه یک فضای کاری تمام‌قد است: نوار کناریِ تاریخچه با جستجو، جریان
  گفتگومانندِ کارها با نوار پیشرفت، و کادر فرمانِ ثابت در پایین (مدل، پوشه‌ی کار
  با انتخاب‌گر پوشه، تعداد موازی، اجازه‌ی شل). ترمینال و وضعیت گیت در کشوی ابزار.
- ابزارهای عامل: فهرست/خواندن/نوشتن فایل فقط داخل پوشه‌ی کار، و اجرای دستور
  فقط اگر خودتان برای آن وظیفه اجازه داده باشید. هر فراخوانی در
  `cowork-actions.log` ثبت می‌شود (بدون محتوای فایل و بدون راز).
- نقطه‌ی بازگردانی: پیش از هر نوشتن فایل، نسخه‌ی قبلی ذخیره می‌شود و در صفحه‌ی
  وظیفه هر تغییر با diff (خط‌های افزوده/حذف‌شده) و دکمه‌ی «بازگردانی» می‌آید.
  بازگردانی فایلِ تازه‌ساخته را حذف می‌کند و فایل تغییریافته را به بایت‌های قبلی
  برمی‌گرداند؛ مسیر بیرون از پوشه‌ی کار رد می‌شود.
- گفتگو با ابزار: اگر گفتگو به پروژه‌ای با پوشه‌ی کار وصل باشد، مدل فایل را
  فهرست/می‌خواند/می‌نویسد. JSON فراخوانی ابزار هرگز در متن پاسخ نمایش داده
  نمی‌شود؛ گام‌ها زیر پاسخ و تغییرات در «تغییرات فایل این گفتگو» با diff و
  بازگردانی می‌آیند.
- مدل‌های جانشین: فهرستی با کاما در تنظیمات عمومی؛ اگر مدل انتخابی در دسترس
  نباشد (مدل ناموجود، حساب بدون کلید، 429، timeout، قطع ارتباط) به‌ترتیب مدل
  بعدی امتحان می‌شود و پیام «از مدل دیگر استفاده شد» نشان داده می‌شود. خطای
  کلید نامعتبر یا درخواست نامعتبر باعث جانشینی نمی‌شود.
- اسلش‌کامند در چت (`/new`، `/model`، `/theme`، `/stop`، `/export`، `/search`،
  `/settings` و…) و پالت فرمان با `Ctrl+K`؛ با تایپ `/` فهرست فرمان‌ها زیر
  چت‌باکس می‌آید و با Enter اجرا می‌شود.
- فشرده‌سازی زمینه: در گفتگوهای بلند، بخش قدیمی تاریخچه به‌صورت خودکار خلاصه
  می‌شود تا زمینه سبک بماند؛ خلاصه در پایگاه‌داده ذخیره می‌شود و با ویرایش یا
  حذف هر پیام پاک می‌شود تا خلاصه‌ی کهنه استفاده نشود.
- مصرف توکن: توکن‌های گزارش‌شده توسط ارائه‌دهنده‌ها به تفکیک مدل جمع می‌شوند و
  در زبانه‌ی «مصرف» تنظیمات با بازه‌ی ۷/۳۰/۹۰/۳۶۵ روز نمایش داده می‌شوند.
- هوک ابزار: یک دستور شل اختیاری پیش و یک دستور پس از هر فراخوانی ابزار در
  پوشه‌ی کار اجرا می‌شود. متغیرهای `MINUAI_TOOL`، `MINUAI_TOOL_ARGS`،
  `MINUAI_TOOL_OK` و `MINUAI_WORKSPACE` در دسترس‌اند؛ خروجی غیرصفر هوک پیش از
  ابزار، آن فراخوانی را متوقف می‌کند.
- ابزارهای MCP: هر سرور فعال (stdio یا HTTP جریان‌پذیر) ابزارهایش را با نام
  `mcp.<سرور>.<ابزار>` در چت و وظیفه در اختیار مدل می‌گذارد؛ دکمه‌ی «بارگذاری
  ابزارها» در تنظیمات، فهرست را دوباره می‌خواند. اگر سرور با 401 پاسخ دهد و
  گزینه‌ی OAuth روشن باشد، جریان OAuth خودکار اجرا می‌شود: کشف متادیتا، ثبت
  پویای کلاینت، PKCE S256 و بازگشت روی `127.0.0.1`؛ توکن ذخیره و در درخواست‌های
  بعدی با هدر `Authorization: Bearer` فرستاده می‌شود.
- به‌روزرسانی امضاشده: مانیفست با RSA-SHA256 بررسی می‌شود و فایل فقط پس از
  تطابق SHA-256 دانلود می‌شود. پس از تأیید صریح شما، نصب‌کننده در حالت بی‌صدا
  (`--silent --dir`) اجرا و برنامه به‌روز می‌شود.
- پروکسی خروجی: در تنظیمات ← عمومی می‌توانید آدرس پروکسی HTTP/HTTPS را وارد کنید؛
  همه‌ی درخواست‌های مدل از آن عبور می‌کنند (برای سرویس‌هایی که کشور شما را مسدود
  کرده‌اند). گزینه‌ی «آدرس‌های محلی از پروکسی عبور نکنند» به‌صورت پیش‌فرض روشن است.
- ورودی صوتی: دکمه‌ی 🎙 در نوار ورودی گفتگو، اولین جمله را با موتور تشخیص گفتار
  ویندوز (محلی، بدون ارسال به اینترنت) به متن تبدیل می‌کند.
- PDF قابل انتخاب: خروجی PDF لایه‌ی متن نامرئی با فونت جاسازی‌شده دارد؛ متن فارسی
  قابل جست‌وجو و کپی است.
- بازار مهارت‌ها: فهرست JSON از یک آدرس HTTP(S) خوانده می‌شود و هر مهارت با
  یک کلیک به مهارت‌های محلی اضافه می‌شود (زبانه‌ی مهارت‌ها). با وارد کردن کلید
  عمومی، امضای RSA-SHA256 فهرست الزامی می‌شود و فهرست بدون امضا یا دست‌کاری‌شده
  رد می‌شود.
- ترمینال: اجرای دستور داخل پوشه‌ی کار با خروجی واقعی، مهلت ۱۲۰ ثانیه و لاگ در
  `terminal-actions.log`؛ در حالت «فقط‌خواندنی» مسدود است. وضعیت گیت (شاخه و
  فایل‌های تغییرکرده) هم از git نصب‌شده خوانده می‌شود و اگر نصب نباشد پیام
  شفاف می‌دهد.
- «کنترل کامپیوتر»: اسکرین‌شات واقعی صفحه، ماوس و کیبورد واقعی (SendInput)،
  فهرست و فوکوس پنجره‌ها. هر اقدام ورودی در حالت دستی منتظر تأیید شما می‌ماند؛
  فقط خواندن صفحه و فهرست پنجره‌ها بدون تأیید انجام می‌شود. دکمه‌ی توقف فوری و
  کلید Esc داخل پنجره‌ی مینو، اجرا را متوقف می‌کند. همه‌ی اقدام‌ها در
  `actions.log` ثبت می‌شوند و متن تایپ‌شده فقط با طولش ثبت می‌شود.
- اگر مدل تصویر ببیند (ارائه‌دهنده‌ی سازگار با OpenAI)، اسکرین‌شات به‌صورت
  تصویر به مدل داده می‌شود؛ در غیر این صورت عامل از فهرست پنجره‌ها کار می‌کند.
- تنظیمات یک‌جا جمع شده است (۱۵ زبانه): اتصال‌ها، مدل‌ها، کلیدهای API، درگاه،
  پروژه‌ها، حافظه، مهارت‌ها، قالب‌ها، زمان‌بندی، اتصال‌دهنده‌ها، پروتکل ابزار (MCP)،
  مرورگر، مصرف، وضعیت قابلیت‌ها، عمومی.
- ارائه‌دهنده‌ی دلخواه: هر Base URL با پروتکل OpenAI یا Anthropic، چند حساب با
  وزن و cooldown، کلید رمزشده با DPAPI و دکمه‌ی «تست» واقعی (/models).
- «مرورگر»: شناسایی خودکار Chrome، Edge، Brave، Opera، Vivaldi و Chromium روی
  همین کامپیوتر، انتخاب مرورگر یا مسیر دستی، پورت اشکال‌زدایی قابل تغییر، فهرست
  تب‌ها، باز کردن آدرس، خواندن متن، کلیک و تایپ از طریق CDP. فایرفاکس شناسایی
  می‌شود ولی پروتکل CDP ندارد و صریحاً رد می‌شود.
- پیوست فایل در گفتگو (متن، PDF، Word، Excel، PowerPoint) با استخراج متن محلی،
  جستجوی سراسری در گفتگوها/فایل‌ها/تنظیمات، و حافظه‌ی پروژه (context.md).
- پروژه‌ها با پوشه‌ی کار، فایل‌های زمینه و خواندن AGENTS.md.
- خروجی سند Word، PDF، ارائه PowerPoint و صفحه‌گسترده Excel با فرمول و نمودار؛
  هر خروجی بعد از ساخت با باز کردن مجدد بررسی می‌شود.
- مصورسازی HTML مستقل، قالب‌های شخصی، و صادرات گفتگو به Markdown/HTML/PDF.
- مهارت‌ها، زمان‌بندی محلی (تکرار شونده/یک‌باره با گزارش اجرای ازدست‌رفته)،
  اتصال‌دهنده‌های HTTP با تأیید و لاگ، و کلاینت MCP روی stdio و HTTP جریان‌پذیر
  (ابزارها و منابع).
- هدف با بودجه‌ی توکن/زمان، عامل‌های فرعی موازی با سقف هم‌زمانی، و حالت برنامه‌ریزی
  با ابزارهای فقط‌خواندنی.
- صدای خروجی با SAPI محلی (بدون ارسال به سرویس ابری).
- درگاه محلی سازگار با OpenAI روی /v1 (127.0.0.1 فقط).
- ارائه‌دهنده‌های چندحسابی با وزن چرخشی و failover روی 429/401/5xx.
- پشتیبانی از ارائه‌دهنده‌های OpenAI و Anthropic (تبدیل درخواست و استریم).
- مدل‌ها با شناسه‌ی providerId/modelId یا نام مدل.
- کلیدهای API با دامنه‌ی all یا free؛ کلید free به مدل غیررایگان 403 می‌دهد.
- رابط کاملاً دوزبانه (فارسی RTL / انگلیسی LTR) با تم روشن و تیره.
- ذخیره‌سازی اتمیک JSON و رمزنگاری رازها با DPAPI ویندوز.
- محافظ CSRF روی همه‌ی مسیرهای تغییردهنده (هدر X-MinuAI: 1).

آنچه هنوز کامل نیست (صادقانه)
------------------------------
- PDF تولیدشده لایه‌ی متن نامرئی با فونت جاسازی‌شده دارد؛ متن فارسی قابل جست‌وجو و کپی است
  (ظاهر صفحه همان رندر GDI+ است). استخراج متن از PDFهای ورودی هم برای فایل‌های دارای لایه‌ی متن کار می‌کند.
- تبدیل گفتار به متن محلی است (SAPI ویندوز، بدون ارسال به اینترنت) و با موتور نصب‌شدهٔ سیستم کار می‌کند؛
  این دستگاه فقط موتور انگلیسی دارد، پس فارسی نیاز به نصب بستهٔ زبان فارسی ویندوز دارد.
- تولید تصویر و جستجوی وب به کلید کاربر نیاز دارند و بدون کلید خطای شفاف می‌دهند.
- اتصال‌دهنده‌ها و MCP حداقلی هستند (ابزار/منبع)؛ OAuth فقط برای MCP over HTTP پیاده شده است.
- در چت، اگر گفتگو به پروژه‌ای با پوشه‌ی کار وصل باشد، حلقه‌ی ابزار فعال می‌شود:
  مدل فایل را فهرست/می‌خواند/می‌نویسد و هر نوشتن در «تغییرات فایل این گفتگو» با
  diff و بازگردانی می‌آید. اجرای دستور شل در چت پیش‌فرض خاموش است و با تیک
  «اجازهٔ اجرای دستور شل در چت» روشن می‌شود. گام‌های ابزار فقط تا پایان همان
  نوبت در حباب پاسخ می‌مانند و پس از بارگذاری مجدد صفحه نمایش داده نمی‌شوند
  (تغییرات فایل باقی می‌مانند).
- گیت فقط وضعیت را می‌خواند؛ کامیت، ساخت شاخه و بازگردانی با git در برنامه نیست.
- کنترل مرورگر فقط روی مرورگرهای Chromium نصب‌شده کار می‌کند؛ مرورگر داخلی
  جداگانه ساخته نشده است.
- کشف خودکار مدل‌ها از /models ارائه‌دهنده انجام نمی‌شود؛ مدل را دستی اضافه کنید.

نکته‌ها
-------
- برنامه تک‌فایل و self-contained است؛ نیازی به نصب .NET ندارد.
- هیچ درخواستی به سرورهای GapGPT فرستاده نمی‌شود.
- کلیدها و رازها هرگز در state.json یا app.log به‌صورت متن ساده نوشته نمی‌شوند.

------------------------------------------------------------

MinuAI Pro 1.0.0 — single-file build (Windows x64)
----------------------------------------------

Run MinuAI.exe. It opens its own WebView2 window and stays in the system tray.
The same UI is served at
    http://127.0.0.1:20130
If that port is busy it tries the next 12 ports (20131-20141).

On first run you set a password (PBKDF2, 210k iterations, local only).
Forgot it? Run Reset-Password.cmd or `MinuAI.exe --reset-password`; only the
password is cleared. Connections, models, keys and chats are kept.

Built in this version
---------------------
- A real desktop app: WebView2 window, tray icon, single-file build.
- Chat is the home screen: conversation list in the sidebar, model picker,
  Enter to send, Stop button, copy message, real SSE streaming.
- Chat history in SQLite (WAL); titles are auto-generated from the first message.
- Cowork: splits a goal into tasks (Planner), runs each with a real tool loop
  (Worker), reviews the result (Reviewer) and writes a final report. Parallel
  execution with a configurable ceiling and an instant Stop button.
  The Cowork page is a full-height workspace: a searchable history rail, a
  chat-style task timeline with a progress bar, and a fixed command box at the
  bottom (model, workspace with a folder picker, parallelism, shell toggle).
  The terminal and git status live in a tools drawer.
- Agent tools: list/read/write files inside the workspace only, plus shell
  commands only when you enabled them for that job. Every call is logged to
  `cowork-actions.log` (no file contents, no secrets).
- Checkpoints: the previous bytes of every written file are saved, and each
  change is listed in the job view with a diff (added/removed lines) and a
  Revert button. Reverting deletes a file the run created and restores a
  modified file to its old bytes; a path outside the workspace is refused.
- Chat with tools: when a conversation is attached to a project with a
  workspace, the model lists/reads/writes files. The tool-call JSON is never
  shown as answer text; steps appear under the reply and changes show up in
  "File changes in this chat" with a diff and a revert.
- Fallback models: a comma-separated list in General settings; when the chosen
  model cannot serve a turn (missing model, no usable account, 429, timeout,
  unreachable) the next model is tried and the UI says which one was used.
  An invalid key or a rejected request does not trigger a fallback.
- Slash commands in chat (`/new`, `/model`, `/theme`, `/stop`, `/export`,
  `/search`, `/settings`, …) and a command palette on `Ctrl+K`; typing `/`
  opens the command list under the composer and Enter runs it.
- Context compaction: in long conversations the older part of the history is
  summarized automatically so the context stays small; the summary is stored
  and cleared whenever a message is edited or deleted, so a stale summary is
  never reused.
- Token usage: tokens reported by providers are aggregated per model and shown
  in the Settings Usage tab for a 7/30/90/365-day range.
- Tool hooks: an optional shell command runs before and after every tool call
  inside the workspace. `MINUAI_TOOL`, `MINUAI_TOOL_ARGS`, `MINUAI_TOOL_OK` and
  `MINUAI_WORKSPACE` are available; a non-zero pre-hook blocks the call.
- MCP tools: every enabled server (stdio or streamable HTTP) exposes its tools
  to the model as `mcp.<server>.<tool>` in chat and Cowork; the Settings
  "Load tools" button re-reads the list. When the server answers 401 and OAuth
  is enabled, the OAuth flow runs automatically: metadata discovery, dynamic
  client registration, PKCE S256 and a loopback callback on `127.0.0.1`; the
  token is stored and sent as `Authorization: Bearer` on later requests.
- Signed updates: the manifest is verified with RSA-SHA256 and the file is
  downloaded only after its SHA-256 matches. After your explicit confirmation
  the installer runs silently (`--silent --dir`) to update the app.
- Skill marketplace: a JSON index is read from an HTTP(S) URL and any skill is
  installed into local skills with one click (Skills tab). With a public key
  configured, the index must carry a valid RSA-SHA256 signature; unsigned or
  tampered indexes are rejected.
- Terminal: runs a command inside the workspace with real output, a 120 s
  timeout and a log in `terminal-actions.log`; blocked in read-only mode. Git
  status (branch and changed files) is read from an installed git and says so
  clearly when git is missing.
- Computer Use: real screenshots, real mouse and keyboard (SendInput), window
  listing and focus. In manual mode every input action waits for your approval;
  only reading the screen and listing windows happen without asking. The Stop
  button and the Esc key inside the MinuAI window kill a run. Every action is
  logged to `actions.log`, and typed text is logged by length only.
- When the model can see images (OpenAI-compatible provider) the screenshot is
  sent as an image; otherwise the agent works from the window list.
- One Settings hub with 15 tabs: Connections, Models, API keys, Gateway, Projects,
  Memory, Skills, Templates, Schedules, Connectors, MCP, Browser, Usage,
  Capabilities, General.
- Custom endpoints: any Base URL with OpenAI or Anthropic protocol, multiple
  weighted accounts with cooldown, DPAPI-sealed keys, and a real /models test.
- Browser: auto-detects Chrome, Edge, Brave, Opera, Vivaldi and Chromium on this
  machine, lets you pick one or a custom path, set the debugging port, list tabs,
  navigate, read text, click and type over CDP. Firefox is detected but has no
  CDP and is refused explicitly.
- Chat attachments (text, PDF, Word, Excel, PowerPoint) with local text
  extraction, global search across chats/files/settings, and project memory
  (context.md).
- Projects with a workspace, context files and AGENTS.md support.
- Word, PDF, PowerPoint and Excel output (formulas and a chart); every file is
  re-opened and verified after it is written.
- Standalone HTML visualizations, personal templates, and chat export to
  Markdown/HTML/PDF.
- Skills, local schedules (recurring/one-shot with missed-run reporting), HTTP
  connectors with approval and a log, and an MCP client over stdio and
  streamable HTTP (tools and resources).
- Goals with token/time budgets, parallel sub-agents with a concurrency cap, and
  a plan mode with read-only tools.
- Speech output through local SAPI (nothing is sent to a cloud service).
- Local OpenAI-compatible gateway on /v1 (loopback only).
- Multi-account providers with rotation and failover on 429/401/5xx.
- OpenAI and Anthropic upstreams (request translation and streaming).
- Models callable as providerId/modelId or by model id.
- API keys with all/free scope; a free key gets 403 on non-free models.
- Fully bilingual UI (Persian RTL / English LTR) with light and dark themes.
- Atomic JSON persistence; secrets sealed with Windows DPAPI.
- CSRF guard (X-MinuAI: 1) on every mutating admin route.

Still incomplete (honest status)
--------------------------------
- Generated PDFs carry an invisible text layer with an embedded font, so Persian
  text can be searched and copied (the page still looks exactly like the GDI+
  render). Extracting text from incoming PDFs works when they have a text layer.
- Speech-to-text is local (Windows SAPI, nothing leaves the machine) and uses the
  recognizer installed on the system; this machine only has the English one, so
  Persian needs the Windows Persian speech pack.
- Image generation and web search need your own key and fail clearly without one.
- Connectors and MCP are minimal (tools/resources); OAuth is implemented for MCP over HTTP only.
- In chat, when the conversation is attached to a project with a workspace, the
  tool loop is active: the model lists/reads/writes files and every write shows
  up under "File changes in this chat" with a diff and a revert. Shell commands
  in chat are off by default and turn on with the "Allow shell commands in chat"
  checkbox. Tool steps stay in the reply bubble for that turn only and are not
  re-rendered after a page reload (file changes are kept).
- Git is read-only status; commit, branch creation and git-based revert are not
  in the app.
- Browser control works only on installed Chromium browsers; there is no
  separate built-in browser engine.
- Models are added manually; discovery from a provider /models endpoint is not wired yet.

Online license server
---------------------
Run it with the seller signing key:
    $env:MINUAI_LICENSE_SIGNING_KEY = 'E:\GapGPT\MinuAI\tools\license-keys\private.pem'
    dotnet run --project src\MinuAI.LicenseServer
Admin panel: http://127.0.0.1:20280/admin (the admin token is printed on the
console and stored in admin-token.txt in the server data folder).
Environment: MINUAI_LICENSE_PORT (20280), MINUAI_LICENSE_HOST (0.0.0.0),
MINUAI_LICENSE_DATA, MINUAI_LICENSE_SIGNING_KEY, MINUAI_LICENSE_ADMIN_TOKEN.

In the app, open the activation screen, choose the "online activation" tab,
enter the server URL and a MINU-XXXX-... key. The app receives a signed token
and stores it; offline key entry still works. Settings -> License has a
"re-check with server" button. Revoking a license locks the app, and restoring
it unlocks the app again. Put the server behind HTTPS for real deployments.

The standalone server is published to dist-license-server\MinuAI.LicenseServer.exe
(no .NET install needed). A scheduled task named "MinuAI License Server" starts
it silently at login via tools\start-license-server.ps1. Inspect or remove it:
    Get-ScheduledTask -TaskName 'MinuAI License Server'
    Unregister-ScheduledTask -TaskName 'MinuAI License Server' -Confirm:$false
Start manually: powershell -ExecutionPolicy Bypass -File tools\start-license-server.ps1
Stop: Get-Process MinuAI.LicenseServer | Stop-Process -Force

No request is ever sent to GapGPT servers.
