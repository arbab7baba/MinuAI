param(
    [string]$Exe = (Join-Path (Split-Path $PSScriptRoot -Parent) 'dist-single\MinuAI.exe'),
    [string]$Name = 'MinuAI'
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $Exe)) { throw "Executable not found: $Exe" }

$exePath = (Resolve-Path -LiteralPath $Exe).Path
$workDir = Split-Path -Parent $exePath
$shell = New-Object -ComObject WScript.Shell

$targets = @(
    (Join-Path ([Environment]::GetFolderPath('Desktop')) "$Name.lnk"),
    (Join-Path ([Environment]::GetFolderPath('Programs')) "$Name.lnk")
)

foreach ($lnkPath in $targets) {
    $lnk = $shell.CreateShortcut($lnkPath)
    $lnk.TargetPath = $exePath
    $lnk.WorkingDirectory = $workDir
    $lnk.IconLocation = "$exePath,0"
    $lnk.Description = 'MinuAI â€” one app for every model, tool and task'
    $lnk.WindowStyle = 1
    $lnk.Save()
    Write-Output ("SHORTCUT " + $lnkPath)
}

Write-Output ("ICON " + $exePath + ",0")
