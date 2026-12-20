namespace MinuAI.Tools.Parity;

/// <summary>How a §4.5 capability stands right now. Every row must have one.</summary>
public enum ParityStatus
{
    /// <summary>Implemented and covered by a real test.</summary>
    Done,

    /// <summary>Real but limited; the limitation is stated in the reason.</summary>
    Partial,

    /// <summary>Code exists but needs a user-supplied key or an external service.</summary>
    NeedsKey,

    /// <summary>Not possible on this machine/stack; the reason says why.</summary>
    Impossible
}

/// <summary>One row of the GapGPT parity table.</summary>
public sealed record ParityRow(
    string Id,
    string Fa,
    string En,
    ParityStatus Status,
    string ReasonFa,
    string ReasonEn,
    string Route);

/// <summary>
/// The single source of truth behind the parity page. The UI renders this list
/// verbatim, so a capability can never be silently missing from the status view.
/// </summary>
public static class ParityCatalog
{
    public static IReadOnlyList<ParityRow> Rows { get; } = new ParityRow[]
    {
        new("chat", "گفتگو", "Chat", ParityStatus.Done,
            "استریم SSE، تاریخچهٔ SQLite، پیوست فایل، جستجو در پیام‌ها.",
            "SSE streaming, SQLite history, file attachments, message search.",
            "chat"),
        new("chattools", "ابزار در چت", "Tools in chat", ParityStatus.Done,
            "وقتی گفتگو به پروژه‌ای با پوشه‌ی کار وصل باشد، مدل می‌تواند فایل را فهرست/بخواند/بنویسد؛ " +
            "هر نوشتن diff و بازگردانی دارد و شل فقط با اجازه‌ی شما اجرا می‌شود.",
            "When a chat belongs to a project with a workspace, the model can list/read/write files; " +
            "every write has a diff and a revert, and shell runs only when you allow it.",
            "chat"),
        new("project", "پروژه", "Project", ParityStatus.Done,
            "پوشهٔ کار، فایل‌های زمینه، مدل و دستورالعمل مخصوص هر پروژه.",
            "Workspace folder, context files, per-project model and instructions.",
            "settings/projects"),
        new("document", "سند", "Document", ParityStatus.Done,
            "ساخت Word (.docx) با RTL و فونت فارسی؛ خروجی با باز کردن مجدد بررسی می‌شود.",
            "Builds Word (.docx) with RTL and a Persian font; verified by reopening.",
            "tools"),
        new("pdf", "PDF", "PDF", ParityStatus.Done,
            "ساخت PDF واقعی با لایهٔ متن نامرئی و فونت جاسازی‌شده: متن فارسی جست‌وجو و کپی می‌شود. " +
            "ادغام و استخراج متن/جدول برای PDFهای متنی پشتیبانی می‌شود.",
            "Real PDF output with an invisible text layer and an embedded font, so Persian text can be " +
            "searched and copied. Merge and text/table extraction work for text-based PDFs.",
            "tools"),
        new("presentation", "ارائه", "Presentation", ParityStatus.Done,
            "ساخت PowerPoint (.pptx) با اسلاید عنوان و متن RTL؛ با باز کردن مجدد بررسی می‌شود.",
            "Builds PowerPoint (.pptx) with RTL title and body slides; verified by reopening.",
            "tools"),
        new("spreadsheet", "صفحه‌گسترده", "Spreadsheet", ParityStatus.Done,
            "ساخت Excel (.xlsx) با فرمول و نمودار میله‌ای؛ مقادیر و فرمول‌ها بازخوانی می‌شوند.",
            "Builds Excel (.xlsx) with formulas and a bar chart; values and formulas are read back.",
            "tools"),
        new("visualization", "مصورسازی", "Visualization", ParityStatus.Done,
            "HTML مستقل با نمودار SVG و جدول داده، بدون وابستگی به اینترنت.",
            "Standalone HTML with an SVG chart and data table, no internet dependency.",
            "tools"),
        new("template", "قالب", "Template", ParityStatus.Done,
            "ذخیرهٔ یک فایل موجود به‌عنوان قالب و ساخت فایل جدید از آن.",
            "Save an existing file as a template and create a new file from it.",
            "settings/templates"),
        new("image", "تصویر", "Image", ParityStatus.NeedsKey,
            "فراخوانی واقعی endpoint تصویر سازگار OpenAI؛ بدون کلید تصویرساز، خطای شفاف برمی‌گردد.",
            "Calls a real OpenAI-compatible image endpoint; without an image-capable key it fails clearly.",
            "tools"),
        new("websearch", "جستجوی وب", "Web search", ParityStatus.NeedsKey,
            "اتصال به Brave/Tavily با کلید کاربر؛ نتیجه شامل منبع و تاریخ است. بدون کلید خطا می‌دهد.",
            "Calls Brave/Tavily with the user's key; results include source and date. Fails clearly without a key.",
            "tools"),
        new("browser", "مرورگر", "Browser", ParityStatus.Partial,
            "کنترل مرورگرهای نصب‌شده‌ی کاربر (Chrome، Edge، Brave، Opera، Vivaldi، Chromium) از طریق CDP: " +
            "شناسایی خودکار، انتخاب مرورگر یا مسیر دستی، تب‌ها، باز کردن آدرس، خواندن متن، کلیک و تایپ. " +
            "فایرفاکس شناسایی می‌شود ولی CDP ندارد. مرورگر داخلی جداگانه ساخته نشده است.",
            "Controls the user's installed Chromium-family browsers (Chrome, Edge, Brave, Opera, Vivaldi, Chromium) " +
            "via CDP: auto-detect, pick a browser or custom path, tabs, navigate, read text, click, type. " +
            "Firefox is detected but has no CDP. No separate built-in browser engine.",
            "tools"),
        new("computer", "کنترل کامپیوتر", "Computer Use", ParityStatus.Done,
            "اسکرین‌شات واقعی، ماوس/کیبورد با SendInput، تأیید مرحله‌ای، توقف با Esc و لاگ اقدام‌ها.",
            "Real screenshots, mouse/keyboard via SendInput, step confirmation, Esc kill switch and an action log.",
            "computer"),
        new("schedule", "زمان‌بندی", "Scheduled tasks", ParityStatus.Done,
            "زمان‌بندی محلی یک‌باره/تکرارشونده؛ اگر برنامه خاموش بوده، در اجرای بعدی وضعیت گزارش می‌شود.",
            "Local one-off/recurring schedules; missed runs are reported on the next launch.",
            "settings/schedules"),
        new("skill", "مهارت", "Skill", ParityStatus.Done,
            "پوشهٔ مهارت با SKILL.md و منابع؛ ساخت، ویرایش، حذف و تزریق در دستور سیستم.",
            "Skill folders with SKILL.md and resources; create, edit, delete and inject into the system prompt.",
            "settings/skills"),
        new("plugin", "افزونه", "Plugin / Connector", ParityStatus.Partial,
            "اتصال‌دهندهٔ HTTP با مانیفست و مجوز صریح کاربر؛ هر فراخوانی در لاگ ثبت می‌شود.",
            "HTTP connector with a manifest and explicit user permission; every call is logged.",
            "settings/connectors"),
        new("mcp", "پروتکل ابزار", "MCP", ParityStatus.Done,
            "کلاینت JSON-RPC روی stdio و HTTP جریان‌پذیر با OAuth خودکار (کشف متادیتا، ثبت پویای کلاینت، " +
            "PKCE S256 و بازگشت روی loopback)؛ ابزارهای هر سرور فعال با نام mcp.<سرور>.<ابزار> " +
            "در چت و وظیفه در دسترس مدل‌اند و دکمه‌ی بارگذاری مجدد ابزارها در تنظیمات هست.",
            "JSON-RPC client over stdio and streamable HTTP with automatic OAuth (metadata discovery, dynamic " +
            "client registration, PKCE S256, loopback callback); every enabled server's tools are exposed to the " +
            "model as mcp.<server>.<tool> in chat and Cowork, with a reload button in Settings.",
            "settings/mcp"),
        new("subagent", "عامل فرعی", "Sub-agent", ParityStatus.Done,
            "اجرای موازی با سقف هم‌زمانی و توقف فوری؛ هر عامل حلقهٔ ابزار مستقل دارد.",
            "Parallel runs with a concurrency cap and a kill switch; each agent has its own tool loop.",
            "cowork"),
        new("goal", "هدف", "Goal", ParityStatus.Done,
            "هدف با بودجهٔ توکن/زمان، شمارش واقعی مصرف و وضعیت (فعال/کامل/متوقف).",
            "Goal with a token/time budget, real usage counting and status (active/complete/stopped).",
            "chat"),
        new("memory", "حافظه", "Memory", ParityStatus.Done,
            "حافظهٔ پروژه (context.md) و حافظهٔ بلندمدت قابل ویرایش، تزریق‌شده در گفتگو.",
            "Editable project memory (context.md) and long-term memory, injected into chats.",
            "settings/memory"),
        new("agentsmd", "دستورالعمل", "AGENTS.md", ParityStatus.Done,
            "خواندن AGENTS.md از ریشهٔ پوشهٔ کار و رعایت آن در دستور سیستم.",
            "Reads AGENTS.md from the workspace root and follows it in the system prompt.",
            "settings/projects"),
        new("voice", "صدا", "Voice input", ParityStatus.Partial,
            "تشخیص گفتار محلی با SAPI ویندوز (بدون ارسال به ابر). زبان فارسی فقط اگر بستهٔ گفتار فارسی نصب باشد.",
            "Local speech recognition through Windows SAPI (nothing leaves the machine). Persian only if the Persian speech pack is installed.",
            "chat"),
        new("model", "مدل", "Model picker", ParityStatus.Done,
            "انتخاب مدل در هر گفتگو و ارسال reasoning_effort فقط وقتی ارائه‌دهنده پشتیبانی کند.",
            "Per-chat model choice and reasoning_effort sent only when the provider supports it.",
            "chat"),
        new("customendpoint", "ارائه‌دهنده‌ی دلخواه", "Custom endpoint", ParityStatus.Done,
            "افزودن هر تعداد ارائه‌دهنده با Base URL دلخواه، پروتکل OpenAI یا Anthropic، چند حساب با وزن و " +
            "cooldown، کلید رمزشده با DPAPI و دکمه‌ی تست واقعی /models که کد وضعیت و پیام خطای اصلی را نشان می‌دهد.",
            "Add any number of providers with a custom Base URL, OpenAI or Anthropic protocol, multiple weighted " +
            "accounts with cooldown, DPAPI-sealed keys, and a real /models test that shows the status code and upstream error.",
            "connections"),
        new("plan", "برنامه‌ریزی", "Plan mode", ParityStatus.Done,
            "حالت برنامه‌ریزی با ابزارهای فقط‌خواندنی؛ هیچ فایلی تغییر نمی‌کند.",
            "Plan mode with read-only tools; no file is changed.",
            "cowork"),
        new("permissions", "مجوز", "Permissions", ParityStatus.Done,
            "سطح دسترسی فایل و سیاست تأیید قابل تنظیم برای وظیفه و کنترل کامپیوتر.",
            "Configurable file access level and confirmation policy for Cowork and Computer Use.",
            "settings/general"),
        new("search", "جستجو", "Global search", ParityStatus.Done,
            "جستجوی سراسری در گفتگوها، وظیفه‌ها، اجراهای کامپیوتر، فایل‌های پروژه و تنظیمات.",
            "Global search across chats, jobs, computer runs, project files and settings.",
            "search"),
        new("export", "صادرات", "Export", ParityStatus.Done,
            "خروجی Markdown، HTML و PDF از هر گفتگو.",
            "Markdown, HTML and PDF export of any conversation.",
            "chat"),
        new("notifications", "اعلان", "Notifications", ParityStatus.Done,
            "اعلان پایان کار در سینی، اجرای خودکار با ویندوز و وضعیت زمان‌بندی‌های ازدست‌رفته.",
            "Tray notification when a run finishes, start with Windows, and missed-schedule reporting.",
            "settings/general"),
        new("checkpoint", "نقطهٔ بازگردانی", "Checkpoint", ParityStatus.Done,
            "پیش از هر نوشتن فایل، نسخهٔ قبلی ذخیره می‌شود؛ هر تغییر در صفحهٔ وظیفه با diff و دکمهٔ بازگردانی می‌آید.",
            "The previous bytes of every written file are saved; each change is listed with a diff and a revert button.",
            "cowork"),
        new("terminal", "ترمینال", "Terminal", ParityStatus.Done,
            "اجرای دستور در پوشهٔ کار با مهلت ۱۲۰ ثانیه، خروجی واقعی، لاگ هر اجرا و مسدود در حالت فقط‌خواندنی.",
            "Runs a command in the workspace with a 120 s timeout, real output, a per-run log, and blocked in read-only mode.",
            "cowork"),
        new("git", "گیت", "Git", ParityStatus.Done,
            "وضعیت مخزن، diff، فهرست/ساخت/تعویض شاخه، کامیت و بازگردانی فایل از طریق git نصب‌شده (با اعتبارسنجی نام شاخه و مسیر نسبی). push/pull/merge در برنامه نیست.",
            "Status, diff, list/create/checkout branch, commit and file restore via installed git (with branch name and relative path validation). Push/pull/merge are not in the app.",
            "cowork"),
        new("context", "فشرده‌سازی زمینه", "Context compaction", ParityStatus.Done,
            "گفتگوهای بلند به‌صورت خودکار خلاصه می‌شوند؛ خلاصه در پایگاه‌داده ذخیره می‌شود و با ویرایش یا حذف پیام پاک می‌شود.",
            "Long conversations are summarized automatically; the summary is stored and cleared whenever a message is edited or deleted.",
            "chat"),
        new("usage", "مصرف توکن", "Token usage", ParityStatus.Done,
            "مصرف توکن هر ارائه‌دهنده/مدل از پاسخ‌های واقعی جمع می‌شود و در تب «مصرف» تنظیمات با بازه‌ی زمانی نمایش داده می‌شود.",
            "Token usage per provider/model is aggregated from real responses and shown in the Settings Usage tab with a date range.",
            "settings/usage"),
        new("hooks", "هوک ابزار", "Tool hooks", ParityStatus.Done,
            "دستور شل پیش/پس از هر فراخوانی ابزار در پوشه‌ی کار اجرا می‌شود؛ هوک پیش از ابزار با خروجی غیرصفر فراخوانی را متوقف می‌کند.",
            "A shell command runs before/after every tool call inside the workspace; a non-zero pre-hook blocks the call.",
            "settings/general"),
        new("update", "به‌روزرسانی امضاشده", "Signed update", ParityStatus.Done,
            "مانیفست امضاشده با RSA-SHA256 بررسی می‌شود و فایل فقط پس از تطابق SHA-256 دانلود می‌شود؛ " +
            "سپس با تأیید صریح کاربر نصب‌کننده در حالت بی‌صدا (--silent --dir) اجرا و برنامه به‌روز می‌شود.",
            "A manifest signed with RSA-SHA256 is verified and the file is downloaded only after its SHA-256 " +
            "matches; after explicit user confirmation the installer runs silently (--silent --dir) to update the app.",
            "settings/general"),
        new("marketplace", "بازار مهارت‌ها", "Skill marketplace", ParityStatus.Done,
            "فهرست JSON مهارت‌ها از یک آدرس HTTP(S) خوانده می‌شود؛ با تنظیم کلید عمومی، امضای RSA-SHA256 " +
            "فهرست الزامی و ناسازگاری رد می‌شود و هر مهارت با یک کلیک نصب می‌شود.",
            "A JSON skill index is read from an HTTP(S) URL; when a public key is configured the index must carry a " +
            "valid RSA-SHA256 signature, and any skill installs into local skills with one click.",
            "settings/skills"),
        new("secretscrub", "حفاظت از اسرار خروجی", "Secret scrubbing guard", ParityStatus.Done,
            "پیش از ارسال پیام‌ها یا خروجی ابزارها به مدل‌های ابری، کلیدهای API، توکن Bearer، JWT و کلید خصوصی شناسایی و ماسک می‌شوند؛ مقدار خام در لاگ ثبت نمی‌شود.",
            "Before messages or tool outputs are sent to remote models, API keys, bearer tokens, JWTs and private keys are detected and redacted without logging raw values.",
            "settings/general")
    };

    public static string StatusKey(ParityStatus status) => status switch
    {
        ParityStatus.Done => "done",
        ParityStatus.Partial => "partial",
        ParityStatus.NeedsKey => "needsKey",
        _ => "impossible"
    };
}
