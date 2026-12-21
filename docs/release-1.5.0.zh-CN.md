# Weims Manager 1.5.0

[English](release-1.5.0.md) · [简体中文](release-1.5.0.zh-CN.md) · [日本語](release-1.5.0.ja.md)

[下载安装包](https://github.com/H0yeR404/weims-vgpu/releases/download/v1.5.0/Weims-Manager-1.5.0-Setup-x64.exe) · [ZIP](https://github.com/H0yeR404/weims-vgpu/releases/download/v1.5.0/Weims-Manager-1.5.0-win-x64.zip) · [SHA-256](https://github.com/H0yeR404/weims-vgpu/releases/download/v1.5.0/SHA256SUMS-1.5.0.txt)

## 试用 macOS 触控板手势

关闭所有虚拟机和 Manager 窗口后，运行 `Weims-Manager-1.5.0-Setup-x64.exe`。Manager 会从 GitHub 下载并校验支持手势的运行组件 1.5.0。首次使用时点击**一键准备运行环境**。如果之前由 Manager 安装过运行组件，点击**立即更新运行组件**。手动选择的运行组件会保留原路径。

在支持手势转发的 Windows 11 电脑上，使用 Windows 精确式触控板。启动虚拟机并点击窗口，在 macOS 的**系统设置 → 触控板**中选择手势。可以先在 Safari 中双指缩放，再向上轻扫打开调度中心。

未保存过手势设置的虚拟机默认开启此功能。如果手动关闭过，可在虚拟机关机后到**显示与输入**重新开启。拖动时增加手指不会触发第二次点击。鼠标指针被锁定时，手势转发会暂停。

## 在 macOS 中选择时区

在 macOS 菜单栏打开 **Weims Guest Tools → 时区…**。选择**使用 Windows 时区**读取一次宿主机设置，或手动按城市、时区名和 UTC 偏移搜索。点击**应用**并在 macOS 中授权后才会更改时区。重新登录不会再次同步。

随附的 Guest Tools 0.4.1 会精确匹配完整的 UTC 偏移。等待授权时可以关闭窗口，最长等待两分钟。关闭窗口不会撤销已经批准的更改。再次打开面板可查看当前时区。
