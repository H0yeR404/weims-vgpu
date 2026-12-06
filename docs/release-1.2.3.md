# Weims Manager 1.2.3

Stable release, marked Latest. It has what the preview 1.2.3-pre.1 added, the system keys and the host's microphone, and fixes for shared folders, for the guest's sound and for blank Dock icons, with a fix from upstream for VMs that did not start on Windows 10. It contains the Windows GUI and CLI and Guest Tools for macOS, and comes with runtime 1.2.3 and Guest Tools 0.3.2.

## What is new

- **System keys for the VM.** **Display & Input → System keys** has three choices: keep them for Windows (the default), give them to macOS while the VM's window is active, or only while it is full screen. The keys are the Windows keys, Alt+Tab, Alt+Esc, Ctrl+Esc, PrtSc, and volume up, volume down, mute, play/pause, previous, next and stop. PrtSc becomes the macOS screenshot shortcut ⌘⇧5. macOS acts on the volume and playback keys itself, with its own volume display, and the volume and the players of Windows are left as they are. This needs runtime 1.2.3; on an older runtime the setting is greyed out.
- **The host's microphone.** **Display & Input → Sound → Give the VM this PC's microphone** lets macOS record from Windows' default recording device. Off, macOS records silence, as before. Each app in macOS still asks for microphone access the first time it records.

## What is fixed

- **Finder's error -36 in a shared folder.** Every copy that Finder made into a shared folder ended with "The Finder can't complete the operation because some data in … can't be read or written (Error code -36)", and `cp` of a file with Finder information ended with "Input/output error". The share server failed a request that macOS sends together with the one before it. It answers as Windows does now.
- **Changes made in Windows show up in Finder.** A file made, renamed or removed in the Windows folder appears in an open Finder window within half a second. Before, Finder showed it only after the folder was opened again.
- **A shared folder that Finder could not use after a login.** In some starts of the guest one shared folder had an empty Finder window and refused what was dragged into it (error -8060), although Terminal could read every file. It happened when the folders were mounted while macOS was still finishing the login. Guest Tools 0.3.2 waits for the login to finish, asks macOS about each folder after mounting it, and mounts it again if macOS has not set it up. The fault did not occur in our tests of this version, so the change has not been seen to prevent or to mend a real occurrence.
- **Shared folders after a logout and a login.** Logging in again within a minute of a logout left the folders missing for 75 to 105 seconds: macOS refused to mount them for as long as its mount agent of the login before was running. Guest Tools 0.3.2 waits for that agent to go and mounts then; in five such logins the folders came 26 to 40 seconds after the login and nothing was refused.
- **Guest Tools installed over a running helper.** Installing Guest Tools again while its helper was running could leave no helper running until the next login (two of five installations). The installer now waits until the old helper has gone.
- **Clicks in the guest's sound.** Playback had audible clicks, 38 in 99 seconds of a steady tone in our measurement. Runtime 1.2.3 carries upstream's fixes to QEMU's playback through DirectSound; the same measurement had none.
- **Blank Dock icons.** On some PCs the Dock showed its background and the dots of running apps, and no icons. Runtime 1.2.3 carries upstream's fix: texture uploads from host memory below 4 GiB were refused.
- **Windows 10.** VMs could stop at their start with `WHPX: Failed to create a virtual processor, hr=80070057`. Runtime 1.2.3 carries upstream's fix. We have no Windows 10 host and have not checked it ourselves: if a VM still does not start there, please open an issue with the VM's log.

## Installing and upgrading

Download `Weims-Manager-1.2.3-Setup-x64.exe`, or extract `Weims-Manager-1.2.3-win-x64.zip`.

Users of 1.1.0 and later can use **Software updates → Check for updates → Update now**. Users of 1.0.1 download the installer once by hand. Close VMs and other Manager windows first: a VM keeps the share server it was started with.

The preview 1.2.3-pre.1 is offered this release too. It installs as **Weims Manager** beside **Weims Manager Preview** and uses the same settings and VMs; the preview can then be uninstalled.

This version comes with runtime 1.2.3. Shut down your VMs and click **Update runtime now** at the top of Manager: the system keys, the sound without clicks, the Dock icons fix and the Windows 10 fix are in the runtime. The runtime of 1.2.3-pre.1 has the system keys and none of the three fixes. VMs still start on runtime 1.2.0 and later; an older one must be updated first.

Guest Tools in macOS updates itself to 0.3.2 the first time the VM runs with this version; nothing has to be installed by hand. Right after that update a shared folder can be missing from Weims Shared Folders for up to a minute; it comes back by itself.

## Known issues

- While macOS has the system keys, Alt+Tab does not leave the VM: click another window, or press Ctrl+Alt+Enter to leave full screen. Ctrl+Alt+Del and Win+L are always Windows's, and so are the brightness keys.
- The microphone is Windows' default recording device; another one cannot be chosen.
- In a shared folder, symbolic links and hard links cannot be made, and extended attributes cannot be set on the shared folder itself, only on what is in it.
- The host's camera cannot be given to the VM, files cannot be dragged into or out of the VM's window, and USB devices cannot be passed through yet.
- macOS names the GPU "AMD - " and the name of this PC's GPU, as before.

## Validation

Automated, on this version's sources: 155 core checks, 31 for update selection, 374 for the broker, 27 integration checks and the one-click setup checks with the packaged runtime; the broker and integration groups ran against the built QEMU without a guest. The checks of the WPF interface were not run for this version.

With a real guest (macOS 26.7.2, one Windows 11 host with an NVIDIA GPU), on test builds of this code: Finder's copies into three shared folders, which ended with -36 before and succeed now; files made in Windows seen by Finder; the microphone, PrtSc and the volume and playback keys; the sound measurement; the Dock with and without the fix, with a QEMU made to map the guest's memory low; the waits of Guest Tools 0.3.2 at a login and after a logout, and its mounting again with a made-up fault; installations of Guest Tools over a running helper. With this version's build, in the same guest: Guest Tools updated itself from 0.3.1 to 0.3.2, signed as before; two shared folders passed the share test, Finder's copies among them; the third was missing from Weims Shared Folders for the first minute after the update and was not put through the test in this run.

Not tested: Windows 10; guests other than macOS 26.7.2; the "full screen only" choice of the system keys; Intel and AMD GPUs; shared Windows folders on exFAT or FAT32. The [validation record](validation.md) has the details.

The installer, the ZIP, the runtime and its corresponding source archive have SHA256 checksums.
