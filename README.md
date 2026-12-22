# MEIMAO-A FolderGuard · ShutdownTimer 跳转入口（v3.0.0）

> **FolderGuard 的独立功能版本自 v3.0.0 起停止维护。**
> 访问密码、受保护文件夹、嵌套子文件夹分级保护、单独文件夹密码、EFS + ACL 增强保护、录屏检测与顶部提示、文件夹保护管理页，现已全部内置到 **ShutdownTimer 正式版 / 教育版 / 定制版**。

- 当前版本：`v3.0.0`（跳转版）
- 当前定位：只负责**检测、提示更新、下载/更新并打开 ShutdownTimer**
- 安装包：`FolderGuard-win-x64.zip`（解压运行 `FolderGuard.exe`，无独立守护、无开机自启）
- 新的文件夹保护代码与使用方式：见 [MEIMAO-A/ShutdownTimer](https://github.com/MEIMAO-A/ShutdownTimer)、[ShutdownTimer-Edu](https://github.com/MEIMAO-A/ShutdownTimer-Edu)、[ShutdownTimer-Custom](https://github.com/MEIMAO-A/ShutdownTimer-Custom)
- 三个 ShutdownTimer 新版本同时在 `MEIMAO-A` 与原来的 `MEIMAOA` 仓库发布；本入口始终从 `MEIMAO-A` 获取最新正式版 / 对应版本渠道的最新版。
- 历史版本：本仓库 `v2.8.1` 及更早的 Release 保留作记录，但在升级到 v3.0.0 后**不要继续使用旧版独立 FolderGuard**。

## v3.0.0 的行为

启动 `FolderGuard.exe` 后：

1. **检测任一 ShutdownTimer 已安装或正在运行**：
   - 检测正式版 `ShutdownTimer`、教育版 `ShutdownTimer-Edu`、定制版 `ShutdownTimer-Custom`；
   - 来源包括正在运行的进程、常见安装目录（`%LOCALAPPDATA%\Programs\...`、`%LOCALAPPDATA%\ShutdownTimer[-Edu/-Custom]\app` 等）、卸载注册表项、旧版共享的上次运行路径以及常见目录中的便携解压目录；
   - 任一版本存在即视为“已安装”，不会强制只认正式版。
2. **已安装旧版本（尚未内置 FolderGuard）**：
   - 界面会先以醒目提示要求更新 ShutdownTimer 后使用；
   - 点击 **「更新并打开」**：从 `MEIMAO-A` 下对应的 ShutdownTimer 仓库获取最新版 Release，下载并校验 SHA-256，替换原安装目录，然后打开新版本；
   - 也可点 **「直接打开」** 使用现有版本；如果旧版本正在运行，会提示先从托盘退出后更新，并允许打开当前运行版本。
3. **已安装的是已内置 FolderGuard 的新版本**：直接点 **「打开 ShutdownTimer」**。
4. **没有检测到任何版本**：自动下载并安装**正式版** `MEIMAO-A/ShutdownTimer` 的最新 Release，然后打开。安装位置为 `%LOCALAPPDATA%\Programs\ShutdownTimer`。

下载说明：

- 下载 Release ZIP 时按顺序尝试可用的 GitHub 加速镜像，最后回退到 GitHub 原始地址；
- 支持断点续传与多地址重试；用 Release 资产的 `digest`（或随附的 `.sha256` 文件）做 SHA-256 校验；
- 解压前校验 ZIP 条目路径，避免路径穿越；检查包内确有 `ShutdownTimer.exe`；
- 更新时先将旧目录备份，再换入新目录；失败会回退旧目录，成功后再清理备份；
- 运行中的 ShutdownTimer 不会被强行覆盖；此时更新会被安全拒绝并给出提示。

## 旧版 FolderGuard 的清理

v3.0.0 启动时会尝试停止旧 FolderGuard 的独立常驻组件：

- 移除旧版写入的 `HKCU\...\Run\FolderGuard` 开机启动项；
- 删除旧版计划任务 `FolderGuard-Launch`、`FolderGuard-AutoStart`、`FolderGuard-KeepAlive`、`FolderGuard-Watchdog`；
- 结束旧的 `FolderGuard` / `FolderGuard.G1/G2/G3` / `FolderGuard.Guard` / `FolderGuard.Updater` 进程。

**不会删除或修改** FolderGuard 的访问密码、受保护文件夹设置、单独密码、EFS 加密、ACL 或任何受保护文件。原 `%ProgramData%\FolderGuard\config.json` 的加密配置会由新版 ShutdownTimer 的内置保护引擎继续使用，所以升级后无需重新设置。

如果旧版曾启用“极保护”，会残留高权限看门狗或 SYSTEM/高权限计划任务，普通权限无法移除；入口会显示一次说明并请求 Windows UAC，确认后以管理员权限完成清理。拒绝 UAC 或清理失败不影响跳转 ShutdownTimer，下次启动入口可再次尝试。

> 如果你的杀毒/安全策略阻止下载或替换程序文件，请手动打开发布页下载 ZIP，退出旧 ShutdownTimer 后覆盖原目录，再运行 `ShutdownTimer.exe`。

## 三版差异与 FolderGuard 的去向

- `MEIMAO-A/ShutdownTimer`：正式版，最新内置 FolderGuard 的版本 `v2.3.0.0`。
- `MEIMAO-A/ShutdownTimer-Edu`：教育分支版，最新 `v1.3.0.0`。
- `MEIMAO-A/ShutdownTimer-Custom`：定制版，最新 `v1.3.0.0`。

三版全部完整包含文件夹保护，不因版本删减。FolderGuard 原来的访问密码（ML-KEM-768 + AES-256-GCM 保护 PBKDF2 验证数据）、EFS + ACL、录屏检测、独立设置等均已移入 ShutdownTimer；本仓库 v3.0.0 的程序中不再包含这些保护引擎、托盘常驻、独立更新器或三进程守护。

## 从源码构建（入口）

要求：Windows 10 1809+ / Windows 11 x64、.NET SDK 8.0、可还原 Microsoft.WindowsAppSDK 1.5 与 Windows SDK BuildTools。

```powershell
dotnet publish FolderGuard\FolderGuard.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained true -o publish\launcher
```

将 `publish\launcher` 下的全部文件保留根目录结构压缩为 `FolderGuard-win-x64.zip`。程序为 WinUI 3 解包、自包含发布，不依赖目标机另行安装 .NET 或 Windows App Runtime。

### 内部 QA 环境变量（仅测试用）

以下环境变量供发布前的自动化/隔离验证使用，普通用户不需要设置：

- `FOLDERGUARD_LAUNCHER_TEST_ROOT`：把检测范围、默认安装目录与日志隔离到指定目录，不读写真实系统探测结果；
- `FOLDERGUARD_LAUNCHER_SKIP_CLEANUP=1`：跳过对旧版系统组件的清理；
- `FOLDERGUARD_ST_MANIFEST_BASE`：覆盖 Release API 根地址（默认 `https://api.github.com/repos/MEIMAO-A`），可对接本地 mock 发布源。

我们已用隔离测试验证：未安装时自动下载/校验/安装/打开正式版；检测到旧版时点击「更新并打开」成功替换并打开；已内置 FolderGuard 的新版直接打开；自定义版也能被识别。

## 许可证

[MIT](LICENSE) © 2026 MEIMAO-A
