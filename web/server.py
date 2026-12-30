#!/usr/bin/env python3
"""余量计 Remain · 用量明细 Web 原型服务（只用 Python 标准库）。

两种运行方式：
  1. 本地演示（读取快照文件，不需要登录）：
     python3 server.py --snapshot ../.cache/snapshot.local.json
  2. 线上只读代理（账号与数据都从云同步服务同步而来）：
     python3 server.py --sync-url http://127.0.0.1:8010 --secure-cookie

线上模式下，浏览器用「余量计 Remain」云同步账号（邮箱 + 密码）登录，本服务把登录换成
访问令牌放进 HttpOnly Cookie，再用它向云同步服务读取 /v1/store 并立即清洗敏感字段
（账号 token、密码等不会下发到浏览器）。服务本身不保存密码，也不直接读数据库。
"""

from __future__ import annotations

import argparse
import copy
import hashlib
import json
import math
import mimetypes
import os
import posixpath
import re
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
    "last_error",
    "usage_updated_at",
)
SETTING_FIELDS = ("monthly_plan_usd", "usd_cny_rate", "actual_cny")
DOUBAO_QUOTA_FIELDS = (
    "id",
    "label",
    "membership_type",
    "last_remaining",
    "available_points",
    "quota_details",
    "usage_updated_at",
    "last_error",
)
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
    "timestamp_ms",
    "model",
    "kind",
    "user_email",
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


def clean_quota_details(raw) -> list[dict]:
    """清洗豆包积分来源明细，只下发网页列表需要的字段。"""
    if not isinstance(raw, list):
        return []

    def num(item, key):
        value = item.get(key)
        if isinstance(value, bool):
            return None
        if isinstance(value, (int, float)):
            return round(float(value), 2) if math.isfinite(float(value)) and value >= 0 else None
        if isinstance(value, str):
            try:
                parsed = float(value.replace(",", "").replace("，", "").strip())
            except ValueError:
                return None
            return round(parsed, 2) if math.isfinite(parsed) and parsed >= 0 else None
        return None

    out = []
    for item in raw:
        if not isinstance(item, dict):
            continue
        name = str(item.get("name") or "").strip()[:120]
        if not name:
            continue
        group = str(item.get("group") or "").strip()[:60]
        total = num(item, "total")
        used = num(item, "used")
        remaining = num(item, "remaining")
        if remaining is None and total is not None and used is not None:
            remaining = round(max(0.0, total - used), 2)
        percent = num(item, "used_percent")
        if percent is not None:
            percent = round(max(0.0, min(100.0, percent)), 1)
        elif total is not None and total > 0 and used is not None:
            percent = round(max(0.0, min(100.0, used / total * 100.0)), 1)
        end_time = item.get("end_time")
        if isinstance(end_time, bool):
            end_time = None
        elif isinstance(end_time, (int, float)):
            end_time = int(end_time) if end_time > 0 else None
        elif isinstance(end_time, str):
            try:
                parsed_end = int(end_time.strip())
                end_time = parsed_end if parsed_end > 0 else None
            except ValueError:
                end_time = None
        else:
            end_time = None
        try:
            category = max(0, min(99, int(item.get("category") or 0)))
        except (TypeError, ValueError):
            category = 0
        try:
            time_type = max(0, min(99, int(item.get("time_type") or 0)))
        except (TypeError, ValueError):
            time_type = 0
        out.append({
            "category": category,
            "group": group,
            "name": name,
            "total": total,
            "used": used,
            "remaining": remaining,
            "used_percent": percent,
            "end_time": end_time,
            "time_type": time_type,
        })
        if len(out) >= 200:
            break
    return out


def clean_doubao_accounts(rows) -> list[dict]:
    out = []
    if not isinstance(rows, list):
        return out
    for raw in rows:
        if not isinstance(raw, dict) or not raw.get("id"):
            continue
        acc = pick(raw, DOUBAO_QUOTA_FIELDS)
        acc["has_token"] = bool(str(raw.get("token") or "").strip()) or raw.get("has_token") is True or raw.get("has_token") == 1
        if isinstance(acc.get("last_error"), str):
            acc["last_error"] = acc["last_error"][:240]
        acc["quota_details"] = clean_quota_details(raw.get("quota_details"))
        out.append(acc)
    return out


def sanitize_snapshot(payload: dict, email: str, storage: str) -> dict:
    snap = payload.get("snapshot") if isinstance(payload, dict) else None
    if not isinstance(snap, dict):
        snap = {}
    accounts = []
    for raw_account in snap.get("accounts") or []:
        if not isinstance(raw_account, dict) or not raw_account.get("id"):
            continue
        acc = pick(raw_account, ACCOUNT_FIELDS)
        acc["has_token"] = bool(str(raw_account.get("token") or "").strip()) or bool(raw_account.get("has_token"))
        if isinstance(acc.get("last_error"), str):
            acc["last_error"] = acc["last_error"][:240]
        accounts.append(acc)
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
        "doubao_accounts": clean_doubao_accounts(snap.get("doubao_accounts")),
        "email": email,
        "storage": storage,
    }


def sanitize_bootstrap(payload: dict, email: str, storage: str) -> dict:
    """数据库模式的首屏元数据：不含 usage/doubao_usage 数组，只带账号/设置/下拉选项。"""
    base = sanitize_snapshot(payload, email, storage)
    base["usage"] = []
    base["doubao_usage"] = []
    base["db"] = True
    query_meta = payload.get("query_meta") if isinstance(payload, dict) else None
    base["query_meta"] = query_meta if isinstance(query_meta, dict) else {}
    return base


CURSOR_EVENT_OUT_FIELDS = EVENT_FIELDS + ("id", "allocated_cny", "_accountId", "_accountLabel")
DOUBAO_RECORD_OUT_FIELDS = DOUBAO_USAGE_FIELDS + (
    "points",
    "saved_points",
    "is_free",
    "_accountId",
    "_accountLabel",
)


def sanitize_cursor_query(data: dict) -> dict:
    data = data if isinstance(data, dict) else {}
    events = [pick(ev, CURSOR_EVENT_OUT_FIELDS) for ev in (data.get("events") or []) if isinstance(ev, dict)]
    out = {
        "revision": data.get("revision", 0),
        "updated_at": data.get("updated_at", ""),
        "page": data.get("page", 1),
        "page_size": data.get("page_size", 50),
        "total_pages": data.get("total_pages", 1),
        "total": data.get("total", 0),
        "has_user": bool(data.get("has_user")),
        "team_scope": bool(data.get("team_scope")),
        "model_names": [str(name) for name in (data.get("model_names") or []) if isinstance(name, str)],
        "report": data.get("report") if isinstance(data.get("report"), dict) else {},
        "events": events,
        "usage_charts": data.get("usage_charts") if isinstance(data.get("usage_charts"), dict) else {},
    }
    return out


def sanitize_doubao_query(data: dict) -> dict:
    data = data if isinstance(data, dict) else {}
    records = []
    for rec in data.get("records") or []:
        if not isinstance(rec, dict):
            continue
        item = pick(rec, DOUBAO_RECORD_OUT_FIELDS)
        if not item.get("id"):
            continue
        records.append(item)
    return {
        "revision": data.get("revision", 0),
        "updated_at": data.get("updated_at", ""),
        "page": data.get("page", 1),
        "page_size": data.get("page_size", 50),
        "total_pages": data.get("total_pages", 1),
        "total": data.get("total", 0),
        "model_names": [str(name) for name in (data.get("model_names") or []) if isinstance(name, str)],
        "report": data.get("report") if isinstance(data.get("report"), dict) else {},
        "records": records,
        "usage_charts": data.get("usage_charts") if isinstance(data.get("usage_charts"), dict) else {},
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
            raise ApiError(exc.code if 400 <= exc.code < 500 else 502, detail)
        except Exception:
            raise ApiError(502, "云端同步服务暂不可用")

    def login(self, email: str, password: str) -> dict:
        return self.request("POST", "/v1/auth/login", {"email": email, "password": password})

    def me(self, token: str) -> dict:
        return self.request("GET", "/v1/me", token=token)

    def store(self, token: str) -> dict:
        return self.request("GET", "/v1/store", token=token)

    def store_query(self, token: str, kind: str, params: dict | None = None) -> dict:
        suffix = ""
        if params:
            suffix = "?" + urllib.parse.urlencode({k: v for k, v in params.items() if v is not None and v != ""})
        return self.request("GET", f"/v1/store/query/{kind}{suffix}", token=token)

    def put_store(self, token: str, revision: int, snapshot: dict) -> dict:
        return self.request("PUT", "/v1/store", {"revision": revision, "snapshot": snapshot}, token=token)

    def register(self, email: str, password: str) -> dict:
        return self.request("POST", "/v1/auth/register", {"email": email, "password": password})

    def verify_email(self, email: str, code: str) -> dict:
        return self.request("POST", "/v1/auth/verify-email", {"email": email, "code": code})

    def resend_verification(self, email: str, password: str) -> dict:
        return self.request("POST", "/v1/auth/verification-email", {"email": email, "password": password})

    def request_password_reset(self, email: str) -> dict:
        return self.request("POST", "/v1/auth/password-reset/request", {"email": email})

    def confirm_password_reset(self, email: str, code: str, new_password: str) -> dict:
        return self.request("POST", "/v1/auth/password-reset/confirm", {"email": email, "code": code, "new_password": new_password})

    def change_password(self, token: str, old_password: str, new_password: str) -> dict:
        return self.request("POST", "/v1/auth/password", {"old_password": old_password, "new_password": new_password}, token=token)

    def delete_account(self, token: str, password: str) -> dict:
        return self.request("DELETE", "/v1/me", {"password": password}, token=token)


class Handler(BaseHTTPRequestHandler):
    server_version = "CursorRemainWeb/0.1"
    protocol_version = "HTTP/1.1"

    # 由 serve() 注入
    static_dir = ""
    mode = "proxy"
    upstream: Upstream | None = None
    snapshot_path = ""
    secure_cookie = False
    android_dir = ""
    local_snapshot = None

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
            if path == "/api/bootstrap":
                self._handle_bootstrap()
                return
            if path == "/api/android/update":
                self._handle_android_update()
                return
            if path.startswith("/android/download/"):
                self._serve_android_apk(path)
                return
            if path in ("/api/query/cursor", "/api/query/doubao", "/api/query/compare"):
                self._handle_store_query(path.rsplit("/", 1)[-1])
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
            if path == "/api/register":
                self._handle_auth_register()
                return
            if path == "/api/verify-email":
                self._handle_auth_verify_email()
                return
            if path == "/api/resend-verification":
                self._handle_auth_resend_verification()
                return
            if path == "/api/password-reset/request":
                self._handle_password_reset_request()
                return
            if path == "/api/password-reset/confirm":
                self._handle_password_reset_confirm()
                return
            if path == "/api/cloud/password":
                self._handle_cloud_password()
                return
            if path == "/api/cloud/logout":
                self._json(200, {"ok": True}, {"Set-Cookie": self._cookie_header("", 0)})
                return
            m = re.fullmatch(r"/api/accounts/([^/]+)/active", path)
            if m:
                self._handle_account_active(urllib.parse.unquote(m.group(1)))
                return
            self._error(404, "接口不存在")
        except ApiError as exc:
            self._error(exc.status, exc.detail)
        except BrokenPipeError:
            pass

    def do_PATCH(self):
        path = posixpath.normpath(urllib.parse.urlsplit(self.path).path)
        try:
            if path == "/api/settings":
                self._handle_patch_settings()
                return
            m = re.fullmatch(r"/api/accounts/([^/]+)", path)
            if m:
                self._handle_patch_account(urllib.parse.unquote(m.group(1)))
                return
            self._error(404, "接口不存在")
        except ApiError as exc:
            self._error(exc.status, exc.detail)
        except BrokenPipeError:
            pass

    def do_DELETE(self):
        path = posixpath.normpath(urllib.parse.urlsplit(self.path).path)
        try:
            if path == "/api/cloud/account":
                self._handle_cloud_delete()
                return
            m = re.fullmatch(r"/api/accounts/([^/]+)", path)
            if m:
                self._handle_delete_account(urllib.parse.unquote(m.group(1)))
                return
            self._error(404, "接口不存在")
        except ApiError as exc:
            self._error(exc.status, exc.detail)
        except BrokenPipeError:
            pass

    def _load_local_snapshot(self) -> dict:
        if Handler.local_snapshot is not None:
            return copy.deepcopy(Handler.local_snapshot)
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
        Handler.local_snapshot = copy.deepcopy(snap)
        return snap

    def _require_proxy(self):
        if self.mode == "local":
            raise ApiError(400, "本地演示模式不支持云账号操作")

    def _require_token(self) -> str:
        token = self._token()
        if not token:
            raise ApiError(401, "未登录")
        return token

    def _mutate_store(self, mutator):
        """在服务端读取最新原始快照（保留 token/password），就地修改后带 revision 写回。"""
        if self.mode == "local":
            snap = self._load_local_snapshot()
            mutator(snap)
            snap["updated_at"] = utc_now_iso()
            snap["revision"] = int(snap.get("revision") or 0) + 1
            Handler.local_snapshot = copy.deepcopy(snap)
            return sanitize_snapshot(
                {"revision": snap.get("revision", 0), "updated_at": snap.get("updated_at", ""), "snapshot": snap},
                "本地演示",
                "local",
            )
        token = self._require_token()
        me = self.upstream.me(token)
        email = me.get("email", "")
        storage = me.get("sync_storage", "server")
        for attempt in range(3):
            payload = self.upstream.store(token)
            revision = int(payload.get("revision") or 0)
            snap = copy.deepcopy(payload.get("snapshot") or {})
            mutator(snap)
            try:
                written = self.upstream.put_store(token, revision, snap)
                # 数据库模式下写接口也只回元数据（含最新下拉选项），避免每次改设置都回传整包明细
                try:
                    boot = self.upstream.store_query(token, "bootstrap")
                    return sanitize_bootstrap(boot, email, storage)
                except ApiError:
                    return sanitize_snapshot(written, email, storage)
            except ApiError as exc:
                if exc.status == 409 and attempt < 2:
                    time.sleep(0.08)
                    continue
                if exc.status == 409:
                    raise ApiError(409, "云端数据刚被其他设备更新，请重试")
                raise

    @staticmethod
    def _number(value, name: str, minimum: float, maximum: float) -> float:
        if isinstance(value, bool):
            raise ApiError(400, f"{name}格式不正确")
        try:
            number = float(value)
        except (TypeError, ValueError):
            raise ApiError(400, f"{name}格式不正确")
        if not math.isfinite(number) or number < minimum or number > maximum:
            raise ApiError(400, f"{name}超出允许范围")
        return number

    @staticmethod
    def _find_account(snap: dict, account_id: str):
        accounts = snap.get("accounts")
        if not isinstance(accounts, list):
            return -1, None
        for idx, acc in enumerate(accounts):
            if isinstance(acc, dict) and acc.get("id") == account_id:
                return idx, acc
        return -1, None

    # ---------- 账号/设置修改 ----------

    def _handle_patch_settings(self):
        body = self._read_json()
        changes = {}
        if "monthly_plan_usd" in body:
            changes["monthly_plan_usd"] = round(
                self._number(body.get("monthly_plan_usd"), "月费", 0.0, 10000.0), 2
            )
        if "usd_cny_rate" in body:
            changes["usd_cny_rate"] = round(
                self._number(body.get("usd_cny_rate"), "美元汇率", 0.1, 100.0), 4
            )
        if not changes:
            raise ApiError(400, "没有可保存的修改")

        def mutate(snap: dict):
            settings = snap.get("settings") if isinstance(snap.get("settings"), dict) else {}
            settings = copy.deepcopy(settings)
            stamps = settings.get("field_updated_at")
            stamps = copy.deepcopy(stamps) if isinstance(stamps, dict) else {}
            now = utc_now_iso()
            for key, value in changes.items():
                settings[key] = value
                stamps[key] = now
            settings["field_updated_at"] = stamps
            snap["settings"] = settings

        self._json(200, self._mutate_store(mutate))

    def _handle_patch_account(self, account_id: str):
        body = self._read_json()
        changes = {}
        if "label" in body:
            label = str(body.get("label") or "").strip()
            if not label:
                raise ApiError(400, "账号名称不能为空")
            if len(label) > 40:
                raise ApiError(400, "账号名称不能超过 40 个字")
            changes["label"] = label
        if "actual_cny" in body:
            changes["actual_cny"] = round(
                self._number(body.get("actual_cny"), "实际月费", 0.0, 10000000.0), 2
            )
        if not changes:
            raise ApiError(400, "没有可保存的修改")

        def mutate(snap: dict):
            idx, acc = self._find_account(snap, account_id)
            if idx < 0:
                raise ApiError(404, "账号不存在")
            acc = copy.deepcopy(acc)
            now = utc_now_iso()
            if "label" in changes:
                acc["label"] = changes["label"]
                acc["label_updated_at"] = now
            if "actual_cny" in changes:
                acc["actual_cny"] = changes["actual_cny"]
                # 实际月费随 sync_updated_at 合并，刷新后云端与客户端都会采用这次修改
                acc["sync_updated_at"] = now
            snap["accounts"][idx] = acc

        self._json(200, self._mutate_store(mutate))

    def _handle_account_active(self, account_id: str):
        def mutate(snap: dict):
            idx, _ = self._find_account(snap, account_id)
            if idx < 0:
                raise ApiError(404, "账号不存在")
            snap["active_account_id"] = account_id
            snap["active_account_updated_at"] = utc_now_iso()

        self._json(200, self._mutate_store(mutate))

    def _handle_delete_account(self, account_id: str):
        def mutate(snap: dict):
            idx, _ = self._find_account(snap, account_id)
            if idx < 0:
                raise ApiError(404, "账号不存在")
            now = utc_now_iso()
            accounts = [a for a in snap.get("accounts") or [] if isinstance(a, dict)]
            remaining = [a for a in accounts if a.get("id") != account_id]
            snap["accounts"] = remaining
            deleted = [d for d in (snap.get("deleted") or []) if isinstance(d, dict) and d.get("id") != account_id]
            deleted.append({"id": account_id, "deleted_at": now})
            snap["deleted"] = deleted
            usage = snap.get("usage")
            if isinstance(usage, list):
                snap["usage"] = [
                    row for row in usage
                    if not (isinstance(row, dict) and row.get("account_id") == account_id)
                ]
            if snap.get("active_account_id") == account_id:
                snap["active_account_id"] = remaining[0].get("id", "") if remaining else ""
                snap["active_account_updated_at"] = now

        self._json(200, self._mutate_store(mutate))

    # ---------- 云账号注册 / 验证 / 找回密码 / 改密 / 注销 ----------

    @staticmethod
    def _auth_ok(result, fallback: str = "操作成功") -> dict:
        if isinstance(result, dict):
            message = result.get("message") or fallback
            out = {"ok": True, "message": str(message)}
            if result.get("email"):
                out["email"] = str(result["email"])
            return out
        return {"ok": True, "message": fallback}

    def _handle_auth_register(self):
        self._require_proxy()
        body = self._read_json()
        email = str(body.get("email") or "").strip().lower()
        password = str(body.get("password") or "")
        if not email or not password:
            raise ApiError(400, "请输入邮箱和密码")
        result = self.upstream.register(email, password)
        self._json(200, self._auth_ok(result, "验证邮件已发送，请查收邮箱验证码"))

    def _handle_auth_verify_email(self):
        self._require_proxy()
        body = self._read_json()
        email = str(body.get("email") or "").strip().lower()
        code = str(body.get("code") or "").strip()
        if not email or not code:
            raise ApiError(400, "请输入邮箱和验证码")
        result = self.upstream.verify_email(email, code)
        self._json(200, self._auth_ok(result, "邮箱验证成功，请登录"))

    def _handle_auth_resend_verification(self):
        self._require_proxy()
        body = self._read_json()
        email = str(body.get("email") or "").strip().lower()
        password = str(body.get("password") or "")
        if not email or not password:
            raise ApiError(400, "请输入邮箱和密码")
        result = self.upstream.resend_verification(email, password)
        self._json(200, self._auth_ok(result, "如果账号需要验证，验证邮件将发送到该邮箱"))

    def _handle_password_reset_request(self):
        self._require_proxy()
        body = self._read_json()
        email = str(body.get("email") or "").strip().lower()
        if not email:
            raise ApiError(400, "请输入邮箱")
        result = self.upstream.request_password_reset(email)
        self._json(200, self._auth_ok(result, "如果该邮箱已注册并验证，密码重置邮件将发送到该邮箱"))

    def _handle_password_reset_confirm(self):
        self._require_proxy()
        body = self._read_json()
        email = str(body.get("email") or "").strip().lower()
        code = str(body.get("code") or "").strip()
        new_password = str(body.get("new_password") or "")
        if not email or not code or not new_password:
            raise ApiError(400, "请输入邮箱、验证码和新密码")
        result = self.upstream.confirm_password_reset(email, code, new_password)
        self._json(200, self._auth_ok(result, "密码已重置，请重新登录"))

    def _handle_cloud_password(self):
        self._require_proxy()
        token = self._require_token()
        body = self._read_json()
        old_password = str(body.get("old_password") or "")
        new_password = str(body.get("new_password") or "")
        if not old_password or not new_password:
            raise ApiError(400, "请输入原密码和新密码")
        result = self.upstream.change_password(token, old_password, new_password)
        headers = None
        new_token = str(result.get("access_token") or "") if isinstance(result, dict) else ""
        if new_token:
            headers = {"Set-Cookie": self._cookie_header(new_token, 315360000)}
        self._json(200, {"ok": True, "message": "登录密码已修改"}, headers)

    def _handle_cloud_delete(self):
        self._require_proxy()
        token = self._require_token()
        body = self._read_json()
        password = str(body.get("password") or "")
        if not password:
            raise ApiError(400, "请输入密码确认注销")
        self.upstream.delete_account(token, password)
        self._json(
            200,
            {"ok": True, "message": "云账号已注销"},
            {"Set-Cookie": self._cookie_header("", 0)},
        )

    def _handle_me(self):
        if self.mode == "local":
            self._json(200, {"email": "本地演示", "sync_storage": "local", "mode": "local"})
            return
        token = self._token()
        if not token:
            raise ApiError(401, "未登录")
        me = self.upstream.me(token)
        self._json(200, {"email": me.get("email", ""), "sync_storage": me.get("sync_storage", "server")})

    def _require_cloud_ready(self) -> tuple[str, str, str]:
        if self.mode == "local":
            raise ApiError(400, "本地演示模式不支持数据库查询")
        token = self._token()
        if not token:
            raise ApiError(401, "未登录")
        return token, "", ""

    def _handle_bootstrap(self):
        if self.mode == "local":
            raise ApiError(400, "本地演示模式不支持数据库查询")
        token = self._require_token()
        me = self.upstream.me(token)
        payload = self.upstream.store_query(token, "bootstrap")
        self._json(200, sanitize_bootstrap(payload, me.get("email", ""), me.get("sync_storage", "server")))

    def _handle_store_query(self, kind: str):
        if self.mode == "local":
            raise ApiError(400, "本地演示模式不支持数据库查询")
        token = self._require_token()
        raw_query = urllib.parse.urlsplit(self.path).query
        parsed = urllib.parse.parse_qs(raw_query, keep_blank_values=True)
        allowed = {
            "cursor": ("account_id", "scope", "kind", "category", "model", "cloud", "search", "start", "end", "sort", "dir", "page", "page_size"),
            "doubao": ("account_id", "type", "model", "search", "start", "end", "sort", "dir", "page", "page_size"),
            "compare": (),
        }.get(kind, ())
        params = {key: parsed[key][-1] for key in allowed if key in parsed}
        if kind == "compare":
            data = self.upstream.store_query(token, "compare")
            payload = {
                "revision": data.get("revision", 0),
                "updated_at": data.get("updated_at", ""),
                "report": data.get("report") if isinstance(data.get("report"), dict) else {},
            }
        elif kind == "cursor":
            payload = sanitize_cursor_query(self.upstream.store_query(token, "cursor", params))
        else:
            payload = sanitize_doubao_query(self.upstream.store_query(token, "doubao", params))
        self._json(200, payload)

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
        snapshot = sanitize_snapshot(payload, email, storage)
        etag_source = f"{email}|{snapshot.get('revision', 0)}|{snapshot.get('updated_at', '')}"
        etag = '"' + hashlib.sha256(etag_source.encode("utf-8")).hexdigest()[:20] + '"'
        headers = {"Cache-Control": "private, no-cache", "ETag": etag}
        inm = (self.headers.get("X-Snapshot-If-None-Match") or self.headers.get("If-None-Match") or "").strip()
        candidates = []
        for part in inm.split(","):
            token = part.strip()
            if token.startswith("W/"):
                token = token[2:].strip()
            if token:
                candidates.append(token)
        if "*" in candidates or etag in candidates:
            self._send(304, b"", "application/json; charset=utf-8", headers)
            return
        body = json.dumps(snapshot, ensure_ascii=False).encode("utf-8")
        self._send(200, body, "application/json; charset=utf-8", headers)

    def _android_dir_path(self) -> str:
        return self.android_dir or os.path.join(os.path.dirname(self.static_dir or "."), "android")

    def _handle_android_update(self):
        android_dir = self._android_dir_path()
        manifest_path = os.path.join(android_dir, "manifest.json")
        if not os.path.isfile(manifest_path):
            raise ApiError(404, "Android 客户端尚未发布")
        try:
            with open(manifest_path, "r", encoding="utf-8") as fh:
                data = json.load(fh)
        except Exception:
            raise ApiError(404, "Android 更新清单暂不可用")
        if not isinstance(data, dict) or not data.get("versionCode") or not data.get("apkUrl"):
            raise ApiError(404, "Android 更新清单格式无效")
        apk_url = str(data["apkUrl"])
        if apk_url.startswith("/"):
            host = (self.headers.get("Host") or "remain.harker.cn").split(":")[0]
            if not host.endswith("harker.cn"):
                host = "remain.harker.cn"
            data["apkUrl"] = f"https://{host}{apk_url}"
        data["serverTime"] = int(time.time())
        self._json(200, data, {"Cache-Control": "no-store"})

    def _serve_android_apk(self, path: str):
        raw_name = urllib.parse.unquote(path[len("/android/download/"):])
        safe_name = posixpath.basename(raw_name)
        android_dir = os.path.realpath(self._android_dir_path())
        target = os.path.realpath(os.path.join(android_dir, safe_name))
        if (
            not safe_name.endswith(".apk")
            or ".." in raw_name
            or "/" in raw_name
            or os.path.dirname(target) != android_dir
            or not os.path.isfile(target)
        ):
            raise ApiError(404, "安装包不存在")
        size = os.path.getsize(target)
        cache_control = "no-store"
        self.send_response(200)
        self.send_header("Content-Type", "application/vnd.android.package-archive")
        self.send_header("Content-Length", str(size))
        self.send_header("Content-Disposition", f'attachment; filename="{safe_name}"')
        self.send_header("Cache-Control", cache_control)
        self.send_header("X-Content-Type-Options", "nosniff")
        self.end_headers()
        if self.command == "HEAD":
            return
        try:
            with open(target, "rb") as fh:
                while True:
                    chunk = fh.read(65536)
                    if not chunk:
                        break
                    self.wfile.write(chunk)
        except (BrokenPipeError, ConnectionResetError):
            pass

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
    Handler.android_dir = os.path.abspath(getattr(args, "android_dir", "") or os.path.join(os.path.dirname(Handler.static_dir), "android"))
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
    parser.add_argument("--android-dir", default="", help="Android APK 与 manifest.json 目录，默认 static 同级 android/")
    parser.add_argument("--sync-url", default="http://127.0.0.1:8010", help="云同步服务地址（代理模式）")
    parser.add_argument("--secure-cookie", action="store_true", help="线上 HTTPS 部署时给 Cookie 加 Secure")
    serve(parser.parse_args())


if __name__ == "__main__":
    main()