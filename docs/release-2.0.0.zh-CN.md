# Weims Manager 2.0.0

[English](release-2.0.0.md) · [简体中文](release-2.0.0.zh-CN.md) · [日本語](release-2.0.0.ja.md)

[下载安装包](https://github.com/H0yeR404/weims-vgpu/releases/download/v2.0.0/Weims-Manager-2.0.0-Setup-x64.exe) · [ZIP](https://github.com/H0yeR404/weims-vgpu/releases/download/v2.0.0/Weims-Manager-2.0.0-win-x64.zip) · [SHA-256](https://github.com/H0yeR404/weims-vgpu/releases/download/v2.0.0/SHA256SUMS-2.0.0.txt)

## 在 Windows 上运行 macOS 27

关闭所有虚拟机和 Manager 后再运行安装包。使用便携版时，请先完整解压 ZIP。在**运行环境**里准备随包组件。以前由 Manager 安装过运行组件的用户，点击**立即更新运行组件**。手动指定的路径会保留，需要自行切换。

新建 ARM64 虚拟机时，选择 **IPSW 恢复**。可以使用本地 `.ipsw`，也可以从 Apple 获取指定版本。本地镜像仍需联网向 Apple 请求签名。恢复完成后，从主列表启动虚拟机。首次创建 Data 卷后会自动重启。

## 继续使用原来的 Intel 虚拟机

直接打开原来的虚拟机，或导入它的 `state/config.json`。Manager 沿用原来的磁盘、WHPX 和 OpenCore。升级前请备份，避免两份 Manager 同时使用同一块虚拟磁盘。

新建时选择 **Intel 恢复**，可请求 Big Sur、Monterey、Ventura、Sonoma、Sequoia 和 Tahoe，默认选择 Tahoe。也可使用本地 `BaseSystem.dmg` 或 `.img`。各版本能否下载取决于 Apple 的供应情况。

## 拖动窗口和共享文件

打开虚拟机网络，登录 macOS 后从**显示与输入**安装 Guest Tools。两种架构都能使用共享文件夹、双向文本和文件剪贴板，也可以在菜单栏选择时区。ARM64 用户可在 W 菜单中开启标题栏防吸附，并授予 Weims Guest Tools 辅助功能权限。

## 确认图形加速和核心数

兼容的 macOS 27 虚拟机会自动选用 Rootstock 和 Metal。Windows 上默认最多使用 8 个虚拟核心。需要长时间并行计算时，可为单台虚拟机选择 12 或 16 核实验上限，给图形和输入处理留出宿主机调度空间。

WHP 探测或监视器校验失败时，Manager 会提示回退到 TCG，运行较慢且关闭声音。ARM64 不支持 Rosetta 2、硬件断点调试和嵌套虚拟化。物理磁盘挂载仅适用于 Intel。
