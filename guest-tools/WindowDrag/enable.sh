#!/bin/sh
# SPDX-License-Identifier: GPL-2.0-or-later
# Explicit opt-in for the current user only. The helper must be installed and trusted first.
set -eu
umask 077
export PATH=/bin:/usr/bin:/usr/sbin:/sbin
label=io.github.H0yeR404.WeimsWindowDrag
app="$HOME/Applications/Weims Window Drag.app"
file="$HOME/Library/LaunchAgents/$label.plist"
test ! -e "$file" && test ! -L "$file" || exit 1
test -x "$app/Contents/MacOS/WeimsWindowDrag"
codesign --verify --strict "$app"
test "$(plutil -extract CFBundleIdentifier raw "$app/Contents/Info.plist")" = "$label"
test "$#" -eq 0 || exit 2
mkdir -p "$HOME/Library/LaunchAgents"
tmp=$(mktemp -d "$HOME/Library/LaunchAgents/.weims.XXXXXX")
plist="$tmp/$label.plist"
plutil -create xml1 "$plist"
plutil -insert Label -string "$label" "$plist"
plutil -insert RunAtLoad -bool true "$plist"
plutil -insert ProgramArguments -array "$plist"
plutil -insert ProgramArguments.0 -string /usr/bin/open "$plist"
plutil -insert ProgramArguments.1 -string -g "$plist"
plutil -insert ProgramArguments.2 -string "$app" "$plist"
plutil -lint "$plist" >/dev/null
mv -n "$plist" "$file"
rmdir "$tmp"
launchctl bootstrap "gui/$(id -u)" "$file"
