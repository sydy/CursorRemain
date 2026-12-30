# 余量计 Remain

轻量级多平台额度监控工具，常驻 Windows 系统托盘 / macOS 菜单栏，实时查看 Gork Build、豆包等平台的剩余额度与用量详情。


> Android 手机端：原生 App 已上线，下载页 <https://remain.harker.cn/android.html>；源码、签名与一键发布说明见 [android/README.md](android/README.md)。

## 特性

- **状态监控**：托盘/菜单栏显示用量进度环、剩余百分比或色点，悬浮卡片展示本周期消耗与耗尽预测。
- **多账号管理**：支持多账号独立监控与告警，一键将导入的会话写回 Gork Build 客户端完成切号。
- **便捷导入**：一键从本地 Gork Build 读取，亦支持浏览器 Cookie、直接粘贴 Token 或账号密码登录。
- **云端用量中心**：报表、账号对比、额度总览、豆包使用明细、成本参数、账号改名/默认账号和云账号管理统一在 [remain.harker.cn](https://remain.harker.cn/) 完成；桌面端只保留轻量额度卡片、账号添加/切换与云端入口。
- **提醒与自启**：多档额度阈值通知、耗尽风险预警、开机自启与静默自动更新。
- **悬浮额度条（macOS）**：贴屏幕左/右边缘的极简发丝线，Cursor 与豆包进度上下排列；点击展开简洁进度窗；支持透明度和「额度 / 次数」两种进度显示。
- **多端同步**：可选将账号、成本设置、Gork Build 与豆包用量同步到云端（支持服务器保存；旧版端到端加密信封仍兼容同步）。

## 下载安装

前往 [CP-1 发版中心下载页](https://cp-1.harker.cn/cursorremain/) 下载最新版本（原 [GitHub Releases](https://github.com/sydy/CursorRemain/releases/latest) 保留作备用）：

- **Windows** (10/11)：
  - **安装版**：`CursorRemain-windows-setup.exe`（推荐，内置运行时，支持原地自动更新）
  - **便携版**：`CursorRemain-windows.zip`（解压即用）
- **macOS** (13+)：
  - 下载 `CursorRemain-macos.zip`，解压后将 `CursorRemain.app` 拖入「应用程序」
  - 若打开时提示“已损坏”，在终端执行 `xattr -cr /Applications/CursorRemain.app` 即可

## 账号添加与管理

客户端的「设置 → 账号」只读展示账号与额度，保留「检查状态」「云端管理」「添加账号」入口；添加账号仍可在客户端完成：
1. **从 Gork Build 导入**（推荐）：自动读取本机已登录的桌面会话，后续可直接切号。
2. **浏览器导入**：支持 Safari / Firefox。
3. **手动添加**：支持直接粘贴 Token (`WorkosCursorSessionToken`) 或账号密码。

账号改名、实际月费/成本参数、默认账号切换、从云端移除账号等，统一在 [remain.harker.cn](https://remain.harker.cn/) 的「账号对比 / 额度总览 / 设置」里操作。云账号的注册、邮箱验证、找回密码、修改密码、注销账号也都在 Web 端完成；客户端设置页只保留登录态、立即同步和退出登录。

## 云端 Web 管理端（remain.harker.cn）

- **Gork Build 用量**：筛选条件持久化（刷新不丢，默认本额度周期）、日期范围选择器（支持本额度周期/本月等快捷预设）、KPI、模型消耗排行、按日/按小时模型堆叠走势（实付/Token/次数切换、模型图例显隐、点柱条筛选单日）、仅自己/全员范围、明细分页排序与 CSV 导出。
- **账号对比**：多账号周期窗口、日均持有、实付、请求数、Token、每百万 Token、每次请求、最优单位高亮与 CSV 导出。
- **额度总览**：Gork Build 与豆包账号的当前剩余额度、周期/到期信息、异常状态和最后更新时间一屏查看。
- **豆包使用明细**：消耗/节省积分、Token 参考估算、按日模型堆叠用量走势（消耗积分/Token（估）/使用次数切换、模型图例显隐、点柱条筛选单日）、模型消耗、记录筛选与 Token/请求趋势；豆包额度概要（会员类型、剩余百分比、更新时间）也会随快照同步到云端，Cookie 仍只保存在本机、不上传。
- **设置**：成本参数（月费、美元兑人民币）、Gork Build 账号改名/实际月费/设为默认/移除；支持云账号改密和注销。

## 豆包额度

除 Gork Build 账号外，也可以接入豆包 App（专业版）的会员额度：

1. **登录接入**：设置页「豆包账号 → 登录豆包账号」，在按账号 id 隔离的内嵌登录窗口里完成登录，程序自动抓取登录态；也可以「粘贴 Cookie」作为兜底（需含 `sessionid` 或 `uid_tt`）。登录失效时悬浮卡直接提供「重新登录」（macOS 打开内嵌 WebView，Windows 打开 WebView2 登录窗），不必再跳设置页。
2. **额度口径**：主百分比取 7 天 / 每月窗口中已用百分比的较大值，两者都没有时依次退回 5 小时、创作额度包、活动赠送额度；`usage_exhausted=true` 时剩余记 0。悬浮卡片逐行显示 5 小时 / 近 7 天 / 每月窗口，以及创作额度包和活动赠送额度（后者标注条目数、到期日与剩余，如「活动赠送额度（24 项）· 11-22 到期 · 已用 10% · 剩 90%」），5 小时窗口显示重置倒计时；账号名显示豆包真实昵称（登录后从网页 SSR 数据取一次，取不到才回退套餐名），套餐名优先取 `member_info`，免费/个人订阅回退 `current_subscription.display.product_name`（再退 `short_name`）。
3. **刷新节流**：豆包额度最短 5 分钟拉取一次，并与全局刷新间隔取较大值；「立即刷新」不受此限制。设置页豆包账号行会显示下次允许刷新的时间。
4. **存储与同步**：Cookie 用与 Gork Build Token 相同的本机加密方式保存，**不参与云同步**，也不会写进日志；豆包账号的昵称、会员类型、剩余额度与更新时间会同步到云端，供 [remain.harker.cn](https://remain.harker.cn/) 的豆包额度总览与明细展示；「当前账号」始终指 Gork Build 账号。
5. **失效判定**：接口 HTTP 恒为 200，登录失效以响应体 `code=710012001` 判定，命中时提示「豆包登录已失效」并触发一次通知；其它业务码按普通失败处理。
6. **告警**：额度阈值告警对豆包同样生效；本期关闭豆包的「耗尽风险」预警（豆包没有周期起止，无法估算）。

## 悬浮额度条（macOS）

Mac 端提供一条贴屏幕左/右边缘的极简悬浮额度条（「设置 → 菜单栏 → 悬浮额度条」可开关，默认开启）：

- **对齐与进度**：Cursor 与豆包使用等长满格尺度、上下排列，整体高度与点击后弹出的简洁进度窗一致并上下对齐；发丝线以极淡同色底线标示满格范围，不画突出边界的刻度。
- **点击弹窗**：点击边缘透明区域弹出简洁进度窗，窗内使用更易读的圆角胶囊进度条；两行分别显示平台名称、数值和进度。
- **透明度**：可在 20%–100% 间调节悬浮条不透明度，数值越低越透明（20% 为最低可读值）。
- **进度显示**：可选「额度」（各平台剩余额度）或「次数」（今日已用次数 ÷ 每日目标次数，Cursor 与豆包目标次数可分别设为 1–999）。次数模式像手表计步一样逐圈累计：每满 100% 保留上一圈完整颜色为底、从起点叠加上当前这一圈的新颜色继续下一轮，次日零点重置。
- **位置**：支持贴在屏幕左侧或右侧。

## Web 端（remain.harker.cn）

Web 端为独立服务，源码在 `web/`，支持：
- Gork Build / 豆包双页签的用量明细、模型堆叠走势（Gork Build 按日/按小时，豆包按日；均支持指标切换、图例显隐与点柱条筛选单日）、仅自己/全员范围、日期筛选持久化与 CSV 导出；
- 账号对比、额度总览、设置（成本参数、账号改名/默认账号/移除）；
- 云账号注册、邮箱验证、重新发送验证码、找回密码、修改密码、注销账号。

桌面客户端托盘右键菜单精简为「显示状态 / 立即刷新 / 设置 / 检查更新 / 退出」；「设置 → 账号」只读展示账号，「云端管理」「云端用量明细…」与浮窗「明细」按钮会打开 Web；「设置 → 云同步」只保留登录、已登录显示、立即同步与退出登录。部署与接口说明见 [`web/README.md`](web/README.md)。

## 开发与构建

核心逻辑（解析、报表、同步、更新判断）由 Rust (`core/`) 实现，外壳采用纯原生开发。

### Windows (C# / .NET 8)

```powershell
dotnet run --project windows/CursorRemain/CursorRemain.csproj -c Release
dotnet test windows/CursorTokenCore.Tests/CursorTokenCore.Tests.csproj
```

### macOS (Swift)

```bash
cargo build --release --manifest-path core/Cargo.toml
./macos/scripts/swift-local.sh run --package-path macos CursorRemain
```

只安装 Command Line Tools 的 Mac 请使用 `macos/scripts/swift-local.sh`（`build` / `run` / `test` 均可）代替裸 `swift`：脚本会固定使用本机 26.x SDK 并生成修正后的 PackageDescription 清单接口缓存，避免 CLT 27.x SDK 缺失 SwiftUI 宏插件、清单链接失败等问题。`swift test` 依赖完整 Xcode 自带的 XCTest 框架（CLT 不含），无 Xcode 时请在 GitHub Actions 的 macOS runner 上执行完整测试；`macos/scripts/package_app.sh` 已自动优先调用该脚本。

### 包体与同步性能

- macOS 发布包直接静态链接 Rust staticlib（`libcursor_core.a`），开启 `opt-level="s"` + LTO、`-whole-module-optimization`、`-dead_strip` 并 strip；同时不再向 App 内复制一份 Web 静态资源，安装包主二进制约 3MB。
- 同步上传会先裁剪到 4MB 明文预算，再 gzip 压缩（约 3MB 快照压到 350KB 左右）；CP-1 同步服务 `/v1/sync`、`/v1/store`、`/v1/assistant/sync` 支持 `Content-Encoding: gzip` 请求体。
- 用量明细与豆包使用明细以云端为唯一数据源：本机不再持久化明细文件，旧版本留下的明细首次启动增量上传云端后删除；本机采集仅保存在内存缓存中并通过 `/v1/store/ingest` 增量上传，账号与设置同步继续只上传配置。
- macOS / Windows 多端通过 `/v1/store/collector` 采集租约互斥，同一账号同一时间只允许一台主设备采集 Gork Build 历史/events 与豆包明细；备用设备保持轻量并自动跟随租约切换。
- 同步服务把 Gork Build / 豆包明细拆表写入 SQLite（`sync_cursor_events`、`sync_doubao_records`），Web 明细改为服务端分页 SQL 查询：`GET /api/bootstrap` 只返回约 3KB 的轻量元数据，`GET /api/query/{cursor,doubao,compare}` 按筛选、排序、分页返回当前页与聚合；导出 CSV 时按 `page_size=0` 拉取全量。桌面端本地数据桥接与 `--snapshot` 本地演示模式保持原有整包快照路径。

### Rust Core

```bash
cargo test --manifest-path core/Cargo.toml
```

配置文件路径：
- Windows: `%APPDATA%\CursorRemain\config.json`
- macOS: `~/Library/Application Support/CursorRemain/config.json`

### 版本号

每次发版的版本号 = 该提交的提交时间戳（北京时间 `YYYY.MM.DD.HHMM`，如 `2026.11.27.2120`），由打包脚本统一算出后写进 macOS 的 `BuildVersion` 和 Windows 的程序集元数据，两端显示一致；应用里「当前版本」后面的短哈希仍用来对齐具体提交。`VERSION` 文件只决定正式版 tag（`v2.2.8`），不再随每次构建变化。

### 更新策略

客户端优先从 CP-1 发版中心托管的清单 `https://cp-1.harker.cn/cursorremain/update.json` 检查更新，并按清单里的 `CursorRemain-macos.zip` / `CursorRemain-windows*.zip` 与 `macos.sha` / `windows.sha` 下载校验。CP-1 暂时不可用或清单里没有当前平台安装包时，回退 GitHub Releases（正式版与滚动 `latest`）流程：

- 同时看正式版和滚动 `latest` 两个渠道，直接取两者中版本更高的那一个，而不是取「比本机高的下一版」：落后多个版本时一次就装到最新构建，不会逐版往上爬。
- 比对本机版本时用的是发版时间戳（`2026.11.30.0825`，也就是界面「当前版本」显示的那个），不是 `VERSION` 里的产品版本（`2.2.7`）；同一天内的多次发版靠包内提交哈希区分。

### 发布到 CP-1 发版中心

macOS 打包（`macos/scripts/package_app.sh`）完成后，把产物打开发版中心可接受的外层发布包：

```bash
# 可选：WINDOWS_RELEASE_DIR=/path/to/windows-assets 一起打包 Windows zip/exe
scripts/make_cp1_release_bundle.sh
# 生成 macos/dist/cp1/CursorRemain-release-<BuildVersion>.zip

CP1_PUBLISH_TOKEN=<发版中心发布令牌> scripts/publish_cp1_release.sh   macos/dist/cp1/CursorRemain-release-<BuildVersion>.zip
```

也可以打开 [CP-1 发版中心](https://releasehub.harker.cn/) 进入 CursorRemain，上传同一个外层 ZIP；面板会自动读取 `release.json`、校验资产 SHA-256、写入更新清单并支持回滚历史版本。
