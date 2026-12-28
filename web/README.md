# 余量计 Remain · 云端用量与账号管理（remain.harker.cn）

把桌面端原来的「用量报表 / 账号对比 / 额度总览 / 账号与成本设置」搬到 Web：Gork Build 与豆包两个页签、筛选条件持久化、KPI、模型汇总与模型堆叠走势（Gork Build 按日/按小时、豆包按日；实付/Token/次数切换、模型图例显隐、点柱条筛选单日）、明细表与 CSV 导出；账号对比与 CSV；额度总览；设置（成本参数、账号改名/实际月费/默认账号/移除）；云账号注册、邮箱验证、找回密码、改密与注销。豆包按 `cost_text` 汇总消耗积分、按记录原价统计节省积分，并按统一参考口径估算对话 Token 用量（非真实 Token 数据）；豆包 KPI 另有「剩余积分」块，直接展示桌面端从豆包「可用额度」接口（`quota_balance/detail`）同步的真实可用积分（多账号合计、随账号筛选切换）。桌面端已移除报表、对比、账号编辑、成本参数和完整云账号管理入口，只保留轻量浮窗、账号添加/切换与云端入口。

线上地址：<https://remain.harker.cn>（独立二级域名，不与其它服务共用）

## 目录

```
web/
├── public/
│   ├── index.html     页面骨架（登录/注册/找回密码 + 四页签 + 设置弹窗）
│   ├── theme.js       主题初始化：默认亮色，支持暗色与跟随系统
│   ├── style.css      亮/暗色模板与响应式样式
│   ├── report.js      纯函数：报表聚合 / 人民币分摊 / 格式化 / 对比 / CSV
│   └── app.js         页面逻辑：认证、筛选、图表、设置、云账号管理
├── server.py          服务端（Python 标准库，无第三方依赖）
├── build_local_snapshot.py  从本机桌面端数据生成演示快照
└── .cache/            本地演示快照（已 gitignore）
```

## 本地演示

```bash
cd web
python3 build_local_snapshot.py            # 读取本机 CursorRemain 数据 → .cache/snapshot.local.json
python3 server.py --snapshot .cache/snapshot.local.json
# 打开 http://127.0.0.1:18090
```

本地模式下免登录，右上角显示「本地演示」。加 `--port 18090` 可改端口；本地模式下设置/账号写入保存在内存态，便于 UI 测试。

## 线上模式（代理云同步服务）

```bash
python3 server.py --host 127.0.0.1 --port 18090 --sync-url http://127.0.0.1:8010 --secure-cookie
```

- 浏览器用「余量计 Remain」云同步账号（邮箱 + 密码）登录；`POST /api/login` 向云同步服务 `/v1/auth/login` 换取访问令牌，放进 `HttpOnly; Secure; SameSite=Lax` Cookie（`cr_web_token`），服务端不保存密码。
- 认证接口：`POST /api/register`、`POST /api/verify-email`、`POST /api/resend-verification`、`POST /api/password-reset/request`、`POST /api/password-reset/confirm`，均代理到云同步服务并透传业务错误。
- `GET /api/snapshot` 用 Cookie/`Authorization: Bearer` 读取 `/v1/me` 与 `/v1/store`，按白名单下发账号、设置、Gork Build 用量、豆包用量和 `doubao_accounts` 额度概要；Token、密码、Cookie 等敏感字段不会下发，`Cache-Control: no-store`。
- 数据库查询模式：`GET /api/bootstrap` 读取云端轻量元数据（账号、设置、额度、筛选可选项与记录数，不下发明细）；`GET /api/query/cursor`、`/api/query/doubao` 接收筛选、搜索、排序、分页参数（`page_size=0` 返回全量用于导出），`/api/query/compare` 返回账号对比；服务端从 SQLite 明细索引表查询并返回当前页、KPI、模型汇总、走势与分页信息，浏览器 IndexedDB 只缓存轻量 bootstrap。桌面端本地桥接与 `--snapshot` 本地演示仍走 `/api/snapshot` 整包快照。
- 云端写入：`PATCH /api/settings`（成本参数）、`PATCH /api/accounts/{id}`（改名/实际月费）、`POST /api/accounts/{id}/active`（默认账号）、`DELETE /api/accounts/{id}`（移除账号）；`POST /api/cloud/password`、`POST /api/cloud/logout`、`DELETE /api/cloud/account` 代理云账号管理。写入时读取最新快照后带 `revision` 做乐观锁更新，冲突自动重试。
- 只支持云同步的「服务器保存明细」模式；旧版端到端信封模式会提示到桌面端切换。
- 也接受 `Authorization: Bearer <token>`（用于接口排查与自动测试）。
- 云同步快照随桌面端同步（客户端最多上传近 120 天明细；同步服务支持 gzip 压缩请求体，快照按 4MB 明文预算裁剪），因此 Web 上能看到的时间范围以快照为准。
- 筛选条件、搜索、排序、当前页签和走势指标保存在浏览器 `localStorage`（文件/受限环境下用 `window.name` 兜底）；Gork Build 页首次打开与点「重置」默认「本额度周期」（按默认账号计费周期的起止日期；切到单个账号或点「查看该账号用量」时跟随该账号周期），豆包页默认东八区当前自然月。
- 日期筛选使用自绘日期范围选择器：Gork Build 快捷预设含「本额度周期」（今天、昨天、近 7/30/90 天、本月、上月、今年、全部时间），豆包页不含「本额度周期」；双月日历、年月下拉跳转、起止点选/反序自动交换、单日选择、悬停预览区间、键盘方向键与 Esc 关闭；移动端转为底部抽屉。当前条件以 chips 展示，除默认本额度周期/当前月外均可单项移除；「已筛选 N 项」只统计非默认条件。
- 页签栏右侧可切换外观模板：默认「亮色」，可切换「暗色」或「自动（跟随系统）」；选择保存在 `localStorage` 的 `cursorremain.theme.v1`，加载样式前由 `theme.js` 写入 `data-theme`，首屏不闪烁。

### 与桌面端口径对齐

`public/report.js` 已按 `core/src/events.rs` 逐项移植并做过对照验证（同一份本地快照、同一 `now_ms`）：

- 请求数 2,631、Token 2,248,329,886、费用 $1287.70、模型 19 个、Top 模型 `grok-4.7-high`（1,830,664,051 Token / $1125.16）与 Rust `build_report` 完全一致；
- 实付分摊总额 ¥14.034507716049387（Rust）vs ¥14.034507716049383（JS），仅浮点末位差异；
- CSV 表头 `日期(本地时间),用户,类型,模型,Token,费用,实付,折扣,云端Agent`（多账号时前缀 `账号,`），UTF-8 BOM + CRLF；
- 日期按固定东八区展示；`free` 实付显示 `—`、明细费用显示 `免费`，模型表实付/折扣 `<= 0` 显示 `—`；账号对比里无 Token 的账号不参与「最优单位」高亮，无请求/无 Token 的单价显示 `—`。
- 豆包「≈ Token 用量（估）」为参考估算，不是真实 Token 数据：按标准套餐 `9,000 积分 ≈ ¥68` 折算单积分价值，再按参考模型 `Doubao-Seed-2.2-turbo`（输入 ¥3/百万 Token、输出 ¥15/百万 Token，输入:输出 = 4:1）的混合单价 `¥5.4/百万 Token` 折算，约 `1,399 Token/积分`；仅「对话」记录计入，图片生成、视频生成、免费记录不计入。该指标会出现在豆包 KPI、模型表、每日走势的「Token（估）」指标和导出 CSV 的「估算Token」列。
- 豆包「剩余积分」为真实可用积分：桌面端刷新额度时同时请求豆包「可用额度」接口 `POST /alice/commerce/sale/subscription/quota_balance/detail/?aid=497858`（必须带 `?aid=497858`，否则返回 `data: null`），取 `data.total_remaining_amount` 写入 `doubao_accounts.available_points`，并随云端快照同步。Web 直接展示该值，不做估算；「全部账号」优先统计有明细记录的账号并合计，账号筛选时跟随所选账号，额度刷新异常或未同步到真实积分的账号会在副标题与悬停提示里标注，没有数据时显示 `—`。

## 服务器部署（remain.harker.cn）

- 域名：Cloudflare DNS only `A remain.harker.cn → 81.70.23.233`
- 代码：`/opt/cursorremain-web/{server.py,public/}`（目录 755、文件 644，属主 `root:root`；服务以 `nobody` 运行，权限不对会报 `Permission denied`）
- 服务：`systemd` 单元 `cursorremain-web.service`，监听 `127.0.0.1:18090`，参数 `--sync-url http://127.0.0.1:8010 --secure-cookie`
- 同步服务：CP-1 Docker `cursortokentray-sync`（`/opt/cursortokentray-sync`, `/data/sync.db`），包含 `sync_store_doubao_accounts` 表与 `doubao_accounts` 快照字段，以及明细索引表 `sync_detail_index` / `sync_cursor_events` / `sync_doubao_records`；每次快照写入或增量 ingest 会按 revision 重建该用户明细索引，首次查询旧数据时自动补建。
- Nginx：`/www/server/panel/vhost/nginx/remain.harker.cn.conf`
  - 80 端口只保留 `/.well-known/acme-challenge/` 并 301 到 HTTPS
  - 443 端口反代到 `127.0.0.1:18090`，开启 HSTS、TLS1.2/1.3、gzip 代理压缩
- 证书：Let's Encrypt（certbot webroot `/www/wwwroot/remain.harker.cn`），到期 2027-03-26 自动续期
  - 续期部署脚本：`/etc/letsencrypt/renewal-hooks/deploy/remain-harker-cn.sh`（同步到 `/www/server/panel/vhost/cert/remain.harker.cn/` 并 reload Nginx）

### 更新部署

```bash
cd web
python3 -m py_compile server.py
node --check public/app.js && node --check public/report.js
scp -i ~/.ssh/keys/233key server.py root@81.70.23.233:/opt/cursorremain-web/server.py
scp -i ~/.ssh/keys/233key public/* root@81.70.23.233:/opt/cursorremain-web/public/
ssh -i ~/.ssh/keys/233key root@81.70.23.233 \
  'chown -R root:root /opt/cursorremain-web && chmod 755 /opt/cursorremain-web /opt/cursorremain-web/public && chmod 644 /opt/cursorremain-web/server.py /opt/cursorremain-web/public/* && systemctl restart cursorremain-web && sleep 2 && systemctl is-active cursorremain-web && curl -s http://127.0.0.1:18090/api/health'
```

### 排查

```bash
ssh -i ~/.ssh/keys/233key root@81.70.23.233 \
  'systemctl status cursorremain-web --no-pager; journalctl -u cursorremain-web -n 50 --no-pager; tail -n 30 /www/wwwlogs/remain.harker.cn.error.log'
```

## 下一步

1. 视需要给云端写接口增加操作审计或按账号短 TTL 缓存，进一步减少移动端刷新等待。
2. 豆包估算 Token 采用参考单价，后续可允许在 Web 设置中自定义折算系数。
