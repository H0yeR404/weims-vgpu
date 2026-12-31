# SPDX-License-Identifier: GPL-2.0-or-later
"""Offline ARM64 regressions with a private home and simulated macOS services."""
from hashlib import sha256
import os
from pathlib import Path
import plistlib
import subprocess
import sys
import tempfile
import zipfile
import zlib
import struct

root = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(root))
from verify_arm64 import catalog_files, verify_bundle, verify_media_metadata

label = "io.weims.guest-tools.arm64"
with tempfile.TemporaryDirectory() as name:
    tests = root / "Tests"
    for unit in (root / "WindowDrag/test.c", tests / "window_drag.c"):
        binary = Path(name) / unit.stem
        subprocess.run([os.environ.get("CC", "clang"), "-std=c11", "-O2", "-Wall", "-Wextra", "-Werror",
                        "-I", tests / "mock", unit, "-o", binary], check=True)
        subprocess.run([binary], check=True)

    home = Path(name) / "Test User"
    home.mkdir()
    source = home / "Install Weims Guest Tools.app"
    app = home / "Applications/Weims Guest Tools.app"
    agent = home / f"Library/LaunchAgents/{label}.plist"
    running = home / "running"
    archive = root / "prebuilt/Weims-Guest-Tools-ARM64.zip"
    digest = sha256(archive.read_bytes()).hexdigest()
    assert f"{digest}  {archive.name}" in (archive.parent / "SHA256SUMS").read_text().splitlines()
    image = archive.parent / "weims-guest-tools-arm64.img"
    raw = image.read_bytes()
    assert f"{sha256(raw).hexdigest()}  {image.name}" in (archive.parent / "SHA256SUMS").read_text().splitlines()
    for lba in (1, len(raw) // 512 - 1):
        header = bytearray(raw[lba * 512:lba * 512 + 92])
        assert header[:8] == b"EFI PART"
        crc, = struct.unpack_from("<I", header, 16)
        header[16:20] = bytes(4)
        assert crc == zlib.crc32(header)
        pos, count, size, checksum = struct.unpack_from("<QIII", header, 72)
        entries = raw[pos * 512:pos * 512 + count * size]
        assert zlib.crc32(entries) == checksum
        start, end = struct.unpack_from("<QQ", entries, 32)
        volume = raw[start * 512:(end + 1) * 512]
        assert volume[1024:1026] == volume[-1024:-1022] == b"H+"
        assert "Weims Guest Tools".encode("utf-16-be") in volume
    verify_media_metadata(volume)
    # xorriso fills the creator and type of every file with question marks.
    # codesign --verify --strict rejects that metadata even on a read-only disk.
    dirty = bytearray(volume)
    first_file = next(catalog_files(volume))
    dirty[first_file + 48:first_file + 56] = b"????????"
    try:
        verify_media_metadata(dirty)
    except ValueError as error:
        assert "Finder" in str(error)
    else:
        raise AssertionError("Finder metadata went undetected")
    with zipfile.ZipFile(archive) as package:
        assert package.testzip() is None
        for entry in package.infolist():
            assert package.read(entry) in volume, entry.filename
            path = Path(package.extract(entry, home))
            path.chmod(entry.external_attr >> 16)
    verify_bundle(source)
    assert os.access(source / "Contents/MacOS/WeimsGuestTools", os.X_OK)
    for script in ("install.sh", "uninstall.sh"):
        assert (source / "Contents/Resources" / script).read_bytes() == (root / "arm64" / script).read_bytes()
    assert (home / "Uninstall Weims Guest Tools ARM64.command").read_bytes() == (root / "arm64/uninstall.sh").read_bytes()
    info = plistlib.loads((source / "Contents/Info.plist").read_bytes())
    assert info["CFBundleShortVersionString"] == "0.5.0"
    assert info["CFBundleIdentifier"] == label and info["LSMinimumSystemVersion"] == "27.0"

    # No macOS tools, login items or real user directories are touched.
    stubs = """
uname() { echo "$CPU"; }
sw_vers() { echo "$VERSION"; }
codesign() { test "$SIGNATURE" = valid; }
defaults() { return 1; }
launchctl() {
    case "$1" in
    print) test -f "$HOME/running";;
    bootout) rm "$HOME/running";;
    bootstrap)
        if test -f "$HOME/reject"; then rm "$HOME/reject"; return 1; fi
        test -f "$3" && touch "$HOME/running";;
    *) return 2;;
    esac
}
plutil() {
    case "$1" in
    -create) touch "$3";;
    -extract)
        case "$2" in
          CFBundleIdentifier) test ! -e "$4.foreign" && echo io.weims.guest-tools.arm64;;
          Label) echo io.weims.guest-tools.arm64;;
          ProgramArguments.0) echo "$HOME/Applications/Weims Guest Tools.app/Contents/MacOS/WeimsGuestTools";;
          *) return 2;;
        esac;;
    -insert|-lint) return 0;;
    *) return 2;;
    esac
}
"""

    def run(success, script="install.sh", **options):
        env = dict(HOME=str(home), CPU="arm64", VERSION="27.2.1", SIGNATURE="valid")
        env.update(options)
        code = (root / "arm64" / script).read_text()
        result = subprocess.run(["/bin/sh", "-s", "--", str(source)], input=stubs + code,
                                env=env, cwd=home, text=True, capture_output=True)
        assert (result.returncode == 0) == success, result.stderr

    run(False, CPU="x86_64")
    run(False, VERSION="26.7.2")
    run(False, SIGNATURE="invalid")
    assert not agent.exists() and not app.exists()
    run(True)
    assert agent.exists() and running.exists()
    verify_bundle(app)
    foreign = app / "Contents/Info.plist.foreign"
    foreign.touch()
    run(False)
    run(False, "uninstall.sh")
    assert foreign.exists() and running.exists()
    foreign.unlink()
    old = app / "previous"
    old.touch()
    (home / "reject").touch()
    run(False)
    assert old.exists() and agent.exists() and running.exists()
    run(True)
    assert not old.exists() and agent.exists() and running.exists()
    run(True, "uninstall.sh")
    assert not app.exists() and not agent.exists() and not running.exists()
    print("ARM64 archive, install guards, rollback, replacement and uninstall passed")
