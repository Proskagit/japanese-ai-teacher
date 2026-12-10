# Собирает установщик dist\JapaneseAITeacher-Setup-win-x64.exe. Запускать на Windows из корня проекта: scripts\windows-app.ps1 0.1.4
# Нужен Inno Setup 6: winget install JRSoftware.InnoSetup
param([string]$Version = '0.1.4')
$ErrorActionPreference = 'Stop'
if (Test-Path dist) { Remove-Item -Recurse -Force dist }
dotnet publish src/JapaneseCompanion.Desktop -c Release -r win-x64 --self-contained -p:DebugType=none -p:Version=$Version -o dist/app
if ($LASTEXITCODE -ne 0) { throw 'Сборка не удалась' }
# Версии пакетов NDLOCR-Lite: по ним программа ставит чтение учебника.
Copy-Item scripts/ndlocr-requirements.txt dist/app/
$iscc = @($env:ISCC, "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw 'Нет Inno Setup 6: winget install JRSoftware.InnoSetup' }
& $iscc /Q "/DAppVersion=$Version" scripts/windows-setup.iss
if ($LASTEXITCODE -ne 0) { throw 'Установщик не собрался' }
Get-Item dist/JapaneseAITeacher-Setup-win-x64.exe | Select-Object Name, @{ n = 'MB'; e = { [int]($_.Length / 1MB) } }
