# Удаление Japanese AI Teacher с Windows. Лежит в папке программы как uninstall.ps1, его запускает «Параметры → Приложения».
# -All: удалить и прогресс ученика. -KeepData: оставить прогресс, не спрашивая. -Quiet: не ждать Enter в конце.
param([switch]$All, [switch]$KeepData, [switch]$Quiet)
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
Set-Location $env:TEMP

$data = Join-Path $env:LOCALAPPDATA 'JapaneseAITeacher'
$engines = Join-Path $data 'engines'
$app = Join-Path $env:LOCALAPPDATA 'Programs\JapaneseAITeacher'

Write-Host 'Удаление Japanese AI Teacher'
$removeData = $All
if (-not $All -and -not $KeepData -and (Test-Path $data)) {
    Write-Host "Ваш прогресс хранится в $data`: занятия, слова, настройки, вход в ChatGPT и Яндекс."
    $answer = Read-Host 'Удалить и его? Введите «да», чтобы удалить; Enter — оставить'
    $removeData = $answer.Trim().ToLower() -in 'да', 'д', 'yes', 'y'
}

# Программа и её движки должны быть закрыты, иначе файлы заняты.
Get-Process JapaneseAITeacher -ErrorAction SilentlyContinue | Stop-Process -Force
Get-Process | Where-Object { $_.Path -and $_.Path.StartsWith($engines, [StringComparison]::OrdinalIgnoreCase) } | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep 2

foreach ($folder in [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop')) { Remove-Item -Force (Join-Path $folder 'Japanese AI Teacher.lnk') -ErrorAction SilentlyContinue }
Remove-Item -Recurse -Force 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\JapaneseAITeacher' -ErrorAction SilentlyContinue
# Модели распознавания страниц, которые NDLOCR-Lite скачивает при первом импорте.
foreach ($path in $app, $engines, (Join-Path $env:LOCALAPPDATA 'ndlocr-lite')) { if (Test-Path $path) { Remove-Item -Recurse -Force $path } }
if ($removeData -and (Test-Path $data)) { Remove-Item -Recurse -Force $data }

if ($removeData) { Write-Host 'Программа и все данные удалены. Резервные копии, которые вы сохраняли сами, и копия на Яндекс Диске остались.' }
elseif (Test-Path $data) { Write-Host "Программа удалена. Прогресс остался в $data`: при новой установке он подхватится." }
else { Write-Host 'Программа удалена.' }
if (-not $Quiet) { Read-Host 'Нажмите Enter, чтобы закрыть окно' | Out-Null }
