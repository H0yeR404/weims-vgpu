# Building the runtime and Manager from source

The runtime uses the [Reims vGPU](https://github.com/steelbrain/reims-vgpu) revision in `sources.json`.
Three patches apply to runtime sources. A fourth covers the separate Rootstock model tests.

| Patch under `manager/patches/` | Purpose |
| --- | --- |
| `window.patch` | Keep Weims pointer capture, system keys, full screen, trackpad callbacks and frame counting. Use local staging, lock the three Metal packages, read QMP events between first-boot polls and require explicit accelerator support for each macOS version. Store the optional Windows Rootstock vCPU limit in each ARM64 configuration. |
| `qemu.patch` | Add the USB media keys and trackpad, report presented frames and extend upstream Windows Rootstock with the verified monitor and interrupted MMIO handling. |
| `util.patch` | Retain MacBookPro16,1 alongside iMac20,1 in reims-util. |
| `rootstock.patch` | Use the Windows system random provider in the host library. Add a two-vCPU page history to the monitor tests. |

The desktop still uses Weims' capture controls. With free pointer off, clicking in the image
captures input until Ctrl+Alt+Win or focus loss. The environment variable
`REIMS_VGPU_WINDOW_FREE_POINTER` selects Weims' behavior. An unset variable retains the
upstream default. The upstream fixes for low-address texture uploads, Windows 10 WHPX,
DirectSound and resize remain in the pinned sources.

The QEMU patch stays downstream. See the contribution rules in `docs/devel/code-provenance.rst` in QEMU's tree.

Releases up to 1.2.0-pre.1 used a Windows port of an earlier Reims that this project carried as three large patches. Upstream has supported Windows hosts itself since 2026-11-15, so the port is gone from the tree. Its sources are in the tags of those releases.

This document is about building. It is not a macOS installer or a disk image; Manager downloads Apple's recovery image when it creates a VM.

## Host and tools

- Windows 10 2004 or later, or Windows 11, x64, with the **Windows Hypervisor Platform** turned on.
- A GPU and driver with Vulkan 1.3. The runtime checks the features it needs as a VM starts and names what is missing in the VM's log.
- [Git for Windows](https://git-scm.com/downloads/win) and [PowerShell 7](https://github.com/PowerShell/PowerShell/releases).
- [MSYS2](https://www.msys2.org/), installed in a path without spaces. The build uses its CLANG64 environment.
- The [.NET 10 SDK](https://dotnet.microsoft.com/download) for Manager, the CLI and the Guest Tools broker.

The build installs the MSYS2 packages it lacks with `pacman`, and the Rust toolchain upstream pins with `rustup` (rustup itself from https://rustup.rs if the PC has none). The package versions on the tested host are in `config/tested-msys2-packages.txt`. MSYS2 is a rolling distribution, so byte-identical binaries are not promised.

## Fetch and build

Use a checkout containing the Route B changes. Run these commands in PowerShell 7
from the repository root. Use a path without spaces or apostrophes.

```powershell
$env:WEIMS_MSYS2 = 'C:\msys64' # your MSYS2 directory
pwsh -File scripts/fetch.ps1
pwsh -File scripts/build.ps1
```

`fetch.ps1` fetches Reims, its `vendor/qemu` submodule, reims-util and Rootstock into
`sources/`. It refuses a nonempty source directory. To recheck an existing checkout run
`pwsh -File scripts/check-sources.ps1`. Both fetch and build check all four revisions and
patch hashes, the patches in the working trees, QEMU's gitlink, the controller's util
revision, the Metal lock entries and the complete monitor header.
Run `python -B scripts/test-patches.py` to apply each patch to a private index,
compare the result with the build tree, and reverse it to the original Git tree. Use a fresh checkout when
changing pins. Preserve any local source edits separately before refetching.

`build.ps1` sets `WEIMS_BUILD_ONLY=1` for the patched upstream installer. It builds the library and both QEMU targets, then records the staged directory for assembly. It skips the upstream desktop installer. The script builds `reims-ctl` with its embedded restore library and builds the patched `reims-util` separately. See the logs in `build/preview/logs`. The ARM64 controller fetches and verifies Ambrosia on first use when absent. The build needs no macOS image or VM.

Manager can run the resulting `build/preview/runtime` directly.

| Path | Content |
| --- | --- |
| `reims-ctl.exe` | ARM64 controller and IPSW restore, described in [arm64.md](arm64.md) |
| `qemu-system-x86_64.exe`, `qemu-system-aarch64.exe`, `qemu-img.exe` | QEMU 11 with the `reims-graphics-pci` device; the graphics library is linked in |
| `reims-vgpu-compile.exe` | the library's helper process, which it starts from beside QEMU |
| `*.dll` | the CLANG64 libraries those programs load |
| `reims-util.exe` | makes OpenCore images, for an iMac20,1 or a MacBookPro16,1, and downloads Apple's recovery image |
| `boot/` | the guest drivers (Graft, ReimsGraphics, RgfxGate), their `set.toml`, and the option ROM |
| `pc-bios/` | the firmware files QEMU reads |
| `rootstock.bin` and `licenses/rootstock/` | Verified beta.7 monitor, version and notices |
| `weims-runtime.json` | Reims revision, source manifest digest, binary hashes, capabilities and ARM64 accelerator |

The folder runs with Windows alone. `pwsh -File scripts/build.ps1 -AssembleOnly`
reassembles a matching build. Run the full build after changing pins or patches.
The build passes the pinned commit's UTC date and short hash to the controller.
Staging checks its full commit and caches the SHA-256 of `sources.json`. Packaging
checks that digest again so a patch change at the same commit invalidates an old build.

## Windows x64 release monitor

`fetch.ps1` obtains the controller's [0.1.0-beta.7 x86-64 archive](https://github.com/steelbrain/rootstock/releases/download/v0.1.0-beta.7/rootstock-0.1.0-beta.7-x86_64.tar.gz)
in `build/preview`. For an existing verified checkout, pass a local copy with
`pwsh -File scripts/build.ps1 -RootstockArchive PATH`. Archive SHA-256 is
`9369a987f7b4985a7fe230709f3ace4109da30d3cb661b32ba4cd7336417782e`.
`package-monitor.py` compares the release ABI header with QEMU and checks
the monitor digest. QEMU repeats the SHA-256 and ABI 8 check before use.
Manager and the CLI select a compatible accelerator automatically.
See [ARM64](arm64.md#Windows-x64-accelerator-selection) for fallback behavior.

## Rootstock offline lab on Windows x64

Use `-TcgOnly` for a development runtime without Rootstock. The lab builds
the pinned source monitor and standalone Rust Windows library separately.
Keep them separate from the packaged runtime.

Run the following after a normal Windows build. Use Python 3.11 or newer, the
`WEIMS_MSYS2` setting above, the nightly GNULLVM toolchain from
`sources/rootstock/rust-toolchain.toml`, the same nightly's `x86_64-unknown-none`
standard library and a populated Cargo cache. To prepare a new cache, select
that GNULLVM toolchain and run `cargo fetch --locked` in `sources/rootstock` first.
The lab runs Cargo frozen and disables the upstream POSIX-only rustc wrapper for
its child processes.

```powershell
python -B scripts/test-rootstock-lab.py
python -B scripts/rootstock-lab.py --test
```

For the Windows backend, start with the normal build's QEMU configuration and
Python environment. Run the following from a CPU-limited PowerShell session.
Set `$archive` to the controller's local x86-64 beta.7 tarball and `$sysroot` to
the bare-metal sysroot. The lab runs offline, so populate the Cargo cache first.

```powershell
$env:CARGO_BUILD_JOBS = '5'
$env:WEIMS_NINJA_JOBS = '6'
$env:RUST_TEST_THREADS = '3'
pwsh -NoProfile -File scripts/build.ps1 -RootstockArchive $archive
python -B scripts/test-reims-abi.py
python -B scripts/test-rootstock-lab.py
python -B scripts/rootstock-lab.py --test --qemu-tests --windows-backend --release-archive $archive --sysroot $sysroot
```

- `test-reims-abi.py` links the upstream windowless C harness against the staged static
  library. It checks all 60 exports, including the Weims frame count and trackpad
  callback, then exercises shutdown and the host GPU check. A working GPU is required.
- `-RootstockLab` builds QEMU into `build/p2/qemu` and stages `build/p2/runtime`.
  The lab ARM64 binary lists both Rootstock and TCG. Intel keeps WHPX and
  TCG. The lab ZIP requires both `--runtime-only` and `--rootstock-lab`.
- `--windows-backend` uses the default build in `build/preview/runtime`. It
  compiles the Windows backend's slot, register, MMIO, reset and monitor loader
  functions with a local WHP function table. It checks the executable imports,
  the pinned monitor and a corrupted copy. No partition or VM is created.
- `--import-check` adds a host-only concurrent write test on an RTX 4090.
  Run `cargo fetch --locked` in `scripts/import-check` first. The writer
  modifies a pagefile section while Vulkan and D3D12 import it. The gated
  test links the same `vcpu-gate` object as QEMU and checks every offset.
- The controller uses TCG when WHP or the monitor is unavailable or the probe
  fails. The Windows backend can reuse translated code across starts. Saving
  the running VM state remains unsupported.
- `--sysroot PATH` selects a private sysroot containing `lib/rustlib/x86_64-unknown-none/lib`.
  Omit it if the target is already installed. Use a path without spaces.
- `--test` also links the standalone `run-vm` machinery tests with `--no-run`
  and inspects the PE import table with `llvm-readobj`. This verifies the
  Windows host library's WHP dependencies. It does not start a partition or
  prove that QEMU can use the library. Host tests cover the A64 encoding
  table, suspend records and the runtime's debug-only slot assertions.
- `--test` also builds the pinned page-ordering model in a temporary directory.
  The fixed schedule in `scripts/rootstock/test-ring.rs` pauses a writer
  after reusing the oldest slot, before publishing the head. It checks that
  the reader finds the missing page with the production bound and misses it
  when the model removes that bound. This supplements the optional upstream
  randomized mutation tests. The additional two-vCPU history in
  `rootstock.patch` exercises the same race through the full host model.
  At order 1405 the reader executes stale code only if the strict ring
  bound is removed.
- `--release-archive PATH` reads a local x86_64 tarball. Use the
  [URL and SHA-256 pinned in the controller](https://github.com/steelbrain/reims-vgpu/blob/11e90c2c120b6a3ff67822f4a6b861ef03e5a244/crates/reims-ctl/src/rootstock.rs#L12-L17).
  The check compares the release header byte for byte with QEMU's and reads the
  release image header. Beta.2, beta.6 and beta.7 all identify as ABI 8.
  Use the official beta.7 image in the runtime.
- `--qemu-tests` uses the completed Windows build, its compilation database and
  generated headers. It also runs five named controller tests with stand-ins
  for the accelerator probes and the QMP server. It checks the configure decision, staged binaries, IRQ
  words, PSCI, PPI and MMIO. The MMIO test compiles the device-exit case from
  QEMU with an in-memory bus. It compares the ARM software path with the
  monitor's plain-access descriptor and the Windows exit decoder.
  If the repository and temp paths are both long, set `TMP` and `TEMP` to a
  short writable path for the local QMP test socket.
- `--stela-client PATH` together with `--qemu-tests` optionally compiles a local
  Stambha `crates/stela-reims` client against test pages. It leaves the original
  checkout alone. No Stela engine or Apple machine model is included.
- `--exhaustive` runs the monitor's longer host-side model checks, including
  concurrent translation invalidation. It is independent of `--test`.
  To check the additional page history and all four optional mutation tests
  from the repository root with a populated lab cache, use the same pinned
  Windows Rust toolchain and a limited CPU affinity mask.

```powershell
$env:RUSTC_WRAPPER = ''
$env:CARGO_TARGET_DIR = "$PWD/build/rootstock-target"
Push-Location sources/rootstock
try {
    cargo --frozen test --release -p monitor --bin monitor -- orders::pages:: --include-ignored --test-threads=4
} finally {
    Pop-Location
}
```

The ELF, host library and dependency artifacts stay in `build/rootstock-target`.
The flat image, test programs and `result.json` go in `build/rootstock-lab`. The
report is written only after the requested checks pass. These commands never run
the monitor image or create a hypervisor partition. See [validation](validation.md)
for the scope of the results.

## Manager, CLI and broker

```powershell
pwsh -File manager/build.ps1 -SelfContained
./manager/artifacts/Weims-Manager/Weims.Manager.exe
```

For a local build choose `build/preview/runtime` under **Runtime → Advanced**.
Use QEMU x86-64 from that directory, the directory itself for dependencies and
its `pc-bios` folder for firmware. Use the same new `--data-dir PATH` for
Manager and the CLI to keep settings separate from an existing installation.

For Intel guests, Manager writes QEMU's command line itself (`manager/Weims.Core/LaunchPlan.cs`). It follows the one upstream's reims-ctl gives an x86-64 guest on Windows: guest RAM in QEMU's shared RAM backend, WHPX, a qemu-xhci controller for keyboard and tablet, and two virtio sound devices. Microphone input is opt-in. Windows gestures use only the Weims USB trackpad, even when upstream has its own gesture support.

## VMs made with an earlier version

The guest drivers in a VM's OpenCore image and the option ROM belong to one build of the runtime. At the first start on another runtime, Manager makes the OpenCore image again with that runtime's drivers and the same Mac (model, serial number, board serial, UUID and ROM are read from the old image), and puts the ROM beside it. The previous image stays as `OpenCore.img.previous`. `reims-util` needs the network for this unless its cache already holds OpenCore. Boot files you supplied yourself in **Create VM → Advanced** are never replaced.

## Tests

```powershell
dotnet run --project manager/Weims.Core.Tests -c Release
dotnet run --project manager/Weims.Core.Tests -c Release -- --runtime "$PWD/build/preview/runtime"
dotnet run --project manager/Weims.UiTests -c Release -- --arm64-contract
dotnet run --project manager/Weims.UiTests -c Release -- <new output directory>
dotnet run --project manager/Weims.Usb.Tests -c Release
dotnet run --project manager/Weims.Broker.Tests -c Release
pwsh -File manager/test-trackpad.ps1
pwsh -File manager/test-update-handoff.ps1
dotnet run --project manager/Weims.UpdateTests -c Release
```

The following integration checks run QEMU machines. Skip this group for a build-only test.

```powershell
dotnet build manager/Weims.Broker -c Release
dotnet run --project manager/Weims.Broker.Tests -c Release -- <repository root>
dotnet run --project manager/Weims.IntegrationTests -c Release -- <repository root>
```

The integration checks include QMP over a Unix socket, the Guest Tools install disk as a hot-plugged USB stick, shutdown keys and a clean quit.

In the build's MSYS2 CLANG64 environment, from `sources/reims-vgpu`, use `cargo nextest run --release -p reims-vgpu-window --lib` with upstream's nextest, or build the test executable with `cargo test --release -p reims-vgpu-window --lib --no-run`. For the latter, enumerate tests with `--list` and launch a fresh process per test with `--exact NAME`. Leave ignored tests disabled. Window title, video and pause state survive between tests in one process, even with a single test thread.

## Release packaging

Manager and the runtime both use `2.0.0`. The repository catalog pins the
standalone download. Pass the same ZIP to the publish script to generate
a local catalog with the same digest and a `bundled:runtime` URL. Both
the portable ZIP and the installer then work without a runtime download.
The internal build path `build/preview/runtime` is shared with development builds.

Use a clean output directory, Python 3.11 or newer and Inno Setup with
Simplified Chinese and Japanese language files. From the repository root, run

```powershell
$v = '2.0.0'
$out = "$PWD/build/rc200/release"
$stage = "$PWD/build/rc200/Weims-Manager-$v"
dotnet run -c Release --project manager/Weims.Core.Tests -- --runtime build/preview/runtime
python manager/package-runtime.py --msys C:/msys64 --version $v --runtime-only --with-notices --output $out
python manager/package-runtime.py --msys C:/msys64 --version $v --sources-only --output $out
pwsh -File manager/build.ps1 -SelfContained -OutputDirectory $stage -RuntimeArchive "$out/weims-runtime-$v-win-x64.zip"
ISCC.exe "/O$out" "/DPublishDir=$stage" manager/installer.iss
Compress-Archive -Path "$stage/*" -DestinationPath "$out/Weims-Manager-$v-win-x64.zip"
```

These commands leave the source catalog untouched. The release maintainer
must match its version, URL, byte count and SHA-256 to the archive selected
for distribution. A rebuild can have a different ZIP hash due to timestamps.
Check both architectures' drivers, the monitor, licenses, archive contents and
CRCs. Include the matching runtime source ZIP and the Manager sources. Write
`SHA256SUMS-2.0.0.txt` with lowercase SHA-256 values and two spaces before each
filename. Verify every entry again after staging.

## What was run

On 2026-11-24, on the host in the main README (RTX 4090 Laptop GPU, Windows 11), with a macOS 26.7.2 guest on a copy-on-write overlay of an existing VM:

- The VM's boot image was made again at its first start and macOS booted to the desktop with the same Mac identity.
- Graphics, the free pointer, resizing the window (the guest's mode equalled the window's pixels afterwards), Guest Tools with the clipboard both ways, the install disk hot-plugged into the running guest, sound output, and shutdown from the CLI, after which QEMU and the broker were gone within 15 seconds.
- Automated: 115 core checks, 66 WPF checks, 22 update checks, 198 broker checks, 27 integration checks, and upstream's 117 window tests.

Not run: Intel and AMD GPUs, creating a VM and installing macOS from recovery on this runtime, relative mouse motion for games, more than one display, long sessions, and the full release packaging.
