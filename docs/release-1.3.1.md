# Weims Manager 1.3.1

Stable release, marked Latest. Manager gets five appearances: plain Light and Dark in the colours of VS Code's default themes, the Snow and Shadow pictures of 1.3.0, and a picture of your own. Everything else is as in 1.3.0. It contains the Windows GUI and CLI and Guest Tools for macOS, and comes with runtime 1.3.0 and Guest Tools 0.3.2.

## What is new

- **Five appearances.** The picker at the top right of Manager offers:
  - **Light**, the default, and **Dark**: the panels without a picture, in the colours of VS Code's default light and dark themes.
  - **Snow** and **Shadow**: the frosted glass over the snow and shadow pictures, as Light and Dark were in 1.3.0. They have these names in every language.
  - **Custom picture**: the glass over a picture you choose.
- **Custom picture.**
  - Choosing it the first time asks for a picture: JPEG, PNG, BMP, GIF, TIFF or WebP, up to 64 MB. The button beside the picker chooses another.
  - Manager keeps a copy of the picture, so the original can be moved or deleted.
  - Over a light picture the glass is Snow's, over a dark one Shadow's.
  - A photo is shown the right way up, and a picture larger than 3840 pixels is shown smaller.
- **Light after the update.** Manager 1.3.1 starts on Light once, whatever appearance was chosen before; choose yours again at the top right.
- **The icon** is the dark one with Dark, Shadow and a dark custom picture, and the light one otherwise.
- **Scroll bars.** Each page's scroll bar is at the right edge of the window instead of beside the page. The page keeps its width.

## Installing and upgrading

Download `Weims-Manager-1.3.1-Setup-x64.exe`, or extract `Weims-Manager-1.3.1-win-x64.zip`.

Users of 1.1.0 and later can use **Software updates → Check for updates → Update now**. Users of 1.0.1 download the installer once by hand. Close VMs and other Manager windows first.

The runtime stays at 1.3.0. If Manager already uses runtime 1.3.0, there is nothing to update. Coming from an earlier version:
1. Shut down your VMs.
2. Click **Update runtime now** at the top of Manager.

A VM gets its boot image made again at its first start on the new runtime, with the new graphics drivers and the same Mac identity. The previous image stays beside it as `OpenCore.img.previous`.

Guest Tools stays at 0.3.2; nothing changes in macOS.

## Known issues

- Shut down now does nothing in the first start of a VM after the runtime update; it works from the second start.
- The frame rate counts the frames the VM's window shows. It stays low while nothing on screen changes, and it is not a measure of what the GPU could draw.
- While macOS has the system keys, Alt+Tab does not leave the VM. Click another window, or press Ctrl+Alt+Enter to leave full screen. Ctrl+Alt+Del, Win+L and the brightness keys always stay with Windows.
- The microphone is Windows' default recording device; another one cannot be chosen.
- In a shared folder, symbolic links and hard links cannot be made.
- The host's camera cannot be given to the VM, files cannot be dragged into or out of the VM's window, and USB devices cannot be passed through yet.

## Validation

Automated checks on this version's sources:
- 169 core checks;
- 39 checks of update selection;
- 142 checks of the WPF interface, including:
  - the five appearances, their colours and icons;
  - refusing a file that is not a picture;
  - a light and a dark custom picture;
  - a picture shown smaller;
  - an unreadable saved picture falling back to Light;
  - an appearance saved by 1.3.0 not being read.

The appearances and a custom picture were also looked at in a test build on one Windows 11 host. The runtime is the 1.3.0 build, unchanged; its tests are in the [1.3.0 release notes](release-1.3.0.md).

Not tested:
- the update from an installed 1.3.0, and the shortcut icons it leaves;
- pictures in HEIC or JPEG XR;
- high-DPI screens and high contrast;
- Windows 10.

The [validation record](validation.md) has the details.

The installer, the ZIP, the runtime and its corresponding source archive have SHA256 checksums.
