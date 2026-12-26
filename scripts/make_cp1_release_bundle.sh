#!/usr/bin/env bash
# 把已打包的 CursorRemain macOS 产物打成 CP-1 发版中心可接受的外层发布包。
# 可选：通过 WINDOWS_RELEASE_DIR 提供 Windows 的 zip/exe 资产，一起放进同一个发布包。
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
APP="${APP_BUNDLE:-$ROOT/macos/dist/CursorRemain.app}"
RELEASE_DIR="${MACOS_RELEASE_DIR:-$ROOT/macos/dist/release}"
OUT_DIR="${OUT_DIR:-$ROOT/macos/dist/cp1}"
PLIST="$APP/Contents/Info.plist"

if [[ ! -f "$PLIST" || ! -d "$RELEASE_DIR" ]]; then
  echo "error: 找不到已打包的 macOS 产物，先运行 macos/scripts/package_app.sh" >&2
  exit 1
fi

BUILD_VERSION="$("/usr/libexec/PlistBuddy" -c 'Print :BuildVersion' "$PLIST" 2>/dev/null | tr -d '[:space:]' || true)"
if [[ -z "$BUILD_VERSION" ]]; then
  BUILD_VERSION="$(TZ=Asia/Shanghai git -C "$ROOT" log -1 --format=%cd --date=format:'%Y.%m.%d.%H%M')"
fi
if [[ ! "$BUILD_VERSION" =~ ^[0-9]{4}\.[0-9]{2}\.[0-9]{2}\.[0-9]{4}$ ]]; then
  echo "error: BuildVersion 格式异常: $BUILD_VERSION" >&2
  exit 1
fi
VERSION_CODE="${BUILD_VERSION//./}"
SHA="$("/usr/libexec/PlistBuddy" -c 'Print :GitCommit' "$PLIST" 2>/dev/null | tr -d '[:space:]' || true)"
if [[ -z "$SHA" ]]; then SHA="$(git -C "$ROOT" rev-parse HEAD)"; fi
PRODUCT_VERSION="$(tr -d '[:space:]' < "$ROOT/VERSION")"
COMMIT_SUBJECT="$(git -C "$ROOT" log -1 --format=%s "$SHA" 2>/dev/null || true)"
COMMIT_NOTES="$(git -C "$ROOT" log -1 --format=%B "$SHA" 2>/dev/null || true)"
PUBLISHED_AT="$(git -C "$ROOT" log -1 --format=%cI "$SHA" 2>/dev/null || true)"

STAGE="$(mktemp -d "${TMPDIR:-/tmp}/cursorremain-cp1.XXXXXX")"
trap 'rm -rf "$STAGE"' EXIT

# 与现有 GitHub Actions 保持一致：解压后能找到 CursorRemain.app 与首次打开.command。
ditto -c -k "$RELEASE_DIR" "$STAGE/CursorRemain-macos.zip"
printf '%s\n%s\n' "$SHA" "$BUILD_VERSION" > "$STAGE/macos.sha"

if [[ -n "${WINDOWS_RELEASE_DIR:-}" && -d "${WINDOWS_RELEASE_DIR}" ]]; then
  copied_windows=0
  for name in CursorRemain-windows.zip CursorRemain-windows-light.zip CursorRemain-windows-setup.exe; do
    if [[ -f "$WINDOWS_RELEASE_DIR/$name" ]]; then
      cp "$WINDOWS_RELEASE_DIR/$name" "$STAGE/$name"
      copied_windows=1
    fi
  done
  if [[ "$copied_windows" -eq 1 ]]; then
    WIN_SHA="${WINDOWS_COMMIT_SHA:-$SHA}"
    WIN_BUILD_VERSION="${WINDOWS_BUILD_VERSION:-$BUILD_VERSION}"
    if [[ ! "$WIN_BUILD_VERSION" =~ ^[0-9]{4}\.[0-9]{2}\.[0-9]{2}\.[0-9]{4}$ ]]; then
      echo "error: WINDOWS_BUILD_VERSION 格式异常: $WIN_BUILD_VERSION" >&2
      exit 1
    fi
    printf '%s\n%s\n' "$WIN_SHA" "$WIN_BUILD_VERSION" > "$STAGE/windows.sha"
  fi
fi

STAGE="$STAGE" VERSION_CODE="$VERSION_CODE" BUILD_VERSION="$BUILD_VERSION" \
PRODUCT_VERSION="$PRODUCT_VERSION" SHA="$SHA" COMMIT_SUBJECT="$COMMIT_SUBJECT" \
COMMIT_NOTES="$COMMIT_NOTES" PUBLISHED_AT="$PUBLISHED_AT" python3 - <<'PY'
import hashlib, json, os
from pathlib import Path

stage = Path(os.environ['STAGE'])
order = [
    'CursorRemain-macos.zip', 'macos.sha',
    'CursorRemain-windows.zip', 'CursorRemain-windows-light.zip',
    'CursorRemain-windows-setup.exe', 'windows.sha',
]
files = [p for p in stage.iterdir() if p.is_file() and p.name != 'release.json']
by_name = {p.name: p for p in files}
names = [n for n in order if n in by_name] + sorted(n for n in by_name if n not in order)
assets = []
for name in names:
    data = by_name[name].read_bytes()
    assets.append({'name': name, 'size': len(data), 'sha256': hashlib.sha256(data).hexdigest()})
notes = (os.environ.get('COMMIT_NOTES') or '').strip()
if len(notes) > 2000:
    notes = notes[:2000].rstrip()
meta = {
    'versionCode': int(os.environ['VERSION_CODE']),
    'versionName': os.environ['BUILD_VERSION'],
    'productVersion': os.environ['PRODUCT_VERSION'],
    'commitSha': os.environ['SHA'],
    'commitSubject': (os.environ.get('COMMIT_SUBJECT') or '').strip()[:300],
    'notes': notes,
    'publishedAt': os.environ.get('PUBLISHED_AT') or '',
    'assets': assets,
}
(stage / 'release.json').write_text(json.dumps(meta, ensure_ascii=False, indent=2) + '\n')
print('bundle metadata:', meta['versionName'], meta['productVersion'], 'assets=', len(assets))
PY

mkdir -p "$OUT_DIR"
OUT_ZIP="$OUT_DIR/CursorRemain-release-${BUILD_VERSION}.zip"
rm -f "$OUT_ZIP"
( cd "$STAGE" && zip -q -X -r "$OUT_ZIP" . )
echo "Built $OUT_ZIP"
shasum -a 256 "$OUT_ZIP" | awk '{print "sha256 " $1}'
ls -lh "$OUT_ZIP" | awk '{print "size " $5}'
