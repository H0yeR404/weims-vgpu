# Weims Manager 2.0.0-preview.1

Windows x64 pre-release. [1.5.0](https://github.com/H0yeR404/weims-vgpu/releases/tag/v1.5.0) remains the stable version. Setup installs in a separate folder, but settings can be shared. For an isolated trial, use the portable ZIP with a new profile and a copy of your VM. Both packages include the runtime.

Tested on Windows 11 with an RTX 4090 Laptop GPU. Installed macOS 27.2.1 and 26.7.2 guests booted, passed Metal 3 pixel checks and shut down normally. Fresh OS restores, physical USB devices and running Setup were outside this test.

Extract the entire portable archive, run Weims.Manager.exe and prepare the bundled components under Runtime. To isolate settings, pass the same new `--data-dir` to Manager and the CLI. Importing an Intel `state/config.json` uses its existing disk. Back it up first and keep one writer per backing chain.

## One library and two recovery methods

**Intel**　Open Recovery → Intel recovery. Choose Big Sur 11, Monterey 12, Ventura 13, Sonoma 14, Sequoia 15 or Tahoe 26 (default), or supply a local `BaseSystem.dmg` or `.img`. Mac models, OpenCore, recovery media and direct physical disks are Intel features. The menu lists image requests supported by the helper. Availability from Apple and installation results vary by release.

**macOS 27 ARM64**　Choose IPSW restore, a version, `latest` or a local `.ipsw`, then set disk size, CPUs, RAM and network access. An online restore may download tens of GB. Local images still need Apple signing. Close the wizard and start the restored VM from the main list. The first start includes a restart after creating the Data volume.

Intel uses q35, WHPX and OpenCore. ARM64 uses vmapple, Ambrosia and Reims graphics. Compatible macOS 27 guests automatically use Rootstock 0.1.0-beta.2, including backed qcow2 images. Missing WHP, a bad monitor checksum or a version mismatch produces a visible TCG fallback with slower execution and no audio.

## Sharing, input and sound

**Guest Tools**　Enable networking and integration. After login, insert the installer. ARM64 0.5.0 and Intel 0.4.1 have separate packages and pin the Broker TLS fingerprint over `10.0.2.2`. They share the folder, two-way text and file clipboard, upload limit and time zone controls. ARM64 users can enable title-bar snap bypass from the W menu after granting Accessibility access.

Switch networking while the guest is off. Turning it off also disconnects the Broker. Enable the file clipboard and folder shares as needed. Share only directories intended for the guest. Both USB paths use the same checks. ARM64 reserves direct xHCI ports for redirection, installer, trackpad and media keys, and uses virtio-sound under Rootstock. Intel keeps its audio and USB layout. ARM64 Guest Tools uses a separate ad-hoc signature. Reinstall to update and grant Accessibility again if macOS asks.

## Compatibility and GPU risk

**Limits**　ARM64 does not support Rosetta 2, hardware breakpoints or nested virtualization. On Windows, concurrent CPU writes to a page being imported by the GPU can be lost. Use a test copy.

A private-buffer test on an RTX 4090 Laptop GPU under Windows 11 reproduced lost concurrent writes to the first byte of a page in three runs each of repeated Vulkan and D3D12 imports. Importing once before the writer and retaining the mapping showed no losses in these controls. There was no guest or GPU command submission in this test. It gives no guest failure rate. The upstream Windows early-import, reuse and synchronization safeguards remain in place. Unrelated CPU writes during a first import and wait timeouts remain risks.
