#!/bin/sh
# SPDX-License-Identifier: GPL-2.0-or-later
# Only remove the ARM64 app and its own login item. Leave the standalone helper alone.
set -eu
export PATH=/usr/bin:/bin:/usr/sbin:/sbin
label=io.weims.guest-tools.arm64
app="$HOME/Applications/Weims Guest Tools.app"
agent="$HOME/Library/LaunchAgents/$label.plist"
job="gui/$(id -u)/$label"
test "$(uname -m)" = arm64
test ! -L "$app" && test ! -L "$agent" || exit 1
test "$(plutil -extract CFBundleIdentifier raw "$app/Contents/Info.plist")" = "$label"
test "$(plutil -extract Label raw "$agent")" = "$label"
test "$(plutil -extract ProgramArguments.0 raw "$agent")" = "$app/Contents/MacOS/WeimsGuestTools"
if launchctl print "$job" >/dev/null 2>&1; then launchctl bootout "$job"; fi
rm "$agent"
rm -rf "$app"
if defaults read "$label" WindowDragEnabled >/dev/null 2>&1; then defaults delete "$label" WindowDragEnabled; fi
state="$HOME/Library/Application Support/Weims Guest Tools ARM64"
if [ -d "$state" ] && [ ! -L "$state" ]; then
    rm -f "$state/pairing.json" "$state/ticket.json"
    rmdir "$state" 2>/dev/null || :
fi
echo "Removed ARM64 Weims Guest Tools."
