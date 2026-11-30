"""Контраст текста и графики в моках фазы 2 по WCAG 2.x.

Читает CSS-переменные из <style id="tokens"> выбранного мока (design/mocks/void.html),
собирает наборы Full и Eco (Eco = Full + переопределения) и считает контраст пар «цвет на фоне».

Полупрозрачные поверхности в Full накладываются на самый светлый участок обоев за островком
(волна --wall-b, поверх — линии --wall-line-*, если они есть). Размытие только усредняет обои,
поэтому это оценка снизу. Пороги: 4.5 — обычный текст, 3.0 — графика и крупные цифры.

Запуск: python -I design/tools/check-contrast.py [--out design/palette.md]
Код возврата 1, если хоть одна пара ниже порога.
"""
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
MOCKS = ROOT / "design" / "mocks"


def parse_color(s):
    s = s.strip()
    m = re.fullmatch(r"#([0-9a-fA-F]{6})([0-9a-fA-F]{2})?", s)
    if m:
        h = m.group(1)
        a = int(m.group(2), 16) / 255 if m.group(2) else 1.0
        return (int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16), a)
    m = re.fullmatch(r"rgba?\(([^)]*)\)", s)
    if m:
        p = [x.strip() for x in m.group(1).split(",")]
        a = float(p[3]) if len(p) > 3 else 1.0
        return (int(p[0]), int(p[1]), int(p[2]), a)
    raise ValueError(f"не цвет: {s}")


def over(fg, bg):
    """Альфа-наложение fg на непрозрачный bg."""
    a = fg[3]
    return tuple(round(fg[i] * a + bg[i] * (1 - a)) for i in range(3)) + (1.0,)


def lum(c):
    def ch(v):
        v /= 255
        return v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4
    r, g, b = (ch(x) for x in c[:3])
    return 0.2126 * r + 0.7152 * g + 0.0722 * b


def ratio(a, b):
    la, lb = sorted((lum(a), lum(b)), reverse=True)
    return (la + 0.05) / (lb + 0.05)


def hexc(c):
    return "#{:02x}{:02x}{:02x}".format(*c[:3])


def read_sets(path):
    css = re.search(r'<style id="tokens">(.*?)</style>', path.read_text(encoding="utf-8"), re.S).group(1)
    blocks = dict(re.findall(r'(:root(?:\[data-mode="eco"\])?)\s*\{(.*?)\}', css, re.S))

    def props(body):
        return {k: v.strip() for k, v in re.findall(r"--([\w-]+)\s*:\s*([^;]+);", body)}

    full = props(blocks[":root"])
    eco = {**full, **props(blocks[':root[data-mode="eco"]'])}
    return {"Full": full, "Eco": eco}


def resolve(t, name):
    v = t[name]
    while v.startswith("var("):
        v = t[v[6:-1]]
    return parse_color(v)


def check(t):
    c = lambda n: resolve(t, n)
    wall = c("wall-b")
    for line in ("wall-line-1", "wall-line-2"):  # в VOID тонких светлых линий нет
        if line in t:
            wall = over(c(line), wall)
    card = over(c("surface"), wall)
    inner = over(c("surface-inner"), card)
    panel_bg = "surface-start" if "surface-start" in t else "surface"
    panel = over(c(panel_bg), over(c("scrim"), wall))  # Пуск поверх затемнения
    sel = over(c("accent-soft"), panel)
    dot_off = over(c("dot-off"), card)
    pairs = [
        ("Основной текст", "text", card, "карточка", 4.5),
        ("Основной текст", "text", sel, "выбранная строка Пуска", 4.5),
        ("Вторичный текст", "text-2", card, "карточка", 4.5),
        ("Вторичный текст", "text-2", inner, "вложенная плашка", 4.5),
        ("Третичный текст (12 px)", "text-3", card, "карточка", 4.5),
        ("Третичный текст (12 px)", "text-3", inner, "вложенная плашка", 4.5),
        ("Заголовок карточки", "head-color", card, "карточка", 4.5),
        ("Акцент: иконки, цифры, подсветка совпадений", "accent", card, "карточка", 4.5),
        ("Акцент в Пуске", "accent", sel, "выбранная строка", 4.5),
        ("Текст на акцентной кнопке", "accent-ink", c("accent"), "акцент", 4.5),
        ("Горящая точка против погасшей", "accent", dot_off, "погасшая точка", 3.0),
    ]
    rows = []
    for label, fg, bg, bg_name, need in pairs:
        r = ratio(c(fg), bg)
        rows.append((label, f"--{fg} {hexc(c(fg))}", f"{bg_name} {hexc(bg)}", r, need))
    return rows


def main():
    out = None
    if "--out" in sys.argv:
        out = ROOT / sys.argv[sys.argv.index("--out") + 1]
    lines, failed = [], 0
    for path in [MOCKS / "void.html"]:
        title = re.search(r"<title>(.*?)</title>", path.read_text(encoding="utf-8")).group(1)
        for mode, t in read_sets(path).items():
            lines += [f"### {title} — {mode}", "", "| Пара | Цвет | Фон | Контраст | Порог | |", "|---|---|---|---:|---:|---|"]
            for label, fg, bg, r, need in check(t):
                ok = r >= need
                failed += not ok
                lines.append(f"| {label} | `{fg}` | {bg} | {r:.2f} | {need} | {'✅' if ok else '❌'} |")
            lines.append("")
    text = "\n".join(lines)
    if out:
        src = out.read_text(encoding="utf-8")
        start, end = "<!-- contrast:start -->", "<!-- contrast:end -->"
        src = src[: src.index(start) + len(start)] + "\n\n" + text + "\n" + src[src.index(end):]
        out.write_text(src, encoding="utf-8")
    sys.stdout.reconfigure(encoding="utf-8")
    print(text)
    print(f"ниже порога: {failed}")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
