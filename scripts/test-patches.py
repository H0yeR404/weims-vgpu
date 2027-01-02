#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Replay the runtime patches in private Git indexes. No worktree writes."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]


def replay(pin, scratch):
    repo = ROOT / 'sources' / pin['name']
    patch = ROOT / pin['patch']
    env = dict(os.environ, GIT_INDEX_FILE=str(scratch / 'index'))

    def git(*args):
        return subprocess.check_output(['git', '-C', repo, *args], env=env,
                                       text=True, encoding='utf-8').strip()

    if git('rev-parse', 'HEAD') != pin['base']:
        raise ValueError('Unexpected source revision for ' + pin['name'])
    if hashlib.sha256(patch.read_bytes()).hexdigest() != pin['sha256']:
        raise ValueError('Unexpected digest of ' + patch.name)
    git('read-tree', 'HEAD')
    git('apply', '--cached', '--check', patch)
    git('apply', '--cached', patch)
    changed = git('diff', '--cached', '--name-only', 'HEAD').splitlines()
    # Detect extra tracked edits and files added by the Weims patch with -N.
    if not changed or git('diff', '--ignore-submodules=all', '--name-only'):
        raise ValueError('Replayed source differs from the build tree for ' + pin['name'])
    git('apply', '--cached', '--reverse', '--check', patch)
    git('apply', '--cached', '--reverse', patch)
    if git('write-tree') != git('rev-parse', 'HEAD^{tree}'):
        raise ValueError('Reverse replay did not restore ' + pin['name'])
    print(f"{pin['name']} {pin['base'][:12]} {len(changed)} files, forward and reverse OK")


if __name__ == '__main__':
    for source in json.loads((ROOT / 'sources.json').read_text(encoding='utf-8')):
        with tempfile.TemporaryDirectory() as directory:
            replay(source, Path(directory))
