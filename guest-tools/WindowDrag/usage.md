# Weims Window Drag

On macOS 27 ARM64, [Weims Guest Tools](../../docs/arm64.md#guest-tools-on-macos-27)
links this code directly. Its menu controls the mouse event tap. Use the
integrated version for new VMs. The standalone build below is for regression
testing and has a separate Accessibility permission. Stop it and remove its
login item before enabling the integrated version. Neither build changes
the Windows input path or the Intel guest helper.

## What it checks

The event tap subscribes to left mouse down, left drag and left mouse up.
An ordinary click makes no Accessibility call. On the first drag the
helper hit-tests the original unmodified, single press. A standard window
must report a writable position. The press must fall within the narrow
title strip around the close button, outside the resize handles. Buttons,
file icons, editable fields, tabs, rows and scroll bars are excluded.

Bare toolbar space and non-actionable spacers can start moving immediately
after the two-point threshold. This covers a window already stuck to an
alignment point. Other candidates need evidence that the window moved
with the pointer and kept its original size. A held modifier or failed
query cancels the candidate. The app sets the window's Accessibility
position and consumes only the corresponding successful drag events.
Down and up pass through. No event gets an Option flag. There is no
keyboard tap, keyboard injection, clipboard access, screen capture or
network service.

## Local build

Use a Mac with the command line tools. Run `sh build.sh` in this directory.
It runs the geometry tests and builds a standalone, ad-hoc signed bundle.
Do not put it inside the existing signed Guest Tools bundle. Copy the app
to `~/Applications/Weims Window Drag.app` in the test account, without
replacing another installation. For an interactive trial, use

```sh
open -g "$HOME/Applications/Weims Window Drag.app" --args --prompt
```

Grant Accessibility only to the application you built. After approving
the request, reopen the helper with `open -g "$HOME/Applications/Weims Window Drag.app"`.
The initial prompt is asynchronous. Running a fresh process avoids
reusing a cached denial. A rebuild may require a new approval. The optional `--trace FILE` trial argument appends
role categories and cumulative counters. It does not write window names,
file names, pointer coordinates or keystrokes. Use a new file in a
private test directory. Login startup never uses this argument.

## Acceptance and removal

Before enabling login startup, check unmodified drags across both edges,
window dimensions after release, file moves and Option copies on the same
volume, and ordinary window resizing. Count visible window translations
in each rolling second. The present rate alone can hide a stationary
window. A custom title bar that exposes no standard controls stays on the
native path. Validate the center and the left end separately. If tests
pass, stop the diagnostic instance and run `sh enable.sh` once. This loads
a per-user LaunchAgent that opens the app without trace logging.

Run `sh remove.sh` to remove the per-user LaunchAgent and stop only the
helper at the installed path. Revoke its permission in System Settings
and remove the app from the user's Applications folder if no longer needed.
