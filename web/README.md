# Cursor 余量 · 用量明细 Web 版

把桌面端「用量报表」里的**查看明细**搬到 Web 页面里管理：Cursor 与豆包两个页签、筛选条件持久化、KPI、模型汇总、每日使用走势、明细表和导出 CSV。
只读，Cursor 计算口径与 Rust `core`（`build_report` / `cny_by_id` / `usage_events_csv_full`）对齐；豆包按明细的 `cost_text` 汇总消耗积分，免费记录按原价统计节省积分；另按统一参考口径估算豆包对话 Token 用量（见下文，非真实 Token 数据）。同步与账号管理仍在桌面端。

线上地址：<https://remain.harker.cn>（独立二级域名，不与其它服务共用）

## 目录

```
web/
├── public/
│   ├── index.html     页面骨架（登录页 + 主视图）
│   ├── theme.js       主题初始化：默认亮色，支持暗色与跟随系统
│   ├── style.css      亮/暗色模板与响应式样式
│   ├── report.js      纯函数：报表聚合 / 人民币分摊 / 格式化 / CSV（浏览器与 Node 共用）
│   └── app.js         页面逻辑：登录、日期范围选择、筛选、排序、模型下钻、导出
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

本地模式下免登录，右上角显示「本地演示」。加 `--port 18090` 可改端口。

## 线上模式（只读代理）

```bash
python3 server.py --host 127.0.0.1 --port 18090 --sync-url http://127.0.0.1:8010 --secure-cookie
```

- 浏览器用「Cursor 余量」云同步账号（邮箱 + 密码）登录；`POST /api/login` 向云同步服务 `/v1/auth/login` 换取访问令牌，放进 `HttpOnly; Secure; SameSite=Lax` Cookie（`cr_web_token`），服务端不保存密码。
- `GET /api/snapshot` 用该令牌读取 `/v1/me` 与 `/v1/store`，只按白名单下发账号 / 设置 / 明细字段（账号 token、密码等不会下发），`Cache-Control: no-store`。
- 只支持云同步的「服务器保存明细」模式；端到端信封模式会提示到桌面端切换。
- 其它接口：`GET /api/health`、`GET /api/me`、`POST /api/logout`。
- 也接受 `Authorization: Bearer <token>`（用于接口排查与自动测试）。
- 云同步快照随桌面端同步（客户端最多上传近 120 天明细），因此 Web 上能看到的时间范围以快照为准。
- 筛选条件、搜索、排序、当前页签和走势指标保存在浏览器 `localStorage`（文件/受限环境下用 `window.name` 兜底）；首次打开与点「重置」默认东八区当前自然月。
- 日期筛选使用自绘日期范围选择器：快捷预设（今天、昨天、近 7/30/90 天、本月、上月、今年、全部时间）、双月日历、年月下拉跳转、起止点选/反序自动交换、单日选择、悬停预览区间、键盘方向键与 Esc 关闭；移动端转为底部抽屉。当前条件以 chips 展示，除默认当前月外均可单项移除；「已筛选 N 项」只统计非默认条件。
- 页签栏右侧可切换外观模板：默认「亮色」，可切换「暗色」或「自动（跟随系统）」；选择保存在 `localStorage` 的 `cursorremain.theme.v1`，加载样式前由 `theme.js` 写入 `data-theme`，首屏不闪烁。

### 与桌面端口径对齐

`public/report.js` 已按 `core/src/events.rs` 逐项移植并做过对照验证（同一份本地快照、同一 `now_ms`）：

- 请求数 2,631、Token 2,248,329,886、费用 $1287.70、模型 19 个、Top 模型 `grok-4.7-high`（1,830,664,051 Token / $1125.16）与 Rust `build_report` 完全一致；
- 实付分摊总额 ¥14.034507716049387（Rust）vs ¥14.034507716049383（JS），仅浮点末位差异；
- CSV 表头 `日期(本地时间),用户,类型,模型,Token,费用,实付,折扣,云端Agent`（多账号时前缀 `账号,`），UTF-8 BOM + CRLF；
- 日期按固定东八区展示；`free` 实付显示 `—`、明细费用显示 `免费`，模型表实付/折扣 `<= 0` 显示 `—`。
- 豆包「≈ Token 用量（估）」为参考估算，不是真实 Token 数据：按标准套餐 `9,000 积分 ≈ ¥68` 折算单积分价值，再按参考模型 `Doubao-Seed-2.2-turbo`（输入 ¥3/百万 Token、输出 ¥15/百万 Token，输入:输出 = 4:1）的混合单价 `¥5.4/百万 Token` 折算，约 `1,399 Token/积分`；仅「对话」记录计入，图片生成、视频生成、免费记录不计入。该指标会出现在豆包 KPI、模型表、每日走势的「Token（估）」指标和导出 CSV 的「估算Token」列。

## 服务器部署（remain.harker.cn）

- 域名：Cloudflare DNS only `A remain.harker.cn → 81.70.23.233`
- 代码：`/opt/cursorremain-web/{server.py,public/}`（静态文件 644）
- 服务：`systemd` 单元 `cursorremain-web.service`，以 `nobody` 运行，监听 `127.0.0.1:18090`
- Nginx：`/www/server/panel/vhost/nginx/remain.harker.cn.conf`
  - 80 端口只保留 `/.well-known/acme-challenge/` 并 301 到 HTTPS
  - 443 端口反代到 `127.0.0.1:18090`，开启 HSTS、TLS1.2/1.3、gzip 代理压缩
- 证书：Let's Encrypt（certbot webroot `/www/wwwroot/remain.harker.cn`），ECS 私钥，到期 2027-03-26 自动续期
  - 续期部署脚本：`/etc/letsencrypt/renewal-hooks/deploy/remain-harker-cn.sh`（同步到 `/www/server/panel/vhost/cert/remain.harker.cn/` 并 reload Nginx）

### 更新原型

```bash
cd web
scp -i ~/.ssh/keys/233key server.py root@81.70.23.233:/opt/cursorremain-web/server.py
scp -i ~/.ssh/keys/233key public/* root@81.70.23.233:/opt/cursorremain-web/public/
ssh -i ~/.ssh/keys/233key root@81.70.23.233 \
  'chmod 644 /opt/cursorremain-web/public/* && systemctl restart cursorremain-web && curl -s http://127.0.0.1:18090/api/health'
```

### 排查

```bash
ssh -i ~/.ssh/keys/233key root@81.70.23.233 \
  'systemctl status cursorremain-web --no-pager; journalctl -u cursorremain-web -n 50 --no-pager; tail -n 30 /www/wwwlogs/remain.harker.cn.error.log'
```

## 下一步

1. 把同一套 `public/` 页面嵌入桌面端 WebView2 / WKWebView，由原生注入数据与能力（同步、打开账号设置等），复用一套界面。
2. 补按小时堆叠图、账号对比页签。
3. 服务端对 `/v1/store` 结果做短 TTL 缓存与 ETag，减少手机端每次刷新的等待。