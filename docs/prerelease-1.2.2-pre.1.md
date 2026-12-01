# Weims Manager 1.2.2-pre.1

Preview with one fix for shared folders. It is 1.2.1 with a change in the Guest Tools broker; Manager, the CLI, the runtime and the Guest Tools helper in macOS are those of 1.2.1. Stable 1.2.1 remains Latest.

## Fixed

- **Shared folders that macOS would not mount.** On one host, a macOS 15 guest failed to mount every shared folder with "Authentication error (80)". macOS reached the share server, received its challenge, and logged off instead of answering with the password. The share server put the Windows computer's name into that challenge, and that name is the only part of it that differs from one host to the next. It now gives every host the same name, WEIMS. The password is checked the same way as before, so folders that mounted before still mount. The computer's name is no longer sent to the guest either.

## Installing

Download `Weims-Manager-1.2.2-pre.1-Setup-x64.exe`, or extract `Weims-Manager-1.2.2-pre.1-win-x64.zip`. The preview installs as **Weims Manager Preview** beside a stable installation and uses the same settings and VMs. Quit Manager and shut down running VMs first: a VM keeps the broker it was started with.

Stable installations are offered stable releases only, so 1.2.1 users install this preview by hand. Nothing changes in macOS: after the VM starts from the preview, the helper receives new credentials and mounts the folders again.

The runtime is 1.2.1; there is nothing new to download.

## Known issues

- The fix has not yet been confirmed on the macOS 15 guest that showed the problem.
- Files cannot be dragged into or out of the VM's window, and USB devices cannot be passed through yet.
- macOS names the GPU "AMD - " and the name of this PC's GPU, as in 1.2.1.

## Validation

Automated: 345 broker checks, two of them new: a client that sends WEIMS as its domain logs on, and the challenge carries WEIMS and not the computer's name. The published files were compared with those of 1.2.1: only the broker's code differs. Not run with a guest for this version.
