#!/bin/bash
# Собирает dist/JapaneseAITeacher-mac-arm64.zip. Запускать на Mac из корня проекта: scripts/mac-app.sh 0.1.2
set -euo pipefail
version="${1:-0.1.3}"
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
  <key>CFBundleIconFile</key><string>AppIcon</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSMicrophoneUsageDescription</key><string>Чтобы вы отвечали голосом. Запись распознаётся на этом Mac и не сохраняется.</string>
</dict></plist>
PLIST
plutil -lint "$app/Contents/Info.plist"
# Иконка из логотипа: набор размеров, из него iconutil собирает .icns.
set="dist/AppIcon.iconset"; mkdir -p "$set"
for n in 16 32 128 256 512; do
  sips -z $n $n src/JapaneseCompanion.Desktop/Assets/logo-1024.png --out "$set/icon_${n}x${n}.png" >/dev/null
  sips -z $((n * 2)) $((n * 2)) src/JapaneseCompanion.Desktop/Assets/logo-1024.png --out "$set/icon_${n}x${n}@2x.png" >/dev/null
done
iconutil -c icns "$set" -o "$app/Contents/Resources/AppIcon.icns"; rm -rf "$set"
cp scripts/ndlocr-requirements-mac.txt "$app/Contents/Resources/ndlocr-requirements.txt"
# Подпись без аккаунта Apple: без неё программа для Apple Silicon не запустится.
codesign --force --deep --sign - "$app"
codesign --verify --deep "$app"
ditto -c -k --keepParent "$app" dist/JapaneseAITeacher-mac-arm64.zip
ls -lh dist
