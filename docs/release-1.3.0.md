# Weims Manager 1.3.0

Stable release, marked Latest. Manager has a new look, shows what a running VM takes of this PC, speaks Japanese, can shut macOS down at once and looks for updates by itself. The runtime moves to the current upstream Reims vGPU. It contains the Windows GUI and CLI and Guest Tools for macOS, and comes with runtime 1.3.0 and Guest Tools 0.3.2.

## What is new

- **A new look.** Manager's panels are frosted glass over a picture: snow in the light appearance, shadow in the dark one. **Light** and **Dark** are at the top right, and the language is at the bottom of the sidebar. Buttons and fields are rounded boxes. The questions and notices Manager asks and gives, such as a forced stop or an operation that did not complete, are its own cards in its theme and language instead of Windows message boxes. Windows high contrast shows plain system colours without the picture.
- **A new icon that follows the appearance.** The light icon is the default; with **Dark** the window, the taskbar, and Weims's Start menu, desktop and pinned taskbar shortcuts show the dark one.
- **Live performance.** While a VM runs, **Overview → Live performance** shows once a second its CPU against the VM's processors, its GPU as Task Manager shows it for QEMU, the memory QEMU holds, and the frames the VM's window shows a second. The frame rate needs runtime 1.3.0.
- **Japanese.** Manager, its messages and the installer can be in Japanese, beside English and Simplified Chinese.
- **Shut down now.** A button beside **Shut down**, and `shutdown-now` in the CLI, shut macOS down at once without asking about unsaved documents; unsaved work is lost. Use it when macOS does not answer **Shut down**, for example in Setup Assistant. It needs runtime 1.3.0.
- **Automatic update checks.** Manager checks the chosen update channel when it opens and once a day while it stays open. A new version puts a red dot beside **Software updates** in the sidebar until that page is opened; each version is pointed out once. **Check for updates automatically** on the same page turns this off.
- **Runtime 1.3.0.** The runtime is built from upstream Reims vGPU `abc5591f0`, with Weims's own changes on top: the free pointer and click-to-capture as before, the system keys and media keys, the MacBook Pro model, and a frame counter for Live performance.

## Installing and upgrading

Download `Weims-Manager-1.3.0-Setup-x64.exe`, or extract `Weims-Manager-1.3.0-win-x64.zip`.

Users of 1.1.0 and later can use **Software updates → Check for updates → Update now**. Users of 1.0.1 download the installer once by hand. Close VMs and other Manager windows first.

This version comes with runtime 1.3.0. Shut down your VMs and click **Update runtime now** at the top of Manager. A VM gets its boot image made again at its first start on the new runtime, with the new graphics drivers and the same Mac identity; the previous image stays beside it as `OpenCore.img.previous`. VMs still start on runtime 1.2.0 and later, without Shut down now and the frame rate; an older runtime must be updated first.

Guest Tools stays at 0.3.2; nothing changes in macOS.

## Known issues

- Shut down now does nothing in the first start of a VM after the runtime update; it works from the second start.
- The frame rate counts the frames the VM's window shows. It stays low while nothing on screen changes, and it is not a measure of what the GPU could draw.
- While macOS has the system keys, Alt+Tab does not leave the VM: click another window, or press Ctrl+Alt+Enter to leave full screen. Ctrl+Alt+Del and Win+L are always Windows's, and so are the brightness keys.
- The microphone is Windows' default recording device; another one cannot be chosen.
- In a shared folder, symbolic links and hard links cannot be made.
- The host's camera cannot be given to the VM, files cannot be dragged into or out of the VM's window, and USB devices cannot be passed through yet.

## Validation

Automated, on this version's sources: 169 core checks, 39 for update selection, 374 for the broker, 131 checks of the WPF interface and 28 integration checks; the broker and integration groups ran against the built QEMU without a guest. In the runtime, upstream's window tests with the new frame counter.

With a real guest (macOS 26, one Windows 11 host with an NVIDIA GPU), on runtime 1.3.0 built from the same sources: the boot image made again at the first start, boot and graphics, the free pointer, click-to-capture, the system keys, Shut down now, shutdown, and the frame counter, 29 frames a second at the login window. The appearances, languages, the icons on the window and the taskbar, and the dialogs were looked at in Manager.

Not tested on runtime 1.3.0: Guest Tools in a guest (clipboard, files, shared folders), a window-drag frame rate, creating a VM and installing macOS, Windows 10, Intel and AMD GPUs, high-DPI screens and high contrast, and the icons of an installed Manager's shortcuts. The [validation record](validation.md) has the details.

The installer, the ZIP, the runtime and its corresponding source archive have SHA256 checksums.
