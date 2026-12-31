#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Build and check the two public Rootstock pieces on Windows without starting a VM."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shlex
import shutil
import struct
import subprocess
import tarfile
import tempfile

REPO = Path(__file__).resolve().parent.parent
SOURCE = REPO / 'sources/rootstock'
REIMS = REPO / 'sources/reims-vgpu'
TARGET = REPO / 'build/rootstock-target'
LAB = REPO / 'build/rootstock-lab'
BARE = 'x86_64-unknown-none'
QEMU_HEADER = REIMS / 'vendor/qemu/accel/rootstock/monitor_abi.h'
RUST_HEADER = SOURCE / 'crates/abi/include/monitor_abi.h'


def require(ok, why):
    if not ok:
        raise ValueError(why)


def monitor_info(image, abi):
    # The monitor's ImageHeader is little endian, including on a Windows host.
    require(len(image) >= 32, 'Short monitor header')
    magic, version, flags, memory = struct.unpack_from('<8sIIQ', image, 8)
    require(magic == b'monitor\0' and version == abi, 'Invalid monitor magic or ABI')
    # AT_HEAP - AT_IMAGE in the paired QEMU accelerator.
    require(len(image) <= memory <= 0xf00000 and memory % 4096 == 0, 'Invalid monitor extent')
    require(flags & ~0x301 == 0, 'Unreviewed monitor capability bits')
    return dict(sha256=hashlib.sha256(image).hexdigest(), bytes=len(image), abi=version,
                memory=memory, own_cpus=flags & 1, finds_kvm=bool(flags & 0x100),
                looks_only=bool(flags & 0x200))


def official(archive, pin, abi):
    # Read two regular files only. Never unpack or execute the distributed programs.
    expected = re.search(r'pub const SHA256: &str = "([0-9a-f]{64})"', pin)
    require(expected is not None, 'Missing release checksum')
    require(hashlib.sha256(archive.read_bytes()).hexdigest() == expected[1], 'Wrong monitor archive')
    with tarfile.open(archive, mode='r:gz') as tar:
        def contents(suffix):
            entry, = [m for m in tar if m.isfile() and m.name.endswith('/' + suffix)]
            return tar.extractfile(entry).read()
        require(contents('include/monitor_abi.h') == QEMU_HEADER.read_bytes(),
                'QEMU and the controller-pinned release have different monitor headers')
        release = monitor_info(contents('monitor/monitor.bin'), abi)
        release['archive_sha256'] = expected[1]
        return release


def check_whp_imports(output):
    """Only count WHP APIs imported from the platform DLL."""
    blocks = re.findall(r'Import \{\s*Name: WinHvPlatform\.dll\s+([^}]*)\}', output, re.I)
    imports = {symbol for block in blocks for symbol in re.findall(r'Symbol: (WHv\w+)', block)}
    expected = {'WHvCreatePartition', 'WHvSetupPartition', 'WHvMapGpaRange',
                'WHvRunVirtualProcessor', 'WHvCancelRunVirtualProcessor',
                'WHvRequestInterrupt', 'WHvDeletePartition'}
    require(expected <= imports, 'Missing WHP imports: ' + ', '.join(sorted(expected - imports)))
    return sorted(imports)


def whp_link(tools, env):
    # Link the host library through its real Windows consumer. Never run
    # this integration binary, even for test discovery.
    output = subprocess.check_output(
        ['cargo', 'test', '--frozen', '--release', '-p', 'run-vm', '--test', 'machinery',
         '--no-run', '--message-format=json'], cwd=SOURCE, env=env)
    events = map(json.loads, output.splitlines())
    exe, = [Path(e['executable']) for e in events if e['reason'] == 'compiler-artifact'
            and e['target']['name'] == 'machinery' and e.get('executable')]
    require(exe.resolve().is_relative_to(TARGET.resolve()), 'Unexpected test binary location')
    dump = subprocess.check_output([tools / 'llvm-readobj.exe', '--coff-imports', exe],
                                   env=env, text=True, timeout=30)
    return dict(imports=check_whp_imports(dump), executed=False,
                sha256=hashlib.sha256(exe.read_bytes()).hexdigest())


def windows_profile(tools, env, backend):
    """Check the pinned controller's configure decision and the packaged QEMU."""
    usr = tools.parent.parent / 'usr/bin'
    shell = dict(env, PATH=str(usr) + os.pathsep + env['PATH'])

    def option(source, platform):
        return subprocess.check_output([usr / 'bash.exe', 'scripts/rootstock.sh', 'option',
                                        source, platform], env=shell, cwd=REIMS,
                                       text=True, timeout=20).strip()

    # Test each branch of the upstream option helper. A marker in a scratch
    # tree must not be mistaken for production code or enable the real build.
    with tempfile.TemporaryDirectory(dir=LAB) as tmp:
        source = Path(tmp)
        relative = os.path.relpath(source, REIMS).replace('\\', '/')
        require(not option(relative, 'windows-x86_64'), 'Missing option must disable Rootstock')
        (source / 'meson_options.txt').write_text("option('rootstock', type: 'feature')\n")
        require(option(relative, 'linux-x86_64') == '--enable-rootstock', 'Wrong Linux option')
        require(not option(relative, 'windows-x86_64'), 'Missing Windows port must disable Rootstock')
        marker = source / 'accel/rootstock/rootstock-windows.c'
        marker.parent.mkdir(parents=True)
        marker.touch()
        require(option(relative, 'windows-x86_64') == '--enable-rootstock', 'Wrong Windows option')
    require(option('vendor/qemu', 'windows-x86_64') == '--enable-rootstock', 'Missing Windows backend')
    require(not option('vendor/qemu', 'windows-aarch64'), 'Unexpected native ARM64 backend')
    runtime = REPO / ('build/preview/runtime' if backend else 'build/weims-runtime')
    record = json.loads((runtime / 'weims-runtime.json').read_text(encoding='utf-8-sig'))
    commit = subprocess.check_output(['git', '-C', REIMS, 'rev-parse', 'HEAD'], text=True).strip()
    require(record['source'] == 'reims-vgpu ' + commit, 'Runtime from another checkout revision')
    require(record.get('sources_sha256') == hashlib.sha256((REPO / 'sources.json').read_bytes()).hexdigest(),
            'Runtime from another source manifest')
    arm = record['arm64']
    for name, key in [('qemu-system-aarch64.exe', 'qemu_sha256'), ('reims-ctl.exe', 'ctl_sha256')]:
        with (runtime / name).open('rb') as file:
            require(hashlib.file_digest(file, 'sha256').hexdigest() == arm[key], 'Stale ' + name)
    stamp = subprocess.check_output([runtime / 'reims-ctl.exe', '--version'], cwd=runtime,
                                    text=True, timeout=30).strip()
    require('(' + commit in stamp, 'Stale controller revision')
    output = subprocess.check_output([runtime / 'qemu-system-aarch64.exe', '-accel', 'help'],
                                     cwd=runtime, text=True, timeout=30)
    options = [line.strip() for line in output.splitlines()[1:] if line.strip()]
    require(sorted(options) == (['rootstock', 'tcg'] if backend else ['tcg']) and
            arm.get('rootstock_compiled', False) is backend and
            arm['accelerator'] == ('auto' if backend else 'tcg') and arm['rootstock_available'] is backend,
            'Review the Windows ARM64 runtime and accelerator selection')
    if backend:
        monitor = runtime / 'rootstock.bin'
        require(arm['monitor_version'] == '0.1.0-beta.2' and arm['monitor_abi'] == 8 and
                hashlib.sha256(monitor.read_bytes()).hexdigest() == arm['monitor_sha256'] ==
                '4d8eba897058c2549848413f458d883dfd409c4036273438acdd49e8cdb23598',
                'Preview requires the pinned monitor')
    else:
        require(not any(f.name.lower() in ('rootstock.bin', 'monitor.bin') for f in runtime.rglob('*')),
                'The TCG runtime must not contain a monitor')
    intel = subprocess.check_output([runtime / 'qemu-system-x86_64.exe', '-accel', 'help'],
                                    cwd=runtime, text=True, timeout=30)
    require(sorted(intel.splitlines()[1:]) == ['tcg', 'whpx'], 'Unexpected Intel accelerator list')
    return dict(accelerators=options, source=record['source'], version=stamp, qemu_sha256=arm['qemu_sha256'],
                ctl_sha256=arm['ctl_sha256'])


def socket_fits(tmp):
    # Leave room for a 32-bit Windows PID and the trailing zero in sun_path.
    path = Path(tmp) / 'reims-qmp-last-event-4294967295' / 'fb.sock'
    return len(str(path).encode('utf-8')) < 108


def controller_tests(tools, env, version):
    """Exercise only the controller's stand-in processes and local QMP server."""
    names = [
        'engine::tests::a_windows_vm_needs_the_same_accelerator_to_confirm_its_macos',
        'engine::tests::a_failed_accelerator_listing_cannot_offer_a_partial_answer',
        'engine::tests::windows_rootstock_requires_a_positive_probe_and_explains_tcg',
        'qemu::tests::windows_arm_weims_usb_and_sound',
        'first_boot::tests::a_reset_between_console_polls_survives_an_immediate_close',
    ]
    clean = {k: v for k, v in env.items() if not k.upper().startswith(('REIMS_', 'WEIMS_'))}
    clean.update(CARGO_TARGET_DIR=str(REPO / 'build/upstream/cache/ctl-target'),
                 REIMS_VGPU_VERSION=version.split()[1], CC='clang', CXX='clang++', AR='llvm-ar',
                 PATH=env['PATH'] + os.pathsep + str(tools.parent.parent / 'usr/bin'))
    base = min([REPO / 'build', Path(tempfile.gettempdir())], key=lambda path: len(os.fsencode(path)))
    with tempfile.TemporaryDirectory(dir=base, prefix='wb-') as tmp:
        require(socket_fits(tmp), 'Set TMP and TEMP to a short writable path for the QMP fixture')
        clean.update(TMP=tmp, TEMP=tmp, XDG_CACHE_HOME=tmp, XDG_DATA_HOME=tmp, XDG_CONFIG_HOME=tmp)
        result = subprocess.run(
            ['cargo', 'test', '--release', '--frozen', '--manifest-path', 'crates/reims-ctl/Cargo.toml',
             '--lib', '--', '--test-threads=1', '--exact', *names],
            env=clean, cwd=REIMS, text=True, stdout=subprocess.PIPE)
    print(result.stdout, flush=True)
    result.check_returncode()
    require(all('test ' + name + ' ... ok' in result.stdout for name in names), 'Missing controller test')
    return names


def headers(clang, env):
    # The newer standalone source consumes a reserved word at offset 168 for
    # LOOKS. The QEMU in Reims still uses the older form. Check all common
    # fields, constants and offsets, not just the ABI version.
    def checked(header):
        subprocess.run([clang, '-std=c11', '-fsyntax-only', '-x', 'c', header],
                       env=env, check=True)
        text = re.sub(r'/\*.*?\*/', '', header.read_text(encoding='utf-8'), flags=re.S)
        return ' '.join(text.split())
    old, new = checked(QEMU_HEADER), checked(RUST_HEADER)
    for extra in ['#define MONITOR_LOOKS 0x200 ', 'MONITOR_CALL_FITS = 11, ',
                  'static_assert(offsetof(MonitorBoot, looks_only) == 168, "looks_only"); ']:
        new = new.replace(extra, '')
    new = new.replace('uint32_t looks_only; uint32_t reserved;', 'uint64_t reserved;')
    require(old == new, 'Unreviewed C ABI difference between Rootstock and QEMU')


def windows_tests(tools, env, archive, image):
    """Link the exact WHP object used by the lab QEMU to an in-process fake."""
    build = REPO / 'build/p2/qemu'
    runtime = REPO / 'build/preview/runtime'
    db = json.loads((build / 'compile_commands.json').read_text(encoding='utf-8'))
    entry, = [e for e in db if e['file'].replace('\\', '/').endswith('/rootstock/windows-whp.c')]
    args = shlex.split(entry['command'])
    obj = build / entry['output']
    require(obj.resolve().is_relative_to(build.resolve()), 'Object outside QEMU build tree')
    src = REIMS / 'vendor/qemu/accel/rootstock'
    require(all(obj.stat().st_mtime_ns >= (src / name).stat().st_mtime_ns
                for name in ('windows-whp.c', 'windows-whp.h', 'monitor_abi.h')), 'Rebuild QEMU')
    with tempfile.TemporaryDirectory(dir=LAB) as tmp:
        folder = Path(tmp)
        # The caller already checked the archive hash and its exact QEMU ABI header.
        with tarfile.open(archive, 'r:gz') as tar:
            member, = [m for m in tar if m.isfile() and m.name.endswith('/monitor/monitor.bin')]
            pinned = folder / 'beta2.bin'
            pinned.write_bytes(tar.extractfile(member).read())
        test = folder / 'test-whp.exe'
        source = (src / 'rootstock-windows.c').read_text(encoding='utf-8')
        preflight = source[source.index('static bool load_monitor('):
                           source.index('unsigned int rootstock_pa_bits(')]
        require('static bool probe(' in preflight and 'rs_create(' not in preflight,
                'Review the Windows preflight boundary')
        (folder / 'probe.inc').write_text(preflight, encoding='utf-8', newline='')
        for name in ('libglib-2.0-0', 'libintl-8', 'libiconv-2', 'libpcre2-8-0',
                     'libwinpthread-1', 'libz-1'):
            shutil.copyfile(runtime / (name + '.dll'), folder / (name + '.dll'))
        subprocess.run([tools / 'clang.exe', *args[1:args.index('-MD')], '-Werror',
                        '-I' + str(src), '-I' + str(folder),
                        REPO / 'scripts/rootstock/test-whp.c', obj, '-o', test, '-lglib-2.0'],
                       cwd=build, env=env, check=True)
        for binary in (test, runtime / 'qemu-system-aarch64.exe'):
            imports = subprocess.check_output([tools / 'llvm-readobj.exe', '--coff-imports', binary],
                                              env=env, text=True, timeout=30)
            require('winhvplatform.dll' not in imports.lower(), 'Static WHP dependency')
        output = subprocess.check_output([test, pinned, image], cwd=folder, env=env,
                                         text=True, timeout=90)
        print(output, flush=True)
        cases = [line[5:] for line in output.splitlines() if line.startswith('PASS ')]
        require(len(set(cases)) == 23, 'Missing offline WHP cases')
        return dict(cases=cases, object_sha256=hashlib.sha256(obj.read_bytes()).hexdigest(),
                    partition_created=False)


def qemu_tests(tools, env, stela, backend):
    """Compile the actual QEMU host helpers with that build's generated headers."""
    build = REPO / ('build/p2/qemu' if backend else
                    'build/upstream/cache/reims-ctl/qemu-build-windows-x86_64')
    qemu = REIMS / 'vendor/qemu'
    db = json.loads((build / 'compile_commands.json').read_text(encoding='utf-8'))
    command = next(e['command'] for e in db if e['file'].replace('\\', '/').endswith('util/qemu-thread-win32.c'))
    # Reuse only compilation flags, never execute the command from the database.
    flags = shlex.split(command)
    require('-MD' in flags, 'Unrecognized QEMU compilation database')
    cc = [tools / 'clang.exe', *flags[1:flags.index('-MD')]]
    libs = ['libqemuutil.a', '-lsynchronization', '-lpathcch', '-lglib-2.0', '-lwinmm',
            '-lws2_32', '-liphlpapi', '-lsetupapi', '-lbcrypt', '-luserenv', '-lintl',
            '-liconv', '-lz', '-lgmodule-2.0', '-lgio-2.0', '-lgobject-2.0', '-lgthread-2.0']
    for name in ('ahead', 'lines', 'pages', 'whole'):
        source = qemu / f'tests/unit/test-rootstock-{name}.c'
        objects = sorted((build / 'libqom.a.p').glob('*.obj')) if name == 'whole' else []
        out = LAB / (source.stem + '.exe')
        subprocess.run([*cc, source, *objects, *libs, '-o', out], cwd=build, env=env, check=True)
        subprocess.run([out], cwd=LAB, env=env, check=True, timeout=180)

    # Exercise QEMU's actual MMIO address conversion with an in-memory bus.
    # The switch arm has no dependency on KVM except its exit record.
    source = (qemu / 'accel/rootstock/rootstock-all.c').read_text(encoding='utf-8')
    mmio, = re.findall(r'^    case KVM_EXIT_MMIO: \{\n.*?^    \}', source, re.M | re.S)
    require(mmio.count('address_space_rw(') == 1, 'Review the Rootstock device path')
    (LAB / 'mmio.inc').write_text(mmio + '\n', encoding='utf-8')
    # Compare all possible vmapple CPU IDs across the 16-core cluster boundary.
    machine = (qemu / 'hw/vmapple/vmapple.c').read_text(encoding='utf-8')
    require('arm_build_mp_affinity(n, GICV3_TARGETLIST_BITS)' in machine and
            'mc->max_cpus = 32;' in machine, 'Review the vmapple CPU topology')
    snippets = []
    for path, pattern in [
        ('target/arm/cpu.h', r'^#define ARM_AFF1_SHIFT \d+$'),
        ('include/hw/intc/arm_gicv3_common.h', r'^#define GICV3_TARGETLIST_BITS \d+$'),
        ('target/arm/cpu.c', r'^uint64_t arm_build_mp_affinity\([^\n]+\n\{.*?^\}'),
    ]:
        snippet, = re.findall(pattern, (qemu / path).read_text(encoding='utf-8'), re.M | re.S)
        snippets.append(snippet)
    (LAB / 'affinity.inc').write_text('\n'.join(snippets) + '\n', encoding='utf-8')
    tests = REPO / 'scripts/rootstock'
    obj, exe = LAB / 'irq.obj', LAB / 'irq.exe'
    wire = REIMS / 'crates/reims-vgpu-graphics/include'
    subprocess.run([*cc, '-I', LAB, '-I', wire, '-c', tests / 'irq.c', '-o', obj],
                   cwd=build, env=env, check=True)
    crates = ('abi', 'gic', 'el1', 'state', 'a64', 'runtime', 'by-hand')
    packages = ['-p=' + name for name in crates]
    output = subprocess.check_output(['cargo', 'build', '--frozen', '--release', '--lib',
                                      '--message-format=json', *packages], cwd=SOURCE, env=env)
    deps = {}
    for line in output.splitlines():
        event = json.loads(line)
        if event['reason'] == 'compiler-artifact':
            for filename in event['filenames']:
                if filename.endswith('.rlib'):
                    deps[event['target']['name']] = Path(filename)
    args = ['rustc', '--edition=2024', '--test', tests / 'irq.rs', '-O', '-o', exe,
            '-C', 'link-arg=' + str(obj)]
    for directory in sorted({path.parent for path in deps.values()}):
        args.extend(['-L', 'dependency=' + str(directory)])
    for name in (package.replace('-', '_') for package in crates):
        args.extend(['--extern', f'{name}={deps[name]}'])
        # This nightly emits the full metadata separately from the code.
        metadata = deps[name].with_suffix('.rmeta')
        if metadata.exists():
            args.extend(['--extern', f'{name}={metadata}'])
    if stela:
        # This optional no_std BAR client has no external dependencies. Keep
        # all build outputs out of the user's separate Stambha checkout.
        client = LAB / 'libstela_reims.rlib'
        subprocess.run(['rustc', '--edition=2024', '--crate-name=stela_reims',
                        '--crate-type=rlib', stela.resolve() / 'src/lib.rs', '-o', client],
                       env=env, cwd=LAB, check=True)
        args.extend(['--cfg', 'stela_client', '--extern', f'stela_reims={client}'])
    subprocess.run(args, env=env, cwd=SOURCE, check=True)
    # run-vm's own decoder tests already run under --test.
    subprocess.run([exe, '--skip', 'mov::tests::'], env=env, cwd=LAB, check=True, timeout=60)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--sysroot', type=Path, help='optional private Rust sysroot for ' + BARE)
    parser.add_argument('--release-archive', type=Path, help='also verify the controller-pinned tar.gz')
    parser.add_argument('--test', action='store_true', help='run only host-side unit tests')
    parser.add_argument('--exhaustive', action='store_true', help='also run the long monitor model checks')
    parser.add_argument('--qemu-tests', action='store_true', help='check host helpers after building Windows QEMU')
    parser.add_argument('--windows-backend', action='store_true', help='check the default Windows Preview runtime')
    parser.add_argument('--stela-client', type=Path, help='also compare a local crates/stela-reims directory')
    args = parser.parse_args()
    if args.windows_backend and not (args.qemu_tests and args.release_archive):
        parser.error('--windows-backend requires --qemu-tests and --release-archive')
    if args.stela_client and not args.qemu_tests:
        parser.error('--stela-client requires --qemu-tests')
    LAB.mkdir(parents=True, exist_ok=True)
    stamp = LAB / 'result.json'
    stamp.unlink(missing_ok=True)
    subprocess.run(['pwsh', '-NoProfile', '-File', REPO / 'scripts/check-sources.ps1'], check=True)
    channel = re.search(r'^channel = "([^"]+)"', (SOURCE / 'rust-toolchain.toml').read_text(), re.M)[1]
    tools = Path(os.environ['WEIMS_MSYS2']) / 'clang64/bin'
    env = dict(os.environ, PATH=str(tools) + os.pathsep + os.environ['PATH'],
               RUSTUP_TOOLCHAIN=channel + '-x86_64-pc-windows-gnullvm',
               CARGO_TARGET_DIR=str(TARGET), CARGO_NET_OFFLINE='true', RUSTC_WRAPPER='')
    # The source's default rustc wrapper is a POSIX shell script.
    headers(tools / 'clang.exe', env)
    pin = (REIMS / 'crates/reims-ctl/src/rootstock.rs').read_text(encoding='utf-8')
    abi = int(re.search(r'pub const ABI: u32 = (\d+);', pin)[1])
    report = dict(source=subprocess.check_output(['git', '-C', SOURCE, 'rev-parse', 'HEAD'],
                                                 text=True).strip(),
                  windows_qemu_backend=None, vm_started=False)
    if args.release_archive:
        report['controller_release'] = official(args.release_archive, pin, abi)

    def cargo(*options, **extra):
        subprocess.run(['cargo', '--frozen', *options], cwd=SOURCE, env={**env, **extra}, check=True)

    flags = {}
    if args.sysroot:
        path = args.sysroot.resolve()
        require((path / 'lib/rustlib' / BARE / 'lib').is_dir(), 'Missing Rust target in sysroot')
        require(not any(c.isspace() for c in str(path)), 'Use a sysroot without whitespace')
        flags['CARGO_TARGET_X86_64_UNKNOWN_NONE_RUSTFLAGS'] = '--sysroot=' + str(path)
    cargo('build', '--profile', 'dist', '--target', BARE, '-p', 'monitor', **flags)
    cargo('build', '--release', '-p', 'run-vm', '--lib', '--example', 'flat')
    # flat converts ELF to bytes. It never calls the WHP machine constructor.
    image = LAB / 'monitor.bin'
    subprocess.run([TARGET / 'release/examples/flat.exe', TARGET / BARE / 'dist/monitor', image],
                   env=env, check=True)
    report['experimental'] = monitor_info(image.read_bytes(), abi)
    if args.qemu_tests:
        report['windows'] = windows_profile(tools, env, args.windows_backend)
        report['windows_qemu_backend'] = 'rootstock' in report['windows']['accelerators']
        report['controller_tests'] = controller_tests(tools, env, report['windows']['version'])
        qemu_tests(tools, env, args.stela_client, args.windows_backend)
        if args.windows_backend:
            report['offline_whp'] = windows_tests(tools, env, args.release_archive, image)
    report['stela_client_test'] = bool(args.stela_client)
    if args.test:
        report['standalone_whp_link'] = whp_link(tools, env)
        # Only run host unit tests. Never start a partition or the monitor.
        cargo('test', '--release', '-p', 'abi', '--test', 'header')
        cargo('test', '--release', '--lib', '-p', 'run-vm', '-p', 'gic', '-p', 'el1',
              '-p', 'state', '-p', 'a64', '-p', 'litmus', '-p', 'suspend')
        cargo('test', '--release', '-p', 'a64-tests', '--lib', '--test', 'facts', '--test', 'table')
        cargo('test', '--release', '-p', 'mmu', '--tests')
        cargo('test', '--release', '--lib', '-p', 'cache', '-p', 'regret', '-p', 'runtime',
              '-p', 'image', '-p', 'unit', '-p', 'inplace', '-p', 'by-hand')
        # These four checks require debug assertions and are skipped in release.
        cargo('test', '--lib', '-p', 'runtime', '--', 'tests::slots::a_unit_that_counts_on_')
    if args.exhaustive:
        cargo('test', '--release', '-p', 'monitor', '--bin', 'monitor')
    report['host_tests'] = args.test
    report['monitor_tests'] = args.exhaustive
    report['qemu_tests'] = args.qemu_tests
    stamp.write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print(stamp)


if __name__ == '__main__':
    main()
