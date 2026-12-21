# Weims Manager 1.3.1

## Quick Start — Windows · 1.3.1

> The manager is still under development. Automatic preparation has reached the Tahoe recovery menu on the test host; a complete fresh installation to the desktop has not been validated.

Requirements: Windows 10 2004+/11 x64, BIOS/UEFI virtualization, **Windows Hypervisor Platform (WHPX)** enabled (restart Windows after enabling it), and a GPU and driver supporting Vulkan 1.3. Enable WHPX in **Turn Windows features on or off**. The app does not enable firmware virtualization or Windows features for you. WSL2, MSYS2, Rust and the .NET SDK are **not needed for the packaged app**. Internet access to GitHub, Apple and upstream download servers is required.

> **Windows 10:** up to 1.2.2, VMs could fail to start there with `WHPX: Failed to create a virtual processor, hr=80070057`. Runtimes since 1.2.3 carry upstream's fix for it. We have no Windows 10 host and have not checked it ourselves: if a VM still does not start there, please open an issue with the VM's log.

### Install and create a VM

1. Download `Weims-Manager-1.3.1-Setup-x64.exe` from the [release](https://github.com/H0yeR404/weims-vgpu/releases/tag/v1.3.1), or extract the portable ZIP. The installer and app use the Weims icon. The installer uses the stable Weims Manager application folder. English and the light appearance are the defaults; change the appearance at the top right and the language at the bottom of the sidebar, both at once.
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

[1.3.1 release notes](https://github.com/H0yeR404/weims-vgpu/blob/v1.3.1/docs/release-1.3.1.md). This version comes with runtime 1.3.0, built on the current upstream Reims vGPU, the same as 1.3.0. After upgrading from an earlier version, shut down your VMs and click **Update runtime now** at the top of Manager: Shut down now and the frame rate under Live performance need the new runtime. A runtime older than 1.2.0 must be updated before VMs can start.

## Appearance, language and updates

Choose the appearance at the top right of Manager. **Light**, the default, and **Dark** show the panels plain, in the colours of VS Code's default light and dark themes. **Snow** and **Shadow** lay frosted-glass panels over a snow picture and a shadow one. **Custom picture** asks for a picture of your own (JPEG, PNG, BMP, GIF, TIFF or WebP, up to 64 MB) and lays the glass of Snow or of Shadow over it, whichever suits its brightness; the button beside the picker chooses another. Manager keeps a copy of the picture, so the original can be moved or deleted. Updating to 1.3.1 puts Manager on Light once; choose your appearance again after it. The current window and open setup windows change immediately; the choice is saved without restarting or discarding unsaved configuration. The app icon follows the appearance: dark with Dark, Shadow and a dark custom picture, light otherwise, in the window, on the taskbar and on Weims's Start menu, desktop and pinned taskbar shortcuts. Windows high contrast takes precedence and shows plain system colours without a picture. English remains the default language. English, Simplified Chinese and Japanese switch immediately at the bottom of the sidebar, the messages Manager gives included.

In **Software updates → Check for updates**, read the release notes and select **Update now**. The official installer is downloaded and SHA256-verified. Close all QEMU VMs and other Manager windows before installation; only the software update restarts Manager. Users of 1.1.0 and later can update to 1.3.1 through their existing updater, and the previews are offered it too. Users of 1.0.1 need to download the installer manually once.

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
