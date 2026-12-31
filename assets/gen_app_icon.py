"""从 app_icon.svg 生成多尺寸 PNG/ICO。

图标：「同心双环」（2026-12-31 选定方案 B）。
SVG 的底色与圆环使用渐变描边，PyMuPDF 无法正确栅格化，改用本机 Chrome 无头模式
渲染 1024 主图，再缩放到各尺寸（小尺寸 LANCZOS 缩小，保证任务栏可读）。

需要: pip install pillow；本机安装 Google Chrome（或用 CHROME 环境变量指定路径）。
"""
from __future__ import annotations

import argparse
import os
import shutil
import struct
import subprocess
import tempfile
from io import BytesIO
from pathlib import Path

from PIL import Image

ASSETS = Path(__file__).resolve().parent
SVG = ASSETS / "app_icon.svg"
MASTER_SIZE = 1024
SIZES = (16, 20, 24, 32, 40, 48, 64, 128, 256, 512)
# Win32 PE / Explorer: BMP DIB for small sizes, PNG only for 256 (Vista+).
# All-PNG ICO can look fine at runtime, but the Windows resource compiler
# then leaves the exe with a generic file icon.
ICO_BMP_SIZES = (16, 24, 32, 48, 64)
ICO_PNG_SIZES = (256,)
ICO_SIZES = ICO_BMP_SIZES + ICO_PNG_SIZES

CHROME_CANDIDATES = (
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
    r"C:\Program Files\Google\Chrome\Application\chrome.exe",
    r"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
    "google-chrome",
    "google-chrome-stable",
    "chromium",
    "chromium-browser",
    "chrome",
)


def _chrome_path() -> str:
    override = os.environ.get("CHROME")
    candidates = (override,) if override else CHROME_CANDIDATES
    for candidate in candidates:
        if not candidate:
            continue
        resolved = candidate if Path(candidate).is_file() else shutil.which(candidate)
        if resolved:
            return resolved
    raise RuntimeError("找不到 Google Chrome；请安装 Chrome 或设置 CHROME 环境变量指向可执行文件")


def render_master() -> Image.Image:
    """用 Chrome 无头模式把 app_icon.svg 渲染成 1024x1024 透明底主图。"""
    chrome = _chrome_path()
    with tempfile.TemporaryDirectory() as tmp:
        tmp_dir = Path(tmp)
        html = tmp_dir / "render.html"
        out = tmp_dir / "master.png"
        html.write_text(
            "<!doctype html><html><head><style>"
            "html,body{margin:0;padding:0;background:transparent}"
            f"img{{display:block;width:{MASTER_SIZE}px;height:{MASTER_SIZE}px}}"
            f'</style></head><body><img src="{SVG.as_uri()}"></body></html>',
            encoding="utf-8",
        )
        subprocess.run(
            [
                chrome,
                "--headless=new",
                "--disable-gpu",
                "--hide-scrollbars",
                "--force-device-scale-factor=1",
                "--default-background-color=00000000",
                f"--user-data-dir={tmp_dir / 'profile'}",
                f"--window-size={MASTER_SIZE},{MASTER_SIZE}",
                f"--screenshot={out}",
                html.as_uri(),
            ],
            check=True,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
        )
        return Image.open(out).convert("RGBA")


def render_size(master: Image.Image, size: int) -> Image.Image:
    return master.resize((size, size), Image.Resampling.LANCZOS)


def _png_bytes(im: Image.Image) -> bytes:
    buf = BytesIO()
    im.save(buf, format="PNG")
    return buf.getvalue()


def _bmp_dib(im: Image.Image) -> bytes:
    """32-bit BGRA XOR + 1-bit AND mask, the format rc.exe / Explorer expect."""
    im = im.convert("RGBA")
    width, height = im.size
    pixels = im.load()
    xor = bytearray()
    for y in range(height - 1, -1, -1):
        for x in range(width):
            red, green, blue, alpha = pixels[x, y]
            xor.extend((blue, green, red, alpha))
    mask_row = ((width + 31) // 32) * 4
    mask = bytearray()
    for y in range(height - 1, -1, -1):
        row = bytearray(mask_row)
        for x in range(width):
            if pixels[x, y][3] == 0:
                row[x // 8] |= 0x80 >> (x % 8)
        mask.extend(row)
    header = struct.pack(
        "<IIIHHIIIIII",
        40,
        width,
        height * 2,
        1,
        32,
        0,
        len(xor) + len(mask),
        0,
        0,
        0,
        0,
    )
    return header + bytes(xor) + bytes(mask)


def save_ico(path: Path, images: list[Image.Image]) -> None:
    """手写 ICO：<256 用 BMP DIB，256 用 PNG，避免 Win32 资源编译丢掉文件图标。"""
    images = sorted(images, key=lambda im: im.width)
    entries: list[bytes] = []
    for im in images:
        if im.width >= 256:
            entries.append(_png_bytes(im))
        else:
            entries.append(_bmp_dib(im))
    count = len(images)
    offset = 6 + 16 * count
    header = struct.pack("<HHH", 0, 1, count)
    dir_entries = []
    blobs = []
    for im, data in zip(images, entries):
        w = 0 if im.width >= 256 else im.width
        h = 0 if im.height >= 256 else im.height
        dir_entries.append(struct.pack("<BBBBHHII", w, h, 0, 0, 1, 32, len(data), offset))
        blobs.append(data)
        offset += len(data)
    path.write_bytes(header + b"".join(dir_entries) + b"".join(blobs))


def rebuild_from_pngs() -> None:
    images: list[Image.Image] = []
    for size in ICO_SIZES:
        path = ASSETS / f"app_icon_{size}.png"
        images.append(Image.open(path).convert("RGBA"))
    save_ico(ASSETS / "app_icon.ico", images)
    _print_ico_summary()


def _print_ico_summary() -> None:
    raw = (ASSETS / "app_icon.ico").read_bytes()
    count = struct.unpack_from("<H", raw, 4)[0]
    sizes = []
    kinds = []
    for i in range(count):
        w, h = raw[6 + i * 16], raw[7 + i * 16]
        size, offset = struct.unpack_from("<II", raw, 6 + i * 16 + 8)
        blob = raw[offset : offset + size]
        kind = "PNG" if blob[:8] == b"\x89PNG\r\n\x1a\n" else "BMP"
        sizes.append((256 if w == 0 else w, 256 if h == 0 else h))
        kinds.append(kind)
    print("generated", ASSETS / "app_icon.ico")
    print("entries=", count, "sizes=", sizes, "kinds=", kinds)
    print("file_bytes=", len(raw))


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--from-png", action="store_true", help="rebuild ICO from existing PNG sizes")
    args = parser.parse_args()
    if args.from_png:
        rebuild_from_pngs()
        return

    master = render_master()
    rendered: dict[int, Image.Image] = {}
    for s in SIZES:
        im = render_size(master, s)
        rendered[s] = im
        im.save(ASSETS / f"app_icon_{s}.png")

    rendered[512].save(ASSETS / "app_icon.png")
    save_ico(ASSETS / "app_icon.ico", [rendered[s] for s in ICO_SIZES])
    _print_ico_summary()


if __name__ == "__main__":
    main()
