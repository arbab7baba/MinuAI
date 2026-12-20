param(
    [string]$OutDir = (Join-Path $PSScriptRoot 'signing'),
    [string]$Password = 'MinuAI-Sign-2026!',
    [string]$Subject = 'CN=MinuAI, O=MinuAI, C=IR'
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
New-Item -ItemType Directory -Force $OutDir | Out-Null
$pfx = Join-Path $OutDir 'MinuAI-CodeSigning.pfx'
$cer = Join-Path $OutDir 'MinuAI-CodeSigning.cer'
$cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $Subject -KeyUsage DigitalSignature -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(5) -CertStoreLocation 'Cert:\CurrentUser\My'
$secure = ConvertTo-SecureString -String $Password -Force -AsPlainText
Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $secure | Out-Null
Export-Certificate -Cert $cert -FilePath $cer | Out-Null
Write-Output ('PFX=' + $pfx)
Write-Output ('CER=' + $cer)
Write-Output ('THUMBPRINT=' + $cert.Thumbprint)
Write-Output ('SUBJECT=' + $cert.Subject)
