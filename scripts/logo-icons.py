"""Собирает иконки из src/JapaneseCompanion.Desktop/Assets/logo.svg: icon.ico для Windows и logo-1024.png для Mac.
Рисует Microsoft Edge без окна. Запускать на Windows из корня проекта: python scripts/logo-icons.py"""
import os, struct, subprocess, tempfile

assets = os.path.abspath("src/JapaneseCompanion.Desktop/Assets")
edge = next(p for p in (r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", r"C:\Program Files\Microsoft\Edge\Application\msedge.exe") if os.path.exists(p))
tmp = tempfile.mkdtemp()

def render(size, path):
    subprocess.run([edge, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--default-background-color=00000000",
                    f"--force-device-scale-factor={size / 1024}", "--window-size=1024,1024", f"--screenshot={path}",
                    "file:///" + os.path.join(assets, "logo.svg").replace("\\", "/")], check=True, capture_output=True)
    data = open(path, "rb").read()
    assert struct.unpack(">II", data[16:24]) == (size, size), path
    return data

render(1024, os.path.join(assets, "logo-1024.png"))
# ICO из PNG: так Windows понимает иконки с Vista.
images = [(n, render(n, os.path.join(tmp, f"{n}.png"))) for n in (16, 20, 24, 32, 40, 48, 64, 128, 256)]
head = struct.pack("<HHH", 0, 1, len(images)); offset = 6 + 16 * len(images); entries = b""
for n, png in images:
    entries += struct.pack("<BBBBHHII", n % 256, n % 256, 0, 0, 1, 32, len(png), offset); offset += len(png)
open(os.path.join(assets, "icon.ico"), "wb").write(head + entries + b"".join(png for _, png in images))
print("icon.ico и logo-1024.png готовы")
