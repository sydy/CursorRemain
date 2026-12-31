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


BLUE_RING = "M128,40.5 A87.5,87.5 0 1,1 128,215.5 A87.5,87.5 0 1,1 128,40.5 Z"
AMBER_ARC_SVG = "M128 74.64 A53.36 53.36 0 1 1 98.94 172.75"
AMBER_ARC_VECTOR = "M128,74.64 A53.36,53.36 0 1,1 98.94,172.75"


class BrandConsistencyTests(unittest.TestCase):
    def test_app_icon_is_concentric_rings(self) -> None:
        svg = (ROOT / "assets" / "app_icon.svg").read_text(encoding="utf-8")
        self.assertIn(AMBER_ARC_SVG, svg)
        self.assertIn("#6686FF", svg)
        self.assertIn("#FFB048", svg)
        self.assertIn('rx="46.8"', svg)
        self.assertEqual((ROOT / "assets" / "app_icon.png").read_bytes()[:8], b"\x89PNG\r\n\x1a\n")

    def test_android_launcher_name_and_icon(self) -> None:
        res = ROOT / "android" / "app" / "src" / "main" / "res"
        strings = (res / "values" / "strings.xml").read_text(encoding="utf-8")
        self.assertIn(f'<string name="app_name">{APP_NAME}</string>', strings)
        launcher = (res / "mipmap-anydpi-v26" / "ic_launcher.xml").read_text(encoding="utf-8")
        self.assertIn("@drawable/ic_launcher_background", launcher)
        self.assertIn("@drawable/ic_launcher_foreground", launcher)
        bg = (res / "drawable" / "ic_launcher_background.xml").read_text(encoding="utf-8")
        self.assertIn("#212436", bg)
        self.assertIn("#0B0C18", bg)
        foreground = (res / "drawable" / "ic_launcher_foreground.xml").read_text(encoding="utf-8")
        self.assertIn(BLUE_RING, foreground)
        self.assertIn(AMBER_ARC_VECTOR, foreground)
        brand_logo = (res / "drawable" / "ic_brand_logo.xml").read_text(encoding="utf-8")
        self.assertIn(BLUE_RING, brand_logo)
        self.assertIn(AMBER_ARC_VECTOR, brand_logo)
        self.assertIn("#212436", brand_logo)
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
