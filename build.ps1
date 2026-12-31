# Builds helper\bin\WidgetHelper.exe (asks the devices once, then ends) and helper\bin\DesktopWidgets.exe (the background
# program for both wallpapers, stop it first if it is running) with the C# compiler that ships with Windows.
# No SDK or download needed. Run it again after changing anything in helper\src or helper\hardware.
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }
$src = Join-Path $PSScriptRoot 'src\*.cs'
$bin = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force -Path $bin | Out-Null
$out = Join-Path $bin 'WidgetHelper.exe'
& $csc /nologo /target:exe /platform:x64 /optimize+ /warn:3 "/out:$out" $src
if ($LASTEXITCODE -ne 0) { throw "build failed with exit code $LASTEXITCODE" }
Write-Host "built $out"
$out = Join-Path $bin 'DesktopWidgets.exe'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /warn:3 "/out:$out" (Join-Path $PSScriptRoot 'hardware\*.cs')
if ($LASTEXITCODE -ne 0) { throw "build failed with exit code $LASTEXITCODE" }
Write-Host "built $out"
# the installer, the one file people download: both programs and the default settings are inside of it
$setup = Join-Path $bin 'SteampunkWallpaperApp-Setup.exe'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /warn:3 "/out:$setup" "/resource:$(Join-Path $bin 'WidgetHelper.exe'),WidgetHelper.exe" "/resource:$out,DesktopWidgets.exe" "/resource:$(Join-Path $PSScriptRoot 'config\default.ini'),default.ini" (Join-Path $PSScriptRoot 'setup\*.cs')
if ($LASTEXITCODE -ne 0) { throw "build failed with exit code $LASTEXITCODE" }
Write-Host "built $setup"
