# SPDX-License-Identifier: GPL-2.0-or-later
# Fetches the upstream sources sources.json pins and applies this project's patches to them.
# QEMU is reims-vgpu's vendor/qemu submodule: it is fetched here, into that place of the checkout, at the
# commit that reims-vgpu commit names, which sources.json must repeat, so that this project's patch can be
# applied to it; the build finds it there and fetches nothing. metal2vulkan is a Cargo dependency of
# reims-vgpu, which the build fetches at the commit reims-vgpu names. reims-util is fetched at the commit
# reims-vgpu names, which sources.json must repeat, and is built from here with this project's patch
# (scripts/build.ps1). Rootstock is an independent source checkout for the
# offline lab. Preview ships the pinned release monitor instead of a source build.
param([string]$Destination = (Join-Path $PSScriptRoot '../sources'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
New-Item -ItemType Directory -Force $Destination | Out-Null
foreach ($s in (Get-Content "$root/sources.json" -Raw | ConvertFrom-Json)) {
    $path = Join-Path $Destination $s.name
    # A submodule's place is an empty directory in its checkout.
    if ((Test-Path $path) -and (Get-ChildItem -LiteralPath $path -Force | Select-Object -First 1)) { throw "Refusing existing source directory: $path" }
    $patch = if ($s.patch) { Join-Path $root $s.patch } else { $null }
    if ($patch -and (Get-FileHash $patch -Algorithm SHA256).Hash.ToLower() -ne $s.sha256) { throw "Patch checksum mismatch: $patch" }
    git init $path
    if ($LASTEXITCODE) { throw 'git init failed' }
    git -C $path config core.autocrlf false
    git -C $path remote add origin $s.url
    git -C $path fetch --depth 1 origin $s.base
    if ($LASTEXITCODE) { throw "Fetch failed: $($s.name)" }
    git -C $path checkout --detach FETCH_HEAD
    if ($LASTEXITCODE) { throw 'Checkout failed' }
    if (!$patch) { continue }
    git -C $path apply --check $patch
    if ($LASTEXITCODE) { throw 'Patch check failed' }
    git -C $path apply $patch
    if ($LASTEXITCODE) { throw 'Patch failed' }
}
& "$PSScriptRoot/check-sources.ps1" -Destination $Destination

# Use the same immutable archive as reims-ctl. Never substitute the development monitor.
$pin = Get-Content -Raw -LiteralPath "$Destination/reims-vgpu/crates/reims-ctl/src/rootstock.rs"
$name = 'rootstock-0.1.0-beta.7-x86_64.tar.gz'
$url = "https://github.com/steelbrain/rootstock/releases/download/v0.1.0-beta.7/$name"
if (!$pin.Contains($url) -or $pin -cnotmatch 'pub const SHA256: &str = "([0-9a-f]{64})"') { throw 'Unexpected controller monitor pin.' }
$expected = $Matches[1]
$folder = Join-Path $root 'build/preview'
New-Item -ItemType Directory -Force $folder | Out-Null
$archive = Join-Path $folder $name
if (!(Test-Path -LiteralPath $archive)) {
    $partial = Join-Path $folder "$name.partial"
    Invoke-WebRequest -Uri $url -OutFile $partial
    if ((Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash -ne $expected) { throw 'Monitor download failed verification.' }
    Move-Item -LiteralPath $partial -Destination $archive
} elseif ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) {
    throw 'Local monitor archive failed verification.'
}
