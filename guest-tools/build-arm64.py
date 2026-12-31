#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Build ARM64 Guest Tools and their read-only installer without the Intel signing identity."""
import hashlib
import os
from pathlib import Path
import plistlib
import shutil
import subprocess
import sys
import struct
import uuid
import zlib
import tarfile
import tempfile
import zipfile

root = Path(__file__).resolve().parent
target = "arm64-apple-macos13.0"
output = root / "build/arm64/Weims-Guest-Tools-ARM64.zip"


def run(*args):
    subprocess.run(args, cwd=root, check=True)


def install_disk(source, temp):
    """An HFS+ volume in its own GPT partition, with no VM-specific data."""
    disk = output.parent / "weims-guest-tools-arm64.img"
    if sys.platform == "darwin":
        run("hdiutil", "create", "-srcfolder", source, "-volname", "Weims Guest Tools", "-fs",
            "HFS+", "-layout", "GPTSPUD", "-size", "16m", "-format", "UDTO", "-ov", temp / "disk")
        shutil.copyfile(temp / "disk.cdr", disk)
        return
    # xorriso builds the HFS+ catalog, including Unix executable modes.
    # Its hybrid ISO's Apple partition map uses the block size from the
    # driver descriptor, not necessarily a USB disk's 512-byte sectors.
    hybrid = temp / "tools.iso"
    run("xorriso", "-as", "mkisofs", "-quiet", "-R", "-hfsplus", "-V", "Weims Guest Tools",
        "-o", hybrid, source)
    raw = hybrid.read_bytes()
    magic, block = struct.unpack_from(">2sH", raw)
    if magic != b"ER" or block not in (512, 2048):
        raise ValueError("Invalid Apple partition map")
    count, = struct.unpack_from(">I", raw, block + 4)
    volumes = []
    for i in range(1, count + 1):
        entry = i * block
        if raw[entry + 48:entry + 58] == b"Apple_HFS\0":
            start, size = struct.unpack_from(">II", raw, entry + 8)
            volumes.append(raw[start * block:(start + size) * block])
    volume, = volumes
    if volume[1024:1026] != b"H+" or len(volume) % 512:
        raise ValueError("Invalid HFS+ partition")
    # xorriso assigns "????" to both the type and creator. macOS exposes
    # these as FinderInfo and strict signature verification rejects the app.
    # Change only these placeholders, never the signed file contents.
    from verify_arm64 import catalog_files, verify_media_metadata
    volume = bytearray(volume)
    for record in catalog_files(volume):
        if volume[record + 48:record + 56] == b"????????":
            volume[record + 48:record + 56] = bytes(8)
    verify_media_metadata(volume)
    # The separate volume no longer shares the ISO directory blocks. Rebuild
    # its allocation bitmap in a scratch file. Linux fsck_hfs writes complete
    # 64 KiB buffers, so pad its last write, then check the actual USB extent.
    scratch = temp / "volume.hfs"
    scratch.write_bytes(volume + bytes(-len(volume) % 65536))
    run("fsck.hfsplus", "-fy", scratch)
    volume = scratch.read_bytes()[:len(volume)]
    verify_media_metadata(volume)
    scratch.write_bytes(volume)
    run("fsck.hfsplus", "-fn", scratch)
    sectors, first = 32768, 2048
    last = first + len(volume) // 512 - 1
    if last > sectors - 34:
        raise ValueError("ARM64 installer outgrew the image")
    payload = bytearray(sectors * 512)
    struct.pack_into("<B3sB3sII", payload, 446, 0, b"\0\x02\0", 0xee, b"\xff" * 3, 1, sectors - 1)
    payload[510:512] = b"\x55\xaa"
    disk_id = uuid.uuid5(uuid.NAMESPACE_URL, hashlib.sha256(volume).hexdigest())
    table = bytearray(128 * 128)
    struct.pack_into("<16s16sQQQ", table, 0, uuid.UUID("48465300-0000-11AA-AA11-00306543ECAC").bytes_le,
                     uuid.uuid5(disk_id, "tools").bytes_le, first, last, 0)
    name = "Weims Guest Tools".encode("utf-16-le")
    table[56:56 + len(name)] = name
    for header, other, entries in [(1, sectors - 1, 2), (sectors - 1, 1, sectors - 33)]:
        offset = header * 512
        payload[entries * 512:entries * 512 + len(table)] = table
        struct.pack_into("<8sIIIIQQQQ16sQIII", payload, offset, b"EFI PART", 0x10000, 92, 0, 0,
                         header, other, 34, sectors - 34, disk_id.bytes_le, entries, 128, 128, zlib.crc32(table))
        struct.pack_into("<I", payload, offset + 16, zlib.crc32(payload[offset:offset + 92]))
    payload[first * 512:(last + 1) * 512] = volume
    disk.write_bytes(payload)


def build(temp):
    app = temp / "Install Weims Guest Tools.app"
    exe = app / "Contents/MacOS/WeimsGuestTools"
    resources = app / "Contents/Resources"
    resources.mkdir(parents=True)
    exe.parent.mkdir()
    native = sys.platform == "darwin"
    if native:
        sdk = subprocess.check_output(["xcrun", "--sdk", "macosx", "--show-sdk-path"], text=True).strip()
        flags = []
    else:
        sdk = os.environ["MACOS_SDK"]
        flags = ["-resource-dir", os.environ["MACOS_SWIFT_RESOURCES"], "-use-ld=lld",
                 "-ld-path=" + shutil.which("ld64.lld"), "-Xfrontend", "-enable-cross-import-overlays",
                 "-Xlinker", "--threads=4"]
    run("clang", "-target", target, "-isysroot", sdk, "-std=c11", "-Wall", "-Wextra", "-Werror",
        "-O2", "-DWEIMS_GUEST_TOOLS", "-c", "WindowDrag/WindowDrag.c", "-o", temp / "drag.o")
    run("swiftc", "-j", "6", "-O", "-swift-version", "5", "-target", target, "-sdk", sdk, *flags,
        "-import-objc-header", "WindowDrag/WindowDrag.h", *sorted((root / "Sources").glob("*.swift")),
        temp / "drag.o", "-framework", "ApplicationServices", "-framework", "CoreGraphics", "-o", exe)
    info = plistlib.loads((root / "Info.plist").read_bytes())
    info.update(CFBundleIdentifier="io.weims.guest-tools.arm64", LSMinimumSystemVersion="27.0",
                NSAccessibilityUsageDescription="Move standard windows without snapping while dragging their title bars.")
    # Reuse just the artwork from the verified Intel app. Its executable and signatures stay separate.
    archive = root / "prebuilt" / ("weims-guest-tools-helper-" + info["CFBundleShortVersionString"] + ".tar")
    digest = hashlib.sha256(archive.read_bytes()).hexdigest()
    if f"{digest}  {archive.name}" not in (root / "prebuilt/SHA256SUMS").read_text().splitlines():
        raise ValueError("Guest Tools icon source failed verification")
    with tarfile.open(archive) as tar:
        icon = tar.extractfile("Weims Guest Tools.app/Contents/Resources/AppIcon.icns").read()
    info.update(CFBundleShortVersionString="0.5.0", CFBundleVersion="8",
                NSLocalNetworkUsageDescription="Connect to the paired Weims Manager host for clipboard and folder sharing.")
    (app / "Contents/Info.plist").write_bytes(plistlib.dumps(info))
    (resources / "AppIcon.icns").write_bytes(icon)
    for script in ("install.sh", "uninstall.sh"):
        shutil.copyfile(root / "arm64" / script, resources / script)
        (resources / script).chmod(0o755)
    if native:
        run("codesign", "--force", "--timestamp=none", "--sign", "-", app)
        run("codesign", "--verify", "--strict", app)
    else:
        run("rcodesign", "sign", "-C", "/dev/null", app)
        # Ad-hoc signatures have no CMS signer. Check their page and bundle
        # hashes below. The guest installer also requires codesign --verify --strict.
        from verify_arm64 import verify_bundle
        verify_bundle(app)
    output.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(output, "w", zipfile.ZIP_DEFLATED) as package:
        for path in sorted(app.rglob("*")):
            if path.is_file():
                package.write(path, path.relative_to(temp))
        package.write(resources / "uninstall.sh", "Uninstall Weims Guest Tools ARM64.command")
    media = temp / "media"
    media.mkdir()
    shutil.move(app, media / app.name)
    shutil.copy2(root / "arm64/uninstall.sh", media / "Uninstall Weims Guest Tools ARM64.command")
    (media / "Uninstall Weims Guest Tools ARM64.command").chmod(0o755)
    install_disk(media, temp)
    for path in (output, output.parent / "weims-guest-tools-arm64.img"):
        print(hashlib.sha256(path.read_bytes()).hexdigest(), path.name, sep="  ")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as directory:
        build(Path(directory))
