#!/usr/bin/env python3
"""从本机 CursorRemain 数据目录生成 Web 原型用的快照 JSON（本地演示 / 截图验收）。

读取：
  <data-dir>/config.json                   账号、成本设置、当前账号
  <data-dir>/usage_events.<id>.jsonl       每个 Cursor 账号的明细
  <data-dir>/usage_events.<id>.team.jsonl  团队账号的「全员」明细（如有）

输出结构与云同步 /v1/store 清洗后的结构一致，但去掉 token、密码等敏感字段。
默认数据目录：
  macOS   ~/Library/Application Support/CursorRemain
  Windows %APPDATA%/CursorRemain
"""

from __future__ import annotations

import argparse
import json
import os
import sys
import time
from datetime import datetime, timezone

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
    "usage_updated_at",
    "last_error",
)
DOUBAO_QUOTA_FIELDS = (
    "id",
    "label",
    "membership_type",
    "last_remaining",
    "usage_updated_at",
    "last_error",
)


def default_data_dir() -> str:
    if sys.platform == "darwin":
        return os.path.expanduser("~/Library/Application Support/CursorRemain")
    if os.name == "nt":
        return os.path.join(os.environ.get("APPDATA", ""), "CursorRemain")
    return os.path.expanduser("~/.config/CursorRemain")


def load_jsonl(path: str) -> list[dict]:
    rows = []
    if not os.path.isfile(path):
        return rows
    with open(path, "r", encoding="utf-8") as fh:
        for line in fh:
            line = line.strip()
            if not line:
                continue
            try:
                item = json.loads(line)
            except json.JSONDecodeError:
                continue
            if isinstance(item, dict):
                rows.append({k: item.get(k) for k in EVENT_FIELDS if k in item})
    return rows


def load_doubao_usage(data_dir: str, acc_id: str) -> list[dict]:
    path = os.path.join(data_dir, f"doubao_usage.{acc_id}.json")
    if not os.path.isfile(path):
        return []
    try:
        with open(path, "r", encoding="utf-8") as fh:
            rows = json.load(fh)
    except Exception:
        return []
    if not isinstance(rows, list):
        return []
    out = []
    for row in rows:
        if not isinstance(row, dict):
            continue
        rec = {k: row.get(k) for k in DOUBAO_USAGE_FIELDS if k in row}
        if rec.get("id") and rec.get("timestamp_ms"):
            out.append(rec)
    return out


def build_snapshot(data_dir: str) -> dict:
    with open(os.path.join(data_dir, "config.json"), "r", encoding="utf-8") as fh:
        config = json.load(fh)
    accounts = []
    doubao_accounts = []
    usage = []
    doubao_usage = []
    for acc in config.get("accounts") or []:
        if not isinstance(acc, dict):
            continue
        acc_id = str(acc.get("id") or "")
        if acc_id.startswith("doubao_"):
            quota = {k: acc.get(k) for k in DOUBAO_QUOTA_FIELDS if k in acc}
            quota["has_token"] = bool(str(acc.get("token") or "").strip())
            doubao_accounts.append(quota)
            records = load_doubao_usage(data_dir, acc_id)
            if records:
                doubao_usage.append(
                    {
                        "account_id": acc_id,
                        "label": acc.get("label") or acc_id,
                        "records": records,
                    }
                )
            continue
        if not acc_id.startswith("user_"):
            continue
        row = {k: acc.get(k) for k in ACCOUNT_FIELDS if k in acc}
        row["has_token"] = bool(str(acc.get("token") or "").strip())
        accounts.append(row)
        base = os.path.join(data_dir, f"usage_events.{acc_id}")
        usage.append(
            {
                "account_id": acc_id,
                "events": load_jsonl(base + ".jsonl"),
                "team_events": load_jsonl(base + ".team.jsonl"),
            }
        )
    active = str(config.get("active_account_id") or "")
    if active not in {a.get("id") for a in accounts}:
        active = accounts[0]["id"] if accounts else ""
    settings = {k: config.get(k) for k in ("monthly_plan_usd", "usd_cny_rate", "actual_cny")}
    return {
        "revision": 0,
        "updated_at": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.000Z"),
        "fetched_at": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.000Z"),
        "active_account_id": active,
        "accounts": accounts,
        "settings": settings,
        "usage": usage,
        "doubao_usage": doubao_usage,
        "doubao_accounts": doubao_accounts,
        "email": "本地演示",
        "storage": "local",
    }


def main():
    parser = argparse.ArgumentParser(description="生成 CursorRemain Web 原型本地快照")
    parser.add_argument("--data-dir", default=default_data_dir())
    parser.add_argument("--out", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), ".cache", "snapshot.local.json"))
    args = parser.parse_args()
    snap = build_snapshot(args.data_dir)
    os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)
    with open(args.out, "w", encoding="utf-8") as fh:
        json.dump(snap, fh, ensure_ascii=False, separators=(",", ":"))
    total = sum(len(u["events"]) for u in snap["usage"])
    doubao_total = sum(len(u["records"]) for u in snap.get("doubao_usage", []))
    print(f"wrote {args.out}: {len(snap['accounts'])} accounts, {total} events, {doubao_total} doubao records, {os.path.getsize(args.out) / 1024:.0f} KB")


if __name__ == "__main__":
    main()