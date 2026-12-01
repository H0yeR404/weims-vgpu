# Weims Manager 1.2.2

Stable release, marked Latest. It is 1.2.1 with a fix for shared folders and Guest Tools 0.3.1, and takes the place of the previews 1.2.2-pre.1 and 1.2.2-pre.2. It contains the Windows GUI and CLI and Guest Tools for macOS. The runtime stays 1.2.1.

## What is new

- **Shared folders that macOS would not mount.** On one host, a macOS 15 guest failed to mount every shared folder with "Authentication error (80)": after the share server's challenge, macOS logged off instead of answering with the password. The challenge carried the Windows computer's name, the only part of it that differs from one host to the next. The share server now gives every host the same name, WEIMS. The password is checked as before, so folders that mounted before still mount, and the computer's name is no longer sent to the guest. The user who reported the problem has confirmed that the folders mount now.
- **A reminder about File Sharing.** When a shared folder cannot be mounted and File Sharing is off in macOS, Guest Tools adds "“System Settings → General → Sharing → File Sharing” is off." to the reason. Manager shows it under the folder, and the Guest Tools menu in macOS shows it as an entry that opens the Sharing settings. The entry goes away once the folders mount. Guest Tools looks only when a folder fails to mount; mounting that works is unchanged.

## Installing and upgrading

Download `Weims-Manager-1.2.2-Setup-x64.exe`, or extract `Weims-Manager-1.2.2-win-x64.zip`.

Users of 1.1.0 and later can use **Software updates → Check for updates → Update now**. Users of 1.0.1 download the installer once by hand. Close VMs and other Manager windows first: a VM keeps the share server it was started with.

The previews 1.2.2-pre.1 and 1.2.2-pre.2 are offered this release too. It installs as **Weims Manager** beside **Weims Manager Preview** and uses the same settings and VMs; the preview can then be uninstalled.

Guest Tools in macOS updates itself to 0.3.1 the first time the VM runs with this version; nothing has to be installed by hand.

The runtime is 1.2.1; coming from 1.2.1 there is nothing new to download. Coming from 1.2.0, click **Update runtime now** at the top of Manager for the Windows key as Command, full screen while the VM runs and the MacBook Pro model. A runtime older than 1.2.0 must be updated before VMs can start.

## Known issues

- Files cannot be dragged into or out of the VM's window, and this version cannot pass USB devices through yet.
- macOS names the GPU "AMD - " and the name of this PC's GPU, on every PC. The runtime's graphics driver does this on purpose: macOS and some apps choose their paths by the vendor in the name.

## Validation

Automated, on this version's build: 138 core checks, 88 for the WPF interface, 31 for update selection, 345 for the broker and 27 integration checks, the last two groups against the built QEMU without a guest.

With a real guest, on 1.2.2-pre.2, whose broker and Guest Tools are the ones in this release (macOS 26.7.2, File Sharing off, one Windows 11 host with an NVIDIA GPU): Guest Tools updated itself from 0.3.0 to 0.3.1; a shared folder mounted through the new share server; a mount that failed (its Windows folder renamed for the test) showed the reminder in the helper's log, in Manager's status and in the menu, whose entry opened the Sharing settings; after the folder was back the mount came back and the entry went away. Not run with a guest on the 1.2.2 build itself. Not tested: a failed mount with File Sharing on, the Chinese wording, Intel and AMD GPUs. The macOS 15 guest is the reporter's; we have not run one ourselves. The [validation record](validation.md) has the details.

The installer and the ZIP have SHA256 checksums. The runtime and its corresponding source archive are those attached to [1.2.1](https://github.com/H0yeR404/weims-vgpu/releases/tag/v1.2.1).
