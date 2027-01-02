# SPDX-License-Identifier: GPL-2.0-or-later
param([string]$DotNet='dotnet', [switch]$SelfContained, [string]$OutputDirectory='', [string]$RuntimeArchive='')
$ErrorActionPreference='Stop'
$out=if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $PSScriptRoot 'artifacts/Weims-Manager' }
$mode=if ($SelfContained) { 'true' } else { 'false' }
& $DotNet publish "$PSScriptRoot/Weims.Manager/Weims.Manager.csproj" -c Release -r win-x64 --self-contained $mode -o $out --nologo -m:6 -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'Manager publish failed' }
& $DotNet publish "$PSScriptRoot/Weims.Cli/Weims.Cli.csproj" -c Release -r win-x64 --self-contained $mode -o $out --nologo -m:6 -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'CLI publish failed' }
# The Guest Tools broker lives next to Manager and the CLI; both start it from their own folder.
& $DotNet publish "$PSScriptRoot/Weims.Broker/Weims.Broker.csproj" -c Release -r win-x64 --self-contained $mode -o $out --nologo -m:6 -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'Broker publish failed' }
# USB passthrough: Weims.Usb.exe beside Manager and the CLI, which start it, and libusb-win32's driver, which its
# elevated helper copies into System32\drivers for the time a VM has a device. The helper checks the same hash.
& $DotNet publish "$PSScriptRoot/Weims.Usb/Weims.Usb.csproj" -c Release -r win-x64 --self-contained $mode -o $out --nologo -m:6 -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'USB component publish failed' }
$libusb=Join-Path $PSScriptRoot 'third_party/libusb-win32'
if ((Get-FileHash -LiteralPath "$libusb/libusb0.sys" -Algorithm SHA256).Hash -ne 'CDA0070FE4F7C5DE5D3BB06FA6D7E29E6F6740C0F2FA319FB5C1AF235D78D616') { throw 'third_party/libusb-win32/libusb0.sys does not match its pinned hash' }
New-Item -ItemType Directory -Force "$out/drivers/libusb-win32", "$out/licenses/libusb-win32" | Out-Null
Copy-Item -LiteralPath "$libusb/libusb0.sys" -Destination "$out/drivers/libusb-win32/libusb0.sys"
Copy-Item -LiteralPath "$libusb/COPYING_GPL.txt", "$libusb/README.md" -Destination "$out/licenses/libusb-win32"
$root=Split-Path $PSScriptRoot
# The Guest Tools install disk and the helper archive for self-update are built on macOS
# (guest-tools/make-image.sh) and kept in the repository with their hashes.
$prebuilt=Join-Path $root 'guest-tools/prebuilt'
if (Test-Path -LiteralPath "$prebuilt/SHA256SUMS") {
    New-Item -ItemType Directory -Force "$out/guest-tools" | Out-Null
    Get-ChildItem -LiteralPath "$out/guest-tools" -File | Remove-Item -Force
    foreach ($line in Get-Content -LiteralPath "$prebuilt/SHA256SUMS") {
        $recorded,$name=$line -split '\s+',2
        if (!$name) { continue }
        if ($name -notmatch '^[A-Za-z0-9._-]+$') { throw "Unexpected name in guest-tools/prebuilt/SHA256SUMS: $name" }
        if ((Get-FileHash -LiteralPath "$prebuilt/$name" -Algorithm SHA256).Hash -ne $recorded) { throw "guest-tools/prebuilt/$name does not match its recorded hash" }
        Copy-Item -LiteralPath "$prebuilt/$name" -Destination "$out/guest-tools/$name"
    }
} else { Write-Warning 'Nothing in guest-tools/prebuilt: Manager will not offer to install Guest Tools.' }
# SMBLibrary (LGPL-3.0-or-later) is two assemblies beside the broker. Its license, the GPL that license refers to,
# and the note on where its source is and how to replace it go with them.
$smb=Join-Path $out 'licenses/SMBLibrary'
New-Item -ItemType Directory -Force $smb | Out-Null
foreach ($assembly in 'SMBLibrary.dll','SMBLibrary.Win32.dll') { if (!(Test-Path -LiteralPath "$out/$assembly")) { throw "Missing from the publish output: $assembly" } }
Copy-Item -LiteralPath "$PSScriptRoot/third_party/SMBLibrary/License.txt" -Destination "$smb/LGPL-3.0.txt"
Copy-Item -LiteralPath "$root/licenses/GPL-3.0-or-later.txt" -Destination "$smb/GPL-3.0.txt"
Copy-Item -LiteralPath "$PSScriptRoot/third_party/SMBLibrary/README.md" -Destination "$smb/README.md"
Copy-Item -LiteralPath "$root/LICENSE" -Destination "$out/LICENSE"
Copy-Item -LiteralPath "$root/NOTICE.md" -Destination "$out/NOTICE.md"
# The archive puts all three guides and the notes together at its root.
foreach ($suffix in "", ".zh-CN", ".ja") {
    $guide = [IO.File]::ReadAllText("$PSScriptRoot/README$suffix.md").Replace('](../docs/', '](').Replace('](README.zh-CN.md)', '](使用说明.md)')
    $filename = if ($suffix -eq '.zh-CN') { '使用说明.md' } else { "README$suffix.md" }
    [IO.File]::WriteAllText((Join-Path $out $filename), $guide)
    Copy-Item -LiteralPath "$root/docs/release-2.0.0$suffix.md" -Destination $out
}
Copy-Item -LiteralPath "$root/docs/arm64.md" -Destination $out
# Pin the portable and setup builds to the bundled runtime without changing the source catalog.
if ($RuntimeArchive) {
    $archive = Get-Item -LiteralPath $RuntimeArchive
    if ($archive.PSIsContainer -or $archive.Name -cnotmatch '^(weims-runtime-[0-9]+\.[0-9]+\.[0-9]+(?:-[a-z0-9.]+)?)-win-x64\.zip$') { throw 'Expected a ZIP from package-runtime.py' }
    $version = $Matches[1]
    $catalogPath = Join-Path $out 'runtime-catalog.json'
    $catalog = Get-Content -Raw -LiteralPath $catalogPath | ConvertFrom-Json
    $catalog.Runtime = [ordered]@{
        Version = $version
        Url = 'bundled:runtime'
        Sha256 = (Get-FileHash -LiteralPath $archive.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        MaxBytes = $archive.Length
        Required = $false
    }
    Copy-Item -LiteralPath $archive.FullName -Destination $out
    $catalog | ConvertTo-Json | Set-Content -LiteralPath $catalogPath -Encoding utf8NoBOM
}
if ($SelfContained) {
    $cacheLine = (& $DotNet nuget locals global-packages --list --force-english-output | Select-Object -First 1)
    $cache = $cacheLine -replace '^global-packages:\s*', ''
    $deps = Get-Content -Raw "$out/Weims.Manager.deps.json" | ConvertFrom-Json
    foreach ($entry in $deps.libraries.PSObject.Properties.Name | Where-Object { $_ -like 'runtimepack.*' }) {
        $parts = ($entry -replace '^runtimepack\.', '').Split('/')
        $package = Join-Path $cache ($parts[0].ToLowerInvariant() + '/' + $parts[1])
        $noticeDir = Join-Path $out ('licenses/' + $parts[0])
        New-Item -ItemType Directory -Force $noticeDir | Out-Null
        $notices = Get-ChildItem -LiteralPath $package -File | Where-Object { $_.Name -match '^(LICENSE|THIRD-PARTY-NOTICES)' }
        if (!$notices) { throw "No runtime license found: $package" }
        $notices | Copy-Item -Destination $noticeDir
    }
}
Write-Output "Run $out/Weims.Manager.exe --repo <weims-vgpu checkout>"
