# Weims Manager 1.2.2-pre.2

Second preview of 1.2.2. It adds Guest Tools 0.3.1, which says when macOS's own File Sharing is off as a shared folder fails to mount, and keeps the shared folders fix of 1.2.2-pre.1. Stable 1.2.1 remains Latest.

## New

- **A reminder about File Sharing.** When a shared folder cannot be mounted and File Sharing is off in macOS, Guest Tools adds "“System Settings → General → Sharing → File Sharing” is off." to the reason. Manager shows it under the folder, and the Guest Tools menu in macOS shows it as an entry that opens the Sharing settings. The entry goes away once the folders mount. Guest Tools looks only when a folder fails to mount; mounting that works is unchanged.

## Also in this preview (from 1.2.2-pre.1)

- **Shared folders that macOS would not mount.** On one host, a macOS 15 guest failed to mount every shared folder with "Authentication error (80)": after the share server's challenge, macOS logged off instead of answering with the password. The challenge carried the Windows computer's name, the only part of it that differs from one host to the next. The share server now gives every host the same name, WEIMS. The password is checked as before, and the computer's name is no longer sent to the guest.

## Installing

Download `Weims-Manager-1.2.2-pre.2-Setup-x64.exe`, or extract `Weims-Manager-1.2.2-pre.2-win-x64.zip`. The preview installs as **Weims Manager Preview** beside a stable installation and uses the same settings and VMs; 1.2.2-pre.1 finds it under **Software updates → Check for updates**. Quit Manager and shut down running VMs first: a VM keeps the broker it was started with.

Guest Tools in macOS updates itself to 0.3.1 the first time the VM runs with this version; nothing has to be installed by hand. The runtime is 1.2.1; there is nothing new to download.

## Known issues

- The shared folders fix has not yet been confirmed on the macOS 15 guest that showed the problem.
- Files cannot be dragged into or out of the VM's window, and USB devices cannot be passed through yet.
- macOS names the GPU "AMD - " and the name of this PC's GPU, as in 1.2.1.

## Validation

Automated: core, update selection and broker checks.

With a real guest (macOS 26.7.2, File Sharing off, one Windows 11 host with an NVIDIA GPU): Guest Tools updated itself from 0.3.0 to 0.3.1; a shared folder mounted through this version's share server; a mount that failed (its Windows folder renamed for the test) showed the reminder in the helper's log, in Manager's status and in the menu, whose entry opened the Sharing settings; after the folder was back the mount came back and the entry went away. Not tested: a failed mount with File Sharing on, the Chinese wording, a macOS 15 guest.
