# MEIMAO-A FolderGuard 文件夹访问保护

**MEIMAO-A FolderGuard** 是 MEIMAO-A 出品的文件夹访问保护工具。在 Windows 资源管理器中打开受保护文件夹时，显示全屏 Acrylic 密码遮罩，密码错误或取消则自动返回上一级。配套极保护机制（AES 加密配置、10 个随机冗余副本、ACL、SYSTEM 看门狗、三进程互相守护、自动更新）。

> 界面：WinUI 3 / Windows App SDK 1.5，Fluent 风格 + 亚克力，右下角版权 `© MEIMAO-A 版权所有`。

## 激活

本软件需要 **MEIMAO-A FolderGuard 激活密钥**才能使用：首次启动或升级后需输入；明文密钥不开源，程序与配置只保存 SHA-256 哈希。

## 功能

- 激活密钥校验 + 加密配置保存；
- 资源管理器文件夹访问保护：打开受保护目录即弹出全屏密码遮罩，完全遮盖文件内容；
- 密码错误 / 取消 → 自动导航回上一级；
- 设置界面（访问保护 / 访问密码 / 启动与运行 / 资讯 / 关于），亚克力卡片、无渐变；
- 「资讯」页面：仅显示 MEIMAO-A/FolderGuard 的 GitHub Release 动态；
- 仅保护遮罩置顶，设置与密码验证窗口可被其他窗口遮挡；
- 配置文件 AES-256-GCM 加密存储，10 个按 MachineGuid 计算的随机位置冗余，DPAPI 保护 AES 密钥；
- 配置目录 NTFS ACL：普通用户无法删除/重命名配置；
- SYSTEM 看门狗：配置被删除后自动从备份/副本恢复；
- 三进程互相守护：`FolderGuard.G1/G2/G3.exe` 同时运行，任一被结束由其余两个重启；
- 进程保活计划任务 + 主动退出标记（退出软件后不会被再次拉起）；
- 自动更新：启动检查 + 关于页手动检查，下载新版本后退出程序运行更新脚本。

## 仓库结构

```
FolderGuard/              WinUI 3 主程序（FolderGuard.csproj）
FolderGuard.Guard/        三进程守护（FolderGuard.Guard.csproj，单文件 console）
README.md                 本文件
LICENSE                   MIT
```

详细使用说明、极保护安装/卸载、安全边界与排错见 [FolderGuard/README.md](FolderGuard/README.md)。

## 构建

环境要求：

- Windows 10 1809+ / Windows 11 x64
- .NET SDK 8.0+（本项目使用 .NET 10 SDK 构建验证）
- 首次还原会从 NuGet 下载 Windows App SDK 1.5（`Microsoft.WindowsAppSDK 1.5.240627000`）

主程序（WinUI 3，自包含、免打包）：

```powershell
dotnet build FolderGuard/FolderGuard.csproj -c Release -p:Platform=x64
```

三进程守护（自包含单文件）：

```powershell
dotnet publish FolderGuard.Guard/FolderGuard.Guard.csproj -c Release -r win-x64 --self-contained true
```

构建后把 `FolderGuard.Guard.exe` 复制到主程序输出目录，安装时程序会把它复制为 `FolderGuard.G1/G2/G3.exe` 并启动。

## 安装与使用

1. 以普通用户运行主程序（或复制输出目录到 `%LOCALAPPDATA%\Programs\FolderGuard`）；
2. 首次启动设置访问密码并添加受保护文件夹；
3. 需要极保护时，以管理员运行 `FolderGuard/安装极保护.cmd`（注册 SYSTEM 看门狗、保活任务并启动三进程守护）；
4. 卸载极保护：`FolderGuard/卸载极保护.cmd`。

> 程序默认自包含部署，不依赖目标机安装 .NET 运行时。

## 安全边界

本程序是**界面层访问限制**，不是文件系统加密或安全沙箱：

- 遮罩由用户态轮询 + WinEvent 触发，存在约 100–250ms 检测延迟；
- 仅覆盖 Windows 资源管理器（`CabinetWClass`），第三方文件管理器/命令行不在覆盖范围；
- 管理员仍可停用计划任务、卸载极保护或结束进程；要实现更强防护需要签名内核驱动（本仓库不包含）；
- 需要对文件内容真正保密，请配合 BitLocker / EFS / VeraCrypt 等加密方案使用。

## 许可证

[MIT](LICENSE) © 2026 MEIMAO-A
