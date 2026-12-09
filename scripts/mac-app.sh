#!/bin/bash
# Собирает dist/JapaneseAITeacher-mac-arm64.zip. Запускать на Mac из корня проекта: scripts/mac-app.sh 0.1.0
set -euo pipefail
version="${1:-0.1.2}"
app="dist/Japanese AI Teacher.app"
rm -rf dist && mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
dotnet publish src/JapaneseCompanion.Desktop -c Release -r osx-arm64 --self-contained -p:DebugType=none -o "$app/Contents/MacOS"
cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>Japanese AI Teacher</string>
  <key>CFBundleDisplayName</key><string>Japanese AI Teacher</string>
  <key>CFBundleIdentifier</key><string>io.github.proskagit.japanese-ai-teacher</string>
  <key>CFBundleExecutable</key><string>JapaneseAITeacher</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSMicrophoneUsageDescription</key><string>Чтобы вы отвечали голосом. Запись распознаётся на этом Mac и не сохраняется.</string>
</dict></plist>
PLIST
plutil -lint "$app/Contents/Info.plist"
cp scripts/ndlocr-requirements-mac.txt "$app/Contents/Resources/ndlocr-requirements.txt"
# Подпись без аккаунта Apple: без неё программа для Apple Silicon не запустится.
codesign --force --deep --sign - "$app"
codesign --verify --deep "$app"
ditto -c -k --keepParent "$app" dist/JapaneseAITeacher-mac-arm64.zip
ls -lh dist
