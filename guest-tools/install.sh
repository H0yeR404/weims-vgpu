#!/bin/sh
# SPDX-License-Identifier: GPL-2.0-or-later
# Installs Weims Guest Tools for the current user: the app goes to ~/Applications and a LaunchAgent
# starts it at login. Nothing is installed system-wide and no administrator password is needed.
#   install.sh [path to the app]   default: "Weims Guest Tools.app" next to this script. The app on the
#   install disk is named "Install Weims Guest Tools.app" and passes its own path; it is installed under
#   the usual name either way.
set -eu
HERE="$(cd "$(dirname "$0")" && pwd)"
LABEL=io.weims.guest-tools
APP="$HOME/Applications/Weims Guest Tools.app"
AGENT="$HOME/Library/LaunchAgents/$LABEL.plist"
DOMAIN="gui/$(id -u)"
SOURCE="${1:-$HERE/Weims Guest Tools.app}"
[ -d "$SOURCE/Contents/MacOS" ] || { echo "No app to install at: $SOURCE" >&2; exit 1; }
# A helper that is installed already is ended first, and nothing of it is touched until it has gone. launchd
# answers bootout as soon as it has told the helper to end, and keeps the job until the helper's process is gone:
# the helper lets go of its shared folders first, in a few hundredths of a second, and after 5 s launchd kills it.
# While launchd has the old job it refuses a new one of the same name ("Bootstrap failed: 5: Input/output error";
# in its own log "37: Operation already in progress"), and no helper would run until the next login. And when the
# app was replaced while the helper was still letting go, macOS refused its unmounts ("Operation not permitted")
# and some did not come back, so that the helper did not end by itself at all.
# The old helper's process is waited for as well as the job. A helper that hangs in the kernel does not die when
# it is killed: launchd gives it up after 9 s more and drops the job, and the process stays until the kernel
# lets it go (two minutes, once). A helper that is started beside it does not take up its work: up to 0.3.1 it
# ended at once and launchd did not start it a second time, from 0.3.2 on it waits until the other has ended.
# Three minutes at most.
old="$(launchctl print "$DOMAIN/$LABEL" 2>/dev/null | sed -n 's/^[[:space:]]*pid = \([0-9][0-9]*\)$/\1/p' | sed -n 1p)"
launchctl bootout "$DOMAIN/$LABEL" 2>/dev/null || true
waited=0
while [ "$waited" -lt 1500 ]; do
    if launchctl print "$DOMAIN/$LABEL" > /dev/null 2>&1; then :
    elif [ -n "$old" ] && kill -0 "$old" 2>/dev/null; then :
    else break
    fi
    sleep 0.1
    waited=$((waited + 1))
done
mkdir -p "$HOME/Applications" "$HOME/Library/LaunchAgents"
rm -rf "$APP"
cp -R "$SOURCE" "$APP"
# KeepAlive restarts the helper when it crashes or is killed, but not after Quit from its menu.
cat > "$AGENT" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
	<key>Label</key><string>$LABEL</string>
	<key>ProgramArguments</key><array><string>$APP/Contents/MacOS/WeimsGuestTools</string></array>
	<key>RunAtLoad</key><true/>
	<key>KeepAlive</key><dict><key>SuccessfulExit</key><false/></dict>
	<key>LimitLoadToSessionType</key><string>Aqua</string>
	<key>ProcessType</key><string>Interactive</string>
</dict>
</plist>
EOF
# launchd starts the helper as soon as it has the job. A refusal is tried again for a few seconds, in case the old
# job outlasted the wait above. If launchd still refuses, the files are in place and the helper starts at the
# next login; say so, in words that the installer app can show.
# Nothing is waited for once launchd has taken the job: the installer app has the helper's bundle identifier and
# runs until this script has ended, and the helper that launchd starts now waits for as long as it finds it
# (OtherCopies in Sources/main.swift; a helper up to 0.3.1 ended for good when it found it).
tries=0
until problem="$(launchctl bootstrap "$DOMAIN" "$AGENT" 2>&1)"; do
    tries=$((tries + 1))
    if [ "$tries" -ge 5 ]; then
        echo "Weims Guest Tools was copied to $APP, but macOS did not start it ($(printf '%s\n' "$problem" | sed -n 1p))." >&2
        echo "Run the installer again. If that does not help, log out and log in: the helper starts at login." >&2
        exit 1
    fi
    sleep 1
done
if [ -n "$old" ] && kill -0 "$old" 2>/dev/null; then
    echo "Weims Guest Tools was installed, but the helper that ran before has not ended yet (process $old). The new one starts when it has." >&2
    echo "If it does not, run the installer again in a few minutes, or log out and log in: the helper starts at login." >&2
    exit 1
fi
echo "Weims Guest Tools is installed and running. Pair it from its menu bar icon, or with:"
echo "  \"$APP/Contents/MacOS/WeimsGuestTools\" --pair   (after clicking Pair Guest Tools in Weims Manager)"
