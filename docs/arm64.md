# macOS 27 on Windows x64

Choose **IPSW restore** for an Apple silicon VM. Choose **Intel recovery** for
macOS 11 through 15 or 26. Both appear in Manager's library. The Intel importer
accepts the original state/config.json and keeps its existing disks.

The ARM64 CLI uses the upstream `reims-ctl` included in the selected Weims runtime. It
requires `qemu-system-aarch64.exe`, `qemu-img.exe`, `reims-vgpu-compile.exe` and their DLLs
beside the controller. An older Intel-only runtime cannot handle these commands.

Run `Weims.Cli arm64 --help` for syntax. Every command accepts `--runtime PATH` to select a
runtime folder for that invocation and `--data-dir PATH` to use a separate Manager profile.
Otherwise the CLI reads the profile and runtime directory selected by Manager.
With a test build, pass both options on **every** invocation.

```powershell
Weims.Cli arm64 list --runtime F:\Weims\runtime --data-dir F:\Weims\test-profile
```

The CLI keeps the registry in `arm64/config/reims-ctl/vms.toml` beneath the profile,
downloads and firmware in `arm64/data/reims-ctl`, and the cache in `arm64/cache/reims-ctl`.
VM disks live at the destination chosen at creation. This registry is separate from
Manager's Intel library and a standalone reims-ctl installation. Reims uses Windows'
local application data or temporary directory for short QMP socket names derived from
each VM's directory. Do not register the same disk with two controllers.

## Commands

Set the IPSW, disk size, CPU count, RAM and network in the ARM64 wizard.
The controller accepts 1 to 16 configured ARM64 vCPUs. The running accelerator
can use fewer. Imported values remain visible until you change them.
Complete the restore, close the wizard and select the VM in the main list.
Before starting, review Hardware, Guest Tools and USB. For an isolated test
use the same new `--data-dir` with both programs. `--display 1` on Manager
selects Windows display 1 for its window. Close other instances using this VM.

The controller owns vm.toml. Manager stores its extra preferences separately
in `.weims-arm64/config.json` in the VM directory. Browsing the library does
not rewrite the Intel configuration or convert a disk. Editing requires a
stopped guest. Before starting or changing a VM, Weims checks the registered
directory, name and profile. Start one ARM64 guest at a time.

- `arm64 list` prints JSON with each ARM64 VM's name, directory, state and PID.
- `arm64 create --name Test27 --destination F:\VMs\Test27 --ipsw 27.2.1 --disk-gib 128 --network false`
  restores macOS to a new disk without starting the VM. Use a new, empty destination.
  The optional disk size is 32 to 2840 GiB. The IPSW argument accepts an existing
  `.ipsw` file, a version number or `latest`. A version or `latest` can download tens
  of gigabytes. Even with a local image, restore contacts Apple for signing. The
  network setting controls the guest only. The upstream default enables networking.
- `arm64 set --name Test27 --cpus 4 --memory-gib 8 --network false` changes settings.
  These three options also work with `create`. Omitted options keep their defaults or
  existing values.
- `arm64 start --name Test27` explicitly starts the VM. The controller can download
  missing Ambrosia firmware. During the first start macOS creates its Data volume,
  resets and **automatically starts again**. The controller can also retry first boot
  after an early guest reset, panic or failed Data volume creation. Keep the CLI
  open until it finishes.
- `arm64 shutdown --name Test27` requests shutdown and waits without forcing power off.
  Respond to any guest prompts for unsaved work. A guest that cannot shut down can
  leave the command waiting.

- `arm64 status --name Test27` reports the VM's state, live accelerator when available,
  component checks and the logical size of its local translation cache.
- `arm64 tools-install --name Test27` inserts installation media for a running guest.

## Windows x64 accelerator selection

Weims Manager 2.0.0 pairs upstream Windows Rootstock with the controller's
official `0.1.0-beta.7` monitor. Manager verifies the ARM64 QEMU, controller and
monitor files. QEMU also checks the monitor bytes it loads. Several releases use
ABI 8 with different boot fields. Keep the matching files together.

Rootstock asks WHP for the TSC deadline timer or the frequency of the APIC
timer. CPU and macOS probes must give a complete positive answer. The controller
limits Rootstock to 188 GiB of guest RAM. An oversized configuration can
prevent startup. Adjust it explicitly. Manager keeps existing custom values.
Host memory and the Windows commit limit can impose a lower limit. Intel
guests use q35, WHPX and OpenCore.

## Rootstock vCPU limit on Windows

Set **CPU cores** and **Rootstock vCPU limit (advanced)** in the ARM64
wizard or in **Hardware & Network** while the VM is stopped. The controller
stores the request and limit separately in each VM's `vm.toml`. Use the
runtime that comes with this build for the advanced settings.

| Limit | vCPUs that Windows Rootstock can use |
| --- | --- |
| 8 (default) | Two thirds of the logical processors available to the process, rounded down and bounded to 1–8. Existing VMs keep this policy. |
| 12 or 16 (experimental) | Up to that many available logical processors, without the two-thirds rule. |

The VM never receives more vCPUs than requested. Raising the limit alone
keeps a four-core VM at four. The setting leaves process affinity, TCG and
Intel WHPX unchanged. A busy host may stall or take longer to boot with a
higher limit. Both limits reached the macOS 27.2.1 desktop on one Windows 11 host.
See the [test scope](https://github.com/H0yeR404/weims-vgpu/blob/v2.0.0/docs/validation.md).

With the CLI, pass `--rootstock-cpu-limit` to `arm64 create` or `arm64 set`.
For example, request 12 vCPUs and check the saved settings.

```powershell
Weims.Cli arm64 set --name Test27 --cpus 12 --rootstock-cpu-limit 12
Weims.Cli arm64 status --name Test27
```

Use `--cpus 16 --rootstock-cpu-limit 16` for the higher tier. Restore the
default policy with `Weims.Cli arm64 set --name Test27 --rootstock-cpu-limit 8`.
This leaves the saved CPU request intact.

For ARM64 the live monitor asks QMP for the active processor count on the
frame connection. When available, this count is the denominator for CPU
usage. Hover over CPU for the count or FPS for recent runtime diagnostics.
The latter reads up to 64 KiB of log output every five seconds and shows
only samples that the runtime emitted. Choosing **Read logs** also checks
Windows display reset events. A nearby event alone cannot establish the
cause of a stall.

The VM's `translated-code` file can be sparse. Its logical length can exceed
the disk space it occupies. It is a local cache. A new cache can be populated
if the file is absent. Manager reads its length without loading the monitor.
A successful file check alone says nothing about the live accelerator.

The controller opens the ARM64 system disk read-only to inspect its GPT,
APFS volumes and SystemVersion.plist. It follows up to 16 local layers of
raw and standard qcow2 v2/v3 images. A relative backing name starts in the
directory of the image naming it. Allocated clusters override the parent,
holes inherit it and explicit zero clusters mask it. A shorter parent supplies
zeros beyond its end. A system update in the overlay therefore counts even
when its base still holds another version. Keep all layers together and leave
parents unchanged. The OpenCore image writer still refuses backing files.

The controller ignores a partial list from a failed accelerator query. After a
successful host probe, the same accelerator must confirm each macOS version on
the guest disk. A missing reply, a changed list or an explicit refusal selects
TCG. This check runs before the guest starts. An unreadable chain, incompatible
layout, unsupported version, missing or incompatible monitor, or unavailable
WHP also selects TCG. A damaged disk may still prevent QEMU from starting.

Refresh the ARM64 list after startup. The selected running VM shows Rootstock
or TCG when the controller can read it from the live QEMU process. An older
controller may omit this field. Both CPU paths use the Reims graphics device,
Ambrosia and the ARM64e driver bundle. A CPU label does not measure Metal
activity or frame rate.

Use the accelerator shown for the running process. TCG is slower and omits
virtio-sound. Rootstock supports playback when enabled. ARM64 lacks Rosetta 2,
hardware breakpoints and nested virtualization. QEMU pauses cooperating CPU writers during GPU
memory imports. A host-only test covers the Windows gate on one GPU. It does
not establish behavior under all guest workloads or after a timeout. Use a
test copy and retain backups.

In an [earlier Windows x64 test](https://github.com/H0yeR404/weims-vgpu/blob/v2.0.0/docs/validation.md#arm64-restore-and-first-boot-on-windows-x64-2026-12-29),
macOS 27.2.1 reached Setup Assistant after a manual continuation. The controller
missed the first guest reset and reported that QEMU ended without shutting down.
If that happens, check the VM's log for `VM reset asked for: guest-reset` and
confirm that `arm64 list` shows the VM stopped. A new `arm64 start` on the same
VM lets the controller check the Data volume and finish the pending restore.
Keep the VM's files together. During the next boot the screen can stay black
for several minutes while the disk is active.

This branch reads pending QMP events between serial polls during first boot.
An offline replay covers delayed reset events and a silent close. A fresh restore
is still needed to verify the fix on macOS.

## Guest Tools on macOS 27

Enable the VM's network and Guest Tools before starting. After sign-in,
choose **Install Guest Tools** for the running guest and open the installer
on the mounted volume. Approve macOS prompts for this app only. The install
disk carries a short-lived pairing ticket. Leave it attached until pairing
succeeds. The helper connects to the per-VM broker via `10.0.2.2` on SLIRP
and verifies its TLS fingerprint. Eject the volume after pairing.

Enable clipboard directions, file transfer and shared folders as needed.
Keep the VM focused for clipboard sync. Only share folders intended for
the guest and select read-only access for input data. Time zone selection
is available from the W menu. File transfer and folder access require the
broker connection. For a disconnected installation the ARM64 wizard or CLI
can instead insert the ZIP on the read-only **Files** disc. Copy and extract
it, open **Install Weims Guest Tools**, then eject the disc. To pair later,
enable networking and integration and use the installation disk again.

Choose **Bypass window snapping** from the W menu and grant Accessibility
to **Weims Guest Tools**. Check that the menu shows it enabled. This only
changes supported title-bar drags. Quit and reopen the helper if macOS has
not refreshed the grant. Click the checked menu item to disable the feature.

The ARM64 build uses local ad-hoc signing. A replacement may need a new
approval. A standalone Weims Window Drag login item or running instance
blocks a second event tap. Stop the standalone version and remove its login
item first. The ARM64 installer leaves it alone. To remove the ARM64 build,
quit the app and open **Uninstall Weims Guest Tools ARM64.command** from
the extracted ZIP. Remove its Accessibility grant in System Settings.

ARM64 0.5.0 uses its own app identity and manual updates. The Intel helper
retains its existing signature and update channel. ARM64 reserves ports 1–4
on a separate xHCI bus for USB redirection, 5 for the installer, 6 for the
trackpad and 7 for media keys. Physical disk attachment is Intel-only.

Offline tests verify argument construction, profile isolation, start guards and
localized WPF control state (`Weims.UiTests --arm64-contract`).
See the [upstream ARM64 instructions](https://github.com/steelbrain/reims-vgpu/blob/master/docs/using-reims-ctl.md#an-apple-silicon-vm).
