# Русские слова для теста «фраза пополам» (RussianPartTests). Только для тестов, в программу не входит.
# Нужны: pip install piper-tts; голос ru_RU-irina-medium (Piper, лицензия в MODEL_CARD) в .local/test/piper-ru.
# Запуск из корня репозитория: python scripts/russian-test-voice.py — записи появятся в .local/test/ru-words.
import os, re, sys, wave
from piper import PiperVoice

root = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".local", "test")
voice = PiperVoice.load(os.path.join(root, "piper-ru", "ru_RU-irina-medium.onnx"))
source = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "tests", "JapaneseCompanion.Desktop.Tests", "RussianPartTests.cs"), encoding="utf8").read()
# Все русские строки в кавычках из теста.
texts = sorted(set(re.findall(r'"([а-яё][а-яё ]*)"', source)))
out = os.path.join(root, "ru-words"); os.makedirs(out, exist_ok=True)
for t in texts:
    chunks = list(voice.synthesize(t))
    with wave.open(os.path.join(out, t + ".wav"), "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(chunks[0].sample_rate)
        w.writeframes(b"".join(c.audio_int16_bytes for c in chunks))
print(len(texts), "записей в", out)
