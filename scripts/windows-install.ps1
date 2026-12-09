# Установка Japanese AI Teacher на Windows 10 и 11 (64 бит). Повторный запуск обновляет программу и докачивает недостающее.
# Без прав администратора. Программа: %LOCALAPPDATA%\Programs\JapaneseAITeacher. Движки: %LOCALAPPDATA%\JapaneseAITeacher\engines.
# Удаление: «Параметры → Приложения» или uninstall.ps1 в папке программы.

function Install-JapaneseAITeacher {
    $ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
    $model = if ($env:JC_MODEL) { $env:JC_MODEL } else { 'gemma4:12b' }
    $tag = if ($env:JC_TAG) { $env:JC_TAG } else { 'win-v0.1.2' }
    $repo = 'https://github.com/Proskagit/japanese-ai-teacher'
    $data = Join-Path $env:LOCALAPPDATA 'JapaneseAITeacher'
    $engines = Join-Path $data 'engines'
    $app = Join-Path $env:LOCALAPPDATA 'Programs\JapaneseAITeacher'
    $tmp = Join-Path $engines 'tmp'
    $tar = Join-Path $env:SystemRoot 'System32\tar.exe'

    if (-not [Environment]::Is64BitOperatingSystem -or [Environment]::OSVersion.Version.Build -lt 17763) { throw 'Нужна 64-битная Windows 10 (версия 1809 и новее) или Windows 11.' }
    if ($model -eq 'gemma4:12b') {
        if ((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory -lt 15GB) { throw 'Для Gemma 12B нужно от 16 ГБ памяти.' }
        $free = (Get-PSDrive -Name $env:LOCALAPPDATA.Substring(0, 1)).Free
        if ($free -lt 25GB -and -not (Test-Path (Join-Path $engines 'ready'))) { throw 'Нужно около 25 ГБ свободного места на диске ' + $env:LOCALAPPDATA.Substring(0, 2) }
    }
    if (Get-Process JapaneseAITeacher -ErrorAction SilentlyContinue) { throw 'Закройте Japanese AI Teacher и запустите установку ещё раз.' }

    foreach ($d in 'models\asr\reazon', 'models\asr\ru', 'models\asr\lang', 'models\ollama') { New-Item -ItemType Directory -Force (Join-Path $engines $d) | Out-Null }
    if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
    New-Item -ItemType Directory -Force $tmp | Out-Null

    # адрес, файл, SHA-256
    function Get-Checked($url, $file, $sha) {
        if ((Test-Path $file) -and (Get-FileHash $file -Algorithm SHA256).Hash -eq $sha) { return }
        & curl.exe -fL --retry 3 --progress-bar -o "$file.part" $url
        if ($LASTEXITCODE -ne 0) { throw "Не удалось скачать $url" }
        if ((Get-FileHash "$file.part" -Algorithm SHA256).Hash -ne $sha) { Remove-Item -Force "$file.part"; throw "Файл скачался с ошибкой: $url" }
        Move-Item -Force "$file.part" $file
    }
    function Expand-Zip($zip, $dir) {
        New-Item -ItemType Directory -Force $dir | Out-Null
        & $tar -xf $zip -C $dir
        if ($LASTEXITCODE -ne 0) { throw "Не удалось распаковать $zip" }
        Remove-Item -Force $zip
    }

    try {
        Write-Host '1/5 Программа'
        $zip = Join-Path $tmp 'app.zip'
        if ($env:JC_ZIP) { Copy-Item $env:JC_ZIP $zip } else {
            & curl.exe -fL --retry 3 --progress-bar -o $zip "$repo/releases/download/$tag/JapaneseAITeacher-win-x64.zip"
            if ($LASTEXITCODE -ne 0) { throw 'Не удалось скачать программу.' }
        }
        Expand-Zip $zip (Join-Path $tmp 'app')
        if (Test-Path $app) { Remove-Item -Recurse -Force $app }
        New-Item -ItemType Directory -Force (Split-Path $app) | Out-Null
        Move-Item (Join-Path $tmp 'app') $app

        Write-Host '2/5 Распознавание речи, 360 МБ'
        $hf = 'https://huggingface.co/reazon-research/reazonspeech-k2-v2/resolve/main'; $asr = Join-Path $engines 'models\asr'
        Get-Checked "$hf/encoder-epoch-99-avg-1.int8.onnx" "$asr\reazon\encoder-epoch-99-avg-1.int8.onnx" 2C7BD08A8A99F9DDD0D9E458456577B1F6279214E51426F114F9ECED44C54E1D
        Get-Checked "$hf/decoder-epoch-99-avg-1.onnx" "$asr\reazon\decoder-epoch-99-avg-1.onnx" 58B18211AE06265466BFA17172DAB574DF94F76C8BCB61A3640C28BA860E4124
        Get-Checked "$hf/joiner-epoch-99-avg-1.int8.onnx" "$asr\reazon\joiner-epoch-99-avg-1.int8.onnx" 49CC7EA1D3D35A40A27442DB5E89996DA64BF0E683A903DCE76E99E57A12E4DE
        Get-Checked "$hf/tokens.txt" "$asr\reazon\tokens.txt" 2C3AC659818A48A0C04010E0593BBC4D7C8A24A054340B01131499C05FD52DEF
        # Русские слова внутри японской фразы: Vosk small ru (Apache-2.0) и определитель языка Whisper base (MIT).
        $ru = 'https://huggingface.co/alphacep/vosk-model-small-ru/resolve/main'; $wh = 'https://huggingface.co/csukuangfj/sherpa-onnx-whisper-base/resolve/main'
        Get-Checked "$ru/am/encoder.int8.onnx" "$asr\ru\encoder.int8.onnx" 75653125BF3621D86A2B140FFD84A1C3B7610FC8CD49F2B6D70CF5786BE0D085
        Get-Checked "$ru/am/decoder.int8.onnx" "$asr\ru\decoder.int8.onnx" 435752764FB93C3E3E8D2537B9D008700114C7E126461E7808DE30EF4AED4696
        Get-Checked "$ru/am/joiner.int8.onnx" "$asr\ru\joiner.int8.onnx" A93E0AFC2C82E94D366157B4A8B5F4CBA6973DDEA8F36AC94010B430BE7823F1
        Get-Checked "$ru/lang/tokens.txt" "$asr\ru\tokens.txt" 93BBBC0BAE6B78C0BBB743D4AA9FDED3BB5FF3AAC5F0200E3A769A5A05E0FDF6
        Get-Checked "$wh/base-encoder.int8.onnx" "$asr\lang\base-encoder.int8.onnx" 0B8FB1304B6109976038EFFF5ACE81720E00386F3FF6B54EE8C75291CA0A1E11
        Get-Checked "$wh/base-decoder.int8.onnx" "$asr\lang\base-decoder.int8.onnx" 9759D217388A01B3A4C7C15533201067B48AE819C4DAAFC8624E64B9409DC02D

        Write-Host '3/5 Озвучка VOICEVOX, 2 ГБ. Условия: https://voicevox.hiroshiba.jp/term/'
        if (-not (Test-Path (Join-Path $engines 'voicevox\run.exe'))) {
            # Файл .vvpp — обычный zip с движком.
            Get-Checked 'https://github.com/VOICEVOX/voicevox_engine/releases/download/0.26.2/voicevox_engine-windows-cpu-0.26.2.vvpp' "$tmp\voicevox.zip" 82B65585A733AFC8BC8FE48AF998F0145AF88936835FF6CE73DC7254CA74A5D2
            Expand-Zip "$tmp\voicevox.zip" "$tmp\voicevox"
            $run = Get-ChildItem "$tmp\voicevox" -Recurse -Filter run.exe | Select-Object -First 1
            if (-not $run) { throw 'В архиве VOICEVOX нет движка.' }
            if (Test-Path "$engines\voicevox") { Remove-Item -Recurse -Force "$engines\voicevox" }
            Move-Item $run.DirectoryName "$engines\voicevox"
        }

        Write-Host "4/5 Преподаватель: Ollama (1.7 ГБ) и модель $model, около 8 ГБ"
        $ollama = Join-Path $engines 'ollama\ollama.exe'
        if (-not (Test-Path $ollama)) {
            Get-Checked 'https://github.com/ollama/ollama/releases/download/v0.40.21/ollama-windows-amd64.zip' "$tmp\ollama.zip" FA72024C5EFEA1161A595D09838E045F2A100FEB8AB0C01F4D5B3C9D92C64130
            Expand-Zip "$tmp\ollama.zip" "$tmp\ollama"
            if (Test-Path "$engines\ollama") { Remove-Item -Recurse -Force "$engines\ollama" }
            Move-Item "$tmp\ollama" "$engines\ollama"
        }
        # Свой порт: уже установленной Ollama не мешаем.
        $env:OLLAMA_HOST = '127.0.0.1:11501'; $env:OLLAMA_MODELS = Join-Path $engines 'models\ollama'
        $serve = Start-Process $ollama 'serve' -WindowStyle Hidden -PassThru -RedirectStandardError (Join-Path $engines 'ollama-install.log') -RedirectStandardOutput (Join-Path $engines 'ollama-install.out')
        try {
            for ($i = 0; $i -lt 60; $i++) { try { Invoke-RestMethod "http://$($env:OLLAMA_HOST)/api/version" | Out-Null; break } catch { Start-Sleep 1 } }
            & $ollama pull $model
            if ($LASTEXITCODE -ne 0) { throw "Не удалось скачать модель $model" }
        }
        finally { Stop-Process -Id $serve.Id -Force -ErrorAction SilentlyContinue; Get-Process | Where-Object { $_.Path -like "$engines\ollama\*" } | Stop-Process -Force -ErrorAction SilentlyContinue }

        Write-Host '5/5 Чтение страниц учебника: NDLOCR-Lite и Python, около 500 МБ'
        $ocr = Join-Path $engines 'ndlocr'; $python = Join-Path $ocr 'Scripts\python.exe'; $req = Join-Path $app 'ndlocr-requirements.txt'
        $stamp = Join-Path $ocr 'installed.txt'
        if (-not (Test-Path $stamp) -or (Get-Content -Raw $stamp) -ne (Get-Content -Raw $req)) {
            Get-Checked 'https://github.com/astral-sh/uv/releases/download/0.13.13/uv-x86_64-pc-windows-msvc.zip' "$tmp\uv.zip" B656D0FEE47BFAC6D2656743C74131B248AAADCFA7359FA0B0C05B07D8ED576A
            Expand-Zip "$tmp\uv.zip" "$tmp\uv"
            $uv = (Get-ChildItem "$tmp\uv" -Recurse -Filter uv.exe | Select-Object -First 1).FullName
            # Python тоже кладём к движкам: при удалении он уйдёт вместе с ними.
            $env:UV_PYTHON_INSTALL_DIR = Join-Path $engines 'python'; $env:UV_CACHE_DIR = Join-Path $tmp 'uv-cache'; $env:UV_NO_CONFIG = '1'
            if (Test-Path $ocr) { Remove-Item -Recurse -Force $ocr }
            & $uv venv --quiet --python 3.12 $ocr
            if ($LASTEXITCODE -ne 0) { throw 'Не удалось поставить Python.' }
            & $uv pip install --quiet --python $python -r $req
            if ($LASTEXITCODE -ne 0) { throw 'Не удалось поставить NDLOCR-Lite.' }
            Copy-Item $req $stamp
        }

        $exe = Join-Path $app 'JapaneseAITeacher.exe'
        $shell = New-Object -ComObject WScript.Shell
        foreach ($folder in [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop')) {
            $link = $shell.CreateShortcut((Join-Path $folder 'Japanese AI Teacher.lnk')); $link.TargetPath = $exe; $link.WorkingDirectory = $app; $link.Description = 'Японский для поездки: разговор голосом'; $link.Save()
        }
        # Строка в «Параметры → Приложения».
        $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\JapaneseAITeacher'
        New-Item -Force $key | Out-Null
        $size = [int](((Get-ChildItem $app, $engines -Recurse -File | Measure-Object Length -Sum).Sum) / 1KB)
        $values = @{ DisplayName = 'Japanese AI Teacher'; DisplayVersion = $tag -replace '^win-v', ''; Publisher = 'Japanese AI Teacher'; DisplayIcon = $exe; InstallLocation = $app
            UninstallString = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$app\uninstall.ps1`""; URLInfoAbout = $repo }
        foreach ($v in $values.GetEnumerator()) { Set-ItemProperty $key $v.Key $v.Value }
        foreach ($v in 'NoModify', 'NoRepair') { Set-ItemProperty $key $v 1 -Type DWord }
        Set-ItemProperty $key EstimatedSize $size -Type DWord
        New-Item -ItemType File -Force (Join-Path $engines 'ready') | Out-Null
    }
    finally { if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue } }

    Write-Host "Готово: $app. Ярлык «Japanese AI Teacher» — в меню «Пуск» и на рабочем столе."
    if (-not $env:JC_NO_OPEN) { Start-Process (Join-Path $app 'JapaneseAITeacher.exe') }
}

# Вся работа в функции: оборванная загрузка самого сценария ничего не выполнит.
Install-JapaneseAITeacher
