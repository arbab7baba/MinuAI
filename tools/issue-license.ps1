param(
    [Parameter(Mandatory = $true)][string]$Customer,
    [string]$Email = '',
    [string]$Machine = '',
    [string]$Expires = '',
    [string]$Features = '',
    [int]$Seats = 1,
    [string]$Out = 'license.key',
    [string]$Root = (Split-Path $PSScriptRoot -Parent)
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Set-Location $Root

$key = Join-Path $Root 'tools\license-keys\private.pem'
if (-not (Test-Path $key)) { throw "Signing key not found: $key (run tools\new-license-key.ps1)" }

$args = @('run', '--project', 'src\MinuAI.LicenseTool', '--', 'issue',
    '--key', $key, '--customer', $Customer, '--out', $Out, '--seats', $Seats)
if ($Email) { $args += @('--email', $Email) }
if ($Machine) { $args += @('--machine', $Machine) }
if ($Expires) { $args += @('--expires', $Expires) }
if ($Features) { $args += @('--features', $Features) }

dotnet @args
