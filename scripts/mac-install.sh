#!/bin/bash
# Установка Japanese AI Teacher на Mac с Apple Silicon. Повторный запуск обновляет программу и докачивает недостающее.
# Без sudo. Программа: ~/Applications. Движки: ~/Library/Application Support/JapaneseAITeacher/engines.
set -euo pipefail

main() {
  local model="${JC_MODEL:-gemma4:12b}" tag="${JC_TAG:-mac-v0.1.1}"
  local repo="https://github.com/Proskagit/japanese-ai-teacher"
  local engines="$HOME/Library/Application Support/JapaneseAITeacher/engines"
  local app="$HOME/Applications/Japanese AI Teacher.app"
  tmp="$engines/tmp"

  [ "$(uname -s)" = Darwin ] && [ "$(uname -m)" = arm64 ] || { echo "Нужен Mac с процессором Apple (M1 и новее)."; exit 1; }
  if [ "$model" = gemma4:12b ]; then
    [ "$(sysctl -n hw.memsize)" -ge 16000000000 ] || { echo "Для Gemma 12B нужно от 16 ГБ памяти."; exit 1; }
    [ "$(df -k "$HOME" | awk 'NR==2 {print $4}')" -ge 20000000 ] || [ -e "$engines/ready" ] || { echo "Нужно около 20 ГБ свободного места."; exit 1; }
  fi
  mkdir -p "$engines/models/asr/reazon" "$engines/models/ollama" "$HOME/Applications"
  rm -rf "$tmp"; mkdir -p "$tmp"; trap 'rm -rf "$tmp"; [ -z "${ollama_pid:-}" ] || kill "$ollama_pid" 2>/dev/null || true' EXIT

  # адрес, файл, SHA-256
  get() {
    if [ -f "$2" ] && echo "$3  $2" | shasum -a 256 -c - >/dev/null 2>&1; then return; fi
    curl -fL --retry 3 --progress-bar -o "$2.part" "$1"
    echo "$3  $2.part" | shasum -a 256 -c - >/dev/null || { rm -f "$2.part"; echo "Файл скачался с ошибкой: $1"; exit 1; }
    mv "$2.part" "$2"
  }

  echo "1/4 Распознавание речи, 170 МБ"
  local hf="https://huggingface.co/reazon-research/reazonspeech-k2-v2/resolve/main" asr="$engines/models/asr/reazon"
  get "$hf/encoder-epoch-99-avg-1.int8.onnx" "$asr/encoder-epoch-99-avg-1.int8.onnx" 2c7bd08a8a99f9ddd0d9e458456577b1f6279214e51426f114f9eced44c54e1d
  get "$hf/decoder-epoch-99-avg-1.onnx" "$asr/decoder-epoch-99-avg-1.onnx" 58b18211ae06265466bfa17172dab574df94f76c8bcb61a3640c28ba860e4124
  get "$hf/joiner-epoch-99-avg-1.int8.onnx" "$asr/joiner-epoch-99-avg-1.int8.onnx" 49cc7ea1d3d35a40a27442db5e89996da64bf0e683a903dce76e99e57a12e4de
  get "$hf/tokens.txt" "$asr/tokens.txt" 2c3ac659818a48a0c04010e0593bbc4d7c8a24a054340b01131499c05fd52def

  echo "2/4 Озвучка VOICEVOX, 1.9 ГБ. Условия: https://voicevox.hiroshiba.jp/term/"
  if [ ! -x "$engines/voicevox/run" ]; then
    get https://github.com/VOICEVOX/voicevox_engine/releases/download/0.26.2/voicevox_engine-macos-arm64-0.26.2.7z.001 "$tmp/voicevox.7z" 60aa5610682960aa74e4f1abc17a1d014c67cd569f116a37e65e6ed0bf6eb1fd
    mkdir "$tmp/voicevox"; tar -xf "$tmp/voicevox.7z" -C "$tmp/voicevox"; rm "$tmp/voicevox.7z"
    local run; run="$(find "$tmp/voicevox" -maxdepth 3 -type f -name run | head -1)"; [ -n "$run" ] || { echo "В архиве VOICEVOX нет движка."; exit 1; }
    chmod +x "$run"; rm -rf "$engines/voicevox"; mv "$(dirname "$run")" "$engines/voicevox"
  fi

  echo "3/4 Преподаватель: Ollama и модель $model, около 8 ГБ"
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

  echo "4/4 Программа"
  # Скачанное через curl macOS не помечает как файл из браузера, поэтому программа откроется без предупреждения.
  if [ -n "${JC_ZIP:-}" ]; then cp "$JC_ZIP" "$tmp/app.zip"; else curl -fL --retry 3 --progress-bar -o "$tmp/app.zip" "$repo/releases/download/$tag/JapaneseAITeacher-mac-arm64.zip"; fi
  ditto -x -k "$tmp/app.zip" "$tmp/app"; rm -rf "$app"; mv "$tmp/app/Japanese AI Teacher.app" "$app"
  touch "$engines/ready"
  echo "Готово: $app"
  [ -n "${JC_NO_OPEN:-}" ] || open "$app"
}

# Вся работа в функции: оборванная загрузка самого сценария ничего не выполнит.
main
