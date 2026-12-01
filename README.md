# Cassette Radio 2D · 可交互桌面壁纸

基于 `.NET 6 + WebView2 + Win32 WorkerW` 的 Windows 2D 卡通风可交互磁带机桌面壁纸。

## 目录结构

- `radio-2d/index.html`：纯 2D 卡通磁带机界面（HTML + CSS + SVG + Web Audio API），支持按钮悬停放大发光提示、按压回弹、双 VU 表指针、磁带转动、本地音频导入与内置 Lo-Fi 试听。
- `wallpaper-host/`：Windows 原生壁纸宿主程序，使用 `WorkerW` 嵌入桌面图标底层，并通过全局鼠标钩子转发桌面悬停与点击事件。
- `启动磁带机壁纸.bat` / `关闭磁带机壁纸.bat`：一键启停脚本。

## 运行与编译

1. 确保已安装 **.NET 6 SDK** 与 **Microsoft Edge WebView2 Runtime**。
2. 编译宿主程序：
   ```powershell
   dotnet build wallpaper-host/CassetteWallpaper.csproj -c Release
   ```
3. 双击 `启动磁带机壁纸.bat` 启动壁纸；右键右下角系统托盘图标或双击 `关闭磁带机壁纸.bat` 退出。
