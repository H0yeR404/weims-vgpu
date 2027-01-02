# Weims Manager 2.0.0-preview.2 · 本地验证版

## 本次变化

Weims 接入上游 Windows Rootstock 后端，使用配套的 0.1.0-beta.7 监视器。控制器可沿本地 qcow2 底盘链检查 macOS 版本。必要检查失败时回退到 TCG。ARM64 仅在 Rootstock 下启用声音播放。

Windows 在 GPU 导入内存期间暂停参与同步的 CPU 写入线程。Intel 沿用 WHPX 和 OpenCore。两种架构均保留 Weims 输入、USB、Guest Tools 和帧数统计。

两种架构都更新了 Metal2Vulkan 和配套的图形驱动。ARM64 恢复流程使用 Ambrosia 0.1.7。Intel 恢复下载遇到节点拒绝提供文件时可改用其他 CDN。实际下载和应用兼容性仍待验证。

ARM64 可配置 1 至 16 个虚拟核心。Windows 上的 Rootstock 默认最多使用 8 核，内存上限为 188 GiB。可在 ARM64 新建向导、「硬件与网络」或 CLI 中为单台虚拟机选择 12 或 16 核实验上限。实际分配仍受请求核数和可用线程数限制，解锁后可能启动变慢或卡顿。TCG 和 Intel WHPX 保持原有行为。如果已有虚拟机超过内存上限，请先调低内存再启动。Manager 会保留原来的配置，直到你修改它。

## 核对运行环境

打开 ARM64 日志页或执行 `Weims.Cli arm64 status --name NAME`。组件校验和翻译缓存长度反映磁盘文件状态。正在运行的加速器单独显示。

在实时监控中，将鼠标悬停在 CPU 上查看实际报告的核心数，悬停在帧率上查看画面、内存导入和管线缓存数据。点击「读取运行日志」还可检查 Windows 显示驱动事件。只显示已采集到的指标。

本地验证版尚未开机测试。请保留整套运行组件并使用虚拟机副本。ARM64 不支持 Rosetta 2、硬件断点调试和嵌套虚拟化。
