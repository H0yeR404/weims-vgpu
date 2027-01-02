# SPDX-License-Identifier: GPL-2.0-or-later
# Check a complete checkout without building, downloading or running QEMU.
param([string]$Destination = (Join-Path $PSScriptRoot '../sources'))
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$pins = @{}
foreach ($source in (Get-Content "$repo/sources.json" -Raw | ConvertFrom-Json)) {
    $path = Join-Path $Destination $source.name
    if ($pins.ContainsKey($source.name)) { throw "Duplicate source: $($source.name)" }
    $pins[$source.name] = $source.base
    $head = git -C $path rev-parse HEAD
    if ($LASTEXITCODE -or $head -cne $source.base) { throw "Wrong revision: $path" }
    if ($source.patch) {
        $patch = Join-Path $repo $source.patch
        if ((Get-FileHash $patch -Algorithm SHA256).Hash -ne $source.sha256) { throw "Patch checksum mismatch: $patch" }
        git -C $path apply --reverse --check $patch
        if ($LASTEXITCODE) { throw "Patch not applied: $patch" }
    }
}
$reims = Join-Path $Destination 'reims-vgpu'
$pointer = git -C $reims rev-parse HEAD:vendor/qemu
if ($LASTEXITCODE -or $pointer -cne $pins['reims-vgpu/vendor/qemu']) { throw 'QEMU must match the pinned Reims submodule.' }

function Read-PinnedValue([string]$file, [string]$pattern) {
    if ((Get-Content -Raw -LiteralPath $file) -cmatch $pattern) { return $Matches[1] }
    throw "Missing pin in $file"
}
$ctl = Join-Path $reims 'crates/reims-ctl/src'
$util = Read-PinnedValue "$ctl/reims_util.rs" 'pub const REV: &str\s*=\s*"([0-9a-f]{40})"'
if ($util -cne $pins['reims-util']) { throw 'reims-util must match the revision embedded in reims-ctl.' }
$metal = Read-PinnedValue "$reims/Cargo.toml" '(?m)^metal2vulkan = .*rev = "([0-9a-f]{40})"'
$lock = Get-Content -Raw -LiteralPath "$reims/Cargo.lock"
$locked = [regex]::Matches($lock, '(?m)^source = "git\+https://github\.com/steelbrain/metal2vulkan\?rev=([a-f0-9]{40})#([a-f0-9]{40})"')
if ($locked.Count -ne 3) { throw 'Expected locked sources for all three Metal crates.' }
foreach ($entry in $locked) {
    if ($entry.Groups[1].Value -cne $metal -or $entry.Groups[2].Value -cne $metal) { throw 'Metal dependency does not match the manifest.' }
}
$abi = Read-PinnedValue "$ctl/rootstock.rs" 'pub const ABI: u32 = (\d+);'
$header = Read-PinnedValue "$reims/vendor/qemu/accel/rootstock/monitor_abi.h" '#define MONITOR_VERSION (\d+)'
$monitor = Read-PinnedValue "$Destination/rootstock/crates/abi/src/lib.rs" 'pub const VERSION: u32 = (\d+);'
if (!$pins['rootstock'] -or $abi -ne $header -or $abi -ne $monitor) { throw 'Rootstock ABI mismatch between controller, QEMU and monitor.' }
$sourceHeader = "$Destination/rootstock/crates/abi/include/monitor_abi.h"
$qemuHeader = "$reims/vendor/qemu/accel/rootstock/monitor_abi.h"
if ((Get-FileHash $sourceHeader).Hash -ne (Get-FileHash $qemuHeader).Hash) { throw 'Rootstock boot layout mismatch.' }
Write-Host "Verified source pins and patches. Metal $metal. Rootstock ABI $abi."
