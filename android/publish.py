#!/usr/bin/env python3
"""余量计 Remain Android 正式版一键打包、发布到 remain.harker.cn 并验证。

用法（macOS 构建机）：
    export JAVA_HOME=/opt/homebrew/opt/openjdk
    python3 android/publish.py --notes "首个 Android 正式版" [--with-server]
"""
import argparse
import hashlib
import json
import os
import shlex
import subprocess
import sys
import tempfile
import time
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ANDROID_DIR = ROOT / "android"
REMOTE_HOST = os.environ.get("REMAIN_SSH_HOST", "root@81.70.23.233")
REMOTE_KEY = os.environ.get("REMAIN_SSH_KEY", str(Path.home() / ".ssh/keys/233key"))
REMOTE_ANDROID_DIR = "/opt/cursorremain-web/android"
REMOTE_WEB_DIR = "/opt/cursorremain-web"


def run(cmd, **kwargs):
    print("+", " ".join(str(c) for c in cmd), flush=True)
    subprocess.run(cmd, check=True, **kwargs)


def ssh(cmd_str):
    return subprocess.check_output(
        ["ssh", "-o", "BatchMode=yes", "-i", REMOTE_KEY, REMOTE_HOST, cmd_str],
        text=True,
    )


def scp_to_tmp(local: Path, remote_dir: str, name: str) -> str:
    remote_tmp = f"{remote_dir}/.{name}.uploading"
    run(["scp", "-q", "-i", REMOTE_KEY, str(local), f"{REMOTE_HOST}:{remote_tmp}"])
    return remote_tmp


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--notes", default="修复与体验优化。")
    parser.add_argument("--skip-build", action="store_true")
    parser.add_argument("--with-server", action="store_true", help="同时发布 web/server.py 与 public 前端文件并重启 cursorremain-web")
    args = parser.parse_args()

    env = dict(os.environ)
    env.setdefault("JAVA_HOME", "/opt/homebrew/opt/openjdk")
    env.setdefault("ANDROID_HOME", str(Path.home() / "android-sdk"))
    if not args.skip_build:
        run([str(ANDROID_DIR / "gradlew"), "testDebugUnitTest", "assembleRelease", "--console=plain"], cwd=ANDROID_DIR, env=env)

    props = {}
    for line in (ANDROID_DIR / "version.properties").read_text().splitlines():
        if "=" in line:
            k, v = line.split("=", 1)
            props[k.strip()] = v.strip()
    vcode, vname = int(props["VERSION_CODE"]), props["VERSION_NAME"]

    src_apk = ANDROID_DIR / "app/build/outputs/apk/release/app-release.apk"
    if not src_apk.is_file():
        raise SystemExit(f"找不到 release APK：{src_apk}")
    out_dir = ANDROID_DIR / "app/build/release-dist"
    out_dir.mkdir(parents=True, exist_ok=True)
    apk_name = f"Remain-v{vname}.apk"
    local_apk = out_dir / apk_name
    local_apk.write_bytes(src_apk.read_bytes())
    data = local_apk.read_bytes()
    sha = hashlib.sha256(data).hexdigest()

    manifest = {
        "versionCode": vcode,
        "versionName": vname,
        "notes": args.notes,
        "sha256": sha,
        "size": len(data),
        "apkUrl": f"/android/download/{apk_name}?v={sha[:12]}",
        "publishedAt": time.strftime("%Y-%m-%d %H:%M", time.gmtime(time.time() + 8 * 3600)),
    }
    local_manifest = out_dir / "manifest.json"
    local_manifest.write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")

    ssh(f"mkdir -p {REMOTE_ANDROID_DIR} && chmod 755 {REMOTE_ANDROID_DIR} /opt/cursorremain-web")

    if args.with_server:
        ts = time.strftime("%Y%m%d%H%M%S")
        ssh(f"cp {REMOTE_WEB_DIR}/server.py {REMOTE_WEB_DIR}/server.py.bak-{ts}")
        files = [
            (ROOT / "web/server.py", REMOTE_WEB_DIR),
            (ROOT / "web/public/index.html", f"{REMOTE_WEB_DIR}/public"),
            (ROOT / "web/public/style.css", f"{REMOTE_WEB_DIR}/public"),
            (ROOT / "web/public/android.html", f"{REMOTE_WEB_DIR}/public"),
            (ROOT / "web/public/android-page.js", f"{REMOTE_WEB_DIR}/public"),
            (ROOT / "web/public/app-icon.png", f"{REMOTE_WEB_DIR}/public"),
            (ROOT / "web/public/apple-touch-icon.png", f"{REMOTE_WEB_DIR}/public"),
        ]
        moved = []
        for local, rdir in files:
            tmp = scp_to_tmp(local, rdir, local.name)
            moved.append((tmp, f"{rdir}/{local.name}"))
        mv_cmd = " && ".join(f"mv {t} {d}" for t, d in moved)
        ssh(
            f"{mv_cmd} && chown root:root {REMOTE_WEB_DIR}/server.py {REMOTE_WEB_DIR}/public/* "
            f"&& chmod 644 {REMOTE_WEB_DIR}/server.py {REMOTE_WEB_DIR}/public/* && chmod 755 {REMOTE_WEB_DIR} {REMOTE_WEB_DIR}/public "
            f"&& systemctl restart cursorremain-web.service && sleep 2 && systemctl is-active cursorremain-web.service"
        )
        print("cursorremain-web restarted OK", flush=True)

    # Upload APK and manifest atomically (last step so update.json never points to missing APK)
    t_apk = scp_to_tmp(local_apk, REMOTE_ANDROID_DIR, apk_name)
    t_latest = f"{REMOTE_ANDROID_DIR}/.latest.apk.uploading"
    t_manifest = scp_to_tmp(local_manifest, REMOTE_ANDROID_DIR, "manifest.json")
    ssh(
        f"mv {t_apk} {REMOTE_ANDROID_DIR}/{apk_name} && cp {REMOTE_ANDROID_DIR}/{apk_name} {t_latest} && mv {t_latest} {REMOTE_ANDROID_DIR}/latest.apk && "
        f"mv {t_manifest} {REMOTE_ANDROID_DIR}/manifest.json && "
        f"chown -R root:root {REMOTE_ANDROID_DIR} && chmod 755 {REMOTE_ANDROID_DIR} && chmod 644 {REMOTE_ANDROID_DIR}/*"
    )

    # Public verification over HTTPS
    with urllib.request.urlopen("https://remain.harker.cn/api/android/update?current=0", timeout=20) as r:
        remote_manifest = json.loads(r.read().decode("utf-8"))
    assert remote_manifest["versionCode"] == vcode and remote_manifest["sha256"] == sha, remote_manifest
    print("Remote manifest OK:", remote_manifest["versionName"], remote_manifest["sha256"][:12], flush=True)

    apk_url = remote_manifest["apkUrl"]
    with urllib.request.urlopen(apk_url, timeout=60) as r:
        downloaded = r.read()
    assert hashlib.sha256(downloaded).hexdigest() == sha, "Downloaded APK SHA-256 mismatch!"
    print(f"Download verified: {apk_url} ({len(downloaded)} bytes, SHA-256 OK)", flush=True)
    print(f"Download page: https://remain.harker.cn/android.html")


if __name__ == "__main__":
    main()
