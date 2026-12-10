# Weims Manager 1.4.0

Stable release, marked Latest. USB devices of this PC can be given to the VM: an iPhone or iPad for Finder and Xcode, and USB sticks and disks, USB 3 enclosures included, as disks. Light and Dark have their own icons, and an earlier version of Manager can be installed again. It contains the Windows GUI and CLI and Guest Tools for macOS, and comes with runtime 1.3.0 and Guest Tools 0.3.2.

## What is new

- **USB devices for the VM.** The **USB** page lists this PC's USB devices. **Give to the VM** hands one to the running VM; **Give back to Windows** returns it.
  - Each time a device is given, Windows asks once for an administrator's approval.
  - While the VM has a device, Windows cannot use it. When you give it back or the VM stops, Windows has it again by itself.
  - **iPhone and iPad** are given as themselves, and macOS sees them as if they were plugged into a Mac. If Manager asks, unplug the device and plug it in again; macOS switches its mode itself. Finder (sync, backups) and Xcode's device debugging work.
  - **USB sticks and disks** are given as a disk. Windows keeps its own driver and lets go of the disk, and macOS sees a USB disk with the same contents, at the disk's own speed. USB 3 enclosures that use UAS work this way too. A stick or a disk that is not UAS can also be given as a USB device: choose it under **How the device is given**.
  - Close what uses a stick or a disk in Windows before giving it; Manager says so if something still does. Eject a disk in macOS before giving it back; Manager asks.
  - A disk that Windows itself or the VM's own files are on cannot be given, nor a card reader without a card. Hubs, keyboards, mice and Bluetooth adapters cannot be given; the page says why. A VM takes up to 4 devices at a time.
  - A device can be unplugged at any time; Windows uses it as before when it is plugged in again.
  - If a connection did not end properly, for example because Windows shut down while the VM had a device, the page shows **Repair**: click it.
  - Command line: `usb-list`, `usb-attach --device NAME [--as disk|usb] [--read-only]`, `usb-detach --device NAME`, `usb-repair`. `--read-only` gives a disk that macOS can read but not change.
- **Icons for Light and Dark.** Light and Dark show their own icons, in the colours of VS Code's default themes. Snow and a light custom picture keep the light icon, Shadow and a dark custom picture the dark one. The window, the taskbar and Weims's shortcuts follow the appearance.
- **Install another version.** **Software updates → Install another version** lists the releases on GitHub older than the installed one, in the chosen channel, and installs the one you pick. Its installer is checked against its SHA256 like an update. VMs, disks and settings stay as they are.
- **The VM last run is selected.** With several VMs, Manager opens with the one that was started most recently.
- **No VM yet.** Before a VM is imported, the overview says so.

## How USB works

- **A device given as itself.** The VM's QEMU gets a `usb-redir` port for the device, and Manager's own program `Weims.Usb.exe` carries the device's traffic between it and Windows. For the time the device is given, the driver `libusb0.sys` of libusb-win32 1.4.0.2 (signed, GPL) is set as a filter on that device only, and Windows' own functions of it are disabled. When the device is given back, both are undone and the driver is removed from Windows again. The administrator part accepts only the driver file it was built with, checked by its SHA256.
- **A disk.** The administrator part locks and dismounts the disk's volumes, takes a fixed disk offline for the session (not permanently), and serves the whole disk over NBD on a socket in `%ProgramData%\Weims\usb` that only your account can open. The VM's QEMU gets a virtual USB disk (`usb-bot` with `scsi-hd`) that reads from it. Nothing is installed in Windows for a disk. When the disk is given back, the VM stops, or the disk is unplugged, the volumes come back.

## Installing and upgrading

Download `Weims-Manager-1.4.0-Setup-x64.exe`, or extract `Weims-Manager-1.4.0-win-x64.zip`.

Users of 1.1.0 and later can use **Software updates → Check for updates → Update now**. Users of 1.0.1 download the installer once by hand. Close VMs and other Manager windows first.

Coming from **1.4.0-pre.1**: the update installs 1.4.0 as **Weims Manager**, beside **Weims Manager Preview**, with the same settings and VMs. Afterwards, uninstall Weims Manager Preview in Windows Settings → Apps, and set the update channel back to Stable under Software updates if you do not want previews.

The runtime stays at 1.3.0; USB devices and disks work with it. If Manager already uses runtime 1.3.0, there is nothing to update. Coming from an earlier version, shut down your VMs and click **Update runtime now** at the top of Manager. Guest Tools stays at 0.3.2; nothing changes in macOS.

## Known issues

- Giving a disk back without ejecting it in macOS is like pulling a stick out: what macOS had not yet written is lost, and the volume may need repairing.
- In our test a USB 3 hard disk given as a disk read at about 130 MB/s in macOS and wrote at about 56 MB/s.
- A USB stick wrote about 2 MB/s in macOS whichever way it was given; the same stick writes about 5 MB/s in Windows.
- Cameras, sound devices and Android phones have not been tried.
- Installing or uninstalling Manager ends the USB connections of running VMs; the devices go back to Windows.
- While macOS has the system keys, Alt+Tab does not leave the VM. Click another window, or press Ctrl+Alt+Enter to leave full screen.
- Files cannot be dragged into or out of the VM's window.

## Validation

Automated checks on this version's sources:
- 192 core checks;
- 43 checks of update selection;
- 156 checks of the WPF interface, the USB page, the icons and the overview without a VM among them;
- 9 checks of the update hand-over;
- 185 checks of USB: the NBD server's protocol, `qemu-img` reading and writing through it, the choice of which disks may be given, plugging virtual disks into the runtime's QEMU, and the USB forwarding;
- 28 checks, run as administrator, of letting go of a virtual hard disk and getting it back;
- 37 integration checks against the runtime's QEMU.

With real devices, on one Windows 11 host with a macOS 26 guest:
- a USB stick (Kingston DataTraveler) given as a disk: files read and written with the same SHA-256 on both sides; refused while a file on it was open in Windows; pulled out while the VM had it; the administrator part ended by force; the VM shut down while it had the stick; given as a USB device;
- a USB 3 hard disk in a UAS enclosure (Seagate Expansion, 4 TB): read-only and read-write, a 1.5 GB file read with the same SHA-256 as in Windows, 2 GiB written and read back;
- an iPhone 16 Pro and an iPad Air (5th generation): given from the USB page, shown in Finder, Xcode installed and launched an app, given back.

Not tested: Windows sleep or macOS sleep while the VM has a disk; APFS on a given disk; two disks at once; giving a disk back from Manager without ejecting it in macOS (ending the administrator part by force left the volume marked as not cleanly unmounted, as pulling a stick out does); Android phones, cameras, sound and other USB devices; guests other than macOS 26; Windows 10.

The [validation record](validation.md) has the details. The installer and the ZIP have SHA256 checksums.
