param(
    [string]$Root = (Split-Path $PSScriptRoot -Parent),
    [string]$Version = '1.0.0',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Set-Location $Root

$appDir = Join-Path $Root 'dist-commercial\app'
$outDir = Join-Path $Root 'dist-commercial'
$payload = Join-Path $Root 'src\MinuAI.Setup\Resources\payload.zip'
$setupExe = Join-Path $outDir ("MinuAI-Setup-$Version.exe")
$signPfx = if ($env:MINUAI_SIGN_PFX) { $env:MINUAI_SIGN_PFX } else { Join-Path $Root 'tools\signing\MinuAI-CodeSigning.pfx' }
$signPassword = if ($env:MINUAI_SIGN_PFX_PASSWORD) { $env:MINUAI_SIGN_PFX_PASSWORD } else { 'MinuAI-Sign-2026!' }

function Sign-Files([string[]]$paths) {
    if (-not (Test-Path $signPfx)) {
        Write-Output ('signing skipped: no certificate at ' + $signPfx)
        return
    }
    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($signPfx, $signPassword)
    foreach ($path in $paths) {
        if (-not (Test-Path $path)) { continue }
        $sig = Set-AuthenticodeSignature -FilePath $path -Certificate $cert -HashAlgorithm SHA256
        Write-Output ('signed ' + (Split-Path $path -Leaf) + ' => ' + $sig.Status)
    }
}

Write-Output '== 1/6 build =='
dotnet build MinuAI.slnx -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'build failed' }

if (-not $SkipTests) {
    Write-Output '== 2/6 tests =='
    dotnet test MinuAI.slnx -c Release --no-build --nologo | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'tests failed' }
}

Write-Output '== 3/6 publish app (commercial) =='
if (Test-Path $appDir) { Remove-Item $appDir -Recurse -Force }
dotnet publish src\MinuAI.Desktop\MinuAI.Desktop.csproj -c Release -r win-x64 `
    --self-contained true -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:IncludeAllContentForSelfExtract=true `
    -p:DebugType=none -p:EnableCompressionInSingleFile=false -p:Commercial=true `
    -p:Version=$Version -o $appDir --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
Copy-Item Reset-Password.cmd $appDir -Force
Copy-Item README-fa.txt $appDir -Force
Copy-Item EULA-fa.txt $appDir -Force

# Sign the app before it is packed, otherwise the setup ships an unsigned payload.
Sign-Files @(Get-ChildItem $appDir -Filter *.exe | ForEach-Object { $_.FullName })

Write-Output '== 4/6 pack payload + publish setup =='
Compress-Archive -Path (Join-Path $appDir '*') -DestinationPath $payload -Force

# The uninstaller is a separate, tiny executable; the setup embeds it.
$uninstallerOut = Join-Path $Root 'src\MinuAI.Setup\Resources\uninstall.exe'
dotnet publish src\MinuAI.Uninstall\MinuAI.Uninstall.csproj -c Release -r win-x64 `
    --self-contained true -p:PublishSingleFile=true -p:DebugType=none `
    -p:EnableCompressionInSingleFile=false -p:Version=$Version `
    -o (Join-Path $Root 'dist-uninstaller') --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'uninstaller publish failed' }
Sign-Files @((Join-Path $Root 'dist-uninstaller\MinuAI-Uninstall.exe'))
Copy-Item (Join-Path $Root 'dist-uninstaller\MinuAI-Uninstall.exe') $uninstallerOut -Force

dotnet publish src\MinuAI.Setup\MinuAI.Setup.csproj -c Release -r win-x64 `
    --self-contained true -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none `
    -p:EnableCompressionInSingleFile=false -p:Version=$Version `
    -o (Join-Path $outDir 'setup') --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'setup publish failed' }
Copy-Item (Join-Path $outDir 'setup\MinuAI-Setup.exe') $setupExe -Force
Sign-Files @($setupExe)

Write-Output '== 5/6 seller tools (activator + license server) =='
# These are seller-side binaries. They are published next to the setup, never
# into the app payload, so end users never receive the signing key or the server.
$activatorDir = Join-Path $outDir 'activator'
$licenseServerDir = Join-Path $outDir 'license-server'

if (Test-Path $activatorDir) { Remove-Item $activatorDir -Recurse -Force }
dotnet publish src\MinuAI.LicenseTool\MinuAI.LicenseTool.csproj -c Release -r win-x64 `
    --self-contained true -p:PublishSingleFile=true -p:DebugType=none `
    -p:EnableCompressionInSingleFile=false -p:Version=$Version `
    -o $activatorDir --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'activator publish failed' }
Copy-Item (Join-Path $Root 'tools\license-keys\private.pem') (Join-Path $activatorDir 'private.pem') -Force
Copy-Item (Join-Path $Root 'tools\license-keys\public.txt') (Join-Path $activatorDir 'public.txt') -Force
Copy-Item (Join-Path $Root 'tools\activator-README-fa.txt') (Join-Path $activatorDir 'README-fa.txt') -Force

if (Test-Path $licenseServerDir) { Remove-Item $licenseServerDir -Recurse -Force }
dotnet publish src\MinuAI.LicenseServer\MinuAI.LicenseServer.csproj -c Release -r win-x64 `
    --self-contained true -p:PublishSingleFile=true -p:DebugType=none `
    -p:EnableCompressionInSingleFile=false -p:Version=$Version `
    -o $licenseServerDir --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'license server publish failed' }
Copy-Item (Join-Path $Root 'tools\license-keys\private.pem') (Join-Path $licenseServerDir 'private.pem') -Force
Sign-Files @((Join-Path $licenseServerDir 'MinuAI.LicenseServer.exe'),
             (Join-Path $activatorDir 'MinuAI.LicenseTool.exe'))

Write-Output '== 6/6 sign (optional) =='
if ($env:MINUAI_SIGN_CERT) {
    $signtool = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if (-not $signtool) { throw 'MINUAI_SIGN_CERT is set but signtool.exe is not on PATH' }
    & $signtool.Source sign /fd SHA256 /f $env:MINUAI_SIGN_CERT `
        /p $env:MINUAI_SIGN_PASSWORD $setupExe
    if ($LASTEXITCODE -ne 0) { throw 'signing failed' }
    Write-Output 'signed'
} else {
    Write-Output 'skipped: set MINUAI_SIGN_CERT (and MINUAI_SIGN_PASSWORD) to sign'
}

$size = [math]::Round((Get-Item $setupExe).Length / 1MB, 1)
Write-Output ''
Write-Output ("SETUP=" + $setupExe)
Write-Output ("SIZE-MB=" + $size)
Write-Output ("SHA256=" + (Get-FileHash $setupExe -Algorithm SHA256).Hash)
