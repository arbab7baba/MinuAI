# سیاست امنیت (Security Policy)

## حفاظت از کلیدها و اسرار
- همه‌ی کلیدهای API و هدرهای اتصال‌دهنده‌ها (`ConnectorStore`) پیش از ذخیره روی دیسک با Windows **DPAPI** (`Vault`) رمزنگاری می‌شوند.
- پیش از ارسال پیام‌ها و خروجی ابزارها به مدل‌های ابری، `SecretScrubber` کلیدهای رایج (OpenAI، Anthropic، OpenRouter، Google API، GitHub، Slack، AWS، توکن Bearer، JWT و کلید خصوصی PEM) را شناسایی و ماسک می‌کند.
- فایل‌های خصوصی زیر هرگز نباید در مخزن عمومی یا خصوصی کامیت شوند: `tools/license-keys/`، `tools/signing/`، `*.pem`، `*.pfx`، `*.key`، `license.key`، `state.json` و `chat.db`.
- همه‌ی مسیرهای تغییردهنده‌ی API محلی فقط روی `127.0.0.1` گوش می‌دهند و دارای محافظ CSRF (`X-MinuAI: 1`) هستند.

## گزارش آسیب‌پذیری
لطفاً آسیب‌پذیری‌های امنیتی را به‌صورت عمومی در Issue ثبت نکنید و از طریق پیام مستقیم یا قابلیت Private Vulnerability Reporting در گیت‌هاب گزارش دهید.
