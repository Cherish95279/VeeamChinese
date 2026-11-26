# Veeam Agent for Microsoft Windows 中文界面项目

为 **Veeam Agent for Microsoft Windows `13.1.2.812`** 打造的**准原生离线中文汉化包**。通过 `.NET 10` 原生 `runtimeconfig.json` 的 `STARTUP_HOOKS` 机制在启动时自动加载翻译模块，**不修改任何原厂 EXE/DLL，不触碰后台备份服务，保留全部官方数字签名**。

> **免责声明**：本项目为个人制作的第三方非侵入式离线汉化插件，仓库内不包含任何 Veeam 官方程序文件，与 Veeam Software 无关。
>
> **直接下载使用**：普通用户可直接前往右侧 [**Releases**](../../releases) 下载打包好的压缩包，解压后运行安装器即可，无需配置开发环境。

---

## 快速使用

### 1. 安装 / 更新汉化
1. 打开 [`dist`](dist/) 目录，双击运行 `Veeam原生汉化安装器.exe`（在 UAC 弹窗中点击“是”）。
2. 点击 **“安装 / 更新原生汉化”**。
3. 如果桌面右下角托盘已有 Veeam 图标在运行，请右键退出后再从**开始菜单或桌面官方原版入口**重新打开，即可看到中文界面。

### 2. 恢复启动盘（Recovery Media）汉化
- 安装器已将 `ChineseHook.dll` 自动集成到 Veeam 的恢复盘打包模板（`Files\recovery_media_files.xml` 等）。
- 安装后再通过官方 **Create Recovery Media**（开始菜单 → `Veeam` → `Tools` → `Create Recovery Media`）创建的恢复 U 盘或 ISO，启动后恢复环境也会自动显示中文。
- *提示：若此前已制作过旧恢复 U 盘，需在安装汉化后重新创建一次。*

### 3. 卸载与还原
- 再次打开 `dist\Veeam原生汉化安装器.exe`，点击 **“卸载并还原原版”**，即可按安装前自动留存的 `VeeamChineseBackup` 备份一比一还原所有配置文件，不留痕迹。

---

## 目录结构

```text
VeeamChinese/
├── README.md                     # 项目说明文档
├── dist/                         # 可直接使用的成品发布目录
│   ├── Veeam原生汉化安装器.exe     # 一键安装 / 更新 / 卸载 GUI 工具
│   └── ChineseHook.dll           # 内嵌离线词库的 .NET Startup Hook 核心模块
├── src/                          # C# 核心源码与清单
│   ├── ChineseHook.cs            # Hook 入口、WinForms / Win32 弹窗 / 相对时间翻译
│   ├── WpfTranslation.cs         # WPF 绑定劫持与无闪烁翻译
│   ├── ScheduleComboTranslation.cs # 计划日期 / 间隔单位自绘翻译（保持底层值不变）
│   ├── NativeInstaller.cs        # 原生安装器源码（支持 --check / --install / --uninstall）
│   └── app.manifest              # 安装器 UAC 管理员权限清单
├── dictionary/                   # 离线词库与人工精校脚本
│   ├── machine-translations.json # 原始机翻词库
│   ├── reviewed-translations.json# 归一化并精校后的可读词库
│   └── finalize_dictionary.py    # 合并人工精校、术语统一与占位符校验脚本
├── scripts/                      # 构建脚本
│   └── build.ps1                 # 一键生成词库并编译输出到 dist/
├── tests/                        # 回归测试与运行期 UI 审计源码
├── tools/                        # 基于 Mono.Cecil 的字符串与 BAML 提取检查工具
└── docs/
    └── verification/             # 控件审计、防闪烁及刷新验证记录
```

---

## 二次开发与构建

修改词库（`dictionary/finalize_dictionary.py`）或源码（`src/*.cs`）后，在项目根目录运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1
```

脚本会自动校验占位符一致性、重新生成嵌入词库，并将最新的 `ChineseHook.dll` 与 `Veeam原生汉化安装器.exe` 编译输出到 `dist/` 目录（不会直接修改 `C:\Program Files\Veeam\Endpoint Backup`）。
