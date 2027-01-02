#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Stage the controller-pinned Windows monitor, its provenance and notices."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import tarfile

ROOT = Path(__file__).resolve().parents[1]
PIN = ROOT / 'sources/reims-vgpu/crates/reims-ctl/src/rootstock.rs'
HEADER = ROOT / 'sources/reims-vgpu/vendor/qemu/accel/rootstock/monitor_abi.h'
VERSION = '0.1.0-beta.7'
IMAGE = 'b54be38c78cbb39fa1a8d73e1cd4bdd38b563e104941006823f2fdc44d0bcea0'


def stage(archive, destination):
    pin = PIN.read_text(encoding='utf-8')
    checksum = re.search(r'pub const SHA256: &str = "([0-9a-f]{64})"', pin)
    if not checksum or hashlib.sha256(archive.read_bytes()).hexdigest() != checksum[1]:
        raise ValueError('Wrong Rootstock archive')
    prefix = 'rootstock-' + VERSION + '-x86_64/'
    if prefix[:-1] + '.tar.gz' not in pin or 'pub const ABI: u32 = 8;' not in pin:
        raise ValueError('Unexpected controller release or ABI')
    with tarfile.open(archive, 'r:gz') as tar:
        def content(name):
            file, = [item for item in tar if item.name == prefix + name and item.isfile()]
            return tar.extractfile(file).read()

        commit = next(s['base'] for s in json.loads((ROOT / 'sources.json').read_text(encoding='utf-8'))
                      if s['name'] == 'rootstock')
        version = content('VERSION').decode('ascii').splitlines()
        if version[:2] != ['version: ' + VERSION, 'commit: ' + commit]:
            raise ValueError('Monitor release differs from the pinned source')
        if content('include/monitor_abi.h') != HEADER.read_bytes():
            raise ValueError('Wrong Rootstock ABI header')
        image = content('monitor/monitor.bin')
        if hashlib.sha256(image).hexdigest() != IMAGE:
            raise ValueError('Unexpected monitor image')
        notices = destination / 'licenses' / 'rootstock'
        for item in tar:
            if not item.isfile() or not item.name.startswith(prefix):
                continue
            name = item.name[len(prefix):]
            if name in ('VERSION', 'LICENSE', 'THIRD-PARTY.txt', 'README.txt', 'spec/LICENSE-ARM') or \
                    re.fullmatch(r'(LICENSES|third-party)/[A-Za-z0-9._-]+\.txt', name):
                path = notices / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(content(name))
        (destination / 'rootstock.bin').write_bytes(image)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path)
    parser.add_argument('destination', type=Path)
    args = parser.parse_args()
    stage(args.archive, args.destination)
