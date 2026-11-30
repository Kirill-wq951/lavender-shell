"""Проверка design/tokens.json.

1. Наборы full и eco: одинаковые ключи и одинаковые типы значений (Eco отличается только значениями).
2. Формат: цвета #RRGGBB / #RRGGBBAA, размеры и длительности — неотрицательные числа (кроме tracking), кривая — 4 числа.
3. Контраст по WCAG 2.x для обоих наборов: рабочий стол, «Пуск», блокировка и PIN.
4. Сверка с моком: цвета из <style id="tokens"> в design/mocks/void.html и глифы часов
   совпадают с tokens.json и design/clock-glyphs.json.

Запуск: python -I design/tools/check-tokens.py
Код возврата 1 при любой ошибке.
"""
import importlib.util
import json
import pathlib
import re
import sys

sys.dont_write_bytecode = True  # не оставлять __pycache__ в design/tools
ROOT = pathlib.Path(__file__).resolve().parents[2]
TOKENS = ROOT / "design" / "tokens.json"
GLYPHS = ROOT / "design" / "clock-glyphs.json"
MOCK = ROOT / "design" / "mocks" / "void.html"

spec = importlib.util.spec_from_file_location("contrast", pathlib.Path(__file__).with_name("check-contrast.py"))
contrast = importlib.util.module_from_spec(spec)
spec.loader.exec_module(contrast)
parse, over, ratio, hexc = contrast.parse_color, contrast.over, contrast.ratio, contrast.hexc

COLOR = re.compile(r"#[0-9a-f]{6}([0-9a-f]{2})?")
STRING_KEYS = {"backdrop.type", "lockArt.kind"}

# переменная мока → ключ tokens.json (Full и Eco)
MOCK_MAP = {
    "bg-0": "color.bg", "wall-a": "color.wallGlowA", "wall-c": "color.wallGlowB", "wall-b": "color.wallWave",
    "wall-d": "color.wallWaveLine", "surface": "color.surface", "surface-start": "color.surfaceStart",
    "surface-side": "color.surfaceSide", "surface-inner": "color.surfaceInner", "stroke": "color.stroke",
    "stroke-hover": "color.strokeHover", "text": "color.text", "text-2": "color.text2", "text-3": "color.text3",
    "accent": "color.accent", "accent-ink": "color.accentInk", "accent-soft": "color.accentSoft",
    "dot-off": "color.dotOff", "ok": "color.ok", "scrim": "color.scrim",
}


def flat(d, prefix=""):
    out = {}
    for k, v in d.items():
        key = f"{prefix}{k}"
        if isinstance(v, dict):
            out.update(flat(v, key + "."))
        else:
            out[key] = v
    return out


def check_shape(full, eco, errors):
    for k in sorted(set(full) ^ set(eco)):
        errors.append(f"ключ только в {'full' if k in full else 'eco'}: {k}")
    for k in sorted(set(full) & set(eco)):
        if type(full[k]) is not type(eco[k]):
            errors.append(f"разные типы: {k} ({type(full[k]).__name__} / {type(eco[k]).__name__})")
    for name, t in (("full", full), ("eco", eco)):
        for k, v in t.items():
            if k.startswith(("color.", "lock.")):
                if not (isinstance(v, str) and COLOR.fullmatch(v)):
                    errors.append(f"{name}.{k}: не цвет #RRGGBB(AA) в нижнем регистре: {v}")
            elif k == "motion.easing":
                if not (isinstance(v, list) and len(v) == 4 and all(isinstance(x, (int, float)) for x in v)):
                    errors.append(f"{name}.{k}: нужна кривая из 4 чисел")
            elif k in STRING_KEYS:
                if not isinstance(v, str):
                    errors.append(f"{name}.{k}: нужна строка")
            elif k.startswith("font.") and isinstance(v, str):
                pass
            elif isinstance(v, bool):
                pass
            elif isinstance(v, (int, float)):
                if v < 0 and not k.startswith("tracking."):
                    errors.append(f"{name}.{k}: отрицательное значение {v}")
            else:
                errors.append(f"{name}.{k}: неожиданный тип {type(v).__name__}")


def contrast_rows(t):
    c = lambda k: parse(t[k])
    wall = c("color.wallWave")
    card = over(c("color.surface"), wall)
    inner = over(c("color.surfaceInner"), card)
    start = over(c("color.surfaceStart"), over(c("color.scrim"), wall))
    side = c("color.surfaceSide")
    sel = over(c("color.accentSoft"), start)
    dot_off = over(c("color.dotOff"), card)
    # glowRight — центр пятна справа (график, PIN); низ экрана (подсказка, подвал) — край пятна glowRightEdge
    l_left, l_right, l_low = c("lock.glowLeft"), c("lock.glowRight"), c("lock.glowRightEdge")
    pin = over(c("lock.pinBg"), l_right)
    T, G = 4.5, 3.0
    pairs = [
        ("Стол: основной текст", "color.text", card, "карточка", T),
        ("Стол: вторичный текст", "color.text2", inner, "вложенная плашка", T),
        ("Стол: неактивный текст", "color.text3", inner, "вложенная плашка", T),
        ("Стол: заголовок карточки", "color.head", card, "карточка", T),
        ("Стол: акцент (время событий, иконки)", "color.accent", card, "карточка", T),
        ("Стол: текст на акцентной кнопке", "color.accentInk", c("color.accent"), "акцент", T),
        ("Стол: горящая точка против погасшей", "color.accent", dot_off, "погасшая точка", G),
        ("Пуск: основной текст", "color.text", sel, "выбранный пункт", T),
        ("Пуск: акцент", "color.accent", sel, "выбранный пункт", T),
        ("Пуск: неактивный текст", "color.text3", start, "панель", T),
        ("Пуск: неактивный текст в колонке", "color.text3", side, "боковая колонка", T),
        ("Блокировка: часы", "lock.clock", l_left, "свечение слева", G),
        ("Блокировка: дата", "lock.weekday", l_left, "свечение слева", T),
        ("Блокировка: подписи показателей", "lock.metricLabel", l_left, "свечение слева", T),
        ("Блокировка: подсказка входа", "lock.hint", l_low, "низ экрана", T),
        ("Блокировка: подвал", "lock.footer", l_low, "низ экрана", T),
        ("Блокировка: формулы", "lock.artEquation", l_right, "свечение справа", T),
        ("Блокировка: подписи графика", "lock.artCaption", l_right, "свечение справа", T),
        ("PIN: подзаголовок", "lock.authSub", l_right, "свечение справа", T),
        ("PIN: текст поля", "lock.pinText", pin, "поле PIN", T),
        ("PIN: ссылки под полем", "lock.pinOptions", l_right, "свечение справа", T),
        ("PIN: метка сеанса (декоративная, вне WCAG)", "lock.authTag", l_right, "свечение справа", None),
    ]
    rows = []
    for label, fg, bg, bg_name, need in pairs:
        rows.append((label, f"{fg} {hexc(c(fg))}", f"{bg_name} {hexc(bg)}", ratio(c(fg), bg), need))
    return rows


def check_mock(tokens, errors):
    src = MOCK.read_text(encoding="utf-8")
    css = re.search(r'<style id="tokens">(.*?)</style>', src, re.S).group(1)
    blocks = dict(re.findall(r'(:root(?:\[data-mode="eco"\])?)\s*\{(.*?)\}', css, re.S))
    props = lambda body: {k: v.strip() for k, v in re.findall(r"--([\w-]+)\s*:\s*([^;]+);", body)}
    full = props(blocks[":root"])
    sets = {"full": full, "eco": {**full, **props(blocks[':root[data-mode="eco"]'])}}
    for mode, css_t in sets.items():
        for var, key in MOCK_MAP.items():
            a, b = parse(css_t[var]), parse(tokens[mode][key])
            if a[:3] != b[:3] or abs(a[3] - b[3]) > 0.5 / 255 + 1e-9:
                errors.append(f"мок и токены расходятся ({mode}): --{var} {css_t[var]} / {key} {tokens[mode][key]}")
    js = re.search(r"const G = \{(.*?)\n\};", src, re.S).group(1)
    mock_glyphs = {k: json.loads(v) for k, v in re.findall(r'"(.)":\s*(\[[^\]]*\])', js)}
    if mock_glyphs != json.loads(GLYPHS.read_text(encoding="utf-8"))["glyphs"]:
        errors.append("глифы часов в моке и в design/clock-glyphs.json расходятся")


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    data = json.loads(TOKENS.read_text(encoding="utf-8"))
    full, eco = flat(data["full"]), flat(data["eco"])
    errors = []
    check_shape(full, eco, errors)
    diff = sorted(k for k in full if k in eco and full[k] != eco[k])
    print(f"Ключей в наборе: {len(full)}; отличаются в Eco: {len(diff)}")
    print("  " + ", ".join(diff))
    for mode, t in (("Full", full), ("Eco", eco)):
        print(f"\nКонтраст — {mode}")
        for label, fg, bg, r, need in contrast_rows(t):
            mark = "—" if need is None else ("✅" if r >= need else "❌")
            print(f"  {mark} {r:5.2f} (порог {need or '—'})  {label}: {fg} на {bg}")
            if need is not None and r < need:
                errors.append(f"контраст {mode}: {label} {r:.2f} < {need}")
    check_mock({"full": full, "eco": eco}, errors)
    print()
    for e in errors:
        print("ОШИБКА:", e)
    print("ошибок:", len(errors))
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
