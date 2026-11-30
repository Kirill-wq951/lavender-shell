"""Собирает контуры иконок Tabler (design/icons/tabler/svg) в C#-словарь оболочки (src/Lavender/Ui/Icons.g.cs).

Tabler рисует иконки линией толщиной 2 в поле 24×24. Все нужные иконки состоят только из <path>,
поэтому каждая иконка — одна строка геометрии (мини-язык путей WPF/WinUI совпадает с SVG).
Залитые иконки (fill="currentColor") помечаются отдельно.

Запуск: python -I design/tools/gen-icon-paths.py
"""
import pathlib
import re

ROOT = pathlib.Path(__file__).resolve().parents[2]
SRC = ROOT / "design" / "icons" / "tabler" / "svg"
# Свои иконки в стиле Tabler (линия 2, поле 24×24) — design/icons/lavender, CC0 (design/LICENSES.md).
OWN = ROOT / "design" / "icons" / "lavender"
OUT = ROOT / "src" / "Lavender" / "Ui" / "Icons.g.cs"

lines = []
for svg in sorted([*SRC.glob("*.svg"), *OWN.glob("*.svg")], key=lambda f: f.stem):
    text = svg.read_text(encoding="utf-8")
    paths = [m.group(0) for m in re.finditer(r"<path[^>]*>", text) if 'stroke="none"' not in m.group(0)]
    data = " ".join(re.search(r'd="([^"]+)"', p).group(1) for p in paths)
    filled = 'fill="currentColor"' in text
    lines.append(f'        ["{svg.stem}"] = new("{data}", {str(filled).lower()}),')

OUT.write_text(
    "// Создано design/tools/gen-icon-paths.py из Tabler Icons 2.47.0 (MIT) и design/icons/lavender (CC0). Не править руками.\n"
    "namespace Lavender;\n\n"
    "public readonly record struct IconPath(string Data, bool Filled);\n\n"
    "public static class Icons\n{\n"
    "    public static readonly Dictionary<string, IconPath> All = new()\n    {\n"
    + "\n".join(lines)
    + "\n    };\n}\n",
    encoding="utf-8",
)
print(f"{len(lines)} иконок -> {OUT.relative_to(ROOT)}")
