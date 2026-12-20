<p align="center">
  <img src="MinuAI-Logo/MinuAI-social-preview.png" alt="MinuAI Banner" width="640">
</p>

<h1 align="center">MinuAI</h1>

<p align="center">
  <strong>Native 64-bit Windows desktop AI assistant (<code>.NET 10</code> + <code>WebView2</code> + local <code>Kestrel</code> on <code>127.0.0.1</code>)</strong><br>
  Fully bilingual (<code>English LTR</code> / <code>Persian RTL</code>) with multi-account Google/Gmail OAuth 2.0 sign-in — <strong>Free Edition, no activation required.</strong>
</p>

<p align="center">
  <a href="https://github.com/arbab7baba/MinuAI/releases/tag/v1.0.0-free"><strong>Download Free Edition (<code>v1.0.0-free</code>)</strong></a>
  &nbsp;·&nbsp;
  <a href="README-fa.txt">راهنمای فارسی (<code>README-fa.txt</code>)</a>
  &nbsp;·&nbsp;
  <a href="SECURITY.md">Security Policy</a>
  &nbsp;·&nbsp;
  <a href="LICENSE">MIT License</a>
</p>

This repository ships the **Free (Community) Edition** — **no license key or activation is required**.

- **Platform:** Windows 10/11 (x64)
- **Runtime:** `.NET 10` + `WebView2` + local `Kestrel` (`127.0.0.1`)
- **Tests:** **136 / 136 passing** (`MinuAI.Tests`)
- **License:** [MIT](LICENSE)

## Screenshots

<p align="center">
  <img src="docs/screenshots/login-en.png" alt="MinuAI Sign In (English)" width="49%">
  <img src="docs/screenshots/login-fa.png" alt="MinuAI Sign In (Persian RTL)" width="49%">
</p>
<p align="center">
  <img src="docs/screenshots/chat-en.png" alt="MinuAI Chat (English)" width="49%">
  <img src="docs/screenshots/chat-fa.png" alt="MinuAI Chat (Persian RTL)" width="49%">
</p>
<p align="center">
  <img src="docs/screenshots/google-accounts.png" alt="Multi-Account Google OAuth Settings" width="49%">
  <img src="docs/screenshots/cowork.png" alt="Cowork Workspace" width="49%">
</p>
<p align="center">
  <img src="docs/screenshots/computer-use.png" alt="Computer Use" width="49%">
  <img src="docs/screenshots/tools.png" alt="Built-in Tools" width="49%">
</p>

## Highlights
- **Multi-Account Google / Gmail Sign-In**: Real `OAuth 2.0 (Authorization Code + PKCE S256)` with `prompt=select_account`, supporting multiple connected accounts, instant switching, and account removal. Tokens and optional client secrets are encrypted locally on disk with **Windows DPAPI** (`google-accounts.json`).
- **Native Performance (No Electron)**: Built with `.NET 10`, `WebView2`, and a local `Kestrel` server bound to `127.0.0.1`.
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
