# 余量计 Remain · Android 手机端

包名 `cn.harker.remain`，最低支持 Android 8.0（minSdk 26），Kotlin + Jetpack Compose 原生实现，无第三方网络/序列化依赖，正式包体积约 6.6 MB。

## 功能

- **登录 / 注册 / 找回密码**：直接登录 `sync.harker.cn` 云账号获取 Bearer Token，兼容邮箱注册、邮箱验证、重发验证邮件和密码重置；支持「服务器保存明细」云存储模式。
- **额度总览**：Gork Build 账号剩余百分比、套餐与周期、最低剩余汇总；豆包账号真实可用积分（`available_points`）合计与分项额度；支持按平台筛选并跳转对应账号用量。
- **用量分析**：Gork Build / 豆包切换，按账号与时间区间（本额度周期、今天、近 7 天、近 30 天、本月、全部）筛选，核心指标卡、可点选的每日走势柱状图、模型排行、分页明细（每页 30 条）。
- **账号对比**：`/api/query/compare` 同口径投入产出对比，标注性价比最优账号；可直接修改默认月费（USD）与汇率。
- **我的**：默认 Gork 账号切换、账号改名与实际月费修改、云账号密码修改、亮色/暗色/跟随系统主题、网页版入口、检查更新。
- **应用内自动更新**：检查 `GET https://remain.harker.cn/api/android/update`，下载 APK 时显示进度并校验 SHA-256，完成后通过 `FileProvider` 调起系统安装器。
- **本地安全**：登录 Token 使用 Android Keystore（AES-256-GCM）加密后存储；Release 包强制禁止明文 HTTP 传输。

## 本机调试构建

```bash
export JAVA_HOME=/opt/homebrew/opt/openjdk
export ANDROID_HOME=/Users/harker/android-sdk
./gradlew testDebugUnitTest assembleDebug
./gradlew assembleRelease
```

如需在本机模拟器联调本地模拟接口，可通过 Gradle 属性临时覆盖接口地址（仅影响本次编译，默认正式地址不变）：

```bash
./gradlew assembleDebug \
  -PapiBaseUrl=http://10.0.2.2:18099 \
  -PsyncBaseUrl=http://10.0.2.2:18099
```

## 签名与发版

- 正式签名 keystore 保存在仓库外的 `~/.android-keystores/cursorremain/cursorremain-release.jks`（权限 600），密码配置在同目录 `keystore-meta.json`。
- 本地引用文件 `android/keystore.properties` 与 `local.properties` 均已被 `.gitignore` 忽略，**不要提交到 git**。
- 版本号统一维护在 `android/version.properties`（`VERSION_CODE` 每次递增、`VERSION_NAME` 语义版本）。

一键构建、单测、上传 CP-1 并验证线上文件与 SHA-256（日常发版默认命令）：

```bash
cd /Volumes/数据盘/项目/CursorRemain
python3 android/publish.py --notes "更新说明……"
```

若同时改动了 `web/server.py` 或 `web/public/` 页面文件，加 `--with-server` 一并发布并重启 `cursorremain-web.service`：

```bash
python3 android/publish.py --with-server --notes "更新说明……"
```

发布产物存放在 CP-1 `/opt/cursorremain-web/android/`（`Remain-v<版本>.apk`、`latest.apk`、`manifest.json`）。`publish.py` 会在更新清单 `apkUrl` 上附带 `?v=<sha前12位>` 并对 APK 响应返回 `Cache-Control: no-store`，防止宝塔 Nginx `proxy_cache cache_one` 缓存旧包。
