# macOS

Swift 菜单栏程序。`CursorTokenCore` 是可测试的领域逻辑，`CursorRemain` 是菜单栏应用。使用说明见仓库根目录 [README.md](../README.md)。

先构建 Rust 静态库。`Package.swift` 用 `-force_load` 只链入 `libcursor_core.a`；`package_app.sh` 还会在打包时用 `otool` 校验产物，禁止带上 `libcursor_core.dylib` 或 CI 机器绝对路径（否则换一台 Mac 无法启动）。

```bash
cargo build --release --manifest-path ../core/Cargo.toml
./scripts/swift-local.sh build
./scripts/swift-local.sh test   # 仅完整 Xcode 可运行（需要 XCTest），CI 会自动执行
./scripts/swift-local.sh run CursorRemain
./scripts/package_app.sh
```

本机工具链说明：只装 Command Line Tools 时，默认 SDK（27.x）缺少 SwiftUI 宏插件（`@State` 等会退化成普通属性，`UsageChartView.swift` 的 `hoverKey` 因此报「不可变上下文赋值」），且 CLT 自带的 PackageDescription 接口存在 `SwiftVersion`/`SwiftLanguageMode` 重载冲突。`scripts/swift-local.sh` 会固定使用本机最新的 `MacOSX26.x.sdk`，并在 `~/Library/Caches/CursorRemain/swift-local/ManifestAPI` 生成修正后的清单接口缓存，因此 `build` / `run` 无需 `/tmp` 下的临时 shim；`package_app.sh` 已默认走它。完整 Xcode 环境下脚本会直接透传系统 `swift`。

配置在 `~/Library/Application Support/CursorRemain/config.json`。版本号来自仓库根目录 `VERSION`，打包脚本会写入 Info.plist。`swift run` 不会覆盖已安装的程序。
