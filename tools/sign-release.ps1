param(
    [string]$Pfx = (Join-Path $PSScriptRoot 'signing\MinuAI-CodeSigning.pfx'),
    [string]$Password = 'MinuAI-Sign-2026!',
    [string[]]$Paths = @()
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
if (-not (Test-Path $Pfx)) { Write-Output ('NO-PFX ' + $Pfx); exit 2 }
$cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($Pfx, $Password)
foreach ($path in $Paths) {
    if (-not (Test-Path $path)) { Write-Output ('MISSING ' + $path); continue }
    $sig = Set-AuthenticodeSignature -FilePath $path -Certificate $cert -HashAlgorithm SHA256
    Write-Output ((Split-Path $path -Leaf) + ' => ' + $sig.Status + ' ' + $sig.StatusMessage)
}
