# SPDX-License-Identifier: GPL-2.0-or-later
"""Offline consistency checks for the ARM64 ad-hoc build, not a trust decision."""
from hashlib import sha256
import plistlib
from struct import unpack_from


def verify_bundle(app):
    contents = app / "Contents"
    info = (contents / "Info.plist").read_bytes()
    resources = (contents / "_CodeSignature/CodeResources").read_bytes()
    exe = (contents / "MacOS/WeimsGuestTools").read_bytes()
    if unpack_from("<II", exe) != (0xfeedfacf, 0x0100000c):
        raise ValueError("Expected a thin arm64 executable")
    offset = 32
    for _ in range(unpack_from("<I", exe, 16)[0]):
        cmd, size = unpack_from("<II", exe, offset)
        if cmd == 0x1d:  # LC_CODE_SIGNATURE
            start, length = unpack_from("<II", exe, offset + 8)
            break
        offset += size
    else:
        raise ValueError("Missing Mach-O signature")
    sig = exe[start:start + length]
    magic, _, count = unpack_from(">III", sig)
    slots = dict(unpack_from(">II", sig, 12 + n * 8) for n in range(count))
    cd = sig[slots[0]:]
    header, _, _, flags, hashes, identifier, special, pages, limit = unpack_from(">9I", cd)
    page = 1 << cd[39]
    if (magic != 0xfade0cc0 or header != 0xfade0c02 or not flags & 2 or special < 3 or
            cd[36:38] != bytes([32, 2]) or limit != start or pages != (limit + page - 1) // page):
        raise ValueError("Unexpected ad-hoc CodeDirectory")
    if cd[identifier:].split(b"\0", 1)[0].decode() != plistlib.loads(info)["CFBundleIdentifier"]:
        raise ValueError("Bundle identity mismatch")
    for slot, data in [(-1, info), (-3, resources)] + [
            (i, exe[i * page:min(limit, (i + 1) * page)]) for i in range(pages)]:
        pos = hashes + slot * 32
        if sha256(data).digest() != cd[pos:pos + 32]:
            raise ValueError(f"Bad CodeDirectory slot {slot}")
    sealed = plistlib.loads(resources)["files2"]
    for name in ("Resources/AppIcon.icns", "Resources/install.sh", "Resources/uninstall.sh"):
        if sha256((contents / name).read_bytes()).digest() != sealed[name]["hash2"]:
            raise ValueError(f"Bad sealed resource {name}")
    print(f"Verified {pages} ARM64 code pages, Info.plist and resources")


def catalog_files(volume):
    """Read the catalog leaves of the small, contiguous installer volume."""
    def value(fmt, pos):
        return unpack_from(">" + fmt, volume, pos)[0]

    block = value("I", 1024 + 40)
    offset = 1024 + 272  # HFSPlusVolumeHeader.catalogFile
    first, count = unpack_from(">II", volume, offset + 16)
    if value("I", offset + 12) != count or (first + count) * block > len(volume):
        raise ValueError("Expected a contiguous HFS+ catalog")
    base = first * block
    leaf = value("I", base + 24)
    size = value("H", base + 32)
    seen = set()
    while leaf:
        node = base + leaf * size
        if leaf in seen or node + size > base + count * block or value("b", node + 8) != -1:
            raise ValueError("Invalid HFS+ catalog leaf")
        seen.add(leaf)
        for i in range(value("H", node + 10)):
            key = node + value("H", node + size - 2 * (i + 1))
            record = key + 2 + value("H", key)
            if value("H", record) == 2:  # HFSPlusCatalogFile
                yield record
        leaf = value("I", node)


def verify_media_metadata(volume):
    files = list(catalog_files(volume))
    if not files or len(files) != unpack_from(">I", volume, 1024 + 32)[0]:
        raise ValueError("Incomplete HFS+ file inventory")
    for record in files:
        if any(volume[record + 48:record + 80]) or unpack_from(">Q", volume, record + 168)[0]:
            raise ValueError("Unexpected Finder information or resource fork on the installer")
