#!/usr/bin/env bash
# Create the official v{VERSION} GitHub release on the first main build of
# that version, or attach this platform's assets when the other job created
# the same-SHA release first. Later main commits only update `latest`.
set -euo pipefail

if [[ -z "${GITHUB_SHA:-}" || -z "${GITHUB_REPOSITORY:-}" ]]; then
  echo "GITHUB_SHA and GITHUB_REPOSITORY are required" >&2
  exit 1
fi
if [[ "$#" -lt 1 ]]; then
  echo "usage: $0 <asset> [asset...]" >&2
  exit 1
fi

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
VERSION="$(tr -d '[:space:]' < "${ROOT}/VERSION")"
if [[ ! "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "Invalid VERSION: ${VERSION}" >&2
  exit 1
fi
TAG="v${VERSION}"
# 发版版本号 = 提交时间戳（北京时间），与安装包/客户端里的版本保持一致。
STAMP="$(TZ=Asia/Shanghai git log -1 --format=%cd --date=format:'%Y.%m.%d.%H%M' "${GITHUB_SHA}")"
SHORT_SHA="${GITHUB_SHA:0:7}"
SUBJECT="$(git -C "${ROOT}" log -1 --format=%s "${GITHUB_SHA}" | tr -d '\r')"
TIME_UTC="$(date -u +"%Y-%m-%d %H:%M UTC")"
SERVER_URL="${GITHUB_SERVER_URL:-https://github.com}"
RUN_URL="${SERVER_URL}/${GITHUB_REPOSITORY}/actions/runs/${GITHUB_RUN_ID}"
COMMIT_URL="${SERVER_URL}/${GITHUB_REPOSITORY}/commit/${GITHUB_SHA}"
NOTES_FILE="${GITHUB_WORKSPACE:-$ROOT}/official-release-notes.md"

# 把本平台包对应的提交号 + 发版时间戳写成小附件，跟着包一起挂到滚动 latest 上。
# Windows 与 macOS 会各自覆盖 latest 里的包，说明里的提交号只由 macOS 那次构建刷新；
# 客户端按这个附件校验，才不会把「包已更新、说明还写着旧提交」当成
# 「下载的安装包与发布版本不一致」把更新取消掉。
publish_platform_stamp() {
  local platform="" asset
  for asset in "$@"; do
    case "$asset" in
      *windows*) platform="windows" ;;
      *macos*) platform="macos" ;;
    esac
  done
  [[ -n "$platform" ]] || return 0
  printf '%s\n%s\n' "${GITHUB_SHA}" "${STAMP}" > "${platform}.sha"
  if gh release upload latest "${platform}.sha" --clobber; then
    echo "Published ${platform}.sha for ${SHORT_SHA}"
  else
    echo "Could not publish ${platform}.sha; rolling latest stays on the release notes SHA" >&2
  fi
}

publish_platform_stamp "$@"

same_sha_release() {
  local body
  body="$(gh release view "$TAG" --json body -q .body 2>/dev/null || true)"
  grep -Fq "${GITHUB_SHA}" <<<"${body}"
}

write_notes() {
  {
    printf '%s\n' "余量计 Remain **${VERSION}** 正式版。"
    printf '%s\n' ""
    printf '%s\n' "- **版本**: \`${STAMP}\`"
    printf '%s\n' "- **产品版本**: \`${VERSION}\`"
    printf '%s\n' "- **提交**: [\`${SHORT_SHA}\`](${COMMIT_URL}) \`${GITHUB_SHA}\`"
    printf '%s\n' "- **说明**: ${SUBJECT}"
    printf '%s\n' "- **打包时间**: ${TIME_UTC}"
    printf '%s\n' "- **构建**: [Actions run ${GITHUB_RUN_ID}](${RUN_URL})"
    printf '%s\n' ""
    printf '%s\n' "Windows 安装版与 zip 为自包含包，无需另装 .NET。自动更新在本机已有 .NET 8 Desktop Runtime 时会下载不含运行时的 \`CursorRemain-windows-light.zip\`；否则仍下自包含 zip。macOS 为 Swift \`.app\`。"
    printf '%s\n' "从浏览器下载的 macOS 包若提示「已损坏」，请双击 zip 内的「首次打开.command」，或执行 \`xattr -cr CursorRemain.app\`。"
  } > "${NOTES_FILE}"
}

upload_assets() {
  gh release upload "$TAG" "$@" --clobber
}

write_notes

if gh release view "$TAG" >/dev/null 2>&1; then
  if same_sha_release; then
    echo "Official ${TAG} already exists for ${SHORT_SHA}; attaching assets"
    upload_assets "$@"
    exit 0
  fi
  echo "Official ${TAG} already shipped; leaving it unchanged"
  exit 0
fi

if gh release create "$TAG" \
  --title "余量计 Remain ${VERSION}" \
  --notes-file "${NOTES_FILE}" \
  --latest \
  --target "${GITHUB_SHA}" \
  "$@"; then
  echo "Created official ${TAG} (${SHORT_SHA})"
  exit 0
fi

sleep 3
if same_sha_release; then
  echo "Official ${TAG} was created by the other job; attaching assets"
  upload_assets "$@"
  exit 0
fi

echo "Could not create or attach official ${TAG}" >&2
exit 1
