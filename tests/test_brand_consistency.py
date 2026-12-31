"""各端品牌一致性：图标必须与 assets/app_icon.svg 同源，软件名称统一为「余量计 Remain」。

- Windows / macOS / 发版中心：深底圆角方块 + 白色 token 图形，名称「余量计 Remain」
- Android：自适应图标与登录页 BrandLogo 复用同一 token 图形，启动器名称「余量计 Remain」
- Web：favicon、apple-touch-icon 与页面品牌标使用同一应用图标
"""

from __future__ import annotations

import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
APP_NAME = "余量计 Remain"


def app_icon_glyph() -> str:
    svg = (ROOT / "assets" / "app_icon.svg").read_text(encoding="utf-8")
    match = re.search(r'<path fill="#FFFFFF" d="([^"]+)"', svg)
    if not match:
        raise AssertionError("assets/app_icon.svg 缺少白色 token 路径")
    return match.group(1)


class BrandConsistencyTests(unittest.TestCase):
    def test_android_launcher_name_and_icon(self) -> None:
        strings = (ROOT / "android" / "app" / "src" / "main" / "res" / "values" / "strings.xml").read_text(
            encoding="utf-8"
        )
        self.assertIn(f'<string name="app_name">{APP_NAME}</string>', strings)
        colors = (
            ROOT / "android" / "app" / "src" / "main" / "res" / "values" / "colors.xml"
        ).read_text(encoding="utf-8")
        self.assertIn('<color name="ic_launcher_background">#1C1C1C</color>', colors)
        foreground = (
            ROOT / "android" / "app" / "src" / "main" / "res" / "drawable" / "ic_launcher_foreground.xml"
        ).read_text(encoding="utf-8")
        self.assertIn(app_icon_glyph(), foreground)
        self.assertNotIn("#FFB020", foreground)
        brand_logo = (
            ROOT / "android" / "app" / "src" / "main" / "res" / "drawable" / "ic_brand_logo.xml"
        ).read_text(encoding="utf-8")
        self.assertIn(app_icon_glyph(), brand_logo)
        self.assertIn("#1C1C1C", brand_logo)
        widgets = (
            ROOT
            / "android"
            / "app"
            / "src"
            / "main"
            / "java"
            / "cn"
            / "harker"
            / "remain"
            / "ui"
            / "components"
            / "Widgets.kt"
        ).read_text(encoding="utf-8")
        self.assertIn("R.drawable.ic_brand_logo", widgets)
        self.assertNotIn("drawArc(\n            color = Color(0xFFF59E0B)", widgets)

    def test_web_uses_same_app_icon(self) -> None:
        web_icon = ROOT / "web" / "public" / "app-icon.png"
        self.assertEqual(web_icon.read_bytes(), (ROOT / "assets" / "app_icon_256.png").read_bytes())
        touch = ROOT / "web" / "public" / "apple-touch-icon.png"
        self.assertTrue(touch.is_file())
        index = (ROOT / "web" / "public" / "index.html").read_text(encoding="utf-8")
        self.assertIn('rel="icon" type="image/png" sizes="256x256" href="./app-icon.png', index)
        self.assertIn('rel="apple-touch-icon"', index)
        self.assertNotIn("data:image/svg+xml", index)
        self.assertEqual(index.count('<div class="logo" aria-hidden="true"><img src="./app-icon.png"'), 3)
        android_page = (ROOT / "web" / "public" / "android.html").read_text(encoding="utf-8")
        self.assertIn('<img src="./app-icon.png', android_page)
        self.assertNotIn("FFB020", android_page)
        publish = (ROOT / "android" / "publish.py").read_text(encoding="utf-8")
        self.assertIn('"web/public/app-icon.png"', publish)
        self.assertIn('"web/public/apple-touch-icon.png"', publish)

    def test_desktop_names_match(self) -> None:
        iss = (ROOT / "windows" / "packaging" / "setup.iss").read_text(encoding="utf-8")
        self.assertIn(f'#define MyAppName "{APP_NAME}"', iss)
        plist = (ROOT / "macos" / "Resources" / "Info.plist").read_text(encoding="utf-8")
        self.assertGreaterEqual(plist.count(f"<string>{APP_NAME}</string>"), 2)
        for path in (
            ROOT / "windows" / "CursorTokenCore" / "AppConfig.cs",
            ROOT / "macos" / "Sources" / "CursorTokenCore" / "AppConfig.swift",
        ):
            text = path.read_text(encoding="utf-8")
            self.assertIn(APP_NAME, text, str(path))


if __name__ == "__main__":
    unittest.main()
