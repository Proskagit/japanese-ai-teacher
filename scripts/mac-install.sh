#!/bin/bash
# Установка Japanese AI Teacher на Mac с Apple Silicon. Повторный запуск обновляет программу и докачивает недостающее.
# Без sudo. Программа: ~/Applications. Движки: ~/Library/Application Support/JapaneseAITeacher/engines.
set -euo pipefail

main() {
  local model="${JC_MODEL:-gemma4:12b}" tag="${JC_TAG:-mac-v0.1.3}"
  local repo="https://github.com/Proskagit/japanese-ai-teacher"
  local engines="$HOME/Library/Application Support/JapaneseAITeacher/engines"
  local app="$HOME/Applications/Japanese AI Teacher.app"
  tmp="$engines/tmp"

  [ "$(uname -s)" = Darwin ] && [ "$(uname -m)" = arm64 ] || { echo "Нужен Mac с процессором Apple (M1 и новее)."; exit 1; }
  if [ "$model" = gemma4:12b ]; then
    [ "$(sysctl -n hw.memsize)" -ge 16000000000 ] || { echo "Для Gemma 12B нужно от 16 ГБ памяти."; exit 1; }
    [ "$(df -k "$HOME" | awk 'NR==2 {print $4}')" -ge 20000000 ] || [ -e "$engines/ready" ] || { echo "Нужно около 20 ГБ свободного места."; exit 1; }
  fi
  mkdir -p "$engines/models/asr/reazon" "$engines/models/asr/ru" "$engines/models/asr/lang" "$engines/models/ollama" "$HOME/Applications"
  rm -rf "$tmp"; mkdir -p "$tmp"; trap 'rm -rf "$tmp"; [ -z "${ollama_pid:-}" ] || kill "$ollama_pid" 2>/dev/null || true' EXIT

  # адрес, файл, SHA-256
  get() {
    if [ -f "$2" ] && echo "$3  $2" | shasum -a 256 -c - >/dev/null 2>&1; then return; fi
    curl -fL --retry 3 --progress-bar -o "$2.part" "$1"
    echo "$3  $2.part" | shasum -a 256 -c - >/dev/null || { rm -f "$2.part"; echo "Файл скачался с ошибкой: $1"; exit 1; }
    mv "$2.part" "$2"
  }

  echo "1/5 Распознавание речи, 360 МБ"
  local hf="https://huggingface.co/reazon-research/reazonspeech-k2-v2/resolve/main" asr="$engines/models/asr/reazon"
  get "$hf/encoder-epoch-99-avg-1.int8.onnx" "$asr/encoder-epoch-99-avg-1.int8.onnx" 2c7bd08a8a99f9ddd0d9e458456577b1f6279214e51426f114f9eced44c54e1d
  get "$hf/decoder-epoch-99-avg-1.onnx" "$asr/decoder-epoch-99-avg-1.onnx" 58b18211ae06265466bfa17172dab574df94f76c8bcb61a3640c28ba860e4124
  get "$hf/joiner-epoch-99-avg-1.int8.onnx" "$asr/joiner-epoch-99-avg-1.int8.onnx" 49cc7ea1d3d35a40a27442db5e89996da64bf0e683a903dce76e99e57a12e4de
  get "$hf/tokens.txt" "$asr/tokens.txt" 2c3ac659818a48a0c04010e0593bbc4d7c8a24a054340b01131499c05fd52def
  # Русские слова внутри японской фразы: Vosk small ru (Apache-2.0) и определитель языка Whisper base (MIT).
  local ru="https://huggingface.co/alphacep/vosk-model-small-ru/resolve/main" wh="https://huggingface.co/csukuangfj/sherpa-onnx-whisper-base/resolve/main"
  get "$ru/am/encoder.int8.onnx" "$engines/models/asr/ru/encoder.int8.onnx" 75653125bf3621d86a2b140ffd84a1c3b7610fc8cd49f2b6d70cf5786be0d085
  get "$ru/am/decoder.int8.onnx" "$engines/models/asr/ru/decoder.int8.onnx" 435752764fb93c3e3e8d2537b9d008700114c7e126461e7808de30ef4aed4696
  get "$ru/am/joiner.int8.onnx" "$engines/models/asr/ru/joiner.int8.onnx" a93e0afc2c82e94d366157b4a8b5f4cba6973ddea8f36ac94010b430be7823f1
  get "$ru/lang/tokens.txt" "$engines/models/asr/ru/tokens.txt" 93bbbc0bae6b78c0bbb743d4aa9fded3bb5ff3aac5f0200e3a769a5a05e0fdf6
  get "$wh/base-encoder.int8.onnx" "$engines/models/asr/lang/base-encoder.int8.onnx" 0b8fb1304b6109976038efff5ace81720e00386f3ff6b54ee8c75291ca0a1e11
  get "$wh/base-decoder.int8.onnx" "$engines/models/asr/lang/base-decoder.int8.onnx" 9759d217388a01b3a4c7c15533201067b48ae819c4daafc8624e64b9409dc02d

  echo "2/5 Озвучка VOICEVOX, 1.9 ГБ. Условия: https://voicevox.hiroshiba.jp/term/"
  if [ ! -x "$engines/voicevox/run" ]; then
    get https://github.com/VOICEVOX/voicevox_engine/releases/download/0.26.2/voicevox_engine-macos-arm64-0.26.2.7z.001 "$tmp/voicevox.7z" 60aa5610682960aa74e4f1abc17a1d014c67cd569f116a37e65e6ed0bf6eb1fd
    mkdir "$tmp/voicevox"; tar -xf "$tmp/voicevox.7z" -C "$tmp/voicevox"; rm "$tmp/voicevox.7z"
    local run; run="$(find "$tmp/voicevox" -maxdepth 3 -type f -name run | head -1)"; [ -n "$run" ] || { echo "В архиве VOICEVOX нет движка."; exit 1; }
    chmod +x "$run"; rm -rf "$engines/voicevox"; mv "$(dirname "$run")" "$engines/voicevox"
  fi

  echo "3/5 Преподаватель: Ollama и модель $model, около 8 ГБ"
  if [ ! -x "$engines/ollama/ollama" ]; then
    get https://github.com/ollama/ollama/releases/download/v0.40.21/ollama-darwin.tgz "$tmp/ollama.tgz" f6eb3742fafa6ed9bfe337ddcb8047a4fc369bb75f4eb4097761624e19c012ac
    mkdir "$tmp/ollama"; tar -xzf "$tmp/ollama.tgz" -C "$tmp/ollama"; rm -rf "$engines/ollama"; mv "$tmp/ollama" "$engines/ollama"
  fi
  # Свой порт: уже установленной Ollama не мешаем.
  export OLLAMA_HOST=127.0.0.1:11501 OLLAMA_MODELS="$engines/models/ollama"
  "$engines/ollama/ollama" serve >"$engines/ollama-install.log" 2>&1 & ollama_pid=$!
  for _ in $(seq 60); do curl -fs "http://$OLLAMA_HOST/api/version" >/dev/null && break; sleep 1; done
  "$engines/ollama/ollama" pull "$model"
  kill "$ollama_pid"; ollama_pid=

  echo "4/5 Программа"
  # Скачанное через curl macOS не помечает как файл из браузера, поэтому программа откроется без предупреждения.
  if [ -n "${JC_ZIP:-}" ]; then cp "$JC_ZIP" "$tmp/app.zip"; else curl -fL --retry 3 --progress-bar -o "$tmp/app.zip" "$repo/releases/download/$tag/JapaneseAITeacher-mac-arm64.zip"; fi
  ditto -x -k "$tmp/app.zip" "$tmp/app"; rm -rf "$app"; mv "$tmp/app/Japanese AI Teacher.app" "$app"

  echo "5/5 Чтение страниц учебника: NDLOCR-Lite и Python, около 500 МБ"
  local ocr="$engines/ndlocr" req="$app/Contents/Resources/ndlocr-requirements.txt"
  if [ ! -f "$req" ]; then echo "В этой версии программы импорта учебника нет, пропускаю."
  elif [ ! -f "$ocr/installed.txt" ] || ! cmp -s "$req" "$ocr/installed.txt"; then
    get https://github.com/astral-sh/uv/releases/download/0.13.13/uv-aarch64-apple-darwin.tar.gz "$tmp/uv.tar.gz" 9e859ab62a9ad9a37ad8f33bb6982fd1529f1d6cd166355b77eb30fec703a5e5
    mkdir "$tmp/uv"; tar -xzf "$tmp/uv.tar.gz" -C "$tmp/uv"; local uv; uv="$(find "$tmp/uv" -type f -name uv | head -1)"
    # Python тоже кладём к движкам: при удалении он уйдёт вместе с ними.
    rm -rf "$ocr"
    UV_PYTHON_INSTALL_DIR="$engines/python" UV_CACHE_DIR="$tmp/uv-cache" UV_NO_CONFIG=1 "$uv" venv --quiet --python 3.12 "$ocr" || { echo "Не удалось поставить Python."; exit 1; }
    UV_CACHE_DIR="$tmp/uv-cache" UV_NO_CONFIG=1 "$uv" pip install --quiet --python "$ocr/bin/python" -r "$req" || { echo "Не удалось поставить NDLOCR-Lite."; exit 1; }
    cp "$req" "$ocr/installed.txt"
  fi

  touch "$engines/ready"
  echo "Готово: $app"
  [ -n "${JC_NO_OPEN:-}" ] || open "$app"
}

# Вся работа в функции: оборванная загрузка самого сценария ничего не выполнит.
main
