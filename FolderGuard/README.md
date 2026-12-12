# MEIMAO-A FolderGuard · 文件夹访问保护（WinUI 3）

**MEIMAO-A FolderGuard** 是 MEIMAO-A 出品的文件夹访问保护工具。

给指定文件夹加一道“密码门”：在 Windows 文件资源管理器中打开受保护文件夹时，程序会立即弹出**覆盖全部显示器的全屏亚克力模糊密码窗口**，以重度模糊和深色着色遮挡资源管理器内容；输入正确密码才继续访问，**密码错误或取消则让资源管理器自动返回上一级**。

## 激活密钥

本软件需要 **MEIMAO-A FolderGuard 激活密钥**才能使用：

- 首次启动或升级后需输入激活密钥；
- 密钥只以 **SHA-256 哈希**形式写入程序与配置，**明文密钥不开源、不进入仓库**；
- 激活信息保存在加密配置中，激活后无需每次输入。

### 密码存储（PQC）
访问密码使用**后量子密码存储（PQC）**：
- 使用 **ML-KEM-768**（CRYSTALS-Kyber 标准化版本）封装共享密钥；
- 使用 **AES-256-GCM** 加密 PBKDF2 密码验证数据；
- ML-KEM 私钥由 DPAPI（当前用户）保护；
- 配置中不保存明文密码，也不直接暴露密码验证数据。

![全屏密码遮罩](docs/lock-screen.png)

![设置窗口（亚克力界面）](docs/settings-acrylic.png)

- UI：**WinUI 3**（Windows App SDK 1.5）+ .NET 8，x64，免打包（unpackaged）
- 形态：系统托盘后台程序；无主窗口常驻
- 适用：Windows 10 1809+ / Windows 11
- 发布：Windows App SDK 自包含 + .NET 自包含，解压后无需安装运行时

---

## 已经安装到本机

| 项目 | 位置 |
| --- | --- |
| 程序目录 | `C:\Users\18787\AppData\Local\Programs\FolderGuard\` |
| 主程序 | `…\Programs\FolderGuard\FolderGuard.exe` |
| 工作区快捷方式 | `E:\RemoteMonitor\FolderGuard\FolderGuard.lnk` |
| 启动脚本 | `E:\RemoteMonitor\FolderGuard\启动 FolderGuard.cmd` |
| 重新安装脚本 | `E:\RemoteMonitor\FolderGuard\Install FolderGuard.cmd` |
| 安装极保护 | `E:\RemoteMonitor\FolderGuard\安装极保护.cmd`（管理员） |
| 卸载极保护 | `E:\RemoteMonitor\FolderGuard\卸载极保护.cmd`（管理员） |
| 应用更新 | `E:\RemoteMonitor\FolderGuard\更新 FolderGuard.cmd`（下载更新后、退出程序时运行） |
| 便携压缩包 | `E:\RemoteMonitor\FolderGuard\dist\FolderGuard-win-x64.zip`（约 86 MB） |

> 请通过上面的**快捷方式 / 启动脚本 / 已安装主程序**运行。不要直接双击 `bin\...\FolderGuard.exe` 或从本工作区直接运行源码产物，原因见下方「本机特别说明」。

---

## 功能

| 功能 | 说明 |
| --- | --- |
| 受保护文件夹 | 可添加多个文件夹；打开文件夹本身或其任意子文件夹都会触发验证 |
| 全屏遮挡 | 每块显示器一个无边框、**亚克力模糊 + 深色着色**、置顶窗口，铺满物理屏幕；周期性重新断言置顶；Win11 下去掉窗口圆角/边框，边角无缝隙 |
| 密码验证 | 正确后解除**当前资源管理器窗口**的锁；换窗口或重新进入仍需验证 |
| 错误 / 取消 → 返回上一级 | 密码错误、点击取消、按 `Esc`、`Alt+F4` 都会先让当前资源管理器窗口导航到父目录（盘符根目录则回到「此电脑」），期间遮罩保持显示，避免内容泄露 |
| 防任务切换 | 遮罩期间拦截 `Alt+Tab`、`Win+Tab`、`Alt+Esc`、`Ctrl+Esc`，避免从缩略图里看到资源管理器内容 |
| 托盘菜单 | 打开设置（需密码）/ 立即重新锁定 / 退出（需密码） |
| 开机自启 | 可选，注册当前用户计划任务（ONLOGON + 最高权限），登录时静默以管理员运行，不弹 UAC |
| 密码安全存储 | PBKDF2-HMAC-SHA256，210,000 次迭代 + 随机盐，恒定时间比较，绝不明文保存 |
| 与 ShutdownTimer 联动 | **2.0 新增**：FolderGuard 与 ShutdownTimer 互相进程守护；任一方主进程被结束后由另一方自动拉起；正常退出写退出标记，避免误拉起 |
| 单实例 | 重复启动会唤起已运行实例的「验证密码 → 设置」窗口 |
| 多显示器 | 每块显示器都会铺满遮罩；密码卡片显示在资源管理器所在屏幕 |
| 界面风格 | **原生 Windows 设置风格**：左侧 NavigationView 导航（访问保护 / 访问密码 / 启动与运行 / 关于）、亚克力卡片、扁平简洁、无渐变装饰；使用系统图标与系统强调色，文案精简，去除装饰性彩色图块；受保护界面整窗使用亚克力模糊背景 |
| 窗口层级 | **仅全屏密码遮罩置顶**；设置窗口和密码验证弹窗是普通窗口，可被其他窗口遮挡，不会强制压在最前面 |
| 品牌标识 | 所有界面（设置、首次设置、密码遮罩、密码验证弹窗）右下角均显示 **© MEIMAO-A 版权所有**，采用 Microsoft Fluent 风格的淡灰小字 |

---

## 首次使用

1. 双击「启动 FolderGuard.cmd」或快捷方式（已安装副本）。首次启动会显示**首次设置**窗口。
2. 设置访问密码（至少 4 个字符，输入两遍）。
3. 点击「添加文件夹…」选择要保护的文件夹（可添加多个；不能添加整个磁盘根目录）。
4. 按需打开「开机自动启动」。
5. 点击「保存并启动保护」，窗口隐藏到系统托盘，保护立即生效。

关闭设置窗口不会退出程序；双击托盘图标或再次启动快捷方式（会先要求验证密码）可重新打开设置。

---

## 行为说明（预期）

1. 双击进入受保护文件夹 → 屏幕被全屏密码窗口覆盖，只显示文件夹路径与密码输入框。
2. 输入正确密码 → 遮罩消失，资源管理器停留在该文件夹，可正常浏览。
3. 输入错误密码 → 显示「密码错误，正在返回上一级…」，资源管理器自动回到父文件夹，遮罩关闭。
4. 点击「取消（返回上一级）」或按 `Esc` / `Alt+F4` → 同上。
5. 受保护文件夹为盘符根目录时，「上一级」是「此电脑」。
6. 解锁一个窗口后，**新开窗口**或**离开后重新进入**会再次要求密码；托盘「立即重新锁定」可手动清除解锁状态。

> 遮罩由「资源管理器窗口轮询 + WinEvent 事件」触发，通常在导航发生后约 **100–250ms** 内覆盖。遮罩为全屏亚克力模糊 + 深色着色，出现后文件内容会被重度模糊；若系统不支持亚克力会自动回退为不透明深色底。这不是「零帧级」的文件系统级拦截，原因见「安全边界」。

---

## 本机特别说明（重要）

本工作区（`E:\RemoteMonitor`）中的文件带有**低完整性标签**。从该目录直接启动的 exe 会被 Windows 以**低完整性进程**运行；此时 Windows 会拒绝该进程通过 `Shell.Application` 访问资源管理器窗口（日志中表现为 `UnauthorizedAccessException`），保护无法工作。

因此：

- 请运行**已安装副本**：`%LOCALAPPDATA%\Programs\FolderGuard\FolderGuard.exe`；
- 或把 `dist\FolderGuard-win-x64.zip` 解压到桌面 / D 盘等普通目录后运行；
- 从源码重新构建后，也请把输出目录复制到普通目录再运行；
- 已验证：同一份程序复制到 `%LOCALAPPDATA%` 或从 ZIP 解压后运行，进程为 Medium 完整性，Shell 枚举正常。

再次强调：源码里的 `bin\x64\Release\...\FolderGuard.exe` 只用于构建验证，不建议直接双击。

---

## 从源码构建

### 环境

- Windows 10 1809+ / Windows 11
- .NET SDK 8.0 或更高（本机使用 .NET 10 SDK 构建 net8.0 目标，验证通过）
- 无需 Visual Studio；`dotnet build` 即可（Windows App SDK 通过 NuGet 还原）

### 构建

```powershell
cd E:\RemoteMonitor\FolderGuard
dotnet build -c Release -p:Platform=x64
```

产物：

```
bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderGuard.exe
```

工程启用了：

```
WindowsPackageType=None                 # unpackaged
WindowsAppSDKSelfContained=true         # 自带 Windows App SDK
SelfContained=true                      # 自带 .NET 运行时
```

所以输出目录整体拷贝即可在未安装运行时的机器上运行（约 205 MB）。首次构建会还原 `Microsoft.WindowsAppSDK 1.5.240627000`，约 1–2 分钟。

### 重新打包便携版

```powershell
$dst = "$env:LOCALAPPDATA\Programs\FolderGuard"
Compress-Archive -Path $dst -DestinationPath .\dist\FolderGuard-win-x64.zip -Force
```

（ZIP 内顶层目录为 `FolderGuard\`，解压到任意目录即可。）

---

## 命令行（自动化 / 管理员）

非交互式写入配置（适用于批量部署或自动化测试；会覆盖已有密码与文件夹列表）：

```powershell
FolderGuard.exe --config "D:\test\fg.json" --setup "Test#1234" --protect "D:\test\vault" [--protect "D:\other"] [--autostart]
```

- `--config <file>`：使用自定义配置文件（默认 `%ProgramData%\FolderGuard\config.json`）
- `--setup <password>`：写入密码并立即退出；与 `--protect` 一起使用
- `--protect <dir>`：可重复，指定受保护文件夹
- `--autostart`：同时尝试开启开机自启

运行中的实例不会自动热加载命令行写入的配置，改完请重启程序。

---

## 托盘与退出

- 托盘图标右键菜单：
  - **打开设置…**（需要访问密码）
  - **立即重新锁定受保护文件夹**：清除所有窗口的临时解锁状态
  - **退出 FolderGuard…**（需要访问密码）
- 关闭设置窗口 = 隐藏到托盘，保护继续运行。
- 启动方式：**双击不弹 UAC**。程序以普通权限启动后，通过最高权限计划任务 `FolderGuard-Launch` 静默以管理员运行；仅首次安装（运行安装脚本）需要 UAC；若计划任务缺失则自动回退到一次 UAC 提权并补建任务；

---

## 配置文件与日志

默认配置：`%ProgramData%\FolderGuard\config.json`（机器级，**AES-256-GCM 加密**，受 ACL 保护）

- 备份：`%ProgramData%\FolderGuard\config.json.bak`（同样加密，由看门狗持续维护）
- 密钥：`%ProgramData%\FolderGuard\config.key` + 注册表 `HKCU\Software\FolderGuard`（DPAPI 保护）
- 冗余：10 个按 MachineGuid 计算的随机位置（隐藏的 `cfg.*.dat`）
- 旧版本曾使用 `%LOCALAPPDATA%\FolderGuard\config.json` 和 `%APPDATA%\FolderGuard\config.json`；新版本启动时若发现旧配置会自动复制到新位置。

```json
{
  "version": 1,
  "password": {
    "iterations": 210000,
    "salt": "……Base64……",
    "hash": "……Base64……"
  },
  "protectedFolders": [
    "D:\\Private"
  ],
  "autoStart": false
}
```

日志：`%LOCALAPPDATA%\FolderGuard\logs\folder-guard.log`（使用 `--config` 时日志写到配置文件同目录的 `logs\`）。

---

## 项目结构

```
FolderGuard.csproj           WinUI 3 工程（net8.0-windows10.0.19041.0，x64，免打包，自包含）
app.manifest                 PerMonitorV2 DPI、longPathAware
Program.cs                   自定义入口（初始化 COM Wrappers / DispatcherQueue 后启动 XAML）
App.xaml / App.xaml.cs       应用入口、单实例、托盘、设置/退出验证、保活窗口、命令行
MainWindow.xaml(.cs)         设置 / 首次配置窗口（WinUI 3）
LockWindow.xaml(.cs)         每个显示器一个的全屏密码遮罩
PasswordDialog.xaml(.cs)     打开设置 / 退出前的密码验证窗口
GuardEngine.cs               资源管理器监控、锁定会话、密码校验、返回上一级
LockOverlayManager.cs        多显示器遮罩创建与管理
Core/
  ExplorerShell.cs           Shell.Application COM：枚举资源管理器窗口、导航
  ExplorerWatcher.cs         WinEvent 钩子：前台切换 / 窗口显示时尽快检查
  ConfigStore.cs             JSON 配置读写（%ProgramData% 或 --config，含旧配置迁移）
  ConfigRepository.cs        AES 加密 + 主文件/备份/10 个随机位置冗余
  AesCrypto.cs               AES-256-GCM 加解密
  Dpapi.cs                   DPAPI（当前用户）保护 AES 密钥
  MachineSecret.cs           AES 密钥生成与注册表/文件持久化
  ConfigProtector.cs         NTFS ACL 加固（允许读写、拒绝普通用户删除）
  Watchdog.cs                无界面看门狗：删除配置时从冗余副本恢复
  AppLifecycle.cs            主动退出标记（守卫/看门狗据此停止，修复退出后被自动拉起）
  UpdateManager.cs           自动更新：检查清单、下载便携包
  GuardTrio.cs               启动三进程守卫，并确保主程序被守护
  LinkedGuard.cs             与 ShutdownTimer 联动：共享路径/退出标记、互相拉起
  ProtectionInstaller.cs     安装/卸载“极保护”计划任务（SYSTEM 看门狗）
  FolderPickerDialog.cs      原生 IFileOpenDialog 文件夹选择器（管理员权限下也可用）
  Integrity.cs               进程完整性检测（低权限启动时提示并退出）
  PathRules.cs               路径规范化、子目录判断、上一级计算
  Native.cs                  Win32 P/Invoke（置顶、多屏、托盘、钩子、DWM）
  TrayIcon.cs                 Shell_NotifyIcon 托盘图标与菜单
  KeyboardBlocker.cs         遮罩期间拦截任务切换热键
  AutoStart.cs               HKCU Run 开机自启
  SingleInstance.cs          单实例唤醒
  Log.cs                     日志与路径
Security/
  PasswordHasher.cs           PBKDF2 哈希 / 校验 / 密码规则
Assets/FolderGuard.ico       应用和托盘图标
docs/lock-screen.png         全屏遮罩效果图
dist/FolderGuard-win-x64.zip 便携压缩包
启动 FolderGuard.cmd         启动已安装副本
Install FolderGuard.cmd      从 ZIP 重新安装并启动
```

---

## 已验证场景（本机 Windows 11 26300）

- [x] 打开受保护文件夹 → 全屏遮罩铺满 2560×1440，任务栏与底层窗口完全被遮住（见效果图）
- [x] 遮罩显示时键盘焦点在密码框，可直接键入密码，无需鼠标点击
- [x] 正确密码 → 遮罩关闭，资源管理器停留在受保护目录（未导航）
- [x] 错误密码 → 遮罩保持显示，资源管理器自动导航回父目录，随后遮罩关闭
- [x] `Esc` / 取消 → 同上，自动返回父目录
- [x] 离开受保护目录再进入 → 重新弹出密码窗口
- [x] 设置窗口需要密码；密码验证后打开设置；保存成功、窗口隐藏、保护立即生效
- [x] 首次启动显示「首次设置」；文件夹选择器正常打开
- [x] 重复启动单实例 → 唤起已运行实例的验证密码窗口
- [x] 遮罩关闭后进程继续驻留托盘（保活窗口，不会因最后一个 XAML 窗口关闭而退出）
- [x] 所有界面右下角显示「© MEIMAO-A 版权所有」（Microsoft Fluent 风格小字，截图可见）
- [x] 设置窗口使用左侧 NavigationView 多页 UI（访问保护 / 访问密码 / 启动与运行 / 关于），页面切换、文件夹列表与保存均正常
- [x] 左侧栏品牌大卡片已移除；设置、密码验证、锁屏遮罩统一为原生 Windows 设置风格（系统图标/强调色、无装饰图块、文案精简）
- [x] 受保护界面整窗使用亚克力模糊背景（`DesktopAcrylicBackdrop` + 深色着色）；亚克力不可用时回退不透明深色底
- [x] 仅全屏遮罩窗口为 topmost（Win32 扩展样式验证），设置/验证窗口为普通窗口
- [x] 配置默认写入 `%ProgramData%\FolderGuard\config.json` 并加 ACL（拒绝普通用户删除）；旧 `%LOCALAPPDATA%` / `%APPDATA%` 配置会自动迁移
- [x] 看门狗验证：删除配置后 3 秒内从备份恢复；ACL 验证：普通用户删除配置被拒绝
- [x] AES-256-GCM 加密与 DPAPI 密钥保护往返测试通过；默认配置密文不含明文内容；10 个随机副本成功写入
- [x] 三进程互相守护测试：三个不同名称进程同时启动，结束其中一个后由其余两个自动重启（1 秒内恢复）
- [x] 三进程同时守护主程序：主程序被结束后由守卫自动拉起；主动退出后守卫一起停止，不会再次拉起
- [x] 主程序改为“无 UAC 静默提权”：双击以普通权限启动，自动触发最高权限计划任务 `FolderGuard-Launch` 以管理员运行，不再弹 UAC；计划任务/自启使用最高权限，避免低权限弹窗
- [x] 已移除“每 5 分钟保活任务”（退出后被定时拉起/低权限弹窗的根因）
- [x] 低权限启动时弹出明确提示并退出，不再出现原始“Access to the path ... denied”
- [x] 文件夹选择器改为原生 `IFileOpenDialog`，不再受管理员权限下 `Windows.Storage.Pickers` 的 `0x80004005` 限制（已验证对话框可正常打开）
- [x] ZIP 解压到普通目录后以 Medium 完整性运行；从本工作区目录直接运行会被低完整性限制（见「本机特别说明」）

---

## 极保护（防删除配置）

“极保护”不是内核驱动，而是用户态内能做到的最强加固：

- 配置移到 `%ProgramData%\FolderGuard\` 并加 **NTFS ACL**：允许当前用户读写，**拒绝 Users 组删除**（普通用户无法删除/重命名配置；管理员仍可管理）；
- **AES-256-GCM 加密存储**：配置文件先加密再落盘；AES 密钥用 DPAPI（当前用户）保护，分别存注册表与 `config.key`；
- **10 个随机位置冗余**：除主文件与备份外，配置密文还会写入按本机 MachineGuid 计算出的 10 个随机可读写位置（隐藏文件）；任一位置可解密即可恢复全部副本；
- **看门狗计划任务** `FolderGuard-Watchdog`（SYSTEM，开机启动后常驻，单实例）：配置被删除后自动从备份/随机副本恢复并补齐所有位置；检测到“退出标记”后自动停止，不再定时拉起进程；
- **无 UAC 管理员启动**：安装时（管理员）注册最高权限、无触发器的计划任务 `FolderGuard-Launch`；以后双击程序不再弹 UAC，程序自动通过该任务以管理员运行；
- **进程保护（三进程互相守护）**：安装后启动三个名称不同的守卫进程 `FolderGuard.G1.exe` / `G2.exe` / `G3.exe`，三者同时运行、互相监视；任一被关闭，其余两个会自动重启它；同时它们也守护主程序 `FolderGuard.exe`，主程序被结束后会自动拉起（由独立项目 `FolderGuard.Guard` 编译出的单文件 `FolderGuard.Guard.exe` 复制而来）；守卫进程为 **GUI 子系统（WinExe）**，不会弹出黑色控制台窗口；

安装：

1. 托盘退出正在运行的 FolderGuard；
2. 双击 [安装极保护.cmd](<FolderGuard/安装极保护.cmd>)（先更新程序文件，再请求管理员权限注册 SYSTEM 看门狗）；
3. 允许 UAC。

卸载：

1. 托盘退出 FolderGuard；
2. 双击 [卸载极保护.cmd](<FolderGuard/卸载极保护.cmd>)（解除配置目录删除限制、删除两个计划任务）。

威胁模型：对**普通用户/儿童**有效——删配置会被恢复、结束进程会自动重启；**管理员**仍可停用计划任务或使用卸载脚本（用户态无法避免）。要阻止管理员，需要真正的内核过滤驱动 + 白名单，本方案不包含。

---

## 与 ShutdownTimer 联动（2.0）

- 共享目录 `%ProgramData%\MEIMAO-A`：记录双方程序路径与“正常退出”标记；
- 命名事件 `Local\FolderGuard.Main` / `Local\ShutdownTimer.Main` 用于判断主进程存活；
- 任一方主进程消失且不是正常退出时，另一方自动拉起它；
- 任一方正常退出都会写退出标记，避免被对方反复拉起；
- ShutdownTimer 三个版本（正式版/教育分支版/定制版）共用此联动代码（本次不发布 ShutdownTimer）。

---

## 自动更新

- 启动后自动检查一次，之后每 6 小时检查一次；
- 「关于 → 检查更新」可手动检查并下载新版本（优先国内镜像，失败回退 GitHub）；
- 内置**独立更新程序** `FolderGuard.Updater.exe`（随 ZIP 一起打包在 `Updater\FolderGuard.Updater.exe`）：
  - 更新前先从新版本 ZIP 中提取**最新版更新程序**并替换运行，再由它执行更新；
  - 更新程序等待 FolderGuard 退出、解压并覆盖安装目录，然后自动重新启动 FolderGuard；
- 更新程序也可手动运行：`FolderGuard.Updater.exe --zip <zip> --target <安装目录> [--restart|--no-restart]`；
- 下载的包位于 `%LOCALAPPDATA%\FolderGuard\updates\FolderGuard-win-x64.zip`；如更新程序缺失，可双击 [更新 FolderGuard.cmd](<FolderGuard/更新 FolderGuard.cmd>) 手动安装。

---

## 录屏检测加强保护（2.4）

检测到常见录屏软件（OBS、Streamlabs OBS、XSplit、Bandicam、Fraps、Camtasia、ShareX、Loom 等）正在运行时：

- 保护范围自动扩大：每个受保护文件夹的**上一级目录**同样受保护（盘符根目录除外）；
- 屏幕正上方显示置顶提示条「正在有软件录制视频」，并列出检测到的录制进程；
- 录屏软件退出后提示自动隐藏，保护范围恢复原状。

---

## 增强保护（EFS + ACL）（2.5）

在「受保护的文件夹」列表中选中文件夹后，可开启「增强保护」：

- 使用 Windows **EFS** 加密该文件夹及所有子文件的内容；
- 使用 **ACL** 移除继承权限，仅保留当前用户、SYSTEM、Administrators；
- 其他 Windows 用户和 PE 环境无法读取文件内容；
- 当前用户仍可在资源管理器访问（仍需 FolderGuard 密码遮罩），符合“旧保护仍然保留”的设定；
- 仅支持 NTFS；可在设置中随时解除（解密并恢复默认 ACL）；
- 启动时会自动重新加密新增文件并重申 ACL。

> EFS 密钥绑定当前 Windows 用户账户，丢失账户/证书将无法恢复文件，请谨慎使用并做好备份。

---

## 安全边界（务必阅读）

本程序的默认模式是**界面层访问限制**，不是文件系统加密，也不是安全沙箱；启用「增强保护」后文件内容才会由 EFS 加密：

- 安装“极保护”后，普通用户无法删除/重命名 `%ProgramData%\FolderGuard\config.json`，删除会被看门狗恢复、进程结束会被三进程守卫重启；但**管理员**仍可停用计划任务或运行卸载脚本；
- 设计目标是「防止他人随手打开文件夹翻看」，不能防御有意的本地攻击者、管理员或取证工具；
- 密码窗口是置顶遮罩，不是系统安全桌面；`Ctrl+Alt+Del`、任务管理器等系统界面不受程序控制；
- 受保护界面为亚克力模糊遮挡（重度模糊 + 深色着色），不是 100% 物理不透明；模糊效果下文件内容不可辨识，但严格意义上不是加密；
- 忘记密码：先运行 [卸载极保护.cmd](<FolderGuard/卸载极保护.cmd>) 解除配置目录保护，再删除 `%ProgramData%\FolderGuard\config.json`（保护同时被清除）；
- 需要对文件内容做真正的机密性保护，请使用 BitLocker、EFS、VeraCrypt 等加密方案，本程序可与其配合使用。

---

## 排错

| 现象 | 处理 |
| --- | --- |
| 启动时弹出“以低权限运行”提示 | 已修复：主程序改为“普通权限启动 + 计划任务静默提权”，自动启动不再弹窗。若仍出现，请先运行一次安装脚本以创建 `FolderGuard-Launch` 任务 |
| 打开受保护文件夹没有反应，日志出现 `枚举资源管理器窗口失败 UnauthorizedAccessException` | 同上；请使用已安装副本或快捷方式启动 |
| 点击「添加文件夹」提示选择文件夹失败 / `COMException 0x80004005` | 管理员权限运行时 `Windows.Storage.Pickers` 不可用；新版已替换为原生 `IFileOpenDialog`，请更新到最新版本并重启程序 |
| 保存设置时提示“无法写入配置文件” | 当前进程可能以低权限运行，或 `%ProgramData%\FolderGuard` 不可写。请通过已安装程序/快捷方式启动 |
| 设置里的「开机自动启动」保存失败 | 当前机器组策略可能禁止写入 `HKCU\...\Run`；其他设置仍然会保存生效 |
| 设置窗口被其他窗口挡住 | 设置窗口是普通窗口，可被其他窗口遮挡；用 `Alt+Tab` 切回，或再次启动快捷方式（需验证密码） |
| 忘记密码 | 运行 [卸载极保护.cmd](<FolderGuard/卸载极保护.cmd>) 后删除 `%ProgramData%\FolderGuard\config.json`，重启重新设置（保护失效） |
| 想卸载 | 托盘退出程序 → 运行 [卸载极保护.cmd](<FolderGuard/卸载极保护.cmd>) → 删除 `%LOCALAPPDATA%\Programs\FolderGuard` 和 `%ProgramData%\FolderGuard`（旧版本可同时删除 `%LOCALAPPDATA%\FolderGuard`、`%APPDATA%\FolderGuard`） |

---

## 已知限制

- 仅覆盖 Windows 文件资源管理器（`CabinetWClass`）；第三方文件管理器、命令行、应用内文件选择框不在覆盖范围内；
- 不拦截 `Ctrl+Alt+Del`、任务管理器等系统界面；管理员/本机攻击者可以结束进程；
- “极保护”是用户态 ACL + 计划任务加固：普通用户删除配置会被恢复、结束进程会自动重启；**管理员仍可停用任务或卸载**，不是内核驱动；
- 遮罩出现前存在极短检测延迟（约 100–250ms），这是用户态轮询方案的固有上限；
- 多显示器代码已按每屏一个遮罩实现，但本机只有单显示器，尚未在真实双屏环境验证；热插拔显示器后重进文件夹即可恢复；
- 密码错误不设「重试次数」，按需求直接返回上一级。
