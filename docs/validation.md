# Validation scope

## System keys, media keys and the microphone, 2026-12-05

Three additions asked for in Issue #11, checked on one Windows 11 host (NVIDIA GPU) with a macOS 26.7.2 guest, a runtime built from this tree and the Manager of this tree, the free pointer on: a **System keys** setting that gives the guest the keys Windows acts on itself (window patch), a USB consumer control for the media keys (`usb-media-keys`, the QEMU patch), and a setting that gives the guest the host's microphone.

- **Why the media keys need a device of their own.** With the volume keys sent to the guest's USB keyboard, macOS muted and did nothing for volume up and down. Two measurements say where that comes from. First, macOS's own volume works on the VM's sound device: with a tone of amplitude 0.1 playing in the guest, the peak of QEMU's audio session in Windows (read before Windows's own volume) was 0.1000 at volume 100, 0.0250 at 50, 0.0063 at 25, 0.0004 at 6, 0 muted and 0.1000 unmuted. Second, the keys are what macOS does not take: sent through QMP as the USB keyboard's keys, with a picture of the guest's screen 0.45 s after each, three presses of volume down and three of volume up raised no volume display, and each of two presses of mute raised it, muted and then unmuted at full. QEMU's USB keyboard has the HID Keyboard page only, whose usages for the three keys are all it can send; a keyboard's media keys are on the Consumer page.
- **Automated tests.** 134 tests of the window crate, 7 of them for this: when the guest has the system keys, what Print Screen becomes, who has the media keys and what each is sent as, and that every key the hook takes has something to send. 155 core checks, 17 of them for this: the microphone's device and what happens without a recording or an output device, the setting's values, the variable the window reads, and the media keys device, which a VM gets only when it is given the system keys and the runtime's QEMU has it. Also 31 update and 308 broker checks. Two WPF checks were added and not run.
- **The built QEMU without a guest.** The device took its place on the xHCI beside the keyboard and the tablet, QEMU kept running through a press of each of seven media keys, a second such device was refused, and the first could be unplugged and one plugged in again. The QEMU patch applied to a fresh checkout of the pinned commit and gave the files the build used.
- **By hand, by the project's owner.** On the first build of the day, which sent the volume keys to the USB keyboard: the microphone recorded and Print Screen opened macOS's screenshot tools, and the volume keys did not change the volume, which led to the measurements above. On the final build: the owner was given what to expect (the volume keys raise macOS's volume display and change its volume while Windows's stays, the playback keys go to macOS and not to a player in Windows, a click on another window gives the keys back to Windows, and Print Screen, Alt+Tab, Win+Tab and the microphone as before) and reported that the volume and playback keys took effect in macOS. The report did not go through the other points one by one.

Not checked: the **full screen only** choice and the **Keep for Windows** choice on the final build (a VM left at the default starts with the devices it had before, by the core checks; that was not tried in a guest again); the mode where a click captures input; a runtime without the media keys device under this Manager; guests other than macOS 26.7.2; keyboards whose volume keys are not key events in Windows; a VM with the install disk and four passed-through USB 2 devices at once, which with the media keys device would be one more than the controller's seven USB 2 ports; a build from a fresh checkout through `fetch.ps1`; Intel and AMD GPUs; and the release packages.

## Shared folders on a macOS 15 guest and the File Sharing reminder, 1.2.2, 2026-12-02

1.2.2 is 1.2.1 with two changes: the share server names itself WEIMS in its NTLM challenge instead of the Windows computer's name, and Guest Tools 0.3.1 says when macOS's File Sharing is off as a shared folder fails to mount.

- **Why the name.** A user's macOS 15 guest failed every mount with "Authentication error (80)". A trace of the share server on that host showed each connection negotiating, receiving the challenge and logging off, three times, without ever sending the answer that carries the password. The computer's name is the only part of the challenge that differs between hosts. The user confirmed afterwards that the folders mount on that guest with the fix.
- **Automated tests, on the 1.2.2 build.** 138 core, 88 WPF, 31 update, 345 broker and 27 integration checks, the last two groups against the built QEMU without a guest. Two broker checks cover the change: a client that sends WEIMS as its domain logs on, and the challenge carries WEIMS and not the computer's name.
- **A real guest, on 1.2.2-pre.2 (2026-12-01),** whose broker and Guest Tools are those of 1.2.2: macOS 26.7.2 with File Sharing off, on the host in the main README. Guest Tools updated itself from 0.3.0 to 0.3.1. A shared folder mounted through the new share server. With its Windows folder renamed, the mount failed and the reminder appeared in the helper's log, in Manager's status and in the Guest Tools menu, whose entry opened the Sharing settings; with the folder back, the mount came back and the entry went away.

Not checked: a guest on the 1.2.2 build itself, a macOS 15 guest of our own, a failed mount with File Sharing on, the Chinese wording of the reminder, Intel and AMD GPUs, and an update from an installed 1.2.1 or preview to 1.2.2.

## Mac models, 2026-11-29

Checked on one Windows 11 host (NVIDIA GeForce RTX 4090 Laptop GPU) with a macOS 26.7.2 guest, an installed system on a test copy of its disk, with a runtime built from this tree. The guest had no network: QEMU's user network in restricted mode.

- **Automated tests.** 138 core checks, 14 of them new: the arguments reims-util is given for a new VM of either model and for a change of model, the serial numbers kept for each model, what a runtime without the capability refuses. 88 WPF checks, one new: the model picker is on the hardware page. reims-util's own unit tests do not build on Windows, with or without the patch (one of them uses Unix-only calls), so the patched program was checked by running it: a MacBookPro16,1 image has a serial number and a logic board serial of that model's codes, an identity given comes back unchanged, and a model without a table is refused.
- **A change of model without a VM,** through `Weims.Cli model` on a made-up VM folder: iMac to MacBook Pro, back, and to the MacBook Pro again. Each model kept its own serial number, the UUID and the ROM stayed, the picker and SIP settings were carried over, the image replaced stayed as `OpenCore.img.previous`, and neither the output nor the configuration held a serial number. The runtime of 1.2.0 refused the MacBook Pro and left the image alone.
- **In the guest, one boot as each model, on the same disk.** macOS reported the model and its board (`Mac-CFF7D910A743CAAF` as the iMac20,1, `Mac-E1008331FDC96864` as the MacBookPro16,1), the three guest drivers were loaded, the display was Metal 3, and RgfxGate's AppleGVA preference was set. Upstream's `decode_md5` decoded five streams made with ffmpeg on the hardware decoder, every frame equal to ffmpeg's own decode, as each model: H.264 High at 720p and 1080p, HEVC Main at 720p and 1080p, HEVC Main 10 at 720p. A session that may take any decoder got the hardware one for all five. VideoToolbox listed a hardware H.264 encoder and no hardware HEVC encoder, as each model. As the MacBook Pro, macOS listed no battery.

| Stream | Frames a second, iMac20,1 | MacBookPro16,1 |
| --- | --- | --- |
| H.264 1080p | 418 | 444 |
| H.264 720p | 586 | 842 |
| HEVC 1080p | 317 | 267 |
| HEVC 720p | 260 | 273 |
| HEVC Main 10 720p | 252 | 266 |

One timed run a stream, of three decodes after the hashed one; the guest's window was 1616 × 1106 at the iMac's boot and 1920 × 1080 at the MacBook Pro's.

- **Back to the iMac** after the test: the VM's boot image presented the Mac it had presented before, in every field.

Not checked: the **Change model** button clicked by hand (the change was made with `Weims.Cli model`, which runs the same code); a VM installed from recovery as a MacBook Pro; signing in to an Apple Account as either model, the guest being offline; anything a MacBook's lid, battery or built-in display would do beyond the battery line above; frame rates of the desktop as a MacBook Pro; other macOS versions; Intel and AMD GPUs; the release packages.

## The Windows key and full screen while the VM runs, 2026-11-27

Checked on one Windows 11 host (NVIDIA GPU) with a macOS 26.7.2 guest, with a runtime built from this tree and the Manager of this tree, the free pointer on:

- **Automated tests.** 127 tests of the window crate, 9 of them new: who a Windows key belongs to from its down to its up, when the bar shows and hides and where its buttons are, and the chord for full screen. Also 124 core and 87 WPF checks.
- **By hand, by the project's owner, in one session.** The Windows key reached macOS as Command with the pointer inside the image and opened the Start menu with the pointer outside; Alt+Tab stayed Windows's. The window entered full screen and left it without a restart. The bar showed with the pointer at the top centre of the screen and hid again. The owner was given a list of steps (the chord, Manager's **Full screen / window**, the bar's two buttons, minimizing and coming back from the task bar) and reported all of it working. The window's log of that session shows one entry into full screen and one way out, so the three ways to switch were not each used both ways; which were used is not recorded.

Not checked: each way of switching full screen in both directions; several displays; a second host screen and screens of different scale; the mode where a click captures input, in full screen; a VM that starts borderless and then leaves full screen; games that lock the pointer; Intel and AMD GPUs; how long the session ran after a minimize (the freeze after a minimize reported in Issue #4 did not show, in one try); and the release packages.

## Moving from the 1.2.0-pre.1 runtime to 1.2.0, 2026-11-25

Tested with the 1.2.0 Manager build and the packaged runtime ZIP, on one Windows 11 host with a macOS 26.7.2 guest:

- The setup test program on the packaged ZIP: SHA-256, extraction, validation with the packaged QEMU, environment detection, and that a managed runtime of another version is reported, goes on to the catalog's download and stays in place when that is cancelled.
- A settings folder holding the real 1.2.0-pre.1 runtime as a Manager-installed runtime: `Weims.Cli start` refuses with the notice that the runtime must be updated, and starts nothing; `status` still works.
- The 1.2.0 runtime unpacked beside it under the catalog's name, after its checksum was compared with the catalog: the VM starts from it, the desktop shows, Guest Tools connects 39 s after the start command and both shared folders are mounted.
- The banner and the texts of a required update, in the UI tests.
- A runtime of 1.1.0-pre.1 in a folder of the user's own choosing: recognised as one that cannot be used and reported as a required update (the setup test program with `--old-runtime`; nothing was started). Before this was fixed, such a runtime was taken for an incomplete one, Manager went straight to the download, and no notice showed.
- A download answered with 404: the message names the package and its address, and nothing is left behind.

Not tested: the download of the runtime from the release page (it does not exist before the release), the banner's button and the dialog before a start clicked in a real Manager window, the updater taking a 1.1.1 installation to 1.2.0, and a fresh installation from recovery to the desktop on this runtime. A VM of an earlier version getting new boot files at its first start was tested on 2026-11-24 (below), not again with the packaged runtime.

## File copy and paste, 2026-11-25

Copy and paste of files between Windows and macOS was checked on the machine and guest of the shared folders below, with helper 0.3.0 built in the guest and the broker of this tree in place of the running one.

- **Automated tests.** 343 broker checks, 68 of them new: the list of files as Windows keeps it on the clipboard, the share that copied files are read from and brought to (with the library's own SMB client standing in for macOS), and the rules for when files cross, against stand-ins for the clipboard and the helper. Also 115 core, 76 WPF and 22 update checks.
- **Windows to macOS.** Three items were put on the Windows clipboard as Explorer does: a file with a Chinese name, a 64 MiB file, and a folder of 152 files with Chinese and emoji names. When the VM's window came to the front, the guest's pasteboard held their addresses in the hidden share. Command-V in Finder pasted them on the desktop, and all 154 files had the SHA-256 of the originals. The folder the guest was given listed the three items and not a fourth file that lay beside them in Windows.
- **macOS to Windows.** Three items were copied in Finder with Command-C: a file with a Chinese name, a 32 MiB file, and a folder of 23 files with a symbolic link and a `.DS_Store` in it. 1.9 seconds after the VM's window was left they were on the Windows clipboard. All 25 files had the same SHA-256; the link and `.DS_Store` were left out; `slash:name?.txt` and `ends with dot.` arrived as `slash_name_.txt` and `ends with dot`. Explorer's paste verb then copied the 25 files into a folder. macOS asked for no permission; the files were in a folder of the home folder that macOS does not guard.
- **Size and calling off.** A 300 MiB file was not fetched, and the broker's state said why. With uploads limited to 4 MiB/s, fetching 32 MiB took 7.9 seconds. Text copied in Windows while files were being fetched called the fetch off, and nothing of it stayed in the inbox.
- **Text and the older helper.** Text still crossed both ways. Helper 0.2.0 kept its two shared folders with the new broker and was not offered the hidden share.
- **A crash found on the way.** When macOS connects to a share it sends control requests that name no file. The first build of the hidden share did not expect a request without a handle, and the exception ended the broker; Manager started it again. The share now answers such requests, and the SMB library closes a connection whose request throws instead of ending the process (the second change in `manager/third_party/SMBLibrary`). The checks above were made after that.

Not checked: copying in Explorer's own window and pasting there by hand (the Windows clipboard was written and read by a script, and pasted with Explorer's paste verb); cancelling a paste in Finder; files in the folders macOS guards (Desktop, Documents, Downloads), where it asks before the helper may read them; the switch and the progress line in Manager's window on a running VM; files from several folders in one copy on a real guest; the broker updating a 0.2.0 helper to 0.3.0; several macOS users; the frame rate during a fetch; Intel and AMD GPUs; and the release packages.

## Shared folders, 2026-11-25

Guest Tools' shared folders were checked on one machine: Windows 11, RTX 4090 Laptop GPU, a macOS 26.7.2 guest on a copy-on-write overlay of an existing VM, on the runtime built from source.

- **Automated tests.** 275 broker checks, 77 of them new. The library's own SMB client stands in for macOS against the broker's real listener: logon with the right and a wrong password, reading and writing, a read-only share, a junction that leads out of the folder, the upload limit, a changed list of folders, and the time the folders stay served after the helper left. Also 115 core, 72 WPF and 22 update checks.
- **Mounting.** The helper in the guest updated itself from 0.1.0 to 0.2.0 and mounted two folders. They were mounted again without anyone doing anything after the broker was killed and restarted, after the VM was paused for 80 seconds, after a folder was changed from read-only to read-write, and after a shutdown and a new boot with automatic login. A pause of 10 seconds leaves the mounts as they are.
- **Through the guest's loopback.** At first the folders were mounted straight from the host's address, 10.0.2.2. A mount then took 11 to 21 seconds, and the entry "10.0.2.2" that Finder put into its sidebar stayed at "Connecting…" when clicked. Both had one cause: besides the port it is given, macOS tries the standard SMB ports of a server's address, and at 10.0.2.2 those are Windows' own file sharing (seen as connections from QEMU to this PC's port 445 during every mount). The helper now carries the SMB connection through a port on the Mac's own loopback and keeps the mounts out of Finder's sidebar, with links to them in the folder `Weims Shared Folders` of the home folder. Measured after that: a mount takes 0.2 to 0.4 seconds; no connection to port 445 or 139 is made; both folders are back 6 seconds after the broker was killed and 8 seconds after an 80-second pause; a helper that was killed finds its mounts still working when launchd has started it again; a folder unmounted behind its back is mounted again within 11 seconds; a helper that is ended by launchd unmounts first. 256 MiB in each direction had the same SHA-256 on both sides, and the junction that leads out of the folder stayed closed. Against a mount without the relay, 1000 small files took a fifth longer to copy (14.7 s against 11.9 s) and large files went as fast.
- **Content.** A 1 GiB file in each direction and 10,000 small files copied to the share and back had the same SHA-256 on both sides. Chinese, Japanese and emoji names and extended attributes arrived unchanged. Symbolic links are not supported.
- **What must be refused.** Creating, deleting and appending on a read-only share failed. Through a junction that leads out of the shared folder, listing, reading and creating failed, and nothing appeared outside the folder.
- **A broker that is gone.** Listing a mounted folder blocked for 10 seconds and then failed with a timeout; it did not hang.
- **Frame rate while uploading.** Dragging a window in macOS, five runs of ten seconds each, counted on the host's screen: 56.1 frames per second with nothing else going on, 59.2 while macOS wrote to a share under a limit of 12 MiB/s, 57.6 while it wrote without a limit at 41.5 MiB/s. Uploads are therefore not limited unless the user sets a limit. That was measured before the relay. With the relay, in another arrangement of windows: 57.8 with nothing else going on and 59.3 while macOS wrote without a limit at 56.0 MiB/s; a limit of 12 MiB/s gave 11.8 MiB/s.

Not checked: the large-file and 10,000-file checks and the broker-gone timeout with the relay in place (they were run before it), copying and cancelling in Finder (the large files were copied with `cp`), several users logged in to macOS, a shared folder that disappears while it is shared, the shared folder controls of Manager's window on a running VM (the guest was driven through the CLI), Intel and AMD GPUs, and the release packages.

## The upstream-based runtime, 2026-11-24

The source tree builds its runtime from upstream reims-vgpu `c8419476` with `manager/patches/window.patch` (see [Building from source](reproduce.md)). What was checked on the host in the main README:

- **Sources.** `scripts/fetch.ps1` was run into an empty folder against local copies of the two repositories: the patch's checksum matched, it applied to the pinned commit, and reims-util was checked out at the commit upstream names. The fetch from GitHub itself was not repeated in that run.
- **Build.** `scripts/build.ps1` built the library, QEMU 11.1.90 and reims-util in MSYS2 CLANG64 and assembled `build/weims-runtime`. Its programs ran with only Windows' system directory on `PATH`. `manager/package-runtime.py --runtime-only` produced a 94.8 MB runtime ZIP.
- **Automated tests.** 115 core, 66 WPF, 22 update, 198 broker and 27 integration checks, the last two groups against the built QEMU without a guest; and the 117 tests of upstream's window crate with the patch applied, three of them the patch's own.
- **A real guest.** macOS 26.7.2 on a copy-on-write overlay of an existing VM, RTX 4090 Laptop GPU. The VM's boot image was made again at its first start with the same Mac identity, and macOS reached the desktop. Graphics, the free pointer, window resizing, Guest Tools with the clipboard both ways, the install disk hot-plugged into the running guest, sound output, and shutdown from the CLI were exercised; QEMU and the broker had exited 14 and 11 seconds after the two shutdown requests. After a resize the window's client area and the guest's mode were both 1712×1148.

Not checked: Intel and AMD GPUs, creating a VM and installing macOS from recovery on this runtime, relative mouse motion for games, more than one display, sessions longer than a few minutes, the source archive and catalog that `package-runtime.py` writes without `--runtime-only`, the installer, and an update from a released version.

## The Windows port of releases up to 1.2.0-pre.1, 2026-11-12

The publication was prepared on 2026-11-12. Each pinned upstream revision was fetched directly from GitHub in a fresh directory and its checksum-verified patch applied successfully. All 44 changed Reims files, 33 changed QEMU files and 12 changed metal2vulkan files matched the recorded working source endpoints byte for byte (the Reims submodule pointer is excluded by design).

PowerShell scripts passed parser checks. VM initialization and redacted startup dry-run passed without starting or changing the running VM. Cargo metadata with `--locked` passed. The OpenCore helper was tested on a disposable fixture. A separate read-only review found no outstanding critical packaging issue.

The portable publication build script successfully rebuilt the release DLL and QEMU from the freshly fetched and patched source directories. QEMU version and graphics-device help checks passed, including the guest-memory property. This was on the existing Windows toolchain with cached Cargo dependencies, not a clean Windows installation.

The original source implementation passed 22 C API tests, produced a release DLL and QEMU executable, and booted the owner's macOS VM. Its performance measurement is in the main README. These results are distinct from the publication-script checks. Full cross-platform `cargo xtask check`, a new macOS installation, and a second complete boot using only the published setup procedure have not been performed. Third-party tools and guest materials remain prerequisites.

QEMU patch application reports inherited whitespace warnings due to an earlier local WHPX diagnostic file's line-ending normalization. The patch is intentionally kept exact to the tested source. MSYS2 packages are recorded, but not archived or installed at historical versions; byte-for-byte binary reproducibility is not claimed.

The patches, scripts and sources of that port are in the tags of those releases.
