#!/bin/bash
# 本机 Swift 工具链包装（只有 Command Line Tools 的 Mac 也可复现构建）。
#
# 背景：
# 1. CLT 27.x 默认 SDK 的 SwiftUI 依赖未随 CLT 分发的 SwiftUIMacros 插件，
#    @State 等声明会被当成普通属性导致 UsageChartView 一类代码编译失败；
#    本机同时装有 MacOSX26.x.sdk 时固定使用它（SwiftUI 仍是普通属性包装器）。
# 2. CLT 自带的 PackageDescription.swiftinterface 与 libPackageDescription
#    存在 SwiftVersion/SwiftLanguageMode 重载冲突，SwiftPM 解析 Package.swift
#    时会链接失败；这里复制一份到缓存目录并修正接口，再让清单编译优先使用它。
#
# 用法：
#   ./scripts/swift-local.sh build [swift build 参数...]
#   ./scripts/swift-local.sh run CursorRemain
#   ./scripts/swift-local.sh test
#
# 装有完整 Xcode 的机器（存在 XCTest.framework）会直接透传给系统 swift。
set -euo pipefail

SWIFT_BIN="${SWIFT_BIN:-/usr/bin/swift}"
CLT="/Library/Developer/CommandLineTools"
DEV_DIR="$(xcode-select -p 2>/dev/null || true)"

if [[ -d "$DEV_DIR/Platforms/MacOSX.platform/Developer/Library/Frameworks/XCTest.framework" ]] \
  || [[ -d "/Applications/Xcode.app/Contents/Developer/Platforms/MacOSX.platform/Developer/Library/Frameworks/XCTest.framework" ]]; then
  exec "$SWIFT_BIN" "$@"
fi

# 选本机最新的 26.x SDK（存在时）；没有则退回系统默认 SDK。
SDK=""
if compgen -G "$CLT/SDKs/MacOSX26.*.sdk" >/dev/null; then
  SDK="$(ls -d "$CLT"/SDKs/MacOSX26.*.sdk | sort -V | tail -1)"
fi

CACHE="${CURSORREMAIN_SWIFT_CACHE:-$HOME/Library/Caches/CursorRemain/swift-local}"
MANIFEST_SRC="$CLT/usr/lib/swift/pm/ManifestAPI"
MANIFEST_DST="$CACHE/ManifestAPI"
SWIFTC="$CLT/usr/bin/swiftc"
mkdir -p "$CACHE"

# 1) 生成修正过的 ManifestAPI 缓存（PackageDescription.swiftinterface 重载冲突修复）。
if [[ ! -f "$MANIFEST_DST/.patched" ]] \
  || [[ "$MANIFEST_SRC/PackageDescription.swiftmodule/arm64-apple-macos.swiftinterface" -nt "$MANIFEST_DST/.patched" ]]; then
  rm -rf "$MANIFEST_DST"
  cp -R "$MANIFEST_SRC" "$MANIFEST_DST"
  python3 - "$MANIFEST_DST" <<'PY'
import pathlib
import sys

root = pathlib.Path(sys.argv[1])
changed = 0
for path in root.glob("PackageDescription.swiftmodule/*.swiftinterface"):
    text = path.read_text(encoding="utf-8")
    if "SwiftVersion" not in text:
        continue
    text = text.replace("PackageDescription::SwiftVersion", "PackageDescription::SwiftLanguageMode")
    text = text.replace("PackageDescription.SwiftVersion", "PackageDescription.SwiftLanguageMode")
    text = text.replace("public enum SwiftVersion {", "public enum SwiftLanguageMode {")
    text = text.replace(
        "public typealias SwiftVersion = PackageDescription::SwiftLanguageMode",
        "// patched: use canonical SwiftLanguageMode",
    )
    path.write_text(text, encoding="utf-8")
    changed += 1
if not changed:
    raise SystemExit("swift-local: 没有找到需要修补的 PackageDescription.swiftinterface")
PY
  touch "$MANIFEST_DST/.patched"
fi

# 2) swiftc 包装：仅清单编译（-package-description-version）追加 -I 指向修补后的 ManifestAPI。
CATALOG_WRAPPER="$CACHE/swiftc-wrapper"
cat > "$CATALOG_WRAPPER" <<EOF2
#!/bin/bash
for a in "\$@"; do
  if [[ "\$a" == "-package-description-version" ]]; then
    exec "$SWIFTC" -I "$MANIFEST_DST" "\$@"
  fi
done
exec "$SWIFTC" "\$@"
EOF2
chmod +x "$CATALOG_WRAPPER"

export SWIFT_EXEC="$CATALOG_WRAPPER"

cmd="${1:-}"
if [[ "$cmd" == "test" ]] && [[ ! -e "/Applications/Xcode.app/Contents/Developer/Platforms/MacOSX.platform/Developer/Library/Frameworks/XCTest.framework" ]]; then
  echo "提示: 当前仅有 Command Line Tools，不包含 XCTest 框架与 /usr/bin/xctest；swift test 只能完成模块编译，无法链接/运行测试。完整测试请在装有 Xcode 的机器或 GitHub Actions 的 macOS runner 上运行。" >&2
  if [[ -z "$SDK" ]]; then
    exec "$SWIFT_BIN" "$@"
  fi
  exec "$SWIFT_BIN" test --sdk "$SDK" "${@:2}"
fi

case "$cmd" in
  build|run|test)
    if [[ -n "$SDK" ]]; then
      exec "$SWIFT_BIN" "$cmd" --sdk "$SDK" "${@:2}"
    fi
    exec "$SWIFT_BIN" "$@"
    ;;
  *)
    exec "$SWIFT_BIN" "$@"
    ;;
esac
