# MinuAI Pro

**Native 64-bit Windows desktop AI assistant (`.NET 10` + `WebView2` + local `Kestrel` on `127.0.0.1`) with a bilingual UI (`English LTR` / `Persian RTL`) and multi-account Google/Gmail OAuth 2.0 sign-in.**

**[Latest Release (`v1.0.0-free`)](https://github.com/arbab7baba/MinuAI-Pro/releases/tag/v1.0.0-free)** | **[Persian Guide (`README-fa.txt`)](README-fa.txt)** | **[Security Policy (`SECURITY.md`)](SECURITY.md)**

This repository currently ships the **Free (Community) Edition** — **no license key or activation is required**.

## Highlights
- **Multi-Account Google / Gmail Sign-In**: Real `OAuth 2.0 (Authorization Code + PKCE S256)` with `prompt=select_account`, supporting multiple connected accounts, instant switching, and account removal. Tokens and optional client secrets are encrypted locally on disk with **Windows DPAPI** (`google-accounts.json`).
- **Local Security & Privacy**: DPAPI-encrypted connector headers (`ConnectorStore`), local CSRF guard (`X-MinuAI: 1`), and `SecretScrubber` redacting PEM private keys, Bearer tokens, JWTs, and common API keys before outbound remote model calls.
- **Built-in Git & Cowork Tools**: Local `diff`, branch listing/checkout, `commit`, and file restore directly from the app.
- **Documents & Browser Control**: Generation/handling for `docx`, `xlsx`, `pptx`, and `pdf`, plus **Chromium CDP** automation (`new_tab`, `activate_tab`, `close_tab`, screenshots, and page load wait).
- **Verified Test Suite**: **136 / 136 tests passing** on `.NET 10` (`MinuAI.Tests`).

## Project Structure
- `src/MinuAI.Core` — Local OpenAI/Anthropic-compatible gateway, failover routing, SQLite storage, DPAPI encryption (`Vault`), multi-account Google OAuth (`GoogleAccounts`), and `SecretScrubber`.
- `src/MinuAI.Agent` — Agent loop, file/terminal tools, checkpoints/diff, and local Git operations (`GitStatus`).
- `src/MinuAI.Computer` — Real screenshot capture and mouse/keyboard control with step confirmation and instant stop.
- `src/MinuAI.Tools` — Documents (`docx`, `xlsx`, `pptx`, `pdf`), Chromium CDP client (`CdpClient`), DPAPI-sealed HTTP connectors (`ConnectorStore`), MCP, skills, and scheduling.
- `src/MinuAI.Desktop` — Desktop host and local Admin API (including `/admin/api/google/*`).
- `src/MinuAI.Ui` — Bilingual embedded web UI (`app.js` / `i18n.js`).
- `src/MinuAI.LicenseServer` / `MinuAI.LicenseTool` / `MinuAI.Setup` / `MinuAI.Uninstall` — Optional commercial licensing/installer components (disabled in default free builds).
- `tests/MinuAI.Tests` — Unit and integration test suite (**136 tests**).

## Requirements & Build from Source
- Windows 10/11 (x64)
- `.NET 10 SDK`
- `git` (optional, for Cowork Git features)

```powershell
dotnet build MinuAI.slnx -c Release
dotnet test MinuAI.slnx -c Release
```

## Build the Free Single-File Executable
The default build (without `-p:Commercial=true`) produces the free edition with no activation required:

```powershell
dotnet publish src\MinuAI.Desktop\MinuAI.Desktop.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -o dist-single
```

## Multi-Account Google / Gmail Setup
No hardcoded Client ID or secret is included in this repository. To sign in online:
1. Create a **Desktop App OAuth Client ID** in Google Cloud Console.
2. Enter it under **Settings → Google accounts** (or set the `MINUAI_GOOGLE_CLIENT_ID` environment variable).
3. Local endpoints: `GET /admin/api/google/accounts`, `POST /admin/api/google/config`, `POST /admin/api/google/login`, `POST /admin/api/google/switch`, `DELETE /admin/api/google/accounts/{id}`.

## Reset Dashboard Password
The dashboard password is stored locally in `state.json` (PBKDF2, 210,000 iterations) and is shared between free and commercial builds. To reset only the password (without deleting providers, keys, or chats):

```powershell
Reset-Password.cmd
# or:
MinuAI.exe --reset-password
```

## Transparent Limitations
- Web search and image generation require the user's own API keys.
- Browser control works with Chromium-based browsers via CDP; Firefox is not supported.
- Local voice input uses Windows SAPI; Persian speech recognition requires the Windows Persian speech pack.
- No private signing keys, `.pfx` certificates, or built executables are committed to this repository.

## Security
See [`SECURITY.md`](SECURITY.md) for security practices and vulnerability reporting.

## License
Released under the [MIT License](LICENSE).
