#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Negative checks for the offline lab. Needs only Python and synthetic files."""
import hashlib
import importlib.util
import io
from pathlib import Path
import struct
import tarfile
import tempfile
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location('lab', Path(__file__).with_name('rootstock-lab.py'))
lab = importlib.util.module_from_spec(spec)
spec.loader.exec_module(lab)


def image(magic=b'monitor\0', abi=8, flags=0, memory=4096):
    return struct.pack('<8x8sIIQ', magic, abi, flags, memory)


class MonitorTests(unittest.TestCase):
    def test_qmp_socket_limit_counts_bytes_and_the_terminator(self):
        suffix = '/reims-qmp-last-event-4294967295/fb.sock'
        last = 'x' * (107 - len(suffix))
        self.assertTrue(lab.socket_fits(last))
        self.assertFalse(lab.socket_fits(last + 'x'))
        self.assertFalse(lab.socket_fits(last[:-1] + '\u00e9'))

    def test_standalone_link_requires_real_whp_dll_and_cancel_api(self):
        symbols = ['WHvCreatePartition', 'WHvSetupPartition', 'WHvMapGpaRange',
                   'WHvRunVirtualProcessor', 'WHvRequestInterrupt', 'WHvDeletePartition',
                   'WHvCancelRunVirtualProcessor']

        def block(name, entries):
            return 'Import {\n  Name: ' + name + '\n' + ''.join(
                '  Symbol: ' + api + ' (0)\n' for api in entries) + '}\n'

        self.assertEqual(lab.check_whp_imports(block('WinHvPlatform.dll', symbols)), sorted(symbols))
        partial = block('WinHvPlatform.dll', symbols[:-1]) + block('other.dll', symbols)
        with self.assertRaisesRegex(ValueError, 'WHvCancelRunVirtualProcessor'):
            lab.check_whp_imports(partial)

    def test_known_flags_keep_own_cpus_separate_from_capabilities(self):
        self.assertEqual(lab.monitor_info(image(), 8)['own_cpus'], 0)
        record = lab.monitor_info(image(flags=0x301), 8)
        self.assertTrue(record['finds_kvm'] and record['looks_only'])
        self.assertEqual(record['own_cpus'], 1)
        release = lab.monitor_info(image(flags=0x603700), 8)
        self.assertTrue(release['numbers_cpus'] and release['counts'])
        self.assertEqual(release['own_cpus'], 0)
        self.assertTrue(release['names_cpu'])
        self.assertEqual(release['kernel_mib'], 96)

    def test_header_and_memory_extent(self):
        for data in [b'', image()[:-1], image(magic=b'other'), image(abi=7), image(flags=2),
                     image(flags=0x8000), image(memory=1), image(memory=4097),
                     image(memory=0xf01000), image() + bytes(4096)]:
            with self.subTest(header=data[:32]), self.assertRaises(ValueError):
                lab.monitor_info(data, 8)

    def test_wrong_or_missing_checksum_is_rejected_before_opening_tar(self):
        with tempfile.TemporaryDirectory() as tmp:
            archive = Path(tmp) / 'invalid'
            archive.write_bytes(b'bad archive')
            for pin in ['', 'pub const SHA256: &str = "' + '0' * 64 + '";']:
                with self.assertRaisesRegex(ValueError, 'checksum|Wrong monitor'):
                    lab.official(archive, pin, 8)

    def test_even_a_pinned_archive_needs_the_paired_c_header(self):
        with tempfile.TemporaryDirectory() as tmp:
            archive = Path(tmp) / 'test.tar.gz'
            header = Path(tmp) / 'monitor_abi.h'
            with tarfile.open(archive, 'w:gz') as out:
                for path, data in [('include/monitor_abi.h', b'paired'), ('monitor/monitor.bin', image())]:
                    info = tarfile.TarInfo('release/' + path)
                    info.size = len(data)
                    out.addfile(info, io.BytesIO(data))
            digest = hashlib.sha256(archive.read_bytes()).hexdigest()
            pin = f'pub const SHA256: &str = "{digest}";'
            with patch.object(lab, 'QEMU_HEADER', header):
                header.write_bytes(b'other')
                with self.assertRaisesRegex(ValueError, 'different monitor headers'):
                    lab.official(archive, pin, 8)
                header.write_bytes(b'paired')
                self.assertEqual(lab.official(archive, pin, 8)['archive_sha256'], digest)
                with self.assertRaisesRegex(ValueError, 'ABI'):
                    lab.official(archive, pin, 9)


if __name__ == '__main__':
    unittest.main()
