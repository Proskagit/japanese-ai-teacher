# Собирает dist\JapaneseAITeacher-win-x64.zip. Запускать на Windows из корня проекта: scripts\windows-app.ps1 0.1.1
param([string]$Version = '0.1.1')
$ErrorActionPreference = 'Stop'
if (Test-Path dist) { Remove-Item -Recurse -Force dist }
dotnet publish src/JapaneseCompanion.Desktop -c Release -r win-x64 --self-contained -p:DebugType=none -p:Version=$Version -o dist/app
if ($LASTEXITCODE -ne 0) { throw 'Сборка не удалась' }
Copy-Item scripts/windows-uninstall.ps1 dist/app/uninstall.ps1
Copy-Item scripts/ndlocr-requirements.txt dist/app/
Compress-Archive -Path dist/app/* -DestinationPath dist/JapaneseAITeacher-win-x64.zip
Get-Item dist/JapaneseAITeacher-win-x64.zip | Select-Object Name, @{ n = 'MB'; e = { [int]($_.Length / 1MB) } }
