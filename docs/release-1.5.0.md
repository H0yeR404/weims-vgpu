# Weims Manager 1.5.0

[English](release-1.5.0.md) · [简体中文](release-1.5.0.zh-CN.md) · [日本語](release-1.5.0.ja.md)

[Download](https://github.com/H0yeR404/weims-vgpu/releases/download/v1.5.0/Weims-Manager-1.5.0-Setup-x64.exe) · [ZIP](https://github.com/H0yeR404/weims-vgpu/releases/download/v1.5.0/Weims-Manager-1.5.0-win-x64.zip) · [SHA-256](https://github.com/H0yeR404/weims-vgpu/releases/download/v1.5.0/SHA256SUMS-1.5.0.txt)

## Try macOS trackpad gestures

Shut down all VMs and close Manager before running `Weims-Manager-1.5.0-Setup-x64.exe`. Manager downloads and verifies runtime 1.5.0 with gesture support from GitHub. Choose **One-click setup** on a new installation. If Manager installed your previous runtime, choose **Update runtime now**. Manager keeps paths you selected manually.

Use a Windows Precision Touchpad on Windows 11 with gesture forwarding support. Start the VM, click its window and choose gestures in **System Settings → Trackpad** in macOS. Try pinching to zoom in Safari or swiping up to open Mission Control.

Gestures are on by default for VMs without a saved preference. If you turned them off, shut down the VM and turn them back on under **Display & Input**. Adding a finger during a drag no longer sends a second click. Gesture forwarding pauses while the pointer is locked.

## Choose a time zone in macOS

Open **Weims Guest Tools → Time Zone…** in the macOS menu bar. Choose **Use Windows time zone** to read the host setting once, or search by city, time zone name or UTC offset. The time zone changes after you click **Apply** and authorize the change in macOS. Signing in again does not resync it.

The included Guest Tools 0.4.1 matches complete UTC offsets exactly. You can close the window while waiting for authorization. The wait ends after two minutes. Closing the window cannot undo an approved change. Reopen the panel to see the current time zone.
