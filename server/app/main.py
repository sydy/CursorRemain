"""CursorRemain 云同步 API。明细可明文分行存放，加密信封仍可选。"""

from __future__ import annotations

import gzip
import json
import logging

from fastapi import FastAPI, HTTPException, Request
from fastapi.responses import JSONResponse, Response
from pydantic import BaseModel, Field

from . import settings
from .auth import (
    LIMITER,
    bearer_user,
    client_ip,
    create_access_token,
    create_user,
    create_email_code,
    consume_email_code,
    discard_email_code,
    delete_user,
    get_user,
    get_user_by_email,
    hash_password,
    issue_refresh,
    maybe_purge_refresh,
    now_iso,
    revoke_refresh,
    use_refresh,
    set_sync_storage,
    token_payload,
    validate_email,
    validate_password,
    verify_password,
)
from .db import get_conn, lock
from .mail import send_code
from .query import (
    query_bootstrap,
    query_compare,
    query_cursor,
    query_doubao,
)
from .store import (
    claim_collector_lease,
    ingest_details,
    read_collector_lease,
    read_snapshot,
    read_snapshot_json,
    release_collector_lease,
    write_snapshot,
)

logger = logging.getLogger(__name__)

SUPPORTED_FORMATS = {"cursortokentray.accounts.v1", "cursortokentray.sync.v2"}

app = FastAPI(title="CursorRemain Sync", version="1.0.0", docs_url=None, redoc_url=None)


class SyncBodyMiddleware:
    """限制同步请求体积，并在路由前解压 Content-Encoding: gzip 的请求体。"""

    LIMITS = {
        "/v1/sync": settings.MAX_SYNC_BODY_BYTES,
        "/v1/store": settings.MAX_STORE_BODY_BYTES,
        "/v1/store/ingest": settings.MAX_STORE_BODY_BYTES,
        "/v1/assistant/sync": settings.MAX_ASSISTANT_BODY_BYTES,
    }

    def __init__(self, app):
        self.app = app

    async def __call__(self, scope, receive, send):
        if scope.get("type") != "http":
            return await self.app(scope, receive, send)
        path = (scope.get("path") or "").rstrip("/")
        method = scope.get("method")
        gzip_allowed = method == "PUT" or (method == "POST" and path == "/v1/store/ingest")
        if not gzip_allowed or path not in self.LIMITS:
            return await self.app(scope, receive, send)
        limit = self.LIMITS[path]
        headers = {
            key.decode("latin-1").lower(): value.decode("latin-1")
            for key, value in scope.get("headers", [])
        }
        raw_length = headers.get("content-length")
        if raw_length:
            try:
                if int(raw_length) > limit:
                    return await JSONResponse(status_code=413, content={"detail": "同步数据过大"})(scope, receive, send)
            except ValueError:
                return await JSONResponse(status_code=400, content={"detail": "同步数据损坏"})(scope, receive, send)
        raw = bytearray()
        while True:
            message = await receive()
            if message.get("type") == "http.disconnect":
                return
            if message.get("type") != "http.request":
                continue
            raw.extend(message.get("body", b""))
            if len(raw) > limit:
                return await JSONResponse(status_code=413, content={"detail": "同步数据过大"})(scope, receive, send)
            if not message.get("more_body", False):
                break
        body = bytes(raw)
        encoding = headers.get("content-encoding", "").strip().lower()
        if encoding:
            if encoding != "gzip":
                return await JSONResponse(status_code=415, content={"detail": "不支持的请求压缩格式"})(scope, receive, send)
            try:
                body = gzip.decompress(body)
            except Exception:
                return await JSONResponse(status_code=400, content={"detail": "同步数据损坏"})(scope, receive, send)
            if len(body) > limit:
                return await JSONResponse(status_code=413, content={"detail": "同步数据过大"})(scope, receive, send)
        next_headers = [
            (key, value) for key, value in scope.get("headers", [])
            if key.lower() not in {b"content-encoding", b"content-length"}
        ]
        next_headers.append((b"content-length", str(len(body)).encode("latin-1")))
        scope = dict(scope)
        scope["headers"] = next_headers
        delivered = False

        async def replay_receive():
            nonlocal delivered
            if not delivered:
                delivered = True
                return {"type": "http.request", "body": body, "more_body": False}
            return await receive()

        await self.app(scope, replay_receive, send)


app.add_middleware(SyncBodyMiddleware)

class AuthBody(BaseModel):
    email: str = Field(min_length=3, max_length=254)
    password: str = Field(min_length=1, max_length=settings.PASSWORD_MAX)


class EmailCodeBody(BaseModel):
    email: str = Field(min_length=3, max_length=254)
    code: str = Field(min_length=6, max_length=6)


class EmailBody(BaseModel):
    email: str = Field(min_length=3, max_length=254)


class ResetPasswordBody(EmailCodeBody):
    new_password: str = Field(min_length=1, max_length=settings.PASSWORD_MAX)


class RefreshBody(BaseModel):
    refresh_token: str = Field(min_length=8, max_length=512)


class LogoutBody(BaseModel):
    refresh_token: str = Field(default="", max_length=512)


class SyncPutBody(BaseModel):
    revision: int = Field(ge=0)
    envelope: dict


class AssistantSyncPutBody(BaseModel):
    revision: int = Field(ge=0)
    envelope: dict


class PasswordConfirmBody(BaseModel):
    password: str = Field(min_length=1, max_length=settings.PASSWORD_MAX)


class ChangePasswordBody(BaseModel):
    old_password: str = Field(min_length=1, max_length=settings.PASSWORD_MAX)
    new_password: str = Field(min_length=1, max_length=settings.PASSWORD_MAX)
    revision: int = Field(default=0, ge=0)
    envelope: dict | None = None


@app.exception_handler(HTTPException)
async def http_error(_, exc: HTTPException):
    return JSONResponse(status_code=exc.status_code, content={"detail": exc.detail})


@app.get("/health")
def health():
    return {"ok": True}


@app.post("/v1/auth/register")
def register(body: AuthBody, request: Request):
    LIMITER.check(f"auth:{client_ip(request)}", settings.AUTH_RATE_PER_MIN)
    maybe_purge_refresh()
    email = validate_email(body.email)
    password = validate_password(body.password)
    user = create_user(email, password, email_verified=False)
    code = create_email_code(user["id"], "verify")
    try:
        send_code(user["email"], code, "verify")
    except Exception as exc:
        discard_email_code(user["id"], "verify")
        raise HTTPException(status_code=503, detail="无法发送验证邮件，请稍后重试") from None
    return {"ok": True, "message": "验证邮件已发送"}


@app.post("/v1/auth/verify-email")
def verify_email(body: EmailCodeBody, request: Request):
    LIMITER.check(f"auth:{client_ip(request)}", settings.AUTH_RATE_PER_MIN)
    user = consume_email_code(validate_email(body.email), "verify", body.code)
    if user is None:
        raise HTTPException(status_code=400, detail="验证码无效或已过期")
    return {"ok": True, "email": user["email"]}


@app.post("/v1/auth/verification-email")
def resend_verification(body: AuthBody, request: Request):
    LIMITER.check(f"auth:{client_ip(request)}", settings.AUTH_RATE_PER_MIN)
    email = validate_email(body.email)
    user = get_user_by_email(email)
    if user is not None and not int(user.get("email_verified", 1)) and verify_password(user["password_hash"], body.password):
        code = create_email_code(user["id"], "verify")
        try:
            send_code(user["email"], code, "verify")
        except Exception:
            discard_email_code(user["id"], "verify")
            logger.exception("verification email delivery failed")
    return {"ok": True, "message": "如果账号需要验证，验证邮件将发送到该邮箱"}


@app.post("/v1/auth/password-reset/request")
def request_password_reset(body: EmailBody, request: Request):
    LIMITER.check(f"auth:{client_ip(request)}", settings.AUTH_RATE_PER_MIN)
    email = validate_email(body.email)
    user = get_user_by_email(email)
    if user is not None and int(user.get("email_verified", 1)):
        code = create_email_code(user["id"], "reset")
        try:
            send_code(user["email"], code, "reset")
        except Exception:
            discard_email_code(user["id"], "reset")
            logger.exception("password reset email delivery failed")
    return {"ok": True, "message": "如果该邮箱已注册并验证，密码重置邮件将发送到该邮箱"}


@app.post("/v1/auth/password-reset/confirm")
def confirm_password_reset(body: ResetPasswordBody, request: Request):
    LIMITER.check(f"auth:{client_ip(request)}", settings.AUTH_RATE_PER_MIN)
    email = validate_email(body.email)
    new_password = validate_password(body.new_password)
    user = consume_email_code(email, "reset", body.code)
    if user is None or not int(user.get("email_verified", 1)):
        raise HTTPException(status_code=400, detail="验证码无效或已过期")
    with lock():
        conn = get_conn()
        conn.execute("UPDATE users SET password_hash = ? WHERE id = ?", (hash_password(new_password), user["id"]))
        conn.execute("UPDATE refresh_tokens SET revoked = 1 WHERE user_id = ?", (user["id"],))
        conn.commit()
    return {"ok": True, "message": "登录密码已重置；端到端加密口令不会随之重置"}


@app.post("/v1/auth/login")
def login(body: AuthBody, request: Request):
    LIMITER.check(f"auth:{client_ip(request)}", settings.AUTH_RATE_PER_MIN)
    maybe_purge_refresh()
    email = validate_email(body.email)
    password = validate_password(body.password)
    user = get_user_by_email(email)
    if user is None or not verify_password(user["password_hash"], password):
        raise HTTPException(status_code=401, detail="邮箱或密码不正确")
    if not int(user.get("email_verified", 1)):
        raise HTTPException(status_code=403, detail="请先验证邮箱；可在设置中重发验证邮件")
    return token_payload(user, issue_refresh(user["id"]))


@app.post("/v1/auth/refresh")
def refresh(body: RefreshBody, request: Request):
    LIMITER.check(f"auth:{client_ip(request)}", settings.AUTH_RATE_PER_MIN)
    maybe_purge_refresh()
    raw = body.refresh_token.strip()
    user_id = use_refresh(raw)
    user = get_user(user_id)
    if user is None:
        raise HTTPException(status_code=401, detail="登录已过期，请重新登录")
    return {
        "access_token": create_access_token(user["id"], user["email"]),
        # 原样返回同一个 refresh token：客户端重试、多个同步任务并发刷新都幂等。
        "refresh_token": raw,
        "expires_in": settings.ACCESS_MINUTES * 60,
        "refresh_expires_in": settings.REFRESH_DAYS * 86400,
    }


@app.post("/v1/auth/logout")
def logout(body: LogoutBody, request: Request):
    raw = (body.refresh_token or "").strip()
    if raw:
        revoke_refresh(raw)
    return {"ok": True}


@app.get("/v1/me")
def me(request: Request):
    user = bearer_user(request)
    return {"id": user["id"], "email": user["email"], "sync_storage": user.get("sync_storage") or "envelope"}


class StorageBody(BaseModel):
    mode: str = Field(min_length=1, max_length=16)


@app.put("/v1/me/storage")
def update_storage(body: StorageBody, request: Request):
    user = bearer_user(request)
    mode = set_sync_storage(user["id"], body.mode.strip().lower())
    return {"sync_storage": mode}


class StorePutBody(BaseModel):
    revision: int = Field(default=0, ge=0)
    snapshot: dict


class StoreIngestBody(BaseModel):
    device_id: str = Field(default="", max_length=128)
    device_name: str = Field(default="", max_length=128)
    usage: list[dict] = Field(default_factory=list)
    doubao_usage: list[dict] = Field(default_factory=list)


class CollectorClaimBody(BaseModel):
    device_id: str = Field(min_length=1, max_length=128)
    device_name: str = Field(default="", max_length=128)
    ttl_seconds: int = Field(default=180, ge=15, le=900)


class CollectorReleaseBody(BaseModel):
    device_id: str = Field(min_length=1, max_length=128)


def _store_lite(request: Request) -> bool:
    return request.headers.get("x-store-mode", "").strip().lower() == "lite" or request.query_params.get("lite") == "1"


@app.get("/v1/store")
def get_store(request: Request):
    user = bearer_user(request)
    LIMITER.check(f"sync:{user['id']}", settings.SYNC_RATE_PER_MIN)
    raw = read_snapshot_json(user["id"], lite=_store_lite(request))
    return Response(content=raw, media_type="application/json")


@app.put("/v1/store")
def put_store(body: StorePutBody, request: Request):
    user = bearer_user(request)
    LIMITER.check(f"sync:{user['id']}", settings.SYNC_RATE_PER_MIN)
    return write_snapshot(user["id"], body.revision, body.snapshot, lite=_store_lite(request))


@app.post("/v1/store/ingest")
def post_store_ingest(body: StoreIngestBody, request: Request):
    user = bearer_user(request)
    LIMITER.check(f"sync:{user['id']}", settings.SYNC_RATE_PER_MIN)
    return ingest_details(user["id"], body.device_id, body.device_name, body.usage, body.doubao_usage)


def _query_limit(user_id: str) -> None:
    LIMITER.check(f"query:{user_id}", max(120, settings.SYNC_RATE_PER_MIN * 4))


@app.get("/v1/store/query/bootstrap")
def get_store_query_bootstrap(request: Request):
    user = bearer_user(request)
    _query_limit(user["id"])
    return query_bootstrap(user["id"])


@app.get("/v1/store/query/cursor")
def get_store_query_cursor(request: Request):
    user = bearer_user(request)
    _query_limit(user["id"])
    return query_cursor(user["id"], dict(request.query_params))


@app.get("/v1/store/query/doubao")
def get_store_query_doubao(request: Request):
    user = bearer_user(request)
    _query_limit(user["id"])
    return query_doubao(user["id"], dict(request.query_params))


@app.get("/v1/store/query/compare")
def get_store_query_compare(request: Request):
    user = bearer_user(request)
    _query_limit(user["id"])
    return query_compare(user["id"])


@app.post("/v1/store/collector/claim")
def post_collector_claim(body: CollectorClaimBody, request: Request):
    user = bearer_user(request)
    LIMITER.check(f"sync:{user['id']}", settings.SYNC_RATE_PER_MIN)
    return claim_collector_lease(user["id"], body.device_id, body.device_name, body.ttl_seconds)


@app.post("/v1/store/collector/release")
def post_collector_release(body: CollectorReleaseBody, request: Request):
    user = bearer_user(request)
    LIMITER.check(f"sync:{user['id']}", settings.SYNC_RATE_PER_MIN)
    return release_collector_lease(user["id"], body.device_id)


@app.get("/v1/store/collector")
def get_collector(request: Request):
    user = bearer_user(request)
    LIMITER.check(f"sync:{user['id']}", settings.SYNC_RATE_PER_MIN)
    return read_collector_lease(user["id"])


@app.delete("/v1/me")
def delete_me(body: PasswordConfirmBody, request: Request):
    user = bearer_user(request)
    LIMITER.check(f"auth:{client_ip(request)}", settings.AUTH_RATE_PER_MIN)
    password = validate_password(body.password)
    if not verify_password(user["password_hash"], password):
        raise HTTPException(status_code=401, detail="密码不正确")
    delete_user(user["id"])
    return {"ok": True}


@app.post("/v1/auth/password")
def change_password(body: ChangePasswordBody, request: Request):
    user = bearer_user(request)
    LIMITER.check(f"auth:{client_ip(request)}", settings.AUTH_RATE_PER_MIN)
    old = validate_password(body.old_password)
    new = validate_password(body.new_password)
    if old == new:
        raise HTTPException(status_code=400, detail="新密码不能与当前密码相同")
    if not verify_password(user["password_hash"], old):
        raise HTTPException(status_code=401, detail="当前密码不正确")
    envelope = validate_envelope(body.envelope) if body.envelope is not None else None
    storage = str(user.get("sync_storage") or "envelope")
    stamp = now_iso()
    with lock():
        conn = get_conn()
        row = conn.execute(
            "SELECT revision FROM sync_blobs WHERE user_id = ?",
            (user["id"],),
        ).fetchone()
        current = int(row["revision"]) if row else 0
        if storage == "server" and envelope is None:
            # 使用云端明细存储（/v1/store）的账号没有需要重封的旧同步信封；
            # 旧版遗留的 sync_blobs 行保持原样，只更新登录密码并吊销会话。
            next_rev = current
        elif row is not None:
            if envelope is None:
                raise HTTPException(status_code=400, detail="请先用新密码重新加密同步数据")
            if body.revision != current:
                raise HTTPException(status_code=409, detail="同步冲突，请重试")
            next_rev = current + 1
            payload = json.dumps(envelope, ensure_ascii=False, separators=(",", ":"))
            conn.execute(
                "UPDATE sync_blobs SET revision = ?, envelope = ?, updated_at = ? WHERE user_id = ?",
                (next_rev, payload, stamp, user["id"]),
            )
        elif envelope is not None:
            if body.revision != current:
                raise HTTPException(status_code=409, detail="同步冲突，请重试")
            next_rev = current + 1
            payload = json.dumps(envelope, ensure_ascii=False, separators=(",", ":"))
            conn.execute(
                "INSERT INTO sync_blobs (user_id, revision, envelope, updated_at) VALUES (?, ?, ?, ?)",
                (user["id"], next_rev, payload, stamp),
            )
        else:
            next_rev = current
        conn.execute(
            "UPDATE users SET password_hash = ? WHERE id = ?",
            (hash_password(new), user["id"]),
        )
        conn.execute("UPDATE refresh_tokens SET revoked = 1 WHERE user_id = ?", (user["id"],))
        conn.commit()
    fresh = get_user(user["id"])
    if fresh is None:
        raise HTTPException(status_code=401, detail="请先登录云同步")
    tokens = token_payload(fresh, issue_refresh(fresh["id"]))
    tokens["revision"] = next_rev
    return tokens


@app.get("/v1/sync")
def get_sync(request: Request):
    user = bearer_user(request)
    LIMITER.check(f"sync:{user['id']}", settings.SYNC_RATE_PER_MIN)
    with lock():
        row = get_conn().execute(
            "SELECT revision, envelope, updated_at FROM sync_blobs WHERE user_id = ?",
            (user["id"],),
        ).fetchone()
    if row is None:
        return {"revision": 0, "updated_at": "", "envelope": None}
    try:
        envelope = json.loads(row["envelope"])
    except json.JSONDecodeError as exc:
        raise HTTPException(status_code=500, detail="云端同步数据损坏") from exc
    return {"revision": int(row["revision"]), "updated_at": row["updated_at"], "envelope": envelope}


@app.put("/v1/sync")
def put_sync(body: SyncPutBody, request: Request):
    user = bearer_user(request)
    LIMITER.check(f"sync:{user['id']}", settings.SYNC_RATE_PER_MIN)
    envelope = validate_envelope(body.envelope)
    stamp = now_iso()
    with lock():
        conn = get_conn()
        row = conn.execute(
            "SELECT revision FROM sync_blobs WHERE user_id = ?",
            (user["id"],),
        ).fetchone()
        current = int(row["revision"]) if row else 0
        if body.revision != current:
            raise HTTPException(status_code=409, detail="同步冲突，请重试")
        next_rev = current + 1
        payload = json.dumps(envelope, ensure_ascii=False, separators=(",", ":"))
        if row is None:
            conn.execute(
                "INSERT INTO sync_blobs (user_id, revision, envelope, updated_at) VALUES (?, ?, ?, ?)",
                (user["id"], next_rev, payload, stamp),
            )
        else:
            conn.execute(
                "UPDATE sync_blobs SET revision = ?, envelope = ?, updated_at = ? WHERE user_id = ?",
                (next_rev, payload, stamp, user["id"]),
            )
        conn.commit()
    return {"revision": next_rev, "updated_at": stamp}


ASSISTANT_FORMAT = "cursorrealassistant.sync.v1"
ASSISTANT_MIN_KDF_ITERATIONS = 100_000


def validate_assistant_envelope(envelope: dict) -> dict:
    """独立校验 cursor-real-assistant 的端到端加密信封（服务器不解密）。"""
    fmt = str(envelope.get("format") or "")
    if fmt != ASSISTANT_FORMAT:
        raise HTTPException(status_code=400, detail="不是 Gork Build 换号助手同步文件")
    if str(envelope.get("kdf") or "") != "pbkdf2-sha256":
        raise HTTPException(status_code=400, detail="不支持的同步文件密钥算法")
    for key in ("salt", "nonce", "ciphertext"):
        if not str(envelope.get(key) or "").strip():
            raise HTTPException(status_code=400, detail="同步文件损坏")
    try:
        iterations = int(envelope.get("iterations") or 0)
    except (TypeError, ValueError) as exc:
        raise HTTPException(status_code=400, detail="同步文件损坏") from exc
    if iterations < ASSISTANT_MIN_KDF_ITERATIONS:
        raise HTTPException(status_code=400, detail="KDF 迭代次数过低")
    if iterations > settings.MAX_KDF_ITERATIONS:
        raise HTTPException(status_code=400, detail="KDF 迭代次数过高")
    ciphertext = str(envelope["ciphertext"])
    if len(ciphertext) > settings.MAX_ASSISTANT_CIPHERTEXT_CHARS:
        raise HTTPException(status_code=413, detail="密文过长")
    compression = str(envelope.get("compression") or "").strip().lower()
    if compression and compression not in {"gzip"}:
        raise HTTPException(status_code=400, detail="不支持的同步压缩")
    out = {
        "format": fmt,
        "kdf": "pbkdf2-sha256",
        "iterations": iterations,
        "salt": str(envelope["salt"]),
        "nonce": str(envelope["nonce"]),
        "ciphertext": ciphertext,
    }
    if compression:
        out["compression"] = compression
    return out


@app.get("/v1/assistant/sync")
def get_assistant_sync(request: Request):
    """cursor-real-assistant 独立加密同步空间，与 CursorRemain 的 /v1/sync、/v1/store 互不影响。"""
    user = bearer_user(request)
    LIMITER.check(f"assistant-sync:{user['id']}", settings.SYNC_RATE_PER_MIN)
    with lock():
        row = get_conn().execute(
            "SELECT revision, envelope, updated_at FROM assistant_sync WHERE user_id = ?",
            (user["id"],),
        ).fetchone()
    if row is None:
        return {"revision": 0, "updated_at": "", "envelope": None}
    try:
        envelope = json.loads(row["envelope"])
    except json.JSONDecodeError as exc:
        raise HTTPException(status_code=500, detail="云端同步数据损坏") from exc
    return {"revision": int(row["revision"]), "updated_at": row["updated_at"], "envelope": envelope}


@app.put("/v1/assistant/sync")
def put_assistant_sync(body: AssistantSyncPutBody, request: Request):
    user = bearer_user(request)
    LIMITER.check(f"assistant-sync:{user['id']}", settings.SYNC_RATE_PER_MIN)
    envelope = validate_assistant_envelope(body.envelope)
    stamp = now_iso()
    with lock():
        conn = get_conn()
        row = conn.execute(
            "SELECT revision FROM assistant_sync WHERE user_id = ?",
            (user["id"],),
        ).fetchone()
        current = int(row["revision"]) if row else 0
        if body.revision != current:
            raise HTTPException(status_code=409, detail="同步冲突，请重试")
        next_rev = current + 1
        payload = json.dumps(envelope, ensure_ascii=False, separators=(",", ":"))
        if row is None:
            conn.execute(
                "INSERT INTO assistant_sync (user_id, revision, envelope, updated_at) VALUES (?, ?, ?, ?)",
                (user["id"], next_rev, payload, stamp),
            )
        else:
            conn.execute(
                "UPDATE assistant_sync SET revision = ?, envelope = ?, updated_at = ? WHERE user_id = ?",
                (next_rev, payload, stamp, user["id"]),
            )
        conn.commit()
    return {"ok": True, "revision": next_rev, "updated_at": stamp}


def validate_envelope(envelope: dict) -> dict:
    fmt = str(envelope.get("format") or "")
    if fmt not in SUPPORTED_FORMATS:
        raise HTTPException(status_code=400, detail="不是余量计 Remain 账号同步文件")
    if str(envelope.get("kdf") or "") != "pbkdf2-sha256":
        raise HTTPException(status_code=400, detail="不支持的同步文件密钥算法")
    for key in ("salt", "nonce", "ciphertext"):
        if not str(envelope.get(key) or "").strip():
            raise HTTPException(status_code=400, detail="同步文件损坏")
    try:
        iterations = int(envelope.get("iterations") or 0)
    except (TypeError, ValueError) as exc:
        raise HTTPException(status_code=400, detail="同步文件损坏") from exc
    if iterations < settings.MIN_KDF_ITERATIONS:
        raise HTTPException(status_code=400, detail="KDF 迭代次数过低")
    if iterations > settings.MAX_KDF_ITERATIONS:
        raise HTTPException(status_code=400, detail="KDF 迭代次数过高")
    ciphertext = str(envelope["ciphertext"])
    if len(ciphertext) > settings.MAX_CIPHERTEXT_CHARS:
        raise HTTPException(status_code=413, detail="密文过长")
    compression = str(envelope.get("compression") or "").strip().lower()
    if compression and compression not in {"gzip"}:
        raise HTTPException(status_code=400, detail="不支持的同步压缩")
    out = {
        "format": fmt,
        "kdf": "pbkdf2-sha256",
        "iterations": iterations,
        "salt": str(envelope["salt"]),
        "nonce": str(envelope["nonce"]),
        "ciphertext": ciphertext,
    }
    if compression:
        out["compression"] = compression
    return out
