"""Генерация SVG курсоров Spark.

Пишет design/cursors/spark/<имя>.svg и hotspots.json — исходники для design/tools/gen-cursors.ps1.
Запуск: python -I design/tools/gen-cursor-svg.py
"""
import json
import pathlib

OUT = pathlib.Path(__file__).resolve().parents[1] / "cursors" / "spark"

# Порядок соответствует значениям схемы HKCU\Control Panel\Cursors.
NAMES = [
    ("Основной", "Arrow"), ("Справка", "Help"), ("Фоновая работа", "AppStarting"), ("Занят", "Wait"),
    ("Точное выделение", "Crosshair"), ("Выделение текста", "IBeam"), ("Рукописный ввод", "NWPen"),
    ("Недоступно", "No"), ("Вертикальный размер", "SizeNS"), ("Горизонтальный размер", "SizeWE"),
    ("Диагональ ↖ ↘", "SizeNWSE"), ("Диагональ ↗ ↙", "SizeNESW"), ("Перемещение", "SizeAll"),
    ("Альтернативный", "UpArrow"), ("Ссылка / рука", "Hand"), ("Выбор расположения", "Pin"),
    ("Выбор человека", "Person"),
]

SPARK = '<path d="m16 5 3 8 8 3-8 3-3 8-3-8-8-3 8-3Z" fill="#d8b7f4" stroke="#24152f" stroke-width="1"/>'


def g(n):
    # Числа как в JS: 0.28 → «0.28», 16 → «16»
    return f"{n:g}"


def line(d):
    # Отступление от файла владельца: под линией — тёмная обводка того же цвета, что у залитых фигур (#24152f).
    # Без неё линейные курсоры (I-beam, перекрестие, размеры) пропадают на белом (страница Word).
    return (f'<path d="{d}" fill="none" stroke="#24152f" stroke-width="3.25"/>'
            f'<path d="{d}" fill="none" stroke="#dec5f5" stroke-width="1.65"/>')


def fill(d):
    return f'<path d="{d}" fill="#d8b7f4" stroke="#24152f" stroke-width=".8"/>'


def star(x, y, k=0.25):
    return f'<g transform="translate({g(x - 16 * k)} {g(y - 16 * k)}) scale({g(k)})">{SPARK}</g>'


def busy(x=16, y=16, r=9):
    return (f'<g>{star(x, y, r / 11)}<animateTransform attributeName="transform" type="rotate" '
            f'from="0 {g(x)} {g(y)}" to="360 {g(x)} {g(y)}" dur="2.4s" repeatCount="indefinite"/>'
            f'<animate attributeName="opacity" values="1;.45;1" dur="1.2s" repeatCount="indefinite"/></g>')


def resize(angle):
    return (f'<g transform="rotate({g(angle)} 16 16)">{line("M16 7v18")}'
            f'{line("m11 10 5-7 5 7m-10 12 5 7 5-7")}{star(16, 16, .28)}</g>')


def badge(content):
    return f'<g transform="translate(-1 -1) scale(.76)">{SPARK}</g>{content}'


def shape(n):
    if n == 0: return SPARK
    if n == 1: return badge(line("M21 19c0-5 8-5 8 0 0 3-4 3-4 6") + '<circle cx="25" cy="28" r="1" fill="#ead5ff"/>')
    if n == 2: return badge(busy(24, 24, 5.5))
    if n == 3: return busy()
    if n == 4: return line("M16 3v10m0 6v10M3 16h10m6 0h10") + star(16, 16, .36)
    if n == 5: return line("M10 4q6 4 12 0M16 6v20M10 28q6-4 12 0") + star(16, 16, .19)
    if n == 6: return fill("M6 26 8 19 23 4l5 5-15 15Z") + line("m8 19 5 5M21 6l5 5") + star(7, 7, .22)
    if n == 7: return ('<circle cx="16" cy="16" r="11" fill="#1c1127" stroke="#d9b6f4" stroke-width="1.7"/>'
                       + line("M9 23 23 9"))
    if n == 8: return resize(0)
    if n == 9: return resize(90)
    if n == 10: return resize(-45)
    if n == 11: return resize(45)
    if n == 12: return line("M16 6v20M6 16h20m-14-6 4-5 4 5m-8 12 4 5 4-5M10 12l-5 4 5 4m12-8 5 4-5 4") + star(16, 16, .32)
    if n == 13: return line("M16 4v25M7 14l9-10 9 10") + star(16, 18, .38)
    if n == 14: return ('<path d="M11 17V6c0-3 4-3 4 0v8-3c0-3 4-3 4 0v3-1c0-3 4-3 4 0v2c0-3 4-2 4 1v6l-5 7H12L5 19c-2-3 1-5 3-3l3 3Z" '
                        'fill="#e1c6f8" stroke="#291832" stroke-width="1.1"/>' + star(19, 22, .27))
    if n == 15: return badge('<path d="M29 20c0 4-5 9-5 9s-5-5-5-9a5 5 0 0 1 10 0Z" fill="#201329" stroke="#e2c9f7" stroke-width="1.3"/>'
                             '<circle cx="24" cy="20" r="1.5" fill="#cba6f7"/>')
    if n == 16: return badge('<circle cx="25" cy="18" r="3" fill="#dec2f4" stroke="#281433"/>'
                             '<path d="M19 29v-3a6 6 0 0 1 12 0v3Z" fill="#dec2f4" stroke="#281433"/>')
    raise ValueError(n)


def hotspot(n):
    # hotspot() владельца для family === 1
    if n in (0, 1, 2, 15, 16): return [16, 16] if n == 0 else [11, 11]
    if n == 6: return [6, 26]
    if n == 13: return [16, 3]
    if n == 14: return [13, 5]
    return [16, 16]


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    meta = {}
    for n, (ru, reg) in enumerate(NAMES):
        svg = ('<svg xmlns="http://www.w3.org/2000/svg" width="32" height="32" viewBox="0 0 32 32" '
               f'stroke-linecap="round" stroke-linejoin="round">{shape(n)}</svg>\n')
        (OUT / f"{reg.lower()}.svg").write_text(svg, encoding="utf-8", newline="\n")
        meta[reg] = {"title": ru, "file": f"{reg.lower()}.svg", "hotspot": hotspot(n), "animated": n in (2, 3)}
    (OUT / "cursors.json").write_text(json.dumps(meta, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"{len(meta)} SVG -> {OUT}")


if __name__ == "__main__":
    main()
