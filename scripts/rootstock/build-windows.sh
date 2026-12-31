#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-2.0-or-later
# Run from sources/reims-vgpu, with the same MSYS2 as the baseline build.
# Reuse its Python wheels and compiler options, never its CPU objects.
set -euo pipefail
base="$PWD/../../build/upstream/cache/reims-ctl/qemu-build-windows-x86_64"
lab="$PWD/../../build/p2/qemu"
[[ -f $base/config.status ]] || {
  echo "First build this checkout's normal Windows runtime." >&2
  exit 1
}
export PATH="$(cygpath -u "$USERPROFILE")/.cargo/bin:$PATH"
channel=$(sed -n 's/^channel *= *"\([^"]*\)".*/\1/p' rust-toolchain.toml)
export RUSTUP_TOOLCHAIN="$channel-x86_64-pc-windows-gnullvm"
export CARGO_NET_OFFLINE=true RUSTC_WRAPPER="" CC=clang CXX=clang++ AR=llvm-ar
export CARGO_BUILD_JOBS=${CARGO_BUILD_JOBS:-6}
export RAYON_NUM_THREADS=${RAYON_NUM_THREADS:-6}
export CARGO_TARGET_DIR="$PWD/target"
cargo xtask dist
option=$(bash scripts/rootstock.sh option vendor/qemu windows-x86_64)
[[ $option == --enable-rootstock ]]
python_sites=("$base"/pyvenv/lib/python*/site-packages)
export PYTHONPATH="${python_sites[0]}"
cd "$lab"
if [[ ! -f build.ninja ]] || ! cmp -s "$base/config.status" baseline-config; then
  bash "$base/config.status" "$option" --disable-download
  cp "$base/config.status" baseline-config
fi
ninja -j "${WEIMS_NINJA_JOBS:-6}" qemu-system-aarch64.exe qemu-system-x86_64.exe qemu-img.exe
