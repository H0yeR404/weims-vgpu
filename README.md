<div align="center">

<img src="manager/Weims.Manager/Assets/weims.svg" width="96" alt="Weims icon">

# weims-vgpu

**GPU-accelerated macOS Tahoe in a window on Windows, set up with one click.**

[![Release](https://img.shields.io/github/v/release/H0yeR404/weims-vgpu?style=flat-square&label=release&color=2ea44f)](https://github.com/H0yeR404/weims-vgpu/releases/latest)
[![Preview](https://img.shields.io/github/v/release/H0yeR404/weims-vgpu?include_prereleases&style=flat-square&label=preview&color=f59e0b)](https://github.com/H0yeR404/weims-vgpu/releases)
[![Downloads](https://img.shields.io/github/downloads/H0yeR404/weims-vgpu/total?style=flat-square&color=0969da)](https://github.com/H0yeR404/weims-vgpu/releases)
[![Stars](https://img.shields.io/github/stars/H0yeR404/weims-vgpu?style=flat-square&color=eac54f)](https://github.com/H0yeR404/weims-vgpu/stargazers)
[![License](https://img.shields.io/badge/license-GPL--2.0--or--later-blue?style=flat-square)](LICENSE)

![Host](https://img.shields.io/badge/host-Windows%2010%20%2F%2011%20x64-0078D4?style=flat-square)
![Guest](https://img.shields.io/badge/guest-macOS%2026%20Tahoe-000000?style=flat-square&logo=apple&logoColor=white)
![Hypervisor](https://img.shields.io/badge/hypervisor-QEMU%20%2B%20WHPX-FF6600?style=flat-square&logo=qemu&logoColor=white)
![Graphics](https://img.shields.io/badge/graphics-Metal%20%E2%86%92%20Vulkan%201.3-AC162C?style=flat-square&logo=vulkan&logoColor=white)
![Manager](https://img.shields.io/badge/manager-.NET%2010-512BD4?style=flat-square&logo=dotnet&logoColor=white)

[English](README.md) · [简体中文](README.zh-CN.md) · [日本語](README.ja.md)

[Download](https://github.com/H0yeR404/weims-vgpu/releases/latest) · [Quick Start](#quick-start--windows--131) · [Guest Tools](#guest-tools-clipboard-files-and-shared-folders) · [Build from source](#build-from-source) · [Tested environment](#tested-environment)

</div>

> Latest release: **1.4.0** — USB devices for the VM: an iPhone or iPad for Finder and Xcode, and USB sticks and disks, USB 3 enclosures included, as disks. Light and Dark have their own icons, and an earlier version of Manager can be installed again. [Download](https://github.com/H0yeR404/weims-vgpu/releases/tag/v1.4.0)

![macOS Tahoe on Windows](docs/images/macos-tahoe.png)

<p align="center">
<img src="docs/images/manager-light.webp" width="49%" alt="Weims Manager in the Light appearance">
<img src="docs/images/manager-dark.webp" width="49%" alt="Weims Manager in the Dark appearance">
</p>

<p align="center">
<img src="docs/images/manager-snow.webp" width="49%" alt="Weims Manager in the Snow appearance">
<img src="docs/images/manager-shadow.webp" width="49%" alt="Weims Manager in the Shadow appearance">
</p>

## What you get

| | |
| --- | --- |
| **Accelerated graphics** | macOS draws with Metal, translated to Vulkan on your GPU; 56 fps in a window-drag test on the tested machine. |
| **One-click setup** | Manager downloads the runtime and Apple's recovery, makes the boot image and the disk. No WSL, no EFI editing. |
| **A window that behaves** | macOS's resolution follows the window, the pointer moves in and out freely, full screen switches while the VM runs. |
| **Guest Tools** | Shared clipboard, copy and paste of files, and folders of this PC mounted in macOS. |
| **iPhone, iPad and USB** | An iPhone or iPad plugged into this PC goes to the VM: Finder syncs and backs it up, Xcode installs and debugs apps on it. A USB stick or disk, USB 3 enclosures included, goes as a disk. |
| **Mac models** | A VM is an iMac (27-inch, 2020) or a MacBook Pro (16-inch, 2019). |
| **Command line** | Everything Manager does, from `Weims.Cli.exe`. |
| **Live performance** | CPU, GPU, memory and frame rate of the running VM, once a second. |
| **Five appearances** | Light and Dark in VS Code's colours, Snow and Shadow over their pictures, or a picture of your own; in English, Simplified Chinese or Japanese. |

## Quick Start — Windows · 1.4.0

> The manager is still under development. Automatic preparation has reached the Tahoe recovery menu on the test host; a complete fresh installation to the desktop has not been validated.

Requirements: Windows 10 2004+/11 x64, BIOS/UEFI virtualization, **Windows Hypervisor Platform (WHPX)** enabled (restart Windows after enabling it), and a GPU and driver supporting Vulkan 1.3. Enable WHPX in **Turn Windows features on or off**. The app does not enable firmware virtualization or Windows features for you. WSL2, MSYS2, Rust and the .NET SDK are **not needed for the packaged app**. Internet access to GitHub, Apple and upstream download servers is required.

> **Windows 10:** up to 1.2.2, VMs could fail to start there with `WHPX: Failed to create a virtual processor, hr=80070057`. Runtimes since 1.2.3 carry upstream's fix for it. We have no Windows 10 host and have not checked it ourselves: if a VM still does not start there, please open an issue with the VM's log.

### Install and create a VM

1. Download `Weims-Manager-1.4.0-Setup-x64.exe` from the [release](https://github.com/H0yeR404/weims-vgpu/releases/tag/v1.4.0), or extract the portable ZIP. The installer and app use the Weims icon. The installer uses the stable Weims Manager application folder. English and the light appearance are the defaults; change the appearance at the top right and the language at the bottom of the sidebar, both at once.
2. Open **Weims Manager → Create VM**. Choose a new VM location, name and disk capacity (default **200 GiB**). Keep automatic Apple Tahoe recovery download enabled, or select your own compatible `BaseSystem.dmg` / `.img`. Full ISO and ARM macOS are not supported.
3. Click **Create**. The app prepares PowerShell and QEMU/Reims, downloads and verifies Apple recovery, generates OpenCore with a new machine identity, prepares OVMF and matching graphics drivers/ROM, converts recovery media, and creates the empty disk. No manual WSL, EFI editing, firmware copying or SMC-key entry is needed. Existing destinations are rejected. Sparse capacity does not reserve physical disk space.
4. Start the VM. In OpenCore select recovery (press **Space** if hidden). In **Disk Utility → View → Show All Devices**, erase **only the new empty system disk**, identified by its capacity, as **GUID Partition Map / APFS**. Never erase the recovery or OpenCore disks.
5. Close Disk Utility, choose **Reinstall macOS Tahoe**, and select the new volume. Allow downloads and restarts; choose the installer/system entry as installation progresses. After reaching the desktop, shut down macOS (the VM window closes by itself), detach recovery in the Manager, save and boot again.

macOS's resolution follows the VM's window: drag an edge and the image fills the new size. The window opens at the startup resolution set under **Display & Input** (**800–4096 × 600–2160**). New VMs have the free pointer on: the pointer moves in and out of the window, and Windows keeps its own shortcuts, except that the Windows key goes to macOS as Command while the pointer is inside the VM's image. With it off, a click in the window captures keyboard and pointer and **Ctrl+Alt+Win** releases them; games that need relative mouse motion use that mode. While the VM runs, **Ctrl+Alt+Enter** in its window, or **Full screen / window** in Manager, switches between a window and full screen; in full screen, resting the pointer at the top centre of the screen shows a small bar that minimizes the window or returns to a window. macOS has sound output. The clipboard, copying and pasting files, and shared folders need Guest Tools, described below.

macOS takes a VM for an iMac (27-inch, 2020) or, with the runtime of this version, a MacBook Pro (16-inch, 2019): choose in **Create VM**, and change it later under **Hardware & Network → Mac model** while the VM is stopped. Another model comes with another serial number, so iCloud, iMessage and the App Store see a new device; sign out of your Apple Account in macOS before the change and sign in again after it. The disk, the system UUID and the network address stay, and going back to a model brings back the serial number it had. Graphics and hardware video decoding work the same on both.

While a VM runs, **Overview → Live performance** shows once a second what it takes of this PC: CPU against the VM's processors, GPU as Task Manager shows it for QEMU, the memory QEMU holds, and the frames the VM's window shows a second. The frame rate needs the runtime of this version, and stays low while nothing on screen changes.

### macOS trackpad gestures (test build)

Gestures are on by default for new VMs and for existing VMs with no saved preference. Manager keeps any explicit choice. You need a Windows Precision Touchpad, a Windows 11 build with gesture routing and a runtime with `trackpad-gestures`. Older runtimes keep the original pointer behavior.

To change the setting for a VM, shut it down, open **Display & Input**, change **Use macOS trackpad gestures while the VM window has focus** and click **Save display settings**.

Start the VM, click inside it and choose gestures under **System Settings → Trackpad** in macOS. Try a two-finger pinch in Safari or a swipe up for Mission Control. macOS receives two to five contacts, up to the limit of the touchpad. Single-finger movement and clicks keep their usual behavior. Switching windows returns gestures to Windows. Guest Tools is optional. The runtime does not simulate a force click or haptic feedback.

Gesture forwarding pauses while a game locks the pointer or a drag goes past the edge of the VM display. It resumes when the pointer is released.

### Command line (included with installer and portable ZIP)

Run in Windows PowerShell from the application's installation/extraction directory. `create` prepares the same components automatically; omit `--recovery` to download from Apple.

```powershell
.\Weims.Cli.exe create --destination D:\VMs\macOS-Tahoe --disk-gib 200
.\Weims.Cli.exe start --config D:\VMs\macOS-Tahoe\state\config.json
.\Weims.Cli.exe status --config D:\VMs\macOS-Tahoe\state\config.json
.\Weims.Cli.exe shutdown --config D:\VMs\macOS-Tahoe\state\config.json
.\Weims.Cli.exe shutdown-now --config D:\VMs\macOS-Tahoe\state\config.json
.\Weims.Cli.exe model --config D:\VMs\macOS-Tahoe\state\config.json --model MacBookPro16,1
```

`shutdown` asks macOS to shut down the way its Apple menu does, so it asks about unsaved documents first. `shutdown-now`, or **Shut down now** in Manager, shuts macOS down at once without asking, and unsaved work is lost. Use it when macOS does not answer `shutdown`, for example in Setup Assistant. After a runtime update it works from the VM's second start.

For an existing VM, use its actual `state/config.json` with `start`; do not recreate its disk. A VM made with an earlier version gets its boot image made again at its first start, with this runtime's graphics drivers and the same Mac identity; the previous image stays beside it as `OpenCore.img.previous`. Run `setup` first if this profile has no runtime. GUI and CLI use the same profile: an updater-retained custom profile takes precedence; otherwise an existing `%LOCALAPPDATA%\Weims\Manager-Preview` is reused, or `%LOCALAPPDATA%\Weims\Manager` is used for fresh stable installs. Use `--data-dir` to choose another profile. Please do not launch the same disk twice. `shutdown` asks macOS to quit all apps and shut down; macOS asks about unsaved documents first, and QEMU exits when the guest has powered off. `stop` is only needed for a VM started by 1.1.0 or older whose QEMU stayed behind after shutdown.

[1.4.0 release notes](https://github.com/H0yeR404/weims-vgpu/blob/v1.4.0/docs/release-1.4.0.md). This version comes with runtime 1.3.0, built on the current upstream Reims vGPU, the same as 1.3.0 and 1.3.1. After upgrading from an earlier version, shut down your VMs and click **Update runtime now** at the top of Manager: Shut down now and the frame rate under Live performance need the new runtime. A runtime older than 1.2.0 must be updated before VMs can start.

## Appearance, language and updates

Choose the appearance at the top right of Manager. **Light**, the default, and **Dark** show the panels plain, in the colours of VS Code's default light and dark themes. **Snow** and **Shadow** lay frosted-glass panels over a snow picture and a shadow one. **Custom picture** asks for a picture of your own (JPEG, PNG, BMP, GIF, TIFF or WebP, up to 64 MB) and lays the glass of Snow or of Shadow over it, whichever suits its brightness; the button beside the picker chooses another. Manager keeps a copy of the picture, so the original can be moved or deleted. Updating to 1.3.1 puts Manager on Light once; choose your appearance again after it. The current window and open setup windows change immediately; the choice is saved without restarting or discarding unsaved configuration. The app icon follows the appearance: Light and Dark have their own icons in VS Code's colours; Snow and a light custom picture have the light icon, Shadow and a dark custom picture the dark one. It changes in the window, on the taskbar and on Weims's Start menu, desktop and pinned taskbar shortcuts. Windows high contrast takes precedence and shows plain system colours without a picture. English remains the default language. English, Simplified Chinese and Japanese switch immediately at the bottom of the sidebar, the messages Manager gives included.

In **Software updates → Check for updates**, read the release notes and select **Update now**. The official installer is downloaded and SHA256-verified. Close all QEMU VMs and other Manager windows before installation; only the software update restarts Manager. Users of 1.1.0 and later can update to 1.4.0 through their existing updater, and the previews are offered it too; after updating from 1.4.0-pre.1, uninstall Weims Manager Preview in Windows Settings. Users of 1.0.1 need to download the installer manually once.

The **Update channel** decides what a check offers: **Stable releases** offers stable releases only, **Preview and stable releases** offers both. Until you choose, a stable Manager is on the stable channel and a preview Manager on the preview channel. A preview installs as Weims Manager Preview beside the stable app and uses the same settings. Going back from the preview channel to the stable one does not downgrade: the installed preview stays until a stable release newer than it exists.

Manager also checks by itself, in the chosen channel: when it opens, and once a day while it stays open. When it finds a newer version, a red dot appears beside **Software updates** in the sidebar until you open that page; each version is pointed out once, and the page shows it until you update. A check that fails, for example without a network, shows nothing. To stop the automatic checks, clear **Check for updates automatically** on the same page.

The updater preserves the chosen settings directory for subsequent GUI and CLI launches. Updating a portable copy installs into the per-user application folder. The runtime and VM disks are not replaced. The retained Preview application is not automatically uninstalled; after upgrading, use the stable Weims Manager shortcut.

## One-click runtime setup

First-time users open the runtime page automatically. **One-click setup** downloads, verifies and saves runtime paths; a valid existing runtime is reused. If the runtime that Manager installed is older than the one this version comes with, a notice appears at the top of Manager and **Update runtime now** switches to the newer one. What 1.2.1, 1.2.3 and 1.3.0 add needs the runtime of 1.3.0, and a runtime older than 1.2.0 cannot start VMs at all. A runtime you chose yourself is left alone. Manual paths remain available under **Advanced**. Starting an imported VM prepares missing components automatically. Firmware virtualization, Windows features and GPU drivers may still require manual action.

## Guest Tools: clipboard, files and shared folders

Guest Tools shares the clipboard between Windows and macOS while the VM's window is in front, text and files, and mounts folders of this PC in macOS.

1. Start the VM and log in to macOS.
2. In Manager, turn on **Enable Guest Tools integration for this VM** and click **Install Guest Tools…**. An install disk appears in macOS.
3. In macOS, open the disk and double-click **Install Weims Guest Tools**. It installs for the current user, pairs with this VM and ejects the disk. Nothing is typed.

Copy on one side, paste on the other. Text up to 4 MiB is carried, and what a password manager marks as sensitive stays out of the clipboard history on the other side. A newer Manager updates Guest Tools in macOS by itself. To remove it, run **Uninstall Weims Guest Tools.command** from the install disk. The CLI has the same functions: `tools-enable`, `tools-install`, `tools-status`.

### Set the macOS time zone

In the macOS menu bar, open **Weims Guest Tools → Time Zone…** (Guest Tools 0.4.0 or later). The current macOS time zone stays in effect until you choose a different one and click **Apply**. Approve the change in macOS with an administrator account.

**Use Windows time zone** reads the host's time zone once from a connected Manager that supports it. **Choose manually** also works offline. Search by city, time zone name (such as `Asia/Shanghai`) or UTC offset. Guest Tools does not change the time zone again at login or on reconnect. If macOS switches back, turn off automatic time zone selection in **System Settings → General → Date & Time**. You can leave automatic date and time on.

### Copying and pasting files

Copy files or folders in Explorer, click into the VM's window and paste in Finder. Or copy in Finder, switch to Windows and paste in Explorer. **Copy and paste files between Windows and macOS** under Guest Tools switches this on and off; it is on unless you switch it off, and works while the clipboard is shared.

- **Windows to macOS.** Nothing is sent when you copy. macOS reads the files from this PC when you paste, so there is no limit on size and Finder shows its usual progress. macOS can read what you copied and what is in a copied folder, and nothing beside it. The last three copies stay readable. Files on a network location are left out, and so is what exceeds eight different folders in one copy; Manager says how many items were left out.
- **macOS to Windows.** Explorer pastes only files that are on this PC, so they are fetched when you leave the VM's window, up to 256 MiB for one copy. Manager shows how far the fetch is under the Guest Tools status; paste when it is done. For more than 256 MiB use a shared folder. Symbolic links are left out, and a character that Windows does not allow in a name becomes an underscore. The fetched files stay in the VM's `state\transfers` folder until the next ones arrive or the VM stops.

Files that are cut in Explorer are treated as copied. Dragging files into or out of the VM's window is not supported.

### Shared folders

Under **Guest Tools → Shared folders**, click **Share a folder…** and choose a folder on this PC. While the VM runs, Guest Tools mounts it in macOS under `/Volumes` and puts a link to it into the folder **Weims Shared Folders** in your macOS home folder; the Guest Tools menu in the menu bar opens it too. A folder is there about a second after it is shared. Finder's sidebar does not list the folders: it would show their server's address, which leads to no folders. Tick **Read-only** to keep macOS from changing a folder. The list can be changed while the VM runs; the folders disconnect for a moment and come back.

The folders are for exchanging documents, installers and source files. They are not a macOS disk: symbolic links are not supported, and apps or Xcode projects should not be kept there. Finder leaves `.DS_Store` files in folders it has shown. A link inside a shared folder that leads out of it is closed to macOS. The first time an app in macOS opens a shared folder, macOS asks whether it may access files on a network volume.

Nothing in Windows is changed for this: no Windows share is created, no administrator rights are needed and the firewall is not touched. Manager's own component serves the folders on this PC's loopback address, under a name and password it makes up anew each time.

**Upload limit** is the most that macOS may send to this PC per second, into shared folders and when copied files are fetched. It is 0, no limit, unless you set one; set one if the VM's picture stutters while macOS writes large files. From the command line: `tools-share --folder D:\Work [--name Work] [--access read]`, `tools-unshare --name Work`, `tools-upload-limit --mib 12`.

## USB devices

The **USB** page gives this PC's USB devices to the running VM. An iPhone or iPad is given as itself: macOS sees it as if it were plugged into a Mac, it shows up in Finder for syncing and backups, and in Xcode for device debugging. A USB stick or disk is given as a disk: Windows keeps its own driver and lets go of the disk, and macOS sees a USB disk with the same contents, at the disk's own speed. USB 3 enclosures that use UAS work this way too.

![An iPhone given to the VM, in Finder](docs/images/usb-iphone-finder.webp)

1. Start the VM and open the **USB** page.
2. For a stick or a disk, **How the device is given** offers **As a disk**, the default, or **As a USB device**. A USB 3 UAS disk goes only as a disk.
3. Click **Give to the VM** beside the device and approve Windows' administrator prompt.
4. If Manager asks, unplug the device and plug it in again. macOS switches an iPhone's or iPad's mode itself.
5. When you are done, eject a disk in macOS first, then click **Give back to Windows**. Stopping the VM gives the devices back too.

While the VM has a device, Windows cannot use it; Windows' own drivers come back when the device is given back. Close what uses a stick or a disk in Windows before giving it; Manager says so if something still does. A disk that Windows itself or the VM's own files are on cannot be given. A stick given as a USB device needs to be unplugged and plugged in again after ejecting it in macOS before Windows sees it. Hubs, keyboards, mice and Bluetooth adapters cannot be given. A VM takes up to 4 devices at a time. From the command line: `usb-list`, `usb-attach --config … --device NAME [--as disk|usb] [--read-only]`, `usb-detach`, `usb-repair`. Details are in the [1.4.0 release notes](docs/release-1.4.0.md).

## Build from source

The source tree builds its runtime from upstream [Reims vGPU](https://github.com/steelbrain/reims-vgpu), which supports Windows hosts itself, with one patch for the window and one for QEMU, which adds the device for the media keys and carries fixes upstream made after the pinned revision. Its boot image tool, reims-util, gets one more, which adds the MacBook Pro. Releases since 1.2.0 ship the runtime built this way.

What it changes for a VM, compared with 1.1.1:

- macOS's resolution follows the window: resize the window and the image fills it. The fixed and compatibility display modes are gone.
- The guest has sound output.
- Captured input is released with Ctrl+Alt+Win.
- A VM made with an earlier version gets its OpenCore image made again at its first start, with the new runtime's drivers and the same Mac identity. The previous image stays beside it as `OpenCore.img.previous`.
- The GPU needs Vulkan 1.3.

Install [Git for Windows](https://git-scm.com/downloads/win), [PowerShell 7](https://github.com/PowerShell/PowerShell/releases), [MSYS2](https://www.msys2.org/) in a path without spaces, and the [.NET 10 SDK](https://dotnet.microsoft.com/download). Then, in PowerShell 7:

```powershell
git clone https://github.com/H0yeR404/weims-vgpu.git
cd weims-vgpu
$env:WEIMS_MSYS2 = "C:\msys64"
pwsh -File scripts/fetch.ps1
pwsh -File scripts/build.ps1
pwsh -File manager/build.ps1 -SelfContained
./manager/artifacts/Weims-Manager/Weims.Manager.exe
```

`fetch.ps1` fetches the pinned upstream sources and applies the patch. `build.ps1` runs upstream's own installer in MSYS2's CLANG64 environment, which installs the MSYS2 packages and the Rust toolchain it needs, and assembles `build/weims-runtime`. Manager started from the checkout uses that folder. A first build took about ten minutes on the tested host. [Building from source](docs/reproduce.md) has the details, the tests and release packaging.

## Tested environment

> **Compatibility note:** This project has only been tested and confirmed working on the machine listed below. Other devices are theoretically supported, but compatibility and successful operation require actual testing.

| Component | Configuration |
| --- | --- |
| Laptop | Lenovo Legion Y9000P IRX8H (82WQ) |
| Host OS | Windows 11 Pro for Workstations, x86_64 |
| Windows build | 10.0.26300.9550 |
| CPU | Intel Core i9-13900HX |
| GPU | NVIDIA GeForce RTX 4090 Laptop GPU |
| Host RAM | 95.81 GiB |
| Host display | CU34G4 external monitor, 3440 × 1440 at 180 Hz |
| Host shell | PowerShell 7.6.9 |
| Virtualization / graphics | WHPX / Vulkan, shared guest-memory graphics path |
| Tested guest | macOS Tahoe, 8 vCPUs, 32 GiB RAM, 200 GiB virtual system disk |
| Guest resolution | 1920 × 1080 |

This is the tested machine, not a minimum or recommended specification. Host display refresh rate is separate from guest rendering FPS. The host's existing PowerShell version is also separate from the pinned PowerShell 7.7.0 package used by automatic setup when needed.

The 1.2 runtime was run on this machine on 2026-11-24 and 25 with a macOS 26.7.2 guest: boot, graphics, free pointer, window resizing, sound and shutdown worked, and so did Guest Tools' clipboard, file copy and paste, and shared folders. One window-drag test gave 56 frames per second. The 1.3.0 runtime, on the newer upstream code, was run here on 2026-12-07: boot, graphics, the free pointer, click-to-capture, the system keys, Shut down now and shutdown worked, and the frame counter read 29 frames per second at the login window. This says nothing about long-term stability or other GPUs. The [validation record](docs/validation.md) lists what was tested and what was not.

## Upstream and licensing

This project is built on upstream [Reims vGPU](https://github.com/steelbrain/reims-vgpu). Its goal is to let you try and use a macOS virtual machine on Windows with one click.

Upstream projects used:

- **[Reims vGPU](https://github.com/steelbrain/reims-vgpu)**: the virtual graphics device, its macOS guest drivers and the host window.
- **[metal2vulkan](https://github.com/steelbrain/metal2vulkan)**: translates Apple's Metal API and shaders to Vulkan.
- **[QEMU Reims](https://github.com/steelbrain/qemu-reims-vgpu)**: the QEMU build that carries the device.

Thanks to [steelbrain](https://github.com/steelbrain), the author of all three. This project is not an official upstream release.

Reims and metal2vulkan retain `GPL-2.0-or-later OR LGPL-3.0-or-later`; QEMU retains its original per-file licenses. Integration scripts and documentation use GPL-2.0-or-later. Read [LICENSE](LICENSE), [attribution and provenance](NOTICE.md), and the [license texts](licenses/). Apple software and third-party content shown in the screenshot are not licensed by this repository.
