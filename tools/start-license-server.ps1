param(
    [string]$Root = (Split-Path $PSScriptRoot -Parent),
    [int]$Port = 20280,
    [string]$HostAddress = '0.0.0.0',
    [string]$DataDir = '',
    [string]$TlsPfx = '',
    [string]$TlsPfxPassword = '',
    [string]$TlsCert = '',
    [string]$TlsKey = ''
)

$ErrorActionPreference = 'Stop'

if (-not $DataDir) {
    $DataDir = Join-Path $env:LOCALAPPDATA 'MinuAI-LicenseServer'
}
New-Item -ItemType Directory -Force -Path $DataDir | Out-Null

$env:MINUAI_LICENSE_PORT = "$Port"
$env:MINUAI_LICENSE_HOST = $HostAddress
$env:MINUAI_LICENSE_DATA = $DataDir
$env:MINUAI_LICENSE_SIGNING_KEY = Join-Path $Root 'tools\license-keys\private.pem'

# HTTPS is optional: pass a PFX (with its password) or a PEM cert + key.
if ($TlsPfx) {
    $env:MINUAI_LICENSE_TLS_PFX = $TlsPfx
    $env:MINUAI_LICENSE_TLS_PASSWORD = $TlsPfxPassword
}
elseif ($TlsCert -and $TlsKey) {
    $env:MINUAI_LICENSE_TLS_CERT = $TlsCert
    $env:MINUAI_LICENSE_TLS_KEY = $TlsKey
}

$exe = Join-Path $Root 'dist-license-server\MinuAI.LicenseServer.exe'
if (-not (Test-Path $exe)) {
    throw "license server exe not found: $exe (publish dist-license-server first)"
}

$listening = Get-NetTCPConnection -LocalPort $Port -ErrorAction SilentlyContinue |
    Where-Object { $_.State -eq 'Listen' }
if ($listening) { exit 0 }

$log = Join-Path $DataDir 'server.log'
Start-Process -FilePath $exe -WindowStyle Hidden -WorkingDirectory $DataDir `
    -RedirectStandardOutput $log -RedirectStandardError ($log + '.err')
