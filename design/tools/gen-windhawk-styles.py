"""Настройки модов Windhawk из дизайн-токенов (фаза 8).

Пишет design/windhawk/<имя>.json: id мода и плоский словарь [Settings] его ini (ключи как у Windhawk:
styleConstants[i], controlStyles[i].target, controlStyles[i].styles[j]). Ставит apply-mod.ps1 -Name <имя>.
Цвета — набор Full (моды статичны и при смене питания не переключаются), сплошные заливки без акрила.
XAML ждёт цвет #AARRGGBB, токены — #RRGGBB[AA].
Селекторы сверены со встроенными темами модов (RosePine, NoRecommendedSection, Matter) и проверяются снимками на 26300.
Запуск: python -I design/tools/gen-windhawk-styles.py
"""
import json
import pathlib

ROOT = pathlib.Path(__file__).resolve().parents[1]
TOKENS = json.loads((ROOT / "tokens.json").read_text(encoding="utf-8"))["full"]
OUT = ROOT / "windhawk"


def argb(token_hex):
    h = token_hex.lstrip("#")
    a = h[6:8] if len(h) == 8 else "ff"
    return f"#{a}{h[:6]}".upper()


def opaque(token_hex):
    return argb(token_hex[:7])


C = TOKENS["color"]
R = TOKENS["radius"]

# Общие постоянные — styleConstants (в стилях — $имя)
CONSTANTS = {
    "panel": argb(C["surfaceStart"]),   # фон панелей — как у панели лаунчера
    "card": argb(C["surfaceInner"]),    # карточки внутри панели
    "stroke": argb(C["stroke"]),
    "strokeHover": argb(C["strokeHover"]),
    "text": opaque(C["text"]),
    "text2": opaque(C["text2"]),
    "head": opaque(C["head"]),
    "accentSoft": argb(C["accentSoft"]),
}


def panel(radius):
    return ["Background=$panel", "BorderBrush=$stroke", "BorderThickness=1", f"CornerRadius={radius}"]


MODS = {
    "start": {
        "id": "windows-11-start-menu-styler",
        "styles": [
            # Окно «Пуска» и боковая панель «Связи с телефоном»: заливка, тонкая рамка, скругление radius.start
            ("Border#AcrylicBorder", panel(R["start"])),
            ("Border#AcrylicOverlay", ["Opacity=0"]),
            ("StartMenu.StartBlendedFlexFrame", [f"CornerRadius={R['start']}"]),
            ("Border#StartDropShadow", [f"CornerRadius={R['start']}"]),
            ("Border#AppBorder, Border#AccentAppBorder", panel(R["start"])),
            ("Border#RightCompanionDropShadow", [f"CornerRadius={R['start']}"]),
            # «Рекомендуем» — скрыть (решение владельца)
            ("Grid#TopLevelSuggestionsRoot", ["Visibility=Collapsed"]),
            ("Grid#TopLevelSuggestionsListHeader", ["Visibility=Collapsed"]),
            ("Grid#ShowMoreSuggestions", ["Visibility=Collapsed"]),
            # Поиск
            ("StartMenu.SearchBoxToggleButton", ["Background=$card", "BorderBrush=$stroke", "BorderThickness=1", f"CornerRadius={R['inner']}"]),
            # Текст
            ("TextBlock#AppDisplayName", ["Foreground=$text"]),
            ("TextBlock#PinnedListHeaderText", ["Foreground=$head"]),
        ],
    },
    "explorer": {
        "id": "windows-11-file-explorer-styler",
        "styles": [
            # Верх окна (WinUI 3): полоса навигации и панель команд — заливка панели вместо Mica
            ("Grid#NavigationBarControlGrid", ["Background=$panel"]),
            ("FileExplorerExtensions.CommandBarControl_Wave1 > Grid, Grid#CommandBarControlRootGrid", ["Background=$panel", "BorderThickness=0"]),
            # Адресная строка и поиск — карточки со скруглением radius.inner
            ("Grid#PART_LayoutRoot", ["Background=$card", "BorderBrush=$stroke", "BorderThickness=1", f"CornerRadius={R['inner']}"]),
            ("AutoSuggestBox#FileExplorerSearchBox > Grid#LayoutRoot > TextBox > Grid@CommonStates > Border#BorderElement",
             ["Background=$card", "BorderBrush=$stroke", "BorderThickness=1", f"CornerRadius={R['inner']}"]),
            # Вкладки
            ("TabViewItem > Grid#LayoutRoot", [f"CornerRadius={R['button']}"]),
        ],
    },
    "notify": {
        "id": "windows-11-notification-center-styler",
        "styles": [
            # Центр уведомлений, календарь, быстрые настройки, медиа
            ("Grid#NotificationCenterGrid", panel(R["card"])),
            ("Grid#CalendarCenterGrid", panel(R["card"])),
            ("Grid#ControlCenterRegion", panel(R["card"])),
            ("Grid#MediaTransportControlsRegion", panel(R["card"])),
            # Всплывающие уведомления и элементы списка
            ("Border#ToastBackgroundBorder, Border#ToastBackgroundBorder2", panel(R["card"])),
            ("ActionCenter.FlexibleItemView", [f"CornerRadius={R['inner']}"]),
            # Списки переходов (ПКМ по приложению в доке) и меню хоста
            ("Border#JumpListRestyledAcrylic", panel(R["start"])),
            ("MenuFlyoutPresenter", panel(R["inner"])),
            # Кнопки быстрых настроек
            ("QuickActions.AccessibleToggleButton#ToggleButton", [f"CornerRadius={R['inner']}"]),
            # Без рамки фокуса: док открывает панель клавишами Win+A, и Windows рисует белую рамку на первой плитке (Wi-Fi) —
            # панель может выглядеть как ссылка на веб-страницу. Открытие по ссылке ms-actioncenter рамки не даёт, но панель тогда
            # не становится активной и не закрывается (проверено 07.11) — поэтому рамка убирается здесь.
            # На 26300 плитки — ControlCenter.PaginatedToggleButton (QuickActions.AccessibleToggleButton — старые сборки)
            ("ControlCenter.PaginatedToggleButton, QuickActions.AccessibleToggleButton",
             ["UseSystemFocusVisuals=False", "FocusVisualPrimaryThickness=0,0,0,0", "FocusVisualSecondaryThickness=0,0,0,0"]),
        ],
    },
}


def settings(mod):
    s = {}
    for i, (k, v) in enumerate(CONSTANTS.items()):
        s[f"styleConstants[{i}]"] = f"{k}={v}"
    for i, (target, styles) in enumerate(mod["styles"]):
        s[f"controlStyles[{i}].target"] = target
        for j, st in enumerate(styles):
            s[f"controlStyles[{i}].styles[{j}]"] = st
    return s


def main():
    OUT.mkdir(exist_ok=True)
    for name, mod in MODS.items():
        doc = {"_": "Сгенерировано design/tools/gen-windhawk-styles.py из design/tokens.json — не править руками.",
               "mod": mod["id"], "settings": settings(mod)}
        (OUT / f"{name}.json").write_text(json.dumps(doc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
        print(f"{name}: {mod['id']}, стилей {len(mod['styles'])}")


if __name__ == "__main__":
    main()
