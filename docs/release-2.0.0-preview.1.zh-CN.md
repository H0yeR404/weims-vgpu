# Weims Manager 2.0.0-preview.1

这是 Windows x64 预发布版。[1.5.0](https://github.com/H0yeR404/weims-vgpu/releases/tag/v1.5.0) 仍是正式版。安装程序使用独立目录，但两版可能共用设置。建议用便携版、新配置目录和虚拟机副本试用。便携版和安装程序均含运行组件。

在 Windows 11 和 RTX 4090 Laptop GPU 上，已安装的 macOS 27.2.1 和 26.7.2 均通过开机、Metal 3 像素回读与正常关机测试。本轮未全新恢复系统、接入实体 USB 或实际运行安装程序。

使用便携版时，请先解压完整目录，运行 Weims.Manager.exe，在「运行环境」准备随包组件。要隔离现有设置，请给 Manager 和 CLI 传入同一个新的 `--data-dir` 路径。导入 Intel 的 `state/config.json` 会沿用原盘。请先备份，不要让两个实例同时使用同一磁盘链。

## 一个列表，两种恢复方式

**Intel**　选择「恢复安装 → Intel 恢复」，从 Big Sur 11、Monterey 12、Ventura 13、Sonoma 14、Sequoia 15 和 Tahoe 26 中选择，默认 Tahoe。可以改用本地 `BaseSystem.dmg` 或 `.img`。机型、OpenCore、恢复盘和物理盘挂载只适用于 Intel。版本列表表示可请求的镜像，Apple 的供应情况和各版安装结果可能不同。

**macOS 27 ARM64**　选择「IPSW 恢复」，指定版本、`latest` 或本地 `.ipsw`，设置磁盘、处理器、内存和网络。在线镜像可能需要数十 GB，本地镜像仍需向 Apple 请求签名。恢复结束后关闭向导，在主列表启动。首次创建 Data 卷会自动重启。

Intel 使用 q35、WHPX 和 OpenCore。ARM64 使用 vmapple、Ambrosia 和 Reims 图形通道。兼容的 macOS 27 默认选择 Rootstock 0.1.0-beta.2，支持带底盘的 qcow2。WHP 不可用、监视器校验失败或版本不符时会显示 TCG 回退，运行较慢且关闭声音。

## 共享、输入与音频

**Guest Tools**　启用网络与集成，在客机登录后插入安装盘。ARM64 0.5.0 和 Intel 0.4.1 使用各自的安装文件，通过 `10.0.2.2` 连接 Broker 并校验 TLS 指纹。共享目录、双向文本与文件剪贴板、上传限速和时区设置共用同一套界面。ARM64 可在 W 菜单启用标题栏防吸附，由你授予辅助功能权限。

两种架构都可在关机后切换网络。关闭网络也会停止 Broker 通信。文件剪贴板和共享目录按需开启，请只共享准备给客机的目录。挂载 USB 设备前会执行同一组安全检查。ARM64 在专用 xHCI 控制器上为直通、安装盘、触控板和媒体键分配不同端口，支持 Rootstock 下的 virtio-sound。Intel 沿用原有音频和 USB 配置。ARM64 Guest Tools 使用独立的本地签名，升级需重装，macOS 可能要求重新确认辅助功能权限。

## 兼容范围和 GPU 风险

**已知限制**　ARM64 不支持 Rosetta 2、硬件断点调试和嵌套虚拟化。Windows 上存在 GPU 导入内存与 CPU 并发写入同一页时丢失更新的风险。请使用测试副本。

在 Windows 11 的 RTX 4090 Laptop GPU 上，用独立测试内存分别做了三轮 Vulkan 和 D3D12 导入。反复导入时，两条路径均观察到页首字节的并发写入丢失。先导入一次并保留映射的对照组没有复现。测试没有运行客机或提交 GPU 命令，不能据此计算客机出错率。保留上游针对 Windows 的提前导入、复用和同步保护。首次导入期间的其他 CPU 写入和等待超时仍有风险。
