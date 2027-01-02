# Weims Manager 2.0.0

[English](README.md) · [简体中文](README.zh-CN.md) · [日本語](README.ja.md)

> **2.0.0 正式版** · [下载安装包](https://github.com/H0yeR404/weims-vgpu/releases/tag/v2.0.0) · [版本说明](../docs/release-2.0.0.zh-CN.md) · [ARM64](../docs/arm64.md)

在 Windows 上新建 macOS 27 虚拟机，也可以继续使用原来的 Intel 虚拟机。两种架构都在同一个列表里管理。

**已经在用 Weims？** 请先正常关闭虚拟机，退出 Manager，备份虚拟机目录。安装包可以更新原正式版，便携版请完整解压到新目录。预览版保留在独立目录中。

## 选择恢复方式

**macOS 27**　选择 **IPSW 恢复**，使用本地镜像或向 Apple 请求指定版本。符合条件的虚拟机会自动使用 Rootstock 和 Metal。

**Intel**　选择「恢复安装 → Intel 恢复」，从 Big Sur 11、Monterey 12、Ventura 13、Sonoma 14、Sequoia 15 和 Tahoe 26 中选择，默认 Tahoe。可以改用本地 `BaseSystem.dmg` 或 `.img`。机型、OpenCore、恢复盘和物理盘挂载只适用于 Intel。版本列表表示可请求的镜像，Apple 的供应情况和各版安装结果可能不同。

Intel 使用 q35、WHPX 和 OpenCore。ARM64 使用 vmapple、Ambrosia 和 Reims 图形通道。兼容的 macOS 27 默认选择 Rootstock 0.1.0-beta.7，支持带底盘的 qcow2。WHP 不可用、监视器校验失败或版本不符时会显示 TCG 回退，运行较慢且关闭声音。

**Guest Tools**　启用网络与集成，在客机登录后插入安装盘。ARM64 0.5.0 和 Intel 0.4.1 使用各自的安装文件，通过 `10.0.2.2` 连接 Broker 并校验 TLS 指纹。共享目录、双向文本与文件剪贴板、上传限速和时区设置共用同一套界面。ARM64 可在 W 菜单启用标题栏防吸附，由你授予辅助功能权限。

**已知限制**　ARM64 不支持 Rosetta 2、硬件断点和嵌套虚拟化。Windows 上，QEMU 在 GPU 导入内存期间协调 CPU 写入。该保护在一台 RTX 4090 Laptop 上做过验证，其他驱动和超时路径仍需测试。

<a id="quick-start"></a>

## Windows 快速开始 · 2.0.0

> 关闭 Manager 和所有虚拟机，运行 `Weims-Manager-2.0.0-Setup-x64.exe` 或将 `Weims-Manager-2.0.0-win-x64.zip` 完整解压到新目录。

要求：Windows 10 2004+/11 x64、BIOS/UEFI 开启虚拟化、开启 **Windows 虚拟机监控程序平台（WHPX）** 并重启，以及支持 Vulkan 1.3 的显卡与驱动。在“启用或关闭 Windows 功能”中启用 WHPX。软件不会自动修改 BIOS 或启用 Windows 功能。使用安装包**无需 WSL2、MSYS2、Rust 或 .NET SDK**。需要访问 GitHub、Apple 和上游下载服务器。

> **Windows 10**：到 1.2.2 为止，虚拟机在 Windows 10 上可能无法启动，日志里是 `WHPX: Failed to create a virtual processor, hr=80070057`。从 1.2.3 起的运行组件都带有上游对它的修复。我们没有 Windows 10 主机，没有亲自验证：如果虚拟机仍然无法启动，请带上虚拟机日志提交 issue。

使用便携版时，请先解压完整目录，运行 Weims.Manager.exe，在「运行环境」准备随包组件。要隔离现有设置，请给 Manager 和 CLI 传入同一个新的 `--data-dir` 路径。导入 Intel 的 `state/config.json` 会沿用原盘。请先备份，不要让两个实例同时使用同一磁盘链。

### 安装 macOS 27（ARM64）

**macOS 27 ARM64**　选择「IPSW 恢复」，指定版本、`latest` 或本地 `.ipsw`，设置磁盘、处理器、内存和网络。在线镜像可能需要数十 GB，本地镜像仍需向 Apple 请求签名。恢复结束后关闭向导，在主列表启动。首次创建 Data 卷会自动重启。

登录桌面后，从**显示与输入**安装 Guest Tools。若 macOS 询问，请允许本地网络访问以完成配对。需要拖动窗口时绕过吸附，可在菜单栏的 W 菜单中开启。

### Intel 安装步骤

> 已有虚拟机？保留原来的磁盘和配置，直接更新运行组件即可。以下创建步骤仅适用于新虚拟机。

1. 打开**恢复安装**，选择 **Intel 恢复**。
2. 在「Intel 恢复」选择新目录、名称、系统版本和磁盘容量（默认 200 GiB）。
3. 点击**创建**：自动准备 PowerShell、QEMU/Reims，下载并验证 Apple 恢复镜像，生成具有独立机器身份的 OpenCore，准备 OVMF、配套显卡驱动和 ROM，转换恢复镜像并创建空白磁盘。无需手动操作 WSL、编辑 EFI、复制固件或输入 SMC 密钥。已有目标目录会被拒绝；稀疏磁盘容量不代表已预留实际空间。
4. 启动虚拟机，在 OpenCore 中选择恢复项（隐藏时按**空格**）。进入**磁盘工具 → 显示所有设备**，按容量辨认并仅抹掉**新建的空白系统磁盘**，格式选择 **GUID 分区图 / APFS**。不要抹掉恢复盘或 OpenCore 盘。
5. 退出磁盘工具，选择**重新安装 macOS**和新卷，等待下载和多次重启，按安装进度进入安装器或系统。进入桌面后正常关机（虚拟机窗口会自动关闭），在软件中取消挂载恢复镜像，保存后再次启动。

### 调整核心数和查看图形状态

**资源与诊断**　Windows 上的 Rootstock 最多支持 188 GiB 内存。默认核心上限取可用逻辑线程数的三分之二，向下取整，最少 1 核，最多 8 核。

**高级核心设置**　在 ARM64 新建向导或「硬件与网络」中，将「CPU 核心数」和「Rootstock 核心上限（高级）」都设为 12 或 16。每台虚拟机独立保存。解锁后仍受可用线程数限制，可能导致启动变慢或卡顿。TCG 和 Intel WHPX 保持原有行为。

执行 `Weims.Cli arm64 set --name Test27 --cpus 12 --rootstock-cpu-limit 12` 可设置 12 核。将上限改为 `--rootstock-cpu-limit 8` 即可恢复默认策略。

**实时监控**　将鼠标悬停在 CPU 上查看实际报告的核心数，悬停在帧率上查看近期画面和 GPU 诊断。点击「读取运行日志」还可检查 Windows 近期的显示驱动重置记录。

macOS 的分辨率跟随虚拟机窗口：拖动窗口边缘，画面随之填满新的大小。窗口按**显示与输入**里设置的启动分辨率打开（**800–4096 × 600–2160**）。新建虚拟机默认开启自由鼠标：鼠标可直接移进移出窗口，Windows 快捷键照常可用，但鼠标在虚拟机画面内时 Win 键交给 macOS 作为 Command 键。关闭后，点击窗口会捕获键盘和鼠标，按 **Ctrl+Alt+Win** 释放；需要相对鼠标的游戏使用这种模式。虚拟机运行中，在它的窗口里按 **Ctrl+Alt+Enter**，或在管理器里点**全屏 / 窗口**，可以在窗口和全屏之间切换；全屏时把鼠标停在屏幕顶部中间，会出现一个小工具条，可以最小化或返回窗口。macOS 有声音输出。剪贴板、文件复制粘贴和共享文件夹需要 Guest Tools（见下文）。

**仅 Intel**　macOS 会把虚拟机当作 iMac（27 英寸，2020），使用本版本的运行组件时也可以是 MacBook Pro（16 英寸，2019）：在**创建虚拟机**时选择，以后在虚拟机关机状态下到**硬件与网络 → Mac 机型**更换。换机型会换序列号，iCloud、iMessage 和 App Store 会把它当作新设备；请先在 macOS 里退出 Apple 账户，换好后再登录。磁盘、系统 UUID 和网卡地址不变，切回某个机型时会用回它原来的序列号。两种机型的图形加速和视频硬件解码相同。

虚拟机运行时，**概览 → 实时监控**每秒显示一次它占用这台电脑的资源：CPU（按虚拟机的处理器核心数计）、GPU（与任务管理器里 QEMU 的数值相同）、QEMU 占用的内存，以及虚拟机窗口每秒显示的画面数。帧率需要本版本的运行组件，画面不变时会很低。

### macOS 触控板手势

新建虚拟机和未设置过手势的旧虚拟机默认开启手势，已手动关闭的虚拟机保持关闭。需要 Windows 精确式触控板、支持手势接管的 Windows 11 和带 `trackpad-gestures` 的运行组件。旧版运行组件沿用原来的鼠标输入。

如需单独调整某台虚拟机，请先关机，在 **显示与输入** 中勾选或取消勾选 **在虚拟机窗口聚焦时使用 macOS 触控板手势**，然后点击 **保存显示设置**。

启动虚拟机，点一下画面，在 macOS **系统设置 → 触控板** 中选择手势。可以在 Safari 里双指捏合缩放，或用多指上滑打开调度中心。虚拟机可接收双指到五指输入，实际支持的手指数取决于触控板。单指移动和点击保持原有行为，切换到其他窗口后由 Windows 处理手势。无需安装 Guest Tools。运行组件不模拟用力点按和触觉反馈。

游戏锁定鼠标或拖动超出虚拟机画面边缘时，手势转发会暂停。鼠标解锁后自动恢复。

## 命令行（安装包和便携版均包含）

在应用安装或解压目录打开 Windows PowerShell。`create` 自动准备同样的组件；省略 `--recovery` 即从 Apple 下载。

```powershell
.\Weims.Cli.exe create --destination D:\VMs\macOS-Tahoe --macos 26 --disk-gib 200
.\Weims.Cli.exe start --config D:\VMs\macOS-Tahoe\state\config.json
.\Weims.Cli.exe status --config D:\VMs\macOS-Tahoe\state\config.json
.\Weims.Cli.exe shutdown --config D:\VMs\macOS-Tahoe\state\config.json
.\Weims.Cli.exe shutdown-now --config D:\VMs\macOS-Tahoe\state\config.json
.\Weims.Cli.exe model --config D:\VMs\macOS-Tahoe\state\config.json --model MacBookPro16,1
.\Weims.Cli.exe arm64 list
.\Weims.Cli.exe arm64 status --name Mac27
```

`shutdown` 像 macOS 苹果菜单里的关机一样请求关机，有未保存的文档时会先询问。`shutdown-now` 或管理器里的**立即关机**让 macOS 马上关机，不询问，未保存的内容会丢失。在 macOS 对 `shutdown` 没有反应时使用，例如停在设置助理时。更新运行组件后，从虚拟机的第二次启动起可用。

已有的 Intel 虚拟机直接将其实际 `state/config.json` 传给 `start`，不要重新创建磁盘。用早先版本创建的虚拟机，第一次启动时会重新制作引导镜像，换上当前运行组件的图形驱动，Mac 身份保持不变；原镜像保留在旁边，名为 `OpenCore.img.previous`。当前设置尚无运行环境时先执行 `setup`。GUI 与 CLI 共用设置目录：优先使用更新器保留的自定义目录；否则复用已有的 `%LOCALAPPDATA%\Weims\Manager-Preview`，全新正式版使用 `%LOCALAPPDATA%\Weims\Manager`。可通过 `--data-dir` 指定其他目录。不要重复启动同一磁盘。`shutdown` 请求 macOS 退出所有应用并关机，有未保存的文档时 macOS 会先询问；客户机关机后 QEMU 自动退出。`stop` 只用于 1.1.0 及更早版本启动、关机后仍残留的 QEMU。

## 外观、语言与软件更新

在管理器右上角选择外观。**浅色**（默认）和**深色**是不带图片的面板，用 VS Code 默认浅色和深色主题的配色。**Snow** 和 **Shadow** 是覆在雪景插画和暗色插画上的磨砂玻璃面板。**自定义图片**让你选一张自己的图片（JPEG、PNG、BMP、GIF、TIFF 或 WebP，不超过 64 MB），按图片的明暗盖上 Snow 或 Shadow 的玻璃；下拉框旁边的按钮可以换图。管理器会保存一份图片副本，原图移走或删掉都没关系。当前窗口与已打开的安装向导立即生效，选择会保存，无需重启，也不会丢失未保存的配置。应用图标随外观切换：深色、Shadow 和偏暗的自定义图片用深色图标，其余用浅色图标，窗口、任务栏以及 Weims 的开始菜单、桌面快捷方式和任务栏固定项都一样。Windows 高对比度设置优先，此时显示系统配色，不显示图片。默认语言仍为英文。英文、简体中文和日语可在侧栏底部即时切换，管理器给出的提示也随之切换。

在**软件更新 → 检查更新**中查看已发布的版本。安装前请关闭所有虚拟机和其他 Manager 窗口。

**更新频道**决定检查更新时会收到什么：**正式版**只收到正式版，**预览版和正式版**两种都收到。没有选过时，正式版管理器在正式版频道，预览版管理器在预览版频道。预览版以 Weims Manager Preview 的名字安装，与正式版并存，共用同一份设置。从预览版频道换回正式版频道不会降级：已装的预览版会保留到出现比它新的正式版为止。

管理器也会按所选频道自动检查：打开时检查一次，开着时每天再查一次。发现新版本时，左侧栏**软件更新**的右上角出现小红点，打开该页后消失；同一版本只提示一次，在更新之前该页会一直显示这个版本。检查失败时（例如没有网络）不会提示。要关闭自动检查，在同一页取消勾选**自动检查更新**。

更新器会保留所选设置目录，以后 GUI 和 CLI 均继续使用。便携版更新后安装到当前用户应用目录，不替换图形运行库或虚拟机磁盘。旧 Preview 应用不会自动卸载，升级后请使用正式版 Weims Manager 快捷方式。

## 一键准备运行环境

便携版和安装版均包含带哈希校验的 2.0.0 运行包。使用「一键准备运行环境」解压到新目录。手动指定的旧版路径不会被自动替换。ARM64 需要同时包含控制器和两种 QEMU 的新版运行包。

## Guest Tools：剪贴板、文件和共享文件夹

虚拟机窗口在前台时，Guest Tools 在 Windows 和 macOS 之间共享剪贴板，包括文本和文件；它还把这台电脑上的文件夹挂载到 macOS 里。macOS 27 使用 ARM64 0.5.0，Intel 虚拟机使用 0.4.1。

1. 启动虚拟机并登录 macOS。
2. 在管理器里打开**为此虚拟机开启 Guest Tools 集成**，点击**安装 Guest Tools…**。macOS 里会出现一张安装盘。
3. 在 macOS 里打开安装盘，双击 **Install Weims Guest Tools**。它为当前用户安装，与这台虚拟机配对，然后弹出安装盘。如有本地网络访问提示，请核对应用名称后授权。

文本上限为 4 MiB。Intel 保留签名的自动更新和卸载命令。ARM64 使用独立的本地签名应用，请重新插入安装盘来更新，用 ARM64 ZIP 中的卸载命令移除。 `tools-enable` · `tools-install` · `tools-status`

### 设置 macOS 时区

在 macOS 菜单栏打开 **Weims Guest Tools → 时区…**（需要 Guest Tools 0.4.0 或更高版本）。默认保持 macOS 当前时区。选好目标时区后，点击**应用**，在 macOS 中用管理员账户授权。

**使用 Windows 时区**会从已连接且支持此功能的管理器读取一次宿主时区。**手动选择时区**在离线时也能用，可按城市、时区名（如 `Asia/Shanghai`）或 UTC 偏移搜索。登录或重连时 Guest Tools 不会再次更改时区。如果 macOS 把时区改了回去，请在**系统设置 → 通用 → 日期与时间**中关闭“使用你的当前位置自动设定时区”，可以保留自动校时。

### 复制粘贴文件

在资源管理器里复制文件或文件夹，点进虚拟机窗口，在访达里粘贴。或者在访达里复制，切回 Windows，在资源管理器里粘贴。Guest Tools 下的**在 Windows 和 macOS 之间复制粘贴文件**是它的开关；不关就是开着的，并且只在剪贴板共享开启时起作用。

- **Windows 到 macOS。** 复制时不传输任何东西。粘贴时 macOS 直接从这台电脑读取文件，所以不限大小，访达显示它平常的进度。macOS 读得到你复制的东西和复制的文件夹里的内容，读不到旁边的其他文件。最近三次复制的内容保持可读。网络位置上的文件不提供；一次复制里来自八个以上不同文件夹的部分也不提供；管理器会说明有几项没有提供。
- **macOS 到 Windows。** 资源管理器只能粘贴这台电脑上已有的文件，所以文件在你离开虚拟机窗口时取回，一次复制最多 256 MiB。管理器在 Guest Tools 状态下面显示取回的进度，取完后再粘贴。超过 256 MiB 请用共享文件夹。符号链接不取回；Windows 文件名不允许的字符会换成下划线。取回的文件留在虚拟机的 `state\transfers` 文件夹里，直到下一批到来或虚拟机停止。

在资源管理器里剪切的文件按复制处理。不支持把文件拖进或拖出虚拟机窗口。

### 共享文件夹

在 **Guest Tools → 共享文件夹**里点击**共享文件夹…**，选择这台电脑上的一个文件夹。虚拟机运行期间，Guest Tools 会把它挂载到 macOS 的 `/Volumes` 下，并在 macOS 个人文件夹里的 **Weims Shared Folders** 中放一个指向它的链接；菜单栏里 Guest Tools 的菜单也能打开它。共享之后大约一秒，文件夹就出现在那里。共享文件夹不显示在访达的侧栏里：侧栏只会显示它们的服务器地址，点进去并没有这些文件夹。勾选**只读**后，macOS 不能修改这个文件夹。虚拟机运行时可以修改这个列表，文件夹会短暂断开再回来。

共享文件夹用来交换文档、安装包和源文件。它不是 macOS 磁盘：不支持符号链接，不要把应用或 Xcode 工程放在里面。访达浏览过的文件夹里会留下 `.DS_Store` 文件。共享文件夹里指向文件夹之外的链接，macOS 打不开。macOS 里的应用第一次打开共享文件夹时，系统会询问是否允许它访问网络卷上的文件。

这项功能不改动 Windows：不创建 Windows 共享，不需要管理员权限，不动防火墙。文件夹由管理器自带的组件在本机回环地址上提供，用户名和密码每次重新生成。

**上传限速**是 macOS 每秒最多发往这台电脑的数据量，包括写入共享文件夹和取回复制的文件。默认是 0，即不限；如果 macOS 写大文件时虚拟机画面卡顿，可以设一个上限。命令行：`tools-share --folder D:\Work [--name Work] [--access read]`、`tools-unshare --name Work`、`tools-upload-limit --mib 12`。

## USB 设备

ARM64 提供 USB 直通，物理盘挂载仅限 Intel。请先在 macOS 安全弹出存储设备。

**Intel**　**USB** 页可以把这台电脑的 USB 设备交给正在运行的虚拟机。iPhone、iPad 按设备本身交出：macOS 看到的就像插在 Mac 上一样，它会出现在访达里，可以同步和备份，也能在 Xcode 里真机调试。U 盘和移动硬盘作为磁盘交出：Windows 保留自己的驱动并放开这块盘，macOS 看到一块内容相同的 USB 磁盘，速度取决于这块盘本身。使用 UAS 的 USB 3 硬盘盒也这样交出。

1. 启动虚拟机，打开 **USB** 页。
2. **仅 Intel**　U 盘和硬盘可以在**交出方式**里选**作为磁盘**（默认）或**作为 USB 设备**。USB 3 UAS 硬盘只能作为磁盘。
3. 点设备旁边的**交给虚拟机**，在 Windows 的管理员确认中点“是”。
4. 如果管理器提示，把设备拔下再插回。iPhone、iPad 的模式由 macOS 自己切换。
5. 用完后，磁盘先在 macOS 里推出，再点**交回 Windows**。关闭虚拟机也会交回设备。

虚拟机拿着设备期间，Windows 不能使用它；交回后 Windows 自己的驱动会还原。交出 U 盘或硬盘前，先在 Windows 里关闭用到它的程序，还有程序在用时管理器会提示。Windows 自己所在的盘、放着这台虚拟机文件的盘不能交出。作为 USB 设备交出的 U 盘，在 macOS 里推出后要拔插一次 Windows 才能重新看到它。集线器、键盘、鼠标、蓝牙适配器不能交出。一台虚拟机最多同时接 4 个设备。命令行：`usb-list`、`usb-attach --config … --device 名称 [--as disk|usb] [--read-only]`、`usb-detach`、`usb-repair`。详见 [1.4.0 发布说明](https://github.com/H0yeR404/weims-vgpu/blob/v1.4.0/docs/release-1.4.0.zh-CN.md)。
