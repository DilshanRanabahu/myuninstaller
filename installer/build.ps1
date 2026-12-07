# Builds the install wizard: dist\MyUninstaller-Setup-<version>.exe
# Usage (from the repo root):  powershell -ExecutionPolicy Bypass -File installer\build.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup' }

Write-Host 'Publishing the app (Release, single file)...'
dotnet publish "$root\src\MyUninstaller" -c Release -o "$root\dist\publish" -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

Write-Host 'Building the install wizard...'
& $iscc /Q "$PSScriptRoot\MyUninstaller.iss"
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed' }

Get-ChildItem "$root\dist\*.exe" | Sort-Object LastWriteTime | Select-Object -Last 1 |
    ForEach-Object { Write-Host ("Done: {0} ({1:N1} MB)" -f $_.FullName, ($_.Length / 1MB)) }
