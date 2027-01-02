#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Run upstream's windowless C tests against the static library linked into QEMU."""
from itertools import groupby
import os
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
REIMS = ROOT / 'sources/reims-vgpu'
API = REIMS / 'crates/reims-vgpu-c'
DIST = REIMS / 'target/dist-vulkan'
HARNESS = API / 'tests/c/harness.c'


def check_exports(header):
    functions = []
    for line in header.splitlines():
        if line.startswith(('//', ' ')):
            continue
        start = line.find('rvg_')
        end = line.find('(', start)
        if 0 <= start < end:
            functions.append(line[start:end])
    names = [name for name, _ in groupby(functions)]
    harness = HARNESS.read_text(encoding='utf-8')
    if len(names) != 60 or not {'rvg_set_trackpad_handler', 'rvg_frames_presented'} <= set(names):
        raise RuntimeError('Review the C API and the two Weims extensions')
    missing = [name for name in names if name + '(' not in harness]
    if missing:
        raise RuntimeError(f'Untested exports: {missing}')
    print(f'All {len(names)} exports covered', flush=True)


def run(library, include):
    tools = Path(os.environ['WEIMS_MSYS2']) / 'clang64/bin'
    header = include / 'reims_vgpu.h'
    if header.read_bytes() != (API / 'include/reims_vgpu.h').read_bytes():
        raise RuntimeError('Stale C header')
    check_exports(header.read_text(encoding='utf-8'))
    pc = (DIST / 'lib/pkgconfig/reims-vgpu.pc').read_text(encoding='utf-8')
    libs, = [line.removeprefix('Libs.private: ').split() for line in pc.splitlines()
             if line.startswith('Libs.private: ')]
    if not all(arg.startswith('-l') and arg[2:].replace('_', '').isalnum() for arg in libs):
        raise RuntimeError('Unexpected linker flags')
    env = dict(os.environ, PATH=str(tools) + os.pathsep + os.environ['PATH'], REIMS_VGPU_LOG='warn')
    with tempfile.TemporaryDirectory() as tmp:
        exe = Path(tmp) / 'harness.exe'
        subprocess.run([tools / 'clang.exe', '-std=c11', '-Wall', '-Wextra', '-Werror', '-pedantic',
                        '-I', include, HARNESS, library, *libs, '-Wl,--threads=4', '-o', exe],
                       cwd=tmp, env=env, check=True)
        for args, expected in [
            ([], 'harness: quiesce answered true'),
            (['refused-create'], 'harness: after a refused create, quiesce answered true'),
            (['many-opens'], 'harness: after its opens, quiesce answered true'),
            (['check-gpu'], 'harness: the GPU check answered true, quiesce true'),
        ]:
            result = subprocess.run([exe, *args], cwd=tmp, env=env, text=True,
                                    stdout=subprocess.PIPE, check=True, timeout=180)
            if expected not in result.stdout or (not args and 'harness: ok' not in result.stdout):
                raise RuntimeError(f'{args} failed: {result.stdout[-500:]}')
            print(expected, flush=True)


if __name__ == '__main__':
    run(DIST / 'lib/libreims_vgpu.a', DIST / 'include')
