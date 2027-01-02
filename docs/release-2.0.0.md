# Weims Manager 2.0.0

[English](release-2.0.0.md) · [简体中文](release-2.0.0.zh-CN.md) · [日本語](release-2.0.0.ja.md)

[Download](https://github.com/H0yeR404/weims-vgpu/releases/download/v2.0.0/Weims-Manager-2.0.0-Setup-x64.exe) · [ZIP](https://github.com/H0yeR404/weims-vgpu/releases/download/v2.0.0/Weims-Manager-2.0.0-win-x64.zip) · [SHA-256](https://github.com/H0yeR404/weims-vgpu/releases/download/v2.0.0/SHA256SUMS-2.0.0.txt)

## Run macOS 27 on Windows

Close your VMs and Manager before running the installer. For the portable edition, extract the entire ZIP. Open **Runtime** and prepare the bundled components. If Manager already manages your runtime, choose **Update runtime now**. A path you selected manually stays in use until you change it.

Choose **IPSW restore** for a new ARM64 VM. Pick a local `.ipsw` or request a version from Apple. A local image still needs an online signing request. Start the VM from the library when the restore finishes. It restarts automatically after creating the Data volume.

## Keep an existing Intel VM

Open the existing VM or import its `state/config.json`. Manager uses the same disk with WHPX and OpenCore. Back up the VM first and keep other copies of Manager off that disk.

For a new Intel VM, **Intel recovery** offers Big Sur, Monterey, Ventura, Sonoma, Sequoia and Tahoe. Tahoe is the default. You can also use a local `BaseSystem.dmg` or `.img`. Apple controls which downloads are available.

## Move windows and share files

Enable networking and install Guest Tools from **Display & Input** after you log in. Both architectures support shared folders, text and file clipboard sync, and time zone selection. On ARM64, open the W menu and enable **Bypass window snapping**. Grant Accessibility access to Weims Guest Tools to use it when dragging a title bar.

## Check acceleration

Compatible macOS 27 guests use Rootstock and Metal automatically. Windows Rootstock defaults to at most 8 vCPUs. The advanced 12 and 16 vCPU limits apply to one VM at a time. Leave CPU time for graphics and input when running parallel jobs.

If the WHP check or the monitor check fails, Manager reports a slower TCG fallback with sound disabled. ARM64 guests do not support Rosetta 2, hardware breakpoints or nested virtualization. Physical disk attachment is Intel only.
