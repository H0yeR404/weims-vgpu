# SPDX-License-Identifier: GPL-2.0-or-later
# Exercise the patched runtime headers without running QEMU or sending input.
param(
    [string]$Source = (Join-Path $PSScriptRoot '..\sources\reims-vgpu'),
    [string]$Msys = $env:WEIMS_MSYS2,
    [switch]$Descriptor
)
$ErrorActionPreference = 'Stop'
$usb = Join-Path $Source 'vendor\qemu\hw\usb'
if (!(Test-Path -LiteralPath "$usb\trackpad-ptp.h")) { throw 'Apply the Weims runtime patches to the pinned sources first.' }
if (!$Msys -or !(Test-Path -LiteralPath "$Msys\clang64\bin\clang.exe")) { throw 'Set WEIMS_MSYS2 or pass -Msys with a CLANG64 installation.' }
$original = $env:Path
$exe = Join-Path ([IO.Path]::GetTempPath()) ("weims-trackpad-" + [guid]::NewGuid().ToString('N') + ".exe")
try {
    $env:Path = "$Msys\clang64\bin;$original"
    & "$Msys\clang64\bin\clang.exe" -std=c11 -Wall -Wextra -Werror -O2 "-I$usb" "$PSScriptRoot\trackpad-tests.c" -o $exe -lhid -luser32
    if ($LASTEXITCODE) { throw 'Trackpad test compilation failed.' }
    if ($Descriptor) { & $exe --descriptor } else { & $exe }
    if ($LASTEXITCODE) { throw 'Trackpad tests failed.' }
} finally {
    $env:Path = $original
    if (Test-Path -LiteralPath $exe) { Remove-Item -LiteralPath $exe }
}
