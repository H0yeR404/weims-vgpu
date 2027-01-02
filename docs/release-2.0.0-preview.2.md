# Weims Manager 2.0.0-preview.2 · Local validation build

## What changed

Weims uses the upstream Windows Rootstock backend and the matching 0.1.0-beta.7 monitor. The controller checks supported macOS versions through local qcow2 backing chains. It falls back to TCG if a required check fails. Only Rootstock enables ARM64 playback.

The Windows GPU import path now pauses participating CPU writers. Intel keeps WHPX and OpenCore. Both architectures keep Weims input, USB, Guest Tools and frame counters.

The runtime includes updated Metal2Vulkan libraries and matching graphics drivers for both architectures. ARM64 restore uses Ambrosia 0.1.7. The Intel recovery downloader can move to another CDN when a server refuses the file. Live downloads and application compatibility still need guest testing.

ARM64 accepts 1 to 16 configured vCPUs. Windows Rootstock defaults to at most 8 vCPUs and supports 188 GiB of guest RAM. The ARM64 wizard, Hardware & Network and CLI now offer experimental per-VM limits of 12 and 16. They remain subject to the requested count and available threads. Startup may slow down or stall. TCG and Intel WHPX keep their existing behavior. If an existing VM exceeds the memory limit, lower its memory setting before starting it. Manager preserves the saved value until you edit it.

## How to check a build

Open the ARM64 log view or run `Weims.Cli arm64 status --name NAME`. The component checks and the translation cache length describe files on disk. The running accelerator is reported separately.

Hover over CPU for the reported processor count and FPS for recent frame, import and pipeline cache data. **Read logs** also looks for Windows display driver events. Only available counters appear.

This local build has no guest boot results. Keep the complete runtime together and test on copies. ARM64 does not support Rosetta 2, hardware breakpoints or nested virtualization.
