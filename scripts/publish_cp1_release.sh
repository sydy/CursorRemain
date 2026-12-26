#!/usr/bin/env bash
# 把 make_cp1_release_bundle.sh 生成的发布包上传到 CP-1 发版中心并设为当前版本。
# 用法: CP1_PUBLISH_TOKEN=rhpub_xxx scripts/publish_cp1_release.sh <CursorRemain-release-*.zip>
set -euo pipefail

BUNDLE="${1:-}"
if [[ -z "$BUNDLE" || ! -f "$BUNDLE" ]]; then
  echo "usage: CP1_PUBLISH_TOKEN=<token> $0 <CursorRemain-release-*.zip>" >&2
  exit 1
fi
TOKEN="${CP1_PUBLISH_TOKEN:-}"
if [[ -z "$TOKEN" ]]; then
  echo "error: 请设置 CP1_PUBLISH_TOKEN（发版中心面板里的发布令牌）" >&2
  exit 1
fi
URL="${CP1_RELEASE_PUBLISH_URL:-https://releasehub.harker.cn/api/apps/cursorremain/publish}"
echo "Publishing $(basename "$BUNDLE") -> $URL"
curl -fSsS -X POST "$URL" \
  -H "Authorization: Bearer $TOKEN" \
  -H "Content-Type: application/zip" \
  --data-binary "@$BUNDLE"
echo
