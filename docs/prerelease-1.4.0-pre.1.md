# Weims Manager 1.4.0-pre.1

First preview of 1.4.0. USB devices of this PC can be given to the VM: an iPhone or iPad for Finder and Xcode, or a USB stick. An earlier version of Manager can be installed again from Software updates. Stable 1.3.1 remains Latest.

## New

- **USB devices for the VM.** The new **USB** page lists this PC's USB devices. **Give to the VM** hands one to the running VM, and macOS sees it as if it were plugged into a Mac; **Give back to Windows** returns it.
  - Each time a device is given, Windows asks once for an administrator's approval.
  - While the VM has a device, Windows cannot use it. When you give it back or the VM stops, Windows' own drivers are put back by themselves.
  - **iPhone and iPad.** If Manager asks, unplug the device and plug it in again. macOS switches the device's mode itself. Finder (sync, backups) and Xcode's device debugging work.
  - **USB sticks.** Close what uses the stick in Windows first. After ejecting it in macOS, unplug it and plug it in again for Windows to see it.
  - Hubs, keyboards, mice, Bluetooth adapters and USB 3 disks that use UAS cannot be given; the page says why. A VM takes up to 4 devices at a time.
  - A device can be unplugged at any time; Windows uses it as before when it is plugged in again.
  - If a connection did not end properly, for example because Windows shut down while the VM had a device, the page shows **Repair**: click it.
  - Command line: `usb-list`, `usb-attach --device`, `usb-detach --device`, `usb-repair`.
- **Install another version.** **Software updates → Install another version** lists the releases on GitHub older than the installed one, in the chosen channel, and installs the one you pick. Its installer is checked against its SHA256 like an update. VMs, disks and settings stay as they are. Going back from this preview to a stable release uninstalls Weims Manager Preview and sets the update channel to Stable.
- **The VM last run is selected.** With several VMs, Manager opens with the one that was started most recently.

## How USB works

The VM's QEMU gets a `usb-redir` port for each device, and Manager's own program `Weims.Usb.exe` carries the device's traffic between it and Windows. For the time a device is given, the driver `libusb0.sys` of libusb-win32 1.4.0.2 (signed, GPL) is set as a filter on that device only, and Windows' own functions of it are disabled. When the device is given back, both are undone and the driver is removed from Windows again. The administrator part accepts only the driver file it was built with, checked by its SHA256.

## Installing

Download `Weims-Manager-1.4.0-pre.1-Setup-x64.exe`, or extract `Weims-Manager-1.4.0-pre.1-win-x64.zip`. The preview installs as **Weims Manager Preview** beside a stable installation and uses the same settings and VMs. Quit Manager and shut down running VMs first.

The runtime stays at 1.3.0; USB devices work with it, and there is nothing to update. Guest Tools stays at 0.3.2.

## Known issues

- USB 3 disks that use UAS cannot be given to the VM.
- A USB stick wrote about 2 MB/s in our test; we have not found out whether the stick or the forwarding is the slow part.
- Cameras, sound devices and Android phones have not been tried.
- Installing or uninstalling Manager ends the USB connections of running VMs; the devices go back to Windows.
- While macOS has the system keys, Alt+Tab does not leave the VM. Click another window, or press Ctrl+Alt+Enter to leave full screen.
- Files cannot be dragged into or out of the VM's window.

## Validation

Automated checks on this version's sources:
- 183 core checks;
- 43 checks of update selection, the earlier versions among them;
- 148 checks of the WPF interface, the USB page and the earlier versions among them;
- 9 checks of the update hand-over, going back from a preview included;
- 80 checks of the USB forwarding, and 86 against the runtime's QEMU without a guest.

With real devices, on one Windows 11 host with a macOS 26 guest:
- a USB stick: given from the command line, a 64 MB file written and read back in macOS, given back;
- an iPhone 16 Pro (iOS 27.2.1): given from the USB page, shown in Finder, Xcode installed and launched an app on it, given back, unplugging it while the VM had it;
- an iPad Air (5th generation, iPadOS 27.2.1): given from the USB page, shown in Finder, used from Xcode, given back and repaired.

The installer of this preview, and going back from it: installed beside a stable 1.3.1, then **Install another version → 1.3.1** downloaded 1.3.1 from GitHub, installed it, started it, uninstalled the preview and kept the stable channel.

Not tested: Android phones, cameras, sound devices and other USB devices; an update from an installed version to this preview; guests other than macOS 26; Windows 10.

The installer and the ZIP have SHA256 checksums.
