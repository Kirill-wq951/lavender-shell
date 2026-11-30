"""Синтез кандидатов звука помодоро. Только стандартная библиотека Python.

Результат — собственная работа проекта, лицензия CC0 (см. design/LICENSES.md).
WAV 44,1 кГц, 16 бит, моно: такой файл проигрывает любой стек (WPF SoundPlayer, WinUI, Slint + rodio).

Запуск: python -I design/tools/gen-sounds.py [папка]   (по умолчанию design/sounds)
"""
import math
import pathlib
import struct
import sys
import wave

RATE = 44100
PEAK = 0.5  # -6 dBFS: сигнал, а не будильник


def bell(f0=880.0, dur=1.8):
    """Мягкий колокол: негармонические обертоны с разным затуханием."""
    partials = [(1.0, 1.0, 2.2), (2.0, 0.45, 3.0), (2.76, 0.30, 4.5), (5.40, 0.12, 7.0)]
    out = []
    for i in range(int(RATE * dur)):
        t = i / RATE
        attack = min(1.0, t / 0.004)
        s = sum(a * math.exp(-d * t) * math.sin(2 * math.pi * f0 * r * t) for r, a, d in partials)
        out.append(attack * s)
    return out


def note(f, dur, decay):
    """Короткая нота с призвуком «маримбы»: основной тон + быстро гаснущая 4-я гармоника."""
    out = []
    for i in range(int(RATE * dur)):
        t = i / RATE
        attack = min(1.0, t / 0.003)
        s = math.sin(2 * math.pi * f * t) + 0.35 * math.exp(-18 * t) * math.sin(2 * math.pi * f * 4 * t)
        out.append(attack * math.exp(-decay * t) * s)
    return out


def two_tone():
    """Два тона вверх: ми — ля (E5 → A5), вторая нота звучит дольше."""
    a = note(659.25, 0.9, 5.0)
    b = note(880.0, 1.4, 3.2)
    start = int(RATE * 0.18)
    out = [0.0] * (start + len(b))
    for i, v in enumerate(a):
        out[i] += v
    for i, v in enumerate(b):
        out[start + i] += v
    return out


def write(path, samples):
    peak = max(abs(s) for s in samples)
    fade = int(RATE * 0.03)  # без щелчка в конце
    n = len(samples)
    data = bytearray()
    for i, s in enumerate(samples):
        g = min(1.0, (n - i) / fade)
        data += struct.pack("<h", int(32767 * PEAK * g * s / peak))
    with wave.open(str(path), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(RATE)
        w.writeframes(bytes(data))


def main():
    root = pathlib.Path(__file__).resolve().parents[2]
    out = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else root / "design" / "sounds"
    out.mkdir(parents=True, exist_ok=True)
    write(out / "pomodoro-bell.wav", bell())
    write(out / "pomodoro-two-tone.wav", two_tone())
    for p in sorted(out.glob("pomodoro-*.wav")):
        print(p.name, p.stat().st_size, "байт")


if __name__ == "__main__":
    main()
