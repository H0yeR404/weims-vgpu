#!/bin/sh
# SPDX-License-Identifier: GPL-2.0-or-later
# The ARM64 app handles its own pairing ticket. Never replace the Intel helper.
set -eu
export PATH=/usr/bin:/bin:/usr/sbin:/sbin
umask 077
src=$1
label=io.weims.guest-tools.arm64
app="$HOME/Applications/Weims Guest Tools.app"
agent="$HOME/Library/LaunchAgents/$label.plist"
domain="gui/$(id -u)"
fail() { echo "$1" >&2; exit 1; }

test "$(uname -m)" = arm64 && test "$(sw_vers -productVersion | cut -d. -f1)" = 27 ||
    fail "This build requires macOS 27 on ARM64."
test "$(plutil -extract CFBundleIdentifier raw "$src/Contents/Info.plist")" = "$label"
codesign --verify --strict "$src"
# Refuse a different installation, a redirect or an unrelated login item.
if [ -e "$app" ] || [ -L "$app" ]; then
    test ! -L "$app" && test "$(plutil -extract CFBundleIdentifier raw "$app/Contents/Info.plist")" = "$label" ||
        fail "A different Weims Guest Tools installation already exists."
fi
if [ -e "$agent" ] || [ -L "$agent" ]; then
    test ! -L "$agent" && test "$(plutil -extract Label raw "$agent")" = "$label" &&
        test "$(plutil -extract ProgramArguments.0 raw "$agent")" = "$app/Contents/MacOS/WeimsGuestTools" ||
        fail "Another login item owns the destination."
fi
mkdir -p "$HOME/Applications" "$HOME/Library/LaunchAgents"
stage=$(mktemp -d "$HOME/Applications/.weims-arm64.XXXXXX")
active=false
cleanup() {
    # Keep the backup if restoring either item fails.
    if [ -d "$stage/previous.app" ]; then mv "$stage/previous.app" "$app" || return 1; fi
    if [ -f "$stage/previous.plist" ]; then mv "$stage/previous.plist" "$agent" || return 1; fi
    if "$active"; then launchctl bootstrap "$domain" "$agent"; fi
    rm -rf "$stage"
}
trap cleanup EXIT
cp -R "$src" "$stage/new.app"
codesign --verify --strict "$stage/new.app"
plist="$stage/$label.plist"
plutil -create xml1 "$plist"
plutil -insert Label -string "$label" "$plist"
plutil -insert ProgramArguments -array "$plist"
plutil -insert ProgramArguments.0 -string "$app/Contents/MacOS/WeimsGuestTools" "$plist"
plutil -insert RunAtLoad -bool true "$plist"
plutil -insert KeepAlive -dictionary "$plist"
plutil -insert KeepAlive.SuccessfulExit -bool false "$plist"
plutil -insert LimitLoadToSessionType -string Aqua "$plist"
plutil -lint "$plist" >/dev/null
if launchctl print "$domain/$label" >/dev/null 2>&1; then
    launchctl bootout "$domain/$label"
    tries=0
    while launchctl print "$domain/$label" >/dev/null 2>&1; do
        tries=$((tries+1))
        test "$tries" -lt 100 || fail "Wait for Guest Tools to quit and try again."
        sleep .1
    done
    active=true
fi
if [ -d "$app" ]; then mv "$app" "$stage/previous.app"; fi
if [ -f "$agent" ]; then mv "$agent" "$stage/previous.plist"; fi
if mv "$stage/new.app" "$app" && mv "$plist" "$agent" && launchctl bootstrap "$domain" "$agent"; then
    trap - EXIT
    rm -rf "$stage"
    exit 0
fi
if [ -d "$app" ]; then mv "$app" "$stage/failed.app"; fi
if [ -f "$agent" ]; then mv "$agent" "$stage/failed.plist"; fi
fail "Could not start ARM64 Guest Tools."
