#!/usr/bin/env python3
"""Cursor 余量 · 用量明细 Web 原型服务（只用 Python 标准库）。

两种运行方式：
  1. 本地演示（读取快照文件，不需要登录）：
     python3 server.py --snapshot ../.cache/snapshot.local.json
  2. 线上只读代理（账号与数据都从云同步服务同步而来）：
     python3 server.py --sync-url http://127.0.0.1:8010 --secure-cookie

线上模式下，浏览器用「Cursor 余量」云同步账号（邮箱 + 密码）登录，本服务把登录换成
访问令牌放进 HttpOnly Cookie，再用它向云同步服务读取 /v1/store 并立即清洗敏感字段
（账号 token、密码等不会下发到浏览器）。服务本身不保存密码，也不直接读数据库。
"""

from __future__ import annotations

import argparse
import json
import mimetypes
import os
import posixpath
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from http.cookies import SimpleCookie

COOKIE_NAME = "cr_web_token"
MAX_BODY = 64 * 1024

ACCOUNT_FIELDS = (
    "id",
    "label",
    "account_kind",
    "actual_cny",
    "membership_type",
    "channel",
    "billing_cycle_start",
    "billing_cycle_end",
    "temp_start_at",
    "temp_valid_days",
    "temp_valid_hours",
    "last_remaining",
)
SETTING_FIELDS = ("monthly_plan_usd", "usd_cny_rate", "actual_cny")
DOUBAO_USAGE_FIELDS = (
    "id",
    "timestamp_ms",
    "model",
    "title",
    "kind",
    "source_code",
    "source_name",
    "cost_text",
    "original_cost_text",
    "discount_text",
    "category",
)
EVENT_FIELDS = (
    "id",
    "timestamp_ms",
    "model",
    "kind",
    "user_email",
    "owning_user",
    "tokens",
    "input_tokens",
    "output_tokens",
    "cache_write_tokens",
    "cache_read_tokens",
    "charged_cents",
    "total_cents",
    "is_headless",
    "is_chargeable",
)


def utc_now_iso() -> str:
    return datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%f")[:-3] + "Z"


def pick(obj, fields):
    if not isinstance(obj, dict):
        return {}
    return {key: obj.get(key) for key in fields if key in obj}


def clean_events(rows):
    if not isinstance(rows, list):
        return []
    return [pick(row, EVENT_FIELDS) for row in rows if isinstance(row, dict)]


def clean_doubao_usage(rows):
    if not isinstance(rows, list):
        return []
    out = []
    for row in rows:
        if not isinstance(row, dict) or not row.get("account_id"):
            continue
        records = []
        raw_records = row.get("records")
        if isinstance(raw_records, list):
            for raw in raw_records:
                if not isinstance(raw, dict):
                    continue
                rec = pick(raw, DOUBAO_USAGE_FIELDS)
                if not rec.get("id") or not rec.get("timestamp_ms"):
                    continue
                records.append(rec)
        out.append(
            {
                "account_id": row.get("account_id"),
                "label": row.get("label") or "",
                "records": records,
            }
        )
    return out


def sanitize_snapshot(payload: dict, email: str, storage: str) -> dict:
    snap = payload.get("snapshot") if isinstance(payload, dict) else None
    if not isinstance(snap, dict):
        snap = {}
    accounts = [pick(a, ACCOUNT_FIELDS) for a in (snap.get("accounts") or []) if isinstance(a, dict)]
    accounts = [a for a in accounts if a.get("id")]
    usage = []
    for row in snap.get("usage") or []:
        if not isinstance(row, dict) or not row.get("account_id"):
            continue
        usage.append(
            {
                "account_id": row.get("account_id"),
                "events": clean_events(row.get("events")),
                "team_events": clean_events(row.get("team_events")),
            }
        )
    return {
        "revision": payload.get("revision", 0),
        "updated_at": payload.get("updated_at", ""),
        "fetched_at": utc_now_iso(),
        "active_account_id": snap.get("active_account_id", ""),
        "accounts": accounts,
        "settings": pick(snap.get("settings") or {}, SETTING_FIELDS),
        "usage": usage,
        "doubao_usage": clean_doubao_usage(snap.get("doubao_usage")),
        "email": email,
        "storage": storage,
    }


class ApiError(Exception):
    def __init__(self, status: int, detail: str):
        super().__init__(detail)
        self.status = status
        self.detail = detail


class Upstream:
    """云端同步服务（/v1/*）的最小客户端。"""

    def __init__(self, base_url: str):
        self.base_url = base_url.rstrip("/")

    def request(self, method: str, path: str, body=None, token: str = "") -> dict:
        url = self.base_url + path
        data = None
        headers = {"Accept": "application/json"}
        if body is not None:
            data = json.dumps(body, ensure_ascii=False).encode("utf-8")
            headers["Content-Type"] = "application/json"
        if token:
            headers["Authorization"] = "Bearer " + token
        req = urllib.request.Request(url, data=data, headers=headers, method=method)
        try:
            with urllib.request.urlopen(req, timeout=25) as resp:
                raw = resp.read()
                return json.loads(raw.decode("utf-8") or "{}")
        except urllib.error.HTTPError as exc:
            detail = "请求失败"
            try:
                parsed = json.loads(exc.read().decode("utf-8"))
                if isinstance(parsed, dict) and parsed.get("detail"):
                    detail = str(parsed["detail"])
            except Exception:
                pass
            raise ApiError(exc.code if exc.code in (400, 401, 403, 404, 409, 413) else 502, detail)
        except Exception:
            raise ApiError(502, "云端同步服务暂不可用")

    def login(self, email: str, password: str) -> dict:
        return self.request("POST", "/v1/auth/login", {"email": email, "password": password})

    def me(self, token: str) -> dict:
        return self.request("GET", "/v1/me", token=token)

    def store(self, token: str) -> dict:
        return self.request("GET", "/v1/store", token=token)


class Handler(BaseHTTPRequestHandler):
    server_version = "CursorRemainWeb/0.1"
    protocol_version = "HTTP/1.1"

    # 由 serve() 注入
    static_dir = ""
    mode = "proxy"
    upstream: Upstream | None = None
    snapshot_path = ""
    secure_cookie = False

    def log_message(self, fmt, *args):
        sys.stderr.write("[%s] %s\n" % (time.strftime("%H:%M:%S"), fmt % args))

    # ---------- helpers ----------

    def _send(self, status: int, body: bytes, content_type: str, extra_headers=None):
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Referrer-Policy", "no-referrer")
        if extra_headers:
            for key, value in extra_headers.items():
                self.send_header(key, value)
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)

    def _json(self, status: int, obj, extra_headers=None):
        body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
        headers = {"Cache-Control": "no-store"}
        if extra_headers:
            headers.update(extra_headers)
        self._send(status, body, "application/json; charset=utf-8", headers)

    def _error(self, status: int, detail: str):
        self._json(status, {"detail": detail})

    def _read_json(self) -> dict:
        try:
            length = int(self.headers.get("Content-Length") or 0)
        except ValueError:
            length = 0
        if length <= 0 or length > MAX_BODY:
            raise ApiError(400, "请求格式不正确")
        raw = self.rfile.read(length)
        try:
            data = json.loads(raw.decode("utf-8"))
        except Exception:
            raise ApiError(400, "请求格式不正确")
        if not isinstance(data, dict):
            raise ApiError(400, "请求格式不正确")
        return data

    def _token(self) -> str:
        auth = (self.headers.get("Authorization") or "").strip()
        if auth.lower().startswith("bearer "):
            return auth[7:].strip()
        raw = self.headers.get("Cookie") or ""
        cookie = SimpleCookie()
        try:
            cookie.load(raw)
        except Exception:
            return ""
        morsel = cookie.get(COOKIE_NAME)
        return morsel.value if morsel else ""

    def _cookie_header(self, value: str, max_age: int) -> str:
        parts = [f"{COOKIE_NAME}={value}", "Path=/", "HttpOnly", "SameSite=Lax", f"Max-Age={max_age}"]
        if self.secure_cookie:
            parts.append("Secure")
        return "; ".join(parts)

    # ---------- routes ----------

    def do_HEAD(self):
        self.do_GET()

    def do_GET(self):
        path = posixpath.normpath(urllib.parse.urlsplit(self.path).path)
        try:
            if path == "/api/health":
                self._json(200, {"ok": True, "mode": self.mode})
                return
            if path == "/api/me":
                self._handle_me()
                return
            if path == "/api/snapshot":
                self._handle_snapshot()
                return
            if path.startswith("/api/"):
                self._error(404, "接口不存在")
                return
            self._serve_static(path)
        except ApiError as exc:
            self._error(exc.status, exc.detail)
        except BrokenPipeError:
            pass

    def do_POST(self):
        path = posixpath.normpath(urllib.parse.urlsplit(self.path).path)
        try:
            if path == "/api/login":
                self._handle_login()
                return
            if path == "/api/logout":
                self._json(200, {"ok": True}, {"Set-Cookie": self._cookie_header("", 0)})
                return
            self._error(404, "接口不存在")
        except ApiError as exc:
            self._error(exc.status, exc.detail)
        except BrokenPipeError:
            pass

    def _load_local_snapshot(self) -> dict:
        if not self.snapshot_path:
            raise ApiError(500, "未配置本地快照文件")
        try:
            with open(self.snapshot_path, "r", encoding="utf-8") as fh:
                snap = json.load(fh)
        except FileNotFoundError:
            raise ApiError(503, "本地快照文件不存在，请先运行 build_local_snapshot.py")
        except Exception:
            raise ApiError(500, "本地快照文件无法读取")
        snap.setdefault("email", "本地演示")
        snap.setdefault("storage", "local")
        snap.setdefault("fetched_at", utc_now_iso())
        snap.setdefault("usage", [])
        snap.setdefault("accounts", [])
        snap.setdefault("settings", {})
        return snap

    def _handle_me(self):
        if self.mode == "local":
            self._json(200, {"email": "本地演示", "sync_storage": "local", "mode": "local"})
            return
        token = self._token()
        if not token:
            raise ApiError(401, "未登录")
        me = self.upstream.me(token)
        self._json(200, {"email": me.get("email", ""), "sync_storage": me.get("sync_storage", "server")})

    def _handle_snapshot(self):
        if self.mode == "local":
            self._json(200, self._load_local_snapshot())
            return
        token = self._token()
        if not token:
            raise ApiError(401, "未登录")
        me = self.upstream.me(token)
        email = me.get("email", "")
        storage = me.get("sync_storage", "server")
        payload = self.upstream.store(token)
        self._json(200, sanitize_snapshot(payload, email, storage))

    def _handle_login(self):
        if self.mode == "local":
            self._json(200, {"ok": True, "email": "本地演示"})
            return
        body = self._read_json()
        email = str(body.get("email") or "").strip().lower()
        password = str(body.get("password") or "")
        if not email or not password:
            raise ApiError(400, "请输入邮箱和密码")
        result = self.upstream.login(email, password)
        token = str(result.get("access_token") or "")
        if not token:
            raise ApiError(502, "登录响应异常")
        self._json(
            200,
            {"ok": True, "email": result.get("email", email)},
            {"Set-Cookie": self._cookie_header(token, 315360000)},
        )

    def _serve_static(self, path: str):
        if path in ("/", ""):
            path = "/index.html"
        rel = path.lstrip("/")
        if not rel or ".." in rel.split("/"):
            self._error(404, "Not Found")
            return
        full = os.path.join(self.static_dir, rel)
        if not os.path.isfile(full):
            self._error(404, "Not Found")
            return
        ctype, _ = mimetypes.guess_type(full)
        if not ctype:
            ctype = "application/octet-stream"
        if ctype.startswith("text/") or ctype in ("application/javascript", "application/json"):
            ctype += "; charset=utf-8"
        with open(full, "rb") as fh:
            body = fh.read()
        headers = {
            "Cache-Control": "no-cache",
            "X-Frame-Options": "DENY",
            "Content-Security-Policy": (
                "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; "
                "img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'self'"
            ),
        }
        self._send(200, body, ctype, headers)


def serve(args):
    Handler.static_dir = os.path.abspath(args.static)
    Handler.mode = "local" if args.snapshot else "proxy"
    Handler.snapshot_path = os.path.abspath(args.snapshot) if args.snapshot else ""
    Handler.secure_cookie = bool(args.secure_cookie)
    if Handler.mode == "proxy":
        Handler.upstream = Upstream(args.sync_url)
    else:
        Handler.upstream = None
    httpd = ThreadingHTTPServer((args.host, args.port), Handler)
    print(f"CursorRemain web listening on http://{args.host}:{args.port} mode={Handler.mode}", flush=True)
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        httpd.server_close()


def main():
    parser = argparse.ArgumentParser(description="CursorRemain 用量明细 Web 原型服务")
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=18090)
    parser.add_argument("--static", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "public"))
    parser.add_argument("--snapshot", default="", help="本地演示快照 JSON；不填则启用云同步代理模式")
    parser.add_argument("--sync-url", default="http://127.0.0.1:8010", help="云同步服务地址（代理模式）")
    parser.add_argument("--secure-cookie", action="store_true", help="线上 HTTPS 部署时给 Cookie 加 Secure")
    serve(parser.parse_args())


if __name__ == "__main__":
    main()