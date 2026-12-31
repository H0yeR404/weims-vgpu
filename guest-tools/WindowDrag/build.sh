#!/bin/sh
# SPDX-License-Identifier: GPL-2.0-or-later
# Build only the standalone user agent with the macOS SDK.
set -eu
cd "$(dirname "$0")"
out=build
app="$out/Weims Window Drag.app"
mkdir -p "$app/Contents/MacOS"
clang -std=c11 -Wall -Wextra -Werror -O2 test.c -o "$out/title-tests"
"$out/title-tests"
clang -std=c11 -Wall -Wextra -Werror -O2 -mmacosx-version-min=13.0 \
    WindowDrag.c -framework ApplicationServices -framework CoreFoundation -framework CoreGraphics \
    -o "$app/Contents/MacOS/WeimsWindowDrag"
cp Info.plist "$app/Contents/"
codesign --force --sign - --timestamp=none "$app"
codesign --verify --strict "$app"
printf '%s\n' "$app"
