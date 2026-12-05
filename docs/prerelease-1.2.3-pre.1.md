# Weims Manager 1.2.3-pre.1

First preview of 1.2.3. The VM can be given the keys Windows keeps for itself, the volume and playback keys among them, and the host's microphone. Both are off until you turn them on. Stable 1.2.2 remains Latest.

## New

- **System keys for the VM.** **Display & Input → System keys** has three choices: keep them for Windows (the default), give them to macOS while the VM's window is active, or only while it is full screen. The keys are the Windows keys, Alt+Tab, Alt+Esc, Ctrl+Esc, PrtSc, and volume up, volume down, mute, play/pause, previous, next and stop. PrtSc becomes the macOS screenshot shortcut ⌘⇧5. macOS acts on the volume and playback keys itself, with its own volume display, and the volume and the players of Windows are left as they are. This needs runtime 1.2.3-pre.1; on an older runtime the setting is greyed out.
- **The host's microphone.** **Display & Input → Sound → Give the VM this PC's microphone** lets macOS record from Windows' default recording device. Off, macOS records silence, as before. Each app in macOS still asks for microphone access the first time it records.

## Installing

Download `Weims-Manager-1.2.3-pre.1-Setup-x64.exe`, or extract `Weims-Manager-1.2.3-pre.1-win-x64.zip`. The preview installs as **Weims Manager Preview** beside a stable installation and uses the same settings and VMs. Quit Manager and shut down running VMs first.

This preview comes with runtime 1.2.3-pre.1. Shut down your VMs and click **Update runtime now** to get it; the microphone also works on runtime 1.2.1. Both settings take effect at the VM's next start.

## Known issues

- While macOS has the system keys, Alt+Tab does not leave the VM: click another window, or press Ctrl+Alt+Enter to leave full screen. Ctrl+Alt+Del and Win+L are always Windows's, and so are the brightness keys.
- The microphone is Windows' default recording device; another one cannot be chosen.
- The host's camera cannot be given to the VM, files cannot be dragged into or out of the VM's window, and USB devices cannot be passed through yet.
- macOS names the GPU "AMD - " and the name of this PC's GPU, as in 1.2.2.

## Validation

Automated: window, core, update selection and broker checks; the built QEMU without a guest, for the new media keys device.

With a real guest (macOS 26.7.2, one Windows 11 host with an NVIDIA GPU, on test builds of this code): the microphone recorded, PrtSc opened the macOS screenshot tools, and the volume and playback keys took effect in macOS. Not tested: the full screen only choice, guests other than macOS 26.7.2, Intel and AMD GPUs, and an update from an installed version to this preview. Details are in `docs/validation.md`.
