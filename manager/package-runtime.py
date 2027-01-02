#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Package the runtime scripts/build.ps1 assembled (build/preview/runtime) with its licenses, and the
source material that corresponds to it.

--runtime-only writes the runtime ZIP alone, for local tests: no source archive, no download, and
manager/runtime-catalog.json is left as it is. Add --with-notices to resolve dependency
sources and include the same license texts and source inventory as a full release.
"""
import argparse
import concurrent.futures
import hashlib
import json
import mmap
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import tomllib
import urllib.request
import zipfile

parser = argparse.ArgumentParser()
parser.add_argument('--msys', required=True, type=Path, help='the MSYS2 installation the runtime was built in')
parser.add_argument('--version', required=True)
mode = parser.add_mutually_exclusive_group()
mode.add_argument('--runtime-only', action='store_true')
mode.add_argument('--sources-only', action='store_true', help='archive sources without changing the accepted runtime or catalog')
parser.add_argument('--with-notices', action='store_true', help='collect release notices with --runtime-only')
parser.add_argument('--output', type=Path, help='directory for the local release assets')
parser.add_argument('--rootstock-lab', action='store_true', help='local offline test ZIP only')
parser.add_argument('--required', action='store_true', help='VMs cannot start on an older managed runtime: Manager has it replaced first')
args = parser.parse_args()
if args.rootstock_lab and not args.runtime_only:
    parser.error('--rootstock-lab requires --runtime-only')
if not re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+(?:-[a-z0-9.]+)?', args.version):
    raise ValueError('Invalid release version')
version = args.version
root = Path(__file__).resolve().parent.parent
out = args.output.resolve() if args.output else root / 'manager/artifacts/release'
out.mkdir(parents=True, exist_ok=True)
msys = args.msys.resolve()
runtime = root / ('build/p2/runtime' if args.rootstock_lab else 'build/preview/runtime')
reims = root / 'sources/reims-vgpu'
qemu = reims / 'vendor/qemu'
util = root / 'sources/reims-util'


def run(*cmd, **kwargs):
    return subprocess.check_output([str(c) for c in cmd], text=True, encoding='utf-8', errors='replace', **kwargs).strip()


def sha256(path):
    digest = hashlib.sha256()
    with open(path, 'rb') as stream:
        for block in iter(lambda: stream.read(1 << 20), b''):
            digest.update(block)
    return digest.hexdigest()


# The runtime must be the one the sources on disk build: its record names the commit and QEMU's hash.
record = json.loads((runtime / 'weims-runtime.json').read_text(encoding='utf-8-sig'))
head = run('git', '-C', reims, 'rev-parse', 'HEAD')
if record['source'] != 'reims-vgpu ' + head:
    raise RuntimeError('The runtime was built from another commit than sources/reims-vgpu: run scripts/build.ps1')
if record.get('sources_sha256') != sha256(root / 'sources.json'):
    raise RuntimeError('The runtime was assembled with different source pins or patches. Run scripts/build.ps1.')
if record['qemu_sha256'] != sha256(runtime / 'qemu-system-x86_64.exe'):
    raise RuntimeError('weims-runtime.json does not match qemu-system-x86_64.exe: run scripts/build.ps1')
arm = record.get('arm64', {})
if arm.get('rootstock_compiled') is not True:
    raise RuntimeError('Missing Windows Rootstock backend.')
if args.rootstock_lab:
    if arm.get('accelerator') != 'tcg' or arm.get('rootstock_available') is not False:
        raise RuntimeError('Expected the monitor-free lab runtime.')
elif (arm.get('accelerator') != 'auto' or arm.get('rootstock_available') is not True or
      arm.get('monitor_version') != '0.1.0-beta.7' or arm.get('monitor_abi') != 8 or
      arm.get('usb_bus') != 'weims.0' or arm.get('translation_cache') is not True or
      arm.get('gpu_import_gate') is not True or 'gpu-import-gate' not in record['capabilities'] or
      arm.get('monitor_sha256') != 'b54be38c78cbb39fa1a8d73e1cd4bdd38b563e104941006823f2fdc44d0bcea0' or
      sha256(runtime / 'rootstock.bin') != arm['monitor_sha256'] or
      not (runtime / 'licenses/rootstock/THIRD-PARTY.txt').is_file()):
    raise RuntimeError('Missing or mismatched ARM64 devices, Rootstock beta.7 or notices.')
for path in runtime.rglob('*'):
    if path.is_file() and (path.name.lower() == 'monitor.bin' or 'rootstock' in path.name.lower()):
        if args.rootstock_lab or path != runtime / 'rootstock.bin':
            raise RuntimeError('Unexpected Rootstock file: ' + str(path))
for field, exe in [('qemu_sha256', 'qemu-system-aarch64.exe'), ('ctl_sha256', 'reims-ctl.exe')]:
    if record.get('arm64', {}).get(field) != sha256(runtime / exe):
        raise RuntimeError('ARM64 runtime metadata mismatch: ' + exe)
stamp = run(runtime / 'reims-ctl.exe', '--version', cwd=runtime, timeout=30)
if not re.fullmatch(r'reims-ctl \d{4}-\d{2}-\d{2}\.' + head[:7] + r' \(' + head + r'(-dirty)?\)', stamp):
    raise RuntimeError('Controller stamp disagrees with the pinned Reims commit: ' + stamp)
for required in ['qemu-img.exe', 'reims-vgpu-compile.exe', 'reims-util.exe', 'boot/ReimsGraphics.rom', 'boot/set.toml', 'pc-bios/bios-256k.bin']:
    if not (runtime / required).is_file():
        raise RuntimeError('Missing runtime input: ' + required)
# A matching executable alone cannot detect stale injected drivers or their Info.plists.
boot = runtime / 'boot'
prebuilt = reims / 'guest/prebuilt'
if (sha256(boot / 'set.toml') != sha256(prebuilt / 'set.toml') or
        sha256(boot / 'ReimsGraphics.rom') != sha256(reims / 'firmware/prebuilt/ReimsGraphics.rom')):
    raise RuntimeError('Driver manifest or graphics ROM differs from the pinned checkout.')
# The controller embeds both sets as bytes. A matching revision string cannot
# distinguish stale embedded kexts in two builds of the same checkout.
with (runtime / 'reims-ctl.exe').open('rb') as binary, mmap.mmap(binary.fileno(), 0, access=mmap.ACCESS_READ) as ctl:
    for source in (prebuilt, reims / 'guest/prebuilt-arm64e'):
        with (source / 'set.toml').open('rb') as manifest:
            drivers = tomllib.load(manifest)['kext']
        names = {driver['BundlePath'] for driver in drivers}
        folder = boot if source == prebuilt else source
        if not names or names != {d.name for d in folder.glob('*.kext')}:
            raise RuntimeError('Driver bundles disagree with set.toml in ' + source.name)
        for driver in drivers:
            name = driver['BundlePath']
            exe = (source / name / driver['ExecutablePath']).read_bytes()
            plist = (source / name / driver['PlistPath']).read_bytes()
            if hashlib.sha256(exe).hexdigest() != driver['sha256'] or ctl.find(exe) < 0 or ctl.find(plist) < 0:
                raise RuntimeError('Controller does not contain the pinned driver: ' + source.name + '/' + name)
            if source == prebuilt and ((boot / name / driver['ExecutablePath']).read_bytes() != exe or
                                       (boot / name / driver['PlistPath']).read_bytes() != plist):
                raise RuntimeError('Staged Intel driver differs from the pinned checkout: ' + name)
        print(f"Verified {len(drivers)} driver bundles from {source.name}.", flush=True)
for source in json.loads((root / 'sources.json').read_text(encoding='utf-8')):
    if run('git', '-C', root / 'sources' / source['name'], 'rev-parse', 'HEAD') != source['base']:
        raise RuntimeError('Source revision mismatch: ' + source['name'])
    patch = source.get('patch')
    if patch and sha256(root / patch) != source['sha256']:
        raise RuntimeError('Patch digest mismatch: ' + patch)
    if patch and run('git', '-C', root / 'sources' / source['name'], 'apply', '--reverse', '--check', root / patch, stderr=subprocess.STDOUT):
        raise RuntimeError('Patch is not applied to its source: ' + patch)
# reims-util is the commit upstream's reims-ctl names, which scripts/build.ps1 builds with this project's patch.
util_rev = re.search(r'pub const REV: &str\s*=\s*"([0-9a-f]{40})"', (reims / 'crates/reims-ctl/src/reims_util.rs').read_text(encoding='utf-8')).group(1)

stage = Path(tempfile.mkdtemp(prefix='runtime-' + version + '-', dir=root / 'build'))
shutil.copytree(runtime, stage, dirs_exist_ok=True)
# Each DLL is a CLANG64 package's file, copied beside QEMU by upstream's installer.
packages = {}
dlls = sorted(runtime.glob('*.dll'))
if not dlls:
    raise RuntimeError('The runtime has no DLLs')
for dll in dlls:
    origin = msys / 'clang64/bin' / dll.name
    if not origin.is_file() or sha256(origin) != sha256(dll):
        raise RuntimeError('DLL is not from ' + str(msys) + ': ' + dll.name)
# Query this install's database twice, instead of spawning MSYS2 twice for each DLL.
pacman = msys / 'usr/bin/pacman.exe'
owners = set(run(pacman, '-Qoq', *('/clang64/bin/' + d.name for d in dlls)).splitlines())
for item in run(pacman, '-Q', *sorted(owners)).splitlines():
    owner, package_version = item.split()[:2]
    desc = (msys / 'var/lib/pacman/local' / (owner + '-' + package_version) / 'desc').read_text(encoding='utf-8')
    packages[re.search(r'%BASE%\n([^\n]+)', desc).group(1)] = package_version
shutil.copytree(msys / 'clang64/share/licenses', stage / 'licenses/MSYS2')
shutil.copytree(root / 'licenses', stage / 'licenses/upstream')
shutil.copytree(reims / 'LICENSES', stage / 'licenses/reims-vgpu/LICENSES')
shutil.copy2(reims / 'LICENSE', stage / 'licenses/reims-vgpu/LICENSE')
shutil.copytree(reims / 'guest/graft/LICENSES', stage / 'licenses/Graft/LICENSES')
shutil.copy2(reims / 'guest/graft/LICENSE', stage / 'licenses/Graft/LICENSE')
shutil.copytree(util / 'LICENSES', stage / 'licenses/reims-util/LICENSES')
shutil.copy2(util / 'LICENSE', stage / 'licenses/reims-util/LICENSE')
shutil.copy2(root / 'LICENSE', stage)
shutil.copy2(root / 'NOTICE.md', stage)

manifest = []
if not args.runtime_only or args.with_notices:
    if run('git', '-C', util, 'rev-parse', 'HEAD') != util_rev:
        raise RuntimeError('sources/reims-util is not at the commit reims-ctl names (' + util_rev + '): update sources.json and fetch it')
    # Rootstock can change independently of the Reims commit.
    source_dir = root / 'build/release-sources' / (head[:12] + '-' + sha256(root / 'sources.json')[:12])
    source_dir.mkdir(parents=True, exist_ok=True)
    # The crates the library, the helper and reims-util are built from, metal2vulkan and SDL3 among them.
    vendor = source_dir / 'vendor'
    if not vendor.exists():
        channel = re.search(r'^channel\s*=\s*"([^"]+)"', (reims / 'rust-toolchain.toml').read_text(encoding='utf-8'), re.M).group(1)
        environment = dict(os.environ, RUSTUP_TOOLCHAIN=channel + '-x86_64-pc-windows-gnullvm')
        subprocess.check_call(['cargo', 'vendor', '--locked', '--versioned-dirs', '--sync', str(util / 'Cargo.toml'), '--sync', str(reims / 'crates/reims-ctl/Cargo.toml'), '--sync', str(root / 'sources/rootstock/Cargo.toml'), str(vendor) + '.partial'], cwd=reims, env=environment, stdout=subprocess.DEVNULL)
        Path(str(vendor) + '.partial').rename(vendor)

    def download(item):
        name, url = item
        target = source_dir / name
        if not target.exists():
            with urllib.request.urlopen(url, timeout=90) as response, target.with_suffix('.partial').open('wb') as output:
                shutil.copyfileobj(response, output)
            target.with_suffix('.partial').replace(target)
        print('Source:', name, flush=True)
        return dict(file=name, url=url, sha256=sha256(target))

    downloads = [(base + '-' + v + '.src.tar.zst', 'https://repo.msys2.org/mingw/sources/' + base + '-' + v + '.src.tar.zst') for base, v in sorted(packages.items())]
    # The firmware files under pc-bios are built from these submodules of QEMU, at the commits QEMU names.
    for name, repository in [('seabios', 'coreboot/seabios'), ('ipxe', 'ipxe/ipxe')]:
        commit = run('git', '-C', qemu, 'ls-tree', 'HEAD', 'roms/' + name).split()[2]
        downloads.append((f'{name}-{commit[:8]}.tar.gz', f'https://api.github.com/repos/{repository}/tarball/{commit}'))
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        manifest = list(pool.map(download, downloads))
    for path in vendor.rglob('*'):
        if path.is_file() and path.name.upper().startswith(('LICENSE', 'COPYING', 'NOTICE', 'AUTHORS', 'COPYRIGHT')):
            dest = stage / 'licenses/Cargo' / path.relative_to(vendor)
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(path, dest)
    (stage / 'dependency-sources.json').write_text(json.dumps(manifest, indent=2), encoding='utf-8')

if not args.runtime_only:
    with zipfile.ZipFile(out / f'weims-runtime-{version}-sources.zip', 'w', zipfile.ZIP_DEFLATED, compresslevel=6, strict_timestamps=False) as archive:
        for path in sorted(source_dir.rglob('*')):
            if path.is_file() and '.partial' not in path.name:
                archive.write(path, str(Path('dependencies') / path.relative_to(source_dir)))
        for name, source in [('reims-vgpu', reims), ('reims-vgpu/vendor/qemu', qemu), ('reims-util', util), ('rootstock', root / 'sources/rootstock')]:
            for relative in sorted(set(run('git', '-C', source, 'ls-files', '-z', '--cached', '--others', '--exclude-standard').rstrip('\0').split('\0'))):
                if (source / relative).is_file():
                    archive.write(source / relative, str(Path('sources') / name / relative))
        # What QEMU's build fetched into its own tree.
        for subproject in sorted((qemu / 'subprojects').iterdir()):
            if subproject.is_dir() and (subproject / '.git').exists():
                for path in sorted(subproject.rglob('*')):
                    if path.is_file() and '.git' not in path.relative_to(subproject).parts:
                        archive.write(path, str(Path('sources/reims-vgpu/vendor/qemu/subprojects') / subproject.name / path.relative_to(subproject)))
        for folder in ['scripts', 'licenses', 'manager/patches']:
            for path in sorted((root / folder).rglob('*')):
                if path.is_file() and '__pycache__' not in path.parts:
                    archive.write(path, str(path.relative_to(root)))
        for relative in ['sources.json', 'NOTICE.md', 'LICENSE', 'docs/reproduce.md', 'manager/package-runtime.py']:
            archive.write(root / relative, relative)
        archive.write(stage / 'dependency-sources.json', 'dependency-sources.json')
        archive.writestr('BUILD-SOURCES.txt', (
            f'This snapshot contains reims-vgpu at {head}, its vendor/qemu, reims-util at {util_rev} '
            'and standalone Rootstock. All patches in sources.json are already applied.\n'
            'For a verified build, use a fresh Weims checkout matching this archive. Run '
            'scripts/fetch.ps1 and scripts/build.ps1 there as described in docs/reproduce.md. '
            'The source checks require Git metadata, which this snapshot omits.\n'
            'Use scripts/build.ps1 for the MSYS2 CLANG64 build, including reims-util. '
            'The Windows runtime ships the release monitor. The source lab is separate.\n'
            'dependencies/vendor contains Cargo sources. Configure source replacement for offline builds. '
            'dependencies/*.src.tar.zst are MSYS2 sources for the bundled DLLs. '
            'The SeaBIOS and iPXE archives use the revisions pinned by QEMU. '
            'The Manager and CLI sources are in the Weims checkout. No macOS image is distributed.\n'
        ))

if args.sources_only:
    shutil.rmtree(stage)
    print('Source ZIP ready, catalog unchanged:', out, flush=True)
    raise SystemExit(0)

# The folder must run with nothing but Windows around it.
env = dict(os.environ, PATH=str(stage) + ';' + os.environ['SystemRoot'] + '\\System32;' + os.environ['SystemRoot'])
for exe, arguments in [('qemu-system-x86_64.exe', ['--version']), ('qemu-system-aarch64.exe', ['--version']), ('reims-ctl.exe', ['--version']), ('qemu-img.exe', ['--version']), ('reims-util.exe', ['--version']), ('qemu-system-x86_64.exe', ['-L', str(stage / 'pc-bios'), '-device', 'reims-graphics-pci,help'])]:
    result = subprocess.run([str(stage / exe), *arguments], env=env, capture_output=True, text=True, timeout=60)
    if result.returncode:
        raise RuntimeError(result.stderr + result.stdout)
    print(result.stdout[:180], flush=True)
# A record that names the Mac models must sit beside the reims-util that makes them, not upstream's own.
models = subprocess.run([str(stage / 'reims-util.exe'), 'opencore', '--help'], env=env, capture_output=True, text=True, timeout=60).stdout
if ('mac-models' in record.get('capabilities', [])) != ('MacBookPro16,1' in models):
    raise RuntimeError('weims-runtime.json and reims-util.exe disagree about the Mac models: run scripts/build.ps1')
runtime_zip = out / f'weims-runtime-{version}-win-x64.zip'
with zipfile.ZipFile(runtime_zip, 'w', zipfile.ZIP_DEFLATED, compresslevel=6, strict_timestamps=False) as archive:
    for path in sorted(stage.rglob('*')):
        if path.is_file():
            archive.write(path, path.relative_to(stage))
shutil.rmtree(stage)
if args.runtime_only:
    print('Runtime ZIP for local tests (catalog unchanged):', runtime_zip, runtime_zip.stat().st_size, flush=True)
else:
    catalog = json.loads((root / 'manager/runtime-catalog.json').read_text(encoding='utf-8'))
    catalog['Runtime'] = dict(Version=f'weims-runtime-{version}', Url=f'https://github.com/H0yeR404/weims-vgpu/releases/download/v{version}/' + runtime_zip.name, Sha256=sha256(runtime_zip), MaxBytes=runtime_zip.stat().st_size, Required=args.required)
    (root / 'manager/runtime-catalog.json').write_text(json.dumps(catalog, indent=2) + '\n', encoding='utf-8', newline='')
    print('Runtime, sources and pinned catalog prepared:', out, flush=True)
