# Validation scope

## Weims Manager 2.0.0 local release candidate, 2027-01-02

The Windows x64 installer and portable ZIP were built locally. The four
Windows applications and the installer report product version `2.0.0` and
file version `2.0.0.0`. The installer retains the stable 1.5.0 application ID
and directory and checks for a separate Preview installation. The packaged
catalog points to the bundled runtime. The source catalog describes the
planned release asset. No update was published.

### Offline results

| Area | Verified on this build |
| --- | --- |
| Manager | Core passed 343 checks. The run against the extracted runtime passed 348 including those 343. Broker passed 345, USB 151 and offline runtime setup 10. |
| Updater | 49 checks passed, including stable and preview selection, drafts and downgrade prevention. Both Windows PowerShell 5.1 and PowerShell 7 passed the same 11 mocked handoff checks in isolated directories. Neither invoked the installer. |
| Desktop UI | 333 general WPF and 83 ARM64 checks passed on a separate Windows desktop. The three languages share 337 keys. PNG integrity and coverage checks passed on 272 images across both themes, both architectures, eight pages and recovery wizards. |
| Portable CLI | Nine current-controller checks and three older-controller checks passed on inert fixtures. The older controller refused the new CPU option without changing settings. |
| Reims and recovery | 5,270 Reims tests passed, 149 ignored. The controller passed 1,423 with four QEMU or radio cases disabled. Restore passed 211 with live signing disabled, APFS 28 and reims-util 96. |
| Graphics and input | The host C harness exercised 60 exports, including repeated opens, GPU detection and shutdown. Metal2Vulkan reported a device sampling precision difference. The two trackpad runs passed 532 and 712 overlapping checks. |
| QEMU and Rootstock | Four patches applied and reversed on the pinned sources. Host checks covered 85 QEMU C cases, 24 Windows backend cases with mock WHP, nine IRQ and PSCI cases, six monitor packaging tests and a page-log wraparound regression. Rootstock host suites passed 916 tests. The monitor model passed 370 tests. A separate run passed four optional mutations and repeated one control. |

The runtime contains 1,050 files. Compared with the CPU test build, 327
files match byte for byte, including both QEMU executables, the controller,
guest drivers and the pinned Rootstock 0.1.0-beta.7 monitor (ABI 8).
Only `NOTICE.md` changed among the earlier files. The 722 additions are
721 license files and the dependency inventory. All 67 dependency archive
hashes and four patch hashes matched the accompanying runtime source ZIP.

The portable ZIP's 450 files matched both the staging directory and the
extracted copy. The four Guest Tools files and the libusb driver matched
their pinned digests. The installer compiled from the same staging directory.
The release workflow leaves the bundled artifacts for `v2.0.0` to the
maintainer. Its CI test job stays enabled.

### Guest evidence and remaining checks

Before packaging, a development build booted macOS 27.2.1 with 12 and
16 vCPUs, 8 GiB and Rootstock beta.7. It passed three Metal 3 pixel checks.
With 16 workers and all 32 host logical processors available to QEMU,
two 20-second Finder drags at 1664 × 1054 averaged 47.90 and 49.55 visible
moves per second. The lowest one-second counts were 42 and 45. Those
measurements describe visible movement on one host, not GPU throughput.

This candidate has not booted a guest. The next step is to test ARM64
macOS 27 and Intel macOS 26 on separate fresh overlays with the packaged
runtime. Check graphics, input, integration, USB and shutdown. Real WHP
partitions, physical devices, Apple signing, Windows installation and a
live update from 1.5.0 were outside this offline run. Earlier guest results
below refer to their own builds.

## Windows Rootstock CPU settings, 2027-01-02

The local Manager still identifies as `2.0.0-preview.2`. Its bundled runtime
uses the separate identifier `2.0.0-preview.2.cpu1` so that a previous local
runtime remains distinguishable. The public catalog has not changed.

- The controller passed 1,423 tests in one run. Four QEMU or radio checks
  remained disabled. The tests compared generated `-smp` arguments with
  1, 7, 9, 12, 16 and 32 available threads. With 16 requested and available,
  Windows Rootstock used 8 by default and 12 or 16 with the corresponding
  override. Selecting 8 restored the default share. TCG and Linux retained
  their prior behavior. Intel WHPX command checks covered 2, 12, 16 and 64.
- The built CLI edited two isolated configurations with inert placeholder
  files. Status, the controller settings and the Manager copy agreed on
  the requested count and limit. An unrelated edit kept the limit. Invalid
  values and duplicates left both VMs untouched. The older local controller
  accepted standard edits and rejected the new flag without changing the VM.
- Core passed 343 checks plus five with the unpacked runtime. These cover a
  one-vCPU ARM64 VM and a legacy 24-vCPU configuration whose Guest Tools
  settings can still be saved without applying a pending CPU edit. Broker
  passed 345, USB 151, updater 43, mocked handoff 11 and offline setup 10.
- WPF passed 333 general and 83 ARM64 checks on an isolated desktop. The
  three languages have 337 matching keys. All 272 screenshots passed PNG
  integrity checks. The new CPU controls were spot-checked across languages.
- All four patches passed forward and reverse replay. Of 328 runtime files,
  only `reims-ctl.exe` and `weims-runtime.json` changed from the earlier local
  build below. Both QEMU executables, the beta.7 monitor and the four Guest
  Tools files matched the prior build.

These results cover configuration, command generation and packaging.
This configuration test ran before the guest measurements reported above. See [the CPU settings](arm64.md#rootstock-vcpu-limit-on-windows).

## Weims Manager 2.0.0 development build on Windows x64, 2027-01-02

This revision identifies itself as `2.0.0-preview.2` for local testing. The
released Preview 1 and stable update catalog are unchanged. No VM, WHP
partition, macOS installer or Windows installer ran in this round. The
results under Preview 1 below apply only to that older build.

### What was built

- Reims `11e90c2c120b`, its QEMU gitlink `a5c3a4f942d9` (11.2.0), reims-util
  `18fa104d6bcc`, Metal2Vulkan `8ae20d2afb38` and Rootstock `5078370405c7`.
  All four patches applied to the pinned trees, matched the build checkouts
  and reversed to their original Git trees in separate indexes.
- The output includes both QEMU system targets, qemu-img, the controller,
  reims-util, the shader compiler and the self-contained Windows applications.
  Build and test processes used the same 16 logical processors with affinity
  `0xff00ff00`. Windows, Intel and ARM64 checks refer to an x64 host.
- The controller's official `0.1.0-beta.7` monitor matches its archive, the
  pinned image hash and the QEMU ABI header. The host lab also built a local
  image for comparison. Its digest differs. Only the official image is in
  the runtime. Beta.2 and beta.6 also use ABI number 8 with different layouts.

### Offline checks

| Area | Result |
| --- | --- |
| Reims | 5,270 passed across 11 libraries on a separate native Windows desktop. 149 ignored. A dummy video driver failed two window checks. The native run covered all 5,270 in one pass. |
| Controller and recovery | 1,421 controller tests passed, four real QEMU or radio checks excluded. reims-util passed 96, restore passed 211 and APFS passed 28. One live Apple signing test stayed disabled. CDN tests used simulated answers. |
| Graphics | The C harness covered all 60 exports. Startup, a rejected create, repeated opens, GPU check and shutdown passed. Metal2Vulkan reported precision differences. Application rendering still needs guest tests. |
| QEMU and Rootstock | 85 QEMU C checks, 24 Windows backend cases with a mock WHP table, nine IRQ and PSCI checks, 916 Rootstock host checks and a fixed page-log race passed. The five targeted controller checks overlap the controller suite. |
| Monitor | 370 standard host checks passed. After adding a test history, all seven affected page tests and all four optional mutation tests passed again. The monitor image itself was never executed. |
| Weims | Core passed 311 checks plus five with the built runtime, Broker 345, USB 151, updater 43, mocked update handoff 11 and offline component setup 10. The two trackpad runs passed 532 and 712 checks, with overlap. |
| Windows UI | 319 WPF checks and 71 ARM64-specific checks passed. All three languages have the same 334 resource keys. The 272 screenshot files passed PNG checks, including eight pages and two recovery wizards across both themes and three languages. |
| Packaging | Both local runtime archives had the same SHA-256. All 328 entries passed CRC checks. Files matched staging, all 11 prior capabilities remain, and the four Guest Tools media files match Preview 1. Of 15 Intel and seven ARM64e driver records, only ReimsGraphics and RgfxGate changed on each architecture. |

The page-log mutation test originally failed to detect a missing strict
bound even with a search limit of 120,000 orders per history. A new
two-vCPU history fills the ring, then replaces the oldest entry before
publishing its head. Order 1405 now detects stale code when the test
removes the bound. The intact model passed the same order. The full
page-mark check and all four mutation tests passed at the higher limit.
This change adds test input and preserves production logic and assertions.

### Windows GPU imports

On an NVIDIA GeForce RTX 4090 Laptop GPU, a host writer touched offsets 0,
1, 64 and 4095 of each of 256 pages. Each mode ran for about three seconds.
No rendering commands were submitted. The numbers below are observations
of mismatched bytes. A page can be counted more than once.

| API | Unprotected imports | Mismatches | Imports with the QEMU gate | Mismatches |
| --- | ---: | ---: | ---: | ---: |
| Vulkan | 6,704 | 23,855 | 6,896 | 0 |
| D3D12 | 5,731 | 29,051 | 4,962 | 0 |

All mismatches were at offset zero. The two gated runs had no overlapping
writers or deferred imports. The separate QEMU gate tests cover timeout
handling. A writer can resume on timeout, so those zero counts do not
establish safety under arbitrary load, with other drivers or during a GPU
reset. The Manager parser also read 24 host-memory imports, a 7.532 ms
longest advance import and a 23.72 MiB peak pipeline cache from a separate
C harness log.

### Remaining guest checks

Boot a fresh ARM64 overlay to check Rootstock selection, cache reuse, Metal,
audio, input, USB, Guest Tools and orderly shutdown. Repeat on Intel with
WHPX and OpenCore. Check live restore, real downloads, application rendering
including Chromium, and frame pacing separately. The local archive was
built with `--runtime-only`. Release notices, distribution archives, an
installer and publication are outside this validation run.

## Weims Manager 2.0.0-preview.1 on Windows x64, 2026-12-31

The Preview booted installed copies of macOS 27.2.1 (26B131) and
macOS 26.7.2 (25G332) with separate profiles and fresh qcow2 overlays.
Builds, tests and guests used a 16-thread CPU affinity mask. Each start
was confirmed separately and the user controlled Manager and the guest
permission prompts. All three runs ended with a guest shutdown, QEMU and
Broker exit code 0, and no qcow2 errors, leaks or corruption.

| Guest | Configuration | Result |
| --- | --- | --- |
| ARM01 | vmapple, 4 vCPUs, 8 GiB, Rootstock 0.1.0-beta.2 | Full desktop test using the corrected ARM64 installation disc inserted during the same boot |
| ARM02 | Same runtime, separate fresh overlay | Corrected Manager opened entirely on screen. The bundled 0.5.0 installer paired on the first attempt, mounted both shares and detached its installation media |
| Intel01 | q35, OpenCore, WHPX, 12 vCPUs, 32 GiB | Full desktop test with the existing signed Intel 0.4.1 media. Updating the boot files on the test copy preserved the Mac model identity |

Both full runs verified SLIRP, the pinned Broker pairing, read-only and
writable SMB shares, a 4 MiB round trip, Unicode text and 512 KiB files
in each clipboard direction, and a 1 MiB write to a simulated USB device
over usb-redir. File checks used SHA-256. The guest ejected the USB device
before detach. The user checked pointer release, system and media keys,
and trackpad gestures. The guest detected sound devices. CPU, memory, GPU
and presentation counters were readable through the packaged monitor.

Metal 3 clear, render and compute each produced the expected 64 × 64
pixel buffer. Metal translation reported precision differences for some
operations. Concurrent Windows memory import tests on the RTX 4090 Laptop
GPU also reproduced lost writes at page starts. Keeping the import alive
avoided the failure in the controls. The existing safeguards remain in
place. First imports and waiting for other writers remain risk areas.

On ARM01 at 2384 × 1306, two plain left-button Finder title-bar drags to
both edges averaged 52.67 and 54.58 visible movements per second over 12
and 24 seconds. Rolling one-second minima were 49 and 51. Some individual
gaps exceeded 33.3 ms. We counted a movement only when the title-bar
buttons moved by at least two pixels. The presentation counter includes
cursor updates. Resizing and moving a file within a test share also worked.

The final portable archive matched both the ARM02 and Intel01 copies,
including all 453 portable entries and 1050 runtime entries. Offline tests
covered version selection, monitor mismatch and TCG fallback. This run
did not perform a fresh OS restore, boot the older Intel versions, install
drivers, attach real media, force a stop, change time zones, measure audio
quality, run the installer or apply a real update.

## Integrated Guest Tools on ARM64, 2026-12-31

On a fresh overlay of an installed macOS 27.2.1 guest, the Windows CLI
sent the [ARM64 package](arm64.md#guest-tools-on-macos-27) on a read-only
Files disc. Finder copied the ZIP and the disc was ejected and detached.
The user granted Accessibility to Weims Guest Tools. The menu reported an
active tap after enabling it and again after quitting and reopening the app.
An in-volume ZIP move and return, and a resize from 1436 to 1376 pixels
and back, worked with the feature enabled.

The same Rootstock guest ran with Reims graphics, 4 vCPUs and 8 GiB on
a 16-thread host affinity mask. At 1920 × 1080, a visible movement required
a change of at least two pixels between captured frames of the Finder title
bar. Timed drags used the left button alone. The minimum uses a rolling second.

| State | Seconds | Visible moves/s | Minimum | Longest gap |
| --- | ---: | ---: | ---: | ---: |
| Off, two control paths | 20 | 49.4 | 40 | 53.1 ms |
| On, same paths | 20 | 48.3 | 25 | 134.6 ms |
| On after reopening, four runs | 71 | 52.3 | 42 | 53.1 ms |

The slowest second occurred away from both alignment lines and overlapped
a 123.9 ms gap between captures. The control did not reproduce the long
stall seen on December 30. This run verifies integration. It cannot establish
a speedup or a guaranteed 30 FPS minimum.

Offline checks covered the localized Manager button, CLI guards, the installer
and rollback, 15 geometry cases and 124 simulated mouse events. Both Intel
payloads matched their original SHA-256 values. The Intel code compiled for
x86_64. No Intel VM, live Manager click, new login, physical mouse or
third-party title bar was tested in this run.

## Optional window drag helper, macOS 27, 2026-12-30

[Weims Window Drag](../guest-tools/WindowDrag/usage.md) ran in one
account on the same ARM64 guest with Rootstock and Metal. The Windows
lab cross-compiled the helper, verified the unsigned payload and used
local signing in the guest. All 15 geometry checks passed. A harness
sent 94 simulated events through the second revision of the callback.
The macOS SDK build script was syntax-checked only.

At 1920 × 1080 the same 12-second Finder drag improved from 26 to 50
visible movements in the worst rolling second. The longest interval
fell from 475.0 to 37.5 ms. Across 6 unmodified left-button runs
(76 seconds), the average was 53.8 movements per second and the
rolling minimum was 42. Each recorded movement required a change of
at least two pixels in the captured title strip. Tests included starts
at the alignment point, both screen edges, and a faster pass.

A same-volume file move, an Option copy and an edge resize passed
without a helper position change. The user LaunchAgent started a fresh
process without tracing. The final 36 seconds used that process.
Both temporary media were detached. No restart, new login, physical
mouse test or third-party title bar test was performed.

## Finder drag near the desktop edge, Windows x64, 2026-12-30

The same Manager guest stayed on Rootstock and Metal. A window capture
sampled the guest cursor and Finder's title bar in the same frames. During
the longest pause, the left edge held at x = 60 for 931 ms while the cursor
changed position 48 times. The right edge also paused 60 pixels from the
opposite side. Disabling the four tiling and margin options did not clear
this behavior. The controlled runs point to guest window alignment.

Holding Option while dragging, then releasing it 210 ms before the mouse
button, let the window cross both positions. Four runs totaling 164 seconds
had a minimum of 47 visible position changes in any full second and a
maximum interval of 56.3 ms. The closest pass reached two pixels from the
left and eight from the right. These are guest input tests with an explicit
modifier. Plain drags still stick.

With the original settings, releasing the mouse first caused a half-screen
tile in one attempt. The test restored the four settings and original window
geometry. It left the guest running. No product input mapping changed.
The run did not cover physical input, other applications or other resolutions.

## Route B Manager boot on Windows x64, 2026-12-30

The [opt-in Manager runtime](reproduce.md#rootstock-manager-lab-on-windows-x64)
booted macOS 27.2.1 (26B131) once from a fresh qcow2 overlay on a verified
private raw copy. The Manager started the controller, which selected
Rootstock 0.1.0-beta.2 automatically. The QEMU arguments, QMP accelerator
object and running VM list agreed. The first login image was captured
23.9 seconds after QEMU process creation. The user logged in.

The guest ran with four vCPUs and 8 GiB of RAM. The process tree used
affinity mask `0xff00ff00`. Reims translated Metal work to Vulkan on an
RTX 4090 Laptop GPU. Completed pipelines increased from 60 at the boot
check to 566 at handoff. The run recorded no device loss or failed disk I/O.

At 1920 × 1080, seven centered Finder drags had a median guest present rate
of 54.3 FPS. Tracking title bar displacement independently gave 52.8 and
53.3 visible changes per second over 44 and 36 seconds. The lowest one-second
counts were 47 and 51. A separate drag near the screen edge fell to eight
changes in one second. The title bar stayed in place for 869 ms. Changing
only window position reproduced a displacement shortfall. The follow-up
above measured both positions. This run left the guest running. It did not test
Intel guests, arbitrary Metal applications or concurrent writes to imported
GPU pages.

## Route B Manager lab on Windows x64, 2026-12-30

The [opt-in Manager runtime](reproduce.md#rootstock-manager-lab-on-windows-x64)
selected Rootstock for a macOS 27.2.1 test volume under a qcow2 overlay.
The previous controller selected TCG on the same chain. The tests used
synthetic GPT and APFS images. They ran the built Manager core's start guard
and changed the controller verb to `command` before executing it. This prints
the QEMU arguments without starting a guest.

All 20 disk cases matched the expected selection. A macOS 27 update over 26
selected Rootstock. The reverse selected TCG. All seven runtime checks
passed, including refusal of a monitor with the right ABI and wrong digest.
Every plan retained the Reims graphics device. The three ARM64e driver
executables matched the earlier direct QEMU boot. Intel QEMU, its capability
list and its WHPX and TCG accelerator list stayed unchanged.

The run passed 415 selected controller tests, 259 core, 344 broker, 151 USB,
167 WPF and 35 ARM64 WPF checks. These counts overlap the older runs below.
Simulated process arguments tested the running accelerator label. That
offline run did not boot through Manager, exercise live Metal rendering
or start an Intel guest.

## Route B phase 2 on Windows x64, 2026-12-30

The experimental ARM64 build lists Rootstock and TCG. It defaults to TCG and
ships no monitor. Intel lists WHPX and TCG. The two builds expose the same
devices, machine types and graphics properties as the phase 1 runtime. All
five Intel WHPX objects have identical code, read-only data and relocations
after normalizing the source paths embedded by the compiler.

| Offline coverage | Passed |
| --- | ---: |
| Weims core, broker, USB, updates, UI, trackpad, handoff and runtime ZIP | 1,538 |
| Reims graphics, windows, video, protocol and C interfaces | 4,347 |
| Selected controller, restore and utility checks | 409 + 209 + 88 |
| Rootstock host tests and monitor models | 844 + 324 |
| QEMU helpers, mixed C/Rust tests, Windows backend and Python guards | 14 + 10 + 19 + 6 |

The 7,808 checks count each passing case once. The four controller fixtures
in the [offline lab](reproduce.md#rootstock-offline-lab-on-windows-x64) and
three longer runs of the page models are included in their parent suites.
The Windows tests inject WHP calls. They cover cancellation without an
acknowledgement, a MOV racing a kick, stale exits after reset, rollback of
split mappings and device reentry. A controller fixture removes the monitor
after a successful probe and verifies TCG selection on the next check.
No WHP partition, VM or installer ran. Driver imports under
concurrent writes, actual exit latency, guest graphics and performance
remain unverified.

## Route B phase 1 on Windows x64, 2026-12-30

The experimental worktree follows Reims `f7e2984`, its QEMU submodule
`b06103f`, reims-util `09b5153` and standalone Rootstock `46b201a`.
The controller probes Windows x64. QEMU's build still requires Linux for
Rootstock. The staged ARM64 executable lists only TCG. Intel lists WHPX and
TCG. The local b4 bundle contains neither the monitor nor its WHP host.
No VM or hypervisor partition was started.

| Offline coverage | Passed |
| --- | ---: |
| Weims core, broker, USB, updates | 256 + 344 + 151 + 43 |
| WPF, ARM64 WPF, update handoff, trackpad, setup | 167 + 26 + 9 + 532 + 10 |
| Reims window, graphics protocol and C interfaces | 837 |
| Reims core, Vulkan and video | 1,955 + 889 + 666 |
| Selected controller tests, restore and util | 408 + 209 + 88 |
| Rootstock host tests and monitor models | 844 + 324 |
| QEMU host helpers, cross-language fixtures and Python guards | 14 + 9 + 6 |

These 7,787 checks exclude skipped tests and repeated runs. The host count
includes four assertions run in the debug profile. The controller count
includes the three fixtures called by the [offline lab](reproduce.md).
The long monitor suite ran separately against the same source and image.
The tests used temporary profiles, simulated processes, local sockets and
offscreen or isolated desktop fixtures. The VM integration project compiled
only. The Inno Setup installer was built and left unexecuted.

A Windows AF_UNIX peer sent a delayed QMP `SHUTDOWN` with reason `guest-reset`
then closed. The unmodified first-boot wait saw 0 of 80 events at 50 ms
polls and 0 of 5 at 2 s. Reading events between polls saw all 85.
Neither implementation inferred a reset from a silent close. A separate test
covers normal shutdown. Two engine regressions first reproduced an invalid
selection after a missing macOS probe or a failed listing with partial output.
Both now select TCG. Explicit support and explicit rejection were also checked.

All 141 runtime paths, 11 declared capabilities, 41 Intel and 114 ARM machine
names, and 414 Intel and 374 ARM device names from the previous 2.0 test build
were present. Both graphics devices gained `snapshot-channels`. All 15 Intel
and 7 ARM64e driver executables matched their manifests and the controller's
embedded bytes. Reassembly matched every staged file. The local runtime ZIP,
portable ZIP and setup checks were independent of the public runtime catalog.

The standalone WHP consumer linked 13 platform imports. Only its PE import
table was inspected. The lab compared 32 CPU affinities, 31 secondary startup
records, interrupt delivery and 120 MMIO transfers with an in-memory bus.
It used the optional Stela BAR client without the Stela CPU engine.
The controller-pinned beta.2 header matches QEMU exactly. The newer standalone
monitor adds capabilities at ABI 8 and was kept separate.

This build has no guest measurements. A fresh restore, a real reboot, guest
Metal, input, USB, audio, suspend and sustained frame rates still need VM
validation. Earlier desktop measurements below belong to earlier builds.

## ARM64 desktop on Windows x64, 2026-12-29

After the user completed Setup Assistant, the existing macOS 27.2.1 guest
remained on the same boot. All desktop checks used the secondary display.
The guest reported arm64 and Metal 3. Metal buffer fills at 4 KiB and 1 MiB,
an explicit render-pass clear, Core Image inversion, MPS blur and two custom
compute grids passed readback checks. A JavaScript for Automation call that
passed threadgroup sizes as objects left the texture unchanged despite a
completed command buffer. Passing native MTLSize values via NSInvocation
produced the expected 4096 pixels. The 4 MiB file comparison, RTF round trip
and JPEG conversion with resize passed.

Three scripted Finder drags delivered 9.0, 9.7 and 8.9 guest presents/s.
Median intervals were 109.7, 101.2 and 104.4 ms. The Reims pacing samples
reported 1.0 ms of median GPU work per frame, 1% GPU busy and 380–384% CPU
across four TCG threads. Host window presents include cursor redraws and
exceeded 62/s. Four Finder View menu clicks took 2.57–3.52 seconds until
the first observed menu pixels, including command and capture overhead.
There was no matching Intel benchmark or long-duration application test.

Reims file transfer exposed a port issue. Files worked on virtual port 3.
OUTBOX behind the automatically created hub at 4.1 had address zero and
no I/O. After ejecting Files, attaching the same OUTBOX image directly on
port 3 allowed a report transfer with matching SHA-256 on both sides.
The temporary devices were removed. Physical USB, external networking,
audio playback and shutdown were outside this test.

## ARM64 restore and first boot on Windows x64, 2026-12-29

With the same 2.0 preview as the Intel follow-up, the CLI restored the local
macOS 27.2.1 (26B131) IPSW in 158 seconds. The test used a new profile, a
standalone 128 GiB sparse raw disk, 4 emulated vCPUs, 8 GiB, Ambrosia 0.1.6
and Reims graphics. The host obtained tickets from Apple. Guest networking
was disabled. The main display showed the VM on both starts.

The automatic transition between boots failed. QEMU logged one `guest-reset`
request about 203 seconds into the first boot. The controller reported an
EOF without a shutdown reason and exited with code 1. Offline APFS inspection
found Data in the System volume group and no outstanding EACS request in
Preboot. The auxiliary storage passed the first-boot readiness check and did
not request recovery. Starting the **same** VM again let the controller finish
first boot, remove both pending markers and return 0. No second restore was
needed.

The second QEMU process started at 15:41:37. At 15:49:34 the guest display
showed Setup Assistant's language selection page. The 7 min 57 s interval
ends at the first positive sample. Several earlier frames were black while
disk I/O continued. QMP reported no failed disk reads, writes or flushes
in the last sample. The VM was left running for the user. Account setup,
desktop login, Metal workloads, shutdown and later cold starts were not tested.

A Windows AF_UNIX test paired the controller's polling loop with a mock
server that sent `SHUTDOWN` between console polls and closed the socket.
At a 50 ms interval the original loop read 0 of 20 events. Waiting for events
until the next poll read 20 of 20. A single pair at the normal 2 s interval
gave the same result. Closing without an event never counted as a reset.
This change was tested in the harness only. Automatic restart remains open.

## Intel compatibility follow-up, 2026-12-29

One macOS 26.7.2 (25G332) test boot on WHPX used a fresh overlay, 12 vCPUs,
32 GiB, Guest Tools 0.4.1 and the rebuilt 2.0 preview. The disposable launcher's
`-action reboot=shutdown,shutdown=poweroff` was limited to this test. The shipped
launcher still allows a guest to restart normally.

- The preceding run's firmware and crash report recorded a type 14 kernel fault
  during shutdown, with `heap` as the current process. QEMU logged a guest reset.
  The running process name alone does not establish the cause of the fault.
- Manager and CLI now use the upstream timed QMP key sequence on QEMU 11.2 and
  later. After login and the same graphics, file and USB checks, one CLI shutdown
  produced QMP `SHUTDOWN` with reason `guest-shutdown` in 10.16 seconds. There was
  one firmware boot, no reset and no new firmware panic. This single run cannot
  establish whether the key timing affected the earlier crash.
- With nested virtualization disabled, the old stock profile with an extra VMX
  request generated 12 CPU warnings instead of 192. All 12 concern ARAT.
  The stored CPU string was unchanged. Time from the CLI launch to window open
  changed from 22.69 s to 3.05 s. The different monitors and two individual
  runs limit the comparison.
- Windows and macOS both reported a 1920 × 1080 client area on the main screen.
  A Metal fill and readback of 4096 bytes, a 4 MiB shared-folder round trip with
  matching hashes, write denial on a read-only share and attachment, reading and
  removal of a read-only virtual USB disk passed. Audio playback and physical USB
  were outside this test. The two-file disk chain and qcow2 check passed after exit.
- A separate SDL window test on a non-interactive Windows desktop used the
  same window constructor without booting a VM. On the 150% screen the old
  policy produced a 2560 × 1440 client for 1920 × 1080. The new policy produced
  1920 × 1080 at both 100% and 150%. A 3840 × 2160 request shrank to 2528 × 1426
  with the full frame inside the 150% screen's work area.
- Offline checks passed for Core (256), Broker (344), USB (151), updates (43)
  and the window library (357, including 12 sizing checks). One external touchpad
  check was ignored. The runtime's 141 files matched the build. All 451
  entries of the local portable ZIP passed CRC verification.

## Manager 2.0.0-preview.1 migration build, 2026-12-29

Built from the 1.5.0 release in an independent worktree. The Windows runtime uses
Reims `ac013a219`, its QEMU `683ece2c4` and reims-util `03cc8f5d2`.
Each patch was replayed against its own base in a temporary Git index. The files matched
the inputs to the build. The two QEMU 11.2.0 targets listed the Reims graphics device.
The Intel build reported q35 and WHPX. The ARM64 build reported vmapple and TCG.
The OpenCore guest driver manifest matched the hashes of all 15 packaged bundles.
Only the original three graphics bundles are selected for Intel VMs.

Offline checks passed with the project SDK and isolated profiles:

- 247 Core, 344 Broker, 151 USB, 43 update and 9 mocked handoff checks.
- 167 WPF checks on a separate desktop and 26 ARM64 control checks.
- 532 Windows trackpad checks, 8 C harness tests and 3 ABI export tests.
- 355 window tests using one process per test. The external touchpad test remained ignored.
  A shared process left video and window state behind and failed even with one test thread.
- The prior 1.5.0-local.1 archive passed eight setup checks. The bundled 2.0 preview
  passed nine, including an empty, isolated ARM64 registry and accelerator discovery.
  All 141 runtime files matched the final build by SHA-256. The portable ZIP passed
  CRC verification for all 451 entries. The 86 bundled DLLs matched 66 CLANG64 packages.
  Only the local output contains the preview catalog. The tracked download catalog
  still names the published 1.5.0 runtime.

This earlier migration pass was offline. See the Intel and ARM64 follow-ups above for guest results.
Windows ARM64 uses a separate controller and registry. It does not provide the Intel guest's
audio, Weims USB workflow or Guest Tools integration. See [ARM64](arm64.md).

## Manager 1.5.0 release build, 2026-12-21

The release build uses the GitHub catalog for runtime 1.5.0. The runtime ZIP matched the local build's executables, firmware and libraries. The source archive passed its ZIP integrity check and contained the 58 dependency archives named in the manifest with matching SHA-256 hashes.

The 446 files in the local Inno Setup manifest matched the self-contained output. The runtime ZIP is a separate release asset. Setup tests verified extraction, host detection, reuse, cancellation and reporting a missing remote package. The installer was not run on the host.

## Manager 1.5.0 local installer, 2026-12-21

The test installer and portable ZIP include Guest Tools 0.4.1 and a separate runtime ZIP built from the three revisions and patches in `sources.json`. To make this layout, use `manager/package-runtime.py --runtime-only` with a local version such as `1.5.0-local.1` and pass the resulting ZIP to `manager/build.ps1 -SelfContained -RuntimeArchive <zip>`. Only the output catalog selects the bundled runtime. The source catalog still names the published download.

On Windows, 212 Core checks, 344 Broker checks, 151 simulated USB checks, 43 update checks and 9 mocked update handoffs passed. The packaged CLI prepared a new profile offline in a path with spaces and Chinese characters. Eight setup checks covered validation, reuse, cancellation, replacing an older managed runtime without deleting it, and a simulated HTTP error. The rebuilt runtime passed 532 device-independent trackpad checks, 183 window library tests and the frame counter test. QEMU listed the virtual trackpad, USB redirection and graphics devices.

On macOS 26.7.2, Swift 6.4.2 passed 70 Foundation checks and 11 offscreen panel checks in each of English, Simplified Chinese and Japanese. The open-pipe test now duplicates the write descriptor before launch because subclassing Foundation's Process failed on macOS. The signed app matched the project's certificate and the installed 0.4.0 app's designated requirement. The install disk, helper archive and DMG contained the same six application files. The packaged Broker sent the archive to a simulated 0.4.0 client in one frame with the expected hash.

The Inno Setup manifest and the portable ZIP each matched all 447 files in the self-contained build. The installer was compiled but not run. This round did not boot a VM with the rebuilt runtime, exercise a physical trackpad or USB device, install the new helper, or authorize a time zone change.

## Trackpad gestures in the test runtime, 2026-12-21

This test uses a separate build of the pinned runtime and an isolated Manager profile. The per-VM setting `trackpad_gestures` defaults to true for new and existing VMs without a saved preference. An explicit false survives a save and reload. Manager adds `usb-weims-trackpad` on USB 2 port 8 only when the runtime advertises `trackpad-gestures`. The other seven ports, tablet, keyboard and media keys remain available. Older runtimes leave the switch unchecked and unavailable without changing the saved preference.

### Reproducing the input checks

With the patches in `sources.json` applied and `WEIMS_MSYS2` set to an installation with CLANG64, run the following from the repository root. The second command needs a Windows Precision Touchpad. It uses the device's report layout to build test frames in memory. Neither command opens a window, starts a VM or injects input.

```powershell
pwsh -File .\manager\test-trackpad.ps1
pwsh -File .\manager\test-trackpad.ps1 -Descriptor
```

The native checks cover feature report lengths and mode changes, stable finger types and IDs, reordered or replaced contacts, lifts, focus cancellation, queue overflow, duplicate click and wheel filtering, and one-finger pointing. The descriptor run adds parallel and hybrid HID reports, palm rejection, duplicate contact IDs, and the button and pressure transitions of a mechanical clickpad. The five-slot, 29-byte device tested here passed 536 assertions including the 356 device-independent ones.

### Review fixes tested offline, 2026-12-21

The revised native suite passed 532 device-independent assertions. It checks a held click as fingers join or leave, both orders of mouse and HID release, repeated cancellation, short USB reads, slot reuse, overflow and anonymous input across hotplug events. The two affected QEMU source files compiled with warnings treated as errors. Both patches applied to the pinned sources and matched the files tested.

The window library passed 183 tests, including successful and refused pointer locks and unlocks. SDL handles relative mouse input alone because its raw buttons and wheel bypass the display window. An offscreen WPF check verified manual QEMU path edits in both directions against the launch preview and preserved the VM's default and explicit opt-out. The full WPF suite compiled. No runtime was packaged and no physical touchpad or VM was used for these fixes.

### Earlier test runtime results

The isolated build passed 205 Core, 162 WPF, 337 Broker, 151 simulated USB, 43 update and 9 update handoff checks. These include the default switch, saving an opt-out, turning gestures back on, and preserving preferences with older runtimes. The window library passed 182 tests. The existing C interface test for the frame counter also passed. Both runtime patches applied to clean indexes for the pinned commits and matched the compiled sources. The packaging check found the device in the new QEMU build and rejected the previous build. No live USB passthrough or installer tests were run.

On Windows 11, a foreground window linked to the runtime's input handler received two through five contacts. Its 1,421 forwarded frames ended with 16 releases and no contacts left down. All four focus losses left no active contacts. No frames were forwarded out of focus. Three- and four-finger gestures did not also invoke the Windows shell.

On a new copy-on-write test disk, macOS 26.7.2 enabled multitouch and read the first complete USB contact report. The first build left every finger type undefined. An AppKit view received up to four touches, yet counted no precise scroll, zoom or rotation events. The new regression test for two distinct finger types fails against that first build. The second build assigns finger types while preserving contact identity. The firmware, OpenCore and Mac model were kept the same for comparison.

On the second test overlay, the same AppKit view saw up to five active touches and counted 362 vertical scroll events, 308 horizontal scroll events, 1,304 momentum events, 69 magnification events and 2 rotation events. These are event counts. One gesture can generate many events. A three-finger upward swipe opened Mission Control. Spreading a thumb and three fingers showed the desktop. The test window counted no smart zoom, secondary click or discrete swipe events in this run. In Safari, a two-finger double tap zoomed the page and a horizontal swipe went back. In Finder, a two-finger tap opened the context menu but a physical two-finger click did not.

A foreground check on Windows detected six two-finger button presses and six releases. This clickpad reports a mechanical button and no pressure axis. The third build maps a closed switch to normal click pressure and restores resting pressure on release. On the third overlay, pressing with two fingers opened Finder's context menu exactly once on button down. Tapping, scrolling and Mission Control still worked. A two-finger swipe from the right edge opened Notification Center, and a three-finger horizontal swipe switched desktops. Force Touch, haptic feedback, other touchpad models, App Exposé and three-finger drag were outside this test.

## Guest Tools 0.4.0 time zone selection ([#19](https://github.com/H0yeR404/weims-vgpu/issues/19)), 2026-12-21

- **Windows broker.** All 344 checks passed with default globalization and again with NLS forced. TLS tests cover authentication, capability negotiation, malformed queries and matching replies. Connecting alone sent no time zone. When the Windows ID had no IANA mapping, the reply carried a null value.
- **macOS 26.7.2.** Apple Swift 6.4.2 passed 33 checks covering zone names, daylight saving time, fractional offsets, search and stale replies. An offscreen AppKit test with a simulated host passed 19 checks in each of Chinese, English and Japanese. It checked the default choice, offline and same-zone results, manual search, previews and window margins. The test compiled the authorization script without executing it.
- **Installation.** The signed 0.4.0 archive satisfied the installed 0.3.2 app's signing requirement. Installing from the extracted archive kept the pairing, restored both shared folders and left `Australia/Melbourne` in effect. The same six app files were present in the install disk, update archive and DMG. The packaged broker sent the 832,000-byte archive through an in-memory test stream in one update frame. The received archive matched its advertised SHA-256.
- **Time zone changes.** In the menu bar test, applying the Windows time zone changed `/etc/localtime` to `Asia/Shanghai` and the offset to UTC+08:00. Choosing Melbourne manually restored `Australia/Melbourne` and UTC+11:00. The guest sampled the zone every three seconds for five minutes and recorded only these two changes.

The original report did not specify how macOS selected the US time zone. The test guest started in Australia. This run did not test automatic update delivery over the broker, a guest reboot or location-based time zone changes.

### Review fixes tested offline, 2026-12-21

Run the Foundation checks from `guest-tools` with the command in [Tests/main.swift](../guest-tools/Tests/main.swift). All 70 passed with Swift 6.4.3 on Linux. The offset tests compare the entire result set with Foundation at a fixed date. Local child processes simulate success, cancellation, timeout, a pipe left open, a late exit after closing and a failed launch. No command changes a time zone.

The helper and both test programs cross-compiled for x86_64 macOS 13. [Tests/panel.swift](../guest-tools/Tests/panel.swift) includes the commands for an offscreen AppKit check in all three languages on macOS. This offline round preceded the native panel checks and the signed 0.4.1 build recorded above.

## Manager 1.4.0: disks for the VM, icons for Light and Dark, 2026-12-10

Manager only; the runtime is the 1.3.0 build, unchanged. Everything in 1.4.0-pre.1 (below) is in this release; what follows is what was added and tested since.

- **Automated.** 192 core, 43 update, 156 WPF, 9 update hand-over, 185 USB and 37 integration checks on the release sources. The USB checks now include an NBD server's protocol (59 checks, handshake, every request, wrong requests answered without dropping the connection, 16 requests in flight, a second client refused), `qemu-img` of the runtime reading and writing a disk through it, as fast as upstream's `qemu-nbd` at large requests and faster at 16 requests in flight, the choice of which disks may be given (a disk Windows needs, several disks, no medium refused), and plugging and unplugging virtual USB disks in the runtime's QEMU without a guest, SeaBIOS booting from one.
- **Letting go of a disk, as administrator** (28 checks, a 256 MB virtual hard disk made for the test and removed after): both ways, locking the volumes, and locking plus taking the disk offline, read and write the whole disk, give back intact volumes and files, and keep Windows from mounting a partition table changed meanwhile; refused while a file on it is open; the helper ended by force leaves a locked disk back with Windows at once and an offline one for the journal to bring back. The socket's ACL lets an unelevated `qemu-img` connect only with write access to it.
- **Disk images in macOS 26**: `usb-bot` and `usb-uas`, from a file and through Manager's NBD server, 512- and 4096-byte sectors, erased as exFAT, 2 GiB written and read, data checked by SHA-256 after a remount. `usb-uas` was faster (about 710 MiB/s through NBD, against 320 for `usb-bot`), but with a slow USB stick behind it QEMU stopped on an assertion (`hw/usb/core.c:574`) when macOS aborted a command, because QEMU's UAS abort handling is unfinished. Manager uses `usb-bot`.
- **A USB stick given as a disk** (Kingston DataTraveler, 346d:5678), through Manager: macOS saw the files on it; a 64 MB file written at about 2.3 MB/s (Windows writes the stick at 5.2) and a 252 MB file read, SHA-256 the same in Windows afterwards; refused with nothing changed while a file on it was open in Windows; pulled out while the VM had it, the session ended in 7 s and QEMU went on; the helper ended in Task Manager, the stick came back to Windows, the page said so and asked for no Repair; macOS shut down while it had the stick, the stick came back. Given as a USB device the same evening, it went through the forwarding of 1.4.0-pre.1 as before. A stick with no medium (as macOS's eject leaves it) was refused before the administrator prompt.
- **A USB 3 hard disk in a UAS enclosure** (Seagate Expansion HDD, 4 TB, 0bc2:2037, exFAT, a fixed disk, so taken offline for the session): read-only from the command line, a 1.5 GB file read in 10.8 s with the SHA-256 Windows has, as fast as Windows reads it, no write reached the disk; read-write from the USB page, 2 GiB written in 36.6 s and read back in 16.2 s after a remount, SHA-256 right, no errors. The disk came back online both times, its files unchanged.
- **An iPhone 16 Pro** given again through the 1.4.0 USB page: the replug, macOS's switch to its other configuration, Finder showed it, given back with nothing left to repair.
- **The release build.** The 1.4.0 installer upgraded an installed 1.3.1 to Weims Manager 1.4.0 beside an installed Weims Manager Preview 1.4.0-pre.1, which it left alone. The installed Manager showed 1.4.0, the VS Code icons for Light and Dark, the USB page with the choice of how a disk is given, and the 1.4.0 notes.

Not tested: Windows or macOS sleep while the VM has a disk; APFS on a given disk; two disks at once; a disk given back from Manager without ejecting it in macOS; updating from an installed 1.4.0-pre.1 through Software updates (pre.1's own update code runs it, and installs 1.4.0 beside the preview); guests other than macOS 26; Windows 10.

## Manager 1.4.0-pre.1: USB devices and earlier versions, 2026-12-10

Manager only; the runtime is the 1.3.0 build, unchanged. Its QEMU already carries `usb-redir`, which all the tests below used.

- **Automated.** 183 core, 43 update, 148 WPF, 9 update hand-over, 80 USB and 86 USB-against-QEMU checks. The USB checks run Manager's usbredir host against a simulated device and against the runtime's QEMU without a guest, SeaBIOS reading and writing a simulated stick through `usb-redir`. The hand-over checks run the real `update-manager.ps1` with the installer and process launches mocked, going back from a preview to a stable release included: the stable channel saved and the preview's uninstaller run.
- **The driver steps by hand first.** Before Manager did them, the steps of the elevated helper were run by a test script on a USB stick and on an iPhone: `libusb0.sys` as an upper filter, Windows' functions of the device disabled, put back after. Memory Integrity was on; the driver loaded.
- **A USB stick** (Kingston DataTraveler, 346d:5678) in macOS 26: through a test forwarder, a 64 MB file written in about 32 s and read back with the same SHA-256; through `Weims.Cli usb-attach`, given in 12 s including the administrator prompt, seen in macOS, given back with `usb-detach` in 2 s, the service and the driver file removed. Without ejecting it in macOS first, Windows asked to repair the stick's exFAT volume afterwards.
- **An iPhone 16 Pro** (iOS 27.2.1) through the USB page: Windows' Apple service held the device, so Manager asked for a replug; after it, macOS switched the phone to its other configuration and the forwarder followed it in 0.2 s. Finder showed the phone, `devicectl` listed it as paired, Xcode installed and launched an app. Giving it back and pulling its cable while the VM had it left QEMU running. Three faults showed in this run and were fixed and tried again: the helper retried a function Windows would disable only at the next start every 0.8 s; Repair showed while a session was still going; an absent disabled function was dropped from the journal and stayed disabled.
- **An iPad Air** (5th generation, iPadOS 27.2.1) through the USB page on the daily VM: the same replug and switch, Finder and Xcode worked, giving it back left one function to Repair, which enabled it after a replug.
- **Unplugging.** A function that is not there when a device is given back (unplugged, or still in the mode macOS switched it to) used to stay disabled until the device was plugged in again and Repair clicked. The helper now takes the disabled mark off such a function itself (the test script had read the wrong property, 0x0A, the driver key, in place of CM_DRP_CONFIGFLAGS, 0x0B, and so never wrote it). Tried with the iPad: given back while in macOS's mode, the photo function's mark was taken off and no Repair was asked for; its cable pulled for more than 20 s while the VM had it, the forwarder ended as unplugged and the helper put the filters back and took both functions' marks off with the device absent; plugged in again, it worked in Windows. Pulled and plugged in again within 20 s, it went back to the VM, as designed.
- **Going back.** This preview's installer put Weims Manager Preview beside an installed 1.3.1. In it, Install another version refused while two repairs were open, and a Repair clicked while the iPad was unplugged could not finish; its message now names the device and says to plug it in. After the repairs, it listed the older releases, downloaded 1.3.1 from GitHub, installed it, started it, uninstalled the preview and saved the stable channel.

Not tested: Android phones, cameras, sound and other USB devices; two devices at once; the helper ended by force; updating to this preview from an installed version; guests other than macOS 26; Windows 10.

## Manager 1.3.1: five appearances and a custom picture, 2026-12-09

Manager only; the runtime is the 1.3.0 build, unchanged, and nothing about it was tested again.

- **Automated, on this version's sources.**
  - 169 core checks, 39 update checks and 142 WPF checks pass.
  - The new WPF checks cover:
    - the five appearances in the picker, in order;
    - Light and Dark plain in VS Code's colours, with no picture frosted;
    - Snow and Shadow over their pictures, with the light and the dark icon;
    - the brightness test reading the snow picture as light and the shadow picture as dark;
    - a file that is not a picture refused, with nothing kept;
    - a dark and a light custom picture taking Shadow's and Snow's glass and icon, still shown after the chosen file was deleted;
    - a 4000-pixel picture shown 3840 wide;
    - an unreadable saved picture falling back to Light;
    - `theme.txt` from 1.3.0 not being read;
    - the picker's text following a change of language.
- **README screenshots.** The four screenshots were taken from the 1.3.1 build with PrintWindow, each appearance on a profile of its own with the test VM's configuration; no VM was started.
- **By the person at the PC.** A test build before the scroll-bar change, on a profile of its own: the appearances and a custom picture of their own. They reported it working and asked for the scroll bars at the right edge. That change, the reset to Light and the version were checked by the automated tests only.
- **The release package.** Built with `manager/build.ps1 -SelfContained`, Inno Setup and `Compress-Archive`. The ZIP has 436 files, as 1.3.0's has. The published Manager opened its window on an empty profile. The runtime files are 1.3.0's, their hashes unchanged. The person at the PC then tested the package themselves and reported the test done before publishing; which functions they went through is not recorded here.

Not checked:
- updating an installed 1.3.0, and the shortcut icons afterwards;
- HEIC and JPEG XR pictures, which depend on Windows codecs;
- high-DPI screens and high contrast;
- Windows 10.

## The release build of 1.3.0, 2026-12-07

Built from this tree: the sources fetched by `scripts/fetch.ps1` at the pinned commits with the patches applied, `scripts/build.ps1` (runtime record: reims-vgpu `abc5591f0`, capabilities through `stop-request` and `frame-count`; QEMU lists `x-stop-request` and `x-frames` on `reims-graphics-pci`), `package-runtime.py --version 1.3.0`, Manager self-contained, and the installer. Release files: `Weims-Manager-1.3.0-Setup-x64.exe`, `Weims-Manager-1.3.0-win-x64.zip`, `weims-runtime-1.3.0-win-x64.zip`, `weims-runtime-1.3.0-sources.zip`, `SHA256SUMS-1.3.0.txt`. Guest Tools stays 0.3.2.

- **Automated, on the release sources and runtime.** 169 core, 131 WPF, 39 update, 374 broker and 28 integration checks pass, the broker and integration groups with the built QEMU and no guest; upstream's window crate, 182 tests.
- **The release Manager.** Started on a copy of the test VM's profile in each appearance: version 1.3.0 in the sidebar, no runtime notice for the runtime chosen by hand; the README's two screenshots are of that.
- **By the person at the PC.** The release Manager on a profile of its own (`profile-1.3.0`) with the release runtime, the test VM of the sections below started from it (22:32, QEMU from `build/weims-runtime`); they reported the test done before publishing. Which functions they went through is not recorded here.

Not checked by us with the release files: the runtime ZIP installed by one-click setup, which needs the published release.

## Manager's glass look and live performance, 2026-12-07

Manager draws its panels as frosted glass over a picture: snow in the light appearance, shadow in the dark one (`Assets/snow.jpg`, `Assets/shadow.jpg`, 1496 × 1051). WPF has no backdrop blur, so the picture is blurred once, at a quarter of its size, when a theme is applied, and each panel draws the part of the blurred copy behind it (`GlassPanel`, `Backdrop`). The appearance switch moved to the top bar; the language picker is at the bottom of the sidebar. Windows high contrast shows system colours with no picture. The message boxes Manager showed (an operation that did not complete, the Mac model change, a required runtime update, force stop, a pairing reset, the recovery wizard's errors) are now the Manager's own rounded card, in its theme and language.

The icon is new too. `Assets/weims.svg`, the README's, is a tile cut diagonally into snow and shadow, with a blue and pink W across it. The app has the two halves as icons of their own: `weims.ico` (snow, the exe's, the installer's and the default) and `weims-dark.ico` (shadow, also copied beside the exe), each drawn at every size from 16 to 256 pixels (`Assets/weims-snow.svg`, `weims-shadow.svg`). The windows take the icon of the appearance, and so do the Start menu, desktop and pinned taskbar shortcuts that start this exe; Manager sets them when the appearance is switched and when it starts, which puts back the dark icon after a reinstall.

**Overview → Live performance** reads the selected VM once a second while that page shows: QEMU's processor time against the VM's processors, its busiest GPU engine from Windows's `GPU Engine` counters, its working set against the configured memory, and the frames its windows presented, from the display device's new `x-frames` property where the runtime record names `frame-count`. The runtime counts a frame in `reims-vgpu-window` each time a window presents one (`rvg_frames_presented`, `window.patch`); QEMU's `reims-graphics-pci` reads it for `x-frames` (`qemu.patch`).

- **Automated, on the host.** 169 core, 39 update, 337 broker, 131 WPF and 28 integration checks pass; all projects build with no warnings. New: the processor share, the GPU sum per engine and the busiest engine of one process, the frame rate and a counter that went back; a reading of a real process (this test's) with frames from a QMP stand-in; the monitor's figures, units and bars, its dashes and notes without a VM, GPU counters or the frame count; the snow and shadow pictures and their frosted copies; the opaque dropdowns; a notice card with one button; each appearance's icon on open and new windows; on test shortcuts, the app's own switching to `weims-dark.ico` and back while another program's stays as it is, nothing changing without `weims-dark.ico`, and no rewrite of a shortcut that already matches. Screenshots of all pages in both appearances and three languages, at the default and the minimum window size, the wizard and the dialogs were looked at. In the runtime: 182 window-crate tests (one new) and the reims-vgpu-c tests and C harness pass; the trial runtime built and lists `x-frames` on the device.

- **In a guest.** The test VM of the re-pin section, on the rebuilt trial runtime, started with this tree's CLI, the redesigned Manager open on its profile. Read over QMP at the login window, `x-frames` went from 5662 to 5822 in 5.5 s, 29 frames a second; Windows's counters gave QEMU 6 % of the VM's 12 processors, a 12.8 GiB working set of 32 GiB, and 9.6 % on its busiest GPU engine. `shutdown` ended the VM 12 s after the request.

Not checked: the Manager's tiles beside those readings, and the frame rate while a window is dragged in macOS; the look on a high-DPI screen and in high contrast; clippy on the runtime change; the icons of an installed Manager's Start menu, desktop and pinned shortcuts. (The window and taskbar icon switching with the appearance was checked by hand on the published test copy.)

## Japanese in Manager, 2026-12-07

Manager's language picker offers 简体中文, English and 日本語 (`language.txt`: `zh-CN`, `en`, `ja`). `Strings/ja.xaml` has the same 265 keys as the English table. `Text.Get` takes the Chinese, the English and the Japanese text, all three required, so a text in code without Japanese does not compile; that covers Core, Manager and the Broker. The installer offers Japanese too.

- **Automated, on the host.** 161 core, 39 update, 337 broker, 116 WPF and 28 integration checks pass, all projects build with no warnings. New: the language values both ways and a Japanese text chosen; the Japanese table's keys equal the English ones, none empty; choosing Japanese saves it and answers in Japanese; the window title, the Updates page, texts made in code, the red dot, the shut-down-now dialog and the recovery wizard in Japanese; the navigation fits the minimum window in Japanese (its subtitle was shortened to "VM マネージャー" for that). Screenshots of all seven pages in both themes were looked at.

Not checked: the installer's Japanese pages; Japanese read by a native speaker; the Guest Tools helper in macOS, which has English and Chinese only.

## Shut down now, and automatic update checks, 2026-12-07

**Shut down now** (Manager) and `shutdown-now` (CLI) set the display device's `x-stop-request` over QMP. The guest's drivers then have launchd run macOS's `/sbin/shutdown -h now`. Manager shows the button only for a runtime whose record names `stop-request`. **Check for updates automatically** is on unless turned off (`update-check.txt` in the settings folder). Manager checks as it opens and once a day while it is open, in the chosen channel. A version it finds is pointed out by a red dot beside Software updates in the sidebar, until that page has shown it, once for each version (`update-notice.txt`); a check that fails says nothing. Shut down now asks first in a dialog of the Manager's own, a rounded card in the current theme and the Manager's language, Cancel focused.

- **Automated, on the host.** 158 core, 39 update, 106 WPF and 28 integration checks pass. New among them: the capability and the request's target, which is the display device the command line makes; the setting's default, saving and the once-per-version record; the checkbox and the button hidden for a runtime without the capability; the dialog's colours in both themes (an open dialog follows a change), its texts and buttons in both languages, Cancel focused and Esc cancelling; the dot shown for a version found, kept through a change of theme and language, gone when the page is opened, not back for that version, back for a later one, and gone with a change of channel; a request against a QEMU with no display device is reported, and the VM runs on. The integration checks ran against the runtime of the section below.
- **In a guest.** The test VM of the section below, started from a 1.2.3-numbered build of this tree by the person at the PC. Shut down now was clicked soon after the start; the log has the request, the guest's graphics contexts closed, and QEMU exited 47 s after it had started. The case of an app with an unsaved document was not tried.
- **Finding the release.** A build numbered 1.2.2, with an empty settings folder, found v1.2.3 on GitHub as it opened; at the next opening it did not point it out again. That build still showed a message box. The dot that has replaced it was then seen by hand in a rebuilt copy numbered 1.2.2, with a new settings folder: it appeared beside Software updates, and opening that page took it away and recorded v1.2.3. The new dialog of Shut down now was checked through the WPF checks and their screenshots, not by hand.

Not checked: the first start after a runtime update, where by upstream's design the request does nothing yet (launchd reads the job the drivers write only at its next start); the dot on the preview channel; the daily check of a Manager left open.

## Moving to upstream reims-vgpu `abc5591f0`, 2026-12-07

`sources.json` now pins reims-vgpu `abc5591f0` (2026-12-07, 1,457 commits after `c8419476`), its QEMU `cb715e98d` and the reims-util `92ec95fa5` it names. The patches were made again by applying 1.2.3's to the old commits and moving them onto the new ones. `util.patch` moved without a conflict. Of `qemu.patch` only `usb-media-keys` is left: the WHPX, coroutine and DirectSound fixes it carried are in `cb715e98d` as they were. `window.patch` had 27 conflicts in 8 files. Upstream's commit `6daba044b` removed click-to-capture input: its window holds the keyboard grab whenever it has the keyboard and never holds the pointer. The patch brings capture back for `REIMS_VGPU_WINDOW_FREE_POINTER=0`, keeps the free pointer as it was for `=1`, and leaves upstream's behaviour where the variable is unset. Manager always sets it. In both of Manager's modes SDL's Alt+Tab and Alt+F4 keep their defaults, as in 1.2.3. The fix for blank Dock icons and the window's fitted size after a resize are upstream's own now.

- **Sources.** Each patch applies with `git apply` to a clean tree at its commit, and the trees it makes are the ones that were built.
- **Unit tests.** The window crate's 181 tests pass on the `x86_64-pc-windows-gnullvm` toolchain, among them 1.2.3's tests of the free pointer, the system keys, the media keys, the screenshot key and the full-screen bar, and five new ones of capture. rustfmt is clean on the files the patch touches. Clippy was not run: the toolchain has no clippy component.
- **Build.** The steps of `scripts/build.ps1`, with upstream's installer writing to a folder of its own, built a runtime of 363 MiB in 90 files. QEMU lists `usb-media-keys`, `usb-redir` and `reims-graphics-pci`. MSYS2 needed `dtc`, `libyaml`, `spice-protocol` and `usbredir` added (`config/tested-msys2-packages.txt`).
- **Integration.** 1.2.3's 27 integration checks pass against that runtime.
- **A real guest.** macOS 26.7.2 on a copy-on-write overlay of an existing VM, RTX 4090 Laptop GPU, started twice with the CLI of Manager 1.2.3. At the first start Manager made the boot image and the ROM again for the new drivers, with the same Mac identity. The guest's accelerator found its Metal bundle, and Guest Tools connected. With the free pointer on and the system keys given while the window has the keyboard, these behaved as in 1.2.3: the click that focuses the window, the pointer leaving the window freely, Win+Space, Win+Tab, the volume keys, Print Screen, Ctrl+Alt+Enter and the bar, resizing by an edge, dragging windows. Alt+Tab reached macOS as Option+Tab, which macOS does nothing with, as in 1.2.3. With the free pointer off and the system keys left to Windows, capture behaved as in 1.2.3: the pointer held over the image, the Windows keys to macOS while captured, and release by Ctrl+Alt+Win, by another window, by Alt+Tab, and before the question of the close button. Both runs shut down from the CLI in 10–12 s.

Not checked: frame rates against 1.2.3; video decode; upstream's new functions that Manager does not use yet (displays plugged in and out, the guest shutdown request, more USB controllers); Intel and AMD GPUs; Windows 10; creating a VM and installing macOS on this runtime; the installer, the runtime package and an update from 1.2.3.

## The release build of 1.2.3 with Guest Tools 0.3.2, 2026-12-06

1.2.3 is the code of the sections below with the version, the stable installer identity and the notes. Runtime 1.2.3 is `build/weims-runtime` as it was built from the committed patches, packaged by `manager/package-runtime.py`; its programs ran with only Windows on `PATH`.

- **Guest Tools 0.3.2, built and signed.** Built in the test VM (macOS 26.7.2, Swift 6.4.2) from the sources of commit `05bd98d` by `guest-tools/make-image.sh`, with the project's identity restored from its backup. The script that ran it compared the result with what is expected: the app's designated requirement names the leaf certificate `9d79eabb…2609623`, which is `guest-tools/signing-certificate.pem` and the certificate of the 0.3.1 installed in that guest; `codesign --verify --strict` passes for the app and for the installer app on the image; the image mounts and holds the installer app, version 0.3.2, and the uninstaller; `install.sh` and `uninstall.sh` inside the app are the committed ones. On the host the archive and the image were checked against the guest's checksums before they went into `guest-tools/prebuilt`.
- **Automated, on the host.** 155 core checks, 31 for update selection, 374 for the broker, 27 integration checks, and the one-click setup checks with the packaged runtime ZIP. The checks of the WPF interface were not run.
- **In a guest, with the build.** The same VM was started with the self-contained build of Manager 1.2.3 and `build/weims-runtime`. The broker offered helper 0.3.2 to the helper 0.3.1 that connected, which had it installed 3 s later and restarted; the installed helper is 0.3.2, verifies, has the same leaf certificate, and launchd runs it. The share test of the sections below then passed on the shared folders "Work" and "WorkFix": 17 steps each, Finder's five copies among them, and the four known failures (symbolic link, hard link, setting and removing an attribute on the top folder); the kernel logged no missing close attributes.
- **One folder late at the update.** The helper 0.3.1 updated itself while its mounts were being made. Its log has two folders mounted and its unmounts of them refused ("Operation not permitted"); its process stayed for 16 s. The helper 0.3.2 took those two over, and its request for the third, "MAC26共享", was answered "File exists (17)" 0.3 s after it connected, while the list of mounts had that folder mounted. It was not among the links in Weims Shared Folders 23 s after that and so was not put through the share test; 2 min 18 s after the failed request it was there, listed its 11 entries and Finder made an alias on it. The helper tries a failed folder again after 60 s and logs nothing when it takes over a mount that is there, so the moment is not in its log. That the third mount was the old helper's, still being made when it was told to end, is a reading of these lines and was not looked into further.

Not checked: the installer made from this build, and an update from an installed 1.2.2 or 1.2.3-pre.1 to it; the share test on the third folder with this build; Windows 10; guests other than macOS 26.7.2; Intel and AMD GPUs.

## Installing Guest Tools over a running helper, 2026-12-06

The section below found that `install.sh` left no helper running in two of five installations over a running helper: launchd answered "Bootstrap failed: 5: Input/output error". This is the reason, and what the installer does now.

`launchctl bootout` returns, with 0, as soon as launchd has sent the helper SIGTERM, about 0.02 s after it was called. launchd keeps the job, in the state `SIGTERMed`, until the helper's process has gone; it sends SIGKILL after 5 s, and gives up a process that is still there 9 s after that ("Abandoning PID … and its process group"). For as long as it has the job it refuses a new one of the same name: its own log says `Bootstrap by launchctl[…] failed (37: Operation already in progress)`, which launchctl shows to a user who is not root as error 5. The released script asked for the new job 27 to 51 ms after the signal, so it worked only when the helper was gone sooner than that. Both failures of that afternoon were still in the guest's log store: at 16:53 the helper took 3.03 s to go; at 16:20 it did not die when it was killed, launchd gave it up after 14.0 s, and its process was there for 125.8 s, until the kernel's SMB client gave up a request. Ten installations with the released script, run as a user runs it, gave the same picture: seven worked (the helper was gone after 15 to 24 ms), three were refused 30 to 33 ms after the signal, and in those three the helper did not end until launchd killed it.

Why the helper does not always go at once was not established, but the tests point at the released script itself. The helper lets go of its shared folders when it is told to end, and the released script removes the installed app and copies the new one in the same hundredths of a second. With it macOS refused the helper's unmounts ("Operation not permitted") in two of the five installations of the afternoon and for 28 of the 40 folders in those ten installations; 3 of the 40 were let go of, and of the other 9 the helper's log says nothing: they are all in the three installations that failed, where the helper was still waiting for its unmounts when launchd killed it. In the 32 installations in which the app was left in place until the helper had gone (24 with the changed script, 8 with the released one slowed down by the test's watching) the helper let go of its folders and was gone 16 to 80 ms after the signal, and macOS refused nothing. One thing clouds the comparison of how the helper ended: those 32 were made before the host's broker was suspended for another test (see below), the ten with the released script after the first suspension, and after the second one the helper did not end by itself with the changed script either. The refusals do not depend on it: they are in the afternoon's installations too, and in none with the changed script, before or after. The released script is not the only reason for a slow end, though: with the changed script, and with nothing refused, the helper took 2.52 s to end once in that later state (it had run for 49 minutes) and 2.79 s once after a fresh start of the VM (the first installation after the login, 13 s after the helper's start; see the last test below), and 33 to 50 ms in the ten other ends of that evening, all of helpers that had run for less than ten seconds. Why was not looked into.

A second thing was found on the way. The first step of the helper as released is to look for another running program with its bundle identifier and to end with 0 if there is one, and launchd does not start a job again that ended with 0. Started by launchd beside a copy started by hand, the helper 0.3.1 ran for 22 ms; started beside the installer app, which was kept running 6 s longer than usual for this, 242 ms; both times the job had no process until the test started it. So a helper that was started while the old one's process was still there, as at 16:20, was lost, and so was one that was started while the installer app had not ended. The helper's start was changed for that.

**The changes** (`guest-tools/install.sh`, `guest-tools/Sources/main.swift`). `install.sh` notes the process of the helper that launchd runs, ends the job, and waits until launchd has no job of that name and that process is gone, three minutes at most; only then does it replace the app and ask for the job, up to five times a second apart if launchd refuses. After launchd has taken the job it waits for nothing: the installer app, which is waiting for the script, has the helper's bundle identifier, and the helper does not begin its work while that app runs. If launchd still refuses, or the old process is still there, it ends with 1 and says so in two sentences that the installer app shows. `uninstall.sh` is as released: a form of it that waits for the job to be gone before it removes anything was tested and not kept, because the released one left nothing behind either. The helper (`OtherCopies` in `main.swift`): one that launchd started as the LaunchAgent, which it knows by `XPC_SERVICE_NAME` in its environment being the job's name, no longer ends when it finds another program with its bundle identifier. It writes that to its log, asks again every 0.1 s for 5 s and every 2 s after that, and begins its work when there is none; a program that is still on LaunchServices' list while its process is gone does not count. A copy that was started by hand ends with 0 as before. The tests were all made on the test VM, macOS 26.7.2, with the released helper 0.3.1 installed over itself unless said otherwise; an installation counts as good when the script ended with 0 and the helper's log has a start and "status: Connected" after it without help from the test.

- **The released script, watched.** With a stand-in for launchctl that notes each call and what launchd says of the job right after it, six installations worked: the helper was gone 16 to 61 ms after the signal, and bootstrap came 99 to 126 ms after it, because the stand-in adds about 0.07 s. In four of the six launchd still had the job, `state = SIGTERMed`, when bootout had returned. With the helper's process stopped (SIGSTOP), so that it could not end, both installations were refused with 37, launchd killed the helper after 5.01 s, and no helper ran until the test started one.
- **Ten installations in a row with the changed script**, run as a user runs it: all ten good, in 0.18 to 0.21 s each. The helper was gone 36 to 80 ms after the signal and bootstrap came 143 to 166 ms after it. An earlier form of the change, which waited for the job only, had been good 24 times, ten of them in a row.
- **A helper that cannot end.** With the helper stopped, the changed script waited for launchd's SIGKILL and was good both times, after 5.4 and 5.7 s.
- **No helper running.** Good with the job loaded but without a process (the helper had been ended with SIGTERM, as after Quit from its menu), with no job but the files in place, and twice with nothing installed (after the uninstaller, the pairing put back by the test).
- **A helper that outlives its job**, by a stand-in: what launchd prints of the job was changed on its way to the script so that it named another process as the job's. The script waited the 7.9 s that process lived and then installed as always. A copy of the script with the wait cut to 30 turns, beside a stand-in that stayed, ended with 1 and said that the helper that ran before had not ended.
- **Through the installer app.** A build of this tree (0.3.2, ad-hoc signature) was started as "Install Weims Guest Tools" the way Finder starts it, four times. Three installations were good: over a running helper whose end hung by itself (5.7 s), over a stopped one (5.3 s), and with no job (0.2 s); the installer app ended 49 to 59 ms after launchd had started the new helper, and the helper stayed. Once the installer's launchctl was replaced by one that refuses bootstrap: the installer showed its alert, ended with 1 when the user had closed it, and had written the alert's text to the log: "Weims Guest Tools was copied to …, but macOS did not start it (Bootstrap failed: 5: Input/output error). Run the installer again. If that does not help, log out and log in: the helper starts at login."
- **The uninstaller.** The released one four times and a changed one that waits for the job (not kept) five times, each over a running helper and followed by a look 8 s later: neither left anything behind. With the helper stopped both took 65 s, because their own forced unmount waits for the kernel's SMB client, which gives up 60 s after the helper's relay has gone.
- **`launchctl kickstart -k`**, which is what the helper asks for after it has updated itself, four times from Terminal, once with the helper stopped: launchd keeps the job and starts the helper again when the old process has gone or was killed, so nothing is refused. The new helper came 7 to 8 s after the call, because launchd spaces a job's starts 10 s apart.
- **The helper that waits its turn.** A build of this tree with the changed start (0.3.2, ad-hoc signature, built in the guest) was installed, the VM was shut down and started again, and the rest was done after the login, in a state that no suspension had touched. With the changed `install.sh` throughout: nine installations, the first of them before the restart, and one `kickstart -k`, all good, and no unmount was refused in any of them.
  - *At the login* launchd started the helper, it found no other program and waited for none, was connected 0.14 s after its start and had the four folders 6.5 s after it, 4.9 s of which are the wait for the end of the login that 0.3.2 has.
  - *A second copy started by hand* while launchd's helper ran ended with 0 after 0.03 s, and launchd's helper went on: as before.
  - *Beside a copy started by hand*, twice: the test ended launchd's helper, started a copy by hand, waited until it was connected and gave launchd the job again. The helper that launchd started wrote 16 and 15 ms after launchd had started it that another copy was running, and 4 s later it was still there and had not begun; with the helper as released the job had no process at that point. Then the copy was told to end (SIGTERM) the first time and killed (SIGKILL) the second. The waiting helper noticed within 0.3 s, 4.3 and 4.4 s after it had begun to wait, began its work and was connected 0.3 and 0.2 s after that; it mounted the four folders anew the first time and took over the four that the killed copy had left the second. It was the process that had waited both times.
  - *The installer app kept running*: the same build under the installer's name with an `install.sh` that ends 6 s late, started the way Finder starts it. The helper wrote 0.33 s after its start that "Install Weims Guest Tools.app" was running; the installer ended 6.06 s after the helper's start; the helper noticed 1.3 s later (it asks every 2 s by then), and was connected 0.15 s after that. This is the test that left the job without a process with the helper as released.
  - *Three installations through the installer app as it is*, over the running helper: good. The installer app ended 56 to 63 ms after launchd had started the new helper each time, and the helper did not find it any more: no wait is in its log. In the first of the three the helper that had been started at the login took 2.79 s to end, and the script waited; in the other two 39 and 41 ms.
  - *`launchctl kickstart -k`*, once: the old helper was gone 35 ms after the signal, launchd started the new one 1.0 s later, and it waited for nothing and was connected 1.2 s after the call.
  - *Three installations with the script alone* over the changed helper: good, in 0.21 to 0.25 s each, with no wait. Then the released 0.3.1 was installed over the changed helper the same way (0.20 s); it verifies and runs.

Not checked: the changed script beside a helper that launchd has really given up. Two tries to make one, by suspending the host's broker for 150 s so that the folders could not be let go of, failed for reasons of the test itself: its own write to a share came back only after 82 s the first time, and its call of `mount` only when the broker answered again the second time, so that both installations began when the host was back. The wait for the old process was seen with the stand-in only. Also not checked: macOS other than 26.7.2; an installation from the install disk that Weims Manager plugs in, and the helper signed with the project's identity (the install disk in `guest-tools/prebuilt` is still 0.3.1 with the released scripts and has to be rebuilt before a guest gets these); two installers at once; an installation over a helper that was started by hand, which the script does not end, so that the new helper now waits beside it for as long as it runs (that wait was seen with the job given back to launchd by the test, not in an installation); the helper's own call of `kickstart -k` after an update. Of the changed start: a helper that waits beside a predecessor hanging in the kernel as at 16:20 (the waits seen were beside a copy started by hand and beside the installer app, 4 to 7 s long, not minutes, and not beside a process that launchd had given up); a logout while the helper waits; a system on which launchd does not put `XPC_SERVICE_NAME` in the helper's environment, where the helper would end as before. The two sentences that `install.sh` says when the old process is still there were reworded with this change ("… has not ended yet (process N). The new one starts when it has."), after that branch had been tested with the stand-in, and were not shown again. One consequence of the change was not asked for and not tested: when a copy that was started by hand is quit from its menu while launchd's helper waits beside it, that helper begins its work, where before no helper ran until the next login. After the second suspension of the broker the helper did not end by itself in three of the four installations in which it was told to, and launchd killed it after 5 s; the changed script waited each time, and the two of those three that were not made to fail were good. Why the helper did not end then was not looked into, nor whether the three installations with the released script in which it did not end, which came after the first suspension, have the same reason.

Found on the way and left as they are: the helper sometimes takes 2.5 to 3 s to end although nothing is refused (16:53, and the two ends named above), which the script now waits for. A helper that is started for the first time after an installation that changed its signature (the released one over the test build and the other way round, twice in all) reached the host only at its second attempt, 10 to 11 s after its start, with "Host not found" after the first; in the twelve starts of that evening that followed neither such an installation nor a login it was connected within 0.1 s. The refusal of the helper's unmounts that its sources put down to launchd taking it out of the session was seen in these installations only where the app was removed under it, with the released script; what the helper logs during an uninstallation goes with its log and was not read. The helper's log has a line now and then cut short by another thread's line.

## Shared folders that come a minute late after a logout and a login, Guest Tools 0.3.2, 2026-12-06

The section below left one thing as it was: after a logout and a login without a restart macOS refused the shared folders with "Authentication error (80)", and they came 75 to 105 s after the login. This is the reason, and what the helper does about it now.

macOS mounts a server for a user through an agent of its own, `NetAuthSysAgent`. launchd has one for each user and not one for each login (`com.apple.netauth.user.auth`, of the session type Background): it is started by a request for a mount, and it ends itself 60 s after its last reply. An agent that is still there after a logout answers the next login's requests too, and it refuses every one of them. The guest's log shows how. Asked from the new login, the agent joins that login's audit session ("NetAuthSysAgent joined audit session"), finds the name and password still on record ("already have cred for ntlm client") and has the kernel open the SMB session; the kernel asks the GSS daemon of the session the agent is in now, which launchd starts at that moment, gets nothing it could send, and the agent logs "OpenSession failed 80", three times for each mount. On the server that is a connection on which the protocol was negotiated and nothing else. Why the daemon has nothing is in Apple's published sources and was not seen on the machine, because the daemon's own log lines are private: a process hands a name and password to the system's store over one connection for as long as it runs (Heimdal, `lib/heimcred/client.c`), the store files them under the audit session the process was in when that connection was made (`server.m`), which for this agent is the login before, and the daemon of the new session looks under the new one.

- **Five refused logins looked back at, one watched.** The test VM's log store still had the afternoon's logins of the section below. In the logins of 15:09:23, 15:34:17, 15:35:13 and 15:38:41 the agent that answered was a process started in the login before (three processes for the four logins); each time it logged that it joined a new session, launchd started a GSS daemon for the user and that session, and every mount ended as described. Of the login of 15:08:28, which nobody had counted, only the helper's own log was read: four refusals in its first three seconds. In the login of 15:07:32, the one that had not been refused, the agent had last been asked a quarter of an hour before and was gone, and the helper's request started a new one. Then one such login was made with a test build of the helper that notes five times a second which of these programs run and in which session: the agent of the login before (started 16:27:12.874) changed its session 0.18 s after the helper asked for the first folder, a daemon for the new session appeared, and the four folders were refused within 6.1 s.
- **Sixty seconds, and why the folders took longer.** The agent's end is in the logs ten times without anybody ending it: 60.003 or 60.004 s after its last reply each time, four times after a refusal and six times after a mount. So every refused request keeps the agent for another minute: the earlier test build that asked again every 0.3 s was refused for as long as it asked. In the login that was watched the agent would have gone at 16:28:13.1; the helper asked at 16:28:12.194, 0.9 s too early, was refused until 16:28:18.310, the agent ended at 16:29:18.313, and the helper, which tries a failed mount again a minute later at one of its quarter-minute checks, mounted at 16:29:27.5: 90 s after its start.
- **The agent is all that is in the way.** In three logins a test build sent the agent of the login before SIGTERM before it asked. The agent was gone 0.06 to 0.17 s later, the helper's request started a new one in the new session, and the first folder was mounted 0.3 s after the request, with no refusal. The helper as changed does not do this; it waits.
- **When it happens.** Only when a user logs in again less than a minute after the agent was last asked, which is after a login that had just mounted its folders, or after a folder was mounted again. Three logins that followed a logout more than a minute after the last mount (16:25:12, 16:33:13, 16:37:31) found no agent and were not refused.
- **A second delay, found in the same logins.** macOS unmounts the folders of the login before by itself, but not at once: in four logouts it began 10.1 s after their server, the helper's relay, had gone, and they were off the list of mounts 11.0 to 11.4 s after. A login quicker than that finds them still listed. The helper took them for its own; the kernel, which reaches a server again through the new helper's relay, gave them up 1.7 and 2.8 s after the helper's start in the two logins where its log has the moment; and the helper noticed at its next regular check, 15 s after its start. In the login of 16:37:31, with no agent in the way, that alone brought the folders 17.3 s after the helper's start instead of about 7.

**The changes** (`guest-tools/Sources/SharedFolders.swift`). Before the helper asks for a mount it looks for a mount agent of this user that is in another audit session than the helper itself. While there is one it asks for nothing: it looks at the kernel's list of programs four times a second, which the agent does not notice, for 70 s at most, and mounts when the agent has gone. An agent in the helper's own session is used as before. After that wait, and the wait for the end of the login that 0.3.2 already had, it looks at the list of mounts once more and mounts what has gone meanwhile together with the rest. And mounts that were there before the helper started are looked at again 3, 6 and 10 s after the helper took them over, once in each run of the helper, so that the ones macOS gives up are mounted anew without waiting for the regular check.

- **Five logins with the change, each less than a minute after the agent's last mount.** The test script unmounted one folder every 16 s until the logout, so that the helper kept mounting it again and the agent of that login was never long out of use. In all five the helper logged that a mount agent of another login was running, asked for nothing (the server's trace has no request for a mount in that time; in the fourth and fifth it has the kernel's own attempt to bring back the mounts of the login before), and waited 30.1, 25.9, 39.9, 31.7 and 35.7 s; nothing was refused. For the first four there is macOS's own log: the old agent ended 60.003 or 60.004 s after its last reply, the helper's request started a new agent 0.13 to 0.22 s later, and the first folder was mounted 0.44, 0.49, 0.50 and 0.38 s after the old agent's end. In the first three, which found no mount of the login before, the fourth folder followed 1.13, 1.10 and 1.14 s after that end, and the folders came 34.7, 34.1 and 45.9 s after the helper's start: as long as the old agent had left to live, which the test made nearly as long as it can be. Without the change the same login took 90 s.
- **Mounts of the login before, with the change.** The fourth login found three such mounts and had one folder to mount. It mounted that one 0.38 s after the old agent's end; the three, given up by the kernel long before, were found to be gone at the first early look, 3 s after the round was done, and mounted then: 4.5 s after the agent's end. That is what the look after the waits is for. It was added then and built into the test build once more: the fifth login, in which the server's trace shows the kernel trying all four mounts of the login before again a second after the helper's start, mounted all four folders in one pass, the first 0.3 s and the fourth 0.9 s after the wait was over.
- **A login after a restart.** With the test build of the first four logins (the look after the waits was not in it yet; it adds one reading of the list of mounts): the helper reached the host at its third attempt, 6.5 s after its start, found no agent, waited for nothing and mounted the four folders 7.2 to 7.9 s after its start. Logins after a restart on this day took 7.6 and 11.9 s to the first folder with 0.3.1 and 7.9 s with 0.3.2 as it was before this change, in all of which the helper's first attempts to reach the host had failed too, and 2.5 s with 0.3.1 in the one login in which the host answered at once.
- **The helper started anew in a running login.** Installing a test build over the helper that ran ended it and started it again while the agent of that same login was running. It did not wait and mounted 2.4 s after its start. Nor was anything waited for in the 25 times the test script unmounted a folder and the helper mounted it again with these builds: 0.2 s each, by the agent of that login.
- **Broker checks.** 337 pass; nothing on the host was changed.

Not checked: a logout and a login more than a minute after the last mount with the change (the test script's loops outlived the logout that was meant for it and kept the agent in use; no agent, and so no wait, was met in the login after the restart and when the helper was started anew); macOS other than 26.7.2; the helper signed with the project's identity, and the install disk and update archive in `guest-tools/prebuilt`, which are still 0.3.1; a second login of the same user at the same time (fast user switching, a remote shell) whose programs keep asking the agent, where the helper would wait its 70 s and then be refused as before; a system on which macOS does not tell one program the audit session of another, where nothing is waited for and the folders come as late as before; a login in which another program asks the old agent before the helper looks, which moves the agent into the new session, so that the helper asks it and is refused as before. Why the daemon finds no name was read from Apple's sources, not seen. The early looks found lost mounts once, in the fourth login; no login was made in which all four mounts of the login before were taken over and the helper had nothing to mount, the case they were written for.

Found on the way and left as they are: `install.sh` starts the helper right after it has ended the old one, and launchd refused that in two of five installations over a running helper ("Bootstrap failed: 5: Input/output error"), after which no helper runs until the next login or until it is started by hand; while a helper that was started anew has not found the host yet, its relay has no port to carry a connection to and closes each at once, and the kernel's log has 29,000 failed attempts to reach the server of the mounts it still had in the ten seconds that took, once; two threads of the helper can write to its log at the same moment, and one line of it was found cut by another; at a logout the helper is ended without having unmounted, so the folders are left to macOS as described above.

## A shared folder that Finder cannot use after a login, Guest Tools 0.3.2, 2026-12-06

The section below ends with a start of the guest in which macOS could not use one shared folder in Finder: its window was empty, a drag into it ended with error -8060 and no alias could be made on it, while the shell read every file. This is what was found of it since. macOS logs one line where it begins, `FileIDTreeInitVCBFields(…) returned -36`, from `loginwindow` or from `SecurityAgent`, one or two thousandths of a second after the mount of the volume is announced. When `loginwindow` logged it, the user's programs could look up no file number on that volume until it was mounted anew; when `SecurityAgent` did, nothing followed. Why either program fails is not known. What the logs do show is when it happens and on which volumes, and both findings have a change.

- **When: the logs of 18 logins.** The test VM's log store still held every login since the VM was made. For each start of the helper at a login that was followed by mounts within half a minute, 14 before this day's tests and 4 during them, a script put the helper's log beside macOS's: when each mount was announced, when the login window's agent (`SecurityAgent`, of the user `_securityagent`) was last heard of, and the lines about file numbers. In 4 logins the folders were mounted while the agent was still running, their first mount 1.8 to 4.2 s after the helper's start: each of the four has the failing line, five lines for twelve mounts. In the other 14 the folders were mounted after the agent had gone, 7.4 to 15.8 s after the helper's start: 36 mounts and no such line. The helper is that late in most logins because its first attempts to reach the host end with "Host not found" and it tries again after 2, 4 and 8 seconds; in the four logins it got through at the first or second attempt.
- **On which volumes.** The store has six such lines in all, the sixth from `CoreServicesUIAgent` 43 s after a mount, with nothing following. All six name a volume that answered "not found" when macOS asked for a stream of its top folder: the share for copied files five times, and a shared folder once, in the start that had the top-folder change described below. No volume that answered "name invalid", as a shared folder does, has the line. Of the twelve mounts made during a login, seven answered "not found" and five of them failed; five answered "name invalid" and none failed. In three of the four logins the volume that answered "not found" was also the one mounted last, so the order of mounting is not ruled out as the reason.
- **What it is not: 21 mounts watched by a probe.** In a running session a C program unmounted one share at a time, saw the helper mount it again and asked the File Manager (`FSPathMakeRef`) at a chosen moment, while a test build of the broker (commit `33f8034` with a file store that reads switches from a file) answered the top-folder question one way or the other and held back the answer to the mount's question for the volume's size. A new mount is on the list of mounts with a size of zero until that answer arrives, before macOS announces it: for 3.0 to 3.6 ms, and for 405 to 419 ms with the answer held back. Asked inside that time (ten mounts), at the moment the size arrived (four) and 50 ms later (two), the File Manager answered 0 every time, and all 21 mounts were usable afterwards, with either answer. Outside a login neither the size of zero nor the answer breaks a share.
- **A program that may not read the share.** The probe was run in seven more mounts, in five of them under `sandbox-exec` with a rule that refuses it reading the share, or one kind of reading, and asking first. It was answered -43 or 0, and the share stayed usable for every other program in all seven.
- **A logout and a login without a restart did not meet the fault, and brought the folders a minute late.** In five of six such logins macOS refused the mounts with "Authentication error (80)", as late as 30 s after the login; the share server's trace shows each attempt ending after the protocol was negotiated. With the released helper the four folders were refused 0.2 to 3.8 s after its start and mounted at its next attempt, 75 s after the login. A test build that tried again every 0.3 s was refused for 26 s. In the sixth, the day's first of this kind, the mounts of the login before were still there, went away by themselves, and the helper mounted anew 15 s after its start, after the agent had gone.
- **Logins after a restart with the released helper, on this day.** Two, the second after a minute's wait at the login window. The helper's first two attempts to reach the host failed in both, the folders were mounted 7.6 and 11.9 s after its start, 2.8 and 5.4 s after the agent was last heard of, with no failing line and all four folders usable. Waiting at the login window does not bring the mounts into the login.
- **The share test of the section below, on the tree as it was committed.** That section says the tree had not run in a guest as one build. It did here, in the first login of this start, as commit `33f8034` with the test store passing everything through: 17 steps passed on each of the three shared folders and 4 did not, the symbolic link, the hard link, and setting and removing an attribute on the top folder. 300 small files took 4.8 to 6.0 s written one by one and 10.7 to 11.9 s copied, and the kernel logged no missing close attributes.

**The changes.** Guest Tools 0.3.2 does not mount while the login window's agent is still running: it looks for a program named SecurityAgent of the user `_securityagent`, in the first 20 s of its own run and no longer. Half a second after each mount it asks the File Manager about the folder, and answered -36 it unmounts the folder and mounts it again, three times at most. A mount that an earlier run left behind is looked at once, ten seconds or more after the helper first saw it, and unmounted without force, so that a folder in use is left alone. On the host, the share for copied files now answers a question for a stream of its top folder as a shared folder does, with "name invalid" (`TransferStore.CreateFile`); it was the one volume of the released builds that answered "not found".

- **Broker checks.** 337 pass, two of them new: the share for copied files answers an open of a stream of its top folder with "name invalid", asked of its file store and through the share, and no such stream can be made. With the checks that run the real broker process beside a test QEMU without a disk, 374.
- **The helper built in the guest.** From this tree's sources and three switches that only the test build has, set through its LaunchAgent: the time it waits for a login, a made-up -36 for the first two looks at a named folder, and a refused mount tried again at once. It was built in the test VM in 57 s, signed ad hoc, and installed in place of 0.3.1, which was kept as an archive and put back at the end. Two shares were unmounted three times between them: the helper mounted each again, looked at it, and found nothing. With a made-up -36 on a fresh mount the helper unmounted the folder and mounted it again twice within 1.5 s, found it set up, and an alias could be made on it. With a made-up -36 on a mount it had found, while a program's working directory was in the folder, it logged the folder as in use and left it: the same device number before and after.
- **Logins with the test build.** After a logout and login it reached the host 0.05 s after its start, waited 5.1 s, and began to mount 0.15 s after the agent's last log line; the mounts were then refused as described above and came 75 s after the login, as with 0.3.1. After a restart it reached the host 6.8 s after its start, in a login slow enough that the agent was still running: it waited 0.4 s, the four mounts were announced 0.6 to 1.4 s after the agent's last line, there was no failing line and all four folders were usable. The released helper would have begun to mount 0.4 s before the agent ended.
- **A paste with the new answer.** With the test build's switch set so that every share, the one for copied files included, answered "name invalid", the share for copied files was mounted anew (the trace has its answer to `\:AFP_AfpInfo`), and the project's owner copied a file in Windows and pasted it in the guest: it arrived, read from `/Volumes/Weims Transfer/1/`.

Not checked: the fault itself. It did not occur in these tests, in three logins after a restart and six after a logout; the four logins that have it are all from before them. So neither change has been seen to prevent it, and the helper has mended a made-up fault only, never a real one. Whether the answer or the order of mounting decides which volume fails is open, and with it whether the top-folder change of the section below could come back. Also not checked: a paste while the share for copied files is the broken one, which needs the fault; the helper signed with the project's identity, and the install disk and update archive in `guest-tools/prebuilt`, which are still 0.3.1 and have to be rebuilt on a Mac that holds the identity before a guest gets 0.3.2; an update from 0.3.1 to 0.3.2 through the broker; the new broker in a guest as a build of its own (the paste above was served by the test build's switch, which gives the same answer); macOS other than 26.7.2; automatic login, fast user switching, and a login whose agent stays longer than the 20 s the helper waits.

Found on the way and left as they are: after a logout and login without a restart the folders come a minute or more late, because macOS refuses the first mounts and the helper tries again only after a minute (followed up in the first section); and after a restart they usually come 7 to 16 s after the login, because the helper's first attempts to reach the host fail.

## Finder's error -36 on shared folders, and folder watches, 2026-12-06

Issue #13 reports a shared folder that is not read-only and still cannot be used: Finder ends a copy into it with error -36. The cause is in the SMB library the broker serves the folders with. Finder sets the Finder info of every file it copies, and to set it macOS sends one message that opens the stream holding the info, creating it if there is none, reads it and closes it. The read of a stream just created ends with `STATUS_END_OF_FILE`. The library answered the close after it with the same status and did not carry it out; Windows carries it out (smbtorture's `smb2.compound.related6`). Apple's published client ignores the read's end of file and takes the failed close for the failure of the whole attempt, so the info was never written and Finder gave the copy up. The library now passes on only the failure of the request that was to open the file (`manager/third_party/SMBLibrary/README.md` has the changes).

The same reading showed why Finder never noticed a file made on the Windows side: the library sent the final answer to a watch on a folder without the message number of the watch, and macOS drops an answer it cannot place. With the number in place a second fault showed at once in a guest. Windows reports a change to a stream's size or content whenever a named stream is merely opened, macOS watches for exactly those changes, and when it is told of one it reads the Finder info stream of every file in the folder: each folder that Finder showed was read about 200 times a minute, without end. The broker's file store no longer watches for those two kinds of change.

- **On the host, with the requests macOS sends.** The library's own client sends one request at a time, so the tests got a client that puts whole chains on the wire (`Weims.Broker.Tests/Compound.cs`). Open a new stream, read it, close it: before the change the three answers were success, end of file, end of file; now they are success, end of file, success, and Windows can open the stream for writing afterwards, which shows it was closed. A failed open still fails what was to use its file. The answer to a watch carries the watch's message number, a cancelled watch is answered once, and a watch as macOS asks for it stays in place while a file's Finder info is read (before the change to the file store it ended) and ends when a file appears. A close that asks for the file's attributes gets them with the flag that says they are there, and one that does not ask gets none; a file that was renamed away while it was open, with another put in its place, is not answered with that other file's attributes, and neither is a file that the close deleted. The broker's checks pass: 335 with the 27 new ones, and 372 with those that run the real broker process beside a test QEMU without a disk.
- **What Windows reports.** On the host's NTFS volume (Windows 11 build 26300), under a watch for stream size or stream write, opening a named stream for its attributes alone was reported as a modified stream at the open and again at the close, for a stream written an hour before as for a new one. Opening the file itself was not reported.
- **In a guest, both behaviours side by side.** The macOS 26.7.2 test VM got three shared folders from one broker: one served as before the change, by a switch that existed only in that test build, and two served with the change, one of them under the reporter's share name. A script made a file like a screenshot (its name, 1.5 MB, the five extended attributes a screenshot carries) and worked on each share from the shell and through Finder. On the share served as before, Finder's copy of that file, of a plain text file and of a file inside the share each ended with -36, Finder's own log naming POSIX error 5; `cp`, `cp -p` and `ditto` of the file ended with an input/output error, and so did setting Finder info with `xattr`. What stayed behind on the host were files of 0 bytes and empty `AFP_AfpInfo` streams. On the two changed shares all of these succeeded and the copies carried all five attributes. Finder's copy of a folder of three plain files and its New Folder succeeded on all three shares. The run was made twice, the second time after the broker with the changed file store had been put in, with the same result.
- **Watches in the guest.** With a Finder window on a test folder of each share, a file was made in each folder from Windows. The two changed shares asked about it within half a second and their windows showed it; the share served as before never asked, and its window did not show it. Before the change to the file store the two changed shares answered about 200 watches a minute each for the ten minutes they were left alone. After it they answered none in 48 idle seconds and one for a file made from Windows.
- **In the guest, the build without the switch.** The broker and the library as they are now in this tree were put into the running test build and the script was run a third time. All three shares gave the same result: 17 steps passed on each, and the three that did not are the ones named below (symbolic link, hard link, an attribute on the top folder). Of 29 reads that ended at the end of a file none was followed by a failed close, and the guest's kernel log has no error 96. With a window on each new test folder no watch was answered in 30 idle seconds, and a file made from Windows was asked about by all three shares within a third of a second.
- **300 small files into a folder that Finder shows.** Written one by one from the shell they took 5.7 s on the share served as before and 5.6 s and 6.1 s on the changed ones; copied with `cp -R`, 10.8 s against 11.1 s and 10.8 s. The changed shares answered 12 watches each meanwhile and none afterwards.
- **Close attributes in the guest.** macOS asks nearly every close for the file's attributes. The library put them into its answer without the flag that says they are there, and the guest's kernel logged "Bad SMB 2/3 Server, did not return close attributes" 64 times in one run of the script. With the flag set, two more runs logged none, and 300 small files took as long as before (5.1 s to 7.6 s written one by one, 10.7 s to 12.5 s copied). Both runs were made with a build that also carried the change described next.
- **A change that was taken out again: streams of a share's top folder.** The library builds the wrong Windows name for a stream of the shared directory itself (`directory\:name` for `directory:name`). macOS can therefore keep no extended attribute on a share's top folder ("File name too long"), and its questions for that folder's Finder info are refused instead of answered with "not there". With the name put right, an attribute could be set on the top folder, read back and removed on all three shares. In that same start of the guest macOS could not use one of the three shares in Finder: its window was empty although the shell listed the files, a drag into it ended with error -8060, and no alias could be made of anything on it (-1700). The server had answered no request with an error. The guest's log shows where it began: 0.4 s after the share was mounted, `loginwindow` logged `FileIDTreeInitVCBFields(-113,…) returned -36`, and from then on every program's lookups of file numbers on that volume failed. Mounted anew, 32 minutes later, the share worked, and the script passed on all three shares (19 steps each; the two that fail are the symbolic and the hard link).
  The guest's log store has that line from four earlier starts: three on 2026-12-05 and 2026-12-06 before any of these changes, and the first guest run above. Each time, by its volume number, the volume was the share for copied files and never a shared folder; and until this change the share for copied files was the only one that answered the question for its top folder's Finder info with "not there". In the first guest run (`loginwindow` again) Finder's lookups on that volume failed afterwards; in the three starts before it (`SecurityAgent`, `CoreServicesUIAgent`) nothing followed. Three remounts in a running session never showed the line. Whether the answer makes a volume liable, or the failure falls on whichever volumes are mounted last, five starts cannot tell. The change was taken out until that is known: a shared folder's top folder answers as it does in the released builds, and a check holds that in place (`Compound.cs`). The section above has what was found since.
- **The trace.** With `WEIMS_SMB_TRACE=1` the broker now also logs every call the library makes to a share's file store, with what was asked and what was answered (`Weims.Broker/TracingStore.cs`). The sequences above were read from it.

Not checked: macOS 15 and older guests; a host folder on a file system without named streams (exFAT, FAT32), where macOS keeps Finder info in `._` files and does not send this chain; the reporter's own machine, of which there is no log; copies of large files through Finder, cancelled copies, and copies while the folder changes on the Windows side; what a Windows other than this build reports of opened streams. The first two guest runs used the test build with its switch. The tree as it is now, with the close attributes and without the top-folder change, has not run in a guest as one build: the first three runs had neither, the last two both. What a session in which the share for copied files is the broken one does to pasting files was not checked.

Found on the way and left as they are: extended attributes on a shared folder's own top folder fail with "File name too long", left so on purpose (above); in one start of the guest macOS's lookups of file numbers failed on the share for copied files, as described above, and the cause was not known (followed up in the section above); symbolic and hard links are refused, as before.

## Clicks in a guest's sound, upstream fixes, 2026-12-06

Issue #12 asks for less stutter in the sound and says no more than that. A VM plays through QEMU's DirectSound backend (`-audiodev dsound` with `virtio-sound-pci`), and upstream found a fault there one day after the QEMU revision this tree pins: a playback voice wrote where DirectSound had already mixed, so that audio was never heard and the buffer's older content played in its place, a click. Upstream counted 111 clicks a minute with an x86-64 macOS guest at rest on a Windows 11 host and 172 with the guest busy, and none after its fixes. `manager/patches/qemu.patch` now carries the five upstream commits that touch the sound code since the pin, all of them for this.

- **The same code as upstream's.** The commits applied to the pinned QEMU as they are, and the fourteen sound files they touch or add are, byte for byte, what upstream's QEMU has now.
- **Upstream's unit tests.** The runtime's QEMU is configured without tests, so the two tests were compiled by hand with the build's own flags and run: `test-dsound-ring`, 8 of 8 (the reserve, the cursors, the fill and the trim's arithmetic), and `test-audio-rate`, 3 of 3 (the resampler while its rate is trimmed).
- **Without a guest.** The QEMU from before the change and the rebuilt one each started under WHPX with the sound devices Manager gives a VM and wrote the same lines.

- **Clicks counted in a guest's sound.** The macOS 26.7.2 test VM played a steady 997 Hz tone for 100 seconds, at rest, once on the runtime from before the commits and once on the rebuilt one, and the host recorded what its playback device played (WASAPI loopback; Core i9-13900HX, Windows 11 build 26300). A click is counted where the recording breaks a sine's rule, each sample twice the last times cos(w) less the one before, by more than 3 % of the tone's amplitude. Before: 38 clicks in the 99 seconds measured, 23 a minute, each a break of up to 171 % of the amplitude. After: none, the largest break 0.20 % of the amplitude. The counts are the same at thresholds down to 0.2 %. The counter finds none in a clean tone and all of eight faults put into one, and a tone the host itself played through the recorder had none.

Not checked: the microphone on the rebuilt runtime, which records through the same backend; a guest that is busy while it plays, where upstream counted more clicks than at rest; music and video by ear; other hosts and sound devices. This host's 23 clicks a minute are fewer than upstream's 111 on its own. That the reporter's stutter is this fault is a guess from the issue's one line.

## A VM that does not start on Windows 10, upstream fixes, 2026-12-06

Issue #5 and later reports: on Windows 10 a VM stops at its start with `WHPX: Failed to create a virtual processor, hr=80070057`, since 1.2.0. The cause is in upstream's QEMU. At WHPX's init it asks whether Hyper-V takes the TSC deadline timer's register, of a vCPU 0 it made on the guest's partition and deleted again, and Windows 10 19045 then refuses to make vCPU 0 there a second time. Upstream fixed it on 2026-12-02 (pull request 21 of steelbrain/qemu-reims-vgpu and what its maintainer put on top), after the QEMU revision this tree pins. `manager/patches/qemu.patch` now carries those commits: the question is asked of a partition made for it, `WHvResetPartition` is not called where Windows lacks it, a refused nested virtualization setting is a warning and not a stop, and a coroutine's stack is committed as it grows.

- **The same code as upstream's.** The commits applied to the pinned QEMU as they are. The probe with its comment and the reset's guard are, character for character, what upstream's QEMU has now.
- **Windows 11, without a guest.** The QEMU from before the change and the rebuilt one were each started under WHPX with the test VM's CPU model and 12 vCPUs and no guest (Core i9-13900HX, Windows 11 build 26300). Both made every vCPU and wrote the same lines, with no refusal of the timer's register and no failure of the probe's partition.
- **Windows 11, with a guest.** The same host started the macOS 26.7.2 test VM once on the rebuilt runtime, QEMU as it ships, with the media keys device; the project's owner logged in, used it for about a minute and shut it down. QEMU wrote the lines it wrote before the change and no others, the log has no error and no refused upload, and QEMU and the broker ended with the shutdown.

Not checked: Windows 10. No Windows 10 host was at hand, so that a VM starts there now rests on upstream's pull request, whose author reports cold boots of macOS 26 on Windows 10 22H2. Also not checked: a host that refuses the nested virtualization setting or the timer's register, and a long session or heavy disk use on the new coroutine stacks.

## Blank Dock icons on some Windows hosts, an upstream fix, 2026-12-06

Issues #9 and #13 report a Dock whose icons are not drawn on Windows hosts with NVIDIA GPUs. Upstream fixed the same picture on 2026-12-02 (PR 191, commit `98c50384e`), after the commit this tree pins: the Vulkan platform refused a texture upload whose bytes lie in host memory below 4 GiB, a limit that is arm64 macOS's and not Windows's. `manager/patches/window.patch` now carries that commit's code.

- **Unit test.** The test that comes with the commit reads, through the helper a texture upload copies its bytes with, from a page Windows was asked to place below 4 GiB. It passes. With the old limit put back for one run it fails with the line a VM's log would carry, `Metal reads 4 bytes at 0x21730000 in the zero region`.
- **Build.** The runtime builds from the patched tree, and the built QEMU starts and lists its devices.
- **Where QEMU's guest memory lies.** The host these checks ran on never showed the problem, and none of its earlier VM logs has a refused upload. Started without a guest, with the memory arguments Manager gives a 32 GiB VM, the shipped QEMU mapped guest RAM at `0x021156090000` and `0x014d7b480000` in two starts, none of it below 4 GiB. A test copy with the high-entropy address flag cleared in its header mapped it at `0x7fff0000` in three starts of three, 2 GiB of it below 4 GiB. That copy is how this host was made to show the problem.
- **In a guest, before and after.** A macOS 26.7.2 VM on an RTX 4090, started once on the runtime from before the fix and once on the rebuilt one, each with that flag cleared in QEMU, each for about a minute, logged in and looked at by the project's owner. Before the fix icons were missing from the Dock, and the log had 110 refused uploads (2 written out, such as `Metal reads 2048 bytes at 0x58b40000 in the zero region`, and 108 counted as repeats). With the fix every icon was there and the log had none.

Not checked: the reporters' hosts. Neither's log was seen, so that their Dock is blank for this reason is read from the matching picture, and why QEMU's memory lies low there is not known. Also not checked: guests other than macOS 26.7.2 and GPUs other than this one. The rebuilt runtime with QEMU as it ships ran a guest in the Windows 10 check above.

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
