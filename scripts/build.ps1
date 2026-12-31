# SPDX-License-Identifier: GPL-2.0-or-later
# Builds the runtime from sources/reims-vgpu (scripts/fetch.ps1) and assembles the folder Manager runs.
#
# The build is upstream's own (scripts/install-ctl.sh in MSYS2's CLANG64 shell): the library, QEMU linked
# with it, and the DLLs they load. Its install, cache and programs are kept under build/upstream, so a
# reims-ctl the user installed for themselves is untouched. reims-util is built from sources/reims-util,
# the commit upstream names with manager/patches/util.patch, on the toolchain upstream's installer uses;
# the upstream GUI and global installation steps are skipped. reims-ctl embeds reims-restore.
param([switch]$AssembleOnly, [switch]$RootstockLab, [string]$RootstockMonitor,
      [string]$RootstockArchive, [switch]$TcgOnly)
$ErrorActionPreference = 'Stop'
if ($RootstockMonitor -and !$RootstockLab) { throw '-RootstockMonitor requires -RootstockLab.' }
. "$PSScriptRoot\environment.ps1"
if ($TcgOnly -and $RootstockLab) { throw 'Choose -TcgOnly or -RootstockLab.' }
$preview = !$TcgOnly -and !$RootstockLab
$withBackend = !$TcgOnly
if ($preview) {
    if (!$RootstockArchive) { $RootstockArchive = "$Root\build\preview\rootstock-0.1.0-beta.2-x86_64.tar.gz" }
    if (!(Test-Path -LiteralPath $RootstockArchive -PathType Leaf)) {
        throw "Pass -RootstockArchive with the pinned 0.1.0-beta.2 x86_64 tar.gz. See docs/reproduce.md"
    }
    $RootstockArchive = (Resolve-Path -LiteralPath $RootstockArchive).Path
}
$Logs = "$Root\logs"; New-Item -ItemType Directory -Force $Logs, $Upstream | Out-Null
if (!(Test-Path "$Source\scripts\install-ctl.sh")) { throw "Run scripts/fetch.ps1 first: $Source is missing" }
$Util = "$Root\sources\reims-util"; $UtilTarget = "$Upstream\cache\util-target"
if (!(Test-Path "$Util\Cargo.toml")) { throw "Run scripts/fetch.ps1 first: $Util is missing" }
& "$PSScriptRoot/check-sources.ps1"
# Feed the controller's watched version input even if a checkout changes only
# graphics files. Cargo can otherwise reuse a binary stamped with the old HEAD.
$commit = git -C $Source show -s --no-show-signature '--format=%H %ct' HEAD
if ($LASTEXITCODE -or $commit -cnotmatch '^([0-9a-f]{40}) ([0-9]+)$') { throw 'Cannot identify Reims revision.' }
$revision = $Matches[1]
$date = [DateTimeOffset]::FromUnixTimeSeconds([long]$Matches[2]).UtcDateTime
$ctlVersion = $date.ToString('yyyy-MM-dd', [CultureInfo]::InvariantCulture) + '.' + $revision.Substring(0, 7)
$sourceDigest = (Get-FileHash "$Root\sources.json" -Algorithm SHA256).Hash.ToLowerInvariant()
$builtFrom = "$Upstream\cache\weims-sources.sha256"
$ctlTarget = "$Upstream\cache\ctl-target"
if ($withBackend) {
    $lab = "$Root\build\p2"
    $Runtime = "$lab\runtime"
    $builtFrom = "$lab\weims-sources.sha256"
    $Logs = "$lab\logs"
    if ($preview) {
        $Runtime = "$Root\build\preview\runtime"
        $Logs = "$Root\build\preview\logs"
        $builtFrom = "$Root\build\preview\weims-sources.sha256"
    }
    if ($RootstockMonitor) {
        $RootstockMonitor = (Resolve-Path -LiteralPath $RootstockMonitor).Path
        $Runtime = "$lab\manager-runtime"
        $Logs = "$lab\manager-logs"
        $ctlTarget = "$lab\manager-controller"
        $builtFrom = "$lab\manager-sources.sha256"
        if (Test-Path -LiteralPath $Runtime) {
            throw "Move the existing Manager lab runtime aside after its VMs have stopped: $Runtime"
        }
    }
    New-Item -ItemType Directory -Force "$lab\qemu", $Logs | Out-Null
}

if (!$AssembleOnly) {
    $unix = (& "$Msys\usr\bin\cygpath.exe" -u $Source).Trim()
    if ($unix -match "['\s]") { throw 'The checkout path must not contain spaces or apostrophes' }
    $saved = @{}
    $set = @{
        MSYSTEM = 'CLANG64'; CHERE_INVOKING = '1'
        XDG_DATA_HOME = "$Upstream\data"; XDG_CACHE_HOME = "$Upstream\cache"; CARGO_INSTALL_ROOT = "$Upstream\cargo"
        # The checks are of this host's ability to run VMs, which Manager makes itself.
        REIMS_INSTALL_SKIP_HOST_CHECKS = '1'; WEIMS_BUILD_ONLY = '1'
    }
    foreach ($name in $set.Keys) { $saved[$name] = [Environment]::GetEnvironmentVariable($name); [Environment]::SetEnvironmentVariable($name, $set[$name]) }
    try {
        if ($preview -and !(Test-Path "$Upstream\cache\reims-ctl\qemu-build-windows-x86_64\config.status")) {
            & "$Msys\usr\bin\bash.exe" -lc "cd '$unix' && scripts/install-ctl.sh --yes" *> "$Logs\bootstrap.log"
            if ($LASTEXITCODE) { throw "Runtime dependencies failed. See $Logs\bootstrap.log" }
        }
        $build = if ($withBackend) { 'bash ../../scripts/rootstock/build-windows.sh' } else { 'scripts/install-ctl.sh --yes' }
        & "$Msys\usr\bin\bash.exe" -lc "cd '$unix' && $build" *> "$Logs\upstream-build.log"
        if ($LASTEXITCODE -ne 0) { Get-Content "$Logs\upstream-build.log" -Tail 30; throw "Upstream build failed (log: $Logs\upstream-build.log)" }
        $path = { param($p) (& "$Msys\usr\bin\cygpath.exe" -u $p).Trim() }
        $channel = [regex]::Match((Get-Content "$Source\rust-toolchain.toml" -Raw), '(?m)^channel *= *"([^"]+)"').Groups[1].Value
        if (!$channel) { throw "$Source\rust-toolchain.toml names no channel" }
        $ctlCommand = "cd '$unix' && export PATH='$(& $path "$env:USERPROFILE\.cargo\bin")':`$PATH RUSTUP_TOOLCHAIN=$channel-x86_64-pc-windows-gnullvm REIMS_VGPU_VERSION=$ctlVersion CC=clang CXX=clang++ AR=llvm-ar && cargo build --locked --release --manifest-path crates/reims-ctl/Cargo.toml --target-dir '$(& $path $ctlTarget)'"
        & "$Msys\usr\bin\bash.exe" -lc $ctlCommand *> "$Logs\ctl-build.log"
        if ($LASTEXITCODE -ne 0) { Get-Content "$Logs\ctl-build.log" -Tail 30; throw "reims-ctl build failed" }
        $command = "cd '$(& $path $Util)' && export PATH='$(& $path "$env:USERPROFILE\.cargo\bin")':`$PATH RUSTUP_TOOLCHAIN=$channel-x86_64-pc-windows-gnullvm CC=clang CXX=clang++ AR=llvm-ar CARGO_TARGET_DIR='$(& $path $UtilTarget)' && cargo build --locked --release"
        & "$Msys\usr\bin\bash.exe" -lc $command *> "$Logs\util-build.log"
        if ($LASTEXITCODE -ne 0) { Get-Content "$Logs\util-build.log" -Tail 30; throw "reims-util build failed (log: $Logs\util-build.log)" }
    }
    finally { foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) } }
}

$qemu = Get-Content -LiteralPath "$Upstream\data\reims-ctl\weims-stage.txt" -TotalCount 1
$ctl = "$ctlTarget\release\reims-ctl.exe"
if (!(Test-Path -LiteralPath $ctl -PathType Leaf)) { throw "Missing reims-ctl build: $ctl" }
$stamp = & $ctl --version
if ($LASTEXITCODE -or $stamp -cnotmatch "^reims-ctl $([regex]::Escape($ctlVersion)) \($revision(-dirty)?\)$") {
    throw "Stale reims-ctl. Expected $ctlVersion ($revision), got $stamp. Rebuild without -AssembleOnly."
}
# Local patches can change while the Reims commit stays the same.
if ($AssembleOnly) {
    if (!(Test-Path -LiteralPath $builtFrom) -or (Get-Content $builtFrom -Raw).Trim() -cne $sourceDigest) {
        throw 'The cached build does not match sources.json. Rebuild without -AssembleOnly.'
    }
}
$monitor = $null
$stage = "$Runtime.new"
if (Test-Path -LiteralPath $stage) { throw "Check the incomplete stage before rebuilding: $stage" }
New-Item -ItemType Directory -Force $stage, "$stage\pc-bios", "$stage\boot" | Out-Null
Copy-Item "$qemu\bin\*.dll" $stage
foreach ($name in 'qemu-system-x86_64.exe', 'qemu-system-aarch64.exe', 'qemu-img.exe', 'reims-vgpu-compile.exe') {
    $from = if (!$withBackend) { "$qemu\bin" }
            elseif ($name -eq 'reims-vgpu-compile.exe') { "$Source\target\dist-vulkan\bin" }
            else { "$lab\qemu" }
    Copy-Item -LiteralPath "$from\$name" $stage
}
foreach ($name in 'bios-256k.bin', 'kvmvapic.bin', 'efi-virtio.rom', 'pxe-virtio.rom') { Copy-Item -LiteralPath "$qemu\share\$name" "$stage\pc-bios" }
Copy-Item -LiteralPath $ctl $stage
Copy-Item -LiteralPath "$UtilTarget\release\reims-util.exe" $stage
$bundles = foreach ($line in (Get-Content "$Source\guest\prebuilt\set.toml")) {
    if ($line -match '^BundlePath = "([A-Za-z0-9]+\.kext)"$') { $Matches[1] }
}
foreach ($name in ($bundles + @('set.toml'))) { Copy-Item -Recurse -LiteralPath "$Source\guest\prebuilt\$name" "$stage\boot" }
Copy-Item -LiteralPath "$Source\firmware\prebuilt\ReimsGraphics.rom" "$stage\boot"

# No machine initialization. The lab must register Rootstock on ARM64 only.
& "$stage\qemu-system-aarch64.exe" -machine help *> "$Logs\arm-machines.log"
if ($LASTEXITCODE -ne 0 -or !(Select-String -LiteralPath "$Logs\arm-machines.log" -Pattern '^vmapple\s' -Quiet)) {
    throw "ARM64 QEMU lacks vmapple."
}
& "$stage\reims-ctl.exe" --version *> "$Logs\ctl-version.log"
if ($LASTEXITCODE -ne 0) { throw "The staged reims-ctl could not start." }
foreach ($arch in 'x86_64', 'aarch64') {
    $binary = "$stage\qemu-system-$arch.exe"
    $accel = if ($arch -eq 'x86_64') { 'whpx' } else { 'tcg' }
    & $binary -accel help *> "$Logs\$arch-accelerators.log"
    if ($LASTEXITCODE -or !(Select-String -LiteralPath "$Logs\$arch-accelerators.log" -Pattern "^$accel\s*$" -Quiet)) {
        throw "$arch QEMU lacks $accel."
    }
    $compiled = [bool](Select-String -LiteralPath "$Logs\$arch-accelerators.log" -Pattern '^rootstock\s*$' -Quiet)
    if ($compiled -ne ($withBackend -and $arch -eq 'aarch64')) {
        throw "Unexpected Windows Rootstock registration in $arch."
    }
    $devices = if ($arch -eq 'x86_64') { "$Logs\qemu-devices.log" } else { "$Logs\arm-devices.log" }
    & $binary -device help *> $devices
    if ($LASTEXITCODE) { throw "$arch QEMU could not list devices." }
    $required = @('reims-graphics-pci', 'usb-kbd', 'usb-tablet', 'usb-storage')
    $required += @('qemu-xhci', 'usb-weims-trackpad', 'usb-media-keys', 'usb-redir')
    if ($arch -eq 'aarch64') { $required += 'virtio-sound-pci' }
    foreach ($device in $required) {
        if (!(Select-String -LiteralPath $devices -Pattern ('^name "' + $device + '"') -Quiet)) {
            throw "$arch QEMU lacks $device. Rebuild before assembling the runtime."
        }
    }
}

if ($preview) {
    & python -B "$PSScriptRoot/package-monitor.py" $RootstockArchive $stage
    if ($LASTEXITCODE) { throw "Monitor archive failed verification." }
}
if ($preview -or $RootstockMonitor) {
    $monitor = "$stage\rootstock.bin"
    if ($RootstockMonitor) { Copy-Item -LiteralPath $RootstockMonitor -Destination $monitor }
    # The QEMU backend pins both the SHA-256 and the ABI. This exits before
    # even loading WHP. The LOOKS build is also ABI 8 and must be refused.
    $escaped = $monitor.Replace(',', ',,')
    & "$stage\qemu-system-aarch64.exe" -machine none -nodefaults -display none -accel "rootstock,monitor=$escaped,check=abi" *> "$Logs\monitor.log"
    if ($LASTEXITCODE -or (Get-Content -Raw "$Logs\monitor.log").Trim() -cne 'Rootstock beta.2 monitor SHA-256 and ABI 8 match') {
        throw "Unverified Rootstock monitor. See $Logs\monitor.log"
    }
}

# What Manager reads to know this is its own build. The size and hash tie the record to this QEMU,
# which holds the library: a folder with another QEMU dropped in is not taken for this build.
# capabilities names what Manager has a setting or a button for that upstream's own build would not tell it of: the
# first four are manager/patches/window.patch's, media-keys is qemu.patch's, mac-models is util.patch's, and
# stop-request is the pinned upstream's request to the guest's drivers to shut down now (VmService.ShutdownNow).
# frame-count is window.patch's and qemu.patch's count of the frames the windows presented (the device's x-frames).
# usb-redir is QEMU's device of that name, which the pinned upstream's installer builds in and checks for
# (install-ctl.sh, from e993fd6); an older runtime may lack it, and Manager then offers no USB device (UsbPorts).
# trackpad-gestures needs both the reims window callback and the USB device in qemu.patch.
$exe = Get-Item "$stage\qemu-system-x86_64.exe"
[ordered]@{
    format = 1
    source = "reims-vgpu " + $revision
    sources_sha256 = $sourceDigest
    capabilities = @('free-pointer', 'full-screen', 'super-key', 'system-keys', 'media-keys', 'mac-models', 'stop-request', 'frame-count', 'usb-redir', 'trackpad-gestures', 'whpx-nested-virt')
    arm64 = [ordered]@{
        accelerator = if ($preview -or $RootstockMonitor) { 'auto' } else { 'tcg' }
        rootstock_compiled = $withBackend
        rootstock_available = $preview -or [bool]$RootstockMonitor
        monitor_version = if ($monitor) { '0.1.0-beta.2' }
        monitor_abi = if ($monitor) { 8 }
        monitor_sha256 = if ($monitor) { (Get-FileHash $monitor -Algorithm SHA256).Hash.ToLowerInvariant() }
        usb_bus = if ($preview) { 'weims.0' }
        qemu_sha256 = (Get-FileHash "$stage\qemu-system-aarch64.exe" -Algorithm SHA256).Hash.ToLower()
        ctl_sha256 = (Get-FileHash "$stage\reims-ctl.exe" -Algorithm SHA256).Hash.ToLower()
    }
    qemu_bytes = $exe.Length
    qemu_sha256 = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower()
} | ConvertTo-Json | Set-Content "$stage\weims-runtime.json" -Encoding utf8NoBOM

if (Test-Path -LiteralPath $Runtime) {
    $previous = "$(Split-Path $Runtime -Leaf).previous-$([DateTime]::UtcNow.Ticks)"
    Rename-Item -LiteralPath $Runtime -NewName $previous
}
# Windows can briefly retain the executable of the just-finished probe.
for ($i = 0; ; $i++) {
    try { [IO.Directory]::Move($stage, $Runtime); break }
    catch [UnauthorizedAccessException], [IO.IOException] {
        if ($i -ge 20 -or (Test-Path -LiteralPath $Runtime)) { throw }
        Start-Sleep -Milliseconds 250
    }
}
if (!$AssembleOnly) {
    Set-Content -LiteralPath $builtFrom -Value $sourceDigest -Encoding ascii
}
"runtime: $Runtime ($([math]::Round(((Get-ChildItem $Runtime -Recurse -File | Measure-Object Length -Sum).Sum / 1MB))) MiB)"
