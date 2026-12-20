param(
    [string]$Root = (Split-Path $PSScriptRoot -Parent),
    [int]$Port = 20280,
    [string]$HostAddress = '0.0.0.0',
    [string]$DataDir = '',
    [switch]$Foreground
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$keyPath = Join-Path $Root 'tools\license-keys\private.pem'
if (-not (Test-Path $keyPath)) {
    throw "signing key not found: $keyPath (run tools\new-license-key.ps1 first)"
}
if (-not $DataDir) {
    $DataDir = Join-Path $env:LOCALAPPDATA 'MinuAI-LicenseServer'
}
New-Item -ItemType Directory -Force -Path $DataDir | Out-Null

$env:MINUAI_LICENSE_PORT = "$Port"
$env:MINUAI_LICENSE_HOST = $HostAddress
$env:MINUAI_LICENSE_DATA = $DataDir
$env:MINUAI_LICENSE_SIGNING_KEY = $keyPath

$project = Join-Path $Root 'src\MinuAI.LicenseServer'

if ($Foreground) {
    dotnet run --project $project -c Release
    exit $LASTEXITCODE
}

$existing = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
if ($existing) {
    Write-Output "already-listening port=$Port pid=$($existing[0].OwningProcess)"
    exit 0
}

$log = Join-Path $DataDir 'server.log'
$proc = Start-Process -FilePath 'dotnet' `
    -ArgumentList @('run', '--project', $project, '-c', 'Release', '--no-launch-profile') `
    -PassThru -WindowStyle Hidden `
    -RedirectStandardOutput $log -RedirectStandardError ($log + '.err')

$ready = $false
for ($i = 0; $i -lt 60; $i++) {
    Start-Sleep -Milliseconds 500
    try {
        $health = Invoke-RestMethod "http://127.0.0.1:$Port/health" -TimeoutSec 2
        if ($health.ok) { $ready = $true; break }
    } catch { }
}
if (-not $ready) {
    Write-Output 'server-failed'
    Get-Content $log -ErrorAction SilentlyContinue | Select-Object -Last 20
    Get-Content ($log + '.err') -ErrorAction SilentlyContinue | Select-Object -Last 20
    exit 1
}

$tokenPath = Join-Path $DataDir 'admin-token.txt'
$adminToken = if (Test-Path $tokenPath) { (Get-Content $tokenPath -Raw).Trim() } else { '(see console log)' }

Write-Output "server-ok pid=$($proc.Id) port=$Port"
Write-Output "panel=http://127.0.0.1:$Port/admin"
Write-Output "lan=http://$([System.Net.Dns]::GetHostAddresses([System.Net.Dns]::GetHostName()) | Where-Object { $_.AddressFamily -eq 'InterNetwork' } | Select-Object -First 1):$Port"
Write-Output "data=$DataDir"
Write-Output "admin-token=$adminToken"
Write-Output "stop=Stop-Process -Id $($proc.Id) -Force"
