# Veeam Windows x64 非侵入式中文补丁

面向 **Veeam Agent for Microsoft Windows** 的离线中文界面补丁，重点适配并验证 **13.2.0.151**，同时保留上游项目原有 **13.1.2.812** 的精确版本支持。

本补丁通过 .NET `STARTUP_HOOKS` 在 Veeam 桌面进程启动时加载翻译模块，不修改 Veeam 官方的 EXE 或 DLL，也不替换后台备份引擎。安装器会备份受影响的原始配置，并在失败时执行事务回滚。

> **GitHub Release 建议文件名**
>
> `Veeam_Windows_x64_非侵入式中文补丁_13.2.0.151.exe`
>
> 安装器已内置 `ChineseHook.dll`，普通用户只需下载这一个 EXE。

---

## 下载

请前往 [Releases](../../releases/latest) 下载最新发布文件。

- 发布资源：`Veeam_Windows_x64_非侵入式中文补丁_13.2.0.151.exe`
- 平台：Windows x64
- 管理模式：安装和卸载均需要管理员权限
- 网络依赖：无，翻译词库和中文 Hook 均包含在 EXE 中
- 独立 DLL：普通用户不需要下载 `ChineseHook.dll`

GitHub Release 页面应同时提供该版本的 SHA-256，下载后可先核对文件完整性。

---

## 支持的 Veeam 版本

安装器使用**精确版本白名单**，不支持 `13.2.*` 之类的范围放行。

| Veeam Agent 版本 | 支持状态 | 当前验证情况 |
|---|---|---|
| `13.2.0.151` | 主要支持版本 | 已完成静态兼容分析、Startup Hook 加载回归、安装器安全回归，并确认主界面可显示中文 |
| `13.1.2.812` | 保留兼容版本 | 保留上游项目原有支持，并纳入同一套安装、备份和回滚框架 |
| 其他任意版本 | 拒绝操作 | 未知版本不会被安装器修改 |

文件名突出主要目标版本 `13.2.0.151`；实际支持范围以上表为准。

当前实际验证环境：

- Windows 11 中文版 x64
- Veeam Agent for Microsoft Windows `13.2.0.151`
- .NET 10 Windows Desktop
- PowerShell 7

---

## 功能特点

- **准原生界面翻译**：通过 .NET Startup Hook 加载离线词库，尽量保持 Veeam 原有布局和交互。
- **不修改官方二进制文件**：不替换 Veeam 官方 EXE、DLL，不修改官方数字签名。
- **WPF 与 WinForms 支持**：覆盖 Veeam 托盘、主界面以及 WinForms 控件。
- **日程控件翻译**：支持星期、月份、时间单位和计划相关下拉框，同时保留原始底层值。
- **恢复介质模板集成**：安装后新创建的 Recovery Media 会包含中文 Hook。
- **单文件发布**：`ChineseHook.dll` 作为嵌入资源打包进安装器，不需要额外下载。
- **精确版本检查**：只允许已经审查的 Veeam 完整版本号。
- **原始文件备份**：安装前生成带 SHA-256 校验的 `VeeamChineseBackup`。
- **事务式安装**：写入失败时使用安装前快照自动回滚。
- **安全卸载**：版本、备份或配置状态不一致时拒绝自动恢复。
- **防止覆盖已有 Hook**：发现其他 `STARTUP_HOOKS` 配置时停止操作。
- **运行中占用保护**：未完全退出 Veeam 主界面和托盘时，安装或卸载会在写入前停止。

---

## 快速使用

### 1. 安装或更新

1. 右键点击 Windows 系统托盘中的 Veeam 图标，选择“退出”。
2. 确认 Veeam 主界面与托盘程序均已关闭。
3. 双击 `Veeam_Windows_x64_非侵入式中文补丁_13.2.0.151.exe`。
4. 在 UAC 提示中选择“是”。
5. 点击 **“安装 / 更新原生汉化”**。
6. 安装完成后，从开始菜单或桌面官方入口重新启动 Veeam。

仅关闭 Veeam 主窗口可能只是最小化到系统托盘。托盘进程仍在运行时，Windows 会锁定 `ChineseHook.dll`，安装器会主动阻止安装或卸载。

`Veeam.EndPoint.Service` 后台服务可以保持运行，不需要手动停止。

### 2. 创建中文恢复介质

安装补丁后，通过 Veeam 官方入口重新创建 Recovery Media：

```text
Veeam
→ Tools
→ Create Recovery Media
```

安装器会将中文 Hook 写入恢复介质模板：

- `Files\recovery_media_files.xml`
- `Files\x64\Veeam.EndPoint.Recovery.runtimeconfig.json`
- `Files\x64\Veeam.EndPoint.Recovery.deps.json`

如果此前已经制作过恢复 U 盘或 ISO，需要在安装补丁后重新创建，旧介质不会自动更新。

> Recovery 模板复制和 Startup Hook 配置已通过静态分析与模拟回归；真实启动恢复介质后的完整界面仍需继续做设备级验证。

### 3. 卸载并还原

1. 完全退出 Veeam 主界面和系统托盘程序。
2. 打开中文补丁安装器。
3. 点击 **“卸载并还原原版”**。
4. 安装器会校验当前版本、备份清单和文件状态，然后恢复安装前的原始配置。

卸载完成后，`VeeamChineseBackup` 会保留，不会删除原始备份。后续重新安装可以继续复用该基线。

---

## 安全设计

### 精确版本校验

安装器从 `Veeam.Endpoint.Tray.exe` 读取文件版本，只接受：

```text
13.1.2.812
13.2.0.151
```

其他版本会直接拒绝，避免将旧版配置恢复到新版 Veeam。

### 原版备份与校验

安装前会备份所有受管文件，并在 `VeeamChineseBackup\manifest.txt` 中记录：

- 备份格式版本
- Veeam 完整版本号
- 文件原本是否存在
- 每个原版文件的 SHA-256

备份缺失、校验失败或版本不匹配时，自动卸载会被拒绝。

### 安装事务

安装开始后，安装器会：

1. 检查目标目录和精确版本。
2. 检查已有 `STARTUP_HOOKS`，防止覆盖其他 Hook。
3. 检查 Veeam 桌面进程及 DLL 占用。
4. 创建或校验原版备份。
5. 对当前受管文件创建事务快照。
6. 从 EXE 内嵌资源写入 `ChineseHook.dll`。
7. 原子更新 5 个桌面 `runtimeconfig.json`。
8. 更新 Recovery XML、runtimeconfig 和 deps.json。
9. 验证完整安装状态。
10. 写入 `installed-state.txt`。

任一步骤失败时，会尝试用事务快照恢复安装前状态。

### 重复安装保护

如果当前文件、Hook 哈希和 Recovery 配置已经与安装器内嵌版本完全一致，重复安装会直接安全返回，不再改写可能被 Recovery 服务占用的 XML。

如果已安装 Hook 与当前 EXE 内嵌 Hook 不同，安装器会将其视为更新，但会先要求完全退出 Veeam。

### 配置漂移保护

如果当前配置既不匹配原版备份，也不匹配上次成功安装后的状态，安装或卸载会停止，避免覆盖用户后来新增的配置。

### 卸载回滚

卸载前会再次创建事务快照。恢复失败时，安装器会尝试回到卸载前状态，并明确报告：

- 最初失败原因
- 回滚是否完整
- 需要人工检查的具体文件

---

## 技术原理

Veeam 13.2 的桌面程序使用 `.NET 10` 和 Windows Desktop。补丁不替换 Veeam 程序集，而是更新对应运行时配置：

```json
{
  "configProperties": {
    "STARTUP_HOOKS": "C:\\Program Files\\Veeam\\Endpoint Backup\\ChineseHook.dll"
  }
}
```

当前覆盖的桌面配置：

```text
Veeam.Endpoint.Tray.runtimeconfig.json
Veeam.EndPoint.Backup.runtimeconfig.json
Veeam.Endpoint.RecoveryMedia.runtimeconfig.json
Veeam.EndPoint.FLR.runtimeconfig.json
Veeam.EndPoint.Recovery.runtimeconfig.json
```

中文 Hook 使用 `net10.0-windows` 构建，并同时支持：

- WPF
- Windows Forms
- Win32 窗口文本消息
- ComboBox 自绘文本
- 计划、星期、月份和时间单位

安装器本身仍是 .NET Framework 4.x WinForms 程序，以兼容 Windows 内置运行环境。

---

## 13.2.0.151 验证摘要

已经完成的验证：

- 三个关键 Veeam 二进制版本均为 `13.2.0.151`。
- 5 个桌面 runtimeconfig 和 Recovery runtimeconfig 均使用 .NET 10。
- `STARTUP_HOOKS` 未被禁用。
- 目标 UI 类型、继承链和私有字段仍存在。
- Veeam UI 构造函数仍可静态定位。
- Hook 在绝对路径、应用基目录和自包含 Recovery 依赖场景下均可加载。
- 计划下拉框可显示“星期一”“一月”“天”，并保持原始底层值。
- 安装器在临时目录中完成安装、重复安装、卸载、回滚和跨版本拒绝测试。
- 用户已手动确认 Veeam 13.2 主界面可显示中文。

详细报告：

- [`docs/verification/veeam-13.2-hook-compatibility.txt`](docs/verification/veeam-13.2-hook-compatibility.txt)
- [`docs/verification/installer-startup-hooks-regression.txt`](docs/verification/installer-startup-hooks-regression.txt)

尚未完成的验证：

- 使用新创建的恢复 U 盘或 ISO 实际启动，并确认 Recovery 环境完整显示中文。
- 在所有高级计划、通知、恢复向导和错误弹窗中完成逐项人工巡检。
- 在 Windows 10 x64 等其他受支持平台上的独立回归。

---

## 构建

### 构建要求

- Windows x64
- PowerShell
- Python 3
- .NET 10 SDK
- .NET Framework 4.x `csc.exe`

终端用户不需要安装开发环境；上述工具仅用于二次开发。

### 一键构建

在项目根目录运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1
```

构建脚本会：

1. 生成并验证离线翻译词库。
2. 使用 .NET 10 SDK 编译 `ChineseHook.dll`。
3. 将 Hook 作为资源嵌入安装器。
4. 验证 EXE 内嵌资源与独立 DLL 大小一致。
5. 使用临时 staging 目录构建。
6. 仅在全部成功后更新 `dist`。
7. 输出最终 SHA-256。

构建输出：

```text
dist\Veeam原生汉化安装器.exe
dist\ChineseHook.dll
```

`dist\ChineseHook.dll` 用于测试、审计和二次开发；发布给普通用户时只需提供 EXE。

构建过程中可能出现约 39 条 `CA1416` Windows 平台支持警告，均来自 WinForms API 的平台标注。这些警告不会阻止构建。

---

## 测试

所有安装器安全测试均在临时目录副本中执行，不会写入正式 Veeam 安装目录。

### 安装器安全回归

```powershell
& .\tests\Run-InstallerSafetyRegression.ps1
```

覆盖：

- 单文件 EXE 嵌入 Hook
- 安装、重复安装和卸载
- Recovery XML 被占用时的幂等返回
- 已有其他 Startup Hook 的拒绝
- 配置漂移拒绝
- 安装失败回滚
- 跨版本备份拒绝
- Veeam 桌面进程占用拦截
- 已安装 Hook 从嵌入资源更新
- 精确版本白名单

### Startup Hook 加载回归

```powershell
& .\tests\Run-StartupHookLoadRegression.ps1
```

覆盖：

- 绝对路径加载
- 应用基目录加载
- 自包含 Recovery 依赖加载
- 已知资源翻译
- 计划日期文本翻译

### Veeam 13.2 静态兼容检查

```powershell
dotnet run `
  --project .\tools\VeeamHookCompatibilityInspector.csproj `
  --configuration Release `
  -- "C:\Program Files\Veeam\Endpoint Backup" `
  "D:\PythonProjects\VeeamChinese\docs\verification\veeam-13.2-hook-compatibility.txt"
```

该工具使用 Mono.Cecil 只读分析程序集元数据和 IL，不加载、不执行 Veeam 程序集。

---

## 命令行方式

安装器支持以下参数，主要用于开发与受控测试：

```text
--check
--install
--uninstall
--target <Veeam 安装目录>
```

示例：

```powershell
.\dist\Veeam原生汉化安装器.exe --check
```

命令行安装和卸载仍需要管理员权限，并遵守相同的版本、进程、备份和回滚检查。

---

## 项目结构

```text
VeeamChinese/
├── README.md
├── dist/
│   ├── Veeam原生汉化安装器.exe
│   └── ChineseHook.dll
├── src/
│   ├── ChineseHook.cs
│   ├── WpfTranslation.cs
│   ├── ScheduleComboTranslation.cs
│   ├── NativeInstaller.cs
│   └── app.manifest
├── dictionary/
│   ├── machine-translations.json
│   ├── reviewed-translations.json
│   └── finalize_dictionary.py
├── scripts/
│   └── build.ps1
├── tests/
│   ├── InstallerSafetyRegression.cs
│   ├── Run-InstallerSafetyRegression.ps1
│   ├── Run-StartupHookLoadRegression.ps1
│   ├── StartupHookLoadFixture.csproj
│   └── ScheduleLookupRegression.cs
├── tools/
│   ├── VeeamHookCompatibilityInspector.cs
│   └── VeeamHookCompatibilityInspector.csproj
└── docs/
    └── verification/
```

---

## GitHub 发布规范

建议每个 GitHub Release 只附加一个可运行的 EXE：

```text
Veeam_Windows_x64_非侵入式中文补丁_13.2.0.151.exe
```

发布前应确认：

1. `scripts\build.ps1` 构建成功。
2. `Run-InstallerSafetyRegression.ps1` 全部通过。
3. `Run-StartupHookLoadRegression.ps1` 全部通过。
4. 13.2 静态兼容报告结果为 `RESULT: PASS`。
5. Release 说明中列出完整支持版本和 SHA-256。
6. 不要求用户额外下载 `ChineseHook.dll`。

如果发布文件名只标注 `13.2.0.151`，Release 说明和本 README 必须同时列出兼容的 `13.1.2.812`，避免用户误以为完整支持范围只有 13.2。

---

## 已知限制

- 仅支持精确白名单中的 Veeam 版本。
- 当前主要验证平台为 Windows 11 x64。
- Recovery Media 已接入模板并通过模拟测试，但尚未完成真实介质启动验收。
- Veeam 升级后可能需要重新构建和审查兼容性，安装器不会自动放行新版本。
- 安装或卸载前必须完全退出 Veeam 桌面程序和托盘程序。
- 安装器为个人项目产物，未使用商业代码签名证书，Windows SmartScreen 可能显示未知发布者提示。
- 构建中的 `CA1416` 警告属于 Windows 专用 API 的平台标注提示，不应简单全部屏蔽。
- 自动回滚不能替代磁盘级事务；断电、磁盘故障或外部程序持续锁定文件仍可能需要人工恢复。

---

## 免责声明

本项目为个人制作的第三方非侵入式中文补丁，与 Veeam Software 官方无关。

仓库不包含 Veeam 官方安装包、官方 EXE、官方 DLL 或授权文件。使用前请自行确认软件许可，并保留可恢复的 Veeam 安装介质和配置备份。

## 反馈与联系

- 邮箱：[fengquankun@outlook.com](mailto:fengquankun@outlook.com)
- 问题反馈：优先通过 GitHub Issues 提交，并附上 Veeam 版本、Windows 版本和相关错误信息。

## 上游项目

- 上游仓库：<https://github.com/hefengq/VeeamChinese>
- 本分支在原项目基础上增加了 Veeam `13.2.0.151` 兼容审查、单文件安装器、嵌入式 Hook、进程占用保护、恢复介质配置和更完整的回归测试。
