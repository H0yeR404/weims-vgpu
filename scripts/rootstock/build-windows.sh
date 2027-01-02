#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-2.0-or-later
# Use the same QEMU build to link, discover DLLs and stage both architectures.
# The monitor is verified and packaged separately by package-monitor.py.
set -euo pipefail
[[ ${WEIMS_BUILD_ONLY:-} == 1 && -n ${XDG_DATA_HOME:-} && -n ${XDG_CACHE_HOME:-} ]]
export PATH="$(cygpath -u "$USERPROFILE")/.cargo/bin:$PATH"
export WEIMS_ROOTSTOCK_BUILD=1
[[ $(bash scripts/rootstock.sh option vendor/qemu windows-x86_64) == --enable-rootstock ]]
exec bash scripts/install-ctl.sh --yes
