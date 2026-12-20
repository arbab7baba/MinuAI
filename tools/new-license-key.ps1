param([string]$Root = (Split-Path $PSScriptRoot -Parent))

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Set-Location $Root

$out = Join-Path $Root 'tools\license-keys'
dotnet run --project src\MinuAI.LicenseTool -- keygen --out $out
Write-Output ''
Write-Output 'Keep tools\license-keys\private.pem secret. Copy the public key into'
Write-Output 'src\MinuAI.Core\Licensing\LicensePublicKey.cs, then rebuild.'
