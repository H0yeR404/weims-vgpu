#!/bin/sh
# SPDX-License-Identifier: GPL-2.0-or-later
# Disable the user agent. Leave the application and permission removal to the user.
set -eu
export PATH=/bin:/usr/bin:/usr/sbin:/sbin
label=io.github.H0yeR404.WeimsWindowDrag
app="$HOME/Applications/Weims Window Drag.app"
file="$HOME/Library/LaunchAgents/$label.plist"
uid=$(id -u)
if [ -f "$file" ]; then
    test "$(plutil -extract Label raw "$file")" = "$label"
    test "$(plutil -extract ProgramArguments.2 raw "$file")" = "$app"
    if launchctl print "gui/$uid/$label" >/dev/null 2>&1; then
        launchctl bootout "gui/$uid/$label"
    fi
    rm "$file"
fi
if pid=$(pgrep -x -u "$uid" WeimsWindowDrag); then
    test "$(ps -p "$pid" -o comm=)" = "$app/Contents/MacOS/WeimsWindowDrag"
    kill -TERM "$pid"
fi
